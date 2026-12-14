using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine.Internal;
using Xunit;

namespace UnityEngine.Tests
{
    // ---- test-only behaviours and assets ----

    public class CoreProbe : MonoBehaviour
    {
        public static readonly List<CoreProbe> Awoken = new List<CoreProbe>();
        public int Enables, Disables, Starts, Updates, LateUpdates, FixedUpdates, Destroys, Pings, Received, Steps;
        public object LastArg;

        void Awake() { Awoken.Add(this); }
        void OnEnable() { Enables++; }
        void OnDisable() { Disables++; }
        void Start() { Starts++; }
        void Update() { Updates++; }
        void LateUpdate() { LateUpdates++; }
        void FixedUpdate() { FixedUpdates++; }
        void OnDestroy() { Destroys++; }
        public void Ping() { Pings++; }
        public void Receive(object o) { LastArg = o; Received++; }

        public IEnumerator Stepper()
        {
            Steps = 1;
            yield return null;
            Steps = 2;
            yield return new WaitForSeconds(0.5f);
            Steps = 3;
        }

        public IEnumerator Forever()
        {
            while (true)
            {
                Steps++;
                yield return null;
            }
        }

        public IEnumerator WaitOn(AsyncOperation op)
        {
            yield return op;
            Steps = 99;
        }

        public IEnumerator Nested()
        {
            Steps = 1;
            yield return Stepper();
            Steps = 10;
        }
    }

    [RequireComponent(typeof(BoxCollider))]
    public class CoreNeedsCollider : MonoBehaviour { }

    public class CoreAsset : ScriptableObject
    {
        public int Value;
    }

    public class CoreTests : IDisposable
    {
        private readonly PhysicsTestCleanup _cleanup = new PhysicsTestCleanup();

        public void Dispose() => _cleanup.Dispose();

