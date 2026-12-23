using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using ImageMagick;

namespace ContextConverter.Core.Presentations;

/// <param name="Picture">The image, or a video's first frame.</param>
/// <param name="Backdrop">A JPG that fills the slide behind the picture.</param>
/// <param name="Turn">Degrees clockwise to turn it by, after mirroring.</param>
public sealed record DeckSlide(string Picture, string Name, double Width, double Height, int Turn = 0, bool Mirrored = false, DeckVideo? Video = null, string? Backdrop = null);

public sealed record DeckVideo(string Path, TimeSpan Duration);

/// <summary>Writes presentations in which every slide is one picture or video.</summary>
public static class PictureDeck
{
    /// <summary>
    /// Slides are made large enough that pictures have only this many pixels per inch. PowerPoint shrinks anything
    /// above 220 when it saves, and leaves the rest exactly as it is.
    /// </summary>
    public const int PixelsPerInch = 200;
    private const int EmuPerPixel = 914400 / PixelsPerInch;

    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    private const string EmptyTree = "<p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>";

    public static void WritePptx(IReadOnlyList<string> pictures, string output)
    {
        var slides = pictures.Select((p, i) => { var (w, h) = Size(p); return new DeckSlide(p, $"Slide {i + 1}", w, h); }).ToList();
        WritePptx(slides, slides[0].Width * EmuPerPixel, slides[0].Height * EmuPerPixel, "FFFFFF", output);
    }

    /// <summary>Writes one slide for each picture or video, each shown whole and as large as fits.</summary>
    /// <param name="width">Slide width in EMU, 914,400 to the inch.</param>
    public static void WritePptx(IReadOnlyList<DeckSlide> slides, double width, double height, string background, string output)
    {
        using var zip = new ZipArchive(File.Create(output), ZipArchiveMode.Create);
        var numbers = Enumerable.Range(1, slides.Count).ToList();

        Text(zip, "[Content_Types].xml", $"""
            {Header}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>{string.Concat(ContentTypes.Select(t => $"<Default Extension=\"{t.Key}\" ContentType=\"{t.Value}\"/>"))}<Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/><Override PartName="/ppt/slideMasters/slideMaster1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml"/><Override PartName="/ppt/slideLayouts/slideLayout1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml"/><Override PartName="/ppt/theme/theme1.xml" ContentType="application/vnd.openxmlformats-officedocument.theme+xml"/>{string.Concat(numbers.Select(n => $"<Override PartName=\"/ppt/slides/slide{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>"))}</Types>
            """);
        Text(zip, "_rels/.rels", Relationships(("rId1", "officeDocument", "ppt/presentation.xml")));
        Text(zip, "ppt/presentation.xml", $"""
            {Header}<p:presentation xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}"><p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst><p:sldIdLst>{string.Concat(numbers.Select(n => $"<p:sldId id=\"{255 + n}\" r:id=\"rId{n + 2}\"/>"))}</p:sldIdLst><p:sldSz cx="{width:0}" cy="{height:0}"/><p:notesSz cx="6858000" cy="9144000"/></p:presentation>
            """);
        Text(zip, "ppt/_rels/presentation.xml.rels", Relationships([("rId1", "slideMaster", "slideMasters/slideMaster1.xml"),
            ("rId2", "theme", "theme/theme1.xml"), .. numbers.Select(n => ($"rId{n + 2}", "slide", $"slides/slide{n}.xml"))]));
        Text(zip, "ppt/slideMasters/slideMaster1.xml", $"""
            {Header}<p:sldMaster xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}"><p:cSld><p:bg><p:bgPr><a:solidFill><a:srgbClr val="{background}"/></a:solidFill><a:effectLst/></p:bgPr></p:bg>{EmptyTree}</p:spTree></p:cSld><p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/><p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst></p:sldMaster>
            """);
        Text(zip, "ppt/slideMasters/_rels/slideMaster1.xml.rels", Relationships(("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml"), ("rId2", "theme", "../theme/theme1.xml")));
        Text(zip, "ppt/slideLayouts/slideLayout1.xml", $"""
            {Header}<p:sldLayout xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}" type="blank"><p:cSld name="Blank">{EmptyTree}</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>
            """);
        Text(zip, "ppt/slideLayouts/_rels/slideLayout1.xml.rels", Relationships(("rId1", "slideMaster", "../slideMasters/slideMaster1.xml")));
        Text(zip, "ppt/theme/theme1.xml", Theme());

        foreach (var n in numbers)
        {
            var slide = slides[n - 1];
            var picture = $"image{n}{Path.GetExtension(slide.Picture).ToLowerInvariant()}";
            List<(string, string, string)> links = [("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml"), ("rId2", "image", $"../media/{picture}")];
            if (slide.Video is { } video)
            {
                var name = $"media{n}{Path.GetExtension(video.Path).ToLowerInvariant()}";
                links.AddRange([("rId3", "video", $"../media/{name}"), ("rId4", "http://schemas.microsoft.com/office/2007/relationships/media", $"../media/{name}")]);
                Picture(zip, $"ppt/media/{name}", video.Path);
            }
            if (slide.Backdrop is { } backdrop)
            {
                links.Add(("rId5", "image", $"../media/backdrop{n}.jpg"));
                Picture(zip, $"ppt/media/backdrop{n}.jpg", backdrop);
            }
            Text(zip, $"ppt/slides/slide{n}.xml", SlideXml(slide, width, height));
            Text(zip, $"ppt/slides/_rels/slide{n}.xml.rels", Relationships([.. links]));
            Picture(zip, $"ppt/media/{picture}", slide.Picture);
        }
    }

