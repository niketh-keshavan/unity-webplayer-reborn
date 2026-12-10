// Tests for the issue #181 simple shim types: enums, inspector attributes, joint/network/webcam data structs,
// AudioSettings, GUIUtility and RenderSettings. Values marked UNVERIFIED in the shim are asserted here only as
// the shim's current contract, not as Unity's behaviour.
using System;
using Xunit;

namespace UnityEngine.Tests
{
    public class SimpleEnumsTests
    {
        [Fact]
        public void DeviceOrientation_UsesTheValuesTheBundlesCompareAgainst()
        {
            Assert.Equal(0, (int)DeviceOrientation.Unknown);
            Assert.Equal(1, (int)DeviceOrientation.Portrait);
            Assert.Equal(2, (int)DeviceOrientation.PortraitUpsideDown);
            Assert.Equal(3, (int)DeviceOrientation.LandscapeLeft);
            Assert.Equal(4, (int)DeviceOrientation.LandscapeRight);
            Assert.Equal(5, (int)DeviceOrientation.FaceUp);
            Assert.Equal(6, (int)DeviceOrientation.FaceDown);
        }

        [Fact]
        public void FogMode_LinearIsOneAndSceneValueThreeIsExponentialSquared()
        {
            Assert.Equal(1, (int)FogMode.Linear);
            Assert.Equal(2, (int)FogMode.Exponential);
            Assert.Equal(3, (int)FogMode.ExponentialSquared);
        }

        [Fact]
        public void SkinQuality_CarriesTheBoneCounts()
        {
            Assert.Equal(0, (int)SkinQuality.Auto);
            Assert.Equal(1, (int)SkinQuality.Bone1);
            Assert.Equal(2, (int)SkinQuality.Bone2);
            Assert.Equal(4, (int)SkinQuality.Bone4);
        }

        [Fact]
        public void SystemLanguage_HasTheDocumentedNamesAndEnglishIsReturnedHeadless()
        {
            Assert.Equal(10, (int)SystemLanguage.English);
            Assert.Equal(38, (int)SystemLanguage.Ukrainian);
            Assert.Equal(39, (int)SystemLanguage.Vietnamese);
            Assert.Equal(40, (int)SystemLanguage.ChineseSimplified);
            Assert.Equal(41, (int)SystemLanguage.ChineseTraditional);
            Assert.Equal(42, (int)SystemLanguage.Hindi);
            Assert.Equal(43, (int)SystemLanguage.Unknown);
            Assert.True(Enum.IsDefined(typeof(SystemLanguage), "SerboCroatian"));
        }

        [Fact]
        public void FocusType_UsesDocumentedValuesAndKeepsNativeUnverifiedWithoutCollision()
        {
            Assert.Equal(1, (int)FocusType.Keyboard);
            Assert.Equal(2, (int)FocusType.Passive);
            Assert.NotEqual((int)FocusType.Keyboard, (int)FocusType.Native);
            Assert.NotEqual((int)FocusType.Passive, (int)FocusType.Native);
        }

        [Fact]
        public void RemainingEnums_HaveTheirDocumentedMembers()
        {
            Assert.Equal(2, (int)AudioSpeakerMode.Stereo);
            Assert.Equal(2, (int)NetworkLogLevel.Full);
            Assert.Equal(4, (int)RPCMode.AllBuffered);
            Assert.Equal(2, (int)ScaleMode.ScaleToFit);
        }
    }

    public class InspectorAttributeTests
    {
        [Fact]
        public void EveryInspectorAttribute_DerivesFromPropertyAttribute()
        {
            Assert.True(typeof(PropertyAttribute).IsSubclassOf(typeof(System.Attribute)));
            Assert.True(typeof(RangeAttribute).IsSubclassOf(typeof(PropertyAttribute)));
            Assert.True(typeof(MultilineAttribute).IsSubclassOf(typeof(PropertyAttribute)));
            Assert.True(typeof(TextAreaAttribute).IsSubclassOf(typeof(PropertyAttribute)));
            Assert.True(typeof(TooltipAttribute).IsSubclassOf(typeof(PropertyAttribute)));
            Assert.True(typeof(HeaderAttribute).IsSubclassOf(typeof(PropertyAttribute)));
            Assert.True(typeof(SpaceAttribute).IsSubclassOf(typeof(PropertyAttribute)));
        }

