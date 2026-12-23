using System.Diagnostics;
using System.Globalization;

namespace ContextConverter.Core.Video;

/// <summary>Re-encodes videos with FFmpeg.</summary>
public sealed class VideoConverter(
    FFmpegTools tools, Func<bool> useGraphicsCard, Action<string>? log = null,
    Func<ActionId, CancellationToken, Task<string?>>? findGraphicsEncoder = null) : IConverter
{
    private readonly Func<ActionId, CancellationToken, Task<string?>> _findGraphicsEncoder =
        findGraphicsEncoder ?? new HardwareEncoders(tools).FindAsync;

    /// <summary>One encode already uses the whole processor.</summary>
    public int MaxParallel => 1;

    public bool Handles(ActionId id) => ConversionActions.IsVideo(id);

    public async Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct)
    {
        IReadOnlyList<string> notes = [];
        var info = await MediaInfo.ReadAsync(tools, input, ct);
        var output = await OutputWriter.WriteAsync(input, NewName(input, id),
            async temp => notes = await EncodeAsync(info, input, id, temp, progress, ct), ct);
        return new ConversionResult(output, notes);
    }

    /// <summary>Encodes to exactly this path. Returns what the person should know about the result.</summary>
    public async Task<IReadOnlyList<string>> EncodeAsync(
        MediaInfo info, string input, ActionId id, string output, IProgress<double> progress, CancellationToken ct)
    {
        List<string> encoders = [VideoCommand.SoftwareEncoder(id)];
        if (useGraphicsCard() && await _findGraphicsEncoder(id, ct) is { } graphics) encoders.Insert(0, graphics);

        foreach (var encoder in encoders)
        {
            var reached = TimeSpan.Zero;
            var (exitCode, error) = await FFmpegTools.RunAsync(tools.FFmpeg,
                VideoCommand.Build(info, id, encoder, input, output), line =>
                {
                    if (Position(line) is not { } position) return;
                    reached = position;
                    if (info.Duration is { } total) progress.Report(Math.Clamp(position / total, 0, 1));
                }, ct);
            if (exitCode == 0) return [.. Notes(info, id, reached)];

            if (error.Contains("No space left on device", StringComparison.OrdinalIgnoreCase))
                throw new ConversionException("There isn't enough free space to save the result.");
            if (encoder == encoders[^1])
                throw new ConversionException("This video couldn't be converted.", new InvalidOperationException(error));
            log?.Invoke($"{encoder} failed on {input}, so the CPU is used instead. {error}");
        }
        throw new UnreachableException();
    }

    private static string NewName(string input, ActionId id)
    {
        var suffix = id switch
        {
            ActionId.ToH264 => " (H.264).mp4",
            ActionId.ToH265 => " (H.265).mp4",
            ActionId.ToAv1 => " (AV1).mp4",
            ActionId.ToVp9 => " (VP9).webm",
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };
        return Path.GetFileNameWithoutExtension(input) + suffix;
    }

    /// <summary>Reads lines like "out_time_us=1234567" from FFmpeg's progress output.</summary>
    private static TimeSpan? Position(string line)
    {
        const string key = "out_time_us=";
        return line.StartsWith(key, StringComparison.Ordinal)
            && long.TryParse(line.AsSpan(key.Length), CultureInfo.InvariantCulture, out var microseconds) && microseconds >= 0
            ? TimeSpan.FromMicroseconds(microseconds) : null;
    }

    private static IEnumerable<string> Notes(MediaInfo info, ActionId id, TimeSpan reached)
    {
        // FFmpeg skips over damage and still reports success.
        if (info.Duration is { } total && total - reached > TimeSpan.FromSeconds(Math.Max(2, total.TotalSeconds * 0.02)))
            yield return "The result is shorter than the original, which may be damaged.";
        if (id == ActionId.ToH264 && info.HdrTransfer is not null)
            yield return "HDR colours were converted to normal ones, because few players handle HDR in H.264.";
        if (info.Subtitles.Any(s => !VideoCommand.IsText(s)))
            yield return "Subtitles stored as pictures were left out, because this format can't hold them.";
        if (info.VideoTracks > 1) yield return "Only the first video track was kept.";
    }
}
