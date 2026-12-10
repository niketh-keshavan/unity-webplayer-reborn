#nullable enable

using System;
using System.Linq;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using UnityEngine;
using UnityEngine.Internal;
using Xunit;
using Xunit.Abstractions;

namespace Uwp.Formats.Tests;

/// <summary>Probes for the per-OnGUI state reset (#185).</summary>
public static class GuiStateProbes
{
    /// <summary>Leaves GUI.color black at alpha 0, GUI.enabled off and a scaled matrix behind, like a fader.</summary>
    public class LeakyFader : MonoBehaviour
    {
        public static Color ColourAtStart;

        private void OnGUI()
        {
            ColourAtStart = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0f);
            GUI.contentColor = Color.red;
            GUI.backgroundColor = Color.yellow;
            GUI.enabled = false;
            GUI.matrix = Matrix4x4.Scale(new Vector3(2f, 2f, 1f));
        }
    }

    /// <summary>Records the GUI state its OnGUI starts with.</summary>
    public class Observer : MonoBehaviour
    {
        public static Color Colour, Content, Background;
        public static bool Enabled;
        public static Matrix4x4 Matrix;

        private void OnGUI()
        {
            Colour = GUI.color;
            Content = GUI.contentColor;
            Background = GUI.backgroundColor;
            Enabled = GUI.enabled;
            Matrix = GUI.matrix;
        }
    }
}

/// <summary>
/// Loader and GUI causes behind the #185 flat/near-black screenshots, checked through the production entry points
/// (PlayerLoop OnGUI pass, SceneLoader hydration).
/// </summary>
[Collection("PlayerLoop")]
public class BlankRenderBundleTests
{
    private readonly ITestOutputHelper _out;

    public BlankRenderBundleTests(ITestOutputHelper output) => _out = output;

    private sealed class OneScene : ISceneLoader
    {
        private readonly Func<LoadedScene> _load;
        public OneScene(Func<LoadedScene> load) => _load = load;
        public int LevelCount => 1;
        public LoadedScene LoadLevel(int index) => _load();
    }

    private static void Isolate()
    {
        foreach (UnityEngine.Object o in ObjectRegistry.Snapshot())
        {
            if (!o.m_IsDestroyed) ObjectLifetime.DestroyNow(o);
        }

        Scheduler.Reset();
    }

    private static T Place<T>(string name) where T : MonoBehaviour
    {
        var go = new GameObject(name);
        go.m_ActiveSelf = false;
        T c = go.AddComponent<T>();
        go.m_ActiveSelf = true;
        return c;
    }

    [Fact]
    public void EveryOnGuiStartsWithDefaultColourEnabledAndMatrix()
    {
        Isolate();
        // Registry order is creation order: the fader runs first, then the observer.
        var fader = Place<GuiStateProbes.LeakyFader>("Fader");
        var observer = Place<GuiStateProbes.Observer>("Observer");
        var loop = new PlayerLoop();
        loop.Boot(new OneScene(() => new LoadedScene("level0", new GameObject[0], new MonoBehaviour[] { fader, observer }, new string[0])), 0);

        loop.Step();
        loop.Step();

        Assert.Equal(Color.white, GuiStateProbes.Observer.Colour);
        Assert.Equal(Color.white, GuiStateProbes.Observer.Content);
        Assert.Equal(Color.white, GuiStateProbes.Observer.Background);
        Assert.True(GuiStateProbes.Observer.Enabled);
        Assert.Equal(Matrix4x4.identity, GuiStateProbes.Observer.Matrix);
        // The fader's own second frame starts clean too.
        Assert.Equal(Color.white, GuiStateProbes.LeakyFader.ColourAtStart);
        Assert.Equal(0, loop.Report().ExceptionTotal);
    }

    /// <summary>
    /// Kongregate chat game 0015 (Unity 3.5.5) stores its meshes in the 3.x VertexData layout: four m_Streams with
    /// channel masks and no m_Channels. They loaded with no vertices, so the scene drew only the sky.
    /// </summary>
    [SkippableFact]
    public void Unity35StreamMaskMeshesLoadWithVerticesAndValidTriangles()
    {
        string path = TestBundles.Require("chat.kongregate.com__gamez__0015__5243__live__WebPlayer.unity3d");
        Isolate();
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);

        var meshes = ObjectRegistry.OfType<MeshFilter>().Select(f => f.sharedMesh).Where(m => m != null).Distinct().ToList();
        _out.WriteLine($"{meshes.Count} meshes, {meshes.Count(m => m.vertexCount > 0)} with vertices");
        Assert.True(meshes.Count >= 10, $"expected the level's meshes, found {meshes.Count}");
        Assert.All(meshes, m => Assert.True(m.vertexCount > 0, $"mesh '{m.name}' has no vertices"));
        Mesh big = meshes.OrderByDescending(m => m.vertexCount).First();
        Assert.Equal(big.vertexCount, big.normals.Length);
        Assert.Equal(big.vertexCount, big.uv.Length);
        for (int s = 0; s < big.subMeshCount; s++)
        {
            int[] tris = big.GetTriangles(s);
            Assert.True(tris.Length > 0 && tris.Length % 3 == 0);
            Assert.All(tris, i => Assert.InRange(i, 0, big.vertexCount - 1));
        }
    }

    /// <summary>
    /// Dragons: Wild Skies (Unity 3.5.7): compressed meshes (m_MeshCompression 3, empty VertexData) now decode, and the
    /// cameras keep their serialized culling mask and viewport. Its FX cameras see only layer 19, so with the mask
    /// hydrated they no longer draw the whole world over the (script-driven, #182) main cameras.
    /// </summary>
    [SkippableFact]
    public void CompressedMeshesDecodeAndCamerasKeepTheirCullingMask()
    {
        string path = TestBundles.Require("i.cdn.turner.com__toon__games__dragons__wild-skies__assets__village.unity3d");
        Isolate();
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);

        Mesh[] all = ObjectRegistry.OfType<Mesh>().ToArray();
        Mesh house = Assert.Single(all, m => m.name == "viking_house_hiccup_lod_0");
        Assert.True(house.vertexCount > 100, $"compressed mesh decoded {house.vertexCount} vertices");
        Assert.All(house.triangles, i => Assert.InRange(i, 0, house.vertexCount - 1));
        int empty = all.Count(m => m.vertexCount == 0);
        _out.WriteLine($"{all.Length} meshes, {empty} without vertices");
        Assert.True(empty * 20 < all.Length, $"{empty} of {all.Length} meshes still have no vertices");

        Camera fx = Assert.Single(ObjectRegistry.OfType<Camera>(), c => c.gameObject.name == "CameraFX-High");
        Assert.Equal(1 << 19, fx.cullingMask);
        Assert.Equal(new Rect(0f, 0f, 1f, 1f), fx.rect);
        Assert.Contains(ObjectRegistry.OfType<Camera>(), c => c.cullingMask == -1);
    }
}
