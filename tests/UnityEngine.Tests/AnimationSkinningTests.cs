using System;
using UnityEngine;
using Xunit;

namespace UnityEngine.Tests
{
    public class AnimationSkinningTests
    {
        [Fact]
        public void AnimationCurve_HermiteAndLinearEvaluation()
        {
            AnimationCurve linear = AnimationCurve.Linear(0f, 0f, 2f, 10f);
            Assert.Equal(0f, linear.Evaluate(-1f), 4);
            Assert.Equal(0f, linear.Evaluate(0f), 4);
            Assert.Equal(5f, linear.Evaluate(1f), 4);
            Assert.Equal(10f, linear.Evaluate(2f), 4);
            Assert.Equal(10f, linear.Evaluate(3f), 4);

            // Custom Hermite tangents: flat at start (0), slope 2 at end (1).
            var hermite = new AnimationCurve(
                new Keyframe(0f, 0f, 0f, 0f),
                new Keyframe(1f, 1f, 2f, 2f));
            // At u = 0.5: h00*0 + h10*0 + h01*1 + h11*2 = 0.5 + (-0.125)*2 = 0.25
            Assert.Equal(0.25f, hermite.Evaluate(0.5f), 4);
        }

        [Fact]
        public void AnimationCurve_WrapModes_LoopAndPingPong()
        {
            AnimationCurve loop = AnimationCurve.Linear(0f, 0f, 1f, 10f);
            loop.postWrapMode = WrapMode.Loop;
            Assert.Equal(2.5f, loop.Evaluate(1.25f), 3);

            AnimationCurve pingPong = AnimationCurve.Linear(0f, 0f, 1f, 10f);
            pingPong.postWrapMode = WrapMode.PingPong;
            Assert.Equal(7.5f, pingPong.Evaluate(1.25f), 3);
        }

        [Fact]
        public void AnimationClip_SamplesChildTransform_AndFloatProperty()
        {
            var root = new GameObject("Root");
            var child = new GameObject("Arm");
            child.transform.SetParent(root.transform, false);

            var anim = root.AddComponent<Animation>();
            var clip = new AnimationClip { name = "MoveArm", length = 2f, wrapMode = WrapMode.ClampForever };
            clip.SetCurve("Arm", typeof(Transform), "m_LocalPosition.x", AnimationCurve.Linear(0f, 0f, 2f, 4f));
            clip.SetCurve("Arm", typeof(Transform), "m_LocalScale.y", AnimationCurve.Linear(0f, 1f, 2f, 3f));

            anim.AddClip(clip, "MoveArm");
            anim.Play("MoveArm");
            anim["MoveArm"].normalizedTime = 0.5f;
            anim.Sample();

            Assert.Equal(2f, child.transform.localPosition.x, 3);
            Assert.Equal(2f, child.transform.localScale.y, 3);
        }

        [Fact]
        public void Animation_CrossFade_BlendsTwoClips()
        {
            var go = new GameObject("Actor");
            var anim = go.AddComponent<Animation>();

            var clipA = new AnimationClip { name = "A", length = 1f, wrapMode = WrapMode.Loop };
            clipA.SetCurve(string.Empty, typeof(Transform), "m_LocalPosition.x", AnimationCurve.Constant(0f, 1f, 0f));

            var clipB = new AnimationClip { name = "B", length = 1f, wrapMode = WrapMode.Loop };
            clipB.SetCurve(string.Empty, typeof(Transform), "m_LocalPosition.x", AnimationCurve.Constant(0f, 1f, 10f));

            anim.AddClip(clipA, "A");
            anim.AddClip(clipB, "B");
            anim.Play("A");
            anim.CrossFade("B", 1f);

            AnimationRuntime.Tick(0.5f);
            Assert.Equal(5f, go.transform.localPosition.x, 2);

            AnimationRuntime.Tick(0.5f);
            Assert.Equal(10f, go.transform.localPosition.x, 2);
        }

