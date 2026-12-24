using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ContextConverter.Core;
using ContextConverter.Core.Shell;

namespace ContextConverter.App;

public partial class QueueWindow : Window
{
    private readonly JobQueue _queue;
    private readonly QueueViewModel _view;
    private readonly DispatcherTimer _autoClose = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private InstanceChannel? _channel;

    public QueueWindow(JobQueue queue, Options options, InstanceChannel? channel)
    {
        InitializeComponent();
        (_queue, _channel) = (queue, channel);
        DataContext = _view = new QueueViewModel(queue, options);
        ContentRendered += (_, _) => Raise();
        _view.Rows.CollectionChanged += (_, e) => { if (IsLoaded && e.Action == NotifyCollectionChangedAction.Add) Raise(); };
        _autoClose.Tick += (_, _) => { _autoClose.Stop(); if (_view.IsCleanFinish && _queue.IsIdle) Close(); };
        _view.PropertyChanged += (_, _) =>
        {
            _autoClose.Stop();
            if (_view.IsCleanFinish) _autoClose.Start();
        };
    }

    /// <summary>
    /// Puts the window above the others once, without taking the keyboard. Otherwise files that join an open window
    /// would be converted unseen behind Explorer.
    /// </summary>
    private void Raise()
    {
        Topmost = true;
        Topmost = false;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Stop taking files first, so none can arrive after the check below.
        _channel?.Dispose();
        _channel = null;
        if (!_queue.IsIdle)
        {
            // Jobs still have to remove their temporary files. Come back when they have.
            e.Cancel = true;
            IsEnabled = false;
            Title = "Context Converter: stopping";
            _queue.CancelAll();
            _queue.WhenIdleAsync().ContinueWith(_ => Dispatcher.BeginInvoke(Close), TaskScheduler.Default);
        }
        base.OnClosing(e);
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (_view.IsFinished) Close();
        else _queue.CancelAll();
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (_view.LastOutput is { } path) Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    private void OnDetails(object sender, RoutedEventArgs e)
    {
        if (File.Exists(Log.FilePath)) Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
    }
}
