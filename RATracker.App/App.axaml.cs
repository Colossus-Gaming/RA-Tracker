using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RATracker.Core.Localization;
using RATracker.WPF.Services;

namespace RATracker.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Not in the headless tests, which make their own window.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The saved language, before the window reads its strings.
            LocalizationService.Instance.SetLanguage(SettingsService.Instance.Settings.Language);
            // Off the UI thread: the host's services must not capture the UI's synchronization context.
            MainViewModel dashboard = Task.Run(() => MainViewModel.StartAsync(desktop.Args ?? [])).GetAwaiter().GetResult();
            desktop.MainWindow = new MainWindow { DataContext = dashboard };
            // Not kept open by a sign-in or guide window left behind.
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.Exit += (_, _) => Task.Run(() => dashboard.DisposeAsync().AsTask()).GetAwaiter().GetResult();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
