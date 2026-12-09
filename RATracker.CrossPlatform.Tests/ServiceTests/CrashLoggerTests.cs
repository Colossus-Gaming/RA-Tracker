using RATracker.WPF.Services;

namespace RATracker.Tests.ServiceTests;

/// <summary>
/// Crash logging is the only diagnostic a Production build produces — the developer tooling is
/// compiled out of Release — so it needs to actually write, and it must never throw while doing so.
/// </summary>
[TestFixture]
public class CrashLoggerTests
{
    private static string TodayLogPath =>
        Path.Combine(CrashLogger.LogDirectory, $"crash-{DateTime.Now:yyyyMMdd}.log");

    [Test]
    public void Write_CreatesLogFileContainingTheExceptionDetail()
    {
        var marker = $"marker-{Guid.NewGuid():N}";
        var exception = new InvalidOperationException(marker);

        CrashLogger.Write("UnitTest", exception);

        Assert.That(File.Exists(TodayLogPath), Is.True, "A crash log should have been written");

        var contents = ReadShared(TodayLogPath);
        Assert.Multiple(() =>
        {
            Assert.That(contents, Does.Contain(marker), "The exception message should be recorded");
            Assert.That(contents, Does.Contain(nameof(InvalidOperationException)), "The exception type should be recorded");
            Assert.That(contents, Does.Contain("UnitTest"), "The reported source should be recorded");
        });
    }

    [Test]
    public void Write_RecordsTheInnerExceptionChain()
    {
        var innerMarker = $"inner-{Guid.NewGuid():N}";
        var exception = new ApplicationException("outer", new InvalidOperationException(innerMarker));

        CrashLogger.Write("UnitTest", exception);

        Assert.That(ReadShared(TodayLogPath), Does.Contain(innerMarker),
            "Inner exceptions carry the real cause and must be logged too");
    }

    [Test]
    public void Write_WithNullException_DoesNotThrow()
    {
        // The handlers pass ExceptionObject as Exception?, which can be null.
        Assert.DoesNotThrow(() => CrashLogger.Write("UnitTest", null));
    }

    private static string TodayDiagPath =>
        Path.Combine(CrashLogger.LogDirectory, $"diag-{DateTime.Now:yyyyMMdd}.log");

    /// <summary>
    /// The diagnostic trace is the only per-request log that survives a Release build, so it has to
    /// stay silent by default (no disk churn for ordinary users) and actually write once enabled.
    /// </summary>
    [Test]
    public void WriteDiagnostic_WritesNothingUntilEnabled()
    {
        var marker = $"disabled-{Guid.NewGuid():N}";
        var before = File.Exists(TodayDiagPath) ? ReadShared(TodayDiagPath) : string.Empty;

        CrashLogger.DiagnosticsEnabled = false;
        CrashLogger.WriteDiagnostic("test", marker);

        var after = File.Exists(TodayDiagPath) ? ReadShared(TodayDiagPath) : string.Empty;
        Assert.That(after, Is.EqualTo(before), "Diagnostics must be opt-in");
        Assert.That(after, Does.Not.Contain(marker));
    }

    [Test]
    public void WriteDiagnostic_RecordsCategoryAndMessageWhenEnabled()
    {
        var marker = $"enabled-{Guid.NewGuid():N}";

        CrashLogger.DiagnosticsEnabled = true;
        try
        {
            CrashLogger.WriteDiagnostic("poll", marker);
        }
        finally
        {
            CrashLogger.DiagnosticsEnabled = false;
        }

        var contents = ReadShared(TodayDiagPath);
        Assert.Multiple(() =>
        {
            Assert.That(contents, Does.Contain(marker), "The message should reach disk");
            Assert.That(contents, Does.Contain("[poll]"), "The category tags which subsystem spoke");
        });
    }

    /// <summary>
    /// Testers open this file in Notepad and paste it into Discord, where the default Windows
    /// encoding renders a UTF-8 em-dash as "a-tilde-euro-mdash". Log lines are full of them because
    /// the source strings use typographic punctuation, so the writer flattens to ASCII.
    /// </summary>
    [Test]
    public void WriteDiagnostic_FlattensTypographicPunctuationToAscii()
    {
        var marker = Guid.NewGuid().ToString("N");

        CrashLogger.DiagnosticsEnabled = true;
        try
        {
            CrashLogger.WriteDiagnostic("test", $"{marker} poll success — count… “quoted”");
        }
        finally
        {
            CrashLogger.DiagnosticsEnabled = false;
        }

        var line = ReadShared(TodayDiagPath)
            .Split('\n')
            .Last(l => l.Contains(marker));

        Assert.Multiple(() =>
        {
            Assert.That(line, Does.Contain("poll success - count... \"quoted\""));
            Assert.That(line.Any(c => c > '~'), Is.False, "No character should survive above plain ASCII");
        });
    }

    /// <summary>Reads with sharing, since the logger may still hold the file briefly.</summary>
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
