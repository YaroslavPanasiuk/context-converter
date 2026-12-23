using ContextConverter.Core;
using ContextConverter.Core.Video;

namespace ContextConverter.Tests;

public class VideoCommandTests
{
    private static readonly MediaInfo Plain = new(TimeSpan.FromSeconds(10), 1920, 1080, "yuv420p", null, false, 1, [new("aac", 2)], []);

    private static string Build(MediaInfo info, ActionId action, string encoder) =>
        string.Join(' ', VideoCommand.Build(info, action, encoder, @"C:\in.mov", @"C:\out"));

    [Theory]
    [InlineData(ActionId.ToH264, "libx264", "-c:v libx264 -preset medium -crf 18", "-f mp4")]
    [InlineData(ActionId.ToH265, "libx265", "-c:v libx265 -preset medium -crf 20", "-tag:v hvc1")]
    [InlineData(ActionId.ToAv1, "libsvtav1", "-c:v libsvtav1 -preset 6 -crf 28", "-f mp4")]
    [InlineData(ActionId.ToVp9, "libvpx-vp9", "-c:v libvpx-vp9 -crf 30 -b:v 0", "-f webm")]
    public void Uses_the_quality_from_the_design(ActionId action, string encoder, string quality, string container)
    {
        Assert.Equal(encoder, VideoCommand.SoftwareEncoder(action));
        var command = Build(Plain, action, encoder);
        Assert.Contains(quality, command);
        Assert.Contains(container, command);
        Assert.Contains(@"-i file:C:\in.mov", command);
        Assert.EndsWith(@"file:C:\out", command);
    }

    [Fact]
    public void Audio_is_copied_only_when_the_container_wants_that_codec()
    {
        var info = Plain with { Audio = [new("aac", 2), new("pcm_s16le", 2), new("ac3", 6), new("opus", 2)] };
        var mp4 = Build(info, ActionId.ToH264, "libx264");
        Assert.Contains("-c:a:0 copy", mp4);
        Assert.Contains("-c:a:1 aac -b:a:1 192k", mp4);
        Assert.Contains("-c:a:2 aac -b:a:2 384k", mp4);
        Assert.Contains("-c:a:3 aac -b:a:3 192k", mp4);
        var webm = Build(info, ActionId.ToVp9, "libvpx-vp9");
        Assert.Contains("-c:a:0 libopus -b:a:0 160k", webm);
        Assert.Contains("-c:a:2 libopus -b:a:2 320k", webm);
        Assert.Contains("-c:a:3 copy", webm);
    }

    [Fact]
    public void Only_text_subtitles_are_kept()
    {
        var info = Plain with { Subtitles = ["hdmv_pgs_subtitle", "subrip"] };
        var mp4 = Build(info, ActionId.ToH264, "libx264");
        Assert.DoesNotContain("0:s:0", mp4);
        Assert.Contains("-map 0:s:1", mp4);
        Assert.Contains("-c:s mov_text", mp4);
        Assert.Contains("-c:s webvtt", Build(info, ActionId.ToVp9, "libvpx-vp9"));
    }

    [Theory]
    [InlineData(ActionId.ToH264, "libx264", "format=yuv420p")]
    [InlineData(ActionId.ToH265, "libx265", "format=yuv420p10le")]
    [InlineData(ActionId.ToAv1, "libsvtav1", "format=yuv420p10le")]
    [InlineData(ActionId.ToVp9, "libvpx-vp9", "format=yuv420p10le")]
    [InlineData(ActionId.ToH265, "hevc_qsv", "format=p010le")]
    [InlineData(ActionId.ToH264, "h264_nvenc", "format=nv12")]
    public void Ten_bit_is_kept_except_in_h264(ActionId action, string encoder, string format) =>
        Assert.Matches(format + "( |$)", Build(Plain with { PixelFormat = "yuv420p10le" }, action, encoder));

    [Fact]
    public void Hdr_is_converted_only_for_h264()
    {
        var hdr = Plain with { PixelFormat = "yuv420p10le", HdrTransfer = "smpte2084" };
        Assert.Contains("tonemap", Build(hdr, ActionId.ToH264, "libx264"));
        Assert.DoesNotContain("tonemap", Build(hdr, ActionId.ToH265, "libx265"));
        Assert.DoesNotContain("tonemap", Build(Plain, ActionId.ToH264, "libx264"));
    }

    [Fact]
    public void Interlaced_and_odd_sized_video_is_fixed_up()
    {
        Assert.Contains("bwdif", Build(Plain with { IsInterlaced = true }, ActionId.ToH264, "libx264"));
        Assert.Contains("crop=trunc(iw/2)*2:trunc(ih/2)*2", Build(Plain with { Width = 853, Height = 481 }, ActionId.ToH264, "libx264"));
        var plain = Build(Plain, ActionId.ToH264, "libx264");
        Assert.DoesNotContain("bwdif", plain);
        Assert.DoesNotContain("crop", plain);
    }

    [Theory]
    [InlineData("yuv420p", false)]
    [InlineData("nv12", false)]
    [InlineData("yuv410p", false)]
    [InlineData("yuv420p10le", true)]
    [InlineData("yuv422p12le", true)]
    [InlineData("p010le", true)]
    [InlineData("gray10le", true)]
    public void Recognises_high_bit_depth(string format, bool expected) =>
        Assert.Equal(expected, (Plain with { PixelFormat = format }).IsHighBitDepth);
}
