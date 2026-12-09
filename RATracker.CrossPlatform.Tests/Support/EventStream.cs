using System.Text.Json;
using System.Threading.Channels;

namespace RATracker.Tests.Support;

/// <summary>
/// An overlay page's view of the host: its /events stream over real HTTP, read in the background.
/// <see cref="Next"/> waits for an event; <see cref="History"/> keeps every event received, in order.
/// </summary>
public sealed class EventStream : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly HttpClient _http = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<(string Type, JsonElement Data)> _events = Channel.CreateUnbounded<(string, JsonElement)>();
    private readonly List<(string Type, JsonElement Data)> _history = new();
    private Task _reader = Task.CompletedTask;

    public static async Task<EventStream> OpenAsync(Uri host)
    {
        EventStream stream = new();
        HttpResponseMessage response = await stream._http.GetAsync(new Uri(host, "events"), HttpCompletionOption.ResponseHeadersRead, stream._stop.Token);
        response.EnsureSuccessStatusCode();
        stream._reader = stream.ReadAsync(response);
        return stream;
    }

    /// <summary>Every event received so far: (type, data).</summary>
    public IReadOnlyList<(string Type, JsonElement Data)> History
    {
        get
        {
            lock (_history)
            {
                return _history.ToList();
            }
        }
    }

    /// <summary>
    /// The next event of this type that matches, skipping others; fails after 10 seconds, listing what came.
    /// </summary>
    public async Task<JsonElement> Next(string type, Func<JsonElement, bool>? match = null, string? what = null)
    {
        List<string> skipped = new();
        using CancellationTokenSource timeout = new(Patience);
        try
        {
            while (true)
            {
                (string Type, JsonElement Data) e = await _events.Reader.ReadAsync(timeout.Token);
                if (e.Type == type && (match == null || match(e.Data)))
                {
                    return e.Data;
                }
                skipped.Add(e.Type + " " + e.Data.GetRawText());
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"No '{type}' event{(what == null ? "" : " with " + what)} in {Patience.TotalSeconds} s. Got:\n" + string.Join("\n", skipped.TakeLast(15)));
        }
        catch (ChannelClosedException)
        {
            throw new EndOfStreamException($"The event stream ended before a '{type}' event{(what == null ? "" : " with " + what)}.");
        }
    }

    private async Task ReadAsync(HttpResponseMessage response)
    {
        try
        {
            using (response)
            using (StreamReader reader = new(await response.Content.ReadAsStreamAsync(_stop.Token)))
            {
                string? type = null;
                while (await reader.ReadLineAsync(_stop.Token) is string line)
                {
                    if (line.StartsWith("event: ", StringComparison.Ordinal))
                    {
                        type = line["event: ".Length..];
                    }
                    else if (line.StartsWith("data: ", StringComparison.Ordinal) && type != null)
                    {
                        JsonElement data = JsonDocument.Parse(line["data: ".Length..]).RootElement.Clone();
                        lock (_history)
                        {
                            _history.Add((type, data));
                        }
                        _events.Writer.TryWrite((type, data));
                        type = null;
                    }
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or HttpRequestException)
        {
            // Closed by DisposeAsync, or the host stopped.
        }
        finally
        {
            _events.Writer.TryComplete();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _reader;
        _http.Dispose();
        _stop.Dispose();
    }
}
