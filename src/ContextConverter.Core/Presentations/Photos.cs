using System.IO.Compression;
using ImageMagick;

namespace ContextConverter.Core.Presentations;

/// <summary>Deals with PowerPoint reducing photos when it saves.</summary>
internal static class Photos
{
    /// <summary>PowerPoint reduces photos above 220 pixels per inch. The margin ignores rounding.</summary>
    private const double ShrinkAbove = 220 * 1.1;
    private const double EmuPerInch = 914400;

    /// <summary>Whether saving this PPTX from PowerPoint would reduce any of its photos.</summary>
    public static bool WouldShrink(string pptx)
    {
        using var deck = new PptxPackage(pptx);
        foreach (var slide in deck.Slides)
        {
            var links = deck.Links(slide);
            foreach (var blip in deck.Xml(slide)?.Descendants().Where(e => e.Name.LocalName == "blip") ?? [])
            {
                var id = blip.Attributes().FirstOrDefault(a => a.Name.LocalName == "embed")?.Value;
                if (id is null || !links.TryGetValue(id, out var link) || deck.Read(link.Target) is not { } data) continue;
                // The size is on the picture or shape holding the image. Backgrounds and placeholders have none here.
                var holder = blip.Ancestors().FirstOrDefault(e => e.Name.LocalName is "pic" or "sp");
                var shown = (double?)holder?.Descendants().FirstOrDefault(e => e.Name.LocalName == "ext" && e.Attribute("cx") is not null)?.Attribute("cx");
                if (PixelWidth(data) / ((shown is > 0 ? shown.Value : deck.SlideWidth) / EmuPerInch) > ShrinkAbove) return true;
            }
        }
        return false;
    }

    /// <summary>Puts original photos back where PowerPoint stored a reduced copy. Returns how many stayed reduced.</summary>
    public static int Restore(string pptx, IReadOnlyList<(string Extension, byte[] Data)> originals)
    {
        var known = originals.Select(o => (Kind: Kind(o.Extension), o.Data, Look: Look(o.Data))).Where(o => o.Look is not null).ToList();
        var reduced = 0;
        using var zip = ZipFile.Open(pptx, ZipArchiveMode.Update);
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("ppt/media/", StringComparison.Ordinal)).ToList())
        {
            byte[] current;
            using (var stream = entry.Open())
            using (var copy = new MemoryStream()) { stream.CopyTo(copy); current = copy.ToArray(); }
            if (known.Any(o => o.Data.AsSpan().SequenceEqual(current)) || Look(current) is not { } look) continue;

            var match = known.Where(o => o.Look!.Width > look.Width * 1.02 && Math.Abs(o.Look.Shape / look.Shape - 1) < 0.01)
                .Select(o => (o, Difference: Difference(o.Look!.Thumbnail, look.Thumbnail))).Where(m => m.Difference < 8)
                .OrderBy(m => m.Difference).Select(m => m.o).FirstOrDefault();
            if (match.Data is null) continue;
            if (match.Kind != Kind(Path.GetExtension(entry.Name))) { reduced++; continue; }

            var name = entry.FullName;
            entry.Delete();
            using var target = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
            target.Write(match.Data);
        }
        return reduced;
    }

    private static string Kind(string extension) => extension.ToLowerInvariant() is ".jpg" or ".jpeg" ? "jpeg" : extension.ToLowerInvariant();

    private static double PixelWidth(byte[] data)
    {
        try { return new MagickImageInfo(data).Width; }
        catch (MagickException) { return 0; } // a vector drawing, which is never reduced
    }

    private sealed record Appearance(double Width, double Shape, byte[] Thumbnail);

    private static Appearance? Look(byte[] data)
    {
        try
        {
            using var image = new MagickImage(data);
            var (width, shape) = ((double)image.Width, (double)image.Width / image.Height);
            image.Alpha(AlphaAction.Remove);
            image.ColorSpace = ColorSpace.sRGB;
            image.Resize(new MagickGeometry(24, 24) { IgnoreAspectRatio = true });
            image.Depth = 8;
            return new(width, shape, image.ToByteArray(MagickFormat.Rgb));
        }
        catch (MagickException) { return null; }
    }

    /// <summary>The average difference per colour value, from 0 to 255.</summary>
    private static double Difference(byte[] a, byte[] b) =>
        a.Length != b.Length ? double.MaxValue : a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
}
