using Avalonia.Headless.NUnit;
using RATracker.App;
using RATracker.Core.Localization;
using RATracker.Tests.Support;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

namespace RATracker.Tests.Desktop;

/// <summary>
/// The General Settings tab's logic: the WPF app's keys, and the V2 test against the fake RetroAchievements. On the UI
/// thread, as a new language updates the windows' strings.
/// </summary>
[TestFixture, NonParallelizable]
public class GeneralSettingsTests
{
    private (bool AutoStart, bool Logging, bool Update, bool Prereleases, string Refocus, string Language) _saved;
    private string _key = "";
    private int _languageChanges;
    private GeneralSettings _general = null!;

    private static AppSettings Settings => SettingsService.Instance.Settings;

    [SetUp]
    public void SetUp()
    {
        _saved = (Settings.AutoStart, Settings.EnableApiLogging, Settings.AutoUpdateEnabled, Settings.UpdateToPrereleases,
            Settings.RefocusBehavior, Settings.Language);
        _languageChanges = 0;
        _general = new GeneralSettings(SettingsService.Instance, () => _key, () => _languageChanges++);
    }

    [TearDown]
    public void TearDown()
    {
        (Settings.AutoStart, Settings.EnableApiLogging, Settings.AutoUpdateEnabled, Settings.UpdateToPrereleases,
            Settings.RefocusBehavior, Settings.Language) = _saved;
        LocalizationService.Instance.SetLanguage(Settings.Language);
        Environment.SetEnvironmentVariable("RATRACKER_RA_SERVER", null);
    }

    [AvaloniaTest]
    public void TheChecks_AreSavedInTheWpfAppsKeys()
    {
        (_general.AutoStart, _general.ApiLogging, _general.AutoUpdate, _general.Prereleases) = (true, true, false, true);

        Assert.That((Settings.AutoStart, Settings.EnableApiLogging, Settings.AutoUpdateEnabled, Settings.UpdateToPrereleases),
            Is.EqualTo((true, true, false, true)));
    }

    [AvaloniaTest]
    public void Refocus_OffersNextFirstPreviousLast_NeverRandom_AndSavesTheTrackersName()
    {
        Assert.That(GeneralSettings.RefocusChoices.Select(c => c.Value), Is.EqualTo(new[]
        {
            RefocusBehaviorEnum.GO_TO_NEXT, RefocusBehaviorEnum.GO_TO_FIRST, RefocusBehaviorEnum.GO_TO_PREVIOUS, RefocusBehaviorEnum.GO_TO_LAST,
        }));
        Settings.RefocusBehavior = "GO_TO_NEXT";
        Assert.That(_general.Refocus.Value, Is.EqualTo(RefocusBehaviorEnum.GO_TO_NEXT));

        _general.Refocus = GeneralSettings.RefocusChoices[3];

        Assert.That(Settings.RefocusBehavior, Is.EqualTo("GO_TO_LAST"));
    }

    [AvaloniaTest]
    public void ASavedRandom_ShowsAsNext_AsTheTrackerTreatsIt()
    {
        Settings.RefocusBehavior = "GO_TO_RANDOM"; // the WPF app's

        Assert.That(_general.Refocus.Value, Is.EqualTo(RefocusBehaviorEnum.GO_TO_NEXT));
    }

    [AvaloniaTest]
    public void ALanguage_AppliesAtOnce_AndIsSaved()
    {
        Assert.That(_general.Languages.Select(l => l.Code), Is.EqualTo(new[] { "", "en", "de", "pt", "es", "fr", "it", "nl", "pl" }));

        _general.Language = _general.Languages.Single(l => l.Code == "de");

        Assert.That(Settings.Language, Is.EqualTo("de"));
        Assert.That(LocalizationService.Get("Dash_NoGameLoaded"), Is.EqualTo("Kein Spiel geladen"));
        Assert.That(_languageChanges, Is.EqualTo(1));

        _general.Language = null!; // what the picker sends while its list changes
        Assert.That(Settings.Language, Is.EqualTo("de"));
    }

    [AvaloniaTest]
    public async Task TheV2Test_SaysOk_ForAGoodKey_AndShowsTheRefusalOfABadOne()
    {
        using FakeRa ra = new();
        Environment.SetEnvironmentVariable("RATRACKER_RA_SERVER", ra.Url);

        await _general.TestV2Command.ExecuteAsync(null);
        Assert.That((_general.V2Result, _general.V2Failed), Is.EqualTo(("No Web API key: enter it on the Dashboard first.", true)));

        _key = FakeRa.ApiKey;
        await _general.TestV2Command.ExecuteAsync(null);
        Assert.That(_general.V2Result, Does.StartWith("OK (").And.Contains("Got 1 system(s)"));
        Assert.That((_general.V2Ok, _general.V2Failed), Is.EqualTo((true, false)));

        _key = "wrong-key";
        await _general.TestV2Command.ExecuteAsync(null);
        Assert.That(_general.V2Result, Does.StartWith("HTTP 401"));
        Assert.That((_general.V2Ok, _general.V2Failed), Is.EqualTo((false, true)));
        Assert.That(ra.Unrecognised, Is.Empty);
        Assert.That(ra.CallsTo("/v2/systems?page[size]=1"), Is.EqualTo(2));
    }
}