    private static readonly Dictionary<string, string> ContentTypes = new()
    {
        ["png"] = "image/png", ["jpg"] = "image/jpeg", ["gif"] = "image/gif", ["mp4"] = "video/mp4", ["wmv"] = "video/x-ms-wmv",
    };

    private static string SlideXml(DeckSlide slide, double width, double height)
    {
        // The size is given before turning, and the picture turns around its centre.
        var sideways = slide.Turn % 180 != 0;
        var (_, _, w, h) = Fit(sideways ? (slide.Height, slide.Width) : (slide.Width, slide.Height), width, height);
        if (sideways) (w, h) = (h, w);
        var turn = (slide.Turn == 0 ? "" : $" rot=\"{slide.Turn * 60000}\"") + (slide.Mirrored ? " flipH=\"1\"" : "");
        var name = SecurityElement.Escape(slide.Name);
        var behind = slide.Backdrop is null ? "" : "<p:bg><p:bgPr><a:blipFill><a:blip r:embed=\"rId5\"/><a:stretch><a:fillRect/></a:stretch></a:blipFill><a:effectLst/></p:bgPr></p:bg>";
        var click = slide.Video is null ? "" : "<a:hlinkClick r:id=\"\" action=\"ppaction://media\"/>";
        var media = slide.Video is null ? "<p:nvPr/>" : "<p:nvPr><a:videoFile r:link=\"rId3\"/><p:extLst><p:ext uri=\"{DAA4B4D4-6D71-4841-9C94-3DE7FCFB9230}\"><p14:media xmlns:p14=\"http://schemas.microsoft.com/office/powerpoint/2010/main\" r:embed=\"rId4\"/></p:ext></p:extLst></p:nvPr>";
        return $"""
            {Header}<p:sld xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}"><p:cSld>{behind}{EmptyTree}<p:pic><p:nvPicPr><p:cNvPr id="2" name="{name}">{click}</p:cNvPr><p:cNvPicPr><a:picLocks noChangeAspect="1"/></p:cNvPicPr>{media}</p:nvPicPr><p:blipFill><a:blip r:embed="rId2"/><a:stretch><a:fillRect/></a:stretch></p:blipFill><p:spPr><a:xfrm{turn}><a:off x="{(width - w) / 2:0}" y="{(height - h) / 2:0}"/><a:ext cx="{w:0}" cy="{h:0}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr></p:pic></p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>{(slide.Video is { } video ? PlayOnArrival(video.Duration) : "")}</p:sld>
            """;
    }

