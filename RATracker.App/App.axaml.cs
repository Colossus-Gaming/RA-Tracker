using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace RATracker.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Not in the headless tests, which make their own window.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Off the UI thread: the host's services must not capture the UI's synchronization context.
            MainViewModel dashboard = Task.Run(() => MainViewModel.StartAsync(desktop.Args ?? [])).GetAwaiter().GetResult();
            desktop.MainWindow = new MainWindow { DataContext = dashboard };
            desktop.Exit += (_, _) => Task.Run(() => dashboard.DisposeAsync().AsTask()).GetAwaiter().GetResult();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
