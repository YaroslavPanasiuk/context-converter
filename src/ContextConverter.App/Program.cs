using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using ContextConverter.Core;
using ContextConverter.Core.Images;
using ContextConverter.Core.Presentations;
using ContextConverter.Core.Shell;
using ContextConverter.Core.Video;
using Microsoft.Win32;

namespace ContextConverter.App;

internal static class Program
{
    private const string ClassesPath = @"Software\Classes";
    private static readonly TimeSpan HandOverLimit = TimeSpan.FromSeconds(15);

    [STAThread]
    private static int Main(string[] args)
    {
        switch (args)
        {
            case ["--register"]:
                ChangeMenu(root => MenuRegistration.Register(root, Environment.ProcessPath!));
                return 0;
            case ["--unregister"]:
                ChangeMenu(MenuRegistration.Unregister);
                return 0;
            case ["--action", var name, var file] when Enum.TryParse<ActionId>(name, out var action) && Enum.IsDefined(action):
                if (file != "--files-from-input") return Convert(new Selection(action, [Path.GetFullPath(file)], IsWhole: false));
                using (var input = Console.OpenStandardInput())
                    return Convert(new Selection(action, Selection.ReadFiles(input), IsWhole: true));
            default:
                ShowHelp();
                return args.Length == 0 ? 0 : 1;
        }
    }

    private static int Convert(Selection selection)
    {
        if (selection.Files.Count == 0) return 1;

        // One session, one owner: other people signed in to this PC have their own, and so does the Store version.
        var name = $"ContextConverter-{Environment.UserName}-{Process.GetCurrentProcess().SessionId}{(AppFolders.IsPackaged ? "-Store" : "")}";
        var options = new Options();
        var offer = new LibreOfficeOffer();
        var ffmpeg = new FFmpegTools(Path.Combine(AppContext.BaseDirectory, "ffmpeg"));
        var videos = new VideoConverter(ffmpeg, () => options.UseGraphicsCard, Log.Write);
        var queue = new JobQueue(
            [new ImageConverter(), new WidescreenFitter(), videos, Presentations(offer), new MediaCombiner(videos, ffmpeg, Log.Write)],
            Math.Clamp(Environment.ProcessorCount / 2, 1, 4), Log.Write, moreFilesComing: OtherCopiesAreStarting);

        // The owner may be starting up or closing, so keep trying both ways for a while.
        InstanceChannel? channel = null;
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < HandOverLimit;)
        {
            channel = InstanceChannel.TryBecomeOwner(name, queue.Add);
            if (channel is not null) break;
            if (InstanceChannel.Send(name, selection, TimeSpan.FromSeconds(1))) return 0;
        }
        ShowQueue(queue, options, offer, channel, selection);
        return 0;
    }

    private static bool OtherCopiesAreStarting()
    {
        using var own = Process.GetCurrentProcess();
        var all = Process.GetProcessesByName(own.ProcessName);
        try { return all.Any(p => p.Id != own.Id && p.SessionId == own.SessionId && PathOf(p) == Environment.ProcessPath); }
        finally { foreach (var p in all) p.Dispose(); }
    }

    /// <summary>Tells copies of this version from copies of the other one.</summary>
    private static string? PathOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; } // it has just closed
    }

    private static PresentationConverter Presentations(LibreOfficeOffer offer)
    {
        var profile = Path.Combine(AppFolders.Data, "LibreOffice");
        return new(PowerPointEngine.IsInstalled ? new PowerPointEngine() : null,
            () => LibreOfficeEngine.FindProgram() is { } program ? new LibreOfficeEngine(program, profile) : null, offer.MakeAsync);
    }

    // Kept separate so that instances which only hand over their file never load WPF.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ShowQueue(JobQueue queue, Options options, LibreOfficeOffer offer, InstanceChannel? channel, Selection selection)
    {
        var app = new Application { ThemeMode = ThemeMode.System };
        var window = new QueueWindow(queue, options, channel);
        window.Loaded += (_, _) => offer.WindowIsReady(window);
        queue.Add(selection);
        app.Run(window);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ShowHelp() => MessageBox.Show(
        "Right-click an image, video or presentation in File Explorer and choose Convert.\n\nOn Windows 11, it is under \"Show more options\".",
        "Context Converter", MessageBoxButton.OK, MessageBoxImage.Information);

    private static void ChangeMenu(Action<RegistryKey> change)
    {
        using (var root = Registry.CurrentUser.CreateSubKey(ClassesPath)) change(root);
        const int associationsChanged = 0x08000000;
        SHChangeNotify(associationsChanged, 0, 0, 0);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
