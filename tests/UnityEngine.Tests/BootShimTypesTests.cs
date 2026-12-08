// Tests for the shim types added for issue #68 boot failures. The games bind these through metadata, so the
// shapes here (struct vs class, field vs property, enum numbering) are part of the contract.
using Xunit;

namespace UnityEngine.Tests
{
    public class BootShimTypesTests
    {
        [Fact]
        public void CharacterInfo_IsAStructWithTheFieldsTheGamesBind()
        {
            Assert.True(typeof(CharacterInfo).IsValueType);

            CharacterInfo info = default;
            Assert.Equal(0, info.index);
            Assert.Equal(0f, info.width);
            Assert.Equal(0, info.size);
            Assert.Equal(FontStyle.Normal, info.style);
            Assert.False(info.flipped);
            Assert.Equal(new Rect(0f, 0f, 0f, 0f), info.uv);
            Assert.Equal(new Rect(0f, 0f, 0f, 0f), info.vert);

            info.index = 65;
            info.uv = new Rect(0.1f, 0.2f, 0.3f, 0.4f);
            info.vert = new Rect(1f, 2f, 3f, 4f);
            info.width = 7.5f;
            info.size = 16;
            info.style = FontStyle.Bold;
            info.flipped = true;

            Assert.Equal(65, info.index);
            Assert.Equal(new Rect(0.1f, 0.2f, 0.3f, 0.4f), info.uv);
            Assert.Equal(new Rect(1f, 2f, 3f, 4f), info.vert);
            Assert.Equal(7.5f, info.width);
            Assert.Equal(16, info.size);
            Assert.Equal(FontStyle.Bold, info.style);
            Assert.True(info.flipped);
        }

        [Fact]
        public void WheelFrictionCurve_PropertiesRoundTrip()
        {
            WheelFrictionCurve curve = default;
            Assert.Equal(0f, curve.extremumSlip);
            Assert.Equal(0f, curve.stiffness);

            curve.extremumSlip = 1f;
            curve.extremumValue = 2f;
            curve.asymptoteSlip = 3f;
            curve.asymptoteValue = 4f;
            curve.stiffness = 5f;

            Assert.Equal(1f, curve.extremumSlip);
            Assert.Equal(2f, curve.extremumValue);
            Assert.Equal(3f, curve.asymptoteSlip);
            Assert.Equal(4f, curve.asymptoteValue);
            Assert.Equal(5f, curve.stiffness);
        }

        [Fact]
        public void WheelHit_ExposesTheReadOnlyContactData()
        {
            WheelHit hit = default;
            Assert.Equal(new Vector3(0f, 0f, 0f), hit.point);
            Assert.Equal(new Vector3(0f, 0f, 0f), hit.normal);
            Assert.Equal(0f, hit.force);
            Assert.Equal(0f, hit.forwardSlip);
            Assert.Equal(0f, hit.sidewaysSlip);
            Assert.Null(hit.collider);
        }

        [Fact]
        public void JointLimits_And_SoftJointLimit_PropertiesRoundTrip()
        {
            JointLimits limits = default;
            limits.min = 10f;
            limits.max = 20f;
            limits.minBounce = 0.1f;
            limits.maxBounce = 0.2f;
            Assert.Equal(10f, limits.min);
            Assert.Equal(20f, limits.max);
            Assert.Equal(0.1f, limits.minBounce);
            Assert.Equal(0.2f, limits.maxBounce);

            SoftJointLimit soft = default;
            soft.limit = 45f;
            soft.bounciness = 0.5f;
            soft.contactDistance = 0.05f;
            Assert.Equal(45f, soft.limit);
            Assert.Equal(0.5f, soft.bounciness);
            Assert.Equal(0.05f, soft.contactDistance);
        }

