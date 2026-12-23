using System.IO.Compression;
using System.Text;
using ContextConverter.Core;
using ContextConverter.Core.Presentations;
using ImageMagick;
using OpenMcdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace ContextConverter.Tests;

public abstract class DeckTestBase : IDisposable
{
    protected TempFolder Folder { get; } = new();
    public void Dispose() => Folder.Dispose();

    protected static byte[] Image(string colour, uint width = 40, uint height = 30, MagickFormat format = MagickFormat.Png)
    {
        using var image = new MagickImage(new MagickColor(colour), width, height);
        return image.ToByteArray(format);
    }

    protected string Zip(string name, params (string Path, object Content)[] entries)
    {
        using var zip = ZipFile.Open(Folder.File(name), ZipArchiveMode.Create);
        foreach (var (path, content) in entries)
        {
            using var stream = zip.CreateEntry(path).Open();
            stream.Write(content as byte[] ?? Encoding.UTF8.GetBytes((string)content));
        }
        return Folder.File(name);
    }

    /// <summary>One page of text, then one page of text with a large photo.</summary>
    protected string TwoPagePdf(string name = "two.pdf")
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(960, 540).AddText("First words", 24, new PdfPoint(50, 400), font);
        var second = builder.AddPage(960, 540);
        second.AddPng(Image("#c02020", 400, 300), new PdfRectangle(0, 0, 720, 540));
        second.AddText("Second words", 24, new PdfPoint(740, 400), font);
        File.WriteAllBytes(Folder.File(name), builder.Build());
        return Folder.File(name);
    }
}

public sealed class PdfPagesTests : DeckTestBase
{
    [Fact]
    public async Task Pages_are_drawn_3840_pixels_on_the_long_side()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(960, 540);
        builder.AddPage(540, 960);
        File.WriteAllBytes(Folder.File("mixed.pdf"), builder.Build());
        var pictures = await PdfPages.RenderAsync(Folder.File("mixed.pdf"), Folder.Path, new Progress<double>(), default);
        Assert.Equal([(3840u, 2160u), (2160u, 3840u)], pictures.Select(p => new MagickImageInfo(p)).Select(i => (i.Width, i.Height)));
        Assert.All(pictures, p => Assert.Equal(MagickFormat.Png, new MagickImageInfo(p).Format));
    }

    [Fact]
    public async Task Rotated_pages_come_out_upright_and_whole()
    {
        // A tall page with its top painted red, marked to be shown turned clockwise: the red belongs on the right.
        const string paint = "1 0 0 rg 0 300 200 100 re f";
        File.WriteAllText(Folder.File("turned.pdf"), $"%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n" +
            $"3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 400]/Rotate 90/Contents 4 0 R>>endobj\n4 0 obj<</Length {paint.Length}>>stream\n{paint}\nendstream endobj\ntrailer<</Root 1 0 R>>\n%%EOF");
        var picture = Assert.Single(await PdfPages.RenderAsync(Folder.File("turned.pdf"), Folder.Path, new Progress<double>(), default));
        using var page = new MagickImage(picture);
        Assert.Equal((3840u, 1920u), (page.Width, page.Height));
        Assert.True(page.GetPixels().GetPixel(3700, 960).ToColor()!.G == 0);
        Assert.True(page.GetPixels().GetPixel(100, 960).ToColor()!.G > 0);
    }

    [Fact]
    public async Task Photo_pages_get_the_better_picture_and_keep_their_text()
    {
        var input = TwoPagePdf();
        var asked = new List<int>();
        await PdfPages.CoverPhotoPagesAsync(input, Folder.File("out.pdf"), (page, _) =>
        {
            asked.Add(page);
            File.WriteAllBytes(Folder.File("better.png"), Image("#20a040", 384, 216));
            return Task.FromResult(Folder.File("better.png"));
        }, new Progress<double>(), default);

        Assert.Equal([2], asked);
        using (var document = PdfDocument.Open(Folder.File("out.pdf")))
        {
            Assert.Equal(2, document.NumberOfPages);
            Assert.Contains("First", document.GetPage(1).Text);
            Assert.Contains("Second", document.GetPage(2).Text);
        }
        var drawn = await PdfPages.RenderAsync(Folder.File("out.pdf"), Folder.Path, new Progress<double>(), default);
        using var page2 = new MagickImage(drawn[1]);
        foreach (var (x, y) in new[] { (20, 20), (1900, 1000), (3800, 2100) })
        {
            var colour = page2.GetPixels().GetPixel(x, y).ToColor()!;
            Assert.True(colour.G > colour.R * 2, $"{x},{y} is {colour}"); // the picture covers the whole page
        }
    }

    [Fact]
    public async Task A_small_logo_does_not_make_a_photo_page()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(960, 540).AddPng(Image("#c02020"), new PdfRectangle(10, 10, 110, 60));
        File.WriteAllBytes(Folder.File("logo.pdf"), builder.Build());
        await PdfPages.CoverPhotoPagesAsync(Folder.File("logo.pdf"), Folder.File("out.pdf"),
            (_, _) => throw new InvalidOperationException("must not ask"), new Progress<double>(), default);
        Assert.Equal(File.ReadAllBytes(Folder.File("logo.pdf")), File.ReadAllBytes(Folder.File("out.pdf")));
    }

    [Fact]
    public async Task A_fake_pdf_gives_a_plain_error()
    {
        File.WriteAllText(Folder.File("fake.pdf"), "not a pdf");
        var error = await Assert.ThrowsAsync<ConversionException>(() => PdfPages.RenderAsync(Folder.File("fake.pdf"), Folder.Path, new Progress<double>(), default));
        Assert.Equal("This file is damaged or isn't really a PDF.", error.Message);
    }
}