        /// <summary>Signatures for the core types, decoded from the games' MemberRefs (audit list).</summary>
        private static readonly string[] AuditedSignatures =
        {
        @"!!0 UnityEngine.Component::GetComponent()",
        @"!!0 UnityEngine.Component::GetComponentInChildren()",
        @"!!0 UnityEngine.GameObject::AddComponent()",
        @"!!0 UnityEngine.GameObject::GetComponent()",
        @"!!0 UnityEngine.GameObject::GetComponentInChildren()",
        @"!!0[] UnityEngine.Component::GetComponents()",
        @"!!0[] UnityEngine.Component::GetComponentsInChildren()",
        @"!!0[] UnityEngine.GameObject::GetComponentsInChildren()",
        @"Boolean UnityEngine.AsyncOperation::get_isDone()",
        @"Boolean UnityEngine.Behaviour::get_enabled()",
        @"Boolean UnityEngine.GameObject::get_active()",
        @"Boolean UnityEngine.GameObject::get_activeInHierarchy()",
        @"Boolean UnityEngine.GameObject::get_activeSelf()",
        @"Int32 UnityEngine.GameObject::get_layer()",
        @"Int32 UnityEngine.Object::GetHashCode()",
        @"Int32 UnityEngine.Object::GetInstanceID()",
        @"Int32 UnityEngine.Transform::get_childCount()",
        @"Int32 UnityEngine.Transform::GetChildCount()",
        @"static Boolean UnityEngine.Object::op_Equality(UnityEngine.Object, UnityEngine.Object)",
        @"static Boolean UnityEngine.Object::op_Implicit(UnityEngine.Object)",
        @"static Boolean UnityEngine.Object::op_Inequality(UnityEngine.Object, UnityEngine.Object)",
        @"static Boolean UnityEngine.TrackedReference::op_Equality(UnityEngine.TrackedReference, UnityEngine.TrackedReference)",
        @"static Boolean UnityEngine.TrackedReference::op_Inequality(UnityEngine.TrackedReference, UnityEngine.TrackedReference)",
        @"static UnityEngine.AsyncOperation UnityEngine.Resources::UnloadUnusedAssets()",
        @"static UnityEngine.GameObject UnityEngine.GameObject::CreatePrimitive(UnityEngine.PrimitiveType)",
        @"static UnityEngine.GameObject UnityEngine.GameObject::Find(String)",
        @"static UnityEngine.GameObject UnityEngine.GameObject::FindWithTag(String)",
        @"static UnityEngine.GameObject[] UnityEngine.GameObject::FindGameObjectsWithTag(String)",
        @"static UnityEngine.Object UnityEngine.Object::FindObjectOfType(System.Type)",
        @"static UnityEngine.Object UnityEngine.Object::Instantiate(UnityEngine.Object, UnityEngine.Vector3, UnityEngine.Quaternion)",
        @"static UnityEngine.Object UnityEngine.Object::Instantiate(UnityEngine.Object)",
        @"static UnityEngine.Object UnityEngine.Resources::Load(String, System.Type)",
        @"static UnityEngine.Object UnityEngine.Resources::Load(String)",
        @"static UnityEngine.Object[] UnityEngine.Object::FindObjectsOfType(System.Type)",
        @"static UnityEngine.Object[] UnityEngine.Object::FindSceneObjectsOfType(System.Type)",
        @"static Void UnityEngine.MonoBehaviour::print(Object)",
        @"static Void UnityEngine.Object::Destroy(UnityEngine.Object, Single)",
        @"static Void UnityEngine.Object::Destroy(UnityEngine.Object)",
        @"static Void UnityEngine.Object::DestroyImmediate(UnityEngine.Object)",
        @"static Void UnityEngine.Object::DestroyObject(UnityEngine.Object)",
        @"static Void UnityEngine.Object::DontDestroyOnLoad(UnityEngine.Object)",
        @"String UnityEngine.Component::get_tag()",
        @"String UnityEngine.GameObject::get_tag()",
        @"String UnityEngine.Object::get_name()",
        @"String UnityEngine.Object::ToString()",
        @"System.Collections.IEnumerator UnityEngine.Transform::GetEnumerator()",
        @"UnityEngine.Animation UnityEngine.Component::get_animation()",
        @"UnityEngine.Animation UnityEngine.GameObject::get_animation()",
        @"UnityEngine.AudioSource UnityEngine.Component::get_audio()",
        @"UnityEngine.AudioSource UnityEngine.GameObject::get_audio()",
        @"UnityEngine.Camera UnityEngine.Component::get_camera()",
        @"UnityEngine.Camera UnityEngine.GameObject::get_camera()",
        @"UnityEngine.Collider UnityEngine.Component::get_collider()",
        @"UnityEngine.Collider UnityEngine.GameObject::get_collider()",
        @"UnityEngine.Component UnityEngine.Component::GetComponent(String)",
        @"UnityEngine.Component UnityEngine.Component::GetComponent(System.Type)",
        @"UnityEngine.Component UnityEngine.Component::GetComponentInChildren(System.Type)",
        @"UnityEngine.Component UnityEngine.GameObject::AddComponent(String)",
        @"UnityEngine.Component UnityEngine.GameObject::AddComponent(System.Type)",
        @"UnityEngine.Component UnityEngine.GameObject::GetComponent(System.Type)",
        @"UnityEngine.Component[] UnityEngine.Component::GetComponentsInChildren(System.Type)",
        @"UnityEngine.Coroutine UnityEngine.MonoBehaviour::StartCoroutine_Auto(System.Collections.IEnumerator)",
        @"UnityEngine.Coroutine UnityEngine.MonoBehaviour::StartCoroutine(String, Object)",
        @"UnityEngine.Coroutine UnityEngine.MonoBehaviour::StartCoroutine(String)",
        @"UnityEngine.Coroutine UnityEngine.MonoBehaviour::StartCoroutine(System.Collections.IEnumerator)",
        @"UnityEngine.GameObject UnityEngine.Component::get_gameObject()",
        @"UnityEngine.GameObject UnityEngine.GameObject::get_gameObject()",
        @"UnityEngine.GUIText UnityEngine.Component::get_guiText()",
        @"UnityEngine.GUIText UnityEngine.GameObject::get_guiText()",
        @"UnityEngine.Matrix4x4 UnityEngine.Transform::get_localToWorldMatrix()",
        @"UnityEngine.Matrix4x4 UnityEngine.Transform::get_worldToLocalMatrix()",
        @"UnityEngine.ParticleEmitter UnityEngine.Component::get_particleEmitter()",
        @"UnityEngine.ParticleEmitter UnityEngine.GameObject::get_particleEmitter()",
        @"UnityEngine.Quaternion UnityEngine.Transform::get_localRotation()",
        @"UnityEngine.Quaternion UnityEngine.Transform::get_rotation()",
        @"UnityEngine.Renderer UnityEngine.Component::get_renderer()",
        @"UnityEngine.Renderer UnityEngine.GameObject::get_renderer()",
        @"UnityEngine.Rigidbody UnityEngine.Component::get_rigidbody()",
        @"UnityEngine.Transform UnityEngine.Component::get_transform()",
        @"UnityEngine.Transform UnityEngine.GameObject::get_transform()",
        @"UnityEngine.Transform UnityEngine.Transform::Find(String)",
        @"UnityEngine.Transform UnityEngine.Transform::FindChild(String)",
        @"UnityEngine.Transform UnityEngine.Transform::get_parent()",
        @"UnityEngine.Transform UnityEngine.Transform::GetChild(Int32)",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_eulerAngles()",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_forward()",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_localEulerAngles()",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_localPosition()",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_localScale()",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_lossyScale()",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_position()",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_right()",
        @"UnityEngine.Vector3 UnityEngine.Transform::get_up()",
        @"UnityEngine.Vector3 UnityEngine.Transform::InverseTransformDirection(UnityEngine.Vector3)",
        @"UnityEngine.Vector3 UnityEngine.Transform::InverseTransformPoint(UnityEngine.Vector3)",
        @"UnityEngine.Vector3 UnityEngine.Transform::TransformDirection(UnityEngine.Vector3)",
        @"UnityEngine.Vector3 UnityEngine.Transform::TransformPoint(UnityEngine.Vector3)",
        @"Void UnityEngine.AddComponentMenu::.ctor(String)",
        @"Void UnityEngine.Behaviour::set_enabled(Boolean)",
        @"Void UnityEngine.Component::SendMessage(String, UnityEngine.SendMessageOptions)",
        @"Void UnityEngine.Component::SendMessage(String)",
        @"Void UnityEngine.ExecuteInEditMode::.ctor()",
        @"Void UnityEngine.GameObject::.ctor()",
        @"Void UnityEngine.GameObject::.ctor(String, System.Type[])",
        @"Void UnityEngine.GameObject::.ctor(String)",
        @"Void UnityEngine.GameObject::BroadcastMessage(String)",
        @"Void UnityEngine.GameObject::SampleAnimation(UnityEngine.AnimationClip, Single)",
        @"Void UnityEngine.GameObject::SendMessage(String, Object, UnityEngine.SendMessageOptions)",
        @"Void UnityEngine.GameObject::SendMessage(String, UnityEngine.SendMessageOptions)",
        @"Void UnityEngine.GameObject::SendMessage(String)",
        @"Void UnityEngine.GameObject::SendMessageUpwards(String, Object, UnityEngine.SendMessageOptions)",
        @"Void UnityEngine.GameObject::set_active(Boolean)",
        @"Void UnityEngine.GameObject::set_layer(Int32)",
        @"Void UnityEngine.GameObject::SetActive(Boolean)",
        @"Void UnityEngine.GameObject::SetActiveRecursively(Boolean)",
        @"Void UnityEngine.HideInInspector::.ctor()",
        @"Void UnityEngine.MonoBehaviour::.ctor()",
        @"Void UnityEngine.MonoBehaviour::Invoke(String, Single)",
        @"Void UnityEngine.MonoBehaviour::StopCoroutine(String)",
        @"Void UnityEngine.Object::set_hideFlags(UnityEngine.HideFlags)",
        @"Void UnityEngine.Object::set_name(String)",
        @"Void UnityEngine.RequireComponent::.ctor(System.Type)",
        @"Void UnityEngine.SerializeField::.ctor()",
        @"Void UnityEngine.Transform::DetachChildren()",
        @"Void UnityEngine.Transform::LookAt(UnityEngine.Transform)",
        @"Void UnityEngine.Transform::Rotate(Single, Single, Single)",
        @"Void UnityEngine.Transform::Rotate(UnityEngine.Vector3, Single, UnityEngine.Space)",
        @"Void UnityEngine.Transform::Rotate(UnityEngine.Vector3, Single)",
        @"Void UnityEngine.Transform::RotateAround(UnityEngine.Vector3, UnityEngine.Vector3, Single)",
        @"Void UnityEngine.Transform::set_eulerAngles(UnityEngine.Vector3)",
        @"Void UnityEngine.Transform::set_forward(UnityEngine.Vector3)",
        @"Void UnityEngine.Transform::set_localEulerAngles(UnityEngine.Vector3)",
        @"Void UnityEngine.Transform::set_localPosition(UnityEngine.Vector3)",
        @"Void UnityEngine.Transform::set_localRotation(UnityEngine.Quaternion)",
        @"Void UnityEngine.Transform::set_localScale(UnityEngine.Vector3)",
        @"Void UnityEngine.Transform::set_parent(UnityEngine.Transform)",
        @"Void UnityEngine.Transform::set_position(UnityEngine.Vector3)",
        @"Void UnityEngine.Transform::set_rotation(UnityEngine.Quaternion)",
        @"Void UnityEngine.Transform::set_up(UnityEngine.Vector3)",
        @"Void UnityEngine.WaitForEndOfFrame::.ctor()",
        @"Void UnityEngine.WaitForSeconds::.ctor(Single)"
        };

