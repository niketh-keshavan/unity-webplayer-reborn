// UnityEngine shim: OnCollision* / OnTrigger* dispatch on top of backend contact reports (#44, part 2).
// Backend-agnostic: any IPhysicsBackend that also implements IContactReporter feeds this.
// Rules are from the public Unity manual (Collider, Rigidbody, Collision and Trigger Action Matrix).
// Anything the manual text does not confirm is marked [verify].
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.Internal;

namespace UnityEngine
{
    internal static class PhysicsMessages
    {
        private enum Phase { Enter, Stay, Exit }

        /// <summary>Unordered collider pair, compared by reference identity (not Unity's fake-null ==).</summary>
        private readonly struct PairKey : IEquatable<PairKey>
        {
            private readonly Collider _a;
            private readonly Collider _b;

            public PairKey(Collider a, Collider b)
            {
                _a = a;
                _b = b;
            }

            public bool Equals(PairKey o)
            {
                return (ReferenceEquals(_a, o._a) && ReferenceEquals(_b, o._b))
                    || (ReferenceEquals(_a, o._b) && ReferenceEquals(_b, o._a));
            }

            public override bool Equals(object obj) { return obj is PairKey k && Equals(k); }

            // Symmetric in a and b.
            public override int GetHashCode() { return RuntimeHelpers.GetHashCode(_a) ^ RuntimeHelpers.GetHashCode(_b); }
        }

        private sealed class Pair
        {
            public Collider A;
            public Collider B;
            public Rigidbody BodyA;
            public Rigidbody BodyB;
            public bool Trigger;

            // Canonical orientation: every contact has A == Pair.A, and Normal points from B towards A.
            public readonly List<PhysicsContact> Contacts = new List<PhysicsContact>();
        }

        private static Dictionary<PairKey, Pair> s_Previous = new Dictionary<PairKey, Pair>();
        private static readonly List<PhysicsContact> s_Reported = new List<PhysicsContact>();
        private static IPhysicsBackend s_Owner;

        /// <summary>Count of collision/trigger handler invocations since process start. Read by the
        /// headless report so a bundle test can tell live dispatch from a silent no-op.</summary>
        internal static long HandlerInvocations;

        /// <summary>Current size of the touching-pair set (tests).</summary>
        internal static int TrackedPairCount { get { return s_Previous.Count; } }

        /// <summary>Forgets the touching-pair state (tests, scene reset). Pending Exit messages are dropped.</summary>
        internal static void Reset()
        {
            s_Previous = new Dictionary<PairKey, Pair>();
            s_Owner = null;
        }

        /// <summary>
        /// Runs once per physics step, after backend.Step. Collects the backend's contact pairs, decides which
        /// pairs get messages, and dispatches Enter/Stay/Exit against the previous step's touching set.
        /// </summary>
        internal static void Dispatch(IPhysicsBackend backend)
        {
            // A backend swap starts a new touching set. The old pairs are dropped without Exit messages.
            if (!ReferenceEquals(backend, s_Owner))
            {
                s_Previous = new Dictionary<PairKey, Pair>();
                s_Owner = backend;
            }

            IContactReporter reporter = backend as IContactReporter;
            if (reporter == null)
            {
                s_Previous = new Dictionary<PairKey, Pair>();
                return;
            }

            s_Reported.Clear();
            reporter.GetContacts(s_Reported);

            // Group contact points by unordered pair, in canonical orientation.
            var groups = new Dictionary<PairKey, Pair>();
            var order = new List<Pair>();
            foreach (PhysicsContact c in s_Reported)
            {
                if ((object)c.A == null || (object)c.B == null || ReferenceEquals(c.A, c.B)) continue;
                var key = new PairKey(c.A, c.B);
                Pair p;
                if (!groups.TryGetValue(key, out p))
                {
                    p = new Pair { A = c.A, B = c.B };
                    groups.Add(key, p);
                    order.Add(p);
                }
                PhysicsContact cc = c;
                if (!ReferenceEquals(c.A, p.A))
                {
                    cc.A = c.B;
                    cc.B = c.A;
                    cc.Normal = -c.Normal;
                }
                p.Contacts.Add(cc);
            }

            // Keep only the pairs Unity would message, honouring ignore rules again (defensive).
            var next = new Dictionary<PairKey, Pair>();
            var admitted = new List<Pair>();
            foreach (Pair p in order)
            {
                if (!Admit(p)) continue;
                next[new PairKey(p.A, p.B)] = p;
                admitted.Add(p);
            }

            // Exits first: pairs that stopped reporting. Unity does not call OnTriggerExit /
            // OnCollisionExit when a collider is disabled, its GameObject deactivated, or destroyed:
            // such pairs are dropped silently [verify], and a re-enabled collider later gets a fresh
            // Enter. An Exit only goes out when both sides are still live but no longer touch.
            var exits = new List<Pair>();
            foreach (KeyValuePair<PairKey, Pair> kv in s_Previous)
            {
                if (next.ContainsKey(kv.Key)) continue;
                if (!IsLive(kv.Value.A) || !IsLive(kv.Value.B)) continue;
                exits.Add(kv.Value);
            }
            var enters = new List<Pair>();
            var stays = new List<Pair>();
            foreach (Pair p in admitted)
            {
                if (s_Previous.ContainsKey(new PairKey(p.A, p.B))) stays.Add(p);
                else enters.Add(p);
            }

            s_Previous = next;

            foreach (Pair p in exits) Emit(p, Phase.Exit);
            foreach (Pair p in enters) Emit(p, Phase.Enter);
            foreach (Pair p in stays) Emit(p, Phase.Stay);
        }

