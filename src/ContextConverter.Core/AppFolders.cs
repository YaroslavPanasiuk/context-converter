using System.Runtime.InteropServices;
using System.Text;

namespace ContextConverter.Core;

/// <summary>Where the app keeps its settings and log.</summary>
public static class AppFolders
{
    private static readonly string? PackageFamily = CurrentPackageFamily();

    /// <summary>Whether this copy was installed from the Microsoft Store.</summary>
    public static bool IsPackaged => PackageFamily is not null;

    public static string Data { get; } =
        DataFor(PackageFamily, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// Windows quietly moves a Store app's new folders under AppData to a place other programs don't see, such as
    /// Notepad opening the log. The package's own folder is what it seems to be, and goes away with the app.
    /// </summary>
    public static string DataFor(string? packageFamily, string localAppData) => packageFamily is null
        ? Path.Combine(localAppData, "ContextConverter")
        : Path.Combine(localAppData, "Packages", packageFamily, "LocalState");

    private static string? CurrentPackageFamily()
    {
        var length = 256;
        var name = new StringBuilder(length);
        return GetCurrentPackageFamilyName(ref length, name) == 0 ? name.ToString() : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref int length, StringBuilder name);
}
