using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;

namespace ContextConverter.Core.Presentations;

/// <summary>Finds fonts a deck uses that this PC doesn't have.</summary>
internal static class Fonts
{
    /// <summary>Works for PPTX, PPSX and ODP. PPT keeps its fonts in a form that isn't read here.</summary>
    public static IReadOnlyList<string> Missing(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".pptx" or ".ppsx" => [.. FromPptx(path).Where(f => !IsInstalled(f)).Order()],
            ".odp" => [.. FromOdp(path).Where(f => !IsInstalled(f)).Order()],
            _ => [],
        };

    private static HashSet<string> FromPptx(string path)
    {
        using var deck = new PptxPackage(path);
        var embedded = deck.Xml("ppt/presentation.xml")!.Descendants().Where(e => e.Name.LocalName == "embeddedFont")
            .SelectMany(e => e.Elements()).Attributes("typeface").Select(a => a.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in deck.Slides.Concat(deck.Backdrops()))
        {
            var isTheme = part.Contains("/theme/", StringComparison.Ordinal);
            foreach (var font in deck.Xml(part)?.Descendants().Where(e => e.Name.LocalName == "latin") ?? [])
            {
                // Names starting with + point at the theme's fonts, which are read from the theme itself.
                if ((string?)font.Attribute("typeface") is { Length: > 0 } name && name[0] != '+'
                    && (!isTheme || font.Parent?.Name.LocalName is "majorFont" or "minorFont")) used.Add(name);
            }
        }
        used.ExceptWith(embedded);
        return used;
    }

    private static HashSet<string> FromOdp(string path)
    {
        using var zip = OldPowerPointFile.OpenZip(path, "presentation");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (zip.GetEntry("content.xml") is not { } entry) return used;
        using var stream = entry.Open();
        XDocument content;
        try { content = XDocument.Load(stream); }
        catch (XmlException e) { throw new ConversionException("This file is damaged or isn't really a presentation.", e); }
        foreach (var face in content.Descendants().Where(e => e.Name.LocalName == "font-face" && !e.HasElements)) // children mean it is embedded
            if (face.Attributes().FirstOrDefault(a => a.Name.LocalName == "font-family")?.Value.Trim('\'', '"') is { Length: > 0 } name)
                used.Add(name);
        return used;
    }

    private static bool IsInstalled(string family)
    {
        const int longestName = 31;
        var screen = GetDC(0);
        try
        {
            var found = false;
            var query = new LogFont { Characters = 1, FaceName = family.Length > longestName ? family[..longestName] : family };
            EnumFontFamiliesExW(screen, ref query, (_, _, _, _) => { found = true; return 0; }, 0, 0);
            return found;
        }
        finally { ReleaseDC(0, screen); }
    }

    private delegate int FontFound(nint font, nint metrics, uint type, nint state);

    [StructLayout(LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, Characters, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FaceName;
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int EnumFontFamiliesExW(nint screen, ref LogFont query, FontFound found, nint state, uint flags);

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint screen);
}
