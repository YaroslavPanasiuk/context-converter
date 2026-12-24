using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ContextConverter.Core.Presentations;

/// <summary>
/// Drives the installed PowerPoint. PowerPoint has one process per user, shared with whatever they have open, so this
/// closes only its own deck and quits only a PowerPoint that it started itself.
/// </summary>
public sealed class PowerPointEngine : ISlideEngine
{
    private const int True = -1, False = 0;
    private const int AlertsOff = 1, MacrosOff = 3;
    private const int SaveAsPpt = 1, SaveAsPptx = 24;
    private static readonly TimeSpan CancelGrace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan StuckLimit = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(10);

    public static bool IsInstalled => Type.GetTypeFromProgID("PowerPoint.Application") is not null;

    public bool IsPowerPoint => true;

    public async Task<DeckOutput> ToPdfAsync(string input, string workFolder, IProgress<double> progress, CancellationToken ct)
    {
        var plain = Path.Combine(workFolder, "plain.pdf");
        var better = new Dictionary<int, string>();
        var hidden = await WithDeckAsync(input, (deck, alive) =>
        {
            List<int> shown = Shown(deck);
            dynamic range = deck.PrintOptions.Ranges.Add(1, (int)deck.Slides.Count);
            // PDF, print intent, no frames, vertical order, slides, no hidden slides, range, all, no show name,
            // document properties, permissions, structure tags, bitmaps for fonts that can't be embedded, not PDF/A.
            deck.ExportAsFixedFormat(plain, 2, 2, False, 1, 1, False, range, 1, "", true, true, true, true, false);
            alive(0.3);
            var photos = PdfPages.PhotoPages(plain).Order().ToList();
            for (var i = 0; i < photos.Count && photos[i] <= shown.Count; i++)
            {
                better[photos[i]] = Picture(deck, shown[photos[i] - 1], workFolder);
                alive(0.3 + 0.5 * (i + 1) / photos.Count);
            }
            return (int)deck.Slides.Count - shown.Count;
        }, progress, ct);

        var output = Path.Combine(workFolder, "deck.pdf");
        await PdfPages.CoverPhotoPagesAsync(plain, output, (page, _) => Task.FromResult(better[page]), new Progress<double>(), ct);
        return new([output], hidden);
    }

    public Task<DeckOutput> ToPicturesAsync(string input, string workFolder, IProgress<double> progress, CancellationToken ct) =>
        WithDeckAsync(input, (deck, alive) =>
        {
            List<int> shown = Shown(deck);
            var pictures = new List<string>();
            foreach (var slide in shown)
            {
                pictures.Add(Picture(deck, slide, workFolder));
                alive((double)pictures.Count / shown.Count);
            }
            return new DeckOutput(pictures, (int)deck.Slides.Count - shown.Count);
        }, progress, ct);

    public Task SaveAsAsync(string input, string output, CancellationToken ct) =>
        WithDeckAsync(input, (deck, _) =>
        {
            deck.SaveCopyAs(output, Path.GetExtension(output).Equals(".ppt", StringComparison.OrdinalIgnoreCase) ? SaveAsPpt : SaveAsPptx);
            return true;
        }, new Progress<double>(), ct);

    private static List<int> Shown(dynamic deck)
    {
        var shown = new List<int>();
        for (var i = 1; i <= (int)deck.Slides.Count; i++)
            if ((int)deck.Slides[i].SlideShowTransition.Hidden == False) shown.Add(i);
        if (shown.Count == 0) throw new ConversionException("This presentation has no visible slides.");
        return shown;
    }

    private static string Picture(dynamic deck, int slide, string folder)
    {
        double width = deck.PageSetup.SlideWidth, height = deck.PageSetup.SlideHeight;
        var scale = PdfPages.LongSide / Math.Max(width, height);
        var path = Path.Combine(folder, $"slide{slide:0000}.png");
        deck.Slides[slide].Export(path, "PNG", (int)Math.Round(width * scale), (int)Math.Round(height * scale));
        return path;
    }

    private delegate void Alive(double progress);

