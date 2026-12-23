using System.Diagnostics;
using ContextConverter.Core;
using ContextConverter.Core.Video;

namespace ContextConverter.Tests;

public sealed class VideoCodecTests : VideoTestBase
{
    [Theory]
    [InlineData(ActionId.ToH264, "Кліп & 100% (H.264).mp4", "h264|aac")]
    [InlineData(ActionId.ToH265, "Кліп & 100% (H.265).mp4", "hevc|aac")]
    [InlineData(ActionId.ToAv1, "Кліп & 100% (AV1).mp4", "av1|aac")]
    [InlineData(ActionId.ToVp9, "Кліп & 100% (VP9).webm", "vp9|opus")]
    public async Task Converts_to_each_codec(ActionId action, string name, string codecs)
    {
        var input = Clip("Кліп & 100%.mov", $"{Picture} {Sound} -c:v mpeg4 -c:a pcm_s16le");
        var before = File.ReadAllBytes(input);
        var result = await Convert(input, action);
        Assert.Equal(Folder.File(name), result.OutputPath);
        Assert.Equal(codecs, Probe(result.OutputPath!, "stream=codec_name"));
        Assert.Equal("320,240,25/1", Probe(result.OutputPath!, "stream=width,height,r_frame_rate").Split('|')[0]);
        Assert.InRange(double.Parse(Probe(result.OutputPath!, "format=duration"), System.Globalization.CultureInfo.InvariantCulture), 0.95, 1.1);
        Assert.Empty(result.Notes);
        Assert.Equal(before, File.ReadAllBytes(input));
        Assert.Equal(2, Folder.Names().Length);
    }
}

public sealed class VideoContentTests : VideoTestBase
{
    [Fact]
    public async Task A_sideways_phone_video_stays_upright()
    {
        Clip("flat.mp4", $"{Picture} -c:v libx264");
        var input = Clip("phone.mp4", $"-display_rotation 90 -i \"file:{Folder.File("flat.mp4")}\" -c copy");
        var result = await Convert(input, ActionId.ToH265);
        Assert.Equal("240,320", Probe(result.OutputPath!, "stream=width,height"));
    }

    [Theory]
    [InlineData("smpte2084")]
    [InlineData("arib-std-b67")]
    public async Task Hdr_survives_in_h265_and_becomes_normal_in_h264(string transfer)
    {
        var input = Clip("hdr.mp4", $"{Picture} -vf format=yuv420p10le,setparams=color_primaries=bt2020:color_trc={transfer}:colorspace=bt2020nc:range=tv -c:v libx265 -x265-params log-level=error -tag:v hvc1");
        var h265 = await Convert(input, ActionId.ToH265);
        Assert.Equal($"yuv420p10le,bt2020nc,{transfer},bt2020", Probe(h265.OutputPath!, "stream=pix_fmt,color_space,color_transfer,color_primaries"));
        Assert.Empty(h265.Notes);

        var h264 = await Convert(input, ActionId.ToH264);
        Assert.Equal("yuv420p,bt709,bt709,bt709", Probe(h264.OutputPath!, "stream=pix_fmt,color_space,color_transfer,color_primaries"));
        Assert.Equal(["HDR colours were converted to normal ones, because few players handle HDR in H.264."], h264.Notes);
    }

    [Fact]
    public async Task Odd_sizes_and_missing_sound_are_fine()
    {
        var result = await Convert(Clip("odd.mkv", "-f lavfi -i testsrc2=s=321x241:r=25:d=1 -c:v ffv1 -pix_fmt yuv444p"), ActionId.ToH264);
        Assert.Equal("h264,320,240", Probe(result.OutputPath!, "stream=codec_name,width,height"));
    }

    [Theory]
    [InlineData(ActionId.ToVp9, "opus")]
    [InlineData(ActionId.ToH264, "aac")]
    public async Task Surround_sound_keeps_its_channels(ActionId action, string codec)
    {
        var input = Clip("surround.mkv", $"{Picture} -f lavfi -i anullsrc=cl=5.1(side):d=1 -c:v mpeg4 -c:a ac3 -shortest");
        var result = await Convert(input, action);
        Assert.Contains($"{codec},6", Probe(result.OutputPath!, "stream=codec_name,channels"));
    }

