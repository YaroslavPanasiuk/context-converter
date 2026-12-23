namespace ContextConverter.Core;

/// <summary>Saves results next to the input without ever overwriting a file or leaving a partial one.</summary>
public static class OutputWriter
{
    private const int DiskFull = unchecked((int)0x80070070);

    /// <param name="write">Receives the temporary path to write to.</param>
    /// <returns>The path the finished file ended up at.</returns>
    public static async Task<string> WriteAsync(string input, string newName, Func<string, Task> write, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(input))!;
        var temp = Path.Combine(folder, $".cc-{Guid.NewGuid():N}{Path.GetExtension(newName)}");
        try
        {
            // Find out whether the folder is writable before doing the slow part.
            try { File.Create(temp).Dispose(); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException { HResult: not DiskFull })
            {
                throw new ConversionException("Can't save to this folder. It may be read-only.", e);
            }

            await write(temp).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return MoveIntoPlace(temp, folder, newName);
        }
        catch (IOException e) when (e.HResult == DiskFull)
        {
            throw new ConversionException("There isn't enough free space to save the result.", e);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string MoveIntoPlace(string temp, string folder, string newName)
    {
        var stem = Path.GetFileNameWithoutExtension(newName);
        var extension = Path.GetExtension(newName);
        for (var number = 1; ; number++)
        {
            var target = Path.Combine(folder, number == 1 ? newName : $"{stem} ({number}){extension}");
            if (Path.Exists(target)) continue;
            try
            {
                File.Move(temp, target, overwrite: false);
                return target;
            }
            catch (IOException) when (Path.Exists(target))
            {
                // Another job took the name first; try the next number.
            }
        }
    }
}