        private static readonly Regex SigPattern = new Regex(@"^(static )?(.+?) (UnityEngine\.[\w.]+)::(\.ctor|[^(]+)\((.*)\)$");

        public CoreTests()
        {
            Scheduler.Reset();
        }

        // ---------- signature coverage ----------

        private static string NormType(string t)
        {
            t = t.Trim();
            bool byRef = t.StartsWith("ref ");
            if (byRef) t = t.Substring(4).Trim();
            string suffix = "";
            while (t.EndsWith("[]"))
            {
                suffix += "[]";
                t = t.Substring(0, t.Length - 2);
            }
            switch (t)
            {
                case "Void": t = "System.Void"; break;
                case "Single": t = "System.Single"; break;
                case "Int32": t = "System.Int32"; break;
                case "Boolean": t = "System.Boolean"; break;
                case "String": t = "System.String"; break;
                case "Object": t = "System.Object"; break;
            }
            return (byRef ? "ref " : "") + t + suffix;
        }

        private static string TypeName(Type t)
        {
            bool byRef = t.IsByRef;
            if (byRef) t = t.GetElementType();
            string suffix = "";
            while (t.IsArray)
            {
                suffix += "[]";
                t = t.GetElementType();
            }
            string core = t.IsGenericParameter ? "!!" + t.GenericParameterPosition : t.FullName;
            return (byRef ? "ref " : "") + core + suffix;
        }

