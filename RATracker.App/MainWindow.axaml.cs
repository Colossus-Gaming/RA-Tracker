using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RATracker.WPF.Services;

namespace RATracker.App;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: OverlayPage page } && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(page.Url);
        }
    }

    private async void OnOpenLabelsFolder(object? sender, RoutedEventArgs e)
    {
        // It only exists once labels have been switched on.
        DirectoryInfo folder = Directory.CreateDirectory(StreamLabelService.BasePath);
        await Launcher.LaunchDirectoryInfoAsync(folder);
    }
}
