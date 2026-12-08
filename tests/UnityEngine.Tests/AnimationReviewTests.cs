using System;
using UnityEngine;
using Xunit;

namespace UnityEngine.Tests
{
    public class AnimationReviewTests
    {
        // Non-Transform components that expose a float property, used for property-curve sampling.
        public class FloatProbe : MonoBehaviour
        {
            public float Value { get; set; }
        }

        public class OtherProbe : MonoBehaviour
        {
            public float Value { get; set; }
        }

        private static AnimationClip ConstantClip(string name, string path, Type type, string prop, float value, float length = 1f)
        {
            var clip = new AnimationClip { name = name, length = length, wrapMode = WrapMode.Loop };
            clip.SetCurve(path, type, prop, AnimationCurve.Constant(0f, length, value));
            return clip;
        }

        [Fact]
        public void CrossFade_OnPlayingClip_KeepsTimeAndFadesFromCurrentWeight()
        {
            var go = new GameObject("CrossFadeKeep");
            var anim = go.AddComponent<Animation>();
            var clip = ConstantClip("Idle", string.Empty, typeof(Transform), "m_LocalPosition.x", 3f);
            anim.AddClip(clip, "Idle");
            anim.Play("Idle");
            AnimationRuntime.Tick(0.25f);
            Assert.Equal(0.25f, anim["Idle"].time, 4);

            anim["Idle"].weight = 0.5f;
            anim.CrossFade("Idle", 1f);

            Assert.Equal(0.25f, anim["Idle"].time, 4);
            Assert.Equal(0.5f, anim["Idle"].weight, 4);
            Assert.Equal(1f, anim["Idle"].FadeTarget, 4);
        }

        [Fact]
        public void CrossFade_OnIdleClip_StartsFromZeroWeightAndRewinds()
        {
            var go = new GameObject("CrossFadeIdle");
            var anim = go.AddComponent<Animation>();
            anim.AddClip(ConstantClip("Walk", string.Empty, typeof(Transform), "m_LocalPosition.x", 1f), "Walk");
            anim["Walk"].time = 0.7f;

            anim.CrossFade("Walk", 1f);

            Assert.Equal(0f, anim["Walk"].time, 4);
            Assert.Equal(0f, anim["Walk"].weight, 4);
        }

        [Fact]
        public void Sample_SamplesFloatPropertyOnNonTransformComponent()
        {
            var go = new GameObject("FloatTarget");
            var probe = go.AddComponent<FloatProbe>();
            var anim = go.AddComponent<Animation>();
            var clip = new AnimationClip { name = "Ramp", length = 2f, wrapMode = WrapMode.ClampForever };
            clip.SetCurve(string.Empty, typeof(FloatProbe), "Value", AnimationCurve.Linear(0f, 0f, 2f, 8f));

            anim.AddClip(clip, "Ramp");
            anim.Play("Ramp");
            anim["Ramp"].normalizedTime = 0.5f;
            anim.Sample();

            Assert.Equal(4f, probe.Value, 3);
        }

        [Fact]
        public void Sample_BlendsFloatPropertyAcrossStatesByWeight()
        {
            var go = new GameObject("FloatBlend");
            var probe = go.AddComponent<FloatProbe>();
            var anim = go.AddComponent<Animation>();
            anim.AddClip(ConstantClip("A", string.Empty, typeof(FloatProbe), "Value", 0f), "A");
            anim.AddClip(ConstantClip("B", string.Empty, typeof(FloatProbe), "Value", 10f), "B");

            anim["A"].enabled = true;
            anim["A"].weight = 0.25f;
            anim["B"].enabled = true;
            anim["B"].weight = 0.75f;
            anim.Sample();

            // Weighted average, not "last state wins": 0.25 * 0 + 0.75 * 10 = 7.5.
            Assert.Equal(7.5f, probe.Value, 3);
        }

        [Fact]
        public void SetCurve_KeepsCurvesForDifferentTargetTypesWithSameProperty()
        {
            var go = new GameObject("TwoComponents");
            var first = go.AddComponent<FloatProbe>();
            var second = go.AddComponent<OtherProbe>();
            var anim = go.AddComponent<Animation>();

            var clip = new AnimationClip { name = "Both", length = 1f, wrapMode = WrapMode.ClampForever };
            clip.SetCurve(string.Empty, typeof(FloatProbe), "Value", AnimationCurve.Constant(0f, 1f, 3f));
            clip.SetCurve(string.Empty, typeof(OtherProbe), "Value", AnimationCurve.Constant(0f, 1f, 6f));
            anim.AddClip(clip, "Both");
            anim.Play("Both");
            anim.Sample();

            Assert.Equal(3f, first.Value, 3);
            Assert.Equal(6f, second.Value, 3);
        }