        private static bool ParamsMatch(ParameterInfo[] ps, string[] want)
        {
            if (ps.Length != want.Length) return false;
            for (int i = 0; i < ps.Length; i++)
            {
                if (TypeName(ps[i].ParameterType) != want[i]) return false;
            }
            return true;
        }

        /// <summary>Returns null when the audited signature is implemented, otherwise a description.</summary>
        private static string CheckSignature(Assembly asm, string sig)
        {
            Match m = SigPattern.Match(sig);
            if (!m.Success) return "unparsed: " + sig;
            bool isStatic = m.Groups[1].Success;
            string ret = NormType(m.Groups[2].Value);
            Type owner = asm.GetType(m.Groups[3].Value);
            if (owner == null) return "missing type: " + sig;
            string member = m.Groups[4].Value;
            string[] want = m.Groups[5].Value.Length == 0
                ? new string[0]
                : m.Groups[5].Value.Split(',').Select(NormType).ToArray();

            if (member == ".ctor")
            {
                foreach (ConstructorInfo c in owner.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    if (ParamsMatch(c.GetParameters(), want)) return null;
                }
                return "missing ctor: " + sig;
            }

            const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            const BindingFlags inherited = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            foreach (BindingFlags flags in new[] { declared, inherited })
            {
                foreach (MethodInfo mi in owner.GetMethods(flags))
                {
                    if (mi.Name != member || mi.IsStatic != isStatic) continue;
                    if (NormType(TypeName(mi.ReturnType)) != ret) continue;
                    if (ParamsMatch(mi.GetParameters(), want)) return null;
                }
            }
            return "missing: " + sig;
        }

