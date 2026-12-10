#nullable enable

using System;
using System.IO;
using System.Reflection.PortableExecutable;

namespace Uwp.Runtime.Hosting;

/// <summary>Edits to the CLI header flags of a managed PE image.</summary>
internal static class PeImageFlags
{
    // Byte offset of the Flags field inside the CLI header: cb (4), runtime major/minor (2 + 2), metadata directory (8).
    private const int CorFlagsOffset = 16;

    /// <summary>
    /// Returns a copy of <paramref name="image"/> with <see cref="CorFlags.Requires32Bit"/> and
    /// <see cref="CorFlags.Prefers32Bit"/> cleared, or null when the image is not IL-only, has neither flag set, or is
    /// not a readable PE image. Mixed-mode images are left alone: their native code really is 32-bit.
    /// </summary>
    internal static byte[]? ClearRequires32Bit(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        int flagsAt;
        CorFlags flags;
        try
        {
            using var stream = new MemoryStream(image, writable: false);
            using var pe = new PEReader(stream);
            PEHeaders headers = pe.PEHeaders;
            if (headers.CorHeader is null || headers.CorHeaderStartOffset < 0)
            {
                return null;
            }

            flags = headers.CorHeader.Flags;
            flagsAt = headers.CorHeaderStartOffset + CorFlagsOffset;
        }
        catch (BadImageFormatException)
        {
            return null;
        }

        const CorFlags thirtyTwoBit = CorFlags.Requires32Bit | CorFlags.Prefers32Bit;
        if ((flags & CorFlags.ILOnly) == 0 || (flags & thirtyTwoBit) == 0 || flagsAt + 4 > image.Length)
        {
            return null;
        }

        byte[] copy = (byte[])image.Clone();
        uint cleared = (uint)(flags & ~thirtyTwoBit);
        copy[flagsAt] = (byte)cleared;
        copy[flagsAt + 1] = (byte)(cleared >> 8);
        copy[flagsAt + 2] = (byte)(cleared >> 16);
        copy[flagsAt + 3] = (byte)(cleared >> 24);
        return copy;
    }
}