        [Fact]
        public void SetCurve_SameTargetTypeReplacesCurve()
        {
            var go = new GameObject("Replace");
            var probe = go.AddComponent<FloatProbe>();
            var anim = go.AddComponent<Animation>();

            var clip = new AnimationClip { name = "Replace", length = 1f, wrapMode = WrapMode.ClampForever };
            clip.SetCurve(string.Empty, typeof(FloatProbe), "Value", AnimationCurve.Constant(0f, 1f, 3f));
            clip.SetCurve(string.Empty, typeof(FloatProbe), "Value", AnimationCurve.Constant(0f, 1f, 9f));
            anim.AddClip(clip, "Replace");
            anim.Play("Replace");
            anim.Sample();

            Assert.Equal(9f, probe.Value, 3);
        }

        [Fact]
        public void Sample_AdditiveDeltaIsNotScaledByPartialBlendWeight()
        {
            var go = new GameObject("BlendPlusAdditive");
            var anim = go.AddComponent<Animation>();
            anim.AddClip(ConstantClip("Base", string.Empty, typeof(Transform), "m_LocalPosition.x", 4f), "Base");
            // Second blend state animates rotation only, so it must not dilute the position blend.
            anim.AddClip(ConstantClip("Turn", string.Empty, typeof(Transform), "localEulerAngles.z", 0f), "Turn");
            anim.AddClip(ConstantClip("Nudge", string.Empty, typeof(Transform), "m_LocalPosition.x", 1f), "Nudge");
            anim["Nudge"].blendMode = AnimationBlendMode.Additive;

            foreach (string name in new[] { "Base", "Turn", "Nudge" })
            {
                anim[name].enabled = true;
                anim[name].weight = 1f;
            }
            anim.Sample();

            Assert.Equal(5f, go.transform.localPosition.x, 3);
        }

        [Fact]
        public void Sample_AdditiveRotationIsApplied()
        {
            var go = new GameObject("AdditiveRot");
            var anim = go.AddComponent<Animation>();
            anim.AddClip(ConstantClip("Lean", string.Empty, typeof(Transform), "localEulerAngles.z", 90f), "Lean");
            anim["Lean"].blendMode = AnimationBlendMode.Additive;
            anim["Lean"].enabled = true;
            anim["Lean"].weight = 1f;

            anim.Sample();

            Assert.Equal(90f, go.transform.localEulerAngles.z, 2);
        }

        [Fact]
        public void Sample_BlendsRotationByQuaternionWeight()
        {
            var go = new GameObject("RotBlend");
            var anim = go.AddComponent<Animation>();
            anim.AddClip(ConstantClip("Still", string.Empty, typeof(Transform), "localEulerAngles.z", 0f), "Still");
            anim.AddClip(ConstantClip("Turned", string.Empty, typeof(Transform), "localEulerAngles.z", 90f), "Turned");
            foreach (string name in new[] { "Still", "Turned" })
            {
                anim[name].enabled = true;
                anim[name].weight = 0.5f;
            }

            anim.Sample();

            // Equal-weight blend of identity and 90 degrees (normalized) is 45 degrees.
            Assert.Equal(45f, go.transform.localEulerAngles.z, 2);
        }

        [Fact]
        public void AnimationCurve_UnsortedKeysAreSortedOnInsert()
        {
            var curve = new AnimationCurve(new Keyframe(1f, 10f, 10f, 10f), new Keyframe(0f, 0f, 10f, 10f));
            Assert.Equal(0f, curve[0].time, 4);
            Assert.Equal(1f, curve[1].time, 4);
            Assert.Equal(5f, curve.Evaluate(0.5f), 4);

            curve.keys = new[] { new Keyframe(2f, 20f, 10f, 10f), new Keyframe(0f, 0f, 10f, 10f), new Keyframe(1f, 10f, 10f, 10f) };
            Assert.Equal(0f, curve.keys[0].time, 4);
            Assert.Equal(2f, curve.keys[2].time, 4);
            Assert.Equal(15f, curve.Evaluate(1.5f), 4);
        }

        [Fact]
        public void AnimationCurve_InfiniteOutTangentStepsToNextKey()
        {
            var step = new AnimationCurve(new Keyframe(0f, 0f, 0f, float.PositiveInfinity), new Keyframe(1f, 10f, 0f, 0f));
            Assert.Equal(0f, step.Evaluate(0.5f), 4);
            Assert.Equal(0f, step.Evaluate(0.999f), 4);
            Assert.Equal(10f, step.Evaluate(1f), 4);
        }

