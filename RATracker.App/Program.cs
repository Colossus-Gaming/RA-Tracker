using Avalonia;

namespace RATracker.App;

public static class Program
{
    // --urls picks the overlay pages' address (http://localhost:4747 by default), as for RATracker.Overlays.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
