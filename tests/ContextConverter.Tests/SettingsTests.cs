using ContextConverter.Core;

namespace ContextConverter.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly TempFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Remembers_the_choice()
    {
        var path = Path.Combine(_folder.Path, "new folder", "settings.json");
        Assert.True(Settings.Load(path).UseGraphicsCard);
        new Settings(UseGraphicsCard: false).Save(path);
        Assert.False(Settings.Load(path).UseGraphicsCard);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ broken")]
    public void Unreadable_settings_mean_defaults(string content)
    {
        File.WriteAllText(_folder.File("settings.json"), content);
        Assert.True(Settings.Load(_folder.File("settings.json")).UseGraphicsCard);
    }
}
