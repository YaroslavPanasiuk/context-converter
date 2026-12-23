using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Tokens;

namespace ContextConverter.Core.Presentations;

public sealed record ExtractedImages(int Count, int Unreadable);

/// <summary>Copies the images out of a presentation, unchanged wherever the format allows.</summary>
public static class DeckImages
{
    public static Task<ExtractedImages> ExtractAsync(string input, string folder, CancellationToken ct) => Task.Run(() =>
    {
        var saver = new Saver(folder, ct);
        switch (Path.GetExtension(input).ToLowerInvariant())
        {
            case ".pdf": FromPdf(input, saver); break;
            case ".odp": FromOdp(input, saver); break;
            case ".ppt" or ".pps": FromPpt(input, saver); break;
            default: FromPptx(input, saver); break;
        }
        return new ExtractedImages(saver.Count, saver.Unreadable);
    }, ct);

    private static void FromPptx(string input, Saver saver)
    {
        using var deck = new PptxPackage(input);
        for (var i = 0; i < deck.Slides.Count; i++)
            foreach (var image in deck.Images(deck.Slides[i])) Save($"slide{i + 1:00}", image);
        foreach (var backdrop in deck.Backdrops())
            foreach (var image in deck.Images(backdrop)) Save("layout", image);

        void Save(string group, string part)
        {
            if (deck.Read(part) is { } data) saver.Save(group, Path.GetExtension(part), data);
        }
    }

    private static void FromOdp(string input, Saver saver)
    {
        using var zip = OldPowerPointFile.OpenZip(input, "presentation");
        if (Load("META-INF/manifest.xml")?.Descendants().Any(e => e.Name.LocalName == "encryption-data") == true)
            throw new ConversionException("This presentation is protected with a password.");
        var content = Load("content.xml") ?? throw new ConversionException("This file is damaged or isn't really a presentation.");
        var number = 0;
        foreach (var page in content.Descendants().Where(e => e.Name.LocalName == "page"))
        {
            number++;
            Save($"slide{number:00}", page);
        }
        Save("layout", content.Root!); // slide backgrounds are listed outside the slides
        if (Load("styles.xml")?.Root is { } styles) Save("layout", styles);

        void Save(string group, XElement root)
        {
            foreach (var link in root.Descendants().Attributes().Where(a => a.Name.LocalName == "href"))
            {
                if (zip.GetEntry(link.Value.StartsWith("./", StringComparison.Ordinal) ? link.Value[2..] : link.Value) is not { } entry
                    || !entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal)) continue;
                using var stream = entry.Open();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                saver.Save(group, Path.GetExtension(entry.Name), copy.ToArray());
            }
        }

        XDocument? Load(string name)
        {
            if (zip.GetEntry(name) is not { } entry) return null;
            using var stream = entry.Open();
            try { return XDocument.Load(stream); }
            catch (XmlException e) { throw new ConversionException("This file is damaged or isn't really a presentation.", e); }
        }
    }

    private static void FromPpt(string input, Saver saver)
    {
        foreach (var (extension, data) in OldPowerPointFile.Images(input)) saver.Save("image", extension, data);
    }

    private static void FromPdf(string input, Saver saver) => PdfPages.Reading(() =>
    {
        using var document = PdfDocument.Open(input);
        foreach (var page in document.GetPages())
            foreach (var image in page.GetImages())
            {
                var group = $"page{page.Number:00}";
                switch (OnlyFilter(image))
                {
                    case "DCTDecode": saver.Save(group, ".jpg", image.RawBytes.ToArray()); break;
                    case "JPXDecode": saver.Save(group, ".jp2", image.RawBytes.ToArray()); break;
                    default:
                        if (image.TryGetPng(out var png)) saver.Save(group, ".png", png);
                        else saver.Unreadable++;
                        break;
                }
            }
        return true;
    });

    private static string? OnlyFilter(IPdfImage image) =>
        !image.ImageDictionary.TryGet(NameToken.Filter, out var filter) ? null
        : filter is NameToken name ? name.Data
        : filter is ArrayToken { Length: 1 } list && list.Data[0] is NameToken single ? single.Data : null;

    private sealed class Saver(string folder, CancellationToken ct)
    {
        private readonly HashSet<string> _seen = [];
        private readonly Dictionary<string, int> _numbers = [];

        public int Count { get; private set; }
        public int Unreadable { get; set; }

        public void Save(string group, string extension, byte[] data)
        {
            ct.ThrowIfCancellationRequested();
            if (data.Length == 0 || !_seen.Add(Convert.ToHexString(SHA256.HashData(data)))) return;
            var number = _numbers[group] = _numbers.GetValueOrDefault(group) + 1;
            var name = group == "image" ? $"image_{number:00}" : $"{group}_{number}";
            File.WriteAllBytes(Path.Combine(folder, name + extension.ToLowerInvariant()), data);
            Count++;
        }
    }
}
