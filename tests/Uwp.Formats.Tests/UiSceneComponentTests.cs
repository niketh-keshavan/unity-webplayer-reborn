#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using Xunit;
using Xunit.Abstractions;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// uGUI scene components (#96). A scene MonoBehaviour whose script is a class in the UnityEngine.UI shim assembly
/// must be instantiated and hydrated like a game script, not reported as "script not found in game assemblies".
/// </summary>
[Collection("PlayerLoop")] // loads whole scenes into the shared static runtime; keep serial with the other scene tests
public class UiSceneComponentTests
{
    private readonly ITestOutputHelper _out;

    public UiSceneComponentTests(ITestOutputHelper output)
    {
        _out = output;
    }

    [Fact]
    public void UiScript_InstantiatesShimComponentAndHydratesSerializedField()
    {
        var loader = new SceneLoader(ResourcesFixture.BuildUiSceneEntries(), alc: null, new MonoBehaviourHydrator(), log: null);

        LoadedScene scene = loader.LoadLevel(0);

        UE.MonoBehaviour behaviour = Assert.Single(scene.Behaviours);
        var text = Assert.IsType<UE.UI.Text>(behaviour);
        Assert.Equal("Hello uGUI", text.text);
        Assert.Equal(0, loader.ScriptNotFoundCount);
        Assert.DoesNotContain(loader.Warnings, w => w.Contains("UnityEngine.UI", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void BundleWithoutUiAssembly_DoesNotIndexUiShimOrEmitItsTypeLoadWarnings()
    {
        const string bundleName = "angry-bots.unity3d";
        string path = TestBundles.Require(bundleName);
        Assert.DoesNotContain(TestBundles.Cached(path).Entries, e => Path.GetFileName(e.Name).Equals("UnityEngine.UI.dll", StringComparison.OrdinalIgnoreCase));

        var loader = TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null);
        loader.LoadLevel(0);

        Assert.DoesNotContain(loader.Warnings, warning => warning.Contains("assembly type load", StringComparison.Ordinal)
            && warning.Contains("UnityEngine.UI", StringComparison.Ordinal));
    }

    [SkippableTheory]
    [InlineData("funkypotato.com__gamez__adventure-capitalist-in-space.unity3d")]
    [InlineData("pdl.warnerbros.com__wbol__us__manfromuncle__3dgame__game.unity3d")] // ships UnityEngine.UI.dll (#84)
    public void RealBundle_UiBundle_EveryUiScriptedBehaviourIsLive(string bundleName)
    {
        string path = TestBundles.Require(bundleName);

        Dictionary<string, SerializedFile> files = ParseFiles(path);
        var loader = TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null);

        int totalExpected = 0;
        int totalTextValues = 0;
        for (int level = 0; level < loader.LevelCount; level++)
        {
            string fileKey = level == 0 ? "mainData" : "level" + (level - 1);
            Assert.True(files.TryGetValue(fileKey, out SerializedFile? file), $"Could not parse serialized file '{fileKey}' from {bundleName}.");
            int expected = CountUiScriptBehaviours(file!, files);
            totalExpected += expected;
            List<(string GameObjectName, string Text)> serializedTexts = ReadUiTexts(file!, files);
            totalTextValues += serializedTexts.Count;

            LoadedScene scene = loader.LoadLevel(level);
            foreach ((string gameObjectName, string expectedText) in serializedTexts)
            {
                Assert.Contains(scene.Behaviours.OfType<UE.UI.Text>(), text => text.text == expectedText);
            }

            int live = scene.Behaviours.Count(b => b.GetType().Assembly == GameAssemblyLoadContext.UiShimAssembly);
            _out.WriteLine($"{bundleName} level {level} ({fileKey}): UI-scripted MonoBehaviours in file={expected} live={live}");

            Assert.Equal(expected, live);
        }

        Assert.True(totalExpected > 0, $"Expected at least one UnityEngine.UI MonoBehaviour in {bundleName}.");
        Assert.True(totalTextValues > 0 || bundleName.StartsWith("pdl.", StringComparison.Ordinal),
            $"Expected a serialized UnityEngine.UI.Text field in {bundleName}.");
        Assert.DoesNotContain(loader.Warnings, w => w.Contains("script 'UnityEngine.UI", StringComparison.Ordinal)
            || w.Contains("script 'UnityEngine.EventSystems", StringComparison.Ordinal));
    }

    private static List<(string GameObjectName, string Text)> ReadUiTexts(SerializedFile file, Dictionary<string, SerializedFile> files)
    {
        var values = new List<(string GameObjectName, string Text)>();
        foreach (ObjectInfo obj in file.Objects)
        {
            if (obj.ClassId != 114 || file.ReadObject(obj) is not TypeTreeObject data
                || ScriptAssembly(file, files, data) is not { } assembly
                || !string.Equals(assembly.Replace(".dll", string.Empty, StringComparison.OrdinalIgnoreCase), "UnityEngine.UI", StringComparison.Ordinal)
                || data.GetValueOrDefault("m_Text") is not string text
                || data.GetValueOrDefault("m_GameObject") is not TypeTreeObject gameObjectRef)
            {
                continue;
            }

            var pptr = TypeTreeDeserializer.ToPPtr(gameObjectRef);
            if (pptr.IsNull || pptr.FileId != 0)
            {
                continue;
            }

            ObjectInfo? go = file.GetObject(pptr.PathId);
            if (go is not null && file.ReadObject(go) is TypeTreeObject goData && goData.GetValueOrDefault("m_Name") is string name)
            {
                values.Add((name, text));
            }
        }

        return values;
    }

    /// <summary>MonoBehaviours in <paramref name="file"/> whose MonoScript lives in the UnityEngine.UI assembly.</summary>
    private static int CountUiScriptBehaviours(SerializedFile file, Dictionary<string, SerializedFile> files)
    {
        int count = 0;
        foreach (ObjectInfo obj in file.Objects)
        {
            if (obj.ClassId != 114 || file.ReadObject(obj) is not TypeTreeObject data)
            {
                continue;
            }

            if (ScriptAssembly(file, files, data) is { } asm
                && string.Equals(asm.Replace(".dll", string.Empty, StringComparison.OrdinalIgnoreCase), "UnityEngine.UI", StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>m_Script -> MonoScript (same or external file) -> m_AssemblyName.</summary>
    private static string? ScriptAssembly(SerializedFile file, Dictionary<string, SerializedFile> files, TypeTreeObject mb)
    {
        if (mb.GetValueOrDefault("m_Script") is not TypeTreeObject scriptRef)
        {
            return null;
        }

        var pptr = TypeTreeDeserializer.ToPPtr(scriptRef);
        if (pptr.IsNull)
        {
            return null;
        }

        SerializedFile target = file;
        if (pptr.FileId != 0)
        {
            if (pptr.FileId - 1 >= file.Externals.Count)
            {
                return null;
            }

            string external = Path.GetFileName(file.Externals[pptr.FileId - 1].PathName);
            KeyValuePair<string, SerializedFile> hit = files.FirstOrDefault(kv => Path.GetFileName(kv.Key) == external);
            if (hit.Value is null)
            {
                return null;
            }

            target = hit.Value;
        }

        ObjectInfo? scriptObj = target.GetObject(pptr.PathId);
        if (scriptObj is null || target.ReadObject(scriptObj) is not TypeTreeObject script)
        {
            return null;
        }

        return script.GetValueOrDefault("m_AssemblyName") as string;
    }

    private static Dictionary<string, SerializedFile> ParseFiles(string path)
    {
        var files = new Dictionary<string, SerializedFile>(StringComparer.Ordinal);
        foreach ((string name, byte[] data) in TestBundles.Cached(path).Entries)
        {
            if (name.EndsWith(".resS", StringComparison.Ordinal)
                || name.EndsWith(".resource", StringComparison.Ordinal)
                || !(name.Equals("mainData", StringComparison.Ordinal)
                    || name.StartsWith("level", StringComparison.Ordinal)
                    || name.EndsWith(".assets", StringComparison.Ordinal)
                    || name.EndsWith(".asset", StringComparison.Ordinal)))
            {
                continue;
            }

            files[name] = SerializedFile.Parse(data, name);
        }

        return files;
    }
}
