using System.Runtime.InteropServices;
using System.Text;
using ContextConverter.Core;
using ContextConverter.Core.Shell;

namespace ContextConverter.Tests;

public sealed class StoreMenuListTests
{
    private static string[] Titles(string extension) => [.. StoreMenu.Entries(extension).Select(e => e.Action is null ? "-" : e.Title)];

    [Fact]
    public void Images_list_formats_then_sizes_then_combine() => Assert.Equal(
        ["To PNG", "To WebP", "To AVIF", "To TIFF", "To BMP", "-", "Fit to 16:9, original size", "Fit to 16:9, 1080p", "Fit to 16:9, 4K", "-", "Combine into presentation"],
        Titles(".jpg"));

    [Fact]
    public void Videos_and_presentations_have_only_the_separators_they_need()
    {
        Assert.Equal(["To H.264 (MP4)", "To H.265 (MP4)", "To AV1 (MP4)", "To VP9 (WebM)", "-", "Combine into presentation"], Titles(".mp4"));
        Assert.Equal(["To PPTX", "To PPT", "To ODP", "Extract images"], Titles(".pdf"));
        Assert.Empty(Titles(".txt"));
    }

    [Fact]
    public void Every_file_type_offers_exactly_the_same_actions_as_the_installer_version()
    {
        foreach (var extension in ConversionActions.AllExtensions)
            Assert.Equal(ConversionActions.For(extension).Order(), StoreMenu.Entries(extension).Where(e => e.Action is not null).Select(e => e.Action!.Value).Order());
    }
}

/// <summary>Needs the C++ component from tools\build-menu.ps1.</summary>
public sealed class MenuFactAttribute : FactAttribute
{
    public static string Library { get; } = Path.Combine(Root(), "artifacts", "menu", "test", "ContextConverter.Menu.dll");
    public MenuFactAttribute() { if (!File.Exists(Library)) Skip = "The menu component hasn't been built."; }

    private static string Root()
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, "ContextConverter.slnx"))) folder = Path.GetDirectoryName(folder);
        return folder ?? "";
    }
}

