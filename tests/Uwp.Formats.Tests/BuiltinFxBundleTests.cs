using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;
using UE = UnityEngine;
using Xunit;

namespace Uwp.Formats.Tests;

[Collection("PlayerLoop")]
public class BuiltinFxBundleTests
{
    [SkippableFact]
    public void DeepSeaCameraBindsCustomSkybox()
    {
        using var bundle = BundleReader.Open(TestBundles.Require("cache.lego.com__r__catalogs__-__media__catalogs__games__city__deepsea__LegoCity_MyCity_DeepSeaExplorer.unity3d"));
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 3);
        var file = Assert.Single(loader.Files, f => f.Name == "level3");
        var cameraObject = Assert.IsType<UE.GameObject>(loader.Resolve(file, new PPtr(0, 13)));
        var skybox = Assert.IsType<UE.Skybox>(cameraObject.GetComponent<UE.Skybox>());
        Assert.True(skybox.enabled);
        var material = Assert.IsType<UE.Material>(loader.Resolve(file, new PPtr(1, 11)));
        Assert.Same(material, skybox.material);
    }

    [SkippableFact]
    public void SlenderSpaceBindsHalo()
    {
        using var bundle = BundleReader.Open(TestBundles.Require("darkhorrorgames.com__games__slender-space.unity3d"));
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader);
        var file = Assert.Single(loader.Files, f => f.Name == "level0");
        var owner = Assert.IsType<UE.GameObject>(loader.Resolve(file, new PPtr(0, 153)));
        var halo = Assert.IsType<UE.Halo>(owner.GetComponent<UE.Halo>());
        Assert.True(halo.enabled);
        Assert.Equal(0.01f, halo.size);
        Assert.Equal(new UE.Color(1f, 241f / 255f, 0f, 1f), halo.color);
    }

    [SkippableFact]
    public void RallyPointBindsLensFlareAndItsAsset()
    {
        using var bundle = BundleReader.Open(TestBundles.Require("1399645717-xform-rally-point-4.www.gamesbrigade.com__RallyPoint4.unity3d"));
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader);
        var file = Assert.Single(loader.Files, f => f.Name == "resources.assets");
        var owner = Assert.IsType<UE.GameObject>(loader.Resolve(file, new PPtr(0, 1237)));
        var lens = Assert.IsType<UE.LensFlare>(owner.GetComponent<UE.LensFlare>());
        Assert.True(lens.enabled);
        Assert.True(lens.directional);
        Assert.Equal(2f, lens.brightness);
        Assert.Equal(10f, lens.fadeSpeed);
        Assert.Equal(6, lens.ignoreLayers);
        Assert.Equal(new UE.Color(0.2352941f, 0.2352941f, 0.2352941f, 0), lens.color);
        Assert.Same(Assert.IsType<UE.Flare>(loader.Resolve(file, new PPtr(0, 1192))), lens.flare);
    }

    [SkippableFact]
    public void TransportinatorsBindsTrailAndProjector()
    {
        using var bundle = BundleReader.Open(TestBundles.Require("a.dolimg.com__media__en-US__games__phf_spl_act_transportinators_flt__Transportinators.unity3d"));
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 5);
        var trailFile = Assert.Single(loader.Files, f => f.Name == "level5");
        var trailObject = Assert.IsType<UE.GameObject>(loader.Resolve(trailFile, new PPtr(0, 4169)));
        var trail = Assert.IsType<UE.TrailRenderer>(trailObject.GetComponent<UE.TrailRenderer>());
        Assert.False(trail.enabled);
        Assert.Equal(1.3f, trail.time);
        Assert.Equal(0.12f, trail.startWidth);
        Assert.Equal(0.3f, trail.endWidth);
        Assert.Equal(0.1f, trail.minVertexDistance);
        Assert.Equal(0f, trail.EvaluateColor(1f).a);
        Assert.Same(loader.Resolve(trailFile, new PPtr(2, 66)), trail.sharedMaterial);

        loop.Boot(loader, 17);
        var projectorFile = Assert.Single(loader.Files, f => f.Name == "level17");
        var projectorObject = Assert.IsType<UE.GameObject>(loader.Resolve(projectorFile, new PPtr(0, 5023)));
        var projector = Assert.IsType<UE.Projector>(projectorObject.GetComponent<UE.Projector>());
        Assert.True(projector.enabled);
        Assert.True(projector.orthographic);
        Assert.Equal(1.6461847f, projector.orthographicSize);
        Assert.Equal(512, projector.ignoreLayers);
        Assert.Equal(5f, projector.farClipPlane);
        Assert.Same(loader.Resolve(projectorFile, new PPtr(1, 20)), projector.material);
    }
}
