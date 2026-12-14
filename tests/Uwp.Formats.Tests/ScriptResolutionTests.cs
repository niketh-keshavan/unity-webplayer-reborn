#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Uwp.Cli;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using Xunit;
using Xunit.Abstractions;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #182: MonoBehaviours whose script cannot be bound. Covers the per-script diagnostic and each resolution fix:
/// x86-only plugin assemblies, the pre-Unity-5 engine Terrain script, host assemblies for streamed scene bundles, and
/// the uGUI components the shim lacked.
/// </summary>
[Collection("PlayerLoop")] // materializes scenes into the shared static runtime
public class ScriptResolutionTests
{
    private const string DragonsVillage = "i.cdn.turner.com__toon__games__dragons__wild-skies__assets__village.unity3d";

    /// <summary>The host player bundle of the village, named the way the corpus flattens site paths.</summary>
    private const string DragonsMain = "i.cdn.turner.com__toon__games__dragons__wild-skies__main.unity3d";

    private readonly ITestOutputHelper _out;

    public ScriptResolutionTests(ITestOutputHelper output)
    {
        _out = output;
    }

    // ---- diagnostics ---------------------------------------------------------------------------------------------

    [Fact]
    public void UnresolvedScripts_ReportClassAssemblyAndCausePerScript()
    {
        var loader = new SceneLoader(ResourcesFixture.BuildScriptResolutionEntries(), alc: null, new StubHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        Assert.Contains(scene.Behaviours, b => b.GetType().FullName == "Game.PrefabProbe");
        IReadOnlyList<UnresolvedScript> unresolved = loader.UnresolvedScripts;
        Assert.Equal(3, unresolved.Count);

        UnresolvedScript absent = Assert.Single(unresolved, u => u.ClassName == "Absent");
        Assert.Equal(("Game", "Game.dll", ScriptResolutionFailure.TypeNotFound, 1),
            (absent.Namespace, absent.AssemblyName, absent.Reason, absent.Behaviours));
        Assert.Contains("defines no type 'Game.Absent'", absent.Detail, StringComparison.Ordinal);

        UnresolvedScript gone = Assert.Single(unresolved, u => u.ClassName == "Gone");
        Assert.Equal(ScriptResolutionFailure.AssemblyNotInBundle, gone.Reason);
        Assert.Contains("'Plugins.dll' is not in the bundle (ships: Game)", gone.Detail, StringComparison.Ordinal);

        UnresolvedScript missing = Assert.Single(unresolved, u => u.Reason == ScriptResolutionFailure.MissingScriptReference);
        Assert.Equal("<no script>", missing.Describe());

        Assert.Contains(loader.Warnings, w => w.Contains("script 'Game.Absent (Game.dll)' not resolved (TypeNotFound", StringComparison.Ordinal));
    }

    [Fact]
    public void UnresolvedScripts_CountEachSkippedBehaviourOnce()
    {
        var loader = new SceneLoader(ResourcesFixture.BuildScriptResolutionEntries(), alc: null, new StubHydrator(), log: null);

        loader.LoadLevel(0);
        loader.LoadLevel(0); // the second load materializes the same skipped behaviours again

        Assert.All(loader.UnresolvedScripts, u => Assert.Equal(1, u.Behaviours));
    }

    [Fact]
    public void PlayerReport_CarriesUnresolvedScripts()
    {
        var loader = new SceneLoader(ResourcesFixture.BuildScriptResolutionEntries(), alc: null, new StubHydrator(), log: null);
        var loop = new PlayerLoop();

        loop.Boot(loader);
        PlayerReport report = loop.Report();

        Assert.Equal(3, report.UnresolvedScripts.Count);
        Assert.Contains(report.UnresolvedScripts, u => u.ClassName == "Gone" && u.Reason == ScriptResolutionFailure.AssemblyNotInBundle);
    }

    // ---- x86-only plugin assemblies --------------------------------------------------------------------------------

    [Fact]
    public void X86OnlyAssembly_IsRefusedByThe64BitRuntimeAsShipped()
    {
        // The premise of the fix: an IL-only image flagged 32-bit-required does not load into a 64-bit process.
        Assert.True(Environment.Is64BitProcess);
        byte[] image = ResourcesFixture.BuildGameAssembly(CorFlags.ILOnly | CorFlags.Requires32Bit);
        var context = new AssemblyLoadContext("x86-premise", isCollectible: true);
        try
        {
            Assert.ThrowsAny<Exception>(() => context.LoadFromStream(new MemoryStream(image)));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void X86OnlyAssembly_LoadsAndItsScriptsResolve()
    {
        var entries = ResourcesFixture.BuildScriptResolutionEntries(CorFlags.ILOnly | CorFlags.Requires32Bit);
        var alc = new GameAssemblyLoadContext(entries);
        var loader = new SceneLoader(entries, alc, new StubHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        Assert.Contains(scene.Behaviours, b => b.GetType().FullName == "Game.PrefabProbe");
        Assert.DoesNotContain(loader.UnresolvedScripts, u => u.Reason == ScriptResolutionFailure.AssemblyLoadFailed);
        Assert.Contains(alc.ResolutionLog, r => r.Requested == "Game.dll" && r.Reason.Contains("32-bit-required", StringComparison.Ordinal));
    }

    [Fact]
    public void PeImageFlags_ClearsOnlyThe32BitFlagsOfIlOnlyImages()
    {
        byte[] flagged = ResourcesFixture.BuildGameAssembly(CorFlags.ILOnly | CorFlags.Requires32Bit | CorFlags.Prefers32Bit);
        byte[] cleared = PeImageFlags.ClearRequires32Bit(flagged)!;
        using (var pe = new PEReader(new MemoryStream(cleared)))
        {
            Assert.Equal(CorFlags.ILOnly, pe.PEHeaders.CorHeader!.Flags);
        }

        Assert.Equal(flagged.Length, cleared.Length);
        Assert.Null(PeImageFlags.ClearRequires32Bit(ResourcesFixture.BuildGameAssembly(CorFlags.ILOnly)));
        Assert.Null(PeImageFlags.ClearRequires32Bit(ResourcesFixture.BuildGameAssembly(CorFlags.Requires32Bit))); // mixed mode
        Assert.Null(PeImageFlags.ClearRequires32Bit(new byte[128]));
    }

    [SkippableFact]
    public void RealBundle_X86OnlyLibrary_ScriptsResolve()
    {
        string path = TestBundles.Require("a.dolimg.com__media__en-US__games__labr_spl_act_virtualbattletrainer__labr_spl_act_virtualbattletrainer.unity3d");
        var loader = TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        Assert.Contains(scene.Behaviours, b => b.GetType().FullName == "Gui.GuiManager");
        Assert.Empty(loader.UnresolvedScripts);
    }

    // ---- engine Terrain script -------------------------------------------------------------------------------------

    [Fact]
    public void EngineTerrainScript_AttachesTheTerrainComponent()
    {
        var loader = new SceneLoader(ResourcesFixture.BuildScriptResolutionEntries(), alc: null, new StubHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        UE.GameObject root = Assert.Single(scene.RootObjects);
        UE.Terrain terrain = Assert.IsType<UE.Terrain>(Assert.Single(root.m_Components, c => c is UE.Terrain));
        Assert.True(terrain.m_Enabled);
        Assert.Same(root, terrain.gameObject);
        Assert.DoesNotContain(loader.UnresolvedScripts, u => u.Reason == ScriptResolutionFailure.ScriptReferenceUnresolved);
    }

    [SkippableTheory]
    [InlineData("chat.kongregate.com__gamez__0015__5243__live__WebPlayer.unity3d", 1)]
    [InlineData("local.unity__catlateraldamage__catlateral_damage.unity3d", 1)]
    public void RealBundle_EngineTerrain_IsAComponentNotAnUnresolvedScript(string bundle, int terrains)
    {
        string path = TestBundles.Require(bundle);
        var loader = TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        int found = scene.RootObjects.SelectMany(AllObjects).Sum(go => go.m_Components.Count(c => c is UE.Terrain));
        Assert.True(found >= terrains, $"{bundle}: expected at least {terrains} Terrain component(s), found {found}");
        Assert.DoesNotContain(loader.UnresolvedScripts, u => u.Reason == ScriptResolutionFailure.ScriptReferenceUnresolved);
    }

    // ---- streamed scene bundles and their host -------------------------------------------------------------------

    [Fact]
    public void BundleWithoutAssemblies_ReportsNoGameAssemblies()
    {
        var loader = new SceneLoader(ResourcesFixture.BuildScriptResolutionEntries(shipGame: false), alc: null, new StubHydrator(), log: null);

        loader.LoadLevel(0);

        UnresolvedScript probe = Assert.Single(loader.UnresolvedScripts, u => u.ClassName == "PrefabProbe");
        Assert.Equal(ScriptResolutionFailure.NoGameAssemblies, probe.Reason);
        Assert.Contains("--host", probe.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void HostAssemblies_ResolveAStreamedSceneBundlesScripts()
    {
        var entries = ResourcesFixture.BuildScriptResolutionEntries(shipGame: false);
        var withHost = entries.Concat(new[] { ("Managed/Game.dll", ResourcesFixture.BuildGameAssembly()) }).ToList();
        var loader = new SceneLoader(entries, new GameAssemblyLoadContext(withHost), new StubHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        Assert.Contains(scene.Behaviours, b => b.GetType().FullName == "Game.PrefabProbe");
        Assert.DoesNotContain(loader.UnresolvedScripts, u => u.Reason == ScriptResolutionFailure.NoGameAssemblies);
    }

    [Fact]
    public void HostBundle_Locate_FindsTheFlattenedAndFolderLayouts()
    {
        string root = Path.Combine(Path.GetTempPath(), "uwp-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Flattened corpus names: site__game__assets__level beside site__game__main.
            string flat = Directory.CreateDirectory(Path.Combine(root, "flat")).FullName;
            string village = Touch(flat, "cdn__games__dragons__assets__village.unity3d");
            string main = Touch(flat, "cdn__games__dragons__main.unity3d");
            Touch(flat, "cdn__games__dragons__assets__lake.unity3d"); // sibling level: same directory, not an ancestor
            Touch(flat, "cdn__games__other__main.unity3d");          // a different game
            Assert.Equal(main, HostBundle.Locate(village, _ => true, out _));

            // Site folders: game/assets/village.unity3d below game/main.unity3d.
            string game = Directory.CreateDirectory(Path.Combine(root, "site", "game")).FullName;
            string assets = Directory.CreateDirectory(Path.Combine(game, "assets")).FullName;
            string level = Touch(assets, "village.unity3d");
            Touch(assets, "lake.unity3d");
            string player = Touch(game, "main.unity3d");
            Assert.Equal(player, HostBundle.Locate(level, _ => true, out _));

            // Only bundles that ship assemblies qualify; two at the same level are ambiguous, never guessed.
            Assert.Null(HostBundle.Locate(level, _ => false, out IReadOnlyList<string> none));
            Assert.Empty(none);
            string second = Touch(game, "loader.unity3d");
            Assert.Null(HostBundle.Locate(level, _ => true, out IReadOnlyList<string> ambiguous));
            Assert.Equal(new[] { second, player }.OrderBy(p => p, StringComparer.OrdinalIgnoreCase), ambiguous);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [SkippableFact]
    public void RealBundle_DragonsVillage_WithHostAssemblies_HasLiveBehaviours()
    {
        string village = TestBundles.Require(DragonsVillage);
        string host = TestBundles.Require(DragonsMain);
        CachedBundle cached = TestBundles.Cached(village);
        var alcEntries = HostBundle.WithHostAssemblies(cached.Entries, village, host, log: null, out string? used);
        Assert.Equal(host, used);
        var loader = new SceneLoader(cached.Entries, new GameAssemblyLoadContext(alcEntries), new MonoBehaviourHydrator(), log: null,
            cached.LevelCount);

        LoadedScene scene = loader.LoadLevel(0);

        int unresolved = loader.UnresolvedScripts.Sum(u => u.Behaviours);
        _out.WriteLine($"village + host: {scene.Behaviours.Count} behaviours, {loader.UnresolvedScripts.Count} unresolved scripts ({unresolved} behaviours)");
        foreach (UnresolvedScript u in loader.UnresolvedScripts)
        {
            _out.WriteLine($"  x{u.Behaviours} {u.Describe()}: {u.Reason}: {u.Detail}");
        }

        // Without the host every one of the level's 516 MonoBehaviours is skipped (0 live).
        Assert.True(scene.Behaviours.Count >= 500, $"expected at least 500 live behaviours, got {scene.Behaviours.Count}");
        Assert.Equal(0, unresolved);
    }

    [SkippableFact]
    public void RealBundle_DragonsHost_IsFoundNextToTheVillageWithoutHost()
    {
        string village = TestBundles.Require(DragonsVillage);
        string host = TestBundles.Require(DragonsMain);
        string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "uwp-host-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            // The corpus layout: the player bundle sits beside the level under its flattened site path.
            string sibling = Path.Combine(dir, DragonsMain);
            File.Copy(host, sibling);
            var messages = new List<string>();

            List<(string Name, byte[] Data)> entries = HostBundle.WithHostAssemblies(
                TestBundles.Cached(village).Entries, Path.Combine(dir, DragonsVillage), hostPath: null, messages.Add, out string? used);

            Assert.Equal(sibling, used);
            Assert.Contains(entries, e => e.Name.EndsWith("Assembly-CSharp.dll", StringComparison.Ordinal));
            Assert.Contains(messages, m => m.Contains(DragonsMain, StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [SkippableFact]
    public void RealBundle_DragonsVillage_AloneExplainsTheMissingHost()
    {
        string village = TestBundles.Require(DragonsVillage);
        var loader = TestBundles.NewLoader(village, new StubHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        Assert.Empty(scene.Behaviours);
        Assert.NotEmpty(loader.UnresolvedScripts);
        Assert.All(loader.UnresolvedScripts, u => Assert.Equal(ScriptResolutionFailure.NoGameAssemblies, u.Reason));
    }

    // ---- damaged images and native-only DLLs -----------------------------------------------------------------------

    /// <summary>Plausible content of a native (x86) plugin DLL: MZ header, no CLI metadata.</summary>
    private static byte[] NativeDllBytes() =>
        Encoding.ASCII.GetBytes("MZ\x90\x00\x03\x00\x00\x00\x04\x00\x00\x00\xFF\xFF\x00\x00native plugin").Concat(new byte[240]).ToArray();

    [Fact]
    public void GameAssemblyLoadContext_ToleratesDamagedImages()
    {
        // A damaged but accepted image must stay a per-assembly diagnostic: neither the rewriter nor the 32-bit flag
        // patch may abort the constructor and turn the whole bundle into a boot failure.
        byte[] good = ResourcesFixture.BuildGameAssembly();
        byte[] truncated = good.AsSpan(0, Math.Min(300, good.Length)).ToArray();
        byte[] badDos = (byte[])good.Clone();
        badDos[0] = 0x4d; // break the DOS magic but keep the length
        badDos[1] = 0x00;

        var entries = new List<(string, byte[])>
        {
            ("Managed/Game.dll", good),
            ("Native/Plugin.dll", NativeDllBytes()),
            ("Broken/Truncated.dll", truncated),
            ("Broken/Dos.dll", badDos),
        };
        var alc = new GameAssemblyLoadContext(entries);

        Assert.Contains(alc.FindMonoBehaviourTypes(), t => t.FullName == "Game.PrefabProbe");
        Assert.Contains(alc.ResolutionLog, r => r.Requested == "Native/Plugin.dll" && r.Decision == AssemblyResolutionDecision.SkippedNotManaged);
    }

    [Fact]
    public void PeImageFlags_ReturnsNullInsteadOfThrowingOnDamagedImages()
    {
        byte[] flagged = ResourcesFixture.BuildGameAssembly(CorFlags.ILOnly | CorFlags.Requires32Bit);
        Assert.Null(PeImageFlags.ClearRequires32Bit(flagged.AsSpan(0, Math.Min(200, flagged.Length)).ToArray())); // truncated
        byte[] badDos = (byte[])flagged.Clone();
        badDos[0] = 0x4d;
        badDos[1] = 0x00;
        Assert.Null(PeImageFlags.ClearRequires32Bit(badDos));
        Assert.Null(PeImageFlags.ClearRequires32Bit(new byte[64]));
    }

    [Fact]
    public void ShipsAssemblies_RequiresAManagedImage()
    {
        // A native plugin DLL is not a CLI image, so it must not make a bundle a host candidate.
        Assert.False(HostBundle.ShipsAssemblies(new[] { ("Native/Plugin.dll", NativeDllBytes()) }));
        Assert.True(HostBundle.ShipsAssemblies(new[] { ("Managed/Game.dll", ResourcesFixture.BuildGameAssembly()) }));
        Assert.False(HostBundle.ShipsAssemblies(new[] { ("mainData", new byte[32]) }));
    }

    [Fact]
    public void HostBundle_Locate_RefusesANativeOnlyCandidate()
    {
        string root = Path.Combine(Path.GetTempPath(), "uwp-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
            string assets = Directory.CreateDirectory(Path.Combine(game, "assets")).FullName;

            var mainData = new byte[64];
            string village = Touch(assets, "village.unity3d");
            File.WriteAllBytes(village, SyntheticBundleBuilder.BuildLegacyBundle(
                "UnityRaw", 3, "3.5.7f6", "3.5.7f6", new[] { ("mainData", mainData) }));

            string player = Touch(game, "main.unity3d");
            File.WriteAllBytes(player, SyntheticBundleBuilder.BuildLegacyBundle(
                "UnityRaw", 3, "3.5.7f6", "3.5.7f6",
                new[] { ("Managed/Game.dll", ResourcesFixture.BuildGameAssembly()), ("mainData", mainData) }));

            // A native-only plugin bundle one level up: not a host candidate, and it must not make the level ambiguous.
            string pool = Touch(game, "pool.unity3d");
            File.WriteAllBytes(pool, SyntheticBundleBuilder.BuildLegacyBundle(
                "UnityRaw", 3, "3.5.7f6", "3.5.7f6",
                new[] { ("Native/Plugin.dll", NativeDllBytes()), ("mainData", mainData) }));

            Assert.Equal(player, HostBundle.Locate(village, null, out _));

            // Without the managed host, the native-only bundle must not be adopted either.
            File.Delete(player);
            Assert.Null(HostBundle.Locate(village, null, out IReadOnlyList<string> none));
            Assert.Empty(none);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WithHostAssemblies_LooksForAHostWhenOnlyNativeDllsShip()
    {
        string root = Path.Combine(Path.GetTempPath(), "uwp-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
            string assets = Directory.CreateDirectory(Path.Combine(game, "assets")).FullName;

            var mainData = new byte[64];
            string village = Touch(assets, "village.unity3d");
            File.WriteAllBytes(village, SyntheticBundleBuilder.BuildLegacyBundle(
                "UnityRaw", 3, "3.5.7f6", "3.5.7f6",
                new[] { ("Native/Plugin.dll", NativeDllBytes()), ("mainData", mainData) }));

            string player = Touch(game, "main.unity3d");
            File.WriteAllBytes(player, SyntheticBundleBuilder.BuildLegacyBundle(
                "UnityRaw", 3, "3.5.7f6", "3.5.7f6",
                new[] { ("Managed/Game.dll", ResourcesFixture.BuildGameAssembly()), ("mainData", mainData) }));

            // The village ships only a native DLL: that is not "assemblies of its own", so the host is found.
            var entries = new List<(string, byte[])> { ("Native/Plugin.dll", NativeDllBytes()), ("mainData", mainData) };
            var messages = new List<string>();
            List<(string Name, byte[] Data)> withHost = HostBundle.WithHostAssemblies(entries, village, hostPath: null, messages.Add, out string? host);

            Assert.Equal(player, host);
            Assert.Contains(withHost, e => e.Name.EndsWith("Game.dll", StringComparison.Ordinal));
            Assert.Contains(messages, m => m.Contains("main.unity3d", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ---- uGUI components ---------------------------------------------------------------------------------------

    [SkippableFact]
    public void RealBundle_EscapeNeverland_UiScriptsResolve()
    {
        string path = TestBundles.Require("www.cartoonnetwork.com__promos__201509_pan_games__game_EscapeNeverlandGame__Web.unity3d");
        var loader = TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        Assert.Contains(scene.Behaviours, b => b is UE.UI.Slider);
        Assert.Contains(scene.Behaviours, b => b is UE.UI.HorizontalLayoutGroup);
        Assert.Contains(scene.Behaviours, b => b is UE.UI.AspectRatioFitter);
        Assert.DoesNotContain(loader.UnresolvedScripts, u => u.AssemblyName.StartsWith("UnityEngine.UI", StringComparison.Ordinal));
    }

    // ---- CLI -----------------------------------------------------------------------------------------------------

    [SkippableFact]
    public void RunHeadlessJson_ListsUnresolvedScriptsWithTheirCause()
    {
        string path = TestBundles.Require("chat.kongregate.com__gamez__0017__3556__live__Web.unity3d");
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "1", "--json" }, stdout, stderr);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        JsonElement scripts = doc.RootElement.GetProperty("Report").GetProperty("UnresolvedScripts");
        JsonElement taker = Assert.Single(scripts.EnumerateArray(), s => s.GetProperty("ClassName").GetString() == "ScreenshotTaker");
        Assert.Equal("Assembly-CSharp.dll", taker.GetProperty("AssemblyName").GetString());
        Assert.Equal("TypeNotFound", taker.GetProperty("Reason").GetString());
        Assert.Equal(1, taker.GetProperty("Behaviours").GetInt32());
    }

    private static IEnumerable<UE.GameObject> AllObjects(UE.GameObject root)
    {
        yield return root;
        foreach (UE.Transform child in root.m_Transform.m_Children)
        {
            foreach (UE.GameObject go in AllObjects(child.gameObject))
            {
                yield return go;
            }
        }
    }

    private static string Touch(string dir, string name)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }
}