        [Fact]
        public void PropertyAttribute_HasAnOrderAndAParameterlessConstructor()
        {
            var attribute = new PropertyAttribute();
            Assert.Equal(0, attribute.order);
            attribute.order = 3;
            Assert.Equal(3, attribute.order);
        }

        [Fact]
        public void RangeAttribute_StoresMinAndMax()
        {
            var range = new RangeAttribute(0.5f, 2f);
            Assert.Equal(0.5f, range.min);
            Assert.Equal(2f, range.max);
        }

        [Fact]
        public void MultilineAttribute_DefaultsToThreeLines_AndTakesAnExplicitCount()
        {
            Assert.Equal(3, new MultilineAttribute().lines);
            Assert.Equal(5, new MultilineAttribute(5).lines);
        }

        [Fact]
        public void TextAreaAttribute_StoresTheLineRange()
        {
            var area = new TextAreaAttribute(2, 6);
            Assert.Equal(2, area.minLines);
            Assert.Equal(6, area.maxLines);
        }

        [Fact]
        public void TooltipAndHeaderAttributes_StoreTheirText()
        {
            Assert.Equal("tip text", new TooltipAttribute("tip text").tooltip);
            Assert.Equal("Section", new HeaderAttribute("Section").header);
        }

        [Fact]
        public void SpaceAttribute_DefaultsToEightPixels_AndTakesAHeight()
        {
            Assert.Equal(8f, new SpaceAttribute().height);
            Assert.Equal(4f, new SpaceAttribute(4f).height);
        }
    }

    public class DataStructTests
    {
        [Fact]
        public void JointSpring_IsAValueTypeWithSettableFields()
        {
            Assert.True(typeof(JointSpring).IsValueType);
            JointSpring spring = default;
            Assert.Equal(0f, spring.spring);
            Assert.Equal(0f, spring.damper);
            Assert.Equal(0f, spring.targetPosition);

            spring.spring = 10f;
            spring.damper = 0.5f;
            spring.targetPosition = 45f;
            Assert.Equal(10f, spring.spring);
            Assert.Equal(0.5f, spring.damper);
            Assert.Equal(45f, spring.targetPosition);
        }

        [Fact]
        public void JointMotor2D_PropertiesRoundTrip()
        {
            Assert.True(typeof(JointMotor2D).IsValueType);
            JointMotor2D motor = default;
            Assert.Equal(0f, motor.motorSpeed);
            Assert.Equal(0f, motor.maxMotorTorque);

            motor.motorSpeed = -120f;
            motor.maxMotorTorque = 3000f;
            Assert.Equal(-120f, motor.motorSpeed);
            Assert.Equal(3000f, motor.maxMotorTorque);
        }

        [Fact]
        public void NetworkPlayer_DefaultIsEmpty()
        {
            NetworkPlayer player = default;
            Assert.Equal(string.Empty, player.ipAddress);
            Assert.Equal(0, player.port);
            Assert.Equal(string.Empty, player.guid);
            Assert.Equal(string.Empty, player.externalIP);
            Assert.Equal(0, player.externalPort);
        }

        [Fact]
        public void NetworkPlayer_ExposesItsFieldsAndCompares()
        {
            var a = new NetworkPlayer("10.0.0.2", 25000, "guid-a", "203.0.113.5", 25001);
            Assert.Equal("10.0.0.2", a.ipAddress);
            Assert.Equal(25000, a.port);
            Assert.Equal("guid-a", a.guid);
            Assert.Equal("203.0.113.5", a.externalIP);
            Assert.Equal(25001, a.externalPort);
            Assert.Equal("10.0.0.2:25000", a.ToString());

            var same = new NetworkPlayer("10.0.0.2", 25000, "guid-a", "203.0.113.5", 25001);
            var otherPort = new NetworkPlayer("10.0.0.2", 25002, "guid-a", "203.0.113.5", 25001);
            Assert.True(a == same);
            Assert.False(a != same);
            Assert.True(a.Equals(same));
            Assert.Equal(a.GetHashCode(), same.GetHashCode());
            Assert.True(a != otherPort);
            Assert.False(a == otherPort);
            Assert.True(a.Equals((object)same));
        }

