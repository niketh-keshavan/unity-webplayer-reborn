// BepuPhysics v2 backend for the UnityEngine shim (issue #44, part 1).
// Mirrors PhysicsRegistry into a Bepu Simulation, answers Raycast/SphereCast/CheckSphere with Bepu's
// broadphase ray and sweep queries, and steps the solver once per fixed step.
// Single-threaded. Mapping of Unity fields to Bepu is documented in the PR body and next to each rule below.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuPhysics.Trees;
using BepuUtilities;
using BepuUtilities.Memory;
using UnityEngine;
using NVec3 = System.Numerics.Vector3;
using NQuat = System.Numerics.Quaternion;
using UVec3 = UnityEngine.Vector3;
using UQuat = UnityEngine.Quaternion;
using BBox = BepuPhysics.Collidables.Box;
using BSphere = BepuPhysics.Collidables.Sphere;
using BCapsule = BepuPhysics.Collidables.Capsule;
using BHull = BepuPhysics.Collidables.ConvexHull;
using BCompound = BepuPhysics.Collidables.Compound;
using BMeshShape = BepuPhysics.Collidables.Mesh;
using BTriangle = BepuPhysics.Collidables.Triangle;
using BCompoundBuilder = BepuPhysics.Collidables.CompoundBuilder;
using BCollidableRef = BepuPhysics.Collidables.CollidableReference;

namespace Uwp.Backend.Bepu
{
    internal sealed class BepuPhysicsBackend : IPhysicsBackend, IContactReporter, IDisposable
    {
        // ---- tuning (documented, not Unity values) ---------------------------------------------
        /// <summary>Bepu speculative contact margin for every body (world units).</summary>
        internal const float SpeculativeMargin = 0.1f;
        /// <summary>Radius of the placeholder sphere used for a Rigidbody that has no colliders.</summary>
        internal const float PhantomRadius = 0.01f;
        /// <summary>Position change (world units) below which a mirrored pose counts as unchanged.</summary>
        private const float PoseEpsilon = 1e-5f;
        /// <summary>Clamp for "infinite" query distances (Bepu needs a finite maximum t).</summary>
        private const float MaxQueryDistance = 100000f;
        private const float Eps = 1e-8f;
        private const float DefaultFriction = 0.6f;     // Unity's default PhysicMaterial friction
        private const float MaxRecoveryVelocity = 2f;
        /// <summary>Contacts are only reported when the colliders actually touch or penetrate. Bepu's
        /// speculative margin produces manifold points for pairs up to SpeculativeMargin apart; points
        /// separated by more than this tolerance are not reported as contacts.</summary>
        internal const float ContactDepthTolerance = 1e-3f;
        private static readonly SpringSettings Springs = new SpringSettings(30f, 1f);
        private const int VelocityIterations = 8;
        private const int SubstepCount = 1;

        private enum Kind { Static, Dynamic, Kinematic }
        private enum ShapeKind { Box, Sphere, Capsule, Hull, Mesh }

        /// <summary>Per-collider shape description in collider space. Kept small so it can be recomputed each sync.</summary>
        private struct ShapeDesc
        {
            public ShapeKind Kind;
            public NVec3 Dims;      // Box: full size. Sphere: x = radius. Capsule: x = radius, y = cylinder length.
            public NVec3 Center;    // collider-local center
            public NQuat AxisRot;   // rotates the shape's Y axis onto the collider's shape axis (capsules)
            public NVec3 Scale;     // lossy scale (hulls and meshes bake it into their points)
            public UnityEngine.Mesh Mesh;
        }

        /// <summary>One Bepu object: a static, or a body (dynamic or kinematic). Bodies hold one or more colliders.</summary>
        private sealed class Entry
        {
            public object Key;
            public Kind Kind;
            public bool IsBody;
            public StaticHandle StaticHandle;
            public BodyHandle BodyHandle;
            public TypedIndex Shape;
            /// <summary>Winding normals of a non-convex mesh, one per source triangle. Bepu triangles are one-sided, so
            /// each source triangle is stored twice (original and reversed); child index i maps to triangle i >> 1.
            /// Back faces are culled with these normals, as KinematicPhysicsBackend.RayHitsMesh does.</summary>
            public NVec3[] TriNormals;
            /// <summary>Colliders in Bepu child order. Length 0 for a Rigidbody with no colliders (phantom).</summary>
            public Collider[] Owners = Array.Empty<Collider>();
            /// <summary>Child shape origins in body space (dynamic: relative to the centre-of-mass origin).</summary>
            public NVec3[] ChildPositions = Array.Empty<NVec3>();
            /// <summary>Child shape orientations in body space (frame rotation * collider rotation * capsule axis).</summary>
            public NQuat[] ChildRotations = Array.Empty<NQuat>();
            /// <summary>Per-child bounding radius around the child shape origin (exact for boxes, spheres and
            /// capsules via the shape maths; used as the sweep hit and contact fallback for hulls and meshes).</summary>
            public float[] ChildBoundRadii = Array.Empty<float>();
            public Rigidbody Rb;
            public Transform Frame;
            /// <summary>Body origin offset in frame space (dynamic compound centre, or hull centre for single shapes).</summary>
            public NVec3 Offset;
            public long Fingerprint;
            public long InertiaKey;
            public float BaseMass = 1f;
            public BodyInertia BaseInertia;
            public NVec3 LastPosition;
            public NQuat LastOrientation;
        }

        private sealed class Desired
        {
            public object Key;
            public Kind Kind;
            public Rigidbody Rb;
            public Transform Frame;
            public Collider[] Owners;
        }

        private readonly BufferPool _pool = new BufferPool();
        private readonly Simulation _sim;
        private readonly Dictionary<object, Entry> _entries = new Dictionary<object, Entry>();
        private readonly Dictionary<int, Entry> _statics = new Dictionary<int, Entry>();
        private readonly Dictionary<int, Entry> _bodies = new Dictionary<int, Entry>();
        private readonly List<PhysicsContact> _contacts = new List<PhysicsContact>();
        private readonly List<Entry> _velocityDrivenKinematic = new List<Entry>();
        // Reused sync scratch: the rescan is O(registry) and must not allocate per query or step.
        private readonly List<Desired> _desiredList = new List<Desired>();
        private readonly Stack<Desired> _desiredPool = new Stack<Desired>();
        private readonly Dictionary<Rigidbody, List<Collider>> _rbOwners = new Dictionary<Rigidbody, List<Collider>>();
        private readonly List<Rigidbody> _rbOrder = new List<Rigidbody>();
        private readonly HashSet<object> _desiredKeys = new HashSet<object>();
        private readonly List<object> _staleEntries = new List<object>();
        private int _registryVersion;
        private bool _disposed;

        /// <summary>Number of Step calls that ran the simulation (tests and diagnostics).</summary>
        internal long StepCount { get; private set; }
        /// <summary>Number of dynamic body poses that changed during a Step (tests and diagnostics).</summary>
        internal long MovedBodyCount { get; private set; }
        /// <summary>Number of full registry rescans performed (tests and diagnostics).</summary>
        internal int RegistryScanCount { get; private set; }

        /// <summary>True after Dispose (tests and diagnostics).</summary>
        internal bool IsDisposed => _disposed;

        /// <summary>Number of solver constraints in the simulation (tests and diagnostics).</summary>
        internal int ConstraintCount => _sim.Solver.CountConstraints();

        public BepuPhysicsBackend()
        {
            _sim = Simulation.Create(_pool, new BepuNarrowPhase { Backend = this }, new BepuPoseIntegrator(),
                                     new SolveDescription(VelocityIterations, SubstepCount), null, null);
        }

        /// <summary>Number of Bepu statics and bodies currently mirrored (tests and diagnostics).</summary>
        internal int MirroredObjectCount => _entries.Count;

        // ---- IPhysicsBackend -------------------------------------------------------------------

