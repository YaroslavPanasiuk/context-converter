using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using ContextConverter.Core;
using ContextConverter.Core.Presentations;
using ImageMagick;
using UglyToad.PdfPig;

namespace ContextConverter.Tests;

/// <summary>Skipped where PowerPoint is missing or already open, so nobody's work is disturbed.</summary>
public sealed class PowerPointFactAttribute : FactAttribute
{
    public PowerPointFactAttribute()
    {
        if (!PowerPointEngine.IsInstalled) Skip = "PowerPoint is not installed.";
        else if (Process.GetProcessesByName("POWERPNT").Length > 0) Skip = "PowerPoint is open.";
    }
}

/// <summary>Uses an installed LibreOffice, or the soffice.exe named by CC_LIBREOFFICE.</summary>
public sealed class LibreOfficeFactAttribute : FactAttribute
{
    public static string? Program { get; } = Environment.GetEnvironmentVariable("CC_LIBREOFFICE") ?? LibreOfficeEngine.FindProgram();
    public LibreOfficeFactAttribute() { if (Program is null) Skip = "LibreOffice is not available."; }
}

public abstract class ConverterTestBase : DeckTestBase
{
    protected static readonly byte[] BigPhoto = MakePhoto(4000, 3000), SmallPhoto = MakePhoto(1200, 900);

    private static byte[] MakePhoto(uint width, uint height)
    {
        using var image = new MagickImage("plasma:#803010-#1050a0", new MagickReadSettings { Width = 400, Height = 300 }) { Quality = 90 };
        image.Resize(width, height); // drawing it full size takes 20 seconds
        return image.ToByteArray(MagickFormat.Jpeg);
    }

    protected static PresentationConverter Converter(ISlideEngine? powerPoint, ISlideEngine? libreOffice) =>
        new(powerPoint, () => libreOffice, (_, _) => Task.FromResult(false));

    protected static ISlideEngine LibreOffice() => new LibreOfficeEngine(LibreOfficeFactAttribute.Program!,
        Path.Combine(Path.GetTempPath(), "cc-tests-libreoffice"));

    protected static Task<ConversionResult> Run(PresentationConverter converter, string input, ActionId action) =>
        converter.ConvertAsync(input, action, new Progress<double>(), default);

    /// <summary>A widescreen deck: a text slide, a photo 10 inches wide with a caption, and optionally a hidden slide.</summary>
    protected string RealDeck(string name, byte[] photo, bool hiddenSlide = false, string font = "Arial")
    {
        var blank = Folder.File("blank.png");
        File.WriteAllBytes(blank, Image("#ffffff", 384, 216));
        var path = Folder.File(name);
        PictureDeck.WritePptx(hiddenSlide ? [blank, blank, blank] : [blank, blank], path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        string Read(string part) { using var r = new StreamReader(zip.GetEntry(part)!.Open()); return r.ReadToEnd(); }
        void Write(string part, byte[] data) { zip.GetEntry(part)?.Delete(); using var s = zip.CreateEntry(part).Open(); s.Write(data); }

        string Box(string text) => $"<p:sp><p:nvSpPr><p:cNvPr id=\"9\" name=\"Text\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"9300000\" y=\"500000\"/><a:ext cx=\"2700000\" cy=\"900000\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr><p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"en-US\" sz=\"2400\"><a:latin typeface=\"{font}\"/></a:rPr><a:t>{text}</a:t></a:r></a:p></p:txBody></p:sp>";
        var slide = Read("ppt/slides/slide1.xml");
        int from = slide.IndexOf("<p:pic>"), to = slide.IndexOf("</p:pic>") + "</p:pic>".Length;
        var picture = System.Text.RegularExpressions.Regex.Replace(slide[from..to], "<a:off.*?/><a:ext.*?/>", "<a:off x=\"0\" y=\"0\"/><a:ext cx=\"9144000\" cy=\"6858000\"/>");
        Write("ppt/slides/slide1.xml", Encoding.UTF8.GetBytes(slide[..from] + Box("Hello") + slide[to..]));
        Write("ppt/slides/slide2.xml", Encoding.UTF8.GetBytes(slide[..from] + picture + Box("Caption") + slide[to..]));
        if (hiddenSlide) Write("ppt/slides/slide3.xml", Encoding.UTF8.GetBytes((slide[..from] + Box("Secret") + slide[to..]).Replace("<p:sld ", "<p:sld show=\"0\" ")));
        Write("ppt/presentation.xml", Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(Read("ppt/presentation.xml"), "<p:sldSz.*?/>", "<p:sldSz cx=\"12192000\" cy=\"6858000\"/>")));
        Write("ppt/slides/_rels/slide2.xml.rels", Encoding.UTF8.GetBytes(Read("ppt/slides/_rels/slide2.xml.rels").Replace("image2.png", "photo.jpg")));
        Write("ppt/media/photo.jpg", photo);
        return path;
    }

