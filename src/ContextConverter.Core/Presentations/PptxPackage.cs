using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace ContextConverter.Core.Presentations;

/// <summary>Reads the parts of a PPTX or PPSX file that we need. Names are matched without namespaces, since there are two dialects.</summary>
internal sealed class PptxPackage : IDisposable
{
    private readonly ZipArchive _zip;

    public PptxPackage(string path)
    {
        _zip = OldPowerPointFile.OpenZip(path, "PowerPoint file");
        var presentation = Xml("ppt/presentation.xml") ?? throw new ConversionException("This file is damaged or isn't really a PowerPoint file.");
        var links = Links("ppt/presentation.xml");
        Slides = [.. presentation.Descendants().Where(e => e.Name.LocalName == "sldId")
            .Select(e => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace != XNamespace.None)?.Value)
            .Where(id => id is not null && links.ContainsKey(id)).Select(id => links[id!].Target)];
        SlideWidth = (double?)presentation.Descendants().FirstOrDefault(e => e.Name.LocalName == "sldSz")?.Attribute("cx") ?? 12192000;
    }

    /// <summary>Slide parts in the order they are shown.</summary>
    public IReadOnlyList<string> Slides { get; }

    public double SlideWidth { get; }

    public IEnumerable<string> PartNames => _zip.Entries.Select(e => e.FullName);

    public void Dispose() => _zip.Dispose();

    public byte[]? Read(string part)
    {
        if (_zip.GetEntry(part) is not { } entry) return null;
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public XDocument? Xml(string part)
    {
        if (_zip.GetEntry(part) is not { } entry) return null;
        using var stream = entry.Open();
        try { return XDocument.Load(stream); }
        catch (XmlException e) { throw new ConversionException("This file is damaged or isn't really a PowerPoint file.", e); }
    }

    /// <summary>What a part points to inside the file, by id. Links to the outside are left out.</summary>
    public IReadOnlyDictionary<string, (string Type, string Target)> Links(string part)
    {
        var slash = part.LastIndexOf('/');
        var links = Xml($"{part[..slash]}/_rels/{part[(slash + 1)..]}.rels");
        var found = new Dictionary<string, (string, string)>();
        foreach (var link in links?.Descendants().Where(e => e.Name.LocalName == "Relationship") ?? [])
        {
            if ((string?)link.Attribute("Id") is not { } id || (string?)link.Attribute("Target") is not { } target) continue;
            if ((string?)link.Attribute("TargetMode") == "External" || target.Contains("://", StringComparison.Ordinal)) continue;
            var type = ((string?)link.Attribute("Type") ?? "").Split('/')[^1];
            found[id] = (type, Uri.UnescapeDataString(new Uri(new Uri($"part:///{part}"), target).AbsolutePath).TrimStart('/'));
        }
        return found;
    }

    /// <summary>Image parts a slide or layout uses, in the order they appear in it.</summary>
    public IEnumerable<string> Images(string part)
    {
        var mentions = Xml(part)?.Descendants().Attributes()
            .Where(a => !a.IsNamespaceDeclaration && a.Name.Namespace != XNamespace.None).Select(a => a.Value).ToList() ?? [];
        return Links(part).Where(l => l.Value.Type == "image")
            .OrderBy(l => mentions.IndexOf(l.Key) is var i && i < 0 ? int.MaxValue : i)
            .Select(l => l.Value.Target).Distinct();
    }

    /// <summary>The layouts, masters and themes behind the slides.</summary>
    public IEnumerable<string> Backdrops()
    {
        var seen = new HashSet<string>();
        var next = new Queue<string>(Slides);
        while (next.TryDequeue(out var part))
            foreach (var link in Links(part).Values.Where(l => l.Type is "slideLayout" or "slideMaster" or "theme"))
            {
                // A master lists all its layouts, used or not; follow only the way up.
                if (part.Contains("/slideMasters/", StringComparison.Ordinal) && link.Type == "slideLayout") continue;
                if (seen.Add(link.Target)) next.Enqueue(link.Target);
            }
        return seen;
    }
}