        public void Sweep(Vector3 origin, Vector3 direction, float maxDistance, float radius,
                          int layerMask, Collider source, List<RaycastHit> hits)
        {
            float len = direction.magnitude;
            if (len < Eps || maxDistance < 0f) return;
            Sync();

            UVec3 dir = direction / len;
            float maxT = Math.Min(maxDistance, MaxQueryDistance);
            var ctx = new QueryContext { Backend = this, LayerMask = layerMask, Source = source, Origin = origin, Direction = dir, Hits = hits };

            NVec3 o = N(origin);
            NVec3 d = N(dir);
            if (radius <= 0f)
            {
                var handler = new RayHandler { Ctx = ctx };
                _sim.RayCast(o, d, maxT, _pool, ref handler, 0);
            }
            else
            {
                // Sphere sweep: velocity covers maxT, so the fraction t maps to distance t * maxT.
                var handler = new SweepHandler { Ctx = ctx, Scale = maxT };
                SweepShape(new BSphere(radius), o, d, maxT, ref handler);
            }
        }

        public void Overlap(Vector3 center, float radius, int layerMask, Collider source, List<Collider> results)
        {
            Sync();
            float r = Math.Max(radius, 1e-4f);
            var ctx = new QueryContext { Backend = this, LayerMask = layerMask, Source = source, Origin = center, Direction = UVec3.zero, Radius = r, Colliders = results };
            // A zero-velocity sphere sweep reports every shape it starts inside as a hit at t = 0.
            var zero = new SweepHandler { Ctx = ctx, Scale = 0f, Overlap = true };
            SweepShape(new BSphere(r), N(center), NVec3.Zero, 1f, ref zero);
        }

        public void Step(float dt)
        {
            if (dt <= 0f) return;
            Sync();
            StepCount++;

            UVec3 gravity = Physics.gravity;
            _velocityDrivenKinematic.Clear();
            foreach (Entry e in _entries.Values)
            {
                if (!e.IsBody) continue;
                if (e.Kind == Kind.Dynamic)
                {
                    // Rigidbody owns the velocity between steps; the solver result is written back below.
                    e.Rb.PrepareSimulatedVelocity(dt, gravity);
                    BodyReferenceOf(e).Velocity = new BodyVelocity(N(e.Rb.velocity), N(e.Rb.angularVelocity));
                }
                else if (e.Rb != null && Near(BodyPoseFromTransform(e), e.LastPosition, e.LastOrientation)
                         && (e.Rb.velocity != UVec3.zero || e.Rb.angularVelocity != UVec3.zero))
                {
                    // Unity 3.x/4.x integrates a kinematic Rigidbody's script-set velocity into the pose
                    // when the script did not teleport it (moving platforms, kinematic projectiles). The
                    // integrated pose is written back to the transform after the step; a script-set
                    // position wins on the next step (the transform pose no longer matches).
                    BodyReferenceOf(e).Velocity = new BodyVelocity(N(e.Rb.velocity), N(e.Rb.angularVelocity));
                    _velocityDrivenKinematic.Add(e);
                }
                else
                {
                    // Kinematic: the transform is authoritative. Drive the body with a velocity that reaches the
                    // transform pose in one step, so it pushes dynamic bodies it touches.
                    DriveKinematic(e, dt);
                }
            }

            _contacts.Clear();
            _sim.Timestep(dt, null);

            foreach (Entry e in _entries.Values)
            {
                if (!e.IsBody || e.Kind != Kind.Dynamic) continue;
                BodyReference body = BodyReferenceOf(e);
                RigidPose pose = body.Pose;
                BodyVelocity vel = body.Velocity;
                if ((pose.Position - e.LastPosition).LengthSquared() > PoseEpsilon * PoseEpsilon
                    || Math.Abs(NQuat.Dot(pose.Orientation, e.LastOrientation)) < 1f - 1e-6f)
                {
                    MovedBodyCount++;
                }
                // Body origin = frame origin + frame rotation * centre offset (see BuildBody).
                NVec3 framePos = pose.Position - Rotate(pose.Orientation, e.Offset);
                e.Frame.position = U(framePos);
                e.Frame.rotation = U(pose.Orientation);
                e.Rb.SetSimulatedVelocity(U(vel.Linear), U(vel.Angular));
                e.LastPosition = pose.Position;
                e.LastOrientation = pose.Orientation;
            }

            foreach (Entry e in _velocityDrivenKinematic)
            {
                BodyReference body = BodyReferenceOf(e);
                RigidPose pose = body.Pose;
                NVec3 framePos = pose.Position - Rotate(pose.Orientation, e.Offset);
                e.Frame.position = U(framePos);
                e.Frame.rotation = U(pose.Orientation);
                e.LastPosition = pose.Position;
                e.LastOrientation = pose.Orientation;
            }
        }

        // ---- IContactReporter ----------------------------------------------------------------

        /// <summary>Clears contacts and fills them with the contact points of the last Step. Only pairs
        /// that actually touch or penetrate are reported (separation within ContactDepthTolerance), for
        /// trigger and non-trigger pairs alike, so query-style consumers do not see speculative points.</summary>
        public void GetContacts(List<PhysicsContact> contacts)
        {
            contacts.Clear();
            contacts.AddRange(_contacts);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _sim.Dispose();
            _pool.Clear();
        }

        // ---- mirror sync -----------------------------------------------------------------------

        /// <summary>Brings the Bepu world in line with PhysicsRegistry and the transforms:
        /// adds new colliders/bodies, removes destroyed or disabled ones, rebuilds shapes when the shape
        /// description changes, and teleports statics and dynamic bodies whose transform moved.
        /// Kinematic bodies are not teleported here; Step drives them so they keep pushing (see DriveKinematic).
        /// The full rescan is skipped while PhysicsRegistry.Version is unchanged (nothing registered,
        /// destroyed, enabled/disabled, activated/deactivated or reshaped since the last sync), so
        /// query-heavy frames on an unchanged scene do not pay the O(registry) scan.</summary>
        internal void Sync()
        {
            PhysicsRegistry.PruneDestroyed();
            if (_registryVersion == PhysicsRegistry.Version)
            {
                return; // nothing the mirror cares about changed; poses of statics/dynamics only move with a dirty version
            }
            RegistryScanCount++;

            List<Desired> desired = BuildDesiredList();
            _desiredKeys.Clear();
            foreach (Desired d in desired) _desiredKeys.Add(d.Key);

            _staleEntries.Clear();
            foreach (object key in _entries.Keys)
            {
                if (!_desiredKeys.Contains(key)) _staleEntries.Add(key);
            }
            foreach (object key in _staleEntries)
            {
                Remove(_entries[key]);
            }

            foreach (Desired d in desired)
            {
                long fp = Fingerprint(d);
                Entry e;
                if (_entries.TryGetValue(d.Key, out e) && (e.Fingerprint != fp || e.Kind != d.Kind))
                {
                    Remove(e);
                    e = null;
                }

                if (e == null)
                {
                    Build(d, fp);
                }
                else
                {
                    Refresh(e);
                }
            }

            foreach (Desired d in desired) _desiredPool.Push(d);
            _registryVersion = PhysicsRegistry.Version;
        }

        private Desired RentDesired(object key, Kind kind, Rigidbody rb, Transform frame, Collider[] owners)
        {
            Desired d = _desiredPool.Count > 0 ? _desiredPool.Pop() : new Desired();
            d.Key = key;
            d.Kind = kind;
            d.Rb = rb;
            d.Frame = frame;
            d.Owners = owners;
            _desiredList.Add(d);
            return d;
        }

        private List<Desired> BuildDesiredList()
        {
            _desiredList.Clear();
            _rbOwners.Clear();
            _rbOrder.Clear();

            foreach (Rigidbody rb in PhysicsRegistry.Rigidbodies)
            {
                if (!RigidbodyLive(rb) || _rbOwners.ContainsKey(rb)) continue;
                _rbOwners[rb] = new List<Collider>();
                _rbOrder.Add(rb);
            }

            foreach (Collider c in PhysicsRegistry.Colliders)
            {
                if (!ColliderLive(c)) continue;
                Rigidbody rb = c.attachedRigidbody;
                bool nonConvexMesh = c is MeshCollider mc && !mc.convex;
                if (rb != null && _rbOwners.ContainsKey(rb))
                {
                    if (nonConvexMesh)
                    {
                        // Non-convex meshes cannot be compound children. They follow their transform as a kinematic body.
                        RentDesired(c, Kind.Kinematic, null, null, new Collider[] { c });
                    }
                    else
                    {
                        _rbOwners[rb].Add(c);
                    }
                }
                else if (c is CharacterController)
                {
                    RentDesired(c, Kind.Kinematic, null, null, new Collider[] { c });
                }
                else
                {
                    RentDesired(c, Kind.Static, null, null, new Collider[] { c });
                }
            }

            foreach (Rigidbody rb in _rbOrder)
            {
                RentDesired(rb, rb.isKinematic ? Kind.Kinematic : Kind.Dynamic, rb, rb.transform, _rbOwners[rb].ToArray());
            }

            return _desiredList;
        }

