using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(RATracker.Tests.Desktop.TestApp))]

namespace RATracker.Tests.Desktop;

/// <summary>
/// The app's own Application (theme and styles), headless. Drawn with Skia, so a window renders to a picture;
/// no display is needed.
/// </summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<RATracker.App.App>()
        .UseSkia()
        .UseHarfBuzz()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