        [Fact]
        public void AuditedSignaturesForCoreTypesAreAllImplemented()
        {
            Assembly asm = typeof(Object).Assembly;
            var missing = AuditedSignatures.Select(s => CheckSignature(asm, s)).Where(r => r != null).ToList();
            Assert.True(missing.Count == 0, missing.Count + " of " + AuditedSignatures.Length + " missing:\n" + string.Join("\n", missing));
        }

        // ---------- helpers ----------

        private static void AssertNear(Vector3 expected, Vector3 actual, float tolerance = 1e-3f)
        {
            Assert.True(Vector3.Distance(expected, actual) < tolerance, "expected " + expected + " but was " + actual);
        }

        // ---------- object model ----------

        [Fact]
        public void DestroyedObjectsCompareEqualToNull()
        {
            var go = new GameObject("doomed");
            Assert.True(go != null);
            Assert.True((bool)go);
            Object.DestroyImmediate(go);
            Assert.True(go == null);
            Assert.False((bool)go);
            Assert.True(go.IsDestroyed);
        }

        [Fact]
        public void DestroyIsDeferredUntilTick()
        {
            var go = new GameObject("later");
            Object.Destroy(go);
            Assert.True(go != null);
            Scheduler.Tick(0f);
            Assert.True(go == null);
        }

        [Fact]
        public void DestroyWithDelayWaitsForScheduler()
        {
            var go = new GameObject("delayed");
            Object.Destroy(go, 1f);
            Scheduler.Tick(0.5f);
            Assert.True(go != null);
            Scheduler.Tick(0.6f);
            Assert.True(go == null);
        }

        [Fact]
        public void NamesIdsAndToString()
        {
            var a = new GameObject("alpha");
            var b = new GameObject("beta");
            Assert.Equal("alpha", a.name);
            Assert.Equal("alpha", a.ToString());
            Assert.NotEqual(0, a.GetInstanceID());
            Assert.NotEqual(a.GetInstanceID(), b.GetInstanceID());
            Assert.Equal(a.GetInstanceID(), a.GetHashCode());
            Assert.Equal("GameObject", new GameObject().name);
        }

        [Fact]
        public void DestroyingParentDestroysChildrenAndComponents()
        {
            var root = new GameObject("r");
            var p = root.AddComponent<CoreProbe>();
            var child = new GameObject("c");
            child.transform.parent = root.transform;
            var q = child.AddComponent<CoreProbe>();

            Object.DestroyImmediate(root);

            Assert.True(child == null);
            Assert.True(p == null);
            Assert.True(q == null);
            Assert.Equal(1, p.Destroys);
            Assert.Equal(1, q.Destroys);
        }

        [Fact]
        public void FindFamilyLocatesActiveObjectsByNameAndTag()
        {
            var root = new GameObject("FindRoot");
            var kid = new GameObject("Kid");
            kid.transform.parent = root.transform;

            Assert.Same(root, GameObject.Find("FindRoot"));
            Assert.Same(kid, GameObject.Find("FindRoot/Kid"));

            root.tag = "CoreTagTest";
            Assert.Same(root, GameObject.FindWithTag("CoreTagTest"));
            Assert.Single(GameObject.FindGameObjectsWithTag("CoreTagTest"));

            root.SetActive(false);
            Assert.Null(GameObject.Find("FindRoot"));
            Assert.Null(GameObject.FindWithTag("CoreTagTest"));
        }

        [Fact]
        public void FindObjectsOfTypeReturnsLiveComponents()
        {
            var go = new GameObject("finder", typeof(CoreProbe));
            var p = go.GetComponent<CoreProbe>();
            Assert.Contains(p, Object.FindObjectsOfType<CoreProbe>());
            Assert.NotNull(Object.FindObjectOfType<CoreProbe>());
        }

        [Fact]
        public void ScriptableObjectsAreAssetsNotSceneObjects()
        {
            var asset = ScriptableObject.CreateInstance<CoreAsset>();
            Assert.NotNull(asset);
            Assert.Equal("CoreAsset", asset.name);
            Assert.DoesNotContain(asset, Object.FindSceneObjectsOfType(typeof(CoreAsset)));
            Assert.Contains(asset, Object.FindObjectsOfType(typeof(CoreAsset)));
        }