    protected async Task<List<byte[]>> ImagesIn(string deck)
    {
        var folder = Directory.CreateDirectory(Folder.File("i" + Guid.NewGuid().ToString("N"))).FullName;
        await DeckImages.ExtractAsync(deck, folder, default);
        return Directory.GetFiles(folder).Order(StringComparer.Ordinal).Select(File.ReadAllBytes).ToList();
    }

    protected static List<string> Words(string pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return document.GetPages().Select(p => p.Text.Trim()).ToList();
    }
}

[Collection("PowerPoint")]
public sealed class PowerPointTests : ConverterTestBase
{
    private static PresentationConverter PowerPoint => Converter(new PowerPointEngine(), null);

    [PowerPointFact]
    public async Task Powerpoint_has_closed_by_the_time_a_conversion_ends()
    {
        // The next file could otherwise be sent to the PowerPoint that is closing, and wait forever.
        var deck = RealDeck("deck.pptx", SmallPhoto);
        for (var i = 0; i < 3; i++)
        {
            await new PowerPointEngine().SaveAsAsync(deck, Folder.File($"copy{i}.ppt"), default);
            Assert.Empty(Process.GetProcessesByName("POWERPNT"));
        }
    }

    [PowerPointFact]
    public async Task Pdf_keeps_its_text_and_shows_photos_at_full_picture_quality()
    {
        var result = await Run(PowerPoint, RealDeck("deck.pptx", BigPhoto, hiddenSlide: true), ActionId.ToPdf);
        var words = Words(result.OutputPath!);
        Assert.Equal(2, words.Count);
        Assert.Contains("Hello", words[0]);
        Assert.Contains("Caption", words[1]);
        using var document = PdfDocument.Open(result.OutputPath!);
        Assert.Empty(document.GetPage(1).GetImages());
        Assert.Contains(document.GetPage(2).GetImages(), i => i.WidthInSamples == 3840);
        Assert.Equal(["1 hidden slide was left out."], result.Notes);
        Assert.DoesNotContain(Process.GetProcessesByName("POWERPNT"), p => !p.WaitForExit(10_000)); // it was closed again
    }

    [PowerPointFact]
    public async Task Ppt_stays_editable_when_no_photo_would_shrink_and_comes_back_unchanged()
    {
        var ppt = await Run(PowerPoint, RealDeck("deck.pptx", SmallPhoto), ActionId.ToPpt);
        Assert.Empty(ppt.Notes);
        Assert.Contains(await ImagesIn(ppt.OutputPath!), i => i.AsSpan().SequenceEqual(SmallPhoto));

        File.Move(ppt.OutputPath!, Folder.File("again.ppt"));
        var pptx = await Run(PowerPoint, Folder.File("again.ppt"), ActionId.ToPptx);
        Assert.Contains(await ImagesIn(pptx.OutputPath!), i => i.AsSpan().SequenceEqual(SmallPhoto));
        using var zip = ZipFile.OpenRead(pptx.OutputPath!);
        using var slide = new StreamReader(zip.GetEntry("ppt/slides/slide1.xml")!.Open());
        Assert.Contains("Hello", slide.ReadToEnd());
    }