public sealed class PictureDeckTests : DeckTestBase
{
    [Theory]
    [InlineData(".pptx")]
    [InlineData(".odp")]
    public async Task A_picture_deck_keeps_every_picture_unchanged_and_in_order(string extension)
    {
        byte[][] pictures = [Image("#ff0000", 384, 216), Image("#00ff00", 384, 216), Image("#0000ff", 216, 384)];
        var paths = pictures.Select((p, i) => { File.WriteAllBytes(Folder.File($"in{i}.png"), p); return Folder.File($"in{i}.png"); }).ToList();
        var deck = Folder.File("deck" + extension);
        if (extension == ".odp") PictureDeck.WriteOdp(paths, deck); else PictureDeck.WritePptx(paths, deck);

        Directory.CreateDirectory(Folder.File("found"));
        var result = await DeckImages.ExtractAsync(deck, Folder.File("found"), default);
        Assert.Equal(3, result.Count);
        Assert.Equal(["slide01_1.png", "slide02_1.png", "slide03_1.png"], Directory.GetFiles(Folder.File("found")).Select(Path.GetFileName).Order());
        for (var i = 0; i < 3; i++) Assert.Equal(pictures[i], File.ReadAllBytes(Folder.File($@"found\slide0{i + 1}_1.png")));
    }
}