        [Fact]
        public void ResourcesLoadUsesHookAndCaches()
        {
            var asset = ScriptableObject.CreateInstance<CoreAsset>();
            asset.name = "loaded";
            Resources.LoadHook = (path, type) => path == "data/x" && type.IsInstanceOfType(asset) ? asset : null;
            try
            {
                Assert.Same(asset, Resources.Load("data/x"));
                Assert.Same(asset, Resources.Load<CoreAsset>("data/x"));
                Assert.Null(Resources.Load("missing"));
            }
            finally
            {
                Resources.LoadHook = null;
                Resources.UnloadUnusedAssets();
            }
        }

        [Fact]
        public void AddComponentMenuAttributeKeepsMenuPath()
        {
            Assert.Equal("Scripts/Probe", new AddComponentMenu("Scripts/Probe").componentMenu);
        }

        // ---------- components and messages ----------

        [Fact]
        public void GetComponentFamilyMatchesTypeAndName()
        {
            var go = new GameObject("probe", typeof(CoreProbe));
            Assert.NotNull(go.GetComponent<CoreProbe>());
            Assert.NotNull(go.GetComponent("CoreProbe"));
            Assert.NotNull(go.GetComponent(typeof(CoreProbe)));
            Assert.Same(go.transform, go.GetComponent<Transform>());
            Assert.Equal(2, go.GetComponents<Component>().Length);
            Assert.Same(go.GetComponent<CoreProbe>(), go.transform.GetComponent<CoreProbe>());
        }

        [Fact]
        public void RequireComponentAddsRequiredTypes()
        {
            var go = new GameObject("req");
            go.AddComponent<CoreNeedsCollider>();
            Assert.NotNull(go.GetComponent<BoxCollider>());
        }

        [Fact]
        public void CreatePrimitiveAddsStubComponents()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Assert.Equal("Cube", cube.name);
            Assert.NotNull(cube.GetComponent<MeshFilter>());
            Assert.NotNull(cube.GetComponent<MeshRenderer>());
            Assert.NotNull(cube.GetComponent<BoxCollider>());
        }

        [Fact]
        public void LifecycleRunsAwakeEnableStartUpdateInOrder()
        {
            var go = new GameObject("life");
            var p = go.AddComponent<CoreProbe>();
            Assert.Contains(p, CoreProbe.Awoken);
            Assert.Equal(1, p.Enables);
            Assert.Equal(0, p.Starts);

            Scheduler.Tick(0.016f);
            Assert.Equal(1, p.Starts);
            Assert.Equal(1, p.Updates);
            Assert.Equal(1, p.LateUpdates);

            Scheduler.FixedTick();
            Assert.Equal(1, p.FixedUpdates);
        }

        [Fact]
        public void DeactivatingRunsOnDisableAndReactivatingRunsOnEnable()
        {
            var go = new GameObject("toggle");
            var p = go.AddComponent<CoreProbe>();
            go.SetActive(false);
            Assert.Equal(1, p.Disables);
            Assert.False(go.activeInHierarchy);
            go.SetActive(true);
            Assert.Equal(2, p.Enables);

            p.enabled = false;
            Assert.Equal(2, p.Disables);
            p.enabled = true;
            Assert.Equal(3, p.Enables);
        }

        [Fact]
        public void SendMessageFamilyReachesTheRightObjects()
        {
            var root = new GameObject("root");
            var a = root.AddComponent<CoreProbe>();
            var kid = new GameObject("kid");
            kid.transform.parent = root.transform;
            var b = kid.AddComponent<CoreProbe>();

            root.BroadcastMessage("Ping");
            Assert.Equal(1, a.Pings);
            Assert.Equal(1, b.Pings);

            b.SendMessageUpwards("Ping");
            Assert.Equal(2, b.Pings);
            Assert.Equal(2, a.Pings);

            root.SendMessage("Receive", 42);
            Assert.Equal(42, a.LastArg);
            Assert.Equal(0, b.Received);

            root.SendMessage("NoSuchMessage");
        }

        // ---------- coroutines and invoke ----------

        [Fact]
        public void CoroutinesResumeOnNullAndWaitForSeconds()
        {
            var go = new GameObject("co");
            var p = go.AddComponent<CoreProbe>();
            p.StartCoroutine(p.Stepper());
            Assert.Equal(1, p.Steps);

            Scheduler.Tick(0.016f);
            Assert.Equal(2, p.Steps);
            Scheduler.Tick(0.3f);
            Assert.Equal(2, p.Steps);
            Scheduler.Tick(0.3f);
            Assert.Equal(3, p.Steps);
        }

