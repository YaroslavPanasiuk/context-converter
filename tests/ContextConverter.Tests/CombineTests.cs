using System.Diagnostics;
using System.IO.Compression;
using ContextConverter.Core;
using ContextConverter.Core.Images;
using ContextConverter.Core.Presentations;
using ContextConverter.Core.Video;
using ImageMagick;

namespace ContextConverter.Tests;

/// <summary>Explorer hands over files one at a time and in any order.</summary>
public sealed class CombineQueueTests
{
    private sealed class Recorder : IConverter
    {
        public List<IReadOnlyList<string>> Runs { get; } = [];
        public bool Handles(ActionId id) => id == ActionId.Combine;
        public Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct) => throw new NotSupportedException();
        public Task<ConversionResult> ConvertAllAsync(IReadOnlyList<string> inputs, ActionId id, IProgress<double> progress, CancellationToken ct)
        {
            Runs.Add(inputs);
            return Task.FromResult(new ConversionResult("x", []));
        }
    }

    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task Files_that_arrive_together_become_one_job()
    {
        var recorder = new Recorder();
        var arriving = true; // as when Explorer is still starting copies of the app
        var queue = new JobQueue([recorder], 2, settle: Settle, moreFilesComing: () => Volatile.Read(ref arriving));
        var seen = new List<Job>();
        queue.Observe(seen.Add);
        for (var i = 0; i < 12; i++) { queue.Add($"{i}.jpg", ActionId.Combine); await Task.Delay(20); }
        Volatile.Write(ref arriving, false);
        await queue.WhenIdleAsync();
        Assert.Equal(12, Assert.Single(recorder.Runs).Count);
        Assert.Equal(JobState.Done, Assert.Single(seen).State);

        queue.Add("later.jpg", ActionId.Combine); // a new selection
        await queue.WhenIdleAsync();
        Assert.Equal(["later.jpg"], recorder.Runs[1]);
    }

    [Fact]
    public async Task Waits_while_more_files_are_on_their_way()
    {
        var recorder = new Recorder();
        var coming = true;
        var queue = new JobQueue([recorder], 2, settle: TimeSpan.FromMilliseconds(50), moreFilesComing: () => Volatile.Read(ref coming));
        queue.Add("a.jpg", ActionId.Combine);
        await Task.Delay(400);
        queue.Add("b.jpg", ActionId.Combine);
        Volatile.Write(ref coming, false);
        await queue.WhenIdleAsync();
        Assert.Equal(["a.jpg", "b.jpg"], Assert.Single(recorder.Runs));
    }

    [Fact]
    public async Task Can_be_cancelled_while_collecting()
    {
        var recorder = new Recorder();
        var queue = new JobQueue([recorder], 2, settle: TimeSpan.FromMinutes(1));
        var job = queue.Add("a.jpg", ActionId.Combine);
        queue.CancelAll();
        await queue.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(JobState.Cancelled, job.State);
        Assert.Empty(recorder.Runs);
    }
}

[Collection("PowerPoint")] // there is only one PowerPoint, so its tests take turns
public sealed class CombineTests : VideoTestBase
{
    private const string H264 = "-c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac";

