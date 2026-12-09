using System.Diagnostics;
using System.IO;
using System.Windows;
using DeliverableOrganizer.ViewModels;
using DeliverableOrganizer.Views;
using Microsoft.Win32;

namespace DeliverableOrganizer.Services;

public sealed class DialogService : IDialogService
{
    private const string AppTitle = "納品物整理ツール";

    public string? PickFolder(string title, string? initialFolder)
    {
        var dialog = new OpenFolderDialog { Title = title };
        if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
        {
            dialog.InitialDirectory = initialFolder;
        }

        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FolderName : null;
    }

    public string? PickFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    }

    public bool ShowPreview(PreviewViewModel viewModel)
    {
        var window = new PreviewWindow
        {
            DataContext = viewModel,
            Owner = Application.Current.MainWindow,
        };
        return window.ShowDialog() == true;
    }

    public void ShowError(string message) =>
        MessageBox.Show(Application.Current.MainWindow, message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);

    public void OpenInExplorer(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    public string? PickSaveFile(string title, string filter, string fileName, string? initialFolder)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, FileName = fileName, OverwritePrompt = true };
        if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
        {
            dialog.InitialDirectory = initialFolder;
        }

        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    }
}
