using System.Globalization;
using System.IO.Compression;
using System.Text;
using ImageMagick;

namespace ContextConverter.Core.Presentations;

/// <summary>Writes presentations in which every slide is one picture.</summary>
public static class PictureDeck
{
    /// <summary>
    /// Slides are made large enough that pictures have only this many pixels per inch. PowerPoint shrinks anything
    /// above 220 when it saves, and leaves the rest exactly as it is.
    /// </summary>
    private const int PixelsPerInch = 200;
    private const int EmuPerPixel = 914400 / PixelsPerInch;

    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    private const string EmptyTree = "<p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>";

    public static void WritePptx(IReadOnlyList<string> pictures, string output)
    {
        var (width, height) = Size(pictures[0]);
        using var zip = new ZipArchive(File.Create(output), ZipArchiveMode.Create);
        var numbers = Enumerable.Range(1, pictures.Count).ToList();

        Text(zip, "[Content_Types].xml", $"""
            {Header}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Default Extension="png" ContentType="image/png"/><Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/><Override PartName="/ppt/slideMasters/slideMaster1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml"/><Override PartName="/ppt/slideLayouts/slideLayout1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml"/><Override PartName="/ppt/theme/theme1.xml" ContentType="application/vnd.openxmlformats-officedocument.theme+xml"/>{string.Concat(numbers.Select(n => $"<Override PartName=\"/ppt/slides/slide{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>"))}</Types>
            """);
        Text(zip, "_rels/.rels", Relationships(("rId1", "officeDocument", "ppt/presentation.xml")));
        Text(zip, "ppt/presentation.xml", $"""
            {Header}<p:presentation xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}"><p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst><p:sldIdLst>{string.Concat(numbers.Select(n => $"<p:sldId id=\"{255 + n}\" r:id=\"rId{n + 2}\"/>"))}</p:sldIdLst><p:sldSz cx="{width * EmuPerPixel}" cy="{height * EmuPerPixel}"/><p:notesSz cx="6858000" cy="9144000"/></p:presentation>
            """);
        Text(zip, "ppt/_rels/presentation.xml.rels", Relationships([("rId1", "slideMaster", "slideMasters/slideMaster1.xml"),
            ("rId2", "theme", "theme/theme1.xml"), .. numbers.Select(n => ($"rId{n + 2}", "slide", $"slides/slide{n}.xml"))]));
        Text(zip, "ppt/slideMasters/slideMaster1.xml", $"""
            {Header}<p:sldMaster xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}"><p:cSld><p:bg><p:bgPr><a:solidFill><a:srgbClr val="FFFFFF"/></a:solidFill><a:effectLst/></p:bgPr></p:bg>{EmptyTree}</p:spTree></p:cSld><p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/><p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst></p:sldMaster>
            """);
        Text(zip, "ppt/slideMasters/_rels/slideMaster1.xml.rels", Relationships(("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml"), ("rId2", "theme", "../theme/theme1.xml")));
        Text(zip, "ppt/slideLayouts/slideLayout1.xml", $"""
            {Header}<p:sldLayout xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}" type="blank"><p:cSld name="Blank">{EmptyTree}</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>
            """);
        Text(zip, "ppt/slideLayouts/_rels/slideLayout1.xml.rels", Relationships(("rId1", "slideMaster", "../slideMasters/slideMaster1.xml")));
        Text(zip, "ppt/theme/theme1.xml", Theme());

        foreach (var n in numbers)
        {
            var (x, y, w, h) = Fit(Size(pictures[n - 1]), width, height);
            Text(zip, $"ppt/slides/slide{n}.xml", $"""
                {Header}<p:sld xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}"><p:cSld>{EmptyTree}<p:pic><p:nvPicPr><p:cNvPr id="2" name="Slide {n}"/><p:cNvPicPr><a:picLocks noChangeAspect="1"/></p:cNvPicPr><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed="rId2"/><a:stretch><a:fillRect/></a:stretch></p:blipFill><p:spPr><a:xfrm><a:off x="{x * EmuPerPixel:0}" y="{y * EmuPerPixel:0}"/><a:ext cx="{w * EmuPerPixel:0}" cy="{h * EmuPerPixel:0}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr></p:pic></p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>
                """);
            Text(zip, $"ppt/slides/_rels/slide{n}.xml.rels", Relationships(("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml"), ("rId2", "image", $"../media/image{n}.png")));
            Picture(zip, $"ppt/media/image{n}.png", pictures[n - 1]);
        }
    }

