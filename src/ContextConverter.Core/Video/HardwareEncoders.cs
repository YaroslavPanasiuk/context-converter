using System.Collections.Concurrent;

namespace ContextConverter.Core.Video;

/// <summary>Finds a graphics card encoder that works on this PC by trying a tiny encode.</summary>
public sealed class HardwareEncoders(FFmpegTools tools)
{
    private readonly ConcurrentDictionary<ActionId, Lazy<Task<string?>>> _found = new();

    /// <returns>Null if none works. The answer is remembered.</returns>
    public Task<string?> FindAsync(ActionId action, CancellationToken ct) =>
        _found.GetOrAdd(action, a => new(() => SearchAsync(a))).Value.WaitAsync(ct);

    private async Task<string?> SearchAsync(ActionId action)
    {
        foreach (var encoder in VideoCommand.HardwareEncoders(action))
        {
            // The real quality settings are used, because an older card may lack one of them.
            var (exitCode, _) = await FFmpegTools.RunAsync(tools.FFmpeg,
                ["-nostdin", "-v", "error", "-f", "lavfi", "-i", "color=gray:s=640x360:r=25:d=0.4", "-vf", "format=nv12",
                 "-c:v", encoder, .. VideoCommand.Quality(encoder), "-f", "null", "-"], null, CancellationToken.None);
            if (exitCode == 0) return encoder;
        }
        return null;
    }
}