        [Fact]
        public void WebCamDevice_DefaultIsEmptyAndExposesItsFields()
        {
            WebCamDevice blank = default;
            Assert.Equal(string.Empty, blank.name);
            Assert.False(blank.isFrontFacing);

            var front = new WebCamDevice("FaceTime HD", true);
            Assert.Equal("FaceTime HD", front.name);
            Assert.True(front.isFrontFacing);
        }
    }

    [Collection("ServicesStatic")]
    public class PlatformStateShimTests
    {
        [Fact]
        public void AudioSettings_HeadlessDefaults_AndSettersRoundTrip()
        {
            int originalRate = AudioSettings.outputSampleRate;
            AudioSpeakerMode originalMode = AudioSettings.speakerMode;
            try
            {
                Assert.Equal(48000, originalRate);
                Assert.Equal(AudioSpeakerMode.Stereo, originalMode);

                AudioSettings.outputSampleRate = 44100;
                AudioSettings.speakerMode = AudioSpeakerMode.Mono;
                Assert.Equal(44100, AudioSettings.outputSampleRate);
                Assert.Equal(AudioSpeakerMode.Mono, AudioSettings.speakerMode);
            }
            finally
            {
                AudioSettings.outputSampleRate = originalRate;
                AudioSettings.speakerMode = originalMode;
            }
        }

        [Fact]
        public void AudioSettings_DspTimeIsNonNegativeAndNeverGoesBack()
        {
            double first = AudioSettings.dspTime;
            double second = AudioSettings.dspTime;
            Assert.True(first >= 0.0);
            Assert.True(second >= first);
        }

        [Fact]
        public void Time_Reset_RestoresThePerGameTimingDefaults()
        {
            // A game may change the fixed step; the next boot (a new game) must start from the default again.
            float fixedStep = Time.fixedDeltaTime;
            float maximum = Time.maximumDeltaTime;
            try
            {
                Time.fixedDeltaTime = 0.006f;
                Time.maximumDeltaTime = 0.5f;
                Time.Reset();
                Assert.Equal(0.02f, Time.fixedDeltaTime);
                Assert.Equal(1f / 3f, Time.maximumDeltaTime);
            }
            finally
            {
                Time.fixedDeltaTime = fixedStep;
                Time.maximumDeltaTime = maximum;
            }
        }

        [Fact]
        public void AudioSettings_GetDSPBufferSize_ReturnsTheHeadlessBuffer()
        {
            AudioSettings.GetDSPBufferSize(out int length, out int count);
            Assert.Equal(1024, length);
            Assert.Equal(4, count);
        }

        [Fact]
        public void Application_SystemLanguage_IsEnglishHeadless()
        {
            Assert.Equal(SystemLanguage.English, Application.systemLanguage);
        }

        [Fact]
        public void Vector4_ConvertsImplicitlyToAndFromVector2()
        {
            Vector4 fromXY = new Vector2(1f, 2f);
            Assert.Equal(new Vector4(1f, 2f, 0f, 0f), fromXY);

            Vector2 toXY = new Vector4(3f, 4f, 5f, 6f);
            Assert.Equal(new Vector2(3f, 4f), toXY);
        }

        [Fact]
        public void Input_DeviceOrientation_IsUnknownHeadless()
        {
            Assert.Equal(DeviceOrientation.Unknown, Input.deviceOrientation);
        }

        [Fact]
        public void SkinnedMeshRenderer_Quality_DefaultsToAutoAndRoundTrips()
        {
            var renderer = new SkinnedMeshRenderer();
            Assert.Equal(SkinQuality.Auto, renderer.quality);
            renderer.quality = SkinQuality.Bone2;
            Assert.Equal(SkinQuality.Bone2, renderer.quality);
        }
    }

    [Collection("ServicesStatic")]
    public class GUIUtilityShimTests
    {
        [Fact]
        public void HotAndKeyboardControl_RoundTrip()
        {
            int hot = GUIUtility.hotControl;
            int keyboard = GUIUtility.keyboardControl;
            try
            {
                GUIUtility.hotControl = 42;
                GUIUtility.keyboardControl = 7;
                Assert.Equal(42, GUIUtility.hotControl);
                Assert.Equal(7, GUIUtility.keyboardControl);
            }
            finally
            {
                GUIUtility.hotControl = hot;
                GUIUtility.keyboardControl = keyboard;
            }
        }