        private static bool RigidbodyLive(Rigidbody rb)
        {
            return (object)rb != null && !rb.IsDestroyed && rb.gameObject != null && rb.gameObject.activeInHierarchy;
        }

        private static bool ColliderLive(Collider c)
        {
            if ((object)c == null || c.IsDestroyed || !c.enabled) return false;
            if (c.gameObject == null || !c.gameObject.activeInHierarchy) return false;
            // Unity: a MeshCollider without triangles has no shape (Bepu cannot build an empty mesh).
            if (c is MeshCollider mc && (mc.sharedMesh == null || mc.sharedMesh.vertices == null || mc.sharedMesh.vertices.Length < 3))
            {
                return false;
            }
            return true;
        }

        private long Fingerprint(Desired d)
        {
            var h = new HashCode();
            h.Add((int)d.Kind);
            h.Add(d.Owners.Length);
            if (d.Frame != null) h.Add(RuntimeHelpers.GetHashCode(d.Frame));
            foreach (Collider c in d.Owners)
            {
                ShapeDesc s = Describe(c);
                h.Add(RuntimeHelpers.GetHashCode(c));
                h.Add(c.GetType().FullName);
                h.Add(c.enabled);
                h.Add(c.isTrigger);
                h.Add((int)s.Kind);
                AddVector(ref h, s.Dims);
                AddVector(ref h, s.Center);
                AddVector(ref h, s.Scale);
                h.Add(s.AxisRot.X.GetHashCode() ^ s.AxisRot.Y.GetHashCode() ^ s.AxisRot.Z.GetHashCode() ^ s.AxisRot.W.GetHashCode());
                if (s.Mesh != null) h.Add(RuntimeHelpers.GetHashCode(s.Mesh));
                if (d.Frame != null)
                {
                    // Child pose relative to the body frame: a change here changes the compound layout.
                    // Rotation is part of the layout too (a rotated child changes the compound shape).
                    NVec3 wp = N(c.transform.TransformPoint(UVec3.zero));
                    NQuat wr = N(c.transform.rotation);
                    NQuat fr = N(d.Frame.rotation);
                    NVec3 rel = Rotate(NQuat.Conjugate(fr), wp - N(d.Frame.position));
                    NQuat relRot = NQuat.Conjugate(fr) * wr;
                    AddVector(ref h, rel);
                    AddQuaternion(ref h, relRot);
                }
            }
            return h.ToHashCode();
        }

        private static void AddVector(ref HashCode h, NVec3 v)
        {
            h.Add(Quantize(v.X));
            h.Add(Quantize(v.Y));
            h.Add(Quantize(v.Z));
        }

        private static void AddQuaternion(ref HashCode h, NQuat q)
        {
            h.Add(Quantize(q.X));
            h.Add(Quantize(q.Y));
            h.Add(Quantize(q.Z));
            h.Add(Quantize(q.W));
        }

        private static int Quantize(float f) => (int)Math.Round(f * 1000f);

        private void Build(Desired d, long fingerprint)
        {
            var e = new Entry
            {
                Key = d.Key,
                Kind = d.Kind,
                Rb = d.Rb,
                Frame = d.Frame,
                Owners = d.Owners,
                Fingerprint = fingerprint,
                IsBody = d.Kind != Kind.Static,
            };

            if (!e.IsBody)
            {
                Collider c = e.Owners[0];
                ShapeDesc s = Describe(c);
                e.Shape = AddShape(s, out e.Offset, out e.TriNormals);
                RigidPose pose = StaticPose(c, s, e.Offset);
                e.StaticHandle = _sim.Statics.Add(new StaticDescription(pose, e.Shape));
                e.LastPosition = pose.Position;
                e.LastOrientation = pose.Orientation;
                _entries[d.Key] = e;
                _statics[e.StaticHandle.Value] = e;
                return;
            }

            if (e.Rb == null)
            {
                // Standalone kinematic body (CharacterController or a non-convex mesh with no compound).
                Collider c = e.Owners[0];
                ShapeDesc s = Describe(c);
                e.Shape = AddShape(s, out e.Offset, out e.TriNormals);
                RigidPose pose = StaticPose(c, s, e.Offset);
                AddBody(e, pose, default(BodyInertia), NVec3.Zero, NVec3.Zero);
                return;
            }

            BuildRigidbodyBody(e);
        }

        private void BuildRigidbodyBody(Entry e)
        {
            Rigidbody rb = e.Rb;
            NVec3 fp = N(e.Frame.position);
            NQuat fr = N(e.Frame.rotation);
            bool dynamic = e.Kind == Kind.Dynamic;
            float mass = Math.Max(rb.mass, 1e-5f);

            if (e.Owners.Length == 0)
            {
                // Rigidbody without colliders still falls under gravity. A tiny sphere stands in for it;
                // it has no owner, so queries and contacts ignore it.
                e.Shape = _sim.Shapes.Add(new BSphere(PhantomRadius));
                BodyInertia inertia = dynamic ? new BSphere(PhantomRadius).ComputeInertia(mass) : default(BodyInertia);
                e.BaseMass = mass;
                e.BaseInertia = inertia;
                AddBody(e, new RigidPose(fp, fr), inertia, NVec3.Zero, NVec3.Zero);
                return;
            }

            var builder = new BCompoundBuilder(_pool, _sim.Shapes, e.Owners.Length);
            float weight = mass / e.Owners.Length;
            var childPosePos = new NVec3[e.Owners.Length];
            var childPoseRot = new NQuat[e.Owners.Length];
            var childBound = new float[e.Owners.Length];
            for (int i = 0; i < e.Owners.Length; i++)
            {
                Collider c = e.Owners[i];
                ShapeDesc s = Describe(c);
                NVec3 wp = N(c.transform.TransformPoint(ToU(s.Center)));
                NQuat wr = N(c.transform.rotation) * s.AxisRot;
                NQuat invFr = NQuat.Conjugate(fr);
                // relPos is the child shape origin in frame space: the shape is already centred on the
                // collider's shape centre (s.Center for boxes/spheres/capsules, the hull centre for hulls).
                NVec3 relPos = Rotate(invFr, wp - fp);
                NQuat relRot = invFr * wr;
                RigidPose childPose;
                NVec3 hullOffset;
                AddChild(ref builder, s, relPos, relRot, weight, out childPose, out hullOffset);
                childPosePos[i] = childPose.Position;
                childPoseRot[i] = childPose.Orientation;
                childBound[i] = BoundRadius(s, hullOffset);
            }

            BodyInertia bodyInertia;
            NVec3 center = NVec3.Zero;
            Buffer<CompoundChild> children;
            if (dynamic)
            {
                builder.BuildDynamicCompound(out children, out bodyInertia, out center);
            }
            else
            {
                builder.BuildKinematicCompound(out children);
                bodyInertia = default(BodyInertia);
            }
            builder.Dispose();

            e.Shape = _sim.Shapes.Add(new BCompound(children));
            e.Offset = dynamic ? center : NVec3.Zero;
            e.BaseMass = mass;
            e.BaseInertia = bodyInertia;
            e.ChildPositions = new NVec3[childPosePos.Length];
            e.ChildRotations = new NQuat[childPoseRot.Length];
            e.ChildBoundRadii = childBound;
            for (int i = 0; i < childPosePos.Length; i++)
            {
                e.ChildPositions[i] = childPosePos[i] - e.Offset;
                e.ChildRotations[i] = childPoseRot[i];
            }

            RigidPose pose = new RigidPose(fp + Rotate(fr, e.Offset), fr);
            AddBody(e, pose, bodyInertia, N(rb.velocity), N(rb.angularVelocity));
            if (dynamic) UpdateInertia(e);
        }