/// <summary>Loads the built menu component the way Windows does. A stand-in program takes the app's place.</summary>
public sealed class StoreMenuTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cc-menu-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [MenuFact]
    public void Shows_the_generated_entries_for_every_file_type_in_any_case()
    {
        foreach (var extension in ConversionActions.AllExtensions.Concat([".JPG", ".Mp4"]))
        {
            var (menu, files) = (Create(), Select([NewFile("a" + extension)]));
            Assert.Equal(0u, State(menu, files));
            menu.GetTitle(files, out var title);
            Assert.Equal("Convert", title);
            menu.GetFlags(out var flags);
            Assert.Equal(1u, flags);
            Assert.Equal(StoreMenu.Entries(extension).Select(e => (e.Title, e.Action is null ? 8u : 0u)), Entries(menu).Select(Describe));
        }
    }

    [MenuFact]
    public void Is_hidden_for_other_files_and_survives_an_empty_selection()
    {
        const uint hidden = 2;
        var menu = Create();
        Assert.Equal(hidden, State(menu, Select([NewFile("notes.txt")])));
        Assert.Equal(hidden, State(menu, Select([NewFile("no extension")])));
        Assert.Equal(hidden, State(menu, null));
        Assert.Empty(Entries(menu));
        State(menu, Select([NewFile("a.png")]));
        Assert.Equal(0, Entries(menu)[0].Invoke(0, 0));
    }

    [MenuFact]
    public void A_mixed_selection_follows_the_first_file()
    {
        var menu = Create();
        State(menu, Select([NewFile("b.pdf"), NewFile("a.png"), NewFile("c.txt")]));
        Assert.Equal("To PPTX", Describe(Entries(menu)[0]).Title);
    }

    [MenuFact]
    public void Sends_a_thousand_files_to_the_app_in_order()
    {
        var paths = Enumerable.Range(0, 1000).Select(i => NewFile($"Мої фото & 100% {new string('ї', 90)} {i:0000}.png")).ToList();
        var (menu, files) = (Create(), Select(paths));
        State(menu, files);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++) { State(menu, files); foreach (var entry in Entries(menu)) Describe(entry); }
        Assert.InRange(clock.Elapsed.TotalMilliseconds / 20, 0, 20);

        Environment.SetEnvironmentVariable("CC_MENU_TEST_OUT", _folder);
        try { Assert.Equal(0, Entries(menu).First(e => Describe(e).Title == "Fit to 16:9, 4K").Invoke(files, 0)); }
        finally { Environment.SetEnvironmentVariable("CC_MENU_TEST_OUT", null); }
        var input = Path.Combine(_folder, "input.bin");
        Assert.True(SpinWait.SpinUntil(() => File.Exists(input), TimeSpan.FromSeconds(15)));
        Assert.Equal(paths, Selection.ReadFiles(new MemoryStream(File.ReadAllBytes(input))));
        Assert.EndsWith("ContextConverter.exe\" --action Fit4K --files-from-input", File.ReadAllText(Path.Combine(_folder, "command.txt"), Encoding.Unicode));
    }

    private string NewFile(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, []);
        return path;
    }

    private static uint State(IExplorerCommand command, IntPtr? files)
    {
        Assert.Equal(0, command.GetState(files ?? 0, true, out var state));
        return state;
    }

    private static (string Title, uint Flags) Describe(IExplorerCommand command)
    {
        command.GetTitle(0, out var title);
        command.GetFlags(out var flags);
        return (title, flags);
    }

    private static List<IExplorerCommand> Entries(IExplorerCommand menu)
    {
        Assert.Equal(0, menu.EnumSubCommands(out var all));
        var entries = new List<IExplorerCommand>();
        while (all.Next(1, out var entry, out _) == 0) entries.Add(entry);
        return entries;
    }

    private static IExplorerCommand Create()
    {
        var create = Marshal.GetDelegateForFunctionPointer<GetClassObject>(NativeLibrary.GetExport(NativeLibrary.Load(MenuFactAttribute.Library), "DllGetClassObject"));
        Marshal.ThrowExceptionForHR(create(new Guid(StoreMenu.ClassId), typeof(IClassFactory).GUID, out var factory));
        Marshal.ThrowExceptionForHR(factory.CreateInstance(0, typeof(IExplorerCommand).GUID, out var command));
        return (IExplorerCommand)command;
    }

    /// <returns>An IShellItemArray, as Explorer would pass it.</returns>
    private static IntPtr Select(IReadOnlyList<string> paths)
    {
        var ids = paths.Select(ILCreateFromPathW).ToArray();
        try
        {
            Assert.DoesNotContain(IntPtr.Zero, ids);
            Marshal.ThrowExceptionForHR(SHCreateShellItemArrayFromIDLists((uint)ids.Length, ids, out var items));
            return items;
        }
        finally { foreach (var id in ids) ILFree(id); }
    }

    private delegate int GetClassObject(in Guid classId, in Guid interfaceId, out IClassFactory factory);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr ILCreateFromPathW(string path);
    [DllImport("shell32.dll")] private static extern void ILFree(IntPtr id);
    [DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromIDLists(uint count, IntPtr[] ids, out IntPtr items);

    [ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IClassFactory
    {
        [PreserveSig] int CreateInstance(IntPtr outer, in Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IExplorerCommand
    {
        [PreserveSig] int GetTitle(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] out string title);
        [PreserveSig] int GetIcon(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] out string icon);
        [PreserveSig] int GetToolTip(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] out string tip);
        [PreserveSig] int GetCanonicalName(out Guid name);
        [PreserveSig] int GetState(IntPtr items, bool okToBeSlow, out uint state);
        [PreserveSig] int Invoke(IntPtr items, IntPtr context);
        [PreserveSig] int GetFlags(out uint flags);
        [PreserveSig] int EnumSubCommands(out IEnumExplorerCommand commands);
    }

    [ComImport, Guid("a88826f8-186f-4987-aade-ea0cef8fbfe8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumExplorerCommand
    {
        [PreserveSig] int Next(uint wanted, out IExplorerCommand command, out uint fetched);
    }
}