        [Fact]
        public void GetControlID_ReturnsIncreasingIds()
        {
            int first = GUIUtility.GetControlID(FocusType.Passive);
            int second = GUIUtility.GetControlID(FocusType.Native);
            Assert.True(second > first);
            Assert.True(GUIUtility.GetControlID(0, FocusType.Keyboard) > second);
        }

        [Fact]
        public void GetStateObject_ReusesTheObjectPerTypeAndId()
        {
            object a = GUIUtility.GetStateObject(typeof(GUIStateProbe), 101);
            object b = GUIUtility.GetStateObject(typeof(GUIStateProbe), 101);
            object c = GUIUtility.GetStateObject(typeof(GUIStateProbe), 102);
            Assert.IsType<GUIStateProbe>(a);
            Assert.Same(a, b);
            Assert.NotSame(a, c);
        }

        [Fact]
        public void GetStateObject_ReturnsNullWhenTheTypeHasNoParameterlessConstructor()
        {
            Assert.Null(GUIUtility.GetStateObject(typeof(string), 5));
        }

        [Fact]
        public void ExitGUI_ThrowsTheExitGuiException()
        {
            Assert.Throws<ExitGUIException>(() => GUIUtility.ExitGUI());
        }

        [Fact]
        public void RotateAroundPivot_RotatesGuiMatrixAroundThePivot()
        {
            Matrix4x4 original = GUI.matrix;
            try
            {
                GUI.matrix = Matrix4x4.identity;
                GUIUtility.RotateAroundPivot(90f, Vector2.zero);
                Vector3 p = GUI.matrix.MultiplyPoint3x4(new Vector3(1f, 0f, 0f));
                Assert.True(Math.Abs(p.x) < 1e-4f && Math.Abs(p.y - 1f) < 1e-4f, $"got ({p.x}, {p.y})");
            }
            finally
            {
                GUI.matrix = original;
            }
        }

        [Fact]
        public void ScaleAroundPivot_ScalesGuiMatrixAroundThePivot()
        {
            Matrix4x4 original = GUI.matrix;
            try
            {
                GUI.matrix = Matrix4x4.identity;
                GUIUtility.ScaleAroundPivot(new Vector2(2f, 3f), new Vector2(10f, 10f));
                Vector3 p = GUI.matrix.MultiplyPoint3x4(new Vector3(11f, 11f, 0f));
                Assert.True(Math.Abs(p.x - 12f) < 1e-4f && Math.Abs(p.y - 13f) < 1e-4f, $"got ({p.x}, {p.y})");
            }
            finally
            {
                GUI.matrix = original;
            }
        }

        [Fact]
        public void ScreenToGUIPoint_FlipsTheYAxisUnderAnIdentityMatrix()
        {
            Matrix4x4 original = GUI.matrix;
            try
            {
                GUI.matrix = Matrix4x4.identity;
                Vector2 p = GUIUtility.ScreenToGUIPoint(new Vector2(5f, 7f));
                Assert.Equal(5f, p.x);
                Assert.Equal((float)Screen.height - 7f, p.y);
            }
            finally
            {
                GUI.matrix = original;
            }
        }

        [Fact]
        public void RotateAroundPivot_ComposesWithANonIdentityMatrix()
        {
            Matrix4x4 original = GUI.matrix;
            try
            {
                GUI.matrix = Matrix4x4.Scale(new Vector3(2f, 2f, 1f));
                GUIUtility.RotateAroundPivot(90f, Vector2.zero);
                Vector3 p = GUI.matrix.MultiplyPoint3x4(new Vector3(1f, 0f, 0f));
                Assert.True(Math.Abs(p.x) < 1e-4f && Math.Abs(p.y - 2f) < 1e-4f, $"got ({p.x}, {p.y})");
            }
            finally
            {
                GUI.matrix = original;
            }
        }

        [Fact]
        public void ScaleAroundPivot_ComposesWithANonIdentityMatrix()
        {
            Matrix4x4 original = GUI.matrix;
            try
            {
                GUI.matrix = Matrix4x4.Scale(new Vector3(2f, 2f, 1f));
                GUIUtility.ScaleAroundPivot(new Vector2(2f, 3f), new Vector2(10f, 10f));
                Vector3 p = GUI.matrix.MultiplyPoint3x4(new Vector3(11f, 11f, 0f));
                Assert.True(Math.Abs(p.x - 34f) < 1e-4f && Math.Abs(p.y - 46f) < 1e-4f, $"got ({p.x}, {p.y})");
            }
            finally
            {
                GUI.matrix = original;
            }
        }