        /// <summary>The attached Rigidbody of a collider: the nearest Rigidbody on its GameObject or an ancestor.
        /// Null for static colliders. Walks the transform chain itself, because Collider.attachedRigidbody only
        /// looks at its own GameObject and a child collider under a Rigidbody still belongs to that body.</summary>
        internal static Rigidbody AttachedBody(Collider c)
        {
            if ((object)c == null) return null;
            for (Transform t = c.transform; (object)t != null; t = t.m_Parent)
            {
                GameObject go = t.m_GameObject;
                if ((object)go == null) continue;
                foreach (Component comp in go.m_Components)
                {
                    Rigidbody rb = comp as Rigidbody;
                    if ((object)rb != null && !rb.IsDestroyed) return rb;
                }
            }
            return null;
        }

        /// <summary>True for a collider that can take part in contacts: alive, enabled, on an active GameObject,
        /// and with a shape (a MeshCollider needs a mesh).</summary>
        internal static bool IsLive(Collider c)
        {
            if ((object)c == null || c.IsDestroyed || !c.enabled) return false;
            GameObject go = c.gameObject;
            if ((object)go == null || go.m_IsDestroyed || !go.activeInHierarchy) return false;
            MeshCollider mc = c as MeshCollider;
            if ((object)mc != null && (object)mc.sharedMesh == null) return false;
            return true;
        }

        internal static int LayerOf(Collider c)
        {
            GameObject go = (object)c == null ? null : c.gameObject;
            return (object)go != null ? go.layer : 0;
        }

        /// <summary>Message rules. Sets the attached bodies and the trigger flag, and returns whether the pair gets messages.</summary>
        private static bool Admit(Pair p)
        {
            if (!IsLive(p.A) || !IsLive(p.B)) return false;

            // Physics.IgnoreCollision and Physics.IgnoreLayerCollision: no contacts, so no messages.
            if (PhysicsRegistry.IsIgnored(p.A, p.B)) return false;
            if (PhysicsRegistry.GetLayerIgnore(LayerOf(p.A), LayerOf(p.B))) return false;

            p.BodyA = AttachedBody(p.A);
            p.BodyB = AttachedBody(p.B);

            // Colliders on one Rigidbody (compound collider) never produce messages between themselves. [verify]
            if (p.BodyA != null && ReferenceEquals(p.BodyA, p.BodyB)) return false;

            // Static vs static never produces messages. [manual: Collision Action Matrix]
            // Trigger messages need at least one Rigidbody in the pair; kinematic bodies count. [manual]
            // A trigger without any Rigidbody never sends messages. [manual]
            if (p.BodyA == null && p.BodyB == null) return false;

            p.Trigger = p.A.isTrigger || p.B.isTrigger;
            if (p.Trigger)
            {
                // Trigger vs trigger with a Rigidbody on one side: messages are sent. [verify]
                return true;
            }

            // Collision messages need at least one non-kinematic Rigidbody. Kinematic vs static, and kinematic
            // vs kinematic, produce no collision messages. [manual]
            return (p.BodyA != null && !p.BodyA.isKinematic) || (p.BodyB != null && !p.BodyB.isKinematic);
        }