        private void AddBody(Entry e, RigidPose pose, BodyInertia inertia, NVec3 linear, NVec3 angular)
        {
            var collidable = new CollidableDescription(e.Shape, SpeculativeMargin);
            // Sleep threshold below zero: bodies never sleep in Bepu. Unity's Rigidbody.Sleep() is mirrored by the shim.
            var activity = new BodyActivityDescription(-1f);
            BodyDescription desc = e.Kind == Kind.Dynamic
                ? BodyDescription.CreateDynamic(pose, new BodyVelocity(linear, angular), inertia, collidable, activity)
                : BodyDescription.CreateKinematic(pose, new BodyVelocity(linear, angular), collidable, activity);
            e.BodyHandle = _sim.Bodies.Add(desc);
            e.LastPosition = pose.Position;
            e.LastOrientation = pose.Orientation;
            _entries[e.Key] = e;
            _bodies[e.BodyHandle.Value] = e;
        }

        /// <summary>Applies mass, freezeRotation and per-axis rotation constraints as inverse mass/inertia.
        /// Bepu has no axis lock: frozen rotation axes get zero inverse inertia (exact for principal axes),
        /// frozen position axes are zeroed in velocity each step (Rigidbody.PrepareSimulatedVelocity).</summary>
        private void UpdateInertia(Entry e)
        {
            Rigidbody rb = e.Rb;
            float m = Math.Max(rb.mass, 1e-5f);
            long key = HashCode.Combine(BitConverter.SingleToInt32Bits(m), (int)rb.constraints);
            if (key == e.InertiaKey) return;

            float s = e.BaseMass / m;
            BodyInertia inertia = new BodyInertia();
            inertia.InverseMass = 1f / m;
            inertia.InverseInertiaTensor = ScaleInverseInertia(e.BaseInertia.InverseInertiaTensor, s, (int)rb.constraints);
            _sim.Bodies.SetLocalInertia(e.BodyHandle, inertia);
            e.InertiaKey = key;
        }

        private static Symmetric3x3 ScaleInverseInertia(Symmetric3x3 t, float s, int constraints)
        {
            const int FreezeRotX = 16, FreezeRotY = 32, FreezeRotZ = 64;
            bool fx = (constraints & FreezeRotX) != 0;
            bool fy = (constraints & FreezeRotY) != 0;
            bool fz = (constraints & FreezeRotZ) != 0;
            // Entry (i, j) is zeroed when either axis i or j is frozen; the diagonal is zero when its axis is frozen.
            var r = new Symmetric3x3
            {
                XX = fx ? 0f : t.XX * s,
                YX = fx || fy ? 0f : t.YX * s,
                YY = fy ? 0f : t.YY * s,
                ZX = fx || fz ? 0f : t.ZX * s,
                ZY = fy || fz ? 0f : t.ZY * s,
                ZZ = fz ? 0f : t.ZZ * s,
            };
            return r;
        }

        /// <summary>Refreshes a live entry: statics and dynamic bodies follow transform moves (teleport);
        /// inertia follows mass and constraints. Kinematic poses are left to DriveKinematic.</summary>
        private void Refresh(Entry e)
        {
            if (!e.IsBody)
            {
                Collider c = e.Owners[0];
                RigidPose pose = StaticPose(c, Describe(c), e.Offset);
                if (!Near(pose, e.LastPosition, e.LastOrientation))
                {
                    StaticDescription desc = new StaticDescription(pose, e.Shape);
                    _sim.Statics.ApplyDescription(e.StaticHandle, desc);
                    e.LastPosition = pose.Position;
                    e.LastOrientation = pose.Orientation;
                }
                return;
            }

            if (e.Kind == Kind.Dynamic && e.Rb != null)
            {
                RigidPose pose = BodyPoseFromTransform(e);
                if (!Near(pose, e.LastPosition, e.LastOrientation))
                {
                    BodyReferenceOf(e).Pose = pose; // teleport: velocity is kept
                    e.LastPosition = pose.Position;
                    e.LastOrientation = pose.Orientation;
                }
                UpdateInertia(e);
            }
        }

        private void DriveKinematic(Entry e, float dt)
        {
            RigidPose target = BodyPoseFromTransform(e);
            BodyReference body = BodyReferenceOf(e);
            RigidPose cur = body.Pose;
            NVec3 linear = (target.Position - cur.Position) / dt;

            NQuat dq = target.Orientation * NQuat.Conjugate(cur.Orientation);
            if (dq.W < 0f) dq = new NQuat(-dq.X, -dq.Y, -dq.Z, -dq.W);
            float w = Math.Clamp(dq.W, -1f, 1f);
            float angle = 2f * (float)Math.Acos(w);
            float sinHalf = (float)Math.Sqrt(Math.Max(0f, 1f - w * w));
            NVec3 angular = NVec3.Zero;
            if (sinHalf > 1e-6f)
            {
                NVec3 axis = new NVec3(dq.X, dq.Y, dq.Z) / sinHalf;
                angular = axis * (angle / dt);
            }
            body.Velocity = new BodyVelocity(linear, angular);
            e.LastPosition = cur.Position;
            e.LastOrientation = cur.Orientation;
        }

        private RigidPose BodyPoseFromTransform(Entry e)
        {
            if (e.Rb != null)
            {
                NVec3 fp = N(e.Frame.position);
                NQuat fr = N(e.Frame.rotation);
                return new RigidPose(fp + Rotate(fr, e.Offset), fr);
            }
            Collider c = e.Owners[0];
            return StaticPose(c, Describe(c), e.Offset);
        }

        private void Remove(Entry e)
        {
            if (e.IsBody)
            {
                _sim.Bodies.Remove(e.BodyHandle);
                _bodies.Remove(e.BodyHandle.Value);
            }
            else
            {
                _sim.Statics.Remove(e.StaticHandle);
                _statics.Remove(e.StaticHandle.Value);
            }
            _sim.Shapes.RecursivelyRemoveAndDispose(e.Shape, _pool);
            _entries.Remove(e.Key);
        }

        // ---- shapes ----------------------------------------------------------------------------

        /// <summary>Collider-space description of a collider's shape, using the same scale and centre rules as the
        /// query layer (BoxCollider: size * lossyScale; SphereCollider: radius * max scale; CapsuleCollider and
        /// CharacterController: radius * perpendicular scale, height * axis scale; MeshCollider: the mesh with lossyScale).</summary>
        private static ShapeDesc Describe(Collider c)
        {
            UVec3 ls = c.transform.lossyScale;
            float maxS = Math.Max(Math.Abs(ls.x), Math.Max(Math.Abs(ls.y), Math.Abs(ls.z)));
            var d = new ShapeDesc { Scale = N(ls), AxisRot = NQuat.Identity, Kind = ShapeKind.Box, Dims = new NVec3(1f, 1f, 1f) };

            if (c is BoxCollider box)
            {
                UVec3 size = UVec3.Scale(box.size, ls);
                d.Dims = N(new UVec3(Math.Abs(size.x), Math.Abs(size.y), Math.Abs(size.z)));
                d.Center = N(box.center);
            }
            else if (c is SphereCollider sphere)
            {
                d.Kind = ShapeKind.Sphere;
                d.Dims = new NVec3(sphere.radius * maxS, 0f, 0f);
                d.Center = N(sphere.center);
            }
            else if (c is CharacterController cc)
            {
                SetCapsule(ref d, cc.radius, cc.height, 1, ls, cc.center);
            }
            else if (c is CapsuleCollider cap)
            {
                SetCapsule(ref d, cap.radius, cap.height, cap.direction, ls, cap.center);
            }
            else if (c is MeshCollider mc)
            {
                d.Mesh = mc.sharedMesh;
                d.Kind = mc.convex ? ShapeKind.Hull : ShapeKind.Mesh;
                d.Center = NVec3.Zero;
            }
            else
            {
                // Unknown collider type: the shim's base collider is a unit box at the transform, unscaled.
                d.Scale = NVec3.One;
            }
            return d;
        }