    /// <summary>Opens the deck on a thread of the kind Office needs, and always leaves PowerPoint as it was.</summary>
    private static async Task<T> WithDeckAsync<T>(string input, Func<dynamic, Alive, T> work, IProgress<double> progress, CancellationToken ct)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lastSign = Stopwatch.GetTimestamp();
        var before = Running();
        bool connected = false, abandoned = false;
        HashSet<int> ours = [];
        var thread = new Thread(() =>
        {
            try
            {
                using var _ = new RetryWhenBusy();
                Alive alive = p =>
                {
                    ct.ThrowIfCancellationRequested();
                    Volatile.Write(ref lastSign, Stopwatch.GetTimestamp());
                    progress.Report(p);
                };
                Action onConnected = () =>
                {
                    if (Volatile.Read(ref abandoned)) throw new OperationCanceledException(); // it answered after we gave up
                    if (before.Count == 0) ours = Running();
                    Volatile.Write(ref lastSign, Stopwatch.GetTimestamp());
                    Volatile.Write(ref connected, true);
                };
                done.SetResult(Session<T>(input, before.Count == 0, onConnected, deck => work(deck, alive)));
            }
            catch (COMException e) { done.SetException(new ConversionException("PowerPoint couldn't open or convert this file.", e)); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true, Name = "PowerPoint" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        while (!done.Task.IsCompleted)
        {
            await Task.WhenAny(done.Task, Task.Delay(250, CancellationToken.None));
            if (done.Task.IsCompleted) break;
            if (ct.IsCancellationRequested)
            {
                await Task.WhenAny(done.Task, Task.Delay(CancelGrace, CancellationToken.None));
                Volatile.Write(ref abandoned, true);
                if (done.Task.IsCompleted) await ClosedAsync();
                else EndOurs(before);
                ct.ThrowIfCancellationRequested();
            }
            var isConnected = Volatile.Read(ref connected);
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref lastSign)) > (isConnected ? StuckLimit : ConnectLimit))
            {
                Volatile.Write(ref abandoned, true);
                EndOurs(before);
                throw new ConversionException(isConnected
                    ? "PowerPoint stopped responding while converting this file."
                    : "PowerPoint isn't responding. Close it, then convert this file again.");
            }
        }
        await ClosedAsync();
        return await done.Task;

        // PowerPoint closes only after the thread that used it has ended.
        Task ClosedAsync() => Task.Run(() => { if (thread.Join(CloseLimit)) WaitUntilClosed(ours); }, CancellationToken.None);
    }

    private static T Session<T>(string input, bool startedHere, Action onConnected, Func<dynamic, T> work)
    {
        dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID("PowerPoint.Application", throwOnError: true)!)!;
        dynamic? deck = null;
        int alerts = app.DisplayAlerts, security = app.AutomationSecurity;
        try
        {
            onConnected();
            app.DisplayAlerts = AlertsOff;
            app.AutomationSecurity = MacrosOff;
            deck = app.Presentations.Open(input, True, False, False); // read-only, titled, no window
            return work(deck);
        }
        finally
        {
            try
            {
                deck?.Close();
                app.DisplayAlerts = alerts;
                app.AutomationSecurity = security;
                if (startedHere && (int)app.Presentations.Count == 0) app.Quit();
            }
            catch (COMException) { } // PowerPoint is already gone
            deck = null;
            Marshal.FinalReleaseComObject(app);
            GC.Collect(); // lets go of the slide objects, or PowerPoint stays in memory
            GC.WaitForPendingFinalizers();
        }
    }

    private static HashSet<int> Running()
    {
        var session = Process.GetCurrentProcess().SessionId;
        return [.. Process.GetProcessesByName("POWERPNT").Where(p => p.SessionId == session).Select(p => p.Id)];
    }

    /// <summary>
    /// PowerPoint goes on closing for a second or two after it was told to quit. The next file could be sent to it
    /// then, and wait forever for an answer.
    /// </summary>
    private static void WaitUntilClosed(HashSet<int> ours)
    {
        var start = Stopwatch.GetTimestamp();
        while (ours.Overlaps(Running()))
        {
            if (ours.Any(HasWindow)) return; // the user opened something in it meanwhile
            if (Stopwatch.GetElapsedTime(start) > CloseLimit) { End(ours); return; }
            Thread.Sleep(50);
        }
    }

    private static bool HasWindow(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.MainWindowHandle != 0;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; } // it has just closed
    }

    /// <summary>Ends a stuck PowerPoint, but never one that was open before us.</summary>
    private static void EndOurs(HashSet<int> before)
    {
        if (before.Count == 0) End(Running());
    }

    private static void End(IEnumerable<int> ids)
    {
        foreach (var id in ids)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                if (process.MainWindowHandle == 0) process.Kill(); // a window means the user opened something meanwhile
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    /// <summary>Waits when PowerPoint is briefly busy, for example because the user has a menu open.</summary>
    private sealed class RetryWhenBusy : RetryWhenBusy.IMessageFilter, IDisposable
    {
        private const int GiveUpAfterMilliseconds = 60_000;
        private readonly IMessageFilter? _previous;

        public RetryWhenBusy() => CoRegisterMessageFilter(this, out _previous);
        public void Dispose() => CoRegisterMessageFilter(_previous, out _);

        public int HandleInComingCall(int type, nint task, int ticks, nint info) => 0;
        public int RetryRejectedCall(nint task, int ticks, int reason) => ticks < GiveUpAfterMilliseconds ? 200 : -1;
        public int MessagePending(nint task, int ticks, int type) => 2;

        [DllImport("ole32.dll")]
        private static extern int CoRegisterMessageFilter(IMessageFilter? filter, out IMessageFilter? previous);

        [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMessageFilter
        {
            [PreserveSig] int HandleInComingCall(int type, nint task, int ticks, nint info);
            [PreserveSig] int RetryRejectedCall(nint task, int ticks, int reason);
            [PreserveSig] int MessagePending(nint task, int ticks, int type);
        }
    }
}
