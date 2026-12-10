using System.Diagnostics;
using System.IO;
using System.Windows;
using IPhoneMirror.App.Services;

namespace IPhoneMirror.App.Windows;

public partial class HelpGuideWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly Action? _openDeviceBinderAction;

    internal HelpGuideWindow(Action? openDeviceBinderAction = null)
    {
        _openDeviceBinderAction = openDeviceBinderAction;
        InitializeComponent();
        ThemeService.Attach(this);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnOpenDeviceBinderClick(object sender, RoutedEventArgs e) =>
        _openDeviceBinderAction?.Invoke();

    private void OnOpenDdiFolderClick(object sender, RoutedEventArgs e)
    {
        var ddiDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "iPhoneMirror", "developer-image");
        OpenFolder(ddiDir);
    }

    private void OnOpenLogFolderClick(object sender, RoutedEventArgs e) =>
        OpenFolder(DiagnosticLogger.DirectoryPath);

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
        }
        catch (Exception error)
        {
            DiagnosticLogger.Exception("ui", "help_open_folder_failed", error);
        }
    }
}
