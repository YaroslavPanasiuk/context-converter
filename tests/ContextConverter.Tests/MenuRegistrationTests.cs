using ContextConverter.Core;
using ContextConverter.Core.Shell;
using Microsoft.Win32;

namespace ContextConverter.Tests;

/// <summary>Uses a throwaway registry key, never the real menu.</summary>
public sealed class MenuRegistrationTests : IDisposable
{
    private const string Exe = @"C:\Some Folder\ContextConverter.exe";
    private readonly string _rootPath = @"Software\ContextConverterTests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;

    public MenuRegistrationTests() => _root = Registry.CurrentUser.CreateSubKey(_rootPath);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_rootPath);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\ContextConverterTests");
        if (parent is { SubKeyCount: 0 }) Registry.CurrentUser.DeleteSubKey(@"Software\ContextConverterTests");
    }

    private static string Menu(string extension) => $@"SystemFileAssociations\{extension}\shell\ContextConverter";

    /// <summary>Every key and value below a key, as comparable text.</summary>
    private static List<string> Dump(RegistryKey key, string path = "")
    {
        var lines = key.GetValueNames().Select(n => $"{path}|{n}={key.GetValue(n)}").ToList();
        foreach (var name in key.GetSubKeyNames())
        {
            using var child = key.OpenSubKey(name)!;
            lines.Add($"{path}\\{name}");
            lines.AddRange(Dump(child, $"{path}\\{name}"));
        }
        return lines;
    }

    private List<string> Labels(string path)
    {
        using var shell = _root.OpenSubKey(path + @"\shell")!;
        return shell.GetSubKeyNames().Order(StringComparer.OrdinalIgnoreCase)
            .Select(n => { using var k = shell.OpenSubKey(n)!; return (string)k.GetValue("MUIVerb")!; }).ToList();
    }

    [Fact]
    public void Jpg_gets_a_convert_menu_without_its_own_format()
    {
        MenuRegistration.Register(_root, Exe);
        using var menu = _root.OpenSubKey(Menu(".jpg"))!;
        Assert.Equal("Convert", menu.GetValue("MUIVerb"));
        Assert.Equal("", menu.GetValue("SubCommands"));
        Assert.Equal(["To PNG", "To WebP", "To AVIF", "To TIFF", "To BMP", "Fit to 16:9 (blurred)", "Combine into presentation"], Labels(Menu(".jpg")));
        Assert.Equal(["Original size", "1080p", "4K"], Labels(Menu(".jpg") + @"\shell\90_Fit"));
    }

    [Fact]
    public void Every_type_gets_a_menu()
    {
        MenuRegistration.Register(_root, Exe);
        using var types = _root.OpenSubKey("SystemFileAssociations")!;
        Assert.Equal(ConversionActions.AllExtensions.Order(), types.GetSubKeyNames().Order());
    }

    [Fact]
    public void Videos_get_their_own_entries()
    {
        MenuRegistration.Register(_root, Exe);
        Assert.Equal(["To H.264 (MP4)", "To H.265 (MP4)", "To AV1 (MP4)", "To VP9 (WebM)", "Combine into presentation"], Labels(Menu(".mov")));
    }

    [Fact]
    public void Commands_quote_the_app_and_the_file_and_accept_many_files()
    {
        MenuRegistration.Register(_root, Exe);
        var all = Dump(_root);
        Assert.Contains(all, l => l.EndsWith($@"\command|=""{Exe}"" --action ToPng ""%1"""));
        var verbs = all.Count(l => l.Contains("|MUIVerb="));
        Assert.Equal(verbs, all.Count(l => l.EndsWith("|MultiSelectModel=Player")));
    }

    [Fact]
    public void Registering_twice_changes_nothing()
    {
        MenuRegistration.Register(_root, Exe);
        var once = Dump(_root);
        MenuRegistration.Register(_root, Exe);
        Assert.Equal(once, Dump(_root));
    }

    [Fact]
    public void Unregister_removes_only_our_entries()
    {
        using (var other = _root.CreateSubKey(@"SystemFileAssociations\.jpg\shell\OtherApp\command")) other.SetValue("", "other.exe");
        using (var empty = _root.CreateSubKey(@"SystemFileAssociations\.png")) empty.SetValue("PerceivedType", "image");
        var before = Dump(_root);
        MenuRegistration.Register(_root, Exe);
        MenuRegistration.Unregister(_root);
        Assert.Equal(before, Dump(_root));
        MenuRegistration.Unregister(_root); // harmless when nothing is registered
    }
}
