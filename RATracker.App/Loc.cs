using Avalonia.Data;
using RATracker.Core.Localization;

namespace RATracker.App;

/// <summary>
/// A translated string in XAML, <c>Text="{app:Loc Dash_CurrentGame}"</c>, as the WPF app's loc:Loc: a binding to
/// <see cref="LocalizationService"/>'s indexer, so a new language re-reads every string in place. The keys are the rows
/// of RATracker.Core/Localization/translations.tsv.
/// </summary>
public sealed class LocExtension(string key)
{
    /// <summary>Text around the string, <c>Format='▶ {0}'</c>.</summary>
    public string? Format { get; set; }

    public BindingBase ProvideValue(IServiceProvider _) =>
        new ReflectionBinding($"[{key}]") { Source = LocalizationService.Instance, Mode = BindingMode.OneWay, StringFormat = Format };
}