    public static void WriteOdp(IReadOnlyList<string> pictures, string output)
    {
        const string names = "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" xmlns:svg=\"urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" office:version=\"1.2\"";
        const string type = "application/vnd.oasis.opendocument.presentation";
        var (width, height) = Size(pictures[0]);
        using var zip = new ZipArchive(File.Create(output), ZipArchiveMode.Create);

        Text(zip, "mimetype", type, CompressionLevel.NoCompression); // the format requires this first, uncompressed
        Text(zip, "styles.xml", $"""
            {Header}<office:document-styles {names}><office:styles/><office:automatic-styles><style:page-layout style:name="PM1"><style:page-layout-properties fo:margin-top="0in" fo:margin-bottom="0in" fo:margin-left="0in" fo:margin-right="0in" fo:page-width="{Inches(width)}" fo:page-height="{Inches(height)}" style:print-orientation="{(width >= height ? "landscape" : "portrait")}"/></style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name="Default" style:page-layout-name="PM1"/></office:master-styles></office:document-styles>
            """);
        var pages = new StringBuilder();
        for (var i = 0; i < pictures.Count; i++)
        {
            var (x, y, w, h) = Fit(Size(pictures[i]), width, height);
            pages.Append($"<draw:page draw:name=\"Slide {i + 1}\" draw:master-page-name=\"Default\"><draw:frame svg:x=\"{Inches(x)}\" svg:y=\"{Inches(y)}\" svg:width=\"{Inches(w)}\" svg:height=\"{Inches(h)}\"><draw:image xlink:href=\"Pictures/image{i + 1}.png\" xlink:type=\"simple\" xlink:show=\"embed\" xlink:actuate=\"onLoad\"/></draw:frame></draw:page>");
            Picture(zip, $"Pictures/image{i + 1}.png", pictures[i]);
        }
        Text(zip, "content.xml", $"{Header}<office:document-content {names}><office:body><office:presentation>{pages}</office:presentation></office:body></office:document-content>");
        Text(zip, "META-INF/manifest.xml", $"""
            {Header}<manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.2"><manifest:file-entry manifest:full-path="/" manifest:media-type="{type}"/><manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/><manifest:file-entry manifest:full-path="styles.xml" manifest:media-type="text/xml"/>{string.Concat(pictures.Select((_, i) => $"<manifest:file-entry manifest:full-path=\"Pictures/image{i + 1}.png\" manifest:media-type=\"image/png\"/>"))}</manifest:manifest>
            """);
    }

    private static string Inches(double pixels) => (pixels / PixelsPerInch).ToString("0.####", CultureInfo.InvariantCulture) + "in";

    private static (double W, double H) Size(string picture)
    {
        var info = new MagickImageInfo(picture);
        return (info.Width, info.Height);
    }

    /// <summary>A page shaped differently from the first is centred, whole, on its slide.</summary>
    private static (double X, double Y, double W, double H) Fit((double W, double H) picture, double width, double height)
    {
        var scale = Math.Min(width / picture.W, height / picture.H);
        var (w, h) = (picture.W * scale, picture.H * scale);
        return ((width - w) / 2, (height - h) / 2, w, h);
    }

    private static void Text(ZipArchive zip, string path, string content, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var stream = zip.CreateEntry(path, level).Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }

    private static void Picture(ZipArchive zip, string path, string file)
    {
        using var target = zip.CreateEntry(path, CompressionLevel.NoCompression).Open(); // PNG is already compressed
        using var source = File.OpenRead(file);
        source.CopyTo(target);
    }

    private static string Relationships(params (string Id, string Type, string Target)[] items) =>
        $"{Header}<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        string.Concat(items.Select(i => $"<Relationship Id=\"{i.Id}\" Type=\"{R}/{i.Type}\" Target=\"{i.Target}\"/>")) + "</Relationships>";

    /// <summary>The smallest theme PowerPoint accepts. Nothing on the slides uses it.</summary>
    private static string Theme()
    {
        var colours = string.Concat(new[] { ("dk1", "000000"), ("lt1", "FFFFFF"), ("dk2", "44546A"), ("lt2", "E7E6E6"), ("accent1", "4472C4"), ("accent2", "ED7D31"), ("accent3", "A5A5A5"), ("accent4", "FFC000"), ("accent5", "5B9BD5"), ("accent6", "70AD47"), ("hlink", "0563C1"), ("folHlink", "954F72") }
            .Select(c => $"<a:{c.Item1}><a:srgbClr val=\"{c.Item2}\"/></a:{c.Item1}>"));
        const string font = "<a:latin typeface=\"Arial\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/>";
        const string fill = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
        const string line = "<a:ln w=\"6350\">" + fill + "</a:ln>";
        const string effect = "<a:effectStyle><a:effectLst/></a:effectStyle>";
        return $"{Header}<a:theme xmlns:a=\"{A}\" name=\"Pictures\"><a:themeElements><a:clrScheme name=\"Pictures\">{colours}</a:clrScheme><a:fontScheme name=\"Pictures\"><a:majorFont>{font}</a:majorFont><a:minorFont>{font}</a:minorFont></a:fontScheme><a:fmtScheme name=\"Pictures\"><a:fillStyleLst>{fill}{fill}{fill}</a:fillStyleLst><a:lnStyleLst>{line}{line}{line}</a:lnStyleLst><a:effectStyleLst>{effect}{effect}{effect}</a:effectStyleLst><a:bgFillStyleLst>{fill}{fill}{fill}</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>";
    }
}