        [Fact]
        public void NestedCoroutinesRunToCompletion()
        {
            var go = new GameObject("nested");
            var p = go.AddComponent<CoreProbe>();
            p.StartCoroutine(p.Nested());
            Scheduler.Tick(0.016f);
            Scheduler.Tick(1.0f);
            Assert.Equal(10, p.Steps);
        }

        [Fact]
        public void AsyncOperationYieldWaitsForIsDone()
        {
            var go = new GameObject("async");
            var p = go.AddComponent<CoreProbe>();
            bool ready = false;
            var op = new AsyncOperation();
            op.Attach(() => ready);
            p.StartCoroutine(p.WaitOn(op));

            Scheduler.Tick(0.016f);
            Assert.Equal(0, p.Steps);
            ready = true;
            Scheduler.Tick(0.016f);
            Assert.Equal(99, p.Steps);
        }

        [Fact]
        public void DeactivationStopsCoroutines()
        {
            var go = new GameObject("stopper");
            var p = go.AddComponent<CoreProbe>();
            Coroutine c = p.StartCoroutine(p.Forever());
            Scheduler.Tick(0.016f);
            Assert.True(p.Steps > 0);

            go.SetActive(false);
            Assert.True(c.Finished);
            int before = p.Steps;
            Scheduler.Tick(0.016f);
            Assert.Equal(before, p.Steps);
        }

        [Fact]
        public void StartCoroutineOnInactiveObjectReturnsNull()
        {
            var go = new GameObject("inactive");
            var p = go.AddComponent<CoreProbe>();
            go.SetActive(false);
            Assert.Null(p.StartCoroutine(p.Stepper()));
        }

        [Fact]
        public void InvokeFiresOnceAfterDelay()
        {
            var p = new GameObject("inv").AddComponent<CoreProbe>();
            p.Invoke("Ping", 0.5f);
            Assert.True(p.IsInvoking("Ping"));
            Scheduler.Tick(0.3f);
            Assert.Equal(0, p.Pings);
            Scheduler.Tick(0.3f);
            Assert.Equal(1, p.Pings);
            Assert.False(p.IsInvoking());
        }

        [Fact]
        public void InvokeRepeatingFiresUntilCancelled()
        {
            var p = new GameObject("rep").AddComponent<CoreProbe>();
            p.InvokeRepeating("Ping", 0.5f, 1f);
            Scheduler.Tick(0.5f);
            Assert.Equal(1, p.Pings);
            Scheduler.Tick(1.0f);
            Assert.Equal(2, p.Pings);
            Assert.True(p.IsInvoking("Ping"));
            p.CancelInvoke();
            Assert.False(p.IsInvoking());
            Scheduler.Tick(5f);
            Assert.Equal(2, p.Pings);
        }

        // ---------- transforms ----------

        [Fact]
        public void ChildPositionsComposeThroughParents()
        {
            var parent = new GameObject("parent").transform;
            parent.position = new Vector3(10, 0, 0);
            var child = new GameObject("child").transform;
            child.parent = parent;
            child.localPosition = new Vector3(1, 0, 0);

            AssertNear(new Vector3(11, 0, 0), child.position);
            Assert.Equal(1, parent.childCount);
            Assert.Same(parent, child.root);
            Assert.Same(child, parent.Find("child"));
            Assert.True(child.IsChildOf(parent));

            parent.eulerAngles = new Vector3(0, 90, 0);
            AssertNear(new Vector3(10, 0, -1), child.position);
        }

        [Fact]
        public void SetParentWorldStaysKeepsWorldPosition()
        {
            var p = new GameObject("p").transform;
            p.localScale = new Vector3(2, 2, 2);
            var c = new GameObject("c").transform;
            c.position = new Vector3(5, 0, 0);

            c.SetParent(p, true);

            AssertNear(new Vector3(5, 0, 0), c.position);
            AssertNear(new Vector3(2.5f, 0, 0), c.localPosition);
        }

