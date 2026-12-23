using System.Diagnostics;
using ContextConverter.Core;
using ContextConverter.Core.Video;

namespace ContextConverter.Tests;

/// <summary>Finds the bundled FFmpeg and makes short clips with it.</summary>
public abstract class VideoTestBase : IDisposable
{
    protected static FFmpegTools Tools { get; } = new(FindFFmpeg());
    protected TempFolder Folder { get; } = new();
    public void Dispose() => Folder.Dispose();

    private static string FindFFmpeg()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "artifacts", "ffmpeg", "ffmpeg.exe")))
                return Path.Combine(d.FullName, "artifacts", "ffmpeg");
        throw new InvalidOperationException("Run tools\\get-ffmpeg.ps1 first.");
    }

    protected const string Picture = "-f lavfi -i testsrc2=s=320x240:r=25:d=1";
    protected const string Sound = "-f lavfi -i sine=d=1";

    protected string Clip(string name, string arguments)
    {
        var path = Folder.File(name);
        var start = new ProcessStartInfo(Tools.FFmpeg, $"-v error -y {arguments} \"file:{path}\"")
            { RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Folder.Path };
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
        return path;
    }

    protected static Task<ConversionResult> Convert(string input, ActionId action, CancellationToken ct = default) =>
        new VideoConverter(Tools, () => false).ConvertAsync(input, action, new Progress<double>(), ct);

    protected static string Probe(string path, string entries)
    {
        var start = new ProcessStartInfo(Tools.FFprobe, $"-v error -show_entries {entries} -of csv=p=0 \"file:{path}\"")
            { RedirectStandardOutput = true, CreateNoWindow = true };
        using var process = Process.Start(start)!;
        return process.StandardOutput.ReadToEnd().Trim().ReplaceLineEndings("|");
    }
}