        private static void SetCapsule(ref ShapeDesc d, float radius, float height, int direction, UVec3 ls, UVec3 center)
        {
            int dir = direction < 0 || direction > 2 ? 1 : direction;
            float sAxis = Math.Abs(dir == 0 ? ls.x : (dir == 1 ? ls.y : ls.z));
            float sPerp = 0f;
            for (int i = 0; i < 3; i++)
            {
                if (i == dir) continue;
                float si = Math.Abs(i == 0 ? ls.x : (i == 1 ? ls.y : ls.z));
                sPerp = Math.Max(sPerp, si);
            }
            float r = radius * sPerp;
            float half = Math.Max(0f, height * sAxis * 0.5f - r);
            d.Kind = ShapeKind.Capsule;
            d.Dims = new NVec3(r, 2f * half, 0f);
            d.Center = N(center);
            // Bepu capsules run along +Y. Map Y onto the Unity axis.
            if (dir == 0) d.AxisRot = NQuat.CreateFromAxisAngle(new NVec3(0f, 0f, 1f), -(float)Math.PI / 2f);
            else if (dir == 2) d.AxisRot = NQuat.CreateFromAxisAngle(new NVec3(1f, 0f, 0f), (float)Math.PI / 2f);
            else d.AxisRot = NQuat.Identity;
        }

        /// <summary>Adds the shape to the Bepu registry. Hull shapes return their centre offset: Bepu's hull is centred
        /// on its own points, so the body origin sits at offset (in shape space) from the centre of the hull.</summary>
        private TypedIndex AddShape(ShapeDesc s, out NVec3 offset, out NVec3[] triNormals)
        {
            offset = NVec3.Zero;
            triNormals = null;
            switch (s.Kind)
            {
                case ShapeKind.Sphere:
                    return _sim.Shapes.Add(new BSphere(Math.Max(s.Dims.X, 1e-4f)));
                case ShapeKind.Capsule:
                    return _sim.Shapes.Add(new BCapsule(Math.Max(s.Dims.X, 1e-4f), Math.Max(s.Dims.Y, 0f)));
                case ShapeKind.Hull:
                {
                    BHull hull = BuildHull(s, out offset);
                    return _sim.Shapes.Add(hull);
                }
                case ShapeKind.Mesh:
                {
                    BMeshShape mesh = BuildMesh(s, out triNormals, out _);
                    return _sim.Shapes.Add(mesh);
                }
                default:
                    return _sim.Shapes.Add(new BBox(Math.Max(s.Dims.X, 1e-4f), Math.Max(s.Dims.Y, 1e-4f), Math.Max(s.Dims.Z, 1e-4f)));
            }
        }

        /// <summary>Adds one compound child. relPos is the child shape origin in frame space (the collider's
        /// shape centre is already baked into it) and relRot the shape orientation in frame space. Hull
        /// shapes return their centre offset: Bepu's hull is centred on its own points, so the child shape
        /// origin sits at hullOffset (in shape space) from the collider's shape centre.</summary>
        private void AddChild(ref BCompoundBuilder builder, ShapeDesc s, NVec3 relPos, NQuat relRot, float weight,
                              out RigidPose childPose, out NVec3 hullOffset)
        {
            hullOffset = NVec3.Zero;
            switch (s.Kind)
            {
                case ShapeKind.Sphere:
                {
                    var shape = new BSphere(Math.Max(s.Dims.X, 1e-4f));
                    childPose = new RigidPose(relPos, relRot);
                    builder.Add(shape, childPose, weight);
                    break;
                }
                case ShapeKind.Capsule:
                {
                    var shape = new BCapsule(Math.Max(s.Dims.X, 1e-4f), Math.Max(s.Dims.Y, 0f));
                    childPose = new RigidPose(relPos, relRot);
                    builder.Add(shape, childPose, weight);
                    break;
                }
                case ShapeKind.Hull:
                {
                    BHull hull = BuildHull(s, out hullOffset);
                    childPose = new RigidPose(relPos + Rotate(relRot, hullOffset), relRot);
                    builder.Add(hull, childPose, weight);
                    break;
                }
                default:
                {
                    var shape = new BBox(Math.Max(s.Dims.X, 1e-4f), Math.Max(s.Dims.Y, 1e-4f), Math.Max(s.Dims.Z, 1e-4f));
                    childPose = new RigidPose(relPos, relRot);
                    builder.Add(shape, childPose, weight);
                    break;
                }
            }
        }

        /// <summary>Bounding radius of a child shape around its origin. Used to attribute sweep hits and
        /// contact points to a child collider when no exact shape test is used (hulls, meshes).</summary>
        private static float BoundRadius(ShapeDesc s, NVec3 hullOffset)
        {
            switch (s.Kind)
            {
                case ShapeKind.Sphere:
                    return Math.Max(s.Dims.X, 1e-4f);
                case ShapeKind.Capsule:
                    return Math.Max(s.Dims.Y, 0f) * 0.5f + Math.Max(s.Dims.X, 1e-4f);
                case ShapeKind.Box:
                    return s.Dims.Length() * 0.5f;
                default:
                {
                    float r = 0f;
                    Vector3[] verts = s.Mesh != null ? s.Mesh.vertices : Array.Empty<Vector3>();
                    for (int i = 0; i < verts.Length; i++)
                    {
                        NVec3 p = N(UVec3.Scale(verts[i], U(s.Scale))) - hullOffset;
                        r = Math.Max(r, p.Length());
                    }
                    return r;
                }
            }
        }

        private BHull BuildHull(ShapeDesc s, out NVec3 centre)
        {
            Vector3[] verts = s.Mesh.vertices;
            var points = new NVec3[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                points[i] = N(UVec3.Scale(verts[i], U(s.Scale)));
            }
            BHull hull;
            ConvexHullHelper.CreateShape(points, _pool, out centre, out hull);
            return hull;
        }

        private BMeshShape BuildMesh(ShapeDesc s, out NVec3[] triNormals, out int poolTakenLength)
        {
            UVec3[] verts = s.Mesh.vertices;
            var triList = new List<int>();
            for (int sm = 0; sm < s.Mesh.subMeshCount; sm++)
            {
                int[] tris = s.Mesh.GetTriangles(sm);
                if (tris != null) triList.AddRange(tris);
            }
            // First pass: count the triangles with in-range indices. The mesh shape returns the buffer it
            // was given to the pool by size class, so the take must be the exact number of stored triangles.
            int valid = 0;
            for (int i = 0; i + 2 < triList.Count; i += 3)
            {
                if ((uint)triList[i] < (uint)verts.Length && (uint)triList[i + 1] < (uint)verts.Length
                    && (uint)triList[i + 2] < (uint)verts.Length) valid++;
            }
            int take = Math.Max(valid * 2, 2);
            poolTakenLength = take;
            Buffer<BTriangle> buffer;
            _pool.Take(take, out buffer);
            var normals = new List<NVec3>(valid + 1);
            int used = 0;
            for (int i = 0; i + 2 < triList.Count; i += 3)
            {
                int i0 = triList[i], i1 = triList[i + 1], i2 = triList[i + 2];
                if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                // Bepu applies the scale; the winding normal is taken from the scaled points, so a mirrored
                // transform flips the front face the same way the query layer does.
                NVec3 a = N(UVec3.Scale(verts[i0], U(s.Scale)));
                NVec3 b = N(UVec3.Scale(verts[i1], U(s.Scale)));
                NVec3 c = N(UVec3.Scale(verts[i2], U(s.Scale)));
                NVec3 p0 = N(verts[i0]), p1 = N(verts[i1]), p2 = N(verts[i2]);
                buffer[2 * used] = new BTriangle(p0, p1, p2);
                buffer[2 * used + 1] = new BTriangle(p0, p2, p1);
                NVec3 n = NVec3.Cross(b - a, c - a);
                float len = n.Length();
                normals.Add(len > Eps ? n / len : NVec3.Zero);
                used++;
            }
            if (used == 0)
            {
                // No valid triangle: a degenerate placeholder that never passes the normal check (zero normal).
                buffer[0] = new BTriangle(NVec3.Zero, NVec3.Zero, NVec3.Zero);
                buffer[1] = new BTriangle(NVec3.Zero, NVec3.Zero, NVec3.Zero);
                normals.Add(NVec3.Zero);
            }
            triNormals = normals.ToArray();
            // The mesh shape owns the buffer handed to it and returns it to the pool by size class, so the
            // slice given to it must be exactly what was taken.
            return new BMeshShape(buffer, s.Scale, _pool);
        }