        [Fact]
        public void SystemCopyBuffer_RoundTripsAndNullBecomesEmpty()
        {
            string original = GUIUtility.systemCopyBuffer;
            try
            {
                GUIUtility.systemCopyBuffer = "copied";
                Assert.Equal("copied", GUIUtility.systemCopyBuffer);
                GUIUtility.systemCopyBuffer = null;
                Assert.Equal(string.Empty, GUIUtility.systemCopyBuffer);
            }
            finally
            {
                GUIUtility.systemCopyBuffer = original;
            }
        }

        public sealed class GUIStateProbe
        {
        }
    }

    [Collection("ServicesStatic")]
    public class RenderSettingsShimTests
    {
        private static void Near(float expected, float actual)
        {
            Assert.True(Math.Abs(expected - actual) < 1e-5f, $"expected {expected}, got {actual}");
        }

        [Fact]
        public void Defaults_MatchTheSceneValuesTheBundlesSerialize()
        {
            Assert.False(RenderSettings.fog);
            Assert.Equal(FogMode.ExponentialSquared, RenderSettings.fogMode);
            Near(0.01f, RenderSettings.fogDensity);
            Near(0f, RenderSettings.fogStartDistance);
            Near(300f, RenderSettings.fogEndDistance);
            Near(0.5f, RenderSettings.fogColor.r);
            Near(0.5f, RenderSettings.fogColor.g);
            Near(0.5f, RenderSettings.fogColor.b);
            Near(0.2f, RenderSettings.ambientLight.r);
            Near(0.2f, RenderSettings.ambientLight.g);
            Near(0.2f, RenderSettings.ambientLight.b);
            Near(0.5f, RenderSettings.haloStrength);
            Near(1f, RenderSettings.flareStrength);
            Assert.Null(RenderSettings.skybox);
        }

        [Fact]
        public void Properties_RoundTripAndRestore()
        {
            bool fog = RenderSettings.fog;
            Color fogColor = RenderSettings.fogColor;
            FogMode fogMode = RenderSettings.fogMode;
            float density = RenderSettings.fogDensity;
            float start = RenderSettings.fogStartDistance;
            float end = RenderSettings.fogEndDistance;
            Color ambient = RenderSettings.ambientLight;
            float halo = RenderSettings.haloStrength;
            float flare = RenderSettings.flareStrength;
            Material skybox = RenderSettings.skybox;
            try
            {
                RenderSettings.fog = true;
                RenderSettings.fogColor = new Color(0.1f, 0.2f, 0.3f, 1f);
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogDensity = 0.25f;
                RenderSettings.fogStartDistance = 5f;
                RenderSettings.fogEndDistance = 50f;
                RenderSettings.ambientLight = new Color(0.4f, 0.5f, 0.6f, 1f);
                RenderSettings.haloStrength = 0.75f;
                RenderSettings.flareStrength = 2f;

                Assert.True(RenderSettings.fog);
                Assert.Equal(FogMode.Linear, RenderSettings.fogMode);
                Near(0.25f, RenderSettings.fogDensity);
                Near(5f, RenderSettings.fogStartDistance);
                Near(50f, RenderSettings.fogEndDistance);
                Near(0.2f, RenderSettings.fogColor.g);
                Near(0.6f, RenderSettings.ambientLight.b);
                Near(0.75f, RenderSettings.haloStrength);
                Near(2f, RenderSettings.flareStrength);
            }
            finally
            {
                RenderSettings.fog = fog;
                RenderSettings.fogColor = fogColor;
                RenderSettings.fogMode = fogMode;
                RenderSettings.fogDensity = density;
                RenderSettings.fogStartDistance = start;
                RenderSettings.fogEndDistance = end;
                RenderSettings.ambientLight = ambient;
                RenderSettings.haloStrength = halo;
                RenderSettings.flareStrength = flare;
                RenderSettings.skybox = skybox;
            }
        }
    }
}
