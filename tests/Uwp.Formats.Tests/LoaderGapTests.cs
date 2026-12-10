using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uwp.Formats.Assets;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>Loader gaps from issue #31: mesh VertexData, DXT/RGB565 textures, quiet built-in classes.</summary>
public class LoaderGapTests
{
    [Fact]
    public void AnimationClipHydration_keeps_empty_path_position_curves_on_its_own_transform()
    {
        var binder = new ValueBinder(_ => null, (_, _) => { });
        var rawClip = new TypeTreeObject
        {
            ["m_Name"] = "RootMotion",
            ["m_SampleRate"] = 30f,
            ["m_WrapMode"] = (int)UE.WrapMode.ClampForever,
            ["m_PositionCurves"] = new List<object?>
            {
                new TypeTreeObject
                {
                    ["path"] = string.Empty,
                    ["curve"] = new TypeTreeObject
                    {
                        ["m_Curve"] = new List<object?>
                        {
                            new TypeTreeObject
                            {
                                ["time"] = 0f,
                                ["value"] = new TypeTreeObject { ["x"] = 0f, ["y"] = 0f, ["z"] = 0f },
                                ["inSlope"] = new TypeTreeObject { ["x"] = 0f, ["y"] = 0f, ["z"] = 0f },
                                ["outSlope"] = new TypeTreeObject { ["x"] = 2f, ["y"] = 0f, ["z"] = 0f },
                            },
                            new TypeTreeObject
                            {
                                ["time"] = 1f,
                                ["value"] = new TypeTreeObject { ["x"] = 2f, ["y"] = 0f, ["z"] = 0f },
                                ["inSlope"] = new TypeTreeObject { ["x"] = 2f, ["y"] = 0f, ["z"] = 0f },
                                ["outSlope"] = new TypeTreeObject { ["x"] = 0f, ["y"] = 0f, ["z"] = 0f },
                            },
                        },
                    },
                },
            },
        };
        UE.AnimationClip clip = Assert.IsType<UE.AnimationClip>(BuiltinComponentFactory.CreateShell(74, rawClip, binder));
        BuiltinComponentFactory.Populate(clip, 74, rawClip, binder);

        clip.name = "RootMotion";
        var gameObject = new UE.GameObject("AnimatedRoot");
        UE.Animation animation = gameObject.AddComponent<UE.Animation>();
        animation.AddClip(clip, clip.name);
        animation.Play(clip.name);
        UE.AnimationState state = animation[clip.name];
        state.time = 0.5f;
        animation.Sample();

        Assert.Equal(1f, gameObject.transform.localPosition.x, precision: 4);
    }

    // ---- TextureCodec ----------------------------------------------------------------------------------------

    [Fact]
    public void LevelByteSize_uses_block_counts_for_dxt()
    {
        Assert.Equal(32, TextureCodec.LevelByteSize(TextureCodec.DXT1, 5, 5)); // 2x2 blocks * 8
        Assert.Equal(64, TextureCodec.LevelByteSize(TextureCodec.DXT5, 5, 5)); // 2x2 blocks * 16
        Assert.Equal(-1, TextureCodec.LevelByteSize(999, 4, 4));
    }