    [PowerPointFact]
    public async Task Ppt_becomes_pictures_when_a_photo_would_shrink()
    {
        var result = await Run(PowerPoint, RealDeck("deck.pptx", BigPhoto), ActionId.ToPpt);
        Assert.Contains("Slides are pictures now", Assert.Single(result.Notes));
        var images = await ImagesIn(result.OutputPath!);
        Assert.Equal(2, images.Count);
        Assert.All(images, i => Assert.Equal((3840u, 2160u), (new MagickImageInfo(i).Width, new MagickImageInfo(i).Height)));
    }

    [LibreOfficeFact]
    public async Task Original_photos_are_put_back_after_ppt_to_pptx()
    {
        if (!PowerPointEngine.IsInstalled || Process.GetProcessesByName("POWERPNT").Any(p => !p.WaitForExit(10_000))) return;
        var ppt = Folder.File("old.ppt"); // LibreOffice keeps the large photo, as older programs did
        await LibreOffice().SaveAsAsync(RealDeck("deck.pptx", BigPhoto), ppt, default);
        Assert.Contains(await ImagesIn(ppt), i => i.AsSpan().SequenceEqual(BigPhoto));
        var result = await Run(PowerPoint, ppt, ActionId.ToPptx);
        Assert.Contains(await ImagesIn(result.OutputPath!), i => i.AsSpan().SequenceEqual(BigPhoto));
        Assert.Empty(result.Notes);
    }

    [PowerPointFact]
    public async Task Missing_fonts_are_named_for_old_files_too()
    {
        var ppt = Folder.File("old.ppt");
        await new PowerPointEngine().SaveAsAsync(RealDeck("deck.pptx", SmallPhoto, font: "Nonexistent Sans"), ppt, default);
        var result = await Run(PowerPoint, ppt, ActionId.ToPdf);
        Assert.Equal(["This PC doesn't have these fonts, so text may look different: Nonexistent Sans."], result.Notes);
    }

    [PowerPointFact]
    public async Task Pdf_pages_become_slides_that_powerpoint_opens()
    {
        var pptx = await Run(PowerPoint, TwoPagePdf(), ActionId.ToPptx);
        var back = await new PowerPointEngine().ToPicturesAsync(pptx.OutputPath!, Folder.Path, new Progress<double>(), default);
        Assert.Equal(2, back.Files.Count);
        using var second = new MagickImage(back.Files[1]);
        var colour = second.GetPixels().GetPixel(500, 1000).ToColor()!;
        Assert.True(colour.R > colour.G * 3, colour.ToString());
    }

    [PowerPointFact]
    public async Task An_open_powerpoint_with_unsaved_work_is_left_alone()
    {
        var input = RealDeck("deck.pptx", SmallPhoto);
        // Asynchronous, or the rest of this test would run on the thread it later waits for.
        const TaskCreationOptions later = TaskCreationOptions.RunContinuationsAsynchronously;
        TaskCompletionSource opened = new(later), finished = new(later);
        var checkedState = new TaskCompletionSource<(int, int, int)>(later);
        var user = new Thread(() =>
        {
            dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID("PowerPoint.Application")!)!;
            dynamic work = app.Presentations.Add(0);
            work.Slides.Add(1, 12);
            int security = app.AutomationSecurity;
            opened.SetResult();
            finished.Task.Wait();
            checkedState.SetResult(((int)app.Presentations.Count, (int)work.Slides.Count, (int)app.AutomationSecurity - security));
            work.Saved = -1;
            work.Close();
            app.Quit();
        });
        user.SetApartmentState(ApartmentState.STA);
        user.Start();
        await opened.Task;
        try { await Run(PowerPoint, input, ActionId.ToPdf); }
        finally { finished.SetResult(); }
        Assert.Equal((1, 1, 0), await checkedState.Task);
        user.Join();
    }
}

