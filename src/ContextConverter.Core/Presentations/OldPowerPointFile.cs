using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using OpenMcdf;

namespace ContextConverter.Core.Presentations;

/// <summary>Reads original images from PPT files, and spots password protection before any program is asked to open the file.</summary>
internal static class OldPowerPointFile
{
    private const uint EncryptedToken = 0xF3D1C4DF;
    private static readonly byte[] CompoundSignature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    /// <summary>Opens a zip-based deck. Encrypted ones are stored in the old container instead.</summary>
    public static ZipArchive OpenZip(string path, string kind)
    {
        CheckPassword(path);
        try { return ZipFile.OpenRead(path); }
        catch (InvalidDataException e) { throw new ConversionException($"This file is damaged or isn't really a {kind}.", e); }
    }

    /// <summary>Rejects protected and mislabelled files. LibreOffice would open almost anything as plain text.</summary>
    public static void CheckGenuine(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".ppt" or ".pps":
                CheckPassword(path);
                Open(path).Dispose();
                break;
            case ".odp": OpenZip(path, "presentation").Dispose(); break;
            default: OpenZip(path, "PowerPoint file").Dispose(); break;
        }
    }

    public static void CheckPassword(string path)
    {
        if (!IsCompound(path)) return;
        using var root = Open(path);
        var locked = root.TryOpenStream("EncryptedPackage", out var package);
        package?.Dispose();
        if (!locked && root.TryOpenStream("Current User", out var user))
            using (user)
            {
                var header = new byte[16];
                locked = user.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
                    && BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12)) == EncryptedToken;
            }
        if (locked) throw new ConversionException("This presentation is protected with a password.");
    }

    /// <summary>Every image in the file, unchanged, in stored order.</summary>
    public static IReadOnlyList<(string Extension, byte[] Data)> Images(string path)
    {
        CheckPassword(path);
        using var root = Open(path);
        var images = new List<(string, byte[])>();
        if (!root.TryOpenStream("Pictures", out var pictures)) return images;
        using (pictures)
        {
            var header = new byte[8];
            while (pictures.ReadAtLeast(header, 8, throwOnEndOfStream: false) == 8)
            {
                var instance = BinaryPrimitives.ReadUInt16LittleEndian(header) >> 4;
                var type = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(2));
                var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
                if (length < 0 || length > pictures.Length - pictures.Position) break;
                var body = new byte[length];
                pictures.ReadExactly(body);
                if (Image(type, instance, body) is { } image) images.Add(image);
            }
        }
        return images;
    }

    /// <summary>The names in the file's font list.</summary>
    public static IReadOnlySet<string> Fonts(string path)
    {
        // A font record: its type, its fixed length of 68, then the name in 64 bytes.
        ReadOnlySpan<byte> start = [0xB7, 0x0F, 68, 0, 0, 0];
        var fonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var root = Open(path);
        if (!root.TryOpenStream("PowerPoint Document", out var document)) return fonts;
        using (document)
        {
            var bytes = new byte[document.Length];
            document.ReadExactly(bytes);
            for (var rest = bytes.AsSpan(); rest.IndexOf(start) is var i and >= 0 && rest.Length >= i + start.Length + 64; rest = rest[(i + start.Length)..])
            {
                var name = Encoding.Unicode.GetString(rest.Slice(i + start.Length, 64)).Split('\0')[0];
                if (name.Length > 0 && !name.Any(char.IsControl)) fonts.Add(name);
            }
        }
        return fonts;
    }

    private static (string, byte[])? Image(int type, int instance, byte[] body)
    {
        var ids = 16 * (1 + (instance & 1)); // odd instances carry a second identifier
        try
        {
            return type switch
            {
                0xF01A => (".emf", Unpack(body, ids)),
                0xF01B => (".wmf", Unpack(body, ids)),
                0xF01D or 0xF02A => (".jpg", body[(ids + 1)..]),
                0xF01E => (".png", body[(ids + 1)..]),
                0xF01F => (".bmp", WithBitmapHeader(body[(ids + 1)..])),
                0xF029 => (".tif", body[(ids + 1)..]),
                _ => null,
            };
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException) { return null; } // one damaged image
    }

    private static byte[] Unpack(byte[] body, int ids)
    {
        const int metafileHeader = 34, compressionFlag = 32;
        var data = body[(ids + metafileHeader)..];
        if (body[ids + compressionFlag] != 0) return data;
        using var unpacked = new MemoryStream();
        using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        zlib.CopyTo(unpacked);
        return unpacked.ToArray();
    }

    /// <summary>These are stored without the 14 bytes that begin a BMP file.</summary>
    private static byte[] WithBitmapHeader(byte[] dib)
    {
        var info = BinaryPrimitives.ReadInt32LittleEndian(dib);
        var bits = info >= 40 ? BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(14)) : 24;
        var used = info >= 40 ? BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(32)) : 0;
        var palette = bits <= 8 ? (used > 0 ? used : 1 << bits) * 4 : 0;
        var masks = info == 40 && BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(16)) == 3 ? 12 : 0;
        return [(byte)'B', (byte)'M', .. BitConverter.GetBytes(14 + dib.Length), 0, 0, 0, 0, .. BitConverter.GetBytes(14 + info + palette + masks), .. dib];
    }

    private static bool IsCompound(string path)
    {
        using var stream = File.OpenRead(path);
        var start = new byte[8];
        return stream.ReadAtLeast(start, 8, throwOnEndOfStream: false) == 8 && start.AsSpan().SequenceEqual(CompoundSignature);
    }

    private static RootStorage Open(string path)
    {
        try { return RootStorage.OpenRead(path); }
        catch (Exception e) when (e is FileFormatException or InvalidDataException or EndOfStreamException or FormatException)
        {
            throw new ConversionException("This file is damaged or isn't really a PowerPoint file.", e);
        }
    }
}
