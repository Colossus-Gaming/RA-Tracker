using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace RATracker.Tests.Desktop;

/// <summary>Driving the real window headless: real mouse clicks and typing, and waiting with a time limit.</summary>
internal static class Ui
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Waits until <paramref name="condition"/> holds, the UI thread running meanwhile; fails after 10 s.</summary>
    public static async Task Until(Func<bool> condition, string what)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > Patience)
            {
                Assert.Fail($"Not within {Patience.TotalSeconds} s: {what}");
            }
            await Task.Delay(20);
        }
    }

    /// <summary>Runs what the hub posted to the UI thread.</summary>
    public static void Flush() => Dispatcher.UIThread.RunJobs();

    public static T Find<T>(this Window window, string name) where T : Control =>
        window.FindControl<T>(name) ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}");

    /// <summary>A left click in the middle of the control, as the mouse would.</summary>
    public static void Click(this Window window, Control control)
    {
        // Scroll to it once what the hub posted (a game that just arrived) is laid out: scrolled on the old layout, a
        // control near the bottom of a grown page stays below the window and the click finds nothing there.
        Flush();
        window.UpdateLayout();
        control.BringIntoView();
        window.UpdateLayout();
        Assert.That(control.IsEffectivelyVisible && control.IsEffectivelyEnabled, Is.True, $"{control.Name ?? control.GetType().Name} can be clicked");
        Point middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException($"{control.Name} is not on the window");
        Assert.That(new Rect(window.ClientSize).Contains(middle), Is.True, $"{control.Name ?? control.GetType().Name} is in the window, at {middle}");
        window.MouseDown(middle, MouseButton.Left);
        window.MouseUp(middle, MouseButton.Left);
        Flush();
    }

    public static void Click(this Window window, string name) => window.Click(window.Find<Control>(name));

    /// <summary>Renders the window to a PNG in the test output's screenshots folder, attached to the test.</summary>
    public static string Save(this Window window, string name)
    {
        string folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name + ".png");
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing rendered");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        TestContext.AddTestAttachment(path);
        return path;
    }

    /// <summary>Replaces a text box's text by typing.</summary>
    public static void Type(this Window window, string textBox, string text)
    {
        TextBox box = window.Find<TextBox>(textBox);
        box.Focus();
        box.SelectAll();
        window.KeyTextInput(text);
        Flush();
    }
}
