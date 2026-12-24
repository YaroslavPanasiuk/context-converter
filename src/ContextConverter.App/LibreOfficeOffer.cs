using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using ContextConverter.Core;
using ContextConverter.Core.Presentations;

namespace ContextConverter.App;

/// <summary>Asks, once per run, whether to install LibreOffice for people without PowerPoint.</summary>
/// <remarks>Store apps may not install programs that need administrator permission, so that version opens the website.</remarks>
public sealed class LibreOfficeOffer
{
    private const string Website = "https://www.libreoffice.org/download/";
    private const string Needed = "Converting presentations needs PowerPoint or LibreOffice, and this PC has neither.\n\n";

    private readonly TaskCompletionSource<Window> _window = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _asked;

    /// <summary>Files can arrive before the window exists, so the question waits for it.</summary>
    public void WindowIsReady(Window window) => _window.TrySetResult(window);

    public async Task<bool> MakeAsync(IProgress<double> progress, CancellationToken ct)
    {
        if (_asked) return false;
        _asked = true;
        var window = await _window.Task.WaitAsync(ct);
        if (AppFolders.IsPackaged)
        {
            if (!await AskAsync(window, "LibreOffice is free. Open its download page? Install it, then convert this file again.")) return false;
            Process.Start(new ProcessStartInfo(Website) { UseShellExecute = true });
            throw new ConversionException("Install LibreOffice, then convert this file again.");
        }
        if (!await AskAsync(window, $"LibreOffice is free. Download it now ({LibreOfficeSetup.Megabytes} MB) and install it? Windows will ask for permission."))
            return false;
        using var client = new HttpClient();
        return await new LibreOfficeSetup(client).RunAsync(progress, ct);
    }

    private static async Task<bool> AskAsync(Window window, string question) => await window.Dispatcher.InvokeAsync(() =>
        MessageBox.Show(window, Needed + question, "Context Converter", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
}
