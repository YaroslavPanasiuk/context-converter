using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using ContextConverter.Core;

namespace ContextConverter.App;

/// <summary>One line in the window.</summary>
public sealed class JobRow(Job job) : INotifyPropertyChanged
{
    public Job Job { get; } = job;
    public string FileName => Job.Inputs.Count == 1 ? Path.GetFileName(Job.Input) : $"{Job.Inputs.Count} files";
    public string Target { get; } = ConversionActions.IsWidescreen(job.Action)
        ? $"→ 16:9, {ConversionActions.Label(job.Action)}"
        : job.Action == ActionId.ExtractImages ? "→ images"
        : job.Action == ActionId.Combine ? "→ presentation"
        : $"→ {ConversionActions.Label(job.Action)["To ".Length..]}";

    public double Progress => Job.Progress;
    public string? Message => Job.Message;
    public Visibility BarVisibility => Job.State == JobState.Running ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MessageVisibility => Message is null ? Visibility.Collapsed : Visibility.Visible;
    public string StateText => Job.State switch
    {
        JobState.Waiting => "Waiting",
        JobState.Running => Job.Progress == 0 ? "Working" : $"{Job.Progress:P0}",
        JobState.Done => "Done",
        JobState.Skipped => "Skipped",
        JobState.Failed => "Failed",
        _ => "Cancelled",
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    public void Refresh() => PropertyChanged?.Invoke(this, new(null));
}

/// <summary>Settings the window can change while jobs run. Each video reads them as it starts.</summary>
public sealed class Options
{
    private volatile bool _useGraphicsCard = Settings.Load(Settings.DefaultPath).UseGraphicsCard;

    public bool UseGraphicsCard
    {
        get => _useGraphicsCard;
        set { _useGraphicsCard = value; new Settings(value).Save(Settings.DefaultPath); }
    }
}

/// <summary>Mirrors the queue on the window's thread.</summary>
public sealed class QueueViewModel : INotifyPropertyChanged
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    public QueueViewModel(JobQueue queue, Options options)
    {
        Options = options;
        queue.Observe(job =>
        {
            var row = new JobRow(job);
            job.Changed += () => _dispatcher.BeginInvoke(() => { row.Refresh(); Refresh(); });
            _dispatcher.BeginInvoke(() => { Rows.Add(row); Refresh(); });
        });
    }

    public Options Options { get; }

    public ObservableCollection<JobRow> Rows { get; } = [];

    public bool IsFinished => Rows.Count > 0 && Rows.All(r => r.Job.IsFinished);
    public bool IsCleanFinish => IsFinished && Rows.All(r => r.Job is { State: JobState.Done, Message: null });
    public string Summary
    {
        get
        {
            var failed = Rows.Count(r => r.Job.State == JobState.Failed);
            return $"{Rows.Count(r => r.Job.IsFinished)} of {Rows.Count} finished" + (failed == 0 ? "" : $", {failed} failed");
        }
    }
    public string? LastOutput => Rows.LastOrDefault(r => r.Job.OutputPath is not null)?.Job.OutputPath;
    public bool HasOutput => LastOutput is not null;
    public string CloseLabel => IsFinished ? "Close" : "Cancel";
    public Visibility VideoVisibility =>
        Rows.Any(r => ConversionActions.IsVideo(r.Job.Action) || r.Job.Action == ActionId.Combine && r.Job.Inputs.Any(ConversionActions.IsVideoFile)) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DetailsVisibility =>
        Rows.Any(r => r.Job.State == JobState.Failed) ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Refresh() => PropertyChanged?.Invoke(this, new(null));
}
