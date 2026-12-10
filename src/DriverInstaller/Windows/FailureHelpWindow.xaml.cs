using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using IPhoneMirror.DriverInstaller.Services;

namespace IPhoneMirror.DriverInstaller.Windows;

public partial class FailureHelpWindow : Window
{
    public string ErrorMessage { get; }

    internal FailureHelpWindow(string errorMessage)
    {
        ErrorMessage = errorMessage;
        DataContext = this;
        InitializeComponent();
    }

    private void OnOpenGitHubIssuesClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(DriverConstants.UpstreamIssuesUrl)
                { UseShellExecute = true });
        }
        catch (Exception error)
        {
            PromptWindow.Inform(this, DriverLocalization.Get("HelpTitle"), error.Message);
        }
    }

    private void OnRunDriverCleanupClick(object sender, RoutedEventArgs e)
    {
        try
        {
            DriverCleanupHost.LaunchElevated();
            DriverLogger.Write("Trusted driver cleanup host launched from failure help.");
        }
        catch (Exception error)
        {
            DriverLogger.WriteException("ui", "driver_cleanup_script_start_failed", error);
            PromptWindow.Inform(this, DriverLocalization.Get("DriverCleanupTitle"),
                DriverLocalization.Format("DriverCleanupScriptStartFailed", error.Message));
        }
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnCloseClick(object sender, RoutedEventArgs e) => DialogResult = false;
    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }
}