    [Fact]
    public void Dxt1_solid_block_decodes_to_the_endpoint_color()
    {
        // c0 = pure red (RGB565 0xF800) > c1 = black, all indices 0 -> every texel is c0.
        byte[] block = { 0x00, 0xF8, 0x00, 0x00, 0, 0, 0, 0 };
        byte[]? rgba = TextureCodec.DecodeRgba(TextureCodec.DXT1, 4, 4, block);

        Assert.NotNull(rgba);
        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, rgba![(i * 4)..(i * 4 + 4)]);
        }
    }

    [Fact]
    public void Dxt1_index_selects_interpolated_palette_entry()
    {
        // c0 = white, c1 = black: index 2 is (2*255 + 0)/3 = 170 for c0 > c1. Texel 0 uses index 2; the rest use 0.
        byte[] block = { 0xFF, 0xFF, 0x00, 0x00, 0x02, 0, 0, 0 };
        byte[]? rgba = TextureCodec.DecodeRgba(TextureCodec.DXT1, 4, 4, block);

        Assert.Equal(170, rgba![0]);
        Assert.Equal(255, rgba[4]);
    }

    [Fact]
    public void Dxt5_alpha_block_uses_interpolated_alpha()
    {
        // Alpha endpoints 255 and 0 (a0 > a1):
        // selector 0 -> 255, 1 -> 0, 2 -> (6*255)/7 = 218, 3 -> (5*255)/7 = 182,
        // 4 -> (4*255)/7 = 145, 5 -> (3*255)/7 = 109, 6 -> (2*255)/7 = 72, 7 -> (1*255)/7 = 36.
        byte[] alpha = { 255, 0 };
        ulong bits = 0;
        for (int i = 0; i < 16; i++)
        {
            ulong sel = (ulong)(i < 8 ? i : 2);
            bits |= sel << (3 * i);
        }

        byte[] alphaBits = { (byte)bits, (byte)(bits >> 8), (byte)(bits >> 16), (byte)(bits >> 24), (byte)(bits >> 32), (byte)(bits >> 40) };
        byte[] color = { 0xFF, 0xFF, 0x00, 0x00, 0, 0, 0, 0 };
        byte[] block = alpha.Concat(alphaBits).Concat(color).ToArray();

        byte[]? rgba = TextureCodec.DecodeRgba(TextureCodec.DXT5, 4, 4, block);

        Assert.NotNull(rgba);
        byte[] expected = { 255, 0, 218, 182, 145, 109, 72, 36 };
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], rgba![i * 4 + 3]);
        }

        Assert.Equal(218, rgba![8 * 4 + 3]);
        Assert.Equal(255, rgba[0]);
    }

    [Fact]
    public void Rgb565_expands_to_full_range()
    {
        byte[] data = { 0xFF, 0xFF, 0x1F, 0x00 }; // white, then pure blue
        byte[]? rgba = TextureCodec.DecodeRgba(TextureCodec.RGB565, 2, 1, data);

        Assert.Equal(new byte[] { 255, 255, 255, 255 }, rgba![0..4]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, rgba[4..8]);
    }

    [Fact]
    public void Argb4444_decodes_all_four_channels_and_min_max_nibbles()
    {
        Assert.True(TextureCodec.IsSupported(TextureCodec.ARGB4444));
        Assert.Equal(12, TextureCodec.LevelByteSize(TextureCodec.ARGB4444, 3, 2)); // 3x2 non-multiple-of-4 * 2 bpp

        // 6 pixels (3x2), 16-bit little-endian words:
        // 0x8ABC -> A=8(136), R=0xA(170), G=0xB(187), B=0xC(204)
        // 0x0000 -> (0,0,0,0), 0xFFFF -> (255,255,255,255)
        // 0xF000 -> (0,0,0,255), 0x0F00 -> (255,0,0,0), 0x00F0 -> (0,255,0,0)
        byte[] data =
        {
            0xBC, 0x8A,
            0x00, 0x00,
            0xFF, 0xFF,
            0x00, 0xF0,
            0x00, 0x0F,
            0xF0, 0x00,
        };
        byte[]? rgba = TextureCodec.DecodeRgba(TextureCodec.ARGB4444, 3, 2, data);

        Assert.NotNull(rgba);
        Assert.Equal(24, rgba!.Length);
        Assert.Equal(new byte[] { 170, 187, 204, 136 }, rgba[0..4]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, rgba[4..8]);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, rgba[8..12]);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, rgba[12..16]);
        Assert.Equal(new byte[] { 255, 0, 0, 0 }, rgba[16..20]);
        Assert.Equal(new byte[] { 0, 255, 0, 0 }, rgba[20..24]);

        // Pure blue nibble 0x000F -> (0,0,255,0)
        byte[]? blue = TextureCodec.DecodeRgba(TextureCodec.ARGB4444, 1, 1, new byte[] { 0x0F, 0x00 });
        Assert.Equal(new byte[] { 0, 0, 255, 0 }, blue);
    }

    [Fact]
    public void Argb4444_rejects_truncated_data_and_oversized_dimensions()
    {
        Assert.Null(TextureCodec.DecodeRgba(TextureCodec.ARGB4444, 3, 2, new byte[11]));
        Assert.Equal(-1, TextureCodec.LevelByteSize(TextureCodec.ARGB4444, int.MaxValue, 2));
        Assert.Null(TextureCodec.DecodeRgba(TextureCodec.ARGB4444, 32768, 32768, Array.Empty<byte>()));
    }

    [Fact]
    public void Argb4444_accepts_mip_chain_longer_than_top_level()
    {
        // 2x1 top mip needs 4 bytes; extra trailing bytes represent lower mip levels (as in Ripple: 87,390 vs 65,536).
        byte[] withMipTail = { 0xBC, 0x8A, 0x0F, 0xF0, 0x11, 0x22, 0x33, 0x44 };
        byte[]? rgba = TextureCodec.DecodeRgba(TextureCodec.ARGB4444, 2, 1, withMipTail);

        Assert.NotNull(rgba);
        Assert.Equal(8, rgba!.Length);
        Assert.Equal(new byte[] { 170, 187, 204, 136 }, rgba[0..4]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, rgba[4..8]);

        var reported = new List<string>();
        var binder = new ValueBinder(_ => null, (key, _) => reported.Add(key));
        var raw = new TypeTreeObject
        {
            ["m_Width"] = 2,
            ["m_Height"] = 1,
            ["m_TextureFormat"] = TextureCodec.ARGB4444,
            ["image data"] = withMipTail,
        };
        var tex = Assert.IsType<UE.Texture2D>(BuiltinComponentFactory.CreateShell(ClassId.Texture2D, raw, binder));
        BuiltinComponentFactory.Populate(tex, ClassId.Texture2D, raw, binder);

        Assert.Empty(reported);
        UE.Color[] pixels = tex.GetPixels();
        Assert.Equal(2, pixels.Length);
        Assert.Equal(170f / 255f, pixels[0].r, precision: 5);
        Assert.Equal(1f, pixels[1].b, precision: 5);
    }

    [Fact]
    public void PopulateTexture_decodes_argb4444_without_warning()
    {
        var reported = new List<string>();
        var binder = new ValueBinder(_ => null, (key, _) => reported.Add(key));
        // 2x1 ARGB4444: word 0x8ABC (LE: BC 8A), word 0xF00F (LE: 0F F0)
        var raw = new TypeTreeObject
        {
            ["m_Width"] = 2,
            ["m_Height"] = 1,
            ["m_TextureFormat"] = TextureCodec.ARGB4444,
            ["image data"] = new byte[] { 0xBC, 0x8A, 0x0F, 0xF0 },
        };

        var tex = Assert.IsType<UE.Texture2D>(BuiltinComponentFactory.CreateShell(ClassId.Texture2D, raw, binder));
        BuiltinComponentFactory.Populate(tex, ClassId.Texture2D, raw, binder);

        Assert.Empty(reported);
        Assert.Equal(UE.TextureFormat.ARGB4444, tex.format);
        UE.Color[] pixels = tex.GetPixels();
        Assert.Equal(2, pixels.Length);
        Assert.Equal(170f / 255f, pixels[0].r, precision: 5);
        Assert.Equal(187f / 255f, pixels[0].g, precision: 5);
        Assert.Equal(204f / 255f, pixels[0].b, precision: 5);
        Assert.Equal(136f / 255f, pixels[0].a, precision: 5);
        Assert.Equal(0f, pixels[1].r, precision: 5);
        Assert.Equal(0f, pixels[1].g, precision: 5);
        Assert.Equal(1f, pixels[1].b, precision: 5);
        Assert.Equal(1f, pixels[1].a, precision: 5);
    }

    [Fact]
    public void Rgba4444_nibble_order_is_red_first()
    {
        // 2x1 RGBA4444. Word 0xABCD -> R=0xA, G=0xB, B=0xC, A=0xD; word 0x800F -> R=8, G=0, B=0, A=15.
        // Little-endian storage: CD AB 0F 80. Nibbles expand with *17.
        byte[] src = { 0xCD, 0xAB, 0x0F, 0x80 };
        byte[]? rgba = TextureCodec.DecodeRgba(TextureCodec.RGBA4444, 2, 1, src);

        Assert.NotNull(rgba);
        Assert.Equal(2 * 4, rgba!.Length);
        Assert.Equal(new byte[] { 170, 187, 204, 221 }, rgba[0..4]);
        Assert.Equal(new byte[] { 136, 0, 0, 255 }, rgba[4..8]);
        Assert.Equal(4, TextureCodec.LevelByteSize(TextureCodec.RGBA4444, 2, 1));
    }

    [Fact]
    public void PopulateTexture_decodes_rgba4444_without_warning()
    {
        var reported = new List<string>();
        var binder = new ValueBinder(_ => null, (key, _) => reported.Add(key));
        // 2x1 RGBA4444: word 0xABCD (LE: CD AB), word 0x800F (LE: 0F 80).
        var raw = new TypeTreeObject
        {
            ["m_Width"] = 2,
            ["m_Height"] = 1,
            ["m_TextureFormat"] = TextureCodec.RGBA4444,
            ["image data"] = new byte[] { 0xCD, 0xAB, 0x0F, 0x80 },
        };

        var tex = Assert.IsType<UE.Texture2D>(BuiltinComponentFactory.CreateShell(ClassId.Texture2D, raw, binder));
        BuiltinComponentFactory.Populate(tex, ClassId.Texture2D, raw, binder);

        Assert.Empty(reported);
        Assert.Equal(UE.TextureFormat.RGBA4444, tex.format);
        UE.Color[] pixels = tex.GetPixels();
        Assert.Equal(2, pixels.Length);
        Assert.Equal(170f / 255f, pixels[0].r, precision: 5);
        Assert.Equal(187f / 255f, pixels[0].g, precision: 5);
        Assert.Equal(204f / 255f, pixels[0].b, precision: 5);
        Assert.Equal(221f / 255f, pixels[0].a, precision: 5);
        Assert.Equal(136f / 255f, pixels[1].r, precision: 5);
        Assert.Equal(0f, pixels[1].g, precision: 5);
        Assert.Equal(0f, pixels[1].b, precision: 5);
        Assert.Equal(1f, pixels[1].a, precision: 5);
    }

    [Fact]
    public void Short_data_is_rejected_not_read_past_its_end()
    {
        Assert.Null(TextureCodec.DecodeRgba(TextureCodec.DXT1, 8, 8, new byte[10]));
    }

    [Fact]
    public void Oversized_texture_dimensions_return_null_without_overflow()
    {
        // 32768 * 32768 * 4 exceeds int.MaxValue; LevelByteSize for RGBA32 returns -1 and DXT1 returns 536870912.
        Assert.Equal(-1, TextureCodec.LevelByteSize(TextureCodec.RGBA32, 32768, 32768));
        Assert.Null(TextureCodec.DecodeRgba(TextureCodec.RGBA32, 32768, 32768, Array.Empty<byte>()));
        Assert.Null(TextureCodec.DecodeRgba(TextureCodec.DXT1, 32768, 32768, Array.Empty<byte>()));
        Assert.Equal(-1, TextureCodec.LevelByteSize(TextureCodec.DXT1, int.MaxValue, 4));
    }

    // ---- MeshGeometry ----------------------------------------------------------------------------------------

    private static TypeTreeObject Channel(int stream, int offset, int format, int dim) => new()
    {
        ["stream"] = (byte)stream,
        ["offset"] = (byte)offset,
        ["format"] = (byte)format,
        ["dimension"] = (byte)dim,
    };

    private static TypeTreeObject SyntheticMesh()
    {
        // Three vertices. Stream 0 interleaves position (3 x float32) and normal (3 x float32): stride 24.
        // Stream 1 holds uv0 (2 x float32): stride 8. Indices are u16 triangle 0,1,2.
        var data = new List<byte>();
        float[][] pos = { new[] { 0f, 0f, 0f }, new[] { 1f, 0f, 0f }, new[] { 0f, 1f, 0f } };
        foreach (float[] p in pos)
        {
            foreach (float f in p) data.AddRange(BitConverter.GetBytes(f));
            foreach (float f in new[] { 0f, 0f, 1f }) data.AddRange(BitConverter.GetBytes(f));
        }

        foreach (float[] uv in new[] { new[] { 0f, 0f }, new[] { 1f, 0f }, new[] { 0f, 1f } })
        {
            foreach (float f in uv) data.AddRange(BitConverter.GetBytes(f));
        }

        var channels = new List<object?>
        {
            Channel(0, 0, 0, 3),  // vertex
            Channel(0, 12, 0, 3), // normal
            Channel(0, 0, 0, 0),  // tangent unused (dimension 0)
            Channel(0, 0, 0, 0),  // color unused
            Channel(1, 0, 0, 2),  // uv0
        };

        return new TypeTreeObject
        {
            ["m_Name"] = "synthetic",
            ["m_VertexData"] = new TypeTreeObject
            {
                ["m_VertexCount"] = 3,
                ["m_Channels"] = channels,
                ["m_DataSize"] = data.ToArray(),
            },
            ["m_IndexBuffer"] = new byte[] { 0, 0, 1, 0, 2, 0 },
            ["m_IndexFormat"] = 0,
            ["m_SubMeshes"] = new List<object?>
            {
                new TypeTreeObject { ["firstByte"] = 0L, ["indexCount"] = 3, ["topology"] = 0 },
            },
        };
    }

    [Fact]
    public void MeshGeometry_decodes_interleaved_streams_and_indices()
    {
        var warnings = new List<string>();
        MeshGeometry? geo = MeshGeometry.TryDecode(SyntheticMesh(), warnings);

        Assert.NotNull(geo);
        Assert.Empty(warnings);
        Assert.Equal(3, geo!.VertexCount);
        Assert.Equal(new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }, geo.Positions);
        Assert.Equal(new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1 }, geo.Normals);
        Assert.Equal(new float[] { 0, 0, 1, 0, 0, 1 }, geo.UV0);
        Assert.Null(geo.Colors);
        Assert.Single(geo.SubMeshes);
        Assert.Equal(new[] { 0, 1, 2 }, geo.SubMeshes[0]);
    }

    [Fact]
    public void MeshGeometry_without_vertex_channels_falls_back_to_legacy()
    {
        var mesh = new TypeTreeObject { ["m_Vertices"] = new List<object?>() };
        Assert.Null(MeshGeometry.TryDecode(mesh, new List<string>()));
    }

    [Fact]
    public void MeshGeometry_reports_submesh_outside_index_buffer()
    {
        TypeTreeObject mesh = SyntheticMesh();
        mesh["m_SubMeshes"] = new List<object?>
        {
            new TypeTreeObject { ["firstByte"] = 0L, ["indexCount"] = 99, ["topology"] = 0 },
        };

        var warnings = new List<string>();
        MeshGeometry? geo = MeshGeometry.TryDecode(mesh, warnings);

        Assert.NotNull(geo);
        Assert.Single(warnings);
        Assert.Empty(geo!.SubMeshes[0]);
    }

    [Fact]
    public void MeshGeometry_applies_submesh_baseVertex()
    {
        TypeTreeObject mesh = SyntheticMesh();
        mesh["m_SubMeshes"] = new List<object?>
        {
            new TypeTreeObject { ["firstByte"] = 0L, ["indexCount"] = 3, ["topology"] = 0, ["baseVertex"] = 10 },
        };

        var warnings = new List<string>();
        MeshGeometry? geo = MeshGeometry.TryDecode(mesh, warnings);

        Assert.NotNull(geo);
        Assert.Empty(warnings);
        Assert.Equal(new[] { 10, 11, 12 }, geo!.SubMeshes[0]);
    }

    [Fact]
    public void MeshGeometry_rejects_overflowing_submesh_range()
    {
        TypeTreeObject mesh = SyntheticMesh();
        mesh["m_SubMeshes"] = new List<object?>
        {
            new TypeTreeObject { ["firstByte"] = long.MaxValue - 2, ["indexCount"] = 3, ["topology"] = 0 },
        };

        var warnings = new List<string>();
        MeshGeometry? geo = MeshGeometry.TryDecode(mesh, warnings);

        Assert.NotNull(geo);
        Assert.Single(warnings);
        Assert.Empty(geo!.SubMeshes[0]);
    }

    [Fact]
    public void MeshGeometry_ignores_negative_stream_and_negative_offset_channels()
    {
        TypeTreeObject mesh = SyntheticMesh();
        var vd = (TypeTreeObject)mesh["m_VertexData"]!;
        vd["m_Channels"] = new List<object?>
        {
            new TypeTreeObject { ["stream"] = -1, ["offset"] = 0, ["format"] = 0, ["dimension"] = 3 },   // negative stream
            new TypeTreeObject { ["stream"] = 0, ["offset"] = -4, ["format"] = 0, ["dimension"] = 3 },   // negative offset
            new TypeTreeObject { ["stream"] = 0, ["offset"] = 0, ["format"] = 0, ["dimension"] = 0 },    // tangent unused
            new TypeTreeObject { ["stream"] = 0, ["offset"] = 0, ["format"] = 0, ["dimension"] = 0 },    // color unused
            new TypeTreeObject { ["stream"] = 0, ["offset"] = 0, ["format"] = 0, ["dimension"] = 2 },    // valid uv0
        };

        var warnings = new List<string>();
        MeshGeometry? geo = MeshGeometry.TryDecode(mesh, warnings);

        Assert.NotNull(geo);
        Assert.Null(geo!.Positions);
        Assert.Null(geo.Normals);
        Assert.NotNull(geo.UV0);
    }

    [Fact]
    public void Mesh_subMeshCount_can_be_set_to_zero()
    {
        var mesh = new UE.Mesh();
        mesh.subMeshCount = 0;

        Assert.Equal(0, mesh.subMeshCount);
        Assert.Empty(mesh.triangles);
    }

    // ---- BuiltinComponentFactory & SceneLoader stream resolution ---------------------------------------------

    [Fact]
    public void BuiltinComponentFactory_binds_skinned_line_and_animator_fields()
    {
        var mesh = new UE.Mesh { name = "RigMesh" };
        var mat = new UE.Material(new UE.Shader()) { name = "LineMat" };
        var controller = new UE.RuntimeAnimatorController();
        var byPathId = new Dictionary<long, UE.Object> { [10] = mesh, [20] = mat, [30] = controller };
        var binder = new ValueBinder(pp => byPathId.TryGetValue(pp.PathId, out UE.Object? o) ? o : null, (_, _) => { });

        // SkinnedMeshRenderer (137) binds sharedMesh + Renderer fields.
        var smrRaw = new TypeTreeObject
        {
            ["m_Mesh"] = new TypeTreeObject { ["m_FileID"] = 0, ["m_PathID"] = 10L },
            ["m_CastShadows"] = false,
            ["m_ReceiveShadows"] = true,
            ["m_Materials"] = new List<object?> { new TypeTreeObject { ["m_FileID"] = 0, ["m_PathID"] = 20L } },
        };
        var smr = Assert.IsType<UE.SkinnedMeshRenderer>(BuiltinComponentFactory.CreateShell(137, smrRaw, binder));
        BuiltinComponentFactory.Populate(smr, 137, smrRaw, binder);
        Assert.Same(mesh, smr.sharedMesh);
        Assert.False(smr.castShadows);
        Assert.True(smr.receiveShadows);
        Assert.Same(mat, Assert.Single(smr.sharedMaterials));

        // LineRenderer (120) binds positions, useWorldSpace, parameters, and Renderer fields.
        var lineRaw = new TypeTreeObject
        {
            ["m_UseWorldSpace"] = false,
            ["m_CastShadows"] = false,
            ["m_Materials"] = new List<object?> { new TypeTreeObject { ["m_FileID"] = 0, ["m_PathID"] = 20L } },
            ["m_Positions"] = new List<object?>
            {
                new TypeTreeObject { ["x"] = 1f, ["y"] = 2f, ["z"] = 3f },
                new TypeTreeObject { ["x"] = 4f, ["y"] = 5f, ["z"] = 6f },
            },
            ["m_Parameters"] = new TypeTreeObject
            {
                ["startWidth"] = 0.25f,
                ["endWidth"] = 0.75f,
                ["m_StartColor"] = new TypeTreeObject { ["r"] = 1f, ["g"] = 0f, ["b"] = 0f, ["a"] = 1f },
                ["m_EndColor"] = new TypeTreeObject { ["r"] = 0f, ["g"] = 0f, ["b"] = 1f, ["a"] = 0.5f },
            },
        };
        var line = Assert.IsType<UE.LineRenderer>(BuiltinComponentFactory.CreateShell(120, lineRaw, binder));
        BuiltinComponentFactory.Populate(line, 120, lineRaw, binder);
        Assert.False(line.useWorldSpace);
        Assert.False(line.castShadows);
        Assert.Same(mat, Assert.Single(line.sharedMaterials));
        Assert.Equal(2, line.positionCount);
        Assert.Equal(new UE.Vector3(1f, 2f, 3f), line.GetPosition(0));
        Assert.Equal(0.25f, line.startWidth);
        Assert.Equal(0.75f, line.endWidth);
        Assert.Equal(1f, line.startColor.r);
        Assert.Equal(0.5f, line.endColor.a);

        // Animator (95) binds runtimeAnimatorController and applyRootMotion.
        var animRaw = new TypeTreeObject
        {
            ["m_Controller"] = new TypeTreeObject { ["m_FileID"] = 0, ["m_PathID"] = 30L },
            ["m_ApplyRootMotion"] = true,
        };
        var anim = Assert.IsType<UE.Animator>(BuiltinComponentFactory.CreateShell(95, animRaw, binder));
        BuiltinComponentFactory.Populate(anim, 95, animRaw, binder);
        Assert.Same(controller, anim.runtimeAnimatorController);
        Assert.True(anim.applyRootMotion);
    }

    [Fact]
    public void BuiltinComponentFactory_creates_particle_emitter_for_class_15()
    {
        // EllipsoidParticleEmitter TypeTree names observed in the 3.2.0f4 BOXGAME asset file (#148). The component
        // must exist on the GameObject or Component.particleEmitter returns null in game scripts.
        Assert.True(BuiltinComponentFactory.IsKnown(15));
        Assert.False(BuiltinComponentFactory.IsQuiet(15));

        var binder = new ValueBinder(_ => null, (_, _) => { });
        var raw = new TypeTreeObject
        {
            ["m_Enabled"] = true,
            ["m_Emit"] = false,
            ["minSize"] = 0.2f,
            ["maxSize"] = 1f,
            ["minEnergy"] = 2f,
            ["maxEnergy"] = 3f,
            ["minEmission"] = 10f,
            ["maxEmission"] = 20f,
        };

        var emitter = Assert.IsType<UE.EllipsoidParticleEmitter>(BuiltinComponentFactory.CreateShell(15, raw, binder));
        BuiltinComponentFactory.Populate(emitter, 15, raw, binder);

        Assert.True(emitter.enabled);
        Assert.False(emitter.emit);
        Assert.Equal(0.2f, emitter.minSize, 3);
        Assert.Equal(1f, emitter.maxSize, 3);
        Assert.Equal(2f, emitter.minEnergy, 3);
        Assert.Equal(3f, emitter.maxEnergy, 3);
        Assert.Equal(10f, emitter.minEmission, 3);
        Assert.Equal(20f, emitter.maxEmission, 3);
    }

    [Fact]
    public void BuiltinComponentFactory_hydrates_ellipsoid_emitter_velocity_and_shape_fields()
    {
        // Serialized names from the 3.2.0f4 TypeTree (docs/format-notes.md 9.3b).
        var binder = new ValueBinder(_ => null, (_, _) => { });
        var raw = new TypeTreeObject
        {
            ["worldVelocity"] = new TypeTreeObject { ["x"] = 1f, ["y"] = 2f, ["z"] = 3f },
            ["localVelocity"] = new TypeTreeObject { ["x"] = 0f, ["y"] = 0f, ["z"] = 4f },
            ["rndVelocity"] = new TypeTreeObject { ["x"] = 0.5f, ["y"] = 0.5f, ["z"] = 0.5f },
            ["emitterVelocityScale"] = 0.05f,
            ["tangentVelocity"] = new TypeTreeObject { ["x"] = 0f, ["y"] = 1f, ["z"] = 0f },
            ["angularVelocity"] = 90f,
            ["rndAngularVelocity"] = 10f,
            ["rndRotation"] = true,
            ["Simulate in Worldspace?"] = true,
            ["m_OneShot"] = true,
            ["m_Ellipsoid"] = new TypeTreeObject { ["x"] = 2f, ["y"] = 1f, ["z"] = 0.5f },
            ["m_MinEmitterRange"] = 0.25f,
        };

        var emitter = Assert.IsType<UE.EllipsoidParticleEmitter>(BuiltinComponentFactory.CreateShell(15, raw, binder));
        BuiltinComponentFactory.Populate(emitter, 15, raw, binder);

        Assert.Equal(new UE.Vector3(1f, 2f, 3f), emitter.worldVelocity);
        Assert.Equal(new UE.Vector3(0f, 0f, 4f), emitter.localVelocity);
        Assert.Equal(new UE.Vector3(0.5f, 0.5f, 0.5f), emitter.rndVelocity);
        Assert.Equal(0.05f, emitter.emitterVelocityScale, 4);
        Assert.Equal(new UE.Vector3(0f, 1f, 0f), emitter.tangentVelocity);
        Assert.Equal(90f, emitter.angularVelocity, 3);
        Assert.Equal(10f, emitter.rndAngularVelocity, 3);
        Assert.True(emitter.rndRotation);
        Assert.True(emitter.useWorldSpace);
        Assert.True(emitter.oneShot);
        Assert.Equal(new UE.Vector3(2f, 1f, 0.5f), emitter.ellipsoid);
        Assert.Equal(0.25f, emitter.minEmitterRange, 3);
    }

    [Fact]
    public void BuiltinComponentFactory_creates_particle_renderer_for_class_26()
    {
        // ParticleRenderer (26) is hydrated, not dropped (#112). UV Animation is a struct of three fields.
        Assert.True(BuiltinComponentFactory.IsKnown(26));
        Assert.False(BuiltinComponentFactory.IsQuiet(26));

        var binder = new ValueBinder(_ => null, (_, _) => { });
        var raw = new TypeTreeObject
        {
            ["m_Enabled"] = true,
            ["m_CastShadows"] = false,
            ["m_ReceiveShadows"] = true,
            ["m_CameraVelocityScale"] = 0.1f,
            ["m_StretchParticles"] = 1,
            ["m_LengthScale"] = 3f,
            ["m_VelocityScale"] = 0.2f,
            ["m_MaxParticleSize"] = 0.5f,
            ["UV Animation"] = new TypeTreeObject { ["x Tile"] = 4, ["y Tile"] = 2, ["cycles"] = 1.5f },
        };

        var renderer = Assert.IsType<UE.ParticleRenderer>(BuiltinComponentFactory.CreateShell(26, raw, binder));
        BuiltinComponentFactory.Populate(renderer, 26, raw, binder);

        Assert.True(renderer.enabled);
        Assert.False(renderer.castShadows);
        Assert.True(renderer.receiveShadows);
        Assert.Equal(0.1f, renderer.cameraVelocityScale, 4);
        Assert.Equal(UE.ParticleRenderMode.Stretch, renderer.particleRenderMode);
        Assert.Equal(3f, renderer.lengthScale, 3);
        Assert.Equal(0.2f, renderer.velocityScale, 3);
        Assert.Equal(0.5f, renderer.maxParticleSize, 3);
        Assert.Equal(4, renderer.uvAnimationXTile);
        Assert.Equal(2, renderer.uvAnimationYTile);
        Assert.Equal(1.5f, renderer.uvAnimationCycles, 3);
    }

    [Fact]
    public void PopulateTexture_skips_oversized_texture_without_throwing()
    {
        var reported = new List<string>();
        var binder = new ValueBinder(_ => null, (key, _) => reported.Add(key));
        var raw = new TypeTreeObject
        {
            ["m_Width"] = 32768,
            ["m_Height"] = 32768,
            ["m_TextureFormat"] = TextureCodec.RGBA32,
            ["image data"] = new byte[16],
        };

        Assert.Null(BuiltinComponentFactory.CreateShell(ClassId.Texture2D, raw, binder));
        Assert.Contains("texture:size", reported);
    }

    [Fact]
    public void PopulateTexture_retains_raw_dxt_data_and_format()
    {
        var binder = new ValueBinder(_ => null, (_, _) => { });
        byte[] dxt1Block = { 0x00, 0xF8, 0x00, 0x00, 0, 0, 0, 0 };
        var raw = new TypeTreeObject
        {
            ["m_Width"] = 4,
            ["m_Height"] = 4,
            ["m_TextureFormat"] = TextureCodec.DXT1,
            ["image data"] = dxt1Block,
        };

        var tex = Assert.IsType<UE.Texture2D>(BuiltinComponentFactory.CreateShell(ClassId.Texture2D, raw, binder));
        BuiltinComponentFactory.Populate(tex, ClassId.Texture2D, raw, binder);

        Assert.Equal(dxt1Block, tex.RawData);
        Assert.Equal(TextureCodec.DXT1, tex.RawFormat);
    }

    [Fact]
    public void SceneLoader_resolves_colliding_stream_basenames_by_full_path_and_rejects_overflow()
    {
        byte[] bytesA = { 0xAA, 0x01, 0x02, 0x03 };
        byte[] bytesB = { 0xBB, 0x04, 0x05, 0x06 };
        var entries = new List<(string, byte[])>
        {
            ("dirA/shared.resS", bytesA),
            ("dirB/shared.resS", bytesB),
        };
        var loader = new SceneLoader(entries, alc: null, new StubHydrator(), log: null);
        var readStream = typeof(SceneLoader).GetMethod("ReadStream",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        byte[]? resA = (byte[]?)readStream.Invoke(loader, new object[] { new StreamInfo("archive:/dirA/shared.resS", 0, 4) });
        byte[]? resB = (byte[]?)readStream.Invoke(loader, new object[] { new StreamInfo("archive:/dirB/shared.resS", 0, 4) });
        byte[]? ambiguous = (byte[]?)readStream.Invoke(loader, new object[] { new StreamInfo("shared.resS", 0, 4) });
        byte[]? overflow = (byte[]?)readStream.Invoke(loader, new object[] { new StreamInfo("archive:/dirA/shared.resS", long.MaxValue - 1, 4) });

        Assert.Equal(bytesA, resA);
        Assert.Equal(bytesB, resB);
        Assert.Null(ambiguous);
        Assert.Null(overflow);
    }

    // ---- Real bundles through the loader ----------------------------------------------------------------------

    private static LoadedScene LoadFirstLevel(string path, out SceneLoader loader)
    {
        loader = TestBundles.NewLoader(path, new StubHydrator(), log: null);
        return loader.LoadLevel(0);
    }

    private static IEnumerable<UE.Mesh> MeshesOf(LoadedScene scene)
    {
        var stack = new Stack<UE.Transform>();
        var seen = new HashSet<UE.Transform>(ReferenceEqualityComparer.Instance);
        foreach (UE.GameObject root in scene.RootObjects)
        {
            stack.Push(root.transform);
        }

        while (stack.Count > 0)
        {
            UE.Transform t = stack.Pop();
            if (!seen.Add(t))
            {
                continue; // the loader tolerates cyclic references; never walk a node twice
            }

            foreach (UE.Component c in t.gameObject.m_Components)
            {
                if (c is UE.MeshFilter mf && (mf.sharedMesh ?? mf.mesh) is { } m)
                {
                    yield return m;
                }
                else if (c is UE.SkinnedMeshRenderer smr && smr.sharedMesh is { } sm)
                {
                    yield return sm;
                }
            }

            foreach (UE.Transform child in t.m_Children)
            {
                stack.Push(child);
            }
        }
    }

    [SkippableTheory]
    [InlineData("angry-bots.unity3d")]
    [InlineData("lego-star-wars-yoda-chronicles.unity3d")]
    [InlineData("slender-eight-pages.unity3d")]
    [InlineData("tropical-skiing.unity3d")]
    public void Real_bundle_meshes_have_valid_indices(string name)
    {
        string path = TestBundles.Require(name);

        LoadedScene scene = LoadFirstLevel(path, out SceneLoader loader);
        var meshes = new List<UE.Mesh>(MeshesOf(scene));
        for (int level = 1; level < loader.LevelCount; level++)
        {
            meshes.AddRange(MeshesOf(loader.LoadLevel(level)));
        }

        List<UE.Mesh> decoded = meshes.Where(m => m.vertexCount > 0).ToList();
        if (name is "angry-bots.unity3d" or "lego-star-wars-yoda-chronicles.unity3d")
        {
            Assert.NotEmpty(decoded); // these bundles ship modern VertexData meshes
        }

        foreach (UE.Mesh m in decoded)
        {
            for (int s = 0; s < m.subMeshCount; s++)
            {
                int[] tris = m.GetTriangles(s);
                Assert.Equal(0, tris.Length % 3);
                Assert.All(tris, i => Assert.InRange(i, 0, m.vertexCount - 1));
            }
        }
    }

    [SkippableFact]
    public void Lego_loads_dxt_textures_without_format_warning()
    {
        string path = TestBundles.Require("lego-star-wars-yoda-chronicles.unity3d");

        LoadFirstLevel(path, out SceneLoader loader);
        Assert.DoesNotContain(loader.Warnings, w => w.Contains("format 10", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void Real_bundle_argb4444_decodes_non_grey_rb_channel_order()
    {
        // PFTM_final_LOGO textless (647x500, format 2) in sharedassets0.assets has warm peach-skin texels
        // where R != B (swapping R and B turns the characters blue). Pinning texel (512, 125) = word 0xFEA5
        // (LE bytes A5 FE) -> RGBA (238, 170, 85, 255) verifies R is bits 11..8 and B is bits 3..0.
        string path = TestBundles.Require("a.dolimg.com__media__en-US__games__phf_spl_adv_themoviegame__phf_spl_adv_themoviegamev3.unity3d");

        var entry = Assert.Single(TestBundles.Cached(path).Entries, e => e.Name == "sharedassets0.assets");
        SerializedFile sf = SerializedFile.Parse(entry.Data, entry.Name);
        ObjectInfo info = Assert.Single(sf.Objects, o => o.ClassId == ClassId.Texture2D && o.PathId == 37);
        var raw = Assert.IsType<TypeTreeObject>(sf.ReadObject(info));

        Assert.Equal("PFTM_final_LOGO textless", TreeValues.Str(TreeValues.Get(raw, "m_Name")));
        Assert.Equal(TextureCodec.ARGB4444, TreeValues.Int(TreeValues.Get(raw, "m_TextureFormat")));
        int width = TreeValues.Int(TreeValues.Get(raw, "m_Width"));
        int height = TreeValues.Int(TreeValues.Get(raw, "m_Height"));
        Assert.Equal(647, width);
        Assert.Equal(500, height);

        byte[] data = TreeValues.Bytes(TreeValues.Get(raw, "image data"));
        byte[]? rgba = TextureCodec.DecodeRgba(TextureCodec.ARGB4444, width, height, data);
        Assert.NotNull(rgba);

        int offset = (125 * width + 512) * 4;
        Assert.Equal(new byte[] { 238, 170, 85, 255 }, rgba![offset..(offset + 4)]);
    }

    [SkippableTheory]
    [InlineData("angry-bots.unity3d")]
    [InlineData("lego-star-wars-yoda-chronicles.unity3d")]
    [InlineData("slender-eight-pages.unity3d")]
    [InlineData("tropical-skiing.unity3d")]
    public void Real_bundle_loader_has_no_gap_warnings(string name)
    {
        string path = TestBundles.Require(name);

        LoadFirstLevel(path, out SceneLoader loader);
        for (int level = 1; level < loader.LevelCount; level++)
        {
            loader.LoadLevel(level);
        }

        // Gap kinds from issue #31 must be gone. Other warnings (unresolved game scripts, null scripts) are out of scope.
        // Class 89 (Cubemap) is referenced by material textures, which are bound now (#60). Cubemaps are not supported
        // yet, so that one warning is expected; any other unsupported built-in class is still a gap.
        // Exception: classes 164/168/170 (AudioReverbFilter, AudioEchoFilter, AudioDistortionFilter) come from
        // angry-bots' file level0 (the first level the multi-level loader now reaches, #39); they are audio DSP
        // filters the headless player does not simulate, tracked in #104. The exemption is scoped to angry-bots so
        // the same gap in another bundle still fails.
        bool angryBots = name == "angry-bots.unity3d";
        Assert.DoesNotContain(loader.Warnings, w => w.Contains("built-in class", StringComparison.Ordinal)
            && !w.Contains("built-in class 89 ", StringComparison.Ordinal)
            && !(angryBots && (w.Contains("built-in class 164 ", StringComparison.Ordinal)
                               || w.Contains("built-in class 168 ", StringComparison.Ordinal)
                               || w.Contains("built-in class 170 ", StringComparison.Ordinal))));
        Assert.DoesNotContain(loader.Warnings, w => w.Contains("is not decoded", StringComparison.Ordinal));
        Assert.DoesNotContain(loader.Warnings, w => w.Contains("external '", StringComparison.Ordinal));
        Assert.DoesNotContain(loader.Warnings, w => w.Contains("mesh", StringComparison.Ordinal));
    }
}