        /// <summary>Test hook: builds a mesh shape for a raw UnityEngine.Mesh and returns the exact length
        /// taken from the BufferPool (exposes the skipped-triangle slice discipline to tests).</summary>
        internal int MeshPoolTakeLengthForTest(UnityEngine.Mesh mesh)
        {
            var s = new ShapeDesc { Kind = ShapeKind.Mesh, Mesh = mesh, Scale = NVec3.One };
            BMeshShape shape = BuildMesh(s, out _, out int taken);
            _sim.Shapes.RecursivelyRemoveAndDispose(_sim.Shapes.Add(shape), _pool);
            return taken;
        }

        /// <summary>World pose of a collider's shape origin. Statics and standalone bodies use this directly.</summary>
        private static RigidPose StaticPose(Collider c, ShapeDesc s, NVec3 offset)
        {
            NVec3 p = N(c.transform.TransformPoint(ToU(s.Center)));
            NQuat r = N(c.transform.rotation) * s.AxisRot;
            return new RigidPose(p + Rotate(r, offset), r);
        }

        // ---- queries ---------------------------------------------------------------------------

        private sealed class QueryContext
        {
            public BepuPhysicsBackend Backend;
            public int LayerMask;
            public Collider Source;
            public Vector3 Origin;
            public Vector3 Direction;
            public float Radius;
            public List<RaycastHit> Hits;
            public List<Collider> Colliders;
        }

        private struct RayHandler : IRayHitHandler
        {
            public QueryContext Ctx;

            public bool AllowTest(BCollidableRef collidable)
            {
                return Ctx.Backend.AllowQuery(collidable, 0, Ctx.LayerMask, Ctx.Source);
            }

            public bool AllowTest(BCollidableRef collidable, int childIndex)
            {
                return Ctx.Backend.AllowQuery(collidable, childIndex, Ctx.LayerMask, Ctx.Source);
            }

            public void OnRayHit(in RayData ray, ref float maximumT, float t, NVec3 normal, BCollidableRef collidable, int childIndex)
            {
                Collider owner = Ctx.Backend.OwnerOf(collidable, childIndex);
                if (owner == null) return;
                Vector3 hitNormal = U(normal);
                NVec3[] tri = Ctx.Backend.TriNormalsOf(collidable);
                int triIndex = childIndex >> 1;
                if (tri != null && triIndex >= 0 && triIndex < tri.Length)
                {
                    // Mesh triangle: back faces are culled, matching KinematicPhysicsBackend.RayHitsMesh; the
                    // front face's winding normal is reported (it faces the ray origin).
                    // Stored normals are in scaled local space; the pose is the owner's transform rotation.
                    NVec3 n = Rotate(N(owner.transform.rotation), tri[triIndex]);
                    if (n == NVec3.Zero) return;
                    if (NVec3.Dot(n, N(Ctx.Direction)) > 0f) return;
                    hitNormal = U(n);
                }
                AddHit(Ctx, owner, t, Ctx.Origin + Ctx.Direction * t, hitNormal);
            }
        }

        private struct SweepHandler : ISweepHitHandler
        {
            public QueryContext Ctx;
            public float Scale;
            public bool Overlap;

            public bool AllowTest(BCollidableRef collidable)
            {
                return Ctx.Backend.AllowQuery(collidable, 0, Ctx.LayerMask, Ctx.Source);
            }

            public bool AllowTest(BCollidableRef collidable, int childIndex)
            {
                return Ctx.Backend.AllowQuery(collidable, childIndex, Ctx.LayerMask, Ctx.Source);
            }

            public void OnHit(ref float maximumT, float t, NVec3 hitLocation, NVec3 hitNormal, BCollidableRef collidable)
            {
                // ISweepHitHandler carries no child index, so attribute the hit to the compound child
                // whose shape is nearest the reported hit location (single-collider bodies resolve directly).
                Collider owner = Ctx.Backend.ChildAt(collidable, hitLocation);
                if (owner == null || Overlap) return;
                AddHit(Ctx, owner, t * Scale, U(hitLocation), U(hitNormal));
            }

            public void OnHitAtZeroT(ref float maximumT, BCollidableRef collidable)
            {
                if (Overlap)
                {
                    Ctx.Backend.CollectOverlappingChildren(collidable, Ctx);
                    return;
                }
                Collider owner = Ctx.Backend.ChildAt(collidable, N(Ctx.Origin));
                if (owner == null) return;
                AddHit(Ctx, owner, 0f, Ctx.Origin, -Ctx.Direction);
            }
        }

        private static void AddHit(QueryContext ctx, Collider owner, float distance, Vector3 point, Vector3 normal)
        {
            if (ctx.Hits == null) return;
            RaycastHit h = new RaycastHit();
            h.point = point;
            h.normal = normal;
            h.distance = distance;
            h.collider = owner;
            h.transform = owner.transform;
            if (owner.attachedRigidbody != null) h.rigidbody = owner.attachedRigidbody;
            ctx.Hits.Add(h);
        }

        private void SweepShape<TShape>(TShape shape, NVec3 origin, NVec3 dir, float maxT, ref SweepHandler handler)
            where TShape : unmanaged, IConvexShape
        {
            RigidPose pose = new RigidPose(origin, NQuat.Identity);
            BodyVelocity velocity = new BodyVelocity(dir * maxT, NVec3.Zero);
            _sim.Sweep(shape, pose, velocity, 1f, _pool, ref handler);
        }

        /// <summary>Capsule sweep from segment p0..p1 along direction, using a real Bepu capsule shape.
        /// Same conventions as Sweep: unsorted hits, source excluded, ignore rules applied.</summary>
        public void SweepCapsule(Vector3 p0, Vector3 p1, float radius, Vector3 direction, float maxDistance,
                                 int layerMask, Collider source, List<RaycastHit> hits)
        {
            float len = direction.magnitude;
            if (len < Eps || maxDistance < 0f) return;
            Sync();
            UVec3 dir = direction / len;
            float maxT = Math.Min(maxDistance, MaxQueryDistance);
            UVec3 seg = p1 - p0;
            float segLen = seg.magnitude;
            UVec3 mid = (p0 + p1) * 0.5f;
            NQuat axisRot = segLen < Eps ? NQuat.Identity : FromYTo(N(seg / segLen));
            var ctx = new QueryContext { Backend = this, LayerMask = layerMask, Source = source, Origin = p0, Direction = dir, Hits = hits };
            var handler = new SweepHandler { Ctx = ctx, Scale = maxT };
            var capsule = new BCapsule(Math.Max(radius, 1e-4f), Math.Max(segLen, 0f));
            RigidPose pose = new RigidPose(N(mid), axisRot);
            BodyVelocity velocity = new BodyVelocity(N(dir) * maxT, NVec3.Zero);
            _sim.Sweep(capsule, pose, velocity, 1f, _pool, ref handler);
        }

        /// <summary>Lookup from a Bepu collidable to the owning collider, or null for phantoms and unknown handles.
        /// For compound bodies the child index selects the child collider; for single-collider bodies it is 0.</summary>
        internal Collider OwnerOf(BCollidableRef c, int childIndex)
        {
            Entry e = EntryOf(c);
            if (e == null || e.Owners.Length == 0) return null;
            int i = e.Owners.Length == 1 ? 0 : Math.Clamp(childIndex, 0, e.Owners.Length - 1);
            return e.Owners[i];
        }

        /// <summary>Resolves the child collider nearest a world point (the hit location of a sweep, or a contact
        /// point). Single-collider bodies and statics resolve directly; compounds use the child's world shape.</summary>
        internal Collider ChildAt(BCollidableRef c, NVec3 worldPoint)
        {
            Entry e = EntryOf(c);
            if (e == null || e.Owners.Length == 0) return null;
            if (e.Owners.Length == 1) return e.Owners[0];
            BodyReference body = BodyReferenceOf(e);
            RigidPose bodyPose = body.Pose;
            Collider best = e.Owners[0];
            float bestDistance = float.MaxValue;
            for (int i = 0; i < e.Owners.Length; i++)
            {
                RigidPose childPose = ChildWorldPose(e, i, bodyPose);
                float d = SurfaceDistance(e.Owners[i], childPose, worldPoint, e.ChildBoundRadii[i]);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = e.Owners[i];
                }
            }
            return best;
        }

