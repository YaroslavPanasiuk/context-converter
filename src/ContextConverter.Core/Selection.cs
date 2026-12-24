using System.Text;

namespace ContextConverter.Core;

/// <summary>Files chosen in Explorer and what to do with them.</summary>
/// <param name="IsWhole">False if Explorer hands over the files one at a time, so more may follow.</param>
public sealed record Selection(ActionId Action, IReadOnlyList<string> Files, bool IsWhole)
{
    /// <summary>Reads paths in UTF-8, each ended by a zero byte. A last path that was cut off is ignored.</summary>
    public static IReadOnlyList<string> ReadFiles(Stream input)
    {
        using var all = new MemoryStream();
        input.CopyTo(all);
        var bytes = all.GetBuffer().AsSpan(0, (int)all.Length);
        var files = new List<string>();
        for (int end; (end = bytes.IndexOf((byte)0)) >= 0; bytes = bytes[(end + 1)..])
            if (end > 0) files.Add(Encoding.UTF8.GetString(bytes[..end]));
        return files;
    }
}
