using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using ContextConverter.Core;

namespace ContextConverter.App;

/// <summary>Shown when the app is opened by itself, for example from the Start menu.</summary>
public partial class StartWindow : Window
{
    private const int FirstWindows11Build = 22000;

    public StartWindow(bool isPackaged)
    {
        InitializeComponent();
        var underMoreOptions = !isPackaged && Environment.OSVersion.Version.Build >= FirstWindows11Build;
        Steps.Text = "Right-click one or more files in File Explorer, " +
            (underMoreOptions ? "choose \"Show more options\", then Convert." : "then choose Convert.");
        Images.Text = Names(ConversionActions.ImageExtensions);
        Videos.Text = Names(ConversionActions.VideoExtensions);
        Decks.Text = Names(ConversionActions.PresentationExtensions);
        Version.Text = "Version " + typeof(StartWindow).Assembly.GetName().Version!.ToString(3);
    }

    private static string Names(IEnumerable<string> extensions) =>
        string.Join(", ", extensions.Except([".jpeg", ".tif", ".heif"]).Select(e => e[1..].ToUpperInvariant()));

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnLink(object sender, RequestNavigateEventArgs e) =>
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
}