        private static void Emit(Pair p, Phase phase)
        {
            string name = (p.Trigger ? "OnTrigger" : "OnCollision") + PhaseName(phase);

            if (p.Trigger)
            {
                DeliverToSide(p.A, p.BodyA, name, p.B);
                DeliverToSide(p.B, p.BodyB, name, p.A);
            }
            else
            {
                bool withContacts = phase != Phase.Exit;
                DeliverToSide(p.A, p.BodyA, name, MakeCollision(p.A, p.BodyA, p.B, p.BodyB, p, withContacts));
                DeliverToSide(p.B, p.BodyB, name, MakeCollision(p.B, p.BodyB, p.A, p.BodyA, p, withContacts));
            }
        }

        private static string PhaseName(Phase phase)
        {
            switch (phase)
            {
                case Phase.Enter: return "Enter";
                case Phase.Stay: return "Stay";
                default: return "Exit";
            }
        }

        /// <summary>Builds the Collision the receiver on 'self' sees: the other collider and its body, with contacts
        /// oriented so the normal points towards the receiver. Normal direction towards the receiver is [verify].
        /// relativeVelocity convention: the velocity of the receiver's body relative to the other body's
        /// (self minus other), so a mover driving +X into a static wall reads +X and the wall reads -X. [verify]</summary>
        private static Collision MakeCollision(Collider self, Rigidbody selfBody, Collider other, Rigidbody otherBody,
                                               Pair p, bool withContacts)
        {
            var collision = new Collision();
            collision.collider = other;
            collision.rigidbody = otherBody;
            collision.relativeVelocity = VelocityOf(selfBody) - VelocityOf(otherBody);

            if (withContacts)
            {
                var points = new ContactPoint[p.Contacts.Count];
                for (int i = 0; i < points.Length; i++)
                {
                    PhysicsContact c = p.Contacts[i];
                    // Canonical Normal points from B towards A; the receiver is A on one side and B on the other.
                    Vector3 n = ReferenceEquals(self, c.A) ? c.Normal : -c.Normal;
                    ContactPoint cp = new ContactPoint();
                    cp.point = c.Point;
                    cp.normal = n;
                    cp.thisCollider = self;
                    cp.otherCollider = other;
                    cp.separation = c.Separation;
                    points[i] = cp;
                }
                collision.contacts = points;
            }
            return collision;
        }

        private static Vector3 VelocityOf(Rigidbody body)
        {
            return (object)body == null ? Vector3.zero : body.velocity;
        }

        private static void DeliverToSide(Collider self, Rigidbody body, string name, object arg)
        {
            GameObject go = (object)self == null ? null : self.gameObject;
            DeliverTo(go, name, arg);

            // Receivers: the collider's GameObject and, when different, the attached Rigidbody's GameObject. [verify]
            if ((object)body != null && !body.IsDestroyed)
            {
                GameObject bodyGo = body.gameObject;
                if (!ReferenceEquals(bodyGo, go)) DeliverTo(bodyGo, name, arg);
            }
        }

        private static void DeliverTo(GameObject go, string name, object arg)
        {
            if ((object)go == null || go.m_IsDestroyed || !go.activeInHierarchy) return;
            foreach (Component c in go.m_Components.ToArray())
            {
                MonoBehaviour mb = c as MonoBehaviour;
                if ((object)mb == null || mb.m_IsDestroyed) continue;
                // Disabled MonoBehaviours receive OnCollision*/OnTrigger* as well: the manual says
                // collision events are sent to disabled MonoBehaviours, so a script can be enabled
                // in response. Scripts on an inactive GameObject never receive them. [manual]
                // Messaging.CallByName catches and logs each handler's exception, so one throwing handler
                // does not stop the others. Zero-parameter handlers are called without the argument.
                object ignored;
                HandlerInvocations += Messaging.CallByName(mb, name, true, arg, false, out ignored);
            }
        }
    }
}