    private string Image(string name, uint width = 400, uint height = 300, MagickFormat? format = null, Orientation orientation = Orientation.Undefined)
    {
        // Red on top, blue below and one green corner, so any wrong turn or mirroring shows.
        using var image = new MagickImage(MagickColors.Blue, width, height);
        using var top = new MagickImage(MagickColors.Red, width, height / 2);
        image.Composite(top, 0, 0, CompositeOperator.Over);
        using var corner = new MagickImage(MagickColors.Lime, width / 4, height / 4); // tells left from right
        image.Composite(corner, 0, 0, CompositeOperator.Over);
        image.Format = format ?? MagickFormat.Jpeg;
        image.Orientation = orientation;
        if (orientation != Orientation.Undefined)
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)orientation);
            image.SetProfile(exif);
        }
        using (var stream = File.Create(Folder.File(name))) image.Write(stream);
        return Folder.File(name);
    }

    private static Task<ConversionResult> Combine(params string[] files) =>
        new MediaCombiner(new VideoConverter(Tools, () => false), Tools).ConvertAllAsync(files, ActionId.Combine, new Progress<double>(), default);

    private static byte[] Part(string deck, string part)
    {
        using var zip = ZipFile.OpenRead(deck);
        using var stream = zip.GetEntry(part)!.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static string Slide(string deck, int number) => System.Text.Encoding.UTF8.GetString(Part(deck, $"ppt/slides/slide{number}.xml"));

    [Fact]
    public async Task Each_file_gets_a_slide_in_name_order_with_its_original_bytes()
    {
        var (ten, two) = (Image("фото 10 & більше.jpg"), Image("фото 2.png", format: MagickFormat.Png));
        var clip = Clip("фото 3.mp4", $"{Picture} {Sound} {H264}");
        var result = await Combine(ten, clip, two);

        Assert.Equal(Folder.File("Presentation.pptx"), result.OutputPath);
        Assert.Empty(result.Notes);
        Assert.Equal(File.ReadAllBytes(two), Part(result.OutputPath!, "ppt/media/image1.png"));
        Assert.Equal(File.ReadAllBytes(clip), Part(result.OutputPath!, "ppt/media/media2.mp4"));
        Assert.Equal(File.ReadAllBytes(ten), Part(result.OutputPath!, "ppt/media/image3.jpg"));
        Assert.Contains("фото 10 &amp; більше.jpg", Slide(result.OutputPath!, 3));
        Assert.Equal(4, Folder.Names().Length);
    }

    [Fact]
    public async Task Formats_powerpoint_cannot_show_become_lossless_pngs()
    {
        var result = await Combine(Image("a.webp", format: MagickFormat.WebP), Image("b.tiff", format: MagickFormat.Tiff));
        foreach (var n in new[] { 1, 2 }) Assert.Equal(MagickFormat.Png, new MagickImageInfo(Part(result.OutputPath!, $"ppt/media/image{n}.png")).Format);
    }

    [Fact]
    public async Task Videos_are_converted_only_when_they_must_be()
    {
        var hevc = Clip("a.mkv", $"{Picture} {Sound} -c:v libx265 -x265-params log-level=error -c:a aac");
        var mov = Clip("b.mov", $"{Picture} {Sound} -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a pcm_s16le");
        var result = await Combine(hevc, mov);
        Assert.Equal(["1 video was converted to H.264, because PowerPoint can't be relied on to play it as it was."], result.Notes);
        foreach (var n in new[] { 1, 2 })
        {
            File.WriteAllBytes(Folder.File($"out{n}.mp4"), Part(result.OutputPath!, $"ppt/media/media{n}.mp4"));
            Assert.Equal("h264|aac", Probe(Folder.File($"out{n}.mp4"), "stream=codec_name").Replace(",", ""));
        }
        Assert.Equal(PacketHash(mov), PacketHash(Folder.File("out2.mp4"))); // the picture was copied, not re-encoded
    }

    private static string PacketHash(string path)
    {
        var start = new ProcessStartInfo(Tools.FFmpeg, $"-v error -i \"file:{path}\" -map 0:v -f framemd5 -") { RedirectStandardOutput = true, CreateNoWindow = true };
        using var process = Process.Start(start)!;
        return string.Join('|', process.StandardOutput.ReadToEnd().Split('\n').Where(l => !l.StartsWith('#')).Select(l => l.Split(',')[^1].Trim()));
    }

    [Fact]
    public async Task Only_files_that_leave_space_get_a_background()
    {
        var result = await Combine(Image("a wide.jpg", 1600, 900), Image("b tall.jpg", 300, 400), Clip("c.mp4", $"{Picture} {H264}"));
        Assert.DoesNotContain("<p:bg>", Slide(result.OutputPath!, 1));
        Assert.Contains("<p:bg>", Slide(result.OutputPath!, 2));
        Assert.Contains("<p:bg>", Slide(result.OutputPath!, 3));
        var info = new MagickImageInfo(Part(result.OutputPath!, "ppt/media/backdrop2.jpg"));
        Assert.Equal((1920u, 1080u), (info.Width, info.Height));
    }

    [Fact]
    public async Task Damaged_and_unsuitable_files_are_left_out_and_named()
    {
        File.WriteAllText(Folder.File("bad.jpg"), "x");
        File.WriteAllText(Folder.File("bad.mp4"), "x");
        File.WriteAllText(Folder.File("notes.txt"), "x");
        var result = await Combine(Image("good.jpg"), Folder.File("bad.jpg"), Folder.File("bad.mp4"), Folder.File("notes.txt"));
        Assert.Equal(["3 files couldn't be used and were left out: bad.jpg, bad.mp4, notes.txt."], result.Notes);

        var error = await Assert.ThrowsAsync<ConversionException>(() => Combine(Folder.File("bad.jpg")));
        Assert.Equal("None of these files could be used.", error.Message);
        Assert.Equal(5, Folder.Names().Length);
    }

    [PowerPointFact]
    public async Task PowerPoint_shows_everything_upright_and_whole()
    {
        // Filmed like a phone held upright: the top half is red once it is turned.
        var upright = Clip("up.mp4", $"-f lavfi -i color=red:s=240x160:r=25:d=1 -f lavfi -i color=blue:s=240x160:r=25:d=1 -filter_complex vstack,transpose=2 {H264}");
        Clip("z-phone.mp4", $"-display_rotation -90 -i \"file:{upright}\" -c copy");
        var deck = await Combine([.. new[] { 1, 2, 3, 4, 5, 6, 7, 8 }.Select(o => Image($"o{o}.jpg", orientation: (Orientation)o)), Folder.File("z-phone.mp4")]);
        var drawn = await new PowerPointEngine().ToPicturesAsync(deck.OutputPath!, Folder.Path, new Progress<double>(), default);
        Assert.Equal(9, drawn.Files.Count);
        for (var i = 0; i < 9; i++)
        {
            // It should look like what "Fit to 16:9 (blurred)" makes of the same picture.
            var source = Folder.File(i < 8 ? $"o{i + 1}.jpg" : "phone.png");
            if (i == 8)
            {
                using var phone = new MagickImage(MagickColors.Blue, 240, 320);
                using var top = new MagickImage(MagickColors.Red, 240, 160);
                phone.Composite(top, 0, 0, CompositeOperator.Over);
                phone.Write(source, MagickFormat.Png);
            }
            var fitted = await new WidescreenFitter().ConvertAsync(source, ActionId.Fit1080, new Progress<double>(), default);
            using var expected = new MagickImage(fitted.OutputPath!);
            expected.Resize(384, 216);
            using var slide = new MagickImage(drawn.Files[i]);
            Assert.Equal((3840u, 2160u), (slide.Width, slide.Height));
            slide.Resize(384, 216);
            var difference = expected.Compare(slide, ErrorMetric.MeanAbsolute);
            Assert.True(difference < 0.01, $"slide {i + 1} differs by {difference:0.000}");
        }
    }
}
