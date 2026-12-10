using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace RATracker.App;

/// <summary>
/// <c>app:RemoteImage.Url</c> shows a picture from the web in an <see cref="Image"/>, which Avalonia can't do
/// by itself. Downloads and decodes off the UI thread with one HttpClient, and keeps each picture for the session.
/// </summary>
public static class RemoteImage
{
    public static readonly AttachedProperty<string?> UrlProperty =
        AvaloniaProperty.RegisterAttached<Image, string?>("Url", typeof(RemoteImage));

    // ponytail: never evicts; a session's badges are a few MB. Make it an LRU if long sessions ever grow it.
    private static readonly ConcurrentDictionary<string, Task<Bitmap?>> Pictures = new();

    static RemoteImage() => UrlProperty.Changed.AddClassHandler<Image, string?>(OnUrlChanged);

    /// <summary>Every download goes through this client; the tests point it at a loopback server.</summary>
    public static HttpClient Http { get; set; } = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static string? GetUrl(Image image) => image.GetValue(UrlProperty);

    public static void SetUrl(Image image, string? url) => image.SetValue(UrlProperty, url);

    private static async void OnUrlChanged(Image image, AvaloniaPropertyChangedEventArgs<string?> e)
    {
        image.Source = null;
        string? url = e.NewValue.GetValueOrDefault();
        if (string.IsNullOrEmpty(url))
        {
            return;
        }
        Bitmap? picture = await Pictures.GetOrAdd(url, u => Task.Run(() => DownloadAsync(u)));
        // Not if the image has moved on meanwhile (a list row reused for another achievement).
        if (GetUrl(image) == url)
        {
            image.Source = picture;
        }
    }

    private static async Task<Bitmap?> DownloadAsync(string url)
    {
        try
        {
            using MemoryStream bytes = new(await Http.GetByteArrayAsync(url));
            return new Bitmap(bytes);
        }
        catch (Exception)
        {
            // Not found, offline, not a picture: no picture, and another try the next time it is shown.
            Pictures.TryRemove(url, out _);
            return null;
        }
    }
}
