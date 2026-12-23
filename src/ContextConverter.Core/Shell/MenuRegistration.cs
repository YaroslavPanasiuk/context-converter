using Microsoft.Win32;

namespace ContextConverter.Core.Shell;

/// <summary>Adds and removes the "Convert" entries in Explorer's right-click menu.</summary>
public static class MenuRegistration
{
    private const string VerbName = "ContextConverter";

    /// <param name="classesRoot">HKCU\Software\Classes, or a stand-in for tests.</param>
    public static void Register(RegistryKey classesRoot, string exePath)
    {
        Unregister(classesRoot);
        foreach (var extension in ConversionActions.AllExtensions)
        {
            using var menu = classesRoot.CreateSubKey($@"{ShellPath(extension)}\{VerbName}");
            Submenu(menu, "Convert");
            menu.SetValue("Icon", $"\"{exePath}\",0");

            // Explorer sorts entries by key name, so names start with their position.
            var actions = ConversionActions.For(extension);
            foreach (var action in actions.Where(a => !ConversionActions.IsWidescreen(a) && a != ActionId.Combine))
                Command(menu, $@"shell\{(int)action + 10}_{action}", action, exePath);

            if (actions.Contains(ActionId.Combine))
            {
                const int separatorBefore = 0x20;
                Command(menu, @"shell\95_Combine", ActionId.Combine, exePath);
                using var combine = menu.OpenSubKey(@"shell\95_Combine", writable: true)!;
                combine.SetValue("CommandFlags", separatorBefore);
            }

            if (!actions.Any(ConversionActions.IsWidescreen)) continue;
            using var fit = menu.CreateSubKey(@"shell\90_Fit");
            Submenu(fit, "Fit to 16:9 (blurred)");
            foreach (var action in actions.Where(ConversionActions.IsWidescreen))
                Command(fit, $@"shell\{(int)action + 10}_{action}", action, exePath);
        }
    }

    public static void Unregister(RegistryKey classesRoot)
    {
        foreach (var extension in ConversionActions.AllExtensions)
        {
            using (var shell = classesRoot.OpenSubKey(ShellPath(extension), writable: true))
            {
                if (shell is null) continue;
                shell.DeleteSubKeyTree(VerbName, throwOnMissingSubKey: false);
            }
            DeleteIfEmpty(classesRoot, ShellPath(extension));
            DeleteIfEmpty(classesRoot, $@"SystemFileAssociations\{extension}");
        }
        DeleteIfEmpty(classesRoot, "SystemFileAssociations");
    }

    private static string ShellPath(string extension) => $@"SystemFileAssociations\{extension}\shell";

    private static void Submenu(RegistryKey key, string label)
    {
        key.SetValue("MUIVerb", label);
        key.SetValue("SubCommands", ""); // tells Explorer to read the nested "shell" key
        key.SetValue("MultiSelectModel", "Player"); // without this the menu disappears above 15 files
    }

    private static void Command(RegistryKey parent, string path, ActionId action, string exePath)
    {
        using var verb = parent.CreateSubKey(path);
        verb.SetValue("MUIVerb", ConversionActions.Label(action));
        verb.SetValue("MultiSelectModel", "Player");
        using var command = verb.CreateSubKey("command");
        command.SetValue("", $"\"{exePath}\" --action {action} \"%1\"");
    }

    private static void DeleteIfEmpty(RegistryKey root, string path)
    {
        using (var key = root.OpenSubKey(path))
            if (key is null || key.SubKeyCount > 0 || key.ValueCount > 0) return;
        root.DeleteSubKey(path);
    }
}