        [Fact]
        public void AnimationCurve_InfiniteInTangentHoldsPreviousKey()
        {
            var step = new AnimationCurve(new Keyframe(0f, 0f, 0f, 0f), new Keyframe(1f, 10f, float.PositiveInfinity, 0f));
            Assert.Equal(0f, step.Evaluate(0.5f), 4);
            Assert.Equal(10f, step.Evaluate(1f), 4);
        }

        [Fact]
        public void AnimationCurve_PreWrapLoopAtNegativeTime()
        {
            var loop = AnimationCurve.Linear(0f, 0f, 1f, 10f);
            loop.preWrapMode = WrapMode.Loop;
            // -0.25 wraps to 0.75 in a 1-second span.
            Assert.Equal(7.5f, loop.Evaluate(-0.25f), 3);
        }

        [Fact]
        public void SkinnedMeshRenderer_BakeMesh_NonOriginRendererRotationScaleNormalsTangents()
        {
            var root = new GameObject("SkinnedRoot");
            root.transform.localPosition = new Vector3(10f, 0f, 0f);
            var bone = new GameObject("SkinnedBone");
            bone.transform.SetParent(root.transform, false);
            bone.transform.localPosition = new Vector3(1f, 0f, 0f);

            // Bindpose = inverse(bone world at rest) * renderer world, so the rest pose is identity.
            Matrix4x4 bind = bone.transform.worldToLocalMatrix * root.transform.localToWorldMatrix;

            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(2f, 0f, 0f) };
            mesh.normals = new[] { new Vector3(1f, 1f, 0f).normalized };
            mesh.tangents = new[] { new Vector4(1f, 1f, 0f, 1f) };
            mesh.boneWeights = new[] { new BoneWeight { boneIndex0 = 0, weight0 = 1f } };
            mesh.bindposes = new[] { bind };

            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = new[] { bone.transform };

            var rest = new Mesh();
            smr.BakeMesh(rest);
            Assert.Equal(2f, rest.vertices[0].x, 3);
            Assert.Equal(0f, rest.vertices[0].y, 3);

            // Bone rotated 90 degrees about Z and scaled non-uniformly (2, 1, 1).
            bone.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            bone.transform.localScale = new Vector3(2f, 1f, 1f);

            var baked = new Mesh();
            smr.BakeMesh(baked);

            Assert.Equal(1f, baked.vertices[0].x, 3);
            Assert.Equal(2f, baked.vertices[0].y, 3);
            Assert.Equal(0f, baked.vertices[0].z, 3);

            // Inverse-transpose normal of R*S applied to (1,1,0): R * S^-1 * (1,1,0) = (-1, 0.5, 0).
            float invSqrt5 = 1f / (float)Math.Sqrt(5.0);
            Assert.Equal(-2f * invSqrt5, baked.normals[0].x, 3);
            Assert.Equal(1f * invSqrt5, baked.normals[0].y, 3);
            Assert.Equal(0f, baked.normals[0].z, 3);

            // Tangent direction transforms like a position: R * S * (1,1,0) = (-1, 2, 0).
            Assert.Equal(-1f * invSqrt5, baked.tangents[0].x, 3);
            Assert.Equal(2f * invSqrt5, baked.tangents[0].y, 3);
            Assert.Equal(1f, baked.tangents[0].w, 3);

            // Bounds are recalculated from the baked vertices (single vertex at (1, 2, 0)).
            Assert.Equal(1f, baked.bounds.center.x, 3);
            Assert.Equal(2f, baked.bounds.center.y, 3);
        }

        [Fact]
        public void SkinnedMeshRenderer_OutOfRangeBoneIndex_SkinsAsIdentity()
        {
            var root = new GameObject("OutOfRange");
            var bone = new GameObject("Moved");
            bone.transform.SetParent(root.transform, false);
            bone.transform.localPosition = new Vector3(5f, 0f, 0f);

            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(1f, 2f, 3f) };
            mesh.boneWeights = new[] { new BoneWeight { boneIndex0 = 7, weight0 = 1f } };
            mesh.bindposes = new[] { Matrix4x4.identity };

            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = new[] { bone.transform };

            var baked = new Mesh();
            smr.BakeMesh(baked);

            Assert.Equal(1f, baked.vertices[0].x, 4);
            Assert.Equal(2f, baked.vertices[0].y, 4);
            Assert.Equal(3f, baked.vertices[0].z, 4);
        }
    }
}
