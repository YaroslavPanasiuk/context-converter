using System.Net.Http;
using System.Windows;
using ContextConverter.Core.Presentations;

namespace ContextConverter.App;

/// <summary>Asks, once per run, whether to install LibreOffice for people without PowerPoint.</summary>
public sealed class LibreOfficeOffer
{
    private readonly TaskCompletionSource<Window> _window = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _asked;

    /// <summary>Files can arrive before the window exists, so the question waits for it.</summary>
    public void WindowIsReady(Window window) => _window.TrySetResult(window);

    public async Task<bool> MakeAsync(IProgress<double> progress, CancellationToken ct)
    {
        if (_asked) return false;
        _asked = true;
        var window = await _window.Task.WaitAsync(ct);
        var agreed = await window.Dispatcher.InvokeAsync(() => MessageBox.Show(window,
            "Converting presentations needs PowerPoint or LibreOffice, and this PC has neither.\n\n" +
            $"LibreOffice is free. Download it now ({LibreOfficeSetup.Megabytes} MB) and install it? Windows will ask for permission.",
            "Context Converter", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
        if (!agreed) return false;
        using var client = new HttpClient();
        return await new LibreOfficeSetup(client).RunAsync(progress, ct);
    }
}
