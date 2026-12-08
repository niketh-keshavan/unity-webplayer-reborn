// Tests for the legacy ParticleAnimator shim (issue #100). The games bind these members through metadata, so the
// signatures checked here are the contract: colorAnimation is a Color[] property, the scalars and vectors are plain
// properties with the types the BOXGAME assembly references.
using System;
using System.Reflection;
using Xunit;

namespace UnityEngine.Tests
{
    public class ParticleAnimatorTests
    {
        [Fact]
        public void ParticleAnimator_IsAComponent()
        {
            Assert.Equal(typeof(Component), typeof(ParticleAnimator).BaseType);
        }

        [Fact]
        public void ColorAnimation_BindsAsColorArrayProperty()
        {
            PropertyInfo p = typeof(ParticleAnimator).GetProperty("colorAnimation", BindingFlags.Public | BindingFlags.Instance)!;
            Assert.NotNull(p);
            Assert.Equal(typeof(Color[]), p.PropertyType);
            Assert.True(p.CanRead && p.CanWrite);
            Assert.Equal(typeof(Color[]), typeof(ParticleAnimator).GetMethod("get_colorAnimation")!.ReturnType);
            Assert.Equal(typeof(Color[]), typeof(ParticleAnimator).GetMethod("set_colorAnimation")!.GetParameters()[0].ParameterType);
        }

        [Fact]
        public void ForceAndDamping_BindWithTheTypesTheGamesUse()
        {
            Assert.Equal(typeof(Vector3), typeof(ParticleAnimator).GetMethod("set_force")!.GetParameters()[0].ParameterType);
            Assert.Equal(typeof(float), typeof(ParticleAnimator).GetMethod("set_damping")!.GetParameters()[0].ParameterType);
            Assert.Equal(typeof(float), typeof(ParticleAnimator).GetMethod("set_sizeGrow")!.GetParameters()[0].ParameterType);
            Assert.Equal(typeof(bool), typeof(ParticleAnimator).GetMethod("set_autodestruct")!.GetParameters()[0].ParameterType);
        }

        [Fact]
        public void Defaults_AreZeroedWithFiveColorKeys()
        {
            var pa = new ParticleAnimator();
            Color[] keys = pa.colorAnimation;
            Assert.Equal(5, keys.Length);
            foreach (Color c in keys)
            {
                Assert.Equal(default, c);
            }

            Assert.False(pa.doesAnimateColor);
            Assert.Equal(0f, pa.sizeGrow);
            Assert.Equal(0f, pa.damping);
            Assert.False(pa.autodestruct);
        }

        [Fact]
        public void ColorAnimation_GetterReturnsACopy()
        {
            var pa = new ParticleAnimator();
            Color[] first = pa.colorAnimation;
            first[0] = new Color(1f, 0f, 0f, 1f);

            Assert.Equal(default, pa.colorAnimation[0]);
        }

        [Fact]
        public void ColorAnimation_SetterCopiesTheInput()
        {
            var pa = new ParticleAnimator();
            var source = new Color[5];
            source[2] = new Color(0f, 1f, 0f, 0.5f);
            pa.colorAnimation = source;

            source[2] = new Color(9f, 9f, 9f, 9f);
            Assert.Equal(new Color(0f, 1f, 0f, 0.5f), pa.colorAnimation[2]);
        }

        [Fact]
        public void ColorAnimation_ShortInputLeavesMissingKeysDefault()
        {
            var pa = new ParticleAnimator();
            pa.colorAnimation = new[] { new Color(1f, 1f, 1f, 1f), new Color(0.2f, 0.4f, 0.6f, 0.8f) };

            Color[] keys = pa.colorAnimation;
            Assert.Equal(5, keys.Length);
            Assert.Equal(new Color(1f, 1f, 1f, 1f), keys[0]);
            Assert.Equal(new Color(0.2f, 0.4f, 0.6f, 0.8f), keys[1]);
            Assert.Equal(default, keys[2]);
            Assert.Equal(default, keys[4]);
        }

        [Fact]
        public void ColorAnimation_LongInputKeepsOnlyFiveKeys()
        {
            var pa = new ParticleAnimator();
            var source = new Color[7];
            for (int i = 0; i < source.Length; i++)
            {
                source[i] = new Color(i, 0f, 0f, 1f);
            }

            pa.colorAnimation = source;
            Assert.Equal(5, pa.colorAnimation.Length);
            Assert.Equal(new Color(4f, 0f, 0f, 1f), pa.colorAnimation[4]);
        }

        [Fact]
        public void ColorAnimation_NullThrows()
        {
            var pa = new ParticleAnimator();
            Assert.Throws<ArgumentNullException>(() => pa.colorAnimation = null!);
        }

        [Fact]
        public void ScalarsAndVectors_RoundTrip()
        {
            var pa = new ParticleAnimator
            {
                doesAnimateColor = true,
                worldRotationAxis = new Vector3(0f, 1f, 0f),
                localRotationAxis = new Vector3(1f, 0f, 0f),
                sizeGrow = 0.5f,
                rndForce = new Vector3(2f, 2f, 2f),
                force = new Vector3(0f, -9.8f, 0f),
                damping = 0.25f,
                autodestruct = true,
            };

            Assert.True(pa.doesAnimateColor);
            Assert.Equal(new Vector3(0f, 1f, 0f), pa.worldRotationAxis);
            Assert.Equal(new Vector3(1f, 0f, 0f), pa.localRotationAxis);
            Assert.Equal(0.5f, pa.sizeGrow);
            Assert.Equal(new Vector3(2f, 2f, 2f), pa.rndForce);
            Assert.Equal(new Vector3(0f, -9.8f, 0f), pa.force);
            Assert.Equal(0.25f, pa.damping);
            Assert.True(pa.autodestruct);
        }
    }
}