        /// <summary>Fills an OverlapSphere result for one collidable: compounds report each child collider
        /// that overlaps the query sphere (with the per-child query filters applied), not just the first owner.</summary>
        private void CollectOverlappingChildren(BCollidableRef c, QueryContext ctx)
        {
            Entry e = EntryOf(c);
            if (e == null || e.Owners.Length == 0) return;
            if (e.Owners.Length == 1)
            {
                AddOverlapResult(ctx, e.Owners[0]);
                return;
            }
            RigidPose bodyPose = BodyReferenceOf(e).Pose;
            NVec3 center = N(ctx.Origin);
            for (int i = 0; i < e.Owners.Length; i++)
            {
                if (!AllowQuery(c, i, ctx.LayerMask, ctx.Source)) continue;
                RigidPose childPose = ChildWorldPose(e, i, bodyPose);
                if (OutsideDistance(e.Owners[i], childPose, center, e.ChildBoundRadii[i]) < ctx.Radius)
                {
                    AddOverlapResult(ctx, e.Owners[i]);
                }
            }
        }

        private static void AddOverlapResult(QueryContext ctx, Collider owner)
        {
            if (ctx.Colliders == null) return;
            if (!ctx.Colliders.Contains(owner)) ctx.Colliders.Add(owner);
        }

        private static RigidPose ChildWorldPose(Entry e, int i, RigidPose bodyPose)
        {
            return new RigidPose(
                bodyPose.Position + Rotate(bodyPose.Orientation, e.ChildPositions[i]),
                bodyPose.Orientation * e.ChildRotations[i]);
        }

        /// <summary>Signed distance from a point to a child shape's surface: negative when inside. Hulls and
        /// meshes fall back to their bounding radius around the shape origin.</summary>
        private static float SurfaceDistance(Collider c, RigidPose pose, NVec3 point, float boundRadius)
        {
            ShapeDesc s = Describe(c);
            switch (s.Kind)
            {
                case ShapeKind.Sphere:
                    return (point - pose.Position).Length() - Math.Max(s.Dims.X, 1e-4f);
                case ShapeKind.Capsule:
                    return DistanceToSegment(point, pose, s.Dims) - Math.Max(s.Dims.X, 1e-4f);
                case ShapeKind.Box:
                {
                    NVec3 local = Rotate(NQuat.Conjugate(pose.Orientation), point - pose.Position);
                    float dx = Math.Abs(local.X) - Math.Max(s.Dims.X * 0.5f, 1e-4f);
                    float dy = Math.Abs(local.Y) - Math.Max(s.Dims.Y * 0.5f, 1e-4f);
                    float dz = Math.Abs(local.Z) - Math.Max(s.Dims.Z * 0.5f, 1e-4f);
                    float outside = NVec3.Max(new NVec3(dx, dy, dz), NVec3.Zero).Length();
                    return outside > 0f ? outside : Math.Max(Math.Max(dx, dy), dz);
                }
                default:
                    return (point - pose.Position).Length() - boundRadius;
            }
        }

        /// <summary>Distance from a point to a child shape's surface, clamped to zero when inside.</summary>
        private static float OutsideDistance(Collider c, RigidPose pose, NVec3 point, float boundRadius)
        {
            ShapeDesc s = Describe(c);
            switch (s.Kind)
            {
                case ShapeKind.Sphere:
                    return Math.Max(0f, (point - pose.Position).Length() - Math.Max(s.Dims.X, 1e-4f));
                case ShapeKind.Capsule:
                    return Math.Max(0f, DistanceToSegment(point, pose, s.Dims) - Math.Max(s.Dims.X, 1e-4f));
                case ShapeKind.Box:
                {
                    NVec3 local = Rotate(NQuat.Conjugate(pose.Orientation), point - pose.Position);
                    float dx = Math.Abs(local.X) - Math.Max(s.Dims.X * 0.5f, 1e-4f);
                    float dy = Math.Abs(local.Y) - Math.Max(s.Dims.Y * 0.5f, 1e-4f);
                    float dz = Math.Abs(local.Z) - Math.Max(s.Dims.Z * 0.5f, 1e-4f);
                    return NVec3.Max(new NVec3(dx, dy, dz), NVec3.Zero).Length();
                }
                default:
                    return Math.Max(0f, (point - pose.Position).Length() - boundRadius);
            }
        }

        private static float DistanceToSegment(NVec3 p, RigidPose pose, NVec3 dims)
        {
            NVec3 axis = Rotate(pose.Orientation, new NVec3(0f, 1f, 0f));
            float half = Math.Max(dims.Y, 0f) * 0.5f;
            NVec3 a = pose.Position - axis * half;
            NVec3 pa = p - a;
            NVec3 ba = axis * (half * 2f);
            float t = Math.Clamp(NVec3.Dot(pa, ba) / Math.Max(ba.LengthSquared(), 1e-12f), 0f, 1f);
            return (pa - ba * t).Length();
        }

        internal NVec3[] TriNormalsOf(BCollidableRef c)
        {
            Entry e = EntryOf(c);
            return e?.TriNormals;
        }

        private Entry EntryOf(BCollidableRef c)
        {
            Entry e;
            if (c.Mobility == CollidableMobility.Static)
            {
                return _statics.TryGetValue(c.StaticHandle.Value, out e) ? e : null;
            }
            return _bodies.TryGetValue(c.BodyHandle.Value, out e) ? e : null;
        }

        internal bool AllowQuery(BCollidableRef c, int childIndex, int layerMask, Collider source)
        {
            Collider owner = OwnerOf(c, childIndex);
            if (owner == null || owner == source) return false;
            return Accept(owner, layerMask, source);
        }

        /// <summary>Same filter as KinematicPhysicsBackend.Accept: destroyed, disabled, inactive, layer mask,
        /// queriesHitTriggers, Physics.IgnoreLayerCollision and IgnoreCollision.</summary>
        private static bool Accept(Collider c, int layerMask, Collider source)
        {
            if ((object)c == null || c.IsDestroyed) return false;
            if (!c.enabled) return false;
            if (c.gameObject != null && !c.gameObject.activeInHierarchy) return false;
            if (!Physics.queriesHitTriggers && c.isTrigger) return false;
            if (c is MeshCollider mc && mc.sharedMesh == null) return false;
            int layer = c.gameObject != null ? c.gameObject.layer : 0;
            if ((layerMask & (1 << layer)) == 0) return false;
            if (source != null)
            {
                int srcLayer = source.gameObject != null ? source.gameObject.layer : 0;
                if (PhysicsRegistry.GetLayerIgnore(srcLayer, layer)) return false;
                if (PhysicsRegistry.IsIgnored(source, c)) return false;
            }
            return true;
        }

        // ---- contacts --------------------------------------------------------------------------

        /// <summary>Owns a static/static pair check, phantom bodies and the pair filters for pairs that
        /// involve no compound (Bepu runs no child-level callback for those). Compound pairs pass here and
        /// are filtered per child pair in AllowPair below.</summary>
        internal bool AllowPair(BCollidableRef a, BCollidableRef b)
        {
            Entry ea = EntryOf(a), eb = EntryOf(b);
            if (ea == null || eb == null) return false;
            if (ea.Owners.Length == 0 || eb.Owners.Length == 0) return false; // phantoms never collide
            if (ea.Kind == Kind.Static && eb.Kind == Kind.Static) return false; // Bepu never generates these anyway
            if (ea.Owners.Length == 1 && eb.Owners.Length == 1)
            {
                // Without a compound on either side, no child-level filter runs: apply the pair filters here.
                return PairAllowed(ea, eb, ea.Owners[0], eb.Owners[0]);
            }
            return true;
        }

        /// <summary>Narrowphase child-pair filter: drops trigger-trigger pairs and pairs Unity would not
        /// collide (static/kinematic pairs without a trigger), plus Physics.IgnoreCollision and layer ignores.</summary>
        internal bool AllowPair(BCollidableRef a, BCollidableRef b, int childA, int childB)
        {
            Collider oa = OwnerOf(a, childA);
            Collider ob = OwnerOf(b, childB);
            if (oa == null || ob == null || oa == ob) return false;
            return PairAllowed(EntryOf(a), EntryOf(b), oa, ob);
        }