    /// <summary>What PowerPoint itself writes for a video that starts with its slide and pauses when clicked.</summary>
    private static string PlayOnArrival(TimeSpan duration)
    {
        const string target = "<p:tgtEl><p:spTgt spid=\"2\"/></p:tgtEl>", now = "<p:stCondLst><p:cond delay=\"0\"/></p:stCondLst>";
        static string Command(int id, string start, string node, string call, double milliseconds) =>
            $"<p:par><p:cTn id=\"{id}\" fill=\"hold\"><p:stCondLst>{start}</p:stCondLst><p:childTnLst><p:par><p:cTn id=\"{id + 1}\" fill=\"hold\">{now}<p:childTnLst><p:par><p:cTn id=\"{id + 2}\" {node} presetClass=\"mediacall\" presetSubtype=\"0\" fill=\"hold\">{now}<p:childTnLst><p:cmd type=\"call\" cmd=\"{call}\"><p:cBhvr><p:cTn id=\"{id + 3}\" dur=\"{milliseconds:0}\" fill=\"hold\"/>{target}</p:cBhvr></p:cmd></p:childTnLst></p:cTn></p:par></p:childTnLst></p:cTn></p:par></p:childTnLst></p:cTn></p:par>";
        static string Slide(string moment, string list) => $"<p:{list}><p:cond evt=\"{moment}\" delay=\"0\"><p:tgtEl><p:sldTgt/></p:tgtEl></p:cond></p:{list}>";
        return "<p:timing><p:tnLst><p:par><p:cTn id=\"1\" dur=\"indefinite\" restart=\"never\" nodeType=\"tmRoot\"><p:childTnLst>" +
            "<p:seq concurrent=\"1\" nextAc=\"seek\"><p:cTn id=\"2\" dur=\"indefinite\" nodeType=\"mainSeq\"><p:childTnLst>" +
            Command(3, "<p:cond delay=\"indefinite\"/><p:cond evt=\"onBegin\" delay=\"0\"><p:tn val=\"2\"/></p:cond>", "nodeType=\"afterEffect\" presetID=\"1\"", "playFrom(0.0)", Math.Max(1, duration.TotalMilliseconds)) +
            $"</p:childTnLst></p:cTn>{Slide("onPrev", "prevCondLst")}{Slide("onNext", "nextCondLst")}</p:seq>" +
            $"<p:video><p:cMediaNode vol=\"80000\"><p:cTn id=\"7\" fill=\"hold\" display=\"0\"><p:stCondLst><p:cond delay=\"indefinite\"/></p:stCondLst></p:cTn>{target}</p:cMediaNode></p:video>" +
            $"<p:seq concurrent=\"1\" nextAc=\"seek\"><p:cTn id=\"8\" restart=\"whenNotActive\" fill=\"hold\" evtFilter=\"cancelBubble\" nodeType=\"interactiveSeq\"><p:stCondLst><p:cond evt=\"onClick\" delay=\"0\">{target}</p:cond></p:stCondLst><p:endSync evt=\"end\" delay=\"0\"><p:rtn val=\"all\"/></p:endSync><p:childTnLst>" +
            Command(9, "<p:cond delay=\"0\"/>", "nodeType=\"clickEffect\" presetID=\"2\"", "togglePause", 1) +
            $"</p:childTnLst></p:cTn><p:nextCondLst><p:cond evt=\"onClick\" delay=\"0\">{target}</p:cond></p:nextCondLst></p:seq></p:childTnLst></p:cTn></p:par></p:tnLst></p:timing>";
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
        string.Concat(items.Select(i => $"<Relationship Id=\"{i.Id}\" Type=\"{(i.Type.Contains(':') ? i.Type : $"{R}/{i.Type}")}\" Target=\"{i.Target}\"/>")) + "</Relationships>";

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