public sealed class DeckImagesTests : DeckTestBase
{
    private const string R = "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    private static string Rels(params (string Id, string Type, string Target)[] items) => "<Relationships>" + string.Concat(items.Select(i =>
        $"<Relationship Id=\"{i.Id}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/{i.Type}\" Target=\"{i.Target}\"/>")) + "</Relationships>";

    private async Task<(ExtractedImages Result, string[] Names)> Extract(string input)
    {
        var target = Directory.CreateDirectory(Folder.File("found")).FullName;
        var result = await DeckImages.ExtractAsync(input, target, default);
        return (result, Directory.GetFiles(target).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task Pptx_images_are_named_by_slide_order_and_saved_once()
    {
        byte[] red = Image("#ff0000", format: MagickFormat.Jpeg), green = Image("#00ff00"), logo = Image("#0000ff");
        var deck = Zip("deck.pptx",
            ("ppt/presentation.xml", $"<p:presentation xmlns:p=\"p\" {R}><p:sldIdLst><p:sldId r:id=\"r2\"/><p:sldId r:id=\"r1\"/></p:sldIdLst></p:presentation>"),
            ("ppt/_rels/presentation.xml.rels", Rels(("r1", "slide", "slides/slide1.xml"), ("r2", "slide", "/ppt/slides/slide2.xml"))),
            // slide2 is shown first and uses green, then red.
            ("ppt/slides/slide2.xml", $"<p:sld xmlns:p=\"p\" xmlns:a=\"a\" {R}><a:blip r:embed=\"b\"/><a:blip r:embed=\"a\"/></p:sld>"),
            ("ppt/slides/_rels/slide2.xml.rels", Rels(("a", "image", "../media/red.jpeg"), ("b", "image", "../media/green.png"), ("l", "slideLayout", "../slideLayouts/slideLayout1.xml"))),
            ("ppt/slides/slide1.xml", $"<p:sld xmlns:p=\"p\" xmlns:a=\"a\" {R}><a:blip r:embed=\"a\"/></p:sld>"),
            ("ppt/slides/_rels/slide1.xml.rels", Rels(("a", "image", "../media/red.jpeg"), ("x", "image", "https://example.com/linked.png"))),
            ("ppt/slideLayouts/slideLayout1.xml", "<x/>"),
            ("ppt/slideLayouts/_rels/slideLayout1.xml.rels", Rels(("m", "slideMaster", "../slideMasters/slideMaster1.xml"))),
            ("ppt/slideMasters/slideMaster1.xml", "<x/>"),
            ("ppt/slideMasters/_rels/slideMaster1.xml.rels", Rels(("i", "image", "../media/logo.png"), ("l", "slideLayout", "../slideLayouts/slideLayout1.xml"))),
            ("ppt/media/red.jpeg", red), ("ppt/media/green.png", green), ("ppt/media/logo.png", logo));

        var (result, names) = await Extract(deck);

        Assert.Equal(3, result.Count);
        Assert.Equal(["layout_1.png", "slide01_1.png", "slide01_2.jpeg"], names);
        Assert.Equal(red, File.ReadAllBytes(Folder.File(@"found\slide01_2.jpeg")));
    }

    [Fact]
    public async Task Pdf_photos_keep_their_original_bytes()
    {
        var photo = Image("#306090", 60, 40, MagickFormat.Jpeg);
        var builder = new PdfDocumentBuilder();
        builder.AddPage(300, 200);
        var page = builder.AddPage(300, 200);
        page.AddJpeg(photo, new PdfRectangle(0, 0, 60, 40));
        page.AddPng(Image("#ffcc00", 20, 10), new PdfRectangle(100, 0, 120, 10));
        File.WriteAllBytes(Folder.File("a.pdf"), builder.Build());

        var (result, names) = await Extract(Folder.File("a.pdf"));

        Assert.Equal(2, result.Count);
        Assert.Equal(["page02_1.jpg", "page02_2.png"], names);
        Assert.Equal(photo, File.ReadAllBytes(Folder.File(@"found\page02_1.jpg")));
        var info = new MagickImageInfo(Folder.File(@"found\page02_2.png"));
        Assert.Equal((20u, 10u), (info.Width, info.Height));
    }

    /// <summary>A minimal old-format file: a header stream and a stream of image records.</summary>
    private string OldDeck(string name, uint headerToken, params (ushort Instance, ushort Type, byte[] Body)[] records)
    {
        using (var root = RootStorage.Create(Folder.File(name)))
        {
            using (var user = root.CreateStream("Current User"))
                user.Write([0, 0, 0xF6, 0x0F, 20, 0, 0, 0, 20, 0, 0, 0, .. BitConverter.GetBytes(headerToken), 0, 0, 0, 0]);
            using var pictures = root.CreateStream("Pictures");
            foreach (var (instance, type, body) in records)
                pictures.Write([.. BitConverter.GetBytes((ushort)(instance << 4)), .. BitConverter.GetBytes(type), .. BitConverter.GetBytes(body.Length), .. body]);
        }
        return Folder.File(name);
    }

    [Fact]
    public async Task Ppt_images_are_read_straight_from_the_file()
    {
        byte[] jpeg = Image("#884422", format: MagickFormat.Jpeg), png = Image("#224488");
        var emf = Encoding.ASCII.GetBytes("pretend metafile");
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true)) z.Write(emf);
        var deck = OldDeck("old.ppt", 0xE391C05F,
            (0x46A, 0xF01D, [.. new byte[17], .. jpeg]),
            (0x6E1, 0xF01E, [.. new byte[33], .. png]), // two identifiers instead of one
            (0x3D4, 0xF01A, [.. new byte[16], .. new byte[34], .. packed.ToArray()]),
            (0x46A, 0xF01D, [.. new byte[17], .. jpeg]));

        var (result, names) = await Extract(deck);

        Assert.Equal(3, result.Count);
        Assert.Equal(["image_01.jpg", "image_02.png", "image_03.emf"], names);
        Assert.Equal(jpeg, File.ReadAllBytes(Folder.File(@"found\image_01.jpg")));
        Assert.Equal(png, File.ReadAllBytes(Folder.File(@"found\image_02.png")));
        Assert.Equal(emf, File.ReadAllBytes(Folder.File(@"found\image_03.emf")));
    }

    [Fact]
    public async Task Password_protected_decks_say_so()
    {
        var old = OldDeck("old.ppt", 0xF3D1C4DF);
        using (var root = RootStorage.Create(Folder.File("new.pptx"))) root.CreateStream("EncryptedPackage").Dispose();
        foreach (var deck in new[] { old, Folder.File("new.pptx") })
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => DeckImages.ExtractAsync(deck, Folder.Path, default));
            Assert.Equal("This presentation is protected with a password.", error.Message);
        }
    }

    [Fact]
    public async Task Damaged_decks_give_a_plain_error()
    {
        foreach (var name in new[] { "a.pptx", "a.odp", "a.ppt", "a.pdf" })
        {
            File.WriteAllText(Folder.File(name), "nonsense");
            var error = await Assert.ThrowsAsync<ConversionException>(() => DeckImages.ExtractAsync(Folder.File(name), Folder.Path, default));
            Assert.StartsWith("This file is damaged or isn't really a ", error.Message);
        }
    }
}
