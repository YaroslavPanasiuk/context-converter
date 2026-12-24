using System.Text;

namespace ContextConverter.Core.Shell;

/// <summary>
/// The Store version's menu. Windows builds it with the C++ component in src\ContextConverter.Menu, whose table is
/// written from here by tools\MenuTable, as are the manifest's file types.
/// </summary>
public static class StoreMenu
{
    public const string Title = "Convert";
    public const string ClassId = "8E6B7C52-3D0A-4F0B-9B57-2C1D6A4E9F38";

    /// <param name="Action">Null for a separator.</param>
    public sealed record Entry(string Title, ActionId? Action)
    {
        public static Entry Separator { get; } = new("", null);
    }

    /// <summary>The same actions and order as the installer version's menu, without its submenu, which Windows 11 doesn't open here.</summary>
    public static IReadOnlyList<Entry> Entries(string extension)
    {
        var actions = ConversionActions.For(extension);
        IEnumerable<Entry>[] groups =
        [
            actions.Where(a => !ConversionActions.IsWidescreen(a) && a != ActionId.Combine).Select(a => new Entry(ConversionActions.Label(a), a)),
            actions.Where(ConversionActions.IsWidescreen).Select(a => new Entry("Fit to 16:9, " + LowerFirst(ConversionActions.Label(a)), a)),
            actions.Where(a => a == ActionId.Combine).Select(a => new Entry(ConversionActions.Label(a), a)),
        ];
        return [.. groups.Where(g => g.Any()).SelectMany((g, i) => i == 0 ? g : g.Prepend(Entry.Separator))];
    }

    /// <summary>The table as a C++ header.</summary>
    public static string Header()
    {
        var text = new StringBuilder("// Written by tools\\MenuTable from ConversionActions. Do not edit.\n#pragma once\n");
        text.Append($"#define MENU_CLASS_ID \"{ClassId}\"\n#define MENU_TITLE L\"{Title}\"\n");
        text.Append("struct Row { const wchar_t* title; const wchar_t* action; }; // no action: a separator\n");
        text.Append("struct FileType { const wchar_t* extension; const Row* rows; size_t count; };\n");
        foreach (var extension in ConversionActions.AllExtensions)
        {
            text.Append($"inline constexpr Row rows_{extension[1..]}[] = {{\n");
            foreach (var entry in Entries(extension))
                text.Append(entry.Action is { } action ? $"    {{ L\"{entry.Title}\", L\"{action}\" }},\n" : "    { nullptr, nullptr },\n");
            text.Append("};\n");
        }
        text.Append("inline constexpr FileType fileTypes[] = {\n");
        foreach (var extension in ConversionActions.AllExtensions)
            text.Append($"    {{ L\"{extension}\", rows_{extension[1..]}, _countof(rows_{extension[1..]}) }},\n");
        return text.Append("};\n").ToString();
    }

    /// <summary>The manifest's list of file types that get the menu.</summary>
    public static string ItemTypes() => string.Join("\n", ConversionActions.AllExtensions.Select(e =>
        $"            <desktop5:ItemType Type=\"{e}\"><desktop5:Verb Id=\"Convert\" Clsid=\"{ClassId}\" /></desktop5:ItemType>"));

    private static string LowerFirst(string text) => char.ToLowerInvariant(text[0]) + text[1..];
}