        private static bool PairAllowed(Entry ea, Entry eb, Collider oa, Collider ob)
        {
            // Unity 3.x/4.x sends no collision messages for static/kinematic pairs, but does send trigger
            // messages for kinematic+trigger and kinematic+kinematic trigger pairs, so those still report.
            bool trigger = oa.isTrigger || ob.isTrigger;
            if (ea.Kind != Kind.Dynamic && eb.Kind != Kind.Dynamic && !trigger) return false;
            if (oa.isTrigger && ob.isTrigger) return false;
            int la = oa.gameObject != null ? oa.gameObject.layer : 0;
            int lb = ob.gameObject != null ? ob.gameObject.layer : 0;
            if (PhysicsRegistry.IsIgnored(oa, ob)) return false;
            if (PhysicsRegistry.GetLayerIgnore(la, lb)) return false;
            return true;
        }

        /// <summary>Child-level manifold (compound pairs): sets the pair's material and returns whether the
        /// child pair should join the pair-level reduction. Trigger children return false (no solver
        /// constraint) and record their contacts here, because the pair-level callback never sees them.
        /// Non-trigger children record nothing; their contacts are recorded once at pair level.</summary>
        internal bool ConfigureManifold(CollidablePair pair, int childA, int childB, ref ConvexContactManifold manifold,
                                        out PairMaterialProperties material)
        {
            Collider oa = OwnerOf(pair.A, childA);
            Collider ob = OwnerOf(pair.B, childB);
            material = PairMaterial(oa, ob);
            if (oa == null || ob == null) return false;
            if (!oa.isTrigger && !ob.isTrigger) return true;

            // Trigger child pair: offsets are relative to the child shape pose here.
            NVec3 originA = ChildShapeOriginOf(pair.A, childA);
            for (int i = 0; i < manifold.Count; i++)
            {
                manifold.GetContact(i, out NVec3 offset, out NVec3 normal, out float depth, out int featureId);
                if (depth < -ContactDepthTolerance) continue; // speculative: not actually touching
                RecordContact(oa, ob, originA + offset, normal, depth);
            }
            return false;
        }

        /// <summary>Pair-level manifold: sets the pair's material and records the manifold's contacts once.
        /// Bepu defines the pair-level offsets relative to the collidable's pose position (its nonconvex
        /// reduction moves compound child offsets into parent space before this callback), so the contact
        /// origin is the pose position without any child offset. Each contact is attributed to the child
        /// collider nearest its point.</summary>
        internal bool ConfigureManifoldPair<TManifold>(CollidablePair pair, ref TManifold manifold,
                                                       out PairMaterialProperties material)
            where TManifold : unmanaged, IContactManifold<TManifold>
        {
            Collider oa = OwnerOf(pair.A, 0);
            Collider ob = OwnerOf(pair.B, 0);
            material = PairMaterial(oa, ob);
            if (oa == null || ob == null) return false;

            // A solver constraint needs a dynamic body on one side, and never involves a trigger. Trigger-ness
            // is read from every contact's collider, speculative ones included: skipping speculative contacts
            // first made an approaching trigger pair look solid for the step before it touched.
            Entry ea = EntryOf(pair.A), eb = EntryOf(pair.B);
            bool solid = ea != null && eb != null && (ea.Kind == Kind.Dynamic || eb.Kind == Kind.Dynamic);
            if ((ea != null && ea.Owners.Length == 1 && oa.isTrigger) || (eb != null && eb.Owners.Length == 1 && ob.isTrigger))
            {
                solid = false;
            }

            NVec3 originA = PosePositionOf(pair.A);
            for (int i = 0; i < manifold.Count; i++)
            {
                manifold.GetContact(i, out NVec3 offset, out NVec3 normal, out float depth, out int featureId);
                NVec3 point = originA + offset;
                Collider ca = ChildAt(pair.A, point) ?? oa;
                Collider cb = ChildAt(pair.B, point) ?? ob;
                if (ca.isTrigger || cb.isTrigger) solid = false;
                if (depth < -ContactDepthTolerance) continue; // speculative: not actually touching, not reported
                RecordContact(ca, cb, point, normal, depth);
            }
            return solid;
        }

        private void RecordContact(Collider a, Collider b, NVec3 point, NVec3 normal, float depth)
        {
            // Bepu's manifold normal already points from B towards A (verified by Contacts_NormalPointsFromBTowardsA).
            _contacts.Add(new PhysicsContact
            {
                A = a,
                B = b,
                Point = U(point),
                Normal = U(normal),
                Separation = -depth,
            });
        }

        private static PairMaterialProperties PairMaterial(Collider oa, Collider ob)
        {
            float fa = oa != null && oa.sharedMaterial != null ? oa.sharedMaterial.dynamicFriction : DefaultFriction;
            float fb = ob != null && ob.sharedMaterial != null ? ob.sharedMaterial.dynamicFriction : DefaultFriction;
            // Unity's default combine mode is Average.
            return new PairMaterialProperties((fa + fb) * 0.5f, MaxRecoveryVelocity, Springs);
        }

        /// <summary>World pose of a compound child's shape origin: body pose + the child's body-space pose.
        /// Child-level manifold offsets are relative to the child shape pose, so this is their origin.</summary>
        private NVec3 ChildShapeOriginOf(BCollidableRef c, int childIndex)
        {
            Entry e = EntryOf(c);
            if (e == null) return NVec3.Zero;
            if (c.Mobility == CollidableMobility.Static)
            {
                return _sim.Statics[c.StaticHandle].Pose.Position;
            }
            RigidPose pose = BodyReferenceOf(e).Pose;
            int i = e.ChildPositions.Length == 0 ? -1 : Math.Clamp(childIndex, 0, e.ChildPositions.Length - 1);
            NVec3 local = i >= 0 ? e.ChildPositions[i] : NVec3.Zero;
            return pose.Position + Rotate(pose.Orientation, local);
        }

        /// <summary>Position of a collidable's pose: static pose for statics, body pose for bodies.</summary>
        private NVec3 PosePositionOf(BCollidableRef c)
        {
            Entry e = EntryOf(c);
            if (e == null) return NVec3.Zero;
            if (c.Mobility == CollidableMobility.Static)
            {
                return _sim.Statics[c.StaticHandle].Pose.Position;
            }
            return BodyReferenceOf(e).Pose.Position;
        }

        // ---- helpers ---------------------------------------------------------------------------

        private BodyReference BodyReferenceOf(Entry e)
        {
            return _sim.Bodies.GetBodyReference(e.BodyHandle);
        }

        private static bool Near(RigidPose pose, NVec3 lastPos, NQuat lastRot)
        {
            if ((pose.Position - lastPos).LengthSquared() > PoseEpsilon * PoseEpsilon) return false;
            float dot = Math.Abs(NQuat.Dot(pose.Orientation, lastRot));
            return dot > 1f - 1e-6f;
        }

        private static NVec3 Rotate(NQuat q, NVec3 v) => NVec3.Transform(v, q);

        private static NQuat FromYTo(NVec3 axis)
        {
            NVec3 y = new NVec3(0f, 1f, 0f);
            float dot = Math.Clamp(NVec3.Dot(y, axis), -1f, 1f);
            if (dot > 1f - 1e-6f) return NQuat.Identity;
            if (dot < -1f + 1e-6f) return NQuat.CreateFromAxisAngle(new NVec3(1f, 0f, 0f), (float)Math.PI);
            NVec3 cross = NVec3.Cross(y, axis);
            return NQuat.Normalize(new NQuat(cross.X, cross.Y, cross.Z, 1f + dot));
        }

        private static NVec3 N(UVec3 v) => new NVec3(v.x, v.y, v.z);
        private static UVec3 U(NVec3 v) => new UVec3(v.X, v.Y, v.Z);
        private static NQuat N(UQuat q) => new NQuat(q.x, q.y, q.z, q.w);
        private static UQuat U(NQuat q) => new UQuat(q.X, q.Y, q.Z, q.W);
        private static UVec3 ToU(NVec3 v) => new UVec3(v.X, v.Y, v.Z);
    }
}
