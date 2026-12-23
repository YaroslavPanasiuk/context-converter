using System.ComponentModel;
using System.Diagnostics;

namespace ContextConverter.Core.Video;

/// <summary>Runs the bundled FFmpeg programs.</summary>
public sealed class FFmpegTools(string folder)
{
    private const int ErrorLinesKept = 30;

    public string FFmpeg { get; } = Path.Combine(folder, "ffmpeg.exe");
    public string FFprobe { get; } = Path.Combine(folder, "ffprobe.exe");

    /// <returns>The exit code and the last lines of error output.</returns>
    /// <exception cref="OperationCanceledException">Cancelled; the program has ended by then.</exception>
    public static async Task<(int ExitCode, string Error)> RunAsync(
        string program, IEnumerable<string> arguments, Action<string>? output, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(program, arguments)
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        var errors = new Queue<string>();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) output?.Invoke(e.Data); };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (errors)
            {
                errors.Enqueue(e.Data);
                if (errors.Count > ErrorLinesKept) errors.Dequeue();
            }
        };
        try { process.Start(); }
        catch (Win32Exception e)
        {
            throw new ConversionException("The video tools are missing. Please reinstall Context Converter.", e);
        }
        ChildProcesses.EndWithThisApp(process);
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } // keep the PC usable while encoding
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            try { process.Kill(); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None); // the output file is locked until it ends
            throw;
        }
        lock (errors) return (process.ExitCode, string.Join(Environment.NewLine, errors));
    }
}
