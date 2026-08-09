using System.IO;
using System.Text;

namespace RATracker.WPF.Services;

/// <summary>
/// Writes unhandled exceptions — and, when the user opts in, a diagnostic trace — to a file on disk
/// in every build configuration.
///
/// <para>The developer diagnostics (<c>--log-to-file</c> and the probe commands) are compiled out of
/// Release, which means a Production build otherwise routes <c>Debug.WriteLine</c> nowhere and a
/// tester hitting a problem has nothing to send back. Crash reporting is always on and stays quiet
/// during normal use; the diagnostic trace is off until <see cref="DiagnosticsEnabled"/> is set, and
/// goes to a separate <c>diag-*.log</c> so the crash log keeps its signal.</para>
///
/// <para>Every method swallows its own failures: a logger that throws while reporting a crash would
/// turn a recoverable error into a fatal one.</para>
/// </summary>
public static class CrashLogger
{
    private const int MaxRetainedFiles = 10;
    private const long MaxFileBytes = 2 * 1024 * 1024; // 2 MB

    private static readonly object Gate = new();

    /// <summary>
    /// Whether <see cref="WriteDiagnostic"/> writes anything. Driven by the "Enable API request
    /// logging" setting. Off by default so normal runs touch no extra disk.
    /// </summary>
    public static bool DiagnosticsEnabled { get; set; }

    /// <summary>
    /// Appends a line to today's diagnostic log when <see cref="DiagnosticsEnabled"/> is set.
    ///
    /// <para>This is the only trace that survives a Release build, so it is what a tester can
    /// actually send back. Keep messages short and factual — HTTP status, endpoint, decision taken.
    /// Never log the API key, the password, or session cookies.</para>
    /// </summary>
    /// <param name="category">Short subsystem tag, e.g. "poll", "v2", "v1", "auth".</param>
    /// <param name="message">What happened. One line.</param>
    public static void WriteDiagnostic(string category, string message)
    {
        if (!DiagnosticsEnabled) return;

        try
        {
            Append($"{DateTime.Now:HH:mm:ss.fff}  [{category}] {ToAscii(message)}{Environment.NewLine}", "diag");
        }
        catch
        {
            // Diagnostics must never take the app down.
        }
    }

    /// <summary>
    /// Flattens a message to plain ASCII.
    /// </summary>
    /// <remarks>
    /// These files are written as UTF-8 but get opened in Notepad and pasted into Discord, where the
    /// default Windows encoding turns an em-dash into "â€”". Log lines are full of them because the
    /// source strings use typographic punctuation, so normalise here rather than police every call
    /// site. Common punctuation is transliterated; anything else becomes '?'.
    /// </remarks>
    private static string ToAscii(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            builder.Append(ch switch
            {
                '—' or '–' or '−' => "-",      // em/en dash, minus
                '‘' or '’' => "'",                   // curly single quotes
                '“' or '”' => "\"",                  // curly double quotes
                '…' => "...",                             // ellipsis
                ' ' => " ",                               // non-breaking space
                _ => ch <= '~' && ch >= ' ' || ch == '\t' ? ch.ToString() : ch < ' ' ? "" : "?"
            });
        }

        return builder.ToString();
    }

    /// <summary>
    /// Folder holding the crash logs. Lives beside settings.json, outside the install directory, so
    /// it survives updates and is somewhere a tester can be pointed at.
    /// </summary>
    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "RATracker",
        "logs");

    /// <summary>
    /// Appends an exception (and its full inner-exception chain) to today's crash log.
    /// </summary>
    public static void Write(string source, Exception? exception)
    {
        try
        {
            var report = new StringBuilder();
            // Plain ASCII only: this file gets opened in whatever editor a tester has and pasted
            // into a bug report, and non-ASCII separators come back as mojibake under the default
            // Windows encoding.
            report.Append("=== ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
                  .Append("  ").Append(source).AppendLine(" ===");
            report.Append("app ").Append(AppVersion).Append("   os ").AppendLine(Environment.OSVersion.VersionString);

            if (exception == null)
            {
                report.AppendLine("(no exception object supplied)");
            }
            else
            {
                var current = exception;
                var depth = 0;
                while (current != null)
                {
                    report.Append("[").Append(depth).Append("] ")
                          .Append(current.GetType().FullName).Append(": ").AppendLine(current.Message);
                    if (!string.IsNullOrWhiteSpace(current.StackTrace))
                    {
                        report.AppendLine(current.StackTrace);
                    }
                    current = current.InnerException;
                    depth++;
                }
            }

            report.AppendLine();
            Append(report.ToString(), "crash");
        }
        catch
        {
            // Reporting a crash must never itself crash the app.
        }
    }

    /// <summary>Current assembly version, used to tie a report to a specific build.</summary>
    private static string AppVersion =>
        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";

    private static void Append(string text, string prefix)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(LogDirectory);

            var path = Path.Combine(LogDirectory, $"{prefix}-{DateTime.Now:yyyyMMdd}.log");

            // A crash loop — or a poll loop failing every 30s — can write the same failure thousands
            // of times; cap the file rather than let it fill the user's disk.
            if (File.Exists(path) && new FileInfo(path).Length > MaxFileBytes) return;

            File.AppendAllText(path, text);
            Prune(prefix);
        }
    }

    /// <summary>Keeps only the newest few logs so the folder can't grow unbounded.</summary>
    private static void Prune(string prefix)
    {
        try
        {
            var stale = new DirectoryInfo(LogDirectory)
                .GetFiles($"{prefix}-*.log")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(MaxRetainedFiles);

            foreach (var file in stale) file.Delete();
        }
        catch
        {
            // Pruning is best effort.
        }
    }
}
