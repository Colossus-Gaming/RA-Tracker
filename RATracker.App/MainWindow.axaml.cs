using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RATracker.WPF.Services;

namespace RATracker.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel dashboard)
            {
                dashboard.KeyNeeded += () => ApiKeyBox.Focus();
            }
        };
    }

    // The game's page on the site, in the default browser: also where no web view is.
    private async void OnOpenGuide(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel dashboard)
        {
            await Launcher.LaunchUriAsync(new Uri(dashboard.GuideUrl));
        }
    }

    // The diagnostic log's folder (the path isn't shown: the window may be on stream).
    private async void OnOpenLogFolder(object? sender, RoutedEventArgs e) =>
        await Launcher.LaunchDirectoryInfoAsync(Directory.CreateDirectory(CrashLogger.LogDirectory));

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

    // The Alerts page's layout editor: the page's preview, in the default browser.
    private async void OnEditLayout(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: OverlaySettingsPage { Alerts: { } alerts } })
        {
            await Launcher.LaunchUriAsync(new Uri(alerts.EditLayoutUrl));
        }
    }

    // The system's file picker; the view model takes the path (which is what the tests set, as no dialog runs headless).
    private async void OnChooseVideo(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: AlertVideoOptions video })
        {
            return;
        }
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = video.Name + " alert video",
            FileTypeFilter = new[] { new FilePickerFileType("Alert videos (WebM, MP4)") { Patterns = new[] { "*.webm", "*.mp4" } } },
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            video.Path = path;
        }
    }

    private async void OnOpenLabelsFolder(object? sender, RoutedEventArgs e)
    {
        // It only exists once labels have been switched on.
        DirectoryInfo folder = Directory.CreateDirectory(StreamLabelService.BasePath);
        await Launcher.LaunchDirectoryInfoAsync(folder);
    }
}