public sealed class LibreOfficeTests : ConverterTestBase
{
    private static PresentationConverter Libre => Converter(null, LibreOffice());

    [LibreOfficeFact]
    public async Task Pdf_keeps_text_and_original_photos()
    {
        var result = await Run(Libre, RealDeck("Моя & 100%.pptx", BigPhoto, hiddenSlide: true), ActionId.ToPdf);
        var words = Words(result.OutputPath!);
        Assert.Equal(2, words.Count);
        Assert.Contains("Hello", words[0]);
        Assert.Contains(await ImagesIn(result.OutputPath!), i => i.AsSpan().SequenceEqual(BigPhoto));
        Assert.Equal(["LibreOffice drew the slides, so small details may differ from PowerPoint.", "1 hidden slide was left out."], result.Notes);
    }

    [LibreOfficeFact]
    public async Task Two_conversions_at_once_take_turns()
    {
        string[] decks = [RealDeck("a.pptx", SmallPhoto), RealDeck("b.pptx", SmallPhoto)];
        var results = await Task.WhenAll(decks.Select(d => Task.Run(() => Run(Converter(null, LibreOffice()), d, ActionId.ToPdf))));
        Assert.All(results, r => Assert.Equal(2, Words(r.OutputPath!).Count));
    }

    [LibreOfficeFact]
    public async Task Hidden_slides_in_odp_are_mentioned()
    {
        File.WriteAllBytes(Folder.File("p.png"), Image("#123456", 384, 216));
        PictureDeck.WriteOdp([Folder.File("p.png"), Folder.File("p.png")], Folder.File("deck.odp"));
        using (var zip = ZipFile.Open(Folder.File("deck.odp"), ZipArchiveMode.Update))
        {
            string text;
            using (var reader = new StreamReader(zip.GetEntry("content.xml")!.Open())) text = reader.ReadToEnd();
            zip.GetEntry("content.xml")!.Delete();
            text = text.Replace("<office:body>", "<office:automatic-styles><style:style style:name=\"dp1\" style:family=\"drawing-page\"><style:drawing-page-properties presentation:visibility=\"hidden\" xmlns:presentation=\"urn:oasis:names:tc:opendocument:xmlns:presentation:1.0\"/></style:style></office:automatic-styles><office:body>")
                .Replace("draw:name=\"Slide 2\"", "draw:name=\"Slide 2\" draw:style-name=\"dp1\"");
            using var writer = new StreamWriter(zip.CreateEntry("content.xml").Open());
            writer.Write(text);
        }
        var result = await Run(Libre, Folder.File("deck.odp"), ActionId.ToPdf);
        Assert.Single(Words(result.OutputPath!));
        Assert.Equal(["1 hidden slide was left out."], result.Notes);
    }

    [LibreOfficeFact]
    public async Task Odp_made_from_a_pdf_opens_and_looks_the_same()
    {
        var odp = await Run(Libre, TwoPagePdf(), ActionId.ToOdp);
        Assert.Contains("Slides are pictures now", Assert.Single(odp.Notes));
        var back = await LibreOffice().ToPicturesAsync(odp.OutputPath!, Folder.Path, new Progress<double>(), default);
        Assert.Equal(2, back.Files.Count);
        using var second = new MagickImage(back.Files[1]);
        Assert.Equal((3840u, 2160u), (second.Width, second.Height));
        var colour = second.GetPixels().GetPixel(500, 1000).ToColor()!;
        Assert.True(colour.R > colour.G * 3, colour.ToString());
    }

    [LibreOfficeFact]
    public async Task A_damaged_deck_gives_a_plain_error()
    {
        // LibreOffice would open the first as plain text and report success.
        foreach (var name in new[] { "bad.ppt", "bad.pptx", "bad.odp" })
        {
            File.WriteAllText(Folder.File(name), "nonsense");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Run(Libre, Folder.File(name), ActionId.ToPdf));
            Assert.StartsWith("This file is damaged or isn't really a ", error.Message);
        }
        Assert.Equal(3, Folder.Names().Length);
    }
}

