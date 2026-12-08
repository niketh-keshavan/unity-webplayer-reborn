// Tests for shim area S5: physics queries/state, audio playback simulation, legacy animation,
// Animator bookkeeping, and navigation stubs. Headless; no real simulation is asserted.
using System;
using System.Collections;
using Xunit;

// Shim physics/audio/animation state is static (registries, runtime hooks), so run serially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace UnityEngine.Tests
{
    public class PhysicsQueryTests
    {
        // Each test places its colliders in a unique X band so the static registry does not interfere.
        private static BoxCollider MakeBox(float x, float y, float z, float sx, float sy, float sz)
        {
            GameObject go = new GameObject("box");
            go.transform.position = new Vector3(x, y, z);
            BoxCollider b = go.AddComponent<BoxCollider>();
            b.size = new Vector3(sx, sy, sz);
            return b;
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Raycast_HitsBoxAtExpectedDistance(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            BoxCollider box = MakeBox(10000f, 0f, 0f, 2f, 2f, 2f);
            RaycastHit hit = new RaycastHit();
            bool ok = Physics.Raycast(new Vector3(9990f, 0f, 0f), new Vector3(1f, 0f, 0f), ref hit, 100f);
            Assert.True(ok);
            Assert.Same(box, hit.collider);
            Assert.InRange(hit.distance, 8.99f, 9.01f);
            Assert.InRange(hit.normal.x, -1.001f, -0.999f);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Raycast_RespectsMaxDistance(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MakeBox(10010f, 0f, 0f, 2f, 2f, 2f);
            RaycastHit hit = new RaycastHit();
            Assert.False(Physics.Raycast(new Vector3(10000f, 0f, 0f), Vector3.right, ref hit, 5f));
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Raycast_LayerMaskExcludesCollider(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            BoxCollider box = MakeBox(10020f, 0f, 0f, 2f, 2f, 2f);
            box.gameObject.layer = 5;
            RaycastHit hit = new RaycastHit();
            Assert.False(Physics.Raycast(new Vector3(10000f, 0f, 0f), Vector3.right, ref hit, 100f, 1 << 3));
            Assert.True(Physics.Raycast(new Vector3(10000f, 0f, 0f), Vector3.right, ref hit, 100f, 1 << 5));
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void RaycastAll_ReturnsHitsSortedByDistance(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            BoxCollider far = MakeBox(10032f, 0f, 0f, 1f, 1f, 1f);
            BoxCollider near = MakeBox(10030f, 0f, 0f, 1f, 1f, 1f);
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(10000f, 0f, 0f), Vector3.right, 100f);
            Assert.True(hits.Length >= 2);
            int iNear = -1, iFar = -1;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider == near) iNear = i;
                if (hits[i].collider == far) iFar = i;
            }
            Assert.True(iNear >= 0 && iFar >= 0);
            Assert.True(iNear < iFar);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void SphereCast_HitsSphereWithinRadiusMargin(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            GameObject go = new GameObject("sphere");
            go.transform.position = new Vector3(10100f, 0f, 0f);
            SphereCollider s = go.AddComponent<SphereCollider>();
            s.radius = 1f;
            RaycastHit hit = new RaycastHit();
            // Ray passes 1.5 units above the center: misses a ray but hits a 1-unit sphere cast.
            Assert.False(Physics.Raycast(new Vector3(10090f, 1.5f, 0f), Vector3.right, ref hit, 50f));
            Assert.True(Physics.SphereCast(new Vector3(10090f, 1.5f, 0f), 1f, Vector3.right, ref hit, 50f));
            Assert.Same(s, hit.collider);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void CheckSphere_And_OverlapSphere_DetectCollider(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            BoxCollider box = MakeBox(10200f, 0f, 0f, 2f, 2f, 2f);
            Assert.True(Physics.CheckSphere(new Vector3(10200.5f, 0f, 0f), 0.1f));
            Assert.False(Physics.CheckSphere(new Vector3(10900f, 0f, 0f), 1f));
            Collider[] found = Physics.OverlapSphere(new Vector3(10201.5f, 0f, 0f), 1f);
            Assert.Contains(box, found);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Linecast_StopsAtEndpoint(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MakeBox(10300f, 0f, 0f, 2f, 2f, 2f);
            RaycastHit hit;
            Assert.False(Physics.Linecast(new Vector3(10290f, 0f, 0f), new Vector3(10295f, 0f, 0f)));
            Assert.True(Physics.Linecast(new Vector3(10290f, 0f, 0f), new Vector3(10305f, 0f, 0f), out hit));
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void IgnoreLayerCollision_RoundTrips(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            Physics.IgnoreLayerCollision(7, 9);
            Assert.True(Physics.GetIgnoreLayerCollision(9, 7));
            Physics.IgnoreLayerCollision(7, 9, false);
            Assert.False(Physics.GetIgnoreLayerCollision(7, 9));
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Gravity_DefaultAndRoundTrip(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            Vector3 old = Physics.gravity;
            Assert.Equal(-9.81f, old.y, 4);
            Physics.gravity = new Vector3(0f, -3f, 0f);
            Assert.Equal(-3f, Physics.gravity.y, 4);
            Physics.gravity = old;
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void ColliderBounds_AndClosestPoint(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            BoxCollider box = MakeBox(10400f, 0f, 0f, 2f, 4f, 6f);
            Bounds b = box.bounds;
            Assert.Equal(10400f, b.center.x, 3);
            Assert.Equal(2f, b.size.x, 3);
            Assert.Equal(4f, b.size.y, 3);
            Assert.Equal(6f, b.size.z, 3);
            Vector3 p = box.ClosestPointOnBounds(new Vector3(10410f, 0f, 0f));
            Assert.Equal(10401f, p.x, 3);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Collider_EnabledAndTrigger_RoundTrip(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            BoxCollider box = MakeBox(10500f, 0f, 0f, 1f, 1f, 1f);
            box.enabled = false;
            Assert.False(box.enabled);
            Assert.False(Physics.CheckSphere(new Vector3(10500f, 0f, 0f), 0.1f));
            box.enabled = true;
            box.isTrigger = true;
            Assert.True(box.isTrigger);
        }
    }

    public class RigidbodyTests
    {
        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Properties_RoundTrip(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            GameObject go = new GameObject("rb");
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 3f;
            rb.drag = 0.5f;
            rb.angularDrag = 0.2f;
            rb.useGravity = false;
            rb.isKinematic = true;
            rb.velocity = new Vector3(1f, 2f, 3f);
            rb.angularVelocity = new Vector3(0f, 1f, 0f);
            rb.centerOfMass = new Vector3(0f, -0.5f, 0f);
            rb.constraints = RigidbodyConstraints.FreezePositionY;
            Assert.Equal(3f, rb.mass);
            Assert.Equal(0.5f, rb.drag);
            Assert.Equal(0.2f, rb.angularDrag);
            Assert.False(rb.useGravity);
            Assert.True(rb.isKinematic);
            Assert.Equal(new Vector3(1f, 2f, 3f), rb.velocity);
            Assert.Equal(new Vector3(0f, 1f, 0f), rb.angularVelocity);
            Assert.Equal(new Vector3(0f, -0.5f, 0f), rb.centerOfMass);
            Assert.Equal(RigidbodyConstraints.FreezePositionY, rb.constraints);
            rb.freezeRotation = true;
            Assert.True(rb.freezeRotation);
            rb.freezeRotation = false;
            Assert.False(rb.freezeRotation);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void AddForceImpulse_ChangesVelocityByForceOverMass(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            GameObject go = new GameObject("rb2");
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 2f;
            rb.AddForce(new Vector3(4f, 0f, 0f), ForceMode.Impulse);
            Assert.Equal(2f, rb.velocity.x, 4);
            rb.AddForce(new Vector3(0f, 6f, 0f), ForceMode.VelocityChange);
            Assert.Equal(6f, rb.velocity.y, 4);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Step_AppliesGravityToDynamicBody(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            GameObject go = new GameObject("falling");
            go.transform.position = new Vector3(0f, 100f, 0f);
            Rigidbody rb = go.AddComponent<Rigidbody>();
            PhysicsRuntime.Tick(0.5f);
            Assert.True(rb.velocity.y < 0f);
            Assert.True(rb.position.y < 100f);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Sleep_ZeroesVelocity(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            GameObject go = new GameObject("sleepy");
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.velocity = new Vector3(1f, 1f, 1f);
            rb.Sleep();
            Assert.True(rb.IsSleeping());
            Assert.Equal(Vector3.zero, rb.velocity);
        }
    }

    public class CharacterControllerTests
    {
        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Move_ReportsBelowWhenGroundedOnFloor(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            GameObject floorGo = new GameObject("floor");
            floorGo.transform.position = new Vector3(20000f, -0.5f, 0f);
            BoxCollider floor = floorGo.AddComponent<BoxCollider>();
            floor.size = new Vector3(50f, 1f, 50f);

            GameObject player = new GameObject("player");
            player.transform.position = new Vector3(20000f, 1.2f, 0f);
            CharacterController cc = player.AddComponent<CharacterController>();
            cc.height = 2f;
            cc.radius = 0.5f;

            CollisionFlags flags = cc.Move(new Vector3(0f, -0.1f, 0f));
            Assert.True((flags & CollisionFlags.Below) != 0);
            Assert.True(cc.isGrounded);
            Assert.Equal(CollisionFlags.Below, cc.collisionFlags);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Properties_RoundTrip(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            GameObject go = new GameObject("cc");
            CharacterController cc = go.AddComponent<CharacterController>();
            cc.slopeLimit = 30f;
            cc.stepOffset = 0.4f;
            cc.center = new Vector3(0f, 1f, 0f);
            Assert.Equal(30f, cc.slopeLimit);
            Assert.Equal(0.4f, cc.stepOffset);
            Assert.Equal(new Vector3(0f, 1f, 0f), cc.center);
        }
    }

    public class AudioTests
    {
        [Fact]
        public void AudioClip_CreateAndSampleRoundTrip()
        {
            AudioClip clip = AudioClip.Create("tone", 44100, 2, 44100, false);
            Assert.Equal(1f, clip.length, 4);
            Assert.Equal(2, clip.channels);
            Assert.True(clip.isReadyToPlay);
            float[] src = { 0.25f, -0.5f, 0.75f, 0f };
            Assert.True(clip.SetData(src, 10));
            float[] dst = new float[4];
            Assert.True(clip.GetData(dst, 10));
            Assert.Equal(src, dst);
            Assert.False(clip.SetData(src, 44100 * 2 - 2));
        }

        [Fact]
        public void AudioSource_PlayAdvancesTimeAndStops()
        {
            AudioClip clip = AudioClip.Create("c", 44100, 1, 44100, false); // 1 second
            GameObject go = new GameObject("audio");
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            Assert.False(src.isPlaying);
            src.Play();
            Assert.True(src.isPlaying);
            AudioRuntime.Tick(0.25f);
            Assert.InRange(src.time, 0.24f, 0.26f);
            src.Pause();
            Assert.False(src.isPlaying);
            src.UnPause();
            AudioRuntime.Tick(2f);
            Assert.False(src.isPlaying); // non-looping clip finished
        }

        [Fact]
        public void AudioSource_LoopWraps()
        {
            AudioClip clip = AudioClip.Create("loop", 4410, 1, 44100, false); // 0.1 s
            GameObject go = new GameObject("loop");
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.Play();
            AudioRuntime.Tick(0.25f);
            Assert.True(src.isPlaying);
            Assert.InRange(src.time, 0.04f, 0.06f);
            src.Stop();
            Assert.False(src.isPlaying);
            Assert.Equal(0f, src.time);
        }

        [Fact]
        public void AudioSource_PlayDelayedWaitsBeforeAdvancing()
        {
            AudioClip clip = AudioClip.Create("d", 44100, 1, 44100, false);
            GameObject go = new GameObject("delayed");
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.PlayDelayed(0.5f);
            AudioRuntime.Tick(0.3f);
            Assert.Equal(0f, src.time);
            AudioRuntime.Tick(0.4f);
            Assert.InRange(src.time, 0.1f, 0.25f);
            src.Stop();
        }

        [Fact]
        public void AudioListener_VolumeAndPauseStatic()
        {
            float old = AudioListener.volume;
            AudioListener.volume = 0.5f;
            Assert.Equal(0.5f, AudioListener.volume);
            AudioListener.volume = old;
            AudioListener.pause = true;
            Assert.True(AudioListener.pause);
            AudioListener.pause = false;
        }

        [Fact]
        public void PlayClipAtPoint_TracksOneShotAndExpires()
        {
            AudioClip clip = AudioClip.Create("shot", 4410, 1, 44100, false); // 0.1 s
            AudioSource.PlayClipAtPoint(clip, Vector3.zero, 0.8f);
            Assert.True(AudioRuntime.ActiveOneShotCount >= 1);
            AudioRuntime.Tick(1f);
            Assert.Equal(0, AudioRuntime.ActiveOneShotCount);
        }
    }

    public class AnimationTests
    {
        private static AnimationClip MakeClip(float length, WrapMode mode)
        {
            AnimationClip c = new AnimationClip();
            c.length = length;
            c.wrapMode = mode;
            return c;
        }

        [Fact]
        public void Play_OnceFinishesAndStopsIsPlaying()
        {
            GameObject go = new GameObject("anim");
            Animation anim = go.AddComponent<Animation>();
            anim.AddClip(MakeClip(1f, WrapMode.Once), "run");
            Assert.True(anim.Play("run"));
            Assert.True(anim.isPlaying);
            AnimationRuntime.Tick(0.5f);
            Assert.InRange(anim["run"].normalizedTime, 0.49f, 0.51f);
            AnimationRuntime.Tick(1f);
            Assert.False(anim.isPlaying);
            Assert.False(anim.IsPlaying("run"));
        }

        [Fact]
        public void Loop_WrapsTime()
        {
            GameObject go = new GameObject("loop-anim");
            Animation anim = go.AddComponent<Animation>();
            anim.AddClip(MakeClip(1f, WrapMode.Loop), "spin");
            anim.Play("spin");
            AnimationRuntime.Tick(1.25f);
            Assert.True(anim.isPlaying);
            Assert.InRange(anim["spin"].time, 0.24f, 0.26f);
        }

        [Fact]
        public void IndexerAndCountAndEnumeration()
        {
            GameObject go = new GameObject("enum-anim");
            Animation anim = go.AddComponent<Animation>();
            anim.AddClip(MakeClip(1f, WrapMode.Once), "a");
            anim.AddClip(MakeClip(2f, WrapMode.Once), "b");
            Assert.Equal(2, anim.GetClipCount());
            Assert.NotNull(anim["b"]);
            Assert.Equal(2f, anim["b"].length);
            int n = 0;
            foreach (object o in anim) { Assert.IsType<AnimationState>(o); n++; }
            Assert.Equal(2, n);
            anim.RemoveClip("a");
            Assert.Equal(1, anim.GetClipCount());
        }

        [Fact]
        public void CrossFade_RampsWeightUp()
        {
            GameObject go = new GameObject("xfade");
            Animation anim = go.AddComponent<Animation>();
            anim.AddClip(MakeClip(10f, WrapMode.Loop), "walk");
            anim.AddClip(MakeClip(10f, WrapMode.Loop), "run");
            anim.Play("walk");
            anim.CrossFade("run", 1f);
            AnimationRuntime.Tick(0.5f);
            Assert.InRange(anim["run"].weight, 0.45f, 0.55f);
            AnimationRuntime.Tick(1f);
            Assert.Equal(1f, anim["run"].weight, 3);
            Assert.True(anim["walk"].weight <= 0f || !anim["walk"].enabled);
        }

        [Fact]
        public void AnimationState_RoundTripProperties()
        {
            GameObject go = new GameObject("state-props");
            Animation anim = go.AddComponent<Animation>();
            anim.AddClip(MakeClip(4f, WrapMode.Loop), "x");
            AnimationState s = anim["x"];
            s.speed = 2f;
            s.weight = 0.7f;
            s.layer = 3;
            s.blendMode = AnimationBlendMode.Additive;
            s.wrapMode = WrapMode.PingPong;
            Assert.Equal(2f, s.speed);
            Assert.Equal(0.7f, s.weight, 4);
            Assert.Equal(3, s.layer);
            Assert.Equal(AnimationBlendMode.Additive, s.blendMode);
            Assert.Equal(WrapMode.PingPong, s.wrapMode);
            s.normalizedTime = 0.5f;
            Assert.Equal(2f, s.time, 4);
        }

        [Fact]
        public void Animator_ParametersRoundTrip()
        {
            GameObject go = new GameObject("animator");
            Animator a = go.AddComponent<Animator>();
            a.SetFloat("speed", 1.5f);
            a.SetInteger("state", 4);
            a.SetBool("grounded", true);
            a.SetTrigger("jump");
            Assert.Equal(1.5f, a.GetFloat("speed"));
            Assert.Equal(4, a.GetInteger("state"));
            Assert.True(a.GetBool("grounded"));
            Assert.True(a.GetBool("jump"));
            a.ResetTrigger("jump");
            Assert.False(a.GetBool("jump"));
            Assert.Equal(Animator.StringToHash("idle"), Animator.StringToHash("idle"));
            Assert.NotEqual(Animator.StringToHash("idle"), Animator.StringToHash("run"));
        }

        [Fact]
        public void Animator_PlayAndStateInfo()
        {
            RuntimeAnimatorController ctrl = new RuntimeAnimatorController();
            ctrl.AddState("Run", 2f);
            GameObject go = new GameObject("animator2");
            Animator a = go.AddComponent<Animator>();
            a.runtimeAnimatorController = ctrl;
            a.Play("Run", 0);
            AnimationRuntime.Tick(1f);
            AnimatorStateInfo info = a.GetCurrentAnimatorStateInfo(0);
            Assert.True(info.IsName("Run"));
            Assert.InRange(info.normalizedTime, 0.49f, 0.51f);
            Assert.Equal(Animator.StringToHash("Run"), info.shortNameHash);
            a.CrossFade("Idle", 1f, 0);
            Assert.True(a.IsInTransition(0));
            AnimationRuntime.Tick(1.5f);
            Assert.False(a.IsInTransition(0));
            Assert.True(a.GetCurrentAnimatorStateInfo(0).IsName("Idle"));
        }
    }

    public class NavigationTests
    {
        [Fact]
        public void CalculatePath_IsStraightLine()
        {
            NavMeshPath path = new NavMeshPath();
            Assert.True(NavMesh.CalculatePath(Vector3.zero, new Vector3(3f, 0f, 4f), -1, path));
            Assert.Equal(NavMeshPathStatus.PathComplete, path.status);
            Assert.Equal(2, path.corners.Length);
            Assert.Equal(new Vector3(3f, 0f, 4f), path.corners[1]);
        }

        [Fact]
        public void Agent_MovesStraightTowardDestination()
        {
            GameObject go = new GameObject("agent");
            go.transform.position = new Vector3(0f, 0f, 0f);
            NavMeshAgent agent = go.AddComponent<NavMeshAgent>();
            agent.speed = 2f;
            Assert.True(agent.SetDestination(new Vector3(10f, 0f, 0f)));
            Assert.True(agent.hasPath);
            Assert.False(agent.pathPending);
            Assert.Equal(10f, agent.remainingDistance, 3);
            NavigationRuntime.Tick(1f);
            Assert.Equal(2f, agent.transform.position.x, 3);
            Assert.Equal(8f, agent.remainingDistance, 3);
            agent.Stop();
            NavigationRuntime.Tick(1f);
            Assert.Equal(2f, agent.transform.position.x, 3);
            agent.Resume();
            agent.ResetPath();
            Assert.False(agent.hasPath);
        }

        [Fact]
        public void NavMesh_SamplePositionAndRaycastAreTrivial()
        {
            NavMeshHit hit;
            Assert.True(NavMesh.SamplePosition(new Vector3(1f, 2f, 3f), out hit, 1f, -1));
            Assert.Equal(new Vector3(1f, 2f, 3f), hit.position);
            Assert.False(NavMesh.Raycast(Vector3.zero, Vector3.one, out hit, -1));
        }
    }
}