        [Fact]
        public void TransparencySortMode_HasUnityNumbering()
        {
            Assert.Equal(0, (int)TransparencySortMode.Default);
            Assert.Equal(1, (int)TransparencySortMode.Perspective);
            Assert.Equal(2, (int)TransparencySortMode.Orthographic);

            var camera = new Camera();
            Assert.Equal(TransparencySortMode.Default, camera.transparencySortMode);
            camera.transparencySortMode = TransparencySortMode.Orthographic;
            Assert.Equal(TransparencySortMode.Orthographic, camera.transparencySortMode);
        }

        [Fact]
        public void SerializationCallbackReceiver_DeclaresBothCallbacks()
        {
            ISerializationCallbackReceiver receiver = new Receiver();
            receiver.OnBeforeSerialize();
            receiver.OnAfterDeserialize();
            Assert.Equal(2, ((Receiver)receiver).Calls);
        }

        private sealed class Receiver : ISerializationCallbackReceiver
        {
            public int Calls;

            public void OnBeforeSerialize() => Calls++;

            public void OnAfterDeserialize() => Calls++;
        }

        [Fact]
        public void ParticleSystemParticle_PropertiesRoundTrip()
        {
            ParticleSystem.Particle particle = default;
            Assert.Equal(new Vector3(0f, 0f, 0f), particle.position);
            Assert.Equal(0f, particle.size);

            particle.position = new Vector3(1f, 2f, 3f);
            particle.velocity = new Vector3(4f, 5f, 6f);
            particle.axisOfRotation = new Vector3(0f, 1f, 0f);
            particle.rotation = 30f;
            particle.angularVelocity = 5f;
            particle.size = 2f;
            particle.lifetime = 1.5f;
            particle.startLifetime = 2.5f;
            particle.color = new Color32(1, 2, 3, 4);
            particle.randomSeed = 42;

            Assert.Equal(new Vector3(1f, 2f, 3f), particle.position);
            Assert.Equal(new Vector3(4f, 5f, 6f), particle.velocity);
            Assert.Equal(new Vector3(0f, 1f, 0f), particle.axisOfRotation);
            Assert.Equal(30f, particle.rotation);
            Assert.Equal(5f, particle.angularVelocity);
            Assert.Equal(2f, particle.size);
            Assert.Equal(1.5f, particle.lifetime);
            Assert.Equal(2.5f, particle.startLifetime);
            Assert.Equal(new Color32(1, 2, 3, 4), particle.color);
            Assert.Equal(42u, particle.randomSeed);
        }
    }

    /// <summary>QualitySettings is process-wide static state, so its tests join the ServicesStatic collection.</summary>
    [Collection("ServicesStatic")]
    public class QualitySettingsLevelTypeTests
    {
        [Fact]
        public void CurrentLevel_MapsToTheQualityIndex()
        {
            int original = QualitySettings.GetQualityLevel();
            try
            {
                Assert.Equal(3, (int)QualityLevel.Good);
                Assert.Equal(5, (int)QualityLevel.Fantastic);

                QualitySettings.currentLevel = QualityLevel.Fantastic;
                Assert.Equal(5, QualitySettings.GetQualityLevel());
                Assert.Equal(QualityLevel.Fantastic, QualitySettings.currentLevel);

                QualitySettings.currentLevel = QualityLevel.Fast;
                Assert.Equal(1, QualitySettings.GetQualityLevel());
                Assert.Equal(QualityLevel.Fast, QualitySettings.currentLevel);
            }
            finally
            {
                QualitySettings.SetQualityLevel(original);
            }
        }

        [Fact]
        public void AnisotropicFiltering_HasUnityNumberingAndIsReadBack()
        {
            Assert.Equal(0, (int)AnisotropicFiltering.Disable);
            Assert.Equal(1, (int)AnisotropicFiltering.Enable);
            Assert.Equal(2, (int)AnisotropicFiltering.ForceEnable);

            AnisotropicFiltering original = QualitySettings.anisotropicFiltering;
            try
            {
                QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
                Assert.Equal(AnisotropicFiltering.ForceEnable, QualitySettings.anisotropicFiltering);
            }
            finally
            {
                QualitySettings.anisotropicFiltering = original;
            }
        }
    }
}
