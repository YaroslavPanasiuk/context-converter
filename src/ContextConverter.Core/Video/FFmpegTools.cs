namespace ContextConverter.Core.Video;

/// <summary>Runs the bundled FFmpeg programs.</summary>
public sealed class FFmpegTools(string folder)
{
    public string FFmpeg { get; } = Path.Combine(folder, "ffmpeg.exe");
    public string FFprobe { get; } = Path.Combine(folder, "ffprobe.exe");

    public static Task<(int ExitCode, string Error)> RunAsync(
        string program, IEnumerable<string> arguments, Action<string>? output, CancellationToken ct) =>
        Programs.RunAsync(program, arguments, output, ct, "The video tools are missing. Please reinstall Context Converter.");
}