    [Theory]
    [InlineData(ActionId.ToH264, "mov_text")]
    [InlineData(ActionId.ToVp9, "webvtt")]
    public async Task Text_subtitles_are_kept(ActionId action, string codec)
    {
        File.WriteAllText(Folder.File("s.srt"), "1\n00:00:00,000 --> 00:00:00,900\nПривіт\n");
        var result = await Convert(Clip("subs.mkv", $"{Picture} -i s.srt -c:v mpeg4 -c:s srt"), action);
        Assert.Contains(codec, Probe(result.OutputPath!, "stream=codec_name"));
        Assert.Empty(result.Notes);
    }

    [Fact]
    public async Task Interlaced_video_comes_out_progressive_at_the_same_rate()
    {
        var input = Clip("tv.ts", "-f lavfi -i testsrc2=s=320x240:r=50:d=1 -vf interlace -c:v mpeg2video -flags +ilme+ildct -b:v 4M");
        var result = await Convert(input, ActionId.ToH264);
        Assert.Equal("progressive,25/1", Probe(result.OutputPath!, "stream=field_order,r_frame_rate"));
    }
}

public sealed class VideoFailureTests : VideoTestBase
{
    [Fact]
    public async Task A_fake_video_gives_a_plain_error()
    {
        File.WriteAllText(Folder.File("fake.mp4"), "this is not a video");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(Folder.File("fake.mp4"), ActionId.ToH264));
        Assert.Equal("This file is damaged or isn't really a video.", error.Message);
        Assert.Equal(["fake.mp4"], Folder.Names());
    }

    [Fact]
    public async Task A_file_with_only_sound_says_so()
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(Clip("song.mp4", $"{Sound} -c:a aac"), ActionId.ToH264));
        Assert.Equal("This file has no video in it.", error.Message);
    }

    [Fact]
    public async Task A_cut_off_file_is_converted_with_a_warning()
    {
        var whole = Clip("whole.mp4", "-f lavfi -i testsrc2=s=320x240:r=25:d=20 -c:v libx264 -preset ultrafast -movflags +faststart");
        var bytes = File.ReadAllBytes(whole);
        File.WriteAllBytes(Folder.File("cut.mp4"), bytes[..(bytes.Length / 2)]);
        var result = await Convert(Folder.File("cut.mp4"), ActionId.ToH264);
        Assert.Equal(["The result is shorter than the original, which may be damaged."], result.Notes);
    }

    [Fact]
    public async Task Cancelling_stops_ffmpeg_and_leaves_nothing()
    {
        var input = Clip("long.mp4", "-f lavfi -i testsrc2=s=1280x720:r=25:d=30 -c:v libx264 -preset ultrafast");
        using var cts = new CancellationTokenSource();
        var running = new TaskCompletionSource();
        var job = new VideoConverter(Tools, () => false).ConvertAsync(input, ActionId.ToAv1, new Callback(_ => running.TrySetResult()), cts.Token);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(20));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(["long.mp4"], Folder.Names());
    }

    [Fact]
    public async Task A_graphics_card_that_fails_falls_back_to_the_cpu()
    {
        var input = Clip("a.mp4", $"{Picture} -c:v mpeg4");
        var log = new List<string>();
        var converter = new VideoConverter(Tools, () => true, log.Add, (_, _) => Task.FromResult<string?>("h264_does_not_exist"));
        var result = await converter.ConvertAsync(input, ActionId.ToH264, new Progress<double>(), default);
        Assert.Equal("h264", Probe(result.OutputPath!, "stream=codec_name"));
        Assert.Contains("h264_does_not_exist", Assert.Single(log));
    }

    [Fact]
    public async Task Missing_ffmpeg_says_to_reinstall()
    {
        var input = Clip("a.mp4", $"{Picture} -c:v mpeg4");
        var error = await Assert.ThrowsAsync<ConversionException>(() => new VideoConverter(new FFmpegTools(Folder.Path), () => false)
            .ConvertAsync(input, ActionId.ToH264, new Progress<double>(), default));
        Assert.Equal("The video tools are missing. Please reinstall Context Converter.", error.Message);
    }

    private sealed class Callback(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
