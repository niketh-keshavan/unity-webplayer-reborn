#nullable enable

using Uwp.Backend.SilkGL;
using Xunit;
using UE = UnityEngine;

namespace Uwp.Backend.SilkGL.Tests;

/// <summary>
/// Issue #191: GlSceneRenderer draws a SkinnedMeshRenderer's CPU-deformed mesh when it has bones, bind poses and
/// bone weights, and the shared mesh in rest pose otherwise. No GL context is needed to decide which mesh it draws.
/// </summary>
public class SkinnedDrawMeshTests
{
    private static UE.SkinnedMeshRenderer Renderer(bool withBones, out UE.Transform bone)
    {
        var go = new UE.GameObject("Skinned");
        var root = new UE.GameObject("Root");
        var boneGo = new UE.GameObject("Bone");
        boneGo.transform.SetParent(root.transform, false);

        var mesh = new UE.Mesh();
        mesh.vertices = new[] { new UE.Vector3(1f, 0f, 0f), new UE.Vector3(0f, 1f, 0f), new UE.Vector3(0f, 0f, 1f) };
        mesh.normals = new[] { new UE.Vector3(0f, 0f, 1f), new UE.Vector3(0f, 0f, 1f), new UE.Vector3(0f, 1f, 0f) };
        mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
        mesh.boneWeights = new[]
        {
            new UE.BoneWeight { boneIndex0 = 0, weight0 = 1f },
            new UE.BoneWeight { boneIndex0 = 0, weight0 = 1f },
            new UE.BoneWeight { boneIndex0 = 0, weight0 = 1f },
        };
        mesh.bindposes = new[] { UE.Matrix4x4.identity };

        var smr = go.AddComponent<UE.SkinnedMeshRenderer>();
        smr.sharedMesh = mesh;
        if (withBones)
        {
            smr.bones = new[] { boneGo.transform };
        }

        bone = boneGo.transform;
        return smr;
    }

    [Fact]
    public void Bones_present_draws_the_deformed_mesh_and_follows_the_bone()
    {
        UE.SkinnedMeshRenderer smr = Renderer(withBones: true, out UE.Transform bone);
        var renderer = new GlSceneRenderer();

        UE.Mesh rest = smr.sharedMesh;
        UE.Mesh first = renderer.SkinnedDrawMesh(smr, out _)!;
        Assert.NotNull(first);
        Assert.NotSame(rest, first);
        Assert.Equal(rest.GetTriangles(0), first.GetTriangles(0));
        Assert.Equal(rest.uv.Length, first.uv.Length);

        bone.localPosition = new UE.Vector3(2f, 0f, 0f);
        UE.Mesh moved = renderer.SkinnedDrawMesh(smr, out _)!;
        Assert.Same(first, moved);
        Assert.Equal(3f, moved.vertices[0].x, 4);
    }

    [Fact]
    public void Skinned_draw_refresh_seam_receives_deformed_vertices_on_each_frame()
    {
        UE.SkinnedMeshRenderer smr = Renderer(withBones: true, out UE.Transform bone);
        var renderer = new GlSceneRenderer();
        var refreshed = new System.Collections.Generic.List<UE.Vector3[]>();
        void Refresh(UE.Mesh mesh) => refreshed.Add(mesh.vertices);

        renderer.SkinnedDrawMesh(smr, out _, Refresh);
        bone.localPosition = new UE.Vector3(2f, 0f, 0f);
        renderer.SkinnedDrawMesh(smr, out _, Refresh);

        Assert.Equal(2, refreshed.Count);
        Assert.Equal(3f, refreshed[1][0].x, 4);
    }

    [Fact]
    public void No_bones_draws_the_shared_mesh_in_rest_pose()
    {
        UE.SkinnedMeshRenderer smr = Renderer(withBones: false, out _);
        var renderer = new GlSceneRenderer();

        UE.Mesh drawn = renderer.SkinnedDrawMesh(smr, out GpuMesh? uploaded)!;
        Assert.Same(smr.sharedMesh, drawn);
        Assert.Null(uploaded);
    }
}