public sealed class PresentationRouteTests : ConverterTestBase
{
    private sealed class NoEngine(bool isPowerPoint) : ISlideEngine
    {
        public bool IsPowerPoint => isPowerPoint;
        public Task<DeckOutput> ToPdfAsync(string input, string work, IProgress<double> progress, CancellationToken ct)
        {
            File.WriteAllText(Path.Combine(work, "x.pdf"), isPowerPoint ? "powerpoint" : "libreoffice");
            return Task.FromResult(new DeckOutput([Path.Combine(work, "x.pdf")], 0));
        }
        public Task<DeckOutput> ToPicturesAsync(string input, string work, IProgress<double> progress, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveAsAsync(string input, string output, CancellationToken ct) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("deck.pptx", "powerpoint")]
    [InlineData("deck.odp", "libreoffice")]
    public async Task Each_format_is_drawn_by_its_own_program(string name, string expected)
    {
        File.WriteAllBytes(Folder.File("p.png"), Image("#123456", 384, 216));
        if (name.EndsWith("odp")) PictureDeck.WriteOdp([Folder.File("p.png")], Folder.File(name)); else PictureDeck.WritePptx([Folder.File("p.png")], Folder.File(name));
        var result = await Run(Converter(new NoEngine(true), new NoEngine(false)), Folder.File(name), ActionId.ToPdf);
        Assert.Equal(expected, File.ReadAllText(result.OutputPath!));
    }

    [Fact]
    public async Task Pdf_to_pptx_needs_no_program_at_all()
    {
        var result = await Run(Converter(null, null), TwoPagePdf("Звіт 100%.pdf"), ActionId.ToPptx);
        Assert.Equal(Folder.File("Звіт 100%.pptx"), result.OutputPath);
        Assert.Equal(2, (await ImagesIn(result.OutputPath!)).Count);
    }

    [Fact]
    public async Task Without_any_program_the_message_says_what_is_needed()
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(Converter(null, null), RealDeck("deck.pptx", SmallPhoto), ActionId.ToPdf));
        Assert.Equal("This needs PowerPoint or LibreOffice, and neither is installed.", error.Message);
    }

    [Fact]
    public async Task Missing_fonts_are_named()
    {
        var result = await Run(Converter(new NoEngine(true), null), RealDeck("deck.pptx", SmallPhoto, font: "Nonexistent Sans"), ActionId.ToPdf);
        Assert.Equal(["This PC doesn't have these fonts, so text may look different: Nonexistent Sans."], result.Notes);
    }

    [Fact]
    public async Task A_slide_show_becomes_a_deck_without_being_redrawn()
    {
        var show = RealDeck("deck.pptx", BigPhoto);
        File.Move(show, Folder.File("show.ppsx"));
        var result = await Run(Converter(null, null), Folder.File("show.ppsx"), ActionId.ToPptx);
        Assert.Contains(await ImagesIn(result.OutputPath!), i => i.AsSpan().SequenceEqual(BigPhoto));
        Assert.Empty(result.Notes);
    }

    [Fact]
    public async Task Extracting_makes_a_folder_and_says_when_there_is_nothing()
    {
        var found = await Run(Converter(null, null), TwoPagePdf(), ActionId.ExtractImages);
        Assert.Equal(Folder.File("two_images"), found.OutputPath);
        Assert.Single(Directory.GetFiles(found.OutputPath!));

        var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        builder.AddPage(100, 100);
        File.WriteAllBytes(Folder.File("empty.pdf"), builder.Build());
        var none = await Run(Converter(null, null), Folder.File("empty.pdf"), ActionId.ExtractImages);
        Assert.True(none.Skipped);
        Assert.Equal(["There are no images in this file."], none.Notes);
        Assert.False(Path.Exists(Folder.File("empty_images")));
    }
}
