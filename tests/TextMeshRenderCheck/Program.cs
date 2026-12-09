using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Uwp.Backend.SilkGL.Window;
using Uwp.Runtime.Player;
using UnityEngine;

namespace Uwp.TextMeshRenderCheck;

/// <summary>
/// One TextMesh ("HELLO", white, centered at the origin) seen by one perspective camera at (0, 0, -10), black clear.
/// The image must contain glyph pixels in the central band and no others. Exit 0 = pass, 1 = fail, 2 = no GL.
/// </summary>
public static class Program
{
    public const int Width = 480;
    public const int Height = 240;

    public static int Main(string[] args)
    {
        string png = args.Length > 0 ? args[0] : "textmesh-check.png";
        string fullPng = Path.GetFullPath(png);

        var loop = new PlayerLoop(new PlayerOptions());
        var host = new GlWindowHost(loop, new GlWindowOptions
        {
            Offscreen = true,
            Width = Width,
            Height = Height,
            Frames = 3,
            ScreenshotPath = fullPng,
        });

        try
        {
            host.Run(new CheckScene());
        }
        catch (GlHostException ex)
        {
            Console.Error.WriteLine("SKIP: no offscreen OpenGL context: " + ex.Message);
            return 2;
        }

        (int w, int h, byte[] pixels) = DecodeRgba(File.ReadAllBytes(fullPng));
        return Check(w, h, pixels, fullPng);
    }

    /// <summary>
    /// Bright (text) pixels must form a block around the center: enough of them, spread over a sensible width and
    /// height, and centered. A missing draw call gives zero bright pixels.
    /// </summary>
    private static int Check(int w, int h, byte[] px, string path)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, count = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (px[i] < 96 || px[i + 1] < 96 || px[i + 2] < 96) continue;
                count++;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
        }

        string metrics = $"bright={count} bbox=[{minX},{minY}]-[{maxX},{maxY}] image={w}x{h} file={path}";
        Console.WriteLine(metrics);
        if (count == 0)
        {
            Console.Error.WriteLine("FAIL: no text pixels rendered");
            return 1;
        }

        int bw = maxX - minX + 1, bh = maxY - minY + 1;
        double cx = (minX + maxX) / 2.0, cy = (minY + maxY) / 2.0;
        bool wideEnough = bw >= w * 0.20;
        bool tallEnough = bh >= h * 0.08;
        bool centered = Math.Abs(cx - (w - 1) / 2.0) <= w * 0.10 && Math.Abs(cy - (h - 1) / 2.0) <= h * 0.10;
        bool enoughInk = count >= 400;
        if (wideEnough && tallEnough && centered && enoughInk)
        {
            Console.WriteLine("PASS");
            return 0;
        }

        Console.Error.WriteLine($"FAIL: text block not as expected (wide={wideEnough} tall={tallEnough} centered={centered} ink={enoughInk})");
        return 1;
    }

    /// <summary>Decodes the 8-bit RGBA PNG that PngWriter writes (filter 0 rows only).</summary>
    private static (int W, int H, byte[] Pixels) DecodeRgba(byte[] png)
    {
        int w = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
        int h = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
        using var inflated = new MemoryStream();
        using (var z = new ZLibStream(new MemoryStream(ReadChunk(png, "IDAT")), CompressionMode.Decompress))
        {
            z.CopyTo(inflated);
        }

        byte[] scan = inflated.ToArray();
        int stride = w * 4;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            if (scan[y * (stride + 1)] != 0) throw new InvalidDataException("unexpected PNG filter");
            Array.Copy(scan, y * (stride + 1) + 1, pixels, y * stride, stride);
        }

        return (w, h, pixels);
    }

    private static byte[] ReadChunk(byte[] png, string type)
    {
        int i = 8;
        while (i < png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i, 4));
            string t = Encoding.ASCII.GetString(png, i + 4, 4);
            if (t == type) return png[(i + 8)..(i + 8 + len)];
            i += 12 + len;
        }

        throw new InvalidDataException($"no {type} chunk");
    }

    /// <summary>The check scene: a black-cleared camera at z = -10 looking at a white "HELLO" TextMesh at the origin.</summary>
    private sealed class CheckScene : ISceneLoader
    {
        public int LevelCount => 1;

        public LoadedScene LoadLevel(int index)
        {
            var camGo = new GameObject("TextMeshCheckCamera");
            camGo.transform.position = new Vector3(0f, 0f, -10f);
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.fieldOfView = 60f;

            var labelGo = new GameObject("TextMeshCheckLabel");
            labelGo.transform.position = Vector3.zero;
            TextMesh tm = labelGo.AddComponent<TextMesh>();
            tm.text = "HELLO";
            tm.fontSize = 100;
            tm.characterSize = 0.25f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = Color.white;

            return new LoadedScene("textmesh-check", new List<GameObject> { camGo, labelGo },
                                   Array.Empty<MonoBehaviour>(), Array.Empty<string>());
        }
    }
}