        [Fact]
        public void SkinnedMeshRenderer_DeformForDraw_FollowsBoneTransformAndReusesBuffers()
        {
            var root = new GameObject("SkinnedDraw");
            var bone = new GameObject("Bone");
            bone.transform.SetParent(root.transform, false);

            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f) };
            mesh.normals = new[] { new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f) };
            mesh.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            };
            mesh.bindposes = new[] { Matrix4x4.identity };

            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = new[] { bone.transform };

            var scratch = new SkinnedMeshRenderer.SkinScratch();
            Mesh rest = smr.DeformForDraw(scratch);
            Assert.NotNull(rest);
            Assert.Equal(1f, rest.vertices[0].x, 4);

            var moved = new Vector3(3f, 2f, 0f);
            bone.transform.localPosition = moved;
            Mesh first = smr.DeformForDraw(scratch);
            Assert.Same(rest, first);
            // The skin matrix is worldToLocal(renderer) * boneToWorld * bindpose, so every vertex follows the bone.
            Assert.Equal(4f, first.vertices[0].x, 4);
            Assert.Equal(3f, first.vertices[1].y, 4);
            // A pure translation leaves a unit normal pointing the same way.
            Assert.Equal(1f, first.normals[0].z, 4);

            // Second call reuses the same vertex arrays: no per-frame allocation proportional to vertices.
            Mesh second = smr.DeformForDraw(scratch);
            Assert.Same(first, second);
            Assert.Same(scratch.Vertices, second.vertices);

            // Buffer identity is stable across frames; only the values change.
            bone.transform.localPosition = new Vector3(0f, 0f, 5f);
            Mesh third = smr.DeformForDraw(scratch);
            Assert.Same(scratch.Vertices, third.vertices);
            Assert.Equal(5f, third.vertices[0].z, 4);
        }

        [Fact]
        public void SkinnedMeshRenderer_DeformForDraw_WithoutBonesOrWeights_DrawsRestPose()
        {
            var root = new GameObject("SkinnedRest");
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(1f, 2f, 3f) };
            mesh.normals = new[] { new Vector3(0f, 1f, 0f) };

            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;

            var scratch = new SkinnedMeshRenderer.SkinScratch();
            Assert.Null(smr.DeformForDraw(scratch));

            // Bones but no bind poses or weights is also rest pose: the caller then draws sharedMesh.
            var bone = new GameObject("Bone").transform;
            smr.bones = new[] { bone };
            Assert.Null(smr.DeformForDraw(scratch));
        }

        [Fact]
        public void SkinnedMeshRenderer_BakeMesh_TransformsVerticesAndNormals()
        {
            var root = new GameObject("Skinned");
            var bone0 = new GameObject("Bone0");
            var bone1 = new GameObject("Bone1");
            bone0.transform.SetParent(root.transform, false);
            bone1.transform.SetParent(root.transform, false);

            // Bindposes are identity (bones start at origin).
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f) };
            mesh.normals = new[] { new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f) };
            mesh.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f }
            };
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };

            // Move bone0 by (2, 0, 0) and bone1 by (0, 4, 0).
            bone0.transform.localPosition = new Vector3(2f, 0f, 0f);
            bone1.transform.localPosition = new Vector3(0f, 4f, 0f);

            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = new[] { bone0.transform, bone1.transform };

            var baked = new Mesh();
            smr.BakeMesh(baked);

            Assert.Equal(3f, baked.vertices[0].x, 3);
            Assert.Equal(0f, baked.vertices[0].y, 3);

            // Vertex 1: (0,1,0) * 0.5 + (2,0,0)*0.5 + (0,4,0)*0.5 = (1, 3, 0)
            Assert.Equal(1f, baked.vertices[1].x, 3);
            Assert.Equal(3f, baked.vertices[1].y, 3);
        }

        [Fact]
        public void SkinnedMeshRenderer_MissingBonesOrBindposes_FallsBackSafely()
        {
            var root = new GameObject("SkinnedFallback");
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(1f, 2f, 3f) };
            mesh.boneWeights = new[] { new BoneWeight { boneIndex0 = 0, weight0 = 1f } };

            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = new Transform[1]; // null bone entry

            var baked = new Mesh();
            smr.BakeMesh(baked);

            Assert.Equal(1f, baked.vertices[0].x, 4);
            Assert.Equal(2f, baked.vertices[0].y, 4);
            Assert.Equal(3f, baked.vertices[0].z, 4);
        }
    }
}