        [Fact]
        public void LookAtAndSelfTranslationUseLocalAxes()
        {
            var t = new GameObject("look").transform;
            t.position = Vector3.zero;
            t.LookAt(new Vector3(0, 0, 5));
            AssertNear(Vector3.forward, t.forward);

            t.rotation = Quaternion.Euler(0, 90, 0);
            t.position = Vector3.zero;
            t.Translate(Vector3.forward, Space.Self);
            AssertNear(new Vector3(1, 0, 0), t.position);
        }

        [Fact]
        public void TranslateWithoutSpaceDefaultsToSelf()
        {
            // Issue #219. Unity docs for Transform.Translate: "If relativeTo is left out or set to Space.Self the
            // movement is applied relative to the transform's local axes."
            var t = new GameObject("translate-default").transform;
            t.rotation = Quaternion.Euler(0, 90, 0);
            t.position = new Vector3(1, 2, 3);
            t.Translate(new Vector3(0, 0, -10));
            AssertNear(new Vector3(-9, 2, 3), t.position, 1e-4f);

            t.position = new Vector3(1, 2, 3);
            t.Translate(0, 0, -10);
            AssertNear(new Vector3(-9, 2, 3), t.position, 1e-4f);

            // Space.World stays world-relative.
            t.position = new Vector3(1, 2, 3);
            t.Translate(0, 0, -10, Space.World);
            AssertNear(new Vector3(1, 2, -7), t.position, 1e-4f);
        }

        [Fact]
        public void TransformPointRoundTripsThroughInverse()
        {
            var t = new GameObject("rt").transform;
            t.position = new Vector3(3, -2, 7);
            t.localScale = new Vector3(2, 1, 4);
            t.eulerAngles = new Vector3(0, 30, 0);
            Vector3 local = new Vector3(0.5f, 1f, -0.25f);
            Vector3 world = t.TransformPoint(local);
            AssertNear(local, t.InverseTransformPoint(world), 1e-3f);
        }

        [Fact]
        public void DetachChildrenKeepsWorldPositions()
        {
            var parent = new GameObject("dp").transform;
            parent.position = new Vector3(4, 0, 0);
            var child = new GameObject("dc").transform;
            child.parent = parent;
            child.localPosition = new Vector3(1, 0, 0);

            parent.DetachChildren();

            Assert.Equal(0, parent.childCount);
            Assert.Null(child.parent);
            AssertNear(new Vector3(5, 0, 0), child.position);
        }

        // ---------- instantiate ----------

        [Fact]
        public void InstantiateDeepClonesHierarchyAndComponents()
        {
            var prefab = new GameObject("Prefab");
            prefab.transform.localPosition = new Vector3(1, 2, 3);
            var arm = new GameObject("Arm");
            arm.transform.parent = prefab.transform;
            var probe = arm.AddComponent<CoreProbe>();
            probe.Pings = 5;

            var clone = (GameObject)Object.Instantiate(prefab, new Vector3(10, 0, 0), Quaternion.identity);

            Assert.NotSame(prefab, clone);
            Assert.Equal("Prefab (Clone)", clone.name); // root name gets the suffix; children keep theirs
            AssertNear(new Vector3(10, 0, 0), clone.transform.position);
            AssertNear(new Vector3(1, 2, 3), prefab.transform.position);
            Assert.Equal(1, clone.transform.childCount);

            GameObject cloneArm = clone.transform.GetChild(0).gameObject;
            Assert.Equal("Arm", cloneArm.name);
            CoreProbe cloneProbe = cloneArm.GetComponent<CoreProbe>();
            Assert.NotSame(probe, cloneProbe);
            Assert.Equal(5, cloneProbe.Pings);
            Assert.Contains(cloneProbe, CoreProbe.Awoken);
        }

        [Fact]
        public void InstantiateRejectsNull()
        {
            Assert.Throws<ArgumentException>(() => Object.Instantiate(null));
        }

        [Fact]
        public void UnityExceptionCarriesMessage()
        {
            var ex = new UnityException("boom", new InvalidOperationException("inner"));
            Assert.Equal("boom", ex.Message);
            Assert.IsType<InvalidOperationException>(ex.InnerException);
        }

        [Fact]
        public void AsyncOperationReportsProgressAndCompletion()
        {
            var op = new AsyncOperation();
            Assert.False(op.isDone);
            Assert.Equal(0f, op.progress);
            op.Complete();
            Assert.True(op.isDone);
            Assert.Equal(1f, op.progress);
        }
    }
}
