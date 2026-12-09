#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using Xunit;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #99: built-in class 102 (TextMesh) is hydrated into the shim, not skipped. The synthetic test checks the
/// hydrated state from a raw object; the real-bundle test checks that the loader reaches the objects in a level.
/// Both fail on a tree without the class 102 hydration.
/// </summary>
// Loads a level into the static object registry; serialize with the other headless-load classes (#113 test).
[Collection("PlayerLoop")]
public class TextMeshLoadTests
{
    private const int ClassTextMesh = 102;

    /// <summary>
    /// A raw class 102 object with the field names of the bundles (docs/format-notes.md, section 9c). The color node
    /// uses the 4.x packed shape unless <paramref name="color"/> is given.
    /// </summary>
    private static TypeTreeObject TextMeshTree(object? color)
    {
        var o = new TypeTreeObject { TypeName = "TextMesh" };
        o["m_GameObject"] = new TypeTreeObject { TypeName = "PPtr<GameObject>" };
        o["m_Text"] = "Synthetic";
        o["m_OffsetZ"] = 0f;
        o["m_CharacterSize"] = 0.2f;
        o["m_LineSpacing"] = 1f;
        o["m_Anchor"] = 4;
        o["m_Alignment"] = 1;
        o["m_TabSize"] = 4f;
        o["m_FontSize"] = 24;
        o["m_FontStyle"] = 1;
        o["m_RichText"] = true;
        if (color is not null)
        {
            o["m_Color"] = color;
        }

        return o;
    }

    [Fact]
    public void TextMesh_Class102_HydratesShimStateFromRawObject()
    {
        var warnings = new List<string>();
        var binder = new ValueBinder(_ => null, (_, message) => warnings.Add(message));

        // Packed 4.x colour: r = 0x11, g = 0x22, b = 0x33, a = 0x80 (alpha in the top byte).
        var packed = new TypeTreeObject { TypeName = "ColorRGBA" };
        packed["rgba"] = 0x80332211u;
        TypeTreeObject raw = TextMeshTree(packed);

        UE.Object? shim = BuiltinComponentFactory.CreateShell(ClassTextMesh, raw, binder);
        Assert.NotNull(shim);
        BuiltinComponentFactory.Populate(shim!, ClassTextMesh, raw, binder);

        var mesh = Assert.IsType<UE.TextMesh>(shim);
        Assert.Equal("Synthetic", mesh.text);
        Assert.Equal(0.2f, mesh.characterSize);
        Assert.Equal(UE.TextAnchor.MiddleCenter, mesh.anchor);
        Assert.Equal(UE.TextAlignment.Center, mesh.alignment);
        Assert.Equal(24, mesh.fontSize);
        Assert.Equal(UE.FontStyle.Bold, mesh.fontStyle);
        Assert.True(mesh.richText);
        Assert.Equal(0x11 / 255f, mesh.color.r, 4);
        Assert.Equal(0x22 / 255f, mesh.color.g, 4);
        Assert.Equal(0x33 / 255f, mesh.color.b, 4);
        Assert.Equal(0x80 / 255f, mesh.color.a, 4);

        // m_Font is absent in this object: the binder leaves it null without a warning.
        Assert.Null(mesh.font);
        Assert.Empty(warnings);
    }

    [SkippableFact]
    public void BoxGame_Level1_HydratesTextMeshComponentsFromRealBundle()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");

        using BundleFile bundle = BundleReader.Open(path);

        // Same entry handling as `uwp run-headless`: game assemblies load in a real GameAssemblyLoadContext, so script
        // fields reach the sharedassets1 objects that carry the TextMesh components. A null context would never reach them.
        var entries = bundle.Entries
            .Select(e => (Name: e.Path, Data: GameAssemblyLoadContext.IsDeniedEntryPath(e.Path)
                ? Array.Empty<byte>()
                : e.ReadAllBytes()))
            .ToList();
        var alc = new GameAssemblyLoadContext(entries);

        var messages = new List<string>();
        var loader = new SceneLoader(bundle, alc, new MonoBehaviourHydrator(), messages.Add);
        loader.LoadLevel(1);

        Assert.DoesNotContain(messages, m => m.Contains("class 102", StringComparison.Ordinal));

        // Values reviewed with `uwp dump-scene` and a raw read of the class 102 objects: text '99', characterSize 0.2,
        // anchor MiddleCenter (4), alignment Center (1).
        UE.TextMesh[] meshes = UE.Resources.FindObjectsOfTypeAll(typeof(UE.TextMesh))
            .OfType<UE.TextMesh>()
            .Where(m => m.text == "99")
            .ToArray();

        Assert.NotEmpty(meshes);
        foreach (UE.TextMesh mesh in meshes)
        {
            Assert.Equal(0.2f, mesh.characterSize);
            Assert.Equal(UE.TextAnchor.MiddleCenter, mesh.anchor);
            Assert.Equal(UE.TextAlignment.Center, mesh.alignment);
        }
    }
}
