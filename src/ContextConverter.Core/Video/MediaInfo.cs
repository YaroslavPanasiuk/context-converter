using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ContextConverter.Core.Video;

public sealed record AudioTrack(string Codec, int Channels);

/// <summary>What we need to know about a video before converting it.</summary>
/// <param name="HdrTransfer">The HDR brightness curve's name, or null for normal video.</param>
/// <param name="Turn">Degrees clockwise that players must turn the picture by: 0, 90, 180 or 270.</param>
/// <param name="Subtitles">Each subtitle track's codec, in file order.</param>
public sealed partial record MediaInfo(
    TimeSpan? Duration, int Width, int Height, string PixelFormat, string? HdrTransfer, bool IsInterlaced,
    int VideoTracks, IReadOnlyList<AudioTrack> Audio, IReadOnlyList<string> Subtitles, string Codec = "", int Turn = 0)
{
    public bool IsHighBitDepth => HighBitDepth().IsMatch(PixelFormat);

    public static async Task<MediaInfo> ReadAsync(FFmpegTools tools, string path, CancellationToken ct)
    {
        var json = new StringBuilder();
        var (exitCode, error) = await FFmpegTools.RunAsync(tools.FFprobe,
            ["-v", "error", "-show_streams", "-show_format", "-of", "json", "file:" + path], line => json.AppendLine(line), ct);
        if (exitCode != 0)
            throw new ConversionException("This file is damaged or isn't really a video.", new InvalidDataException(error));

        using var document = JsonDocument.Parse(json.ToString());
        var root = document.RootElement;
        var streams = root.TryGetProperty("streams", out var list) ? list.EnumerateArray().ToList() : [];
        var videos = streams.Where(s => Text(s, "codec_type") == "video" && !IsCoverArt(s)).ToList();
        if (videos.Count == 0) throw new ConversionException("This file has no video in it.");

        var video = videos[0];
        var transfer = Text(video, "color_transfer");
        return new MediaInfo(
            double.TryParse(root.TryGetProperty("format", out var format) ? Text(format, "duration") : null,
                CultureInfo.InvariantCulture, out var seconds) && seconds > 0 ? TimeSpan.FromSeconds(seconds) : null,
            Number(video, "width"), Number(video, "height"), Text(video, "pix_fmt") ?? "",
            transfer is "smpte2084" or "arib-std-b67" ? transfer : null,
            Text(video, "field_order") is "tt" or "bb" or "tb" or "bt",
            videos.Count,
            [.. streams.Where(s => Text(s, "codec_type") == "audio").Select(s => new AudioTrack(Text(s, "codec_name") ?? "", Number(s, "channels")))],
            [.. streams.Where(s => Text(s, "codec_type") == "subtitle").Select(s => Text(s, "codec_name") ?? "")],
            Text(video, "codec_name") ?? "", ClockwiseTurn(video));
    }

    private static int ClockwiseTurn(JsonElement stream)
    {
        if (!stream.TryGetProperty("side_data_list", out var list)) return 0;
        var counterclockwise = list.EnumerateArray().Select(d => Number(d, "rotation")).FirstOrDefault(r => r != 0);
        return ((int)Math.Round(-counterclockwise / 90.0) * 90 % 360 + 360) % 360;
    }

    private static bool IsCoverArt(JsonElement stream) =>
        stream.TryGetProperty("disposition", out var disposition) && Number(disposition, "attached_pic") == 1;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

    // yuv420p10le, gray12be, p010le and similar.
    [GeneratedRegex("(p|gray)(9|10|12|14|16)(le|be)$|^p[024]1[026]")]
    private static partial Regex HighBitDepth();
}
