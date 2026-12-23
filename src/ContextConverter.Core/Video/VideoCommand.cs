namespace ContextConverter.Core.Video;

/// <summary>Decides FFmpeg's arguments. Nothing here touches files, so every rule can be tested directly.</summary>
public static class VideoCommand
{
    private static readonly HashSet<string> TextSubtitles = ["subrip", "srt", "ass", "ssa", "webvtt", "mov_text", "text"];

    public static string SoftwareEncoder(ActionId action) => action switch
    {
        ActionId.ToH264 => "libx264",
        ActionId.ToH265 => "libx265",
        ActionId.ToAv1 => "libsvtav1",
        ActionId.ToVp9 => "libvpx-vp9",
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>Graphics card encoders to try, best first. VP9 has none good enough.</summary>
    public static IReadOnlyList<string> HardwareEncoders(ActionId action) => action switch
    {
        ActionId.ToH264 => ["h264_nvenc", "h264_qsv", "h264_amf"],
        ActionId.ToH265 => ["hevc_nvenc", "hevc_qsv", "hevc_amf"],
        ActionId.ToAv1 => ["av1_nvenc", "av1_qsv"],
        _ => [],
    };

    public static IReadOnlyList<string> Quality(string encoder) => encoder switch
    {
        "libx264" => ["-preset", "medium", "-crf", "18"],
        "libx265" => ["-preset", "medium", "-crf", "20", "-x265-params", "log-level=error"],
        "libsvtav1" => ["-preset", "6", "-crf", "28"],
        "libvpx-vp9" => ["-crf", "30", "-b:v", "0", "-row-mt", "1", "-tile-columns", "2", "-cpu-used", "2"],
        "h264_nvenc" => ["-preset", "p6", "-tune", "hq", "-rc", "vbr", "-cq", "19", "-b:v", "0", "-spatial-aq", "1"],
        "hevc_nvenc" => ["-preset", "p6", "-tune", "hq", "-rc", "vbr", "-cq", "21", "-b:v", "0", "-spatial-aq", "1"],
        "av1_nvenc" => ["-preset", "p6", "-tune", "hq", "-rc", "vbr", "-cq", "28", "-b:v", "0"],
        "h264_qsv" => ["-preset", "slower", "-global_quality", "17"],
        "hevc_qsv" => ["-preset", "slower", "-global_quality", "19"],
        "av1_qsv" => ["-preset", "slower", "-global_quality", "28"],
        "h264_amf" => ["-quality", "quality", "-rc", "cqp", "-qp_i", "19", "-qp_p", "21", "-qp_b", "23"],
        "hevc_amf" => ["-quality", "quality", "-rc", "cqp", "-qp_i", "21", "-qp_p", "23"],
        _ => [],
    };

    public static bool IsText(string subtitleCodec) => TextSubtitles.Contains(subtitleCodec);

    public static IReadOnlyList<string> Build(MediaInfo info, ActionId action, string encoder, string input, string output)
    {
        var webm = action == ActionId.ToVp9;
        // "file:" keeps FFmpeg from reading anything else into the name.
        List<string> args = ["-hide_banner", "-nostdin", "-y", "-v", "error", "-nostats", "-progress", "pipe:1", "-i", "file:" + input];

        args.AddRange(["-map", "0:V:0", "-map_metadata", "0", "-dn"]); // V leaves out cover art
        args.AddRange(["-vf", string.Join(',', Filters(info, action, encoder)), "-c:v", encoder, .. Quality(encoder)]);
        if (action == ActionId.ToH265) args.AddRange(["-tag:v", "hvc1"]); // Apple players need this tag

        for (var i = 0; i < info.Audio.Count; i++) args.AddRange(["-map", $"0:a:{i}", .. Audio(info.Audio[i], i, webm)]);

        for (var i = 0; i < info.Subtitles.Count; i++)
            if (IsText(info.Subtitles[i])) args.AddRange(["-map", $"0:s:{i}"]);
        args.AddRange(["-c:s", webm ? "webvtt" : "mov_text"]);

        args.AddRange(webm ? ["-f", "webm"] : ["-movflags", "+faststart", "-f", "mp4"]);
        args.Add("file:" + output);
        return args;
    }

    /// <summary>Copies the picture unchanged into an MP4, without its "turn me" mark, which PowerPoint ignores.</summary>
    public static IReadOnlyList<string> Repackage(MediaInfo info, string input, string output) =>
        ["-hide_banner", "-nostdin", "-y", "-v", "error", "-display_rotation", "0", "-i", "file:" + input,
            "-map", "0:V:0", "-c:v", "copy", .. info.Audio.SelectMany((a, i) => (string[])["-map", $"0:a:{i}", .. Audio(a, i, webm: false)]),
            "-dn", "-movflags", "+faststart", "-f", "mp4", "file:" + output];

    private static IEnumerable<string> Filters(MediaInfo info, ActionId action, string encoder)
    {
        if (info.IsInterlaced) yield return "bwdif=mode=send_frame";
        // These codecs store colour for 2x2 blocks, so sizes must be even.
        if (info.Width % 2 != 0 || info.Height % 2 != 0) yield return "crop=trunc(iw/2)*2:trunc(ih/2)*2";

        var hardware = !encoder.StartsWith("lib", StringComparison.Ordinal);
        if (action == ActionId.ToH264)
        {
            if (info.HdrTransfer is { } transfer)
            {
                yield return $"zscale=tin={transfer}:pin=bt2020:min=bt2020nc:t=linear:npl=100";
                yield return "format=gbrpf32le";
                yield return "zscale=p=bt709";
                yield return "tonemap=tonemap=hable:desat=0";
                yield return "zscale=t=bt709:m=bt709:p=bt709:r=tv";
            }
            yield return hardware ? "format=nv12" : "format=yuv420p";
        }
        else if (info.IsHighBitDepth) yield return hardware ? "format=p010le" : "format=yuv420p10le";
        else yield return hardware ? "format=nv12" : "format=yuv420p";
    }

    private static IEnumerable<string> Audio(AudioTrack track, int index, bool webm)
    {
        if (track.Codec == (webm ? "opus" : "aac")) return [$"-c:a:{index}", "copy"];
        var rate = (webm ? 160 : 192) * (track.Channels > 2 ? 2 : 1);
        List<string> args = [$"-c:a:{index}", webm ? "libopus" : "aac", $"-b:a:{index}", $"{rate}k"];
        // Opus rejects the "side" speaker layouts that films use, so name the ones it accepts.
        if (webm) args.AddRange([$"-filter:a:{index}", "aformat=channel_layouts=7.1|5.1|stereo|mono"]);
        return args;
    }
}
