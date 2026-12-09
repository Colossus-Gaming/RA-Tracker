using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RATracker.WPF.Services;

namespace RATracker.App;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    // From the dashboard's page list, or an Overlay Settings page.
    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        OverlayPage? page = (sender as Control)?.DataContext switch
        {
            OverlayPage p => p,
            OverlaySettingsPage settings => settings.Page,
            _ => null,
        };
        if (page != null && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(page.Url);
        }
    }

    // The page with sample data, in the default browser.
    private async void OnPreview(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: OverlaySettingsPage page })
        {
            await Launcher.LaunchUriAsync(new Uri(page.PreviewUrl));
        }
    }

    private async void OnOpenLabelsFolder(object? sender, RoutedEventArgs e)
    {
        // It only exists once labels have been switched on.
        DirectoryInfo folder = Directory.CreateDirectory(StreamLabelService.BasePath);
        await Launcher.LaunchDirectoryInfoAsync(folder);
    }
}
