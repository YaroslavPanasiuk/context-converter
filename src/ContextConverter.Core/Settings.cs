using System.Text.Json;

namespace ContextConverter.Core;

/// <summary>The few choices the app remembers.</summary>
public sealed record Settings(bool UseGraphicsCard = true)
{
    public static string DefaultPath { get; } = Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "settings.json");

    /// <summary>Missing or unreadable settings simply mean the defaults.</summary>
    public static Settings Load(string path)
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Forgetting a preference must not stop a conversion.
        }
    }
}
