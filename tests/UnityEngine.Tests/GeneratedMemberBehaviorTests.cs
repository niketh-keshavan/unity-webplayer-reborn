using System;
using Xunit;

namespace UnityEngine.Tests
{
    // Behaviour of members that used to be generated stubs: the era spellings should forward to the
    // implemented shim surface, and property ids/keywords must round-trip through Material.
    public sealed class GeneratedMemberBehaviorTests
    {
        [Fact]
        public void FindGameObjectWithTagForwardsToFindWithTag()
        {
            var go = new GameObject("uwp-tag-probe");
            try
            {
                go.tag = "UwpGeneratedMemberTag";
                Assert.Same(go, GameObject.FindGameObjectWithTag("UwpGeneratedMemberTag"));
                Assert.Same(GameObject.FindWithTag("UwpGeneratedMemberTag"), GameObject.FindGameObjectWithTag("UwpGeneratedMemberTag"));
                Assert.Null(GameObject.FindGameObjectWithTag("UwpGeneratedMemberTagMissing"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Fact]
        public void MainCameraAliasesMain()
        {
            Assert.Same(Camera.main, Camera.mainCamera);
        }

        [Fact]
        public void SystemInfoReportsDesktopDevice()
        {
            Assert.Equal(DeviceType.Desktop, SystemInfo.deviceType);
        }

        [Fact]
        public void ApplicationReportsLanReachability()
        {
            Assert.Equal(NetworkReachability.ReachableViaLocalAreaNetwork, Application.internetReachability);
        }

        [Fact]
        public void PropertyToIdIsStableAndDistinct()
        {
            string firstName = "_UwpGeneratedFirst" + Guid.NewGuid().ToString("N");
            string secondName = "_UwpGeneratedSecond" + Guid.NewGuid().ToString("N");

            int first = Shader.PropertyToID(firstName);
            int second = Shader.PropertyToID(secondName);

            Assert.NotEqual(0, first);
            Assert.NotEqual(0, second);
            Assert.NotEqual(first, second);
            Assert.Equal(first, Shader.PropertyToID(firstName));
            Assert.Equal(second, Shader.PropertyToID(secondName));
            Assert.Equal(0, Shader.PropertyToID(null));
        }

        [Fact]
        public void MaterialIdAccessorsRoundTripThroughPropertyToId()
        {
            var material = new Material(Shader.Find("UwpGeneratedMaterialProbe"));
            string colorName = "_UwpGeneratedColor" + Guid.NewGuid().ToString("N");
            string floatName = "_UwpGeneratedFloat" + Guid.NewGuid().ToString("N");
            string vectorName = "_UwpGeneratedVector" + Guid.NewGuid().ToString("N");
            int colorId = Shader.PropertyToID(colorName);
            int floatId = Shader.PropertyToID(floatName);
            int vectorId = Shader.PropertyToID(vectorName);

            material.SetColor(colorId, new Color(0.25f, 0.5f, 0.75f, 1f));
            material.SetFloat(floatId, 3.5f);
            material.SetVector(vectorId, new Vector4(1f, 2f, 3f, 4f));

            Assert.True(material.HasProperty(colorId));
            Assert.True(material.HasProperty(floatId));
            Assert.True(material.HasProperty(vectorId));
            Assert.Equal(new Color(0.25f, 0.5f, 0.75f, 1f), material.GetColor(colorId));
            Assert.Equal(3.5f, material.GetFloat(floatName));
            Assert.Equal(new Vector4(1f, 2f, 3f, 4f), material.GetVector(vectorName));
            Assert.False(material.HasProperty(0));
        }

        [Fact]
        public void ShaderKeywordsAreNonNullAndStayConsistent()
        {
            var material = new Material(Shader.Find("UwpGeneratedKeywordProbe"));
            Assert.NotNull(material.shaderKeywords);
            Assert.Empty(material.shaderKeywords);

            material.EnableKeyword("UWP_B");
            material.EnableKeyword("UWP_A");
            Assert.Equal(new[] { "UWP_A", "UWP_B" }, material.shaderKeywords);
            Assert.True(material.IsKeywordEnabled("UWP_A"));

            material.DisableKeyword("UWP_A");
            Assert.Equal(new[] { "UWP_B" }, material.shaderKeywords);
            Assert.False(material.IsKeywordEnabled("UWP_A"));

            material.shaderKeywords = new[] { "UWP_C", null };
            Assert.Equal(new[] { "UWP_C" }, material.shaderKeywords);
            Assert.False(material.IsKeywordEnabled("UWP_B"));

            material.shaderKeywords = null;
            Assert.Empty(material.shaderKeywords);
        }

        [Fact]
        public void EventEqualsComparesPayload()
        {
            var first = new Event(EventType.MouseDown)
            {
                mousePosition = new Vector2(10f, 20f),
                button = 0,
                clickCount = 1,
                modifiers = EventModifiers.Shift,
            };
            var second = new Event(EventType.MouseDown)
            {
                mousePosition = new Vector2(10f, 20f),
                button = 0,
                clickCount = 1,
                modifiers = EventModifiers.Shift,
            };
            var different = new Event(EventType.MouseDown)
            {
                mousePosition = new Vector2(11f, 20f),
                button = 0,
                clickCount = 1,
                modifiers = EventModifiers.Shift,
            };

            Assert.True(first.Equals(second));
            Assert.False(first.Equals(different));
            Assert.False(first.Equals(null));
            Assert.False(first.Equals("not an event"));
        }
    }
}
