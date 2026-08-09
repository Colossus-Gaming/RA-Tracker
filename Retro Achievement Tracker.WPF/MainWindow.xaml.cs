using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Core;
using RATracker.WPF.Http.V2;
using RATracker.WPF.Services;
using RATracker.WPF.ViewModels;
using RATracker.WPF.Views;

namespace RATracker.WPF;

/// <summary>
/// Main control panel for the Retro Achievement Tracker WPF application.
/// Handles window lifecycle, settings persistence, and overlay management.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private FocusOverlay? _focusOverlay;
    private AlertsOverlay? _alertsOverlay;
    private UserInfoOverlay? _userInfoOverlay;
    private GameInfoOverlay? _gameInfoOverlay;
    private GameProgressOverlay? _gameProgressOverlay;
    private RecentUnlocksOverlay? _recentUnlocksOverlay;
    private RelatedMediaOverlay? _relatedMediaOverlay;
    private AchievementListOverlay? _achievementListOverlay;
    private bool _isInitializingFocusSettings;
    private bool _isRestoringPassword;
    private bool _isNavigating;
    private Grid? _currentPage;
    private bool _guidesWebViewReady;
    private long _lastGuidesGameId;

    public MainWindow()
    {
        try
        {
            InitializeComponent();

            // loadSampleData: false — the dashboard stays empty until the first real poll
            // populates it from the API, so no demo/placeholder data is ever shown.
            _viewModel = new MainViewModel(loadSampleData: false);
            DataContext = _viewModel;

            // Subscribe to overlay requests
            _viewModel.FocusOverlayRequested += OnFocusOverlayRequested;
            _viewModel.AlertsOverlayRequested += OnAlertsOverlayRequested;
            _viewModel.UserInfoOverlayRequested += OnUserInfoOverlayRequested;
            _viewModel.GameInfoOverlayRequested += OnGameInfoOverlayRequested;
            _viewModel.GameProgressOverlayRequested += OnGameProgressOverlayRequested;
            _viewModel.RecentUnlocksOverlayRequested += OnRecentUnlocksOverlayRequested;
            _viewModel.RelatedMediaOverlayRequested += OnRelatedMediaOverlayRequested;
            _viewModel.AchievementListOverlayRequested += OnAchievementListOverlayRequested;
            _viewModel.AchievementUnlocked += OnAchievementUnlocked;
            _viewModel.GameMastered += OnGameMastered;
            _viewModel.FocusChanged += OnFocusChanged;
            _viewModel.TimezoneChanged += OnTimezoneChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.LoginRequired += OnLoginRequired;
            _viewModel.PollingStarted += OnPollingStarted;

            // Initialize focus settings sliders after component initialization
            Loaded += MainWindow_Loaded;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"MainWindow constructor error: {ex}");
            System.Diagnostics.Debug.WriteLine($"Inner exception: {ex.InnerException}");
            System.Diagnostics.Debug.WriteLine($"Inner inner exception: {ex.InnerException?.InnerException}");
            throw;
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Restore API key to password box (PasswordBox doesn't support binding)
        RestorePasswordToPasswordBox();

        // Initialize slider values from default ViewModel values for all overlays
        InitializeFocusSettingsFromOverlay();
        InitializeUserInfoSettingsFromOverlay();
        InitializeGameInfoSettingsFromOverlay();
        InitializeGameProgressSettingsFromOverlay();
        InitializeRecentUnlocksSettingsFromOverlay();
        InitializeAchievementListSettingsFromOverlay();
        InitializeRelatedMediaSettingsFromOverlay();

        // Handle auto-start if enabled
        await HandleAutoStartAsync();
    }

    /// <summary>
    /// Restores the saved API key to the password box.
    /// PasswordBox doesn't support data binding for security reasons,
    /// so we must set it manually.
    /// </summary>
    private void RestorePasswordToPasswordBox()
    {
        _isRestoringPassword = true;
        try
        {
            // The ViewModel already loaded the password (environment variable override or settings file).
            // Fall back to the settings file directly if the ViewModel has none.
            var savedPassword = !string.IsNullOrEmpty(_viewModel.Password)
                ? _viewModel.Password
                : SettingsService.Instance.GetPassword();
            if (!string.IsNullOrEmpty(savedPassword))
            {
                PasswordBox.Password = savedPassword;
                _viewModel.Password = savedPassword;
                System.Diagnostics.Debug.WriteLine("[MainWindow] Restored password to password box");
            }

            // Same treatment for the API key: the ViewModel loads it from settings, but a PasswordBox
            // cannot be bound, so the stored value has to be pushed into the control by hand or the
            // box looks empty and the user re-enters a key they already saved.
            if (!string.IsNullOrEmpty(_viewModel.ApiKey))
            {
                ApiKeyBox.Password = _viewModel.ApiKey;
                System.Diagnostics.Debug.WriteLine("[MainWindow] Restored API key to key box");
            }
        }
        finally
        {
            _isRestoringPassword = false;
        }
    }

    /// <summary>
    /// Handles auto-start functionality if enabled in settings.
    /// </summary>
    private async Task HandleAutoStartAsync()
    {
        // Fire-and-forget update check. Runs alongside startup rather than gating it, and anything
        // it finds is staged for the next close rather than applied now.
        _viewModel.StartUpdateCheck();

        if (_viewModel.AutoStart && _viewModel.CanStart)
        {
            System.Diagnostics.Debug.WriteLine("[MainWindow] Auto-start enabled, starting polling...");

            // Small delay to let the UI fully render
            await Task.Delay(500);

            // Execute the start command. Overlays are auto-launched via the
            // PollingStarted event (OnPollingStarted), covering both manual and auto start.
            if (_viewModel.StartCommand.CanExecute(null))
            {
                _viewModel.StartCommand.Execute(null);
            }
        }
    }

    /// <summary>
    /// Auto-launches the configured overlay windows whenever polling begins
    /// (manual Start button or auto-start on launch).
    /// </summary>
    private void OnPollingStarted(object? sender, EventArgs e)
    {
        AutoLaunchOverlays();
    }

    /// <summary>
    /// Opens overlay windows that are configured for auto-launch.
    /// </summary>
    private void AutoLaunchOverlays()
    {
        if (_viewModel.AutoLaunchFocus)
        {
            _viewModel.OpenFocusOverlayCommand.Execute(null);
        }

        if (_viewModel.AutoLaunchAlerts)
        {
            _viewModel.OpenAlertsOverlayCommand.Execute(null);
        }

        if (_viewModel.AutoLaunchUserInfo)
        {
            _viewModel.OpenUserInfoOverlayCommand.Execute(null);
        }

        if (_viewModel.AutoLaunchGameInfo)
        {
            _viewModel.OpenGameInfoOverlayCommand.Execute(null);
        }

        if (_viewModel.AutoLaunchGameProgress)
        {
            _viewModel.OpenGameProgressOverlayCommand.Execute(null);
        }

        if (_viewModel.AutoLaunchRecentUnlocks)
        {
            _viewModel.OpenRecentUnlocksOverlayCommand.Execute(null);
        }

        if (_viewModel.AutoLaunchRelatedMedia)
        {
            _viewModel.OpenRelatedMediaOverlayCommand.Execute(null);
        }

        if (_viewModel.AutoLaunchAchievementList)
        {
            _viewModel.OpenAchievementListOverlayCommand.Execute(null);
        }
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        // Don't update ViewModel when we're restoring the saved value
        if (_isRestoringPassword) return;

        if (sender is PasswordBox passwordBox)
        {
            _viewModel.Password = passwordBox.Password;
        }
    }

    private void ApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_isRestoringPassword) return;

        if (sender is PasswordBox apiKeyBox)
        {
            // Trimmed because this value is almost always pasted, and a trailing space or newline
            // rides along invisibly and produces a 401 that looks like a wrong key.
            _viewModel.ApiKey = apiKeyBox.Password.Trim();
        }
    }

    #region Focus Layout Settings

    /// <summary>
    /// Initializes the Focus settings sliders with values from the FocusOverlay ViewModel.
    /// </summary>
    private void InitializeFocusSettingsFromOverlay()
    {
        _isInitializingFocusSettings = true;

        // Ensure overlay exists to get default values
        EnsureFocusOverlayExists();
        var vm = _focusOverlay!.ViewModel;

        // Window size
        FocusWidthSlider.Value = vm.WindowWidth;
        FocusHeightSlider.Value = vm.WindowHeight;

        // Badge settings
        BadgeSizeSlider.Value = vm.BadgeSize;
        BadgeCornerSlider.Value = vm.BadgeCornerRadius;

        // Container settings
        ContainerCornerSlider.Value = vm.ContainerCornerRadius;
        ContainerMarginSlider.Value = vm.ContainerMargin;
        ContentSpacingSlider.Value = vm.ContentSpacing;

        // Element visibility
        ShowBadgeCheckBox.IsChecked = vm.ShowBadge;
        ShowTitleCheckBox.IsChecked = vm.ShowTitle;
        ShowLineCheckBox.IsChecked = vm.ShowLine;
        ShowPointsCheckBox.IsChecked = vm.ShowPoints;
        ShowDescriptionCheckBox.IsChecked = vm.ShowDescription;

        // Font sizes
        TitleFontSizeSlider.Value = vm.TitleFontSize;
        PointsFontSizeSlider.Value = vm.PointsFontSize;
        DescriptionFontSizeSlider.Value = vm.DescriptionFontSize;
        MasteryFontSizeSlider.Value = vm.MasteryInfoFontSize;

        // Line settings
        LineHeightSlider.Value = vm.LineHeight;
        LineMarginSlider.Value = vm.LineMargin;

        _isInitializingFocusSettings = false;
    }

    /// <summary>
    /// Handles slider value changes for Focus layout settings.
    /// </summary>
    private void FocusLayoutSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingFocusSettings || _focusOverlay == null) return;

        var vm = _focusOverlay.ViewModel;

        // Update the appropriate property based on which slider changed
        if (sender == FocusWidthSlider)
            vm.WindowWidth = e.NewValue;
        else if (sender == FocusHeightSlider)
            vm.WindowHeight = e.NewValue;
        else if (sender == BadgeSizeSlider)
            vm.BadgeSize = e.NewValue;
        else if (sender == BadgeCornerSlider)
            vm.BadgeCornerRadius = e.NewValue;
        else if (sender == ContainerCornerSlider)
            vm.ContainerCornerRadius = e.NewValue;
        else if (sender == ContainerMarginSlider)
            vm.ContainerMargin = e.NewValue;
        else if (sender == ContentSpacingSlider)
            vm.ContentSpacing = e.NewValue;
        else if (sender == TitleFontSizeSlider)
            vm.TitleFontSize = e.NewValue;
        else if (sender == PointsFontSizeSlider)
            vm.PointsFontSize = e.NewValue;
        else if (sender == DescriptionFontSizeSlider)
            vm.DescriptionFontSize = e.NewValue;
        else if (sender == MasteryFontSizeSlider)
            vm.MasteryInfoFontSize = e.NewValue;
        else if (sender == LineHeightSlider)
            vm.LineHeight = e.NewValue;
        else if (sender == LineMarginSlider)
            vm.LineMargin = e.NewValue;
    }

    /// <summary>
    /// Handles checkbox changes for Focus element visibility.
    /// </summary>
    private void FocusVisibilityCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingFocusSettings || _focusOverlay == null) return;

        var vm = _focusOverlay.ViewModel;

        if (sender == ShowBadgeCheckBox)
            vm.ShowBadge = ShowBadgeCheckBox.IsChecked ?? true;
        else if (sender == ShowTitleCheckBox)
            vm.ShowTitle = ShowTitleCheckBox.IsChecked ?? true;
        else if (sender == ShowLineCheckBox)
            vm.ShowLine = ShowLineCheckBox.IsChecked ?? true;
        else if (sender == ShowPointsCheckBox)
            vm.ShowPoints = ShowPointsCheckBox.IsChecked ?? true;
        else if (sender == ShowDescriptionCheckBox)
            vm.ShowDescription = ShowDescriptionCheckBox.IsChecked ?? true;
    }

    /// <summary>
    /// Resets all Focus layout settings to defaults.
    /// </summary>
    private void ResetFocusLayoutButton_Click(object sender, RoutedEventArgs e)
    {
        EnsureFocusOverlayExists();
        _focusOverlay!.ViewModel.ResetLayoutToDefaults();
        InitializeFocusSettingsFromOverlay();
    }

    #endregion

    #region User Info Layout Settings

    private bool _isInitializingUserInfoSettings;

    private void InitializeUserInfoSettingsFromOverlay()
    {
        _isInitializingUserInfoSettings = true;

        EnsureUserInfoOverlayExists();
        var vm = _userInfoOverlay!.ViewModel;

        UserInfoWidthSlider.Value = vm.WindowWidth;
        UserInfoHeightSlider.Value = vm.WindowHeight;
        UserInfoLabelFontSizeSlider.Value = vm.LabelFontSize;
        UserInfoValueFontSizeSlider.Value = vm.ValueFontSize;
        UserInfoShowRankCheckBox.IsChecked = vm.ShowRank;
        UserInfoShowPointsCheckBox.IsChecked = vm.ShowPoints;
        UserInfoShowTruePointsCheckBox.IsChecked = vm.ShowTruePoints;
        UserInfoShowRatioCheckBox.IsChecked = vm.ShowRatio;

        _isInitializingUserInfoSettings = false;
    }

    private void UserInfoLayoutSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingUserInfoSettings || _userInfoOverlay == null) return;

        var vm = _userInfoOverlay.ViewModel;

        if (sender == UserInfoWidthSlider)
            vm.WindowWidth = e.NewValue;
        else if (sender == UserInfoHeightSlider)
            vm.WindowHeight = e.NewValue;
        else if (sender == UserInfoLabelFontSizeSlider)
            vm.LabelFontSize = e.NewValue;
        else if (sender == UserInfoValueFontSizeSlider)
            vm.ValueFontSize = e.NewValue;
    }

    #region Language

    private bool _isInitializingLanguage;

    /// <summary>
    /// Fills the language dropdown and selects the saved language. Called when the General Settings
    /// page is opened.
    /// </summary>
    private void InitializeLanguageSetting()
    {
        _isInitializingLanguage = true;
        try
        {
            if (LanguageComboBox.Items.Count == 0)
            {
                foreach (var language in RATracker.Core.Localization.LocalizationService.AvailableLanguages)
                {
                    LanguageComboBox.Items.Add(language);
                }
            }

            var saved = SettingsService.Instance.Settings.Language ?? string.Empty;
            LanguageComboBox.SelectedItem = RATracker.Core.Localization.LocalizationService.AvailableLanguages
                .FirstOrDefault(l => string.Equals(l.Code, saved, StringComparison.OrdinalIgnoreCase))
                ?? RATracker.Core.Localization.LocalizationService.AvailableLanguages[0];
        }
        finally
        {
            _isInitializingLanguage = false;
        }
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingLanguage) return;
        if (LanguageComboBox.SelectedItem is not RATracker.Core.Localization.LanguageOption selected) return;

        SettingsService.Instance.Settings.Language = selected.Code;
        SettingsService.Instance.ScheduleSave();

        // Raises PropertyChanged for the indexer, so every bound string updates in place.
        RATracker.Core.Localization.LocalizationService.Instance.SetLanguage(selected.Code);
    }

    #endregion

    #region Alert container shape settings

    private bool _isInitializingAlertLayoutSettings;

    /// <summary>
    /// Populates the container-shape controls from persisted settings.
    /// </summary>
    private void InitializeAlertLayoutSettings()
    {
        _isInitializingAlertLayoutSettings = true;
        try
        {
            if (AlertBadgePlacementComboBox.Items.Count == 0)
            {
                foreach (var name in Enum.GetNames<BadgePlacement>())
                {
                    AlertBadgePlacementComboBox.Items.Add(name);
                }
            }

            var s = SettingsService.Instance.Settings;
            var inv = CultureInfo.InvariantCulture;

            AlertWidthTextBox.Text = s.AlertNotificationWidth.ToString(inv);
            AlertHeightTextBox.Text = s.AlertNotificationHeight.ToString(inv);
            AlertPaddingTextBox.Text = s.AlertContainerPadding.ToString(inv);
            AlertCornerRadiusTextBox.Text = s.AlertContainerCornerRadius.ToString(inv);
            AlertBadgeSizeTextBox.Text = s.AlertBadgeSize.ToString(inv);
            AlertBadgeRadiusTextBox.Text = s.AlertBadgeCornerRadius.ToString(inv);
            AlertContentSpacingTextBox.Text = s.AlertContentSpacing.ToString(inv);
            AlertBadgePlacementComboBox.SelectedItem =
                Enum.TryParse<BadgePlacement>(s.AlertBadgePlacement, ignoreCase: true, out var placement)
                    ? placement.ToString()
                    : nameof(BadgePlacement.Left);
        }
        finally
        {
            _isInitializingAlertLayoutSettings = false;
        }
    }

    private void AlertLayoutSetting_Changed(object sender, RoutedEventArgs e) => ApplyAlertLayoutSettings();

    private void AlertLayoutSetting_Changed(object sender, SelectionChangedEventArgs e) => ApplyAlertLayoutSettings();

    /// <summary>
    /// Reads the container-shape controls into settings and pushes them onto a live overlay so the
    /// next test alert shows the new shape without a restart.
    /// </summary>
    private void ApplyAlertLayoutSettings()
    {
        if (_isInitializingAlertLayoutSettings) return;

        var s = SettingsService.Instance.Settings;
        var inv = CultureInfo.InvariantCulture;

        double Dbl(TextBox box, double fallback)
            => double.TryParse(box.Text, NumberStyles.Float, inv, out var v) && v >= 0 ? v : fallback;

        s.AlertNotificationWidth = Dbl(AlertWidthTextBox, s.AlertNotificationWidth);
        s.AlertNotificationHeight = Dbl(AlertHeightTextBox, s.AlertNotificationHeight);
        s.AlertContainerPadding = Dbl(AlertPaddingTextBox, s.AlertContainerPadding);
        s.AlertContainerCornerRadius = Dbl(AlertCornerRadiusTextBox, s.AlertContainerCornerRadius);
        s.AlertBadgeSize = Dbl(AlertBadgeSizeTextBox, s.AlertBadgeSize);
        s.AlertBadgeCornerRadius = Dbl(AlertBadgeRadiusTextBox, s.AlertBadgeCornerRadius);
        s.AlertContentSpacing = Dbl(AlertContentSpacingTextBox, s.AlertContentSpacing);
        s.AlertBadgePlacement = AlertBadgePlacementComboBox.SelectedItem as string ?? s.AlertBadgePlacement;

        SettingsService.Instance.ScheduleSave();
        _alertsOverlay?.ViewModel.LoadAlertLayoutSettings();
    }

    /// <summary>
    /// Toggles the Alerts overlay's layout-edit mode, opening the overlay first if it isn't up.
    /// </summary>
    private async void ToggleAlertEditMode_Click(object sender, RoutedEventArgs e)
    {
        EnsureAlertsOverlayExists();

        if (!_alertsOverlay!.IsVisible)
            _alertsOverlay.Show();

        if (_alertsOverlay.IsEditMode)
        {
            await _alertsOverlay.ExitEditModeAsync();
            SetAlertEditModeLabel("Alerts_EditLayout");
            // Editing writes straight to settings, so pull the new values back into the controls.
            InitializeAlertLayoutSettings();
            InitializeCustomAlertSettings();
        }
        else
        {
            _alertsOverlay.Activate();
            await _alertsOverlay.EnterEditModeAsync();
            SetAlertEditModeLabel("Alerts_DoneEditing");
        }
    }

    /// <summary>
    /// Re-points the edit-mode button at a different resource key.
    /// </summary>
    /// <remarks>
    /// Assigning Content directly would work once and then permanently break the
    /// XAML binding, leaving this the one button that stops following the language
    /// setting. Swapping the binding keeps it live in both states.
    /// </remarks>
    private void SetAlertEditModeLabel(string key) =>
        AlertEditModeButton.SetBinding(ContentControl.ContentProperty,
            new Binding($"[{key}]")
            {
                Source = RATracker.Core.Localization.LocalizationService.Instance,
                Mode = BindingMode.OneWay
            });

    private void ResetAlertLayout_Click(object sender, RoutedEventArgs e)
    {
        EnsureAlertsOverlayExists();
        _alertsOverlay!.ViewModel.ResetAlertLayoutToDefaults();
        InitializeAlertLayoutSettings();
    }

    #endregion

    #region Custom Video Alerts settings

    private bool _isInitializingCustomAlertSettings;

    /// <summary>
    /// Populates the custom-alert controls from persisted settings. Safe to call repeatedly.
    /// </summary>
    private void InitializeCustomAlertSettings()
    {
        _isInitializingCustomAlertSettings = true;
        try
        {
            var directions = Enum.GetNames<AnimationDirection>();
            foreach (var combo in new[]
                     {
                         CustomAchievementInDirectionComboBox, CustomAchievementOutDirectionComboBox,
                         CustomMasteryInDirectionComboBox, CustomMasteryOutDirectionComboBox
                     })
            {
                if (combo.Items.Count == 0)
                {
                    foreach (var name in directions) combo.Items.Add(name);
                }
            }

            var s = SettingsService.Instance.Settings;
            var inv = CultureInfo.InvariantCulture;

            CustomAchievementEnabledCheckBox.IsChecked = s.CustomAchievementEnabled;
            CustomAchievementPathTextBox.Text = s.CustomAchievementVideoPath;
            CustomAchievementXTextBox.Text = s.CustomAchievementX.ToString(inv);
            CustomAchievementYTextBox.Text = s.CustomAchievementY.ToString(inv);
            CustomAchievementScaleTextBox.Text = s.CustomAchievementScale.ToString("0.00", inv);
            CustomAchievementInTextBox.Text = s.CustomAchievementInTime.ToString(inv);
            CustomAchievementOutTextBox.Text = s.CustomAchievementOutTime.ToString(inv);
            CustomAchievementInSpeedTextBox.Text = s.CustomAchievementInSpeed.ToString(inv);
            CustomAchievementOutSpeedTextBox.Text = s.CustomAchievementOutSpeed.ToString(inv);
            CustomAchievementInDirectionComboBox.SelectedItem = NormalizeDirection(s.CustomAchievementInDirection);
            CustomAchievementOutDirectionComboBox.SelectedItem = NormalizeDirection(s.CustomAchievementOutDirection);

            CustomMasteryEnabledCheckBox.IsChecked = s.CustomMasteryEnabled;
            CustomMasteryPathTextBox.Text = s.CustomMasteryVideoPath;
            CustomMasteryXTextBox.Text = s.CustomMasteryX.ToString(inv);
            CustomMasteryYTextBox.Text = s.CustomMasteryY.ToString(inv);
            CustomMasteryScaleTextBox.Text = s.CustomMasteryScale.ToString("0.00", inv);
            CustomMasteryInTextBox.Text = s.CustomMasteryInTime.ToString(inv);
            CustomMasteryOutTextBox.Text = s.CustomMasteryOutTime.ToString(inv);
            CustomMasteryInSpeedTextBox.Text = s.CustomMasteryInSpeed.ToString(inv);
            CustomMasteryOutSpeedTextBox.Text = s.CustomMasteryOutSpeed.ToString(inv);
            CustomMasteryInDirectionComboBox.SelectedItem = NormalizeDirection(s.CustomMasteryInDirection);
            CustomMasteryOutDirectionComboBox.SelectedItem = NormalizeDirection(s.CustomMasteryOutDirection);
        }
        finally
        {
            _isInitializingCustomAlertSettings = false;
        }
    }

    /// <summary>Maps a stored direction (including legacy all-caps values) onto an enum name.</summary>
    private static string NormalizeDirection(string? stored)
        => Enum.TryParse<AnimationDirection>(stored, ignoreCase: true, out var parsed)
            ? parsed.ToString()
            : nameof(AnimationDirection.Static);

    private void CustomAlertSetting_Changed(object sender, RoutedEventArgs e) => ApplyCustomAlertSettings();

    private void CustomAlertSetting_Changed(object sender, SelectionChangedEventArgs e) => ApplyCustomAlertSettings();

    /// <summary>
    /// Reads the custom-alert controls into settings and pushes them onto a live overlay so the
    /// next test alert uses them immediately.
    /// </summary>
    private void ApplyCustomAlertSettings()
    {
        if (_isInitializingCustomAlertSettings) return;

        var s = SettingsService.Instance.Settings;
        var inv = CultureInfo.InvariantCulture;

        double Dbl(TextBox box, double fallback)
            => double.TryParse(box.Text, NumberStyles.Float, inv, out var v) ? v : fallback;
        int Int(TextBox box, int fallback)
            => int.TryParse(box.Text, NumberStyles.Integer, inv, out var v) ? v : fallback;
        string Dir(ComboBox box, string fallback)
            => box.SelectedItem as string ?? fallback;

        s.CustomAchievementEnabled = CustomAchievementEnabledCheckBox.IsChecked ?? false;
        s.CustomAchievementVideoPath = CustomAchievementPathTextBox.Text;
        s.CustomAchievementX = Dbl(CustomAchievementXTextBox, s.CustomAchievementX);
        s.CustomAchievementY = Dbl(CustomAchievementYTextBox, s.CustomAchievementY);
        s.CustomAchievementScale = Dbl(CustomAchievementScaleTextBox, s.CustomAchievementScale);
        s.CustomAchievementInTime = Int(CustomAchievementInTextBox, s.CustomAchievementInTime);
        s.CustomAchievementOutTime = Int(CustomAchievementOutTextBox, s.CustomAchievementOutTime);
        s.CustomAchievementInSpeed = Int(CustomAchievementInSpeedTextBox, s.CustomAchievementInSpeed);
        s.CustomAchievementOutSpeed = Int(CustomAchievementOutSpeedTextBox, s.CustomAchievementOutSpeed);
        s.CustomAchievementInDirection = Dir(CustomAchievementInDirectionComboBox, s.CustomAchievementInDirection);
        s.CustomAchievementOutDirection = Dir(CustomAchievementOutDirectionComboBox, s.CustomAchievementOutDirection);

        s.CustomMasteryEnabled = CustomMasteryEnabledCheckBox.IsChecked ?? false;
        s.CustomMasteryVideoPath = CustomMasteryPathTextBox.Text;
        s.CustomMasteryX = Dbl(CustomMasteryXTextBox, s.CustomMasteryX);
        s.CustomMasteryY = Dbl(CustomMasteryYTextBox, s.CustomMasteryY);
        s.CustomMasteryScale = Dbl(CustomMasteryScaleTextBox, s.CustomMasteryScale);
        s.CustomMasteryInTime = Int(CustomMasteryInTextBox, s.CustomMasteryInTime);
        s.CustomMasteryOutTime = Int(CustomMasteryOutTextBox, s.CustomMasteryOutTime);
        s.CustomMasteryInSpeed = Int(CustomMasteryInSpeedTextBox, s.CustomMasteryInSpeed);
        s.CustomMasteryOutSpeed = Int(CustomMasteryOutSpeedTextBox, s.CustomMasteryOutSpeed);
        s.CustomMasteryInDirection = Dir(CustomMasteryInDirectionComboBox, s.CustomMasteryInDirection);
        s.CustomMasteryOutDirection = Dir(CustomMasteryOutDirectionComboBox, s.CustomMasteryOutDirection);

        SettingsService.Instance.ScheduleSave();

        // Re-read into a live overlay so "Test Achievement" reflects the edit without a restart.
        _alertsOverlay?.ViewModel.LoadCustomAlertSettings();
    }

    private void BrowseCustomAchievementVideo_Click(object sender, RoutedEventArgs e)
    {
        if (PickAlertVideo() is { } path)
        {
            CustomAchievementPathTextBox.Text = path;
            ApplyCustomAlertSettings();
        }
    }

    private void BrowseCustomMasteryVideo_Click(object sender, RoutedEventArgs e)
    {
        if (PickAlertVideo() is { } path)
        {
            CustomMasteryPathTextBox.Text = path;
            ApplyCustomAlertSettings();
        }
    }

    private void ClearCustomAchievementVideo_Click(object sender, RoutedEventArgs e)
    {
        CustomAchievementPathTextBox.Text = string.Empty;
        CustomAchievementEnabledCheckBox.IsChecked = false;
        ApplyCustomAlertSettings();
    }

    private void ClearCustomMasteryVideo_Click(object sender, RoutedEventArgs e)
    {
        CustomMasteryPathTextBox.Text = string.Empty;
        CustomMasteryEnabledCheckBox.IsChecked = false;
        ApplyCustomAlertSettings();
    }

    private static string? PickAlertVideo()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select an alert video",
            // .webm with an alpha channel is the format these alerts are built around; WebView2
            // will also happily play mp4/webm without alpha.
            Filter = "Alert video (*.webm;*.mp4)|*.webm;*.mp4|All files (*.*)|*.*",
            CheckFileExists = true
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    #endregion

    private void UserInfoVisibilityCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUserInfoSettings || _userInfoOverlay == null) return;

        var vm = _userInfoOverlay.ViewModel;

        if (sender == UserInfoShowRankCheckBox)
            vm.ShowRank = UserInfoShowRankCheckBox.IsChecked ?? true;
        else if (sender == UserInfoShowPointsCheckBox)
            vm.ShowPoints = UserInfoShowPointsCheckBox.IsChecked ?? true;
        else if (sender == UserInfoShowTruePointsCheckBox)
            vm.ShowTruePoints = UserInfoShowTruePointsCheckBox.IsChecked ?? true;
        else if (sender == UserInfoShowRatioCheckBox)
            vm.ShowRatio = UserInfoShowRatioCheckBox.IsChecked ?? true;
    }

    private void ResetUserInfoLayoutButton_Click(object sender, RoutedEventArgs e)
    {
        EnsureUserInfoOverlayExists();
        // Reset to default values
        var vm = _userInfoOverlay!.ViewModel;
        vm.WindowWidth = 400;
        vm.WindowHeight = 200;
        vm.LabelFontSize = 18;
        vm.ValueFontSize = 24;
        vm.ShowRank = true;
        vm.ShowPoints = true;
        vm.ShowTruePoints = true;
        vm.ShowRatio = true;
        InitializeUserInfoSettingsFromOverlay();
    }

    #endregion

    #region Game Info Layout Settings

    private bool _isInitializingGameInfoSettings;

    private void InitializeGameInfoSettingsFromOverlay()
    {
        _isInitializingGameInfoSettings = true;

        EnsureGameInfoOverlayExists();
        var vm = _gameInfoOverlay!.ViewModel;

        GameInfoWidthSlider.Value = vm.WindowWidth;
        GameInfoHeightSlider.Value = vm.WindowHeight;
        GameInfoBadgeSizeSlider.Value = vm.BadgeSize;
        GameInfoLabelFontSizeSlider.Value = vm.LabelFontSize;
        GameInfoValueFontSizeSlider.Value = vm.ValueFontSize;
        GameInfoTitleFontSizeSlider.Value = vm.TitleValueFontSize;
        GameInfoShowBadgeCheckBox.IsChecked = vm.ShowBadge;
        GameInfoShowTitleCheckBox.IsChecked = vm.ShowTitle;
        GameInfoShowConsoleCheckBox.IsChecked = vm.ShowConsole;
        GameInfoShowDeveloperCheckBox.IsChecked = vm.ShowDeveloper;
        GameInfoShowPublisherCheckBox.IsChecked = vm.ShowPublisher;
        GameInfoShowGenreCheckBox.IsChecked = vm.ShowGenre;
        GameInfoShowReleasedCheckBox.IsChecked = vm.ShowReleased;

        _isInitializingGameInfoSettings = false;
    }

    private void GameInfoLayoutSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingGameInfoSettings || _gameInfoOverlay == null) return;

        var vm = _gameInfoOverlay.ViewModel;

        if (sender == GameInfoWidthSlider)
            vm.WindowWidth = e.NewValue;
        else if (sender == GameInfoHeightSlider)
            vm.WindowHeight = e.NewValue;
        else if (sender == GameInfoBadgeSizeSlider)
            vm.BadgeSize = e.NewValue;
        else if (sender == GameInfoLabelFontSizeSlider)
            vm.LabelFontSize = e.NewValue;
        else if (sender == GameInfoValueFontSizeSlider)
            vm.ValueFontSize = e.NewValue;
        else if (sender == GameInfoTitleFontSizeSlider)
            vm.TitleValueFontSize = e.NewValue;
    }

    private void GameInfoVisibilityCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingGameInfoSettings || _gameInfoOverlay == null) return;

        var vm = _gameInfoOverlay.ViewModel;

        if (sender == GameInfoShowBadgeCheckBox)
            vm.ShowBadge = GameInfoShowBadgeCheckBox.IsChecked ?? true;
        else if (sender == GameInfoShowTitleCheckBox)
            vm.ShowTitle = GameInfoShowTitleCheckBox.IsChecked ?? true;
        else if (sender == GameInfoShowConsoleCheckBox)
            vm.ShowConsole = GameInfoShowConsoleCheckBox.IsChecked ?? true;
        else if (sender == GameInfoShowDeveloperCheckBox)
            vm.ShowDeveloper = GameInfoShowDeveloperCheckBox.IsChecked ?? true;
        else if (sender == GameInfoShowPublisherCheckBox)
            vm.ShowPublisher = GameInfoShowPublisherCheckBox.IsChecked ?? true;
        else if (sender == GameInfoShowGenreCheckBox)
            vm.ShowGenre = GameInfoShowGenreCheckBox.IsChecked ?? true;
        else if (sender == GameInfoShowReleasedCheckBox)
            vm.ShowReleased = GameInfoShowReleasedCheckBox.IsChecked ?? true;
    }

    private void ResetGameInfoLayoutButton_Click(object sender, RoutedEventArgs e)
    {
        EnsureGameInfoOverlayExists();
        var vm = _gameInfoOverlay!.ViewModel;
        vm.WindowWidth = 500;
        vm.WindowHeight = 320;
        vm.BadgeSize = 96;
        vm.LabelFontSize = 16;
        vm.ValueFontSize = 18;
        vm.TitleValueFontSize = 22;
        vm.ShowBadge = true;
        vm.ShowTitle = true;
        vm.ShowConsole = true;
        vm.ShowDeveloper = true;
        vm.ShowPublisher = true;
        vm.ShowGenre = true;
        vm.ShowReleased = true;
        InitializeGameInfoSettingsFromOverlay();
    }

    #endregion

    #region Game Progress Layout Settings

    private bool _isInitializingGameProgressSettings;

    private void InitializeGameProgressSettingsFromOverlay()
    {
        _isInitializingGameProgressSettings = true;

        EnsureGameProgressOverlayExists();
        var vm = _gameProgressOverlay!.ViewModel;

        GameProgressWidthSlider.Value = vm.WindowWidth;
        GameProgressHeightSlider.Value = vm.WindowHeight;
        GameProgressLabelFontSizeSlider.Value = vm.LabelFontSize;
        GameProgressValueFontSizeSlider.Value = vm.ValueFontSize;
        GameProgressShowAchievementsCheckBox.IsChecked = vm.ShowAchievements;
        GameProgressShowPointsCheckBox.IsChecked = vm.ShowPoints;
        GameProgressShowTruePointsCheckBox.IsChecked = vm.ShowTruePoints;
        GameProgressShowRatioCheckBox.IsChecked = vm.ShowRatio;
        GameProgressShowCompletedCheckBox.IsChecked = vm.ShowCompleted;

        _isInitializingGameProgressSettings = false;
    }

    private void GameProgressLayoutSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingGameProgressSettings || _gameProgressOverlay == null) return;

        var vm = _gameProgressOverlay.ViewModel;

        if (sender == GameProgressWidthSlider)
            vm.WindowWidth = e.NewValue;
        else if (sender == GameProgressHeightSlider)
            vm.WindowHeight = e.NewValue;
        else if (sender == GameProgressLabelFontSizeSlider)
            vm.LabelFontSize = e.NewValue;
        else if (sender == GameProgressValueFontSizeSlider)
            vm.ValueFontSize = e.NewValue;
    }

    private void GameProgressVisibilityCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingGameProgressSettings || _gameProgressOverlay == null) return;

        var vm = _gameProgressOverlay.ViewModel;

        if (sender == GameProgressShowAchievementsCheckBox)
            vm.ShowAchievements = GameProgressShowAchievementsCheckBox.IsChecked ?? true;
        else if (sender == GameProgressShowPointsCheckBox)
            vm.ShowPoints = GameProgressShowPointsCheckBox.IsChecked ?? true;
        else if (sender == GameProgressShowTruePointsCheckBox)
            vm.ShowTruePoints = GameProgressShowTruePointsCheckBox.IsChecked ?? true;
        else if (sender == GameProgressShowRatioCheckBox)
            vm.ShowRatio = GameProgressShowRatioCheckBox.IsChecked ?? true;
        else if (sender == GameProgressShowCompletedCheckBox)
            vm.ShowCompleted = GameProgressShowCompletedCheckBox.IsChecked ?? true;
    }

    private void ResetGameProgressLayoutButton_Click(object sender, RoutedEventArgs e)
    {
        EnsureGameProgressOverlayExists();
        var vm = _gameProgressOverlay!.ViewModel;
        vm.WindowWidth = 400;
        vm.WindowHeight = 260;
        vm.LabelFontSize = 18;
        vm.ValueFontSize = 24;
        vm.ShowAchievements = true;
        vm.ShowPoints = true;
        vm.ShowTruePoints = true;
        vm.ShowRatio = true;
        vm.ShowCompleted = true;
        InitializeGameProgressSettingsFromOverlay();
    }

    #endregion

    #region Recent Unlocks Layout Settings

    private bool _isInitializingRecentUnlocksSettings;

    private void InitializeRecentUnlocksSettingsFromOverlay()
    {
        _isInitializingRecentUnlocksSettings = true;

        EnsureRecentUnlocksOverlayExists();
        var vm = _recentUnlocksOverlay!.ViewModel;

        RecentUnlocksWidthSlider.Value = vm.WindowWidth;
        RecentUnlocksHeightSlider.Value = vm.WindowHeight;
        RecentUnlocksBadgeSizeSlider.Value = vm.BadgeSize;
        RecentUnlocksItemSpacingSlider.Value = vm.ItemSpacing;
        RecentUnlocksTitleFontSizeSlider.Value = vm.TitleFontSize;
        RecentUnlocksDateFontSizeSlider.Value = vm.DateFontSize;
        RecentUnlocksPointsFontSizeSlider.Value = vm.PointsFontSize;

        _isInitializingRecentUnlocksSettings = false;
    }

    private void RecentUnlocksLayoutSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingRecentUnlocksSettings || _recentUnlocksOverlay == null) return;

        var vm = _recentUnlocksOverlay.ViewModel;

        if (sender == RecentUnlocksWidthSlider)
            vm.WindowWidth = e.NewValue;
        else if (sender == RecentUnlocksHeightSlider)
            vm.WindowHeight = e.NewValue;
        else if (sender == RecentUnlocksBadgeSizeSlider)
            vm.BadgeSize = e.NewValue;
        else if (sender == RecentUnlocksItemSpacingSlider)
            vm.ItemSpacing = e.NewValue;
        else if (sender == RecentUnlocksTitleFontSizeSlider)
            vm.TitleFontSize = e.NewValue;
        else if (sender == RecentUnlocksDateFontSizeSlider)
            vm.DateFontSize = e.NewValue;
        else if (sender == RecentUnlocksPointsFontSizeSlider)
            vm.PointsFontSize = e.NewValue;
    }

    private void ResetRecentUnlocksLayoutButton_Click(object sender, RoutedEventArgs e)
    {
        EnsureRecentUnlocksOverlayExists();
        var vm = _recentUnlocksOverlay!.ViewModel;
        vm.WindowWidth = 450;
        vm.WindowHeight = 500;
        vm.BadgeSize = 64;
        vm.ItemSpacing = 10;
        vm.TitleFontSize = 16;
        vm.DateFontSize = 12;
        vm.PointsFontSize = 18;
        InitializeRecentUnlocksSettingsFromOverlay();
    }

    #endregion

    #region Achievement List Layout Settings

    private bool _isInitializingAchievementListSettings;

    private void InitializeAchievementListSettingsFromOverlay()
    {
        _isInitializingAchievementListSettings = true;

        EnsureAchievementListOverlayExists();
        var vm = _achievementListOverlay!.ViewModel;

        AchievementListWidthSlider.Value = vm.WindowWidth;
        AchievementListHeightSlider.Value = vm.WindowHeight;
        AchievementListBadgeSizeSlider.Value = vm.BadgeSize;
        AchievementListBadgeSpacingSlider.Value = vm.BadgeSpacing;
        AchievementListShowUnlockedFirstCheckBox.IsChecked = vm.ShowUnlockedFirst;

        _isInitializingAchievementListSettings = false;
    }

    private void AchievementListLayoutSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingAchievementListSettings || _achievementListOverlay == null) return;

        var vm = _achievementListOverlay.ViewModel;

        if (sender == AchievementListWidthSlider)
            vm.WindowWidth = e.NewValue;
        else if (sender == AchievementListHeightSlider)
            vm.WindowHeight = e.NewValue;
        else if (sender == AchievementListBadgeSizeSlider)
            vm.BadgeSize = e.NewValue;
        else if (sender == AchievementListBadgeSpacingSlider)
            vm.BadgeSpacing = e.NewValue;
    }

    private void AchievementListOptionsCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingAchievementListSettings || _achievementListOverlay == null) return;

        var vm = _achievementListOverlay.ViewModel;

        if (sender == AchievementListShowUnlockedFirstCheckBox)
            vm.ShowUnlockedFirst = AchievementListShowUnlockedFirstCheckBox.IsChecked ?? true;
    }

    private void ResetAchievementListLayoutButton_Click(object sender, RoutedEventArgs e)
    {
        EnsureAchievementListOverlayExists();
        var vm = _achievementListOverlay!.ViewModel;
        // Clean multiple of the 76px badge tile + 32px chrome (8 cols x 6 rows).
        vm.WindowWidth = 640;
        vm.WindowHeight = 488;
        vm.BadgeSize = 64;
        vm.BadgeSpacing = 4;
        vm.ShowUnlockedFirst = true;
        InitializeAchievementListSettingsFromOverlay();
    }

    #endregion

    #region Related Media Layout Settings

    private bool _isInitializingRelatedMediaSettings;

    private void InitializeRelatedMediaSettingsFromOverlay()
    {
        _isInitializingRelatedMediaSettings = true;

        EnsureRelatedMediaOverlayExists();
        var vm = _relatedMediaOverlay!.ViewModel;

        RelatedMediaWidthSlider.Value = vm.WindowWidth;
        RelatedMediaHeightSlider.Value = vm.WindowHeight;
        RelatedMediaContainerCornerSlider.Value = vm.ContainerCornerRadius;
        RelatedMediaImageCornerSlider.Value = vm.ImageCornerRadius;

        _isInitializingRelatedMediaSettings = false;
    }

    private void RelatedMediaLayoutSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingRelatedMediaSettings || _relatedMediaOverlay == null) return;

        var vm = _relatedMediaOverlay.ViewModel;

        if (sender == RelatedMediaWidthSlider)
            vm.WindowWidth = e.NewValue;
        else if (sender == RelatedMediaHeightSlider)
            vm.WindowHeight = e.NewValue;
        else if (sender == RelatedMediaContainerCornerSlider)
            vm.ContainerCornerRadius = e.NewValue;
        else if (sender == RelatedMediaImageCornerSlider)
            vm.ImageCornerRadius = e.NewValue;
    }

    private void ResetRelatedMediaLayoutButton_Click(object sender, RoutedEventArgs e)
    {
        EnsureRelatedMediaOverlayExists();
        var vm = _relatedMediaOverlay!.ViewModel;
        vm.WindowWidth = 640;
        vm.WindowHeight = 480;
        vm.ContainerCornerRadius = 8;
        vm.ImageCornerRadius = 5;
        InitializeRelatedMediaSettingsFromOverlay();
    }

    #endregion

    #region Overlay Management

    // NOTE (applies to every Ensure*OverlayExists below): the guard is `== null` and nothing more.
    // It previously also recreated when !IsLoaded, which leaked windows: opening a settings page
    // constructs its overlay without showing it, so IsLoaded stays false, and the next call built a
    // second instance and orphaned the first. An orphan is never shown and never closed, but stays
    // in Application.Windows — which blocked OnLastWindowClose shutdown and left the process alive
    // after the user closed the app. A closed window already nulls its field via the Closed handler,
    // so `== null` is both sufficient and correct.
    private void EnsureFocusOverlayExists()
    {
        if (_focusOverlay == null)
        {
            _focusOverlay = new FocusOverlay();
            _focusOverlay.Closed += (s, e) => _focusOverlay = null;
        }
    }

    private void OnFocusOverlayRequested(object? sender, EventArgs e)
    {
        EnsureFocusOverlayExists();

        if (!_focusOverlay!.IsVisible)
        {
            _focusOverlay.Show();
            _focusOverlay.ShowFocusImmediate();

            // Mirror current focus, OR clear the overlay's ctor-loaded sample data if there's nothing.
            if (_viewModel.CurrentFocusAchievement != null)
            {
                var setName = _viewModel.HasMultipleSets ? _viewModel.SelectedSetName : null;
                _focusOverlay.ViewModel.SetAchievement(_viewModel.CurrentFocusAchievement, setName);
            }
            else
            {
                _focusOverlay.ViewModel.ClearAchievement();
            }
        }
        else
        {
            _focusOverlay.Activate();
        }
    }

    private void EnsureAlertsOverlayExists()
    {
        if (_alertsOverlay == null)
        {
            _alertsOverlay = new AlertsOverlay();
            _alertsOverlay.Closed += (s, e) => _alertsOverlay = null;
        }
    }

    private void OnAlertsOverlayRequested(object? sender, EventArgs e)
    {
        EnsureAlertsOverlayExists();

        if (!_alertsOverlay!.IsVisible)
        {
            _alertsOverlay.Show();
        }
        else
        {
            _alertsOverlay.Activate();
        }
    }

    private void OnAchievementUnlocked(object? sender, RATracker.Models.Achievement achievement)
    {
        // An unlock fires the Alerts overlay and animates the matching badge in the Cheevos Set list.
        // It must NOT touch the Focus overlay — the focus is controlled solely by the user (Prev/Next +
        // Set Focus). Advancing the focus when the *focused* achievement is unlocked is handled
        // separately in the ViewModel (refocus behavior), which raises FocusChanged.
        EnsureAlertsOverlayExists();

        if (!_alertsOverlay!.IsVisible)
            _alertsOverlay.Show();

        _alertsOverlay.QueueAchievementNotification(achievement);

        // Flip + gold-glow the badge in the Achievement List overlay, if it's open.
        if (_achievementListOverlay?.IsVisible == true)
            _achievementListOverlay.UnlockAchievement(achievement.Id);
    }

    private void OnGameMastered(object? sender, RATracker.Models.GameInfo gameInfo)
    {
        // Mastery fires the Alerts overlay ONLY (same rule as unlocks — no Focus-overlay side effects).
        EnsureAlertsOverlayExists();

        if (!_alertsOverlay!.IsVisible)
            _alertsOverlay.Show();

        _alertsOverlay.QueueMasteryNotification(gameInfo);
    }

    private void OnFocusChanged(object? sender, RATracker.Models.Achievement achievement)
    {
        if (_focusOverlay?.IsVisible == true)
        {
            var setName = _viewModel.HasMultipleSets ? _viewModel.SelectedSetName : null;
            _ = _focusOverlay.TransitionToAchievement(achievement, setName);
        }
    }

    #region Additional Overlay Management

    private void EnsureUserInfoOverlayExists()
    {
        if (_userInfoOverlay == null)
        {
            _userInfoOverlay = new UserInfoOverlay();
            _userInfoOverlay.Closed += (s, e) => _userInfoOverlay = null;
        }
    }

    private void OnUserInfoOverlayRequested(object? sender, EventArgs e)
    {
        EnsureUserInfoOverlayExists();

        if (!_userInfoOverlay!.IsVisible)
        {
            _userInfoOverlay.Show();
            _userInfoOverlay.ShowContentImmediate();

            // Update with current user info if available
            if (_viewModel.UserSummary != null)
            {
                _userInfoOverlay.ViewModel.SetUserInfo(_viewModel.UserSummary);
            }
        }
        else
        {
            _userInfoOverlay.Activate();
        }
    }

    private void EnsureGameInfoOverlayExists()
    {
        if (_gameInfoOverlay == null)
        {
            _gameInfoOverlay = new GameInfoOverlay();
            _gameInfoOverlay.Closed += (s, e) => _gameInfoOverlay = null;
        }
    }

    private void OnGameInfoOverlayRequested(object? sender, EventArgs e)
    {
        EnsureGameInfoOverlayExists();

        if (!_gameInfoOverlay!.IsVisible)
        {
            _gameInfoOverlay.Show();
            _gameInfoOverlay.ShowContentImmediate();

            // Update with current game info if available
            if (_viewModel.CurrentGame != null)
            {
                _gameInfoOverlay.ViewModel.SetGameInfo(_viewModel.CurrentGame);
            }
        }
        else
        {
            _gameInfoOverlay.Activate();
        }
    }

    private void EnsureGameProgressOverlayExists()
    {
        if (_gameProgressOverlay == null)
        {
            _gameProgressOverlay = new GameProgressOverlay();
            _gameProgressOverlay.Closed += (s, e) => _gameProgressOverlay = null;
        }
    }

    private void OnGameProgressOverlayRequested(object? sender, EventArgs e)
    {
        EnsureGameProgressOverlayExists();

        if (!_gameProgressOverlay!.IsVisible)
        {
            _gameProgressOverlay.Show();
            _gameProgressOverlay.ShowContentImmediate();

            // Update with current game info if available
            if (_viewModel.CurrentGame != null)
            {
                _gameProgressOverlay.ViewModel.SetGameProgress(_viewModel.CurrentGame);
            }
        }
        else
        {
            _gameProgressOverlay.Activate();
        }
    }

    private void EnsureRecentUnlocksOverlayExists()
    {
        if (_recentUnlocksOverlay == null)
        {
            _recentUnlocksOverlay = new RecentUnlocksOverlay();
            _recentUnlocksOverlay.Closed += (s, e) => _recentUnlocksOverlay = null;
        }
    }

    private void OnRecentUnlocksOverlayRequested(object? sender, EventArgs e)
    {
        EnsureRecentUnlocksOverlayExists();

        if (!_recentUnlocksOverlay!.IsVisible)
        {
            _recentUnlocksOverlay.Show();
            _recentUnlocksOverlay.ShowContentImmediate();

            // Set the timezone from settings
            _recentUnlocksOverlay.SetTimezone(_viewModel.GetEffectiveTimezone());

            // Update with current unlocked achievements if available
            if (_viewModel.CurrentGame?.Achievements != null)
            {
                var unlockedAchievements = _viewModel.CurrentGame.Achievements
                    .Where(a => a.DateEarned.HasValue)
                    .ToList();
                _recentUnlocksOverlay.SetAchievements(unlockedAchievements);
            }
        }
        else
        {
            _recentUnlocksOverlay.Activate();
        }
    }

    /// <summary>
    /// Handles timezone changes from the settings.
    /// Updates the Recent Unlocks overlay if it's open.
    /// </summary>
    private void OnTimezoneChanged(object? sender, TimeZoneInfo timezone)
    {
        if (_recentUnlocksOverlay?.IsVisible == true)
        {
            _recentUnlocksOverlay.SetTimezone(timezone);
        }
    }

    /// <summary>
    /// Per-window Position Mode toggle (Settings). Turning a window on shows it (so it can be seen and
    /// dragged) and reveals its outline; turning off clears the outline for clean OBS capture. Each
    /// overlay shows its yellow outline only while its own IsPositionMode is true.
    /// </summary>
    private void OverlayPositionModeCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb) return;
        bool on = cb.IsChecked == true;

        switch (cb.Name)
        {
            case nameof(FocusPositionModeCheckBox):
                if (on) { EnsureFocusOverlayExists(); if (!_focusOverlay!.IsVisible) _focusOverlay.Show(); _focusOverlay.IsPositionMode = true; }
                else if (_focusOverlay != null) _focusOverlay.IsPositionMode = false;
                break;
            case nameof(AlertsPositionModeCheckBox):
                if (on) { EnsureAlertsOverlayExists(); if (!_alertsOverlay!.IsVisible) _alertsOverlay.Show(); _alertsOverlay.IsPositionMode = true; }
                else if (_alertsOverlay != null) _alertsOverlay.IsPositionMode = false;
                break;
            case nameof(UserInfoPositionModeCheckBox):
                if (on) { EnsureUserInfoOverlayExists(); if (!_userInfoOverlay!.IsVisible) _userInfoOverlay.Show(); _userInfoOverlay.IsPositionMode = true; }
                else if (_userInfoOverlay != null) _userInfoOverlay.IsPositionMode = false;
                break;
            case nameof(GameInfoPositionModeCheckBox):
                if (on) { EnsureGameInfoOverlayExists(); if (!_gameInfoOverlay!.IsVisible) _gameInfoOverlay.Show(); _gameInfoOverlay.IsPositionMode = true; }
                else if (_gameInfoOverlay != null) _gameInfoOverlay.IsPositionMode = false;
                break;
            case nameof(GameProgressPositionModeCheckBox):
                if (on) { EnsureGameProgressOverlayExists(); if (!_gameProgressOverlay!.IsVisible) _gameProgressOverlay.Show(); _gameProgressOverlay.IsPositionMode = true; }
                else if (_gameProgressOverlay != null) _gameProgressOverlay.IsPositionMode = false;
                break;
            case nameof(RecentUnlocksPositionModeCheckBox):
                if (on) { EnsureRecentUnlocksOverlayExists(); if (!_recentUnlocksOverlay!.IsVisible) _recentUnlocksOverlay.Show(); _recentUnlocksOverlay.IsPositionMode = true; }
                else if (_recentUnlocksOverlay != null) _recentUnlocksOverlay.IsPositionMode = false;
                break;
            case nameof(AchievementListPositionModeCheckBox):
                if (on) { EnsureAchievementListOverlayExists(); if (!_achievementListOverlay!.IsVisible) _achievementListOverlay.Show(); _achievementListOverlay.IsPositionMode = true; }
                else if (_achievementListOverlay != null) _achievementListOverlay.IsPositionMode = false;
                break;
            case nameof(RelatedMediaPositionModeCheckBox):
                if (on) { EnsureRelatedMediaOverlayExists(); if (!_relatedMediaOverlay!.IsVisible) _relatedMediaOverlay.Show(); _relatedMediaOverlay.IsPositionMode = true; }
                else if (_relatedMediaOverlay != null) _relatedMediaOverlay.IsPositionMode = false;
                break;
        }
    }

    private void EnsureRelatedMediaOverlayExists()
    {
        if (_relatedMediaOverlay == null)
        {
            _relatedMediaOverlay = new RelatedMediaOverlay();
            _relatedMediaOverlay.Closed += (s, e) => _relatedMediaOverlay = null;
        }
    }

    private void OnRelatedMediaOverlayRequested(object? sender, EventArgs e)
    {
        EnsureRelatedMediaOverlayExists();

        if (!_relatedMediaOverlay!.IsVisible)
        {
            _relatedMediaOverlay.Show();
            _relatedMediaOverlay.ShowContentImmediate();

            // Update with current game box art if available
            if (_viewModel.CurrentGame != null)
            {
                _relatedMediaOverlay.ViewModel.SetGameImage(_viewModel.CurrentGame);
            }
        }
        else
        {
            _relatedMediaOverlay.Activate();
        }
    }

    private void EnsureAchievementListOverlayExists()
    {
        if (_achievementListOverlay == null)
        {
            _achievementListOverlay = new AchievementListOverlay();
            _achievementListOverlay.Closed += (s, e) => _achievementListOverlay = null;
        }
    }

    private void OnAchievementListOverlayRequested(object? sender, EventArgs e)
    {
        EnsureAchievementListOverlayExists();

        if (!_achievementListOverlay!.IsVisible)
        {
            _achievementListOverlay.Show();
            _achievementListOverlay.ShowContentImmediate();

            // Show the currently selected set's achievements (follows the dropdown for multi-set games).
            _achievementListOverlay.SetAchievements(_viewModel.CurrentSetAchievements);
        }
        else
        {
            _achievementListOverlay.Activate();
        }
    }

    #endregion

    #endregion

    #region Window Lifecycle

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Cleanup();
        _focusOverlay?.Close();
        _alertsOverlay?.Close();
        _userInfoOverlay?.Close();
        _gameInfoOverlay?.Close();
        _gameProgressOverlay?.Close();
        _recentUnlocksOverlay?.Close();
        _relatedMediaOverlay?.Close();
        _achievementListOverlay?.Close();
        base.OnClosed(e);
    }

    #endregion

    #region Stream Labels

    /// <summary>
        /// Opens the stream-labels folder in Windows Explorer.
        /// Creates the folder if it doesn't exist.
        /// </summary>
        private void OpenStreamLabelsFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var streamLabelsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "stream-labels");

                // Create the directory if it doesn't exist
                if (!Directory.Exists(streamLabelsPath))
                {
                    Directory.CreateDirectory(streamLabelsPath);
                }

                // Open in Windows Explorer
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = streamLabelsPath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Could not open stream-labels folder:\n{ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async void TestV2Connection_Click(object sender, RoutedEventArgs e)
        {
            var session = SessionService.Instance;
            var apiKey = _viewModel.ApiKey;

            if (!session.IsAuthenticated && string.IsNullOrWhiteSpace(apiKey))
            {
                V2TestResult.Text = "No session or API key. Log in first.";
                V2TestResult.Foreground = System.Windows.Media.Brushes.IndianRed;
                return;
            }

            TestV2Button.IsEnabled = false;
            V2TestResult.Text = "Testing...";
            V2TestResult.Foreground = TryFindResource("TextMuted") as System.Windows.Media.Brush
                ?? System.Windows.Media.Brushes.Gray;

            try
            {
                // Prefer session cookies (bypasses Cloudflare), fall back to API key
                V2Client client;
                if (session.IsAuthenticated && session.CookieContainer != null)
                    client = new V2Client(session.CookieContainer, session.UserAgent!, apiKey);
                else
                    client = new V2Client(apiKey);

                using (client)
                {
                    var result = await client.TestConnectivityAsync();
                    V2TestResult.Text = result;

                    if (result.StartsWith("OK"))
                        V2TestResult.Foreground = TryFindResource("AccentGreen") as System.Windows.Media.Brush
                            ?? System.Windows.Media.Brushes.LimeGreen;
                    else if (result.StartsWith("BLOCKED"))
                        V2TestResult.Foreground = TryFindResource("AccentGold") as System.Windows.Media.Brush
                            ?? System.Windows.Media.Brushes.Orange;
                    else
                        V2TestResult.Foreground = System.Windows.Media.Brushes.IndianRed;
                }
            }
            catch (Exception ex)
            {
                V2TestResult.Text = $"Error: {ex.Message}";
                V2TestResult.Foreground = System.Windows.Media.Brushes.IndianRed;
            }
            finally
            {
                TestV2Button.IsEnabled = true;
            }
        }

        private void OnLoginRequired(object? sender, EventArgs e)
        {
            ShowLoginWindow();
        }

        private void ShowLoginWindow()
        {
            System.Diagnostics.Debug.WriteLine("[MainWindow] Opening login window...");

            var loginWindow = new Views.LoginWindow(
                _viewModel.Username,
                _viewModel.Password)
            {
                Owner = this
            };

            var result = loginWindow.ShowDialog();
            System.Diagnostics.Debug.WriteLine($"[MainWindow] Login window closed — result={result}, succeeded={loginWindow.LoginSucceeded}");

            if (result == true && loginWindow.LoginSucceeded)
            {
                // Store session
                var sessionService = SessionService.Instance;
                sessionService.SetSession(
                    loginWindow.ResultCookieContainer!,
                    loginWindow.CapturedUserAgent!,
                    loginWindow.SessionExpiresAt);

                _viewModel.IsSessionAuthenticated = true;
                _viewModel.SessionStatus = sessionService.StatusText;

                System.Diagnostics.Debug.WriteLine($"[MainWindow] Session established — expires: {loginWindow.SessionExpiresAt?.ToString("g") ?? "unknown"}");

                // If we extracted an API key, store it
                if (!string.IsNullOrEmpty(loginWindow.ExtractedApiKey))
                {
                    System.Diagnostics.Debug.WriteLine($"[MainWindow] API key extracted from settings page ({loginWindow.ExtractedApiKey.Length} chars)");
                    _viewModel.ApiKey = loginWindow.ExtractedApiKey;

                    // Mirror it into the (unbindable) PasswordBox so the user can see a key is held
                    // and can correct it if the scrape picked up something wrong.
                    _isRestoringPassword = true;
                    try { ApiKeyBox.Password = loginWindow.ExtractedApiKey; }
                    finally { _isRestoringPassword = false; }
                }
                else
                {
                    // Logging in without a key gets the user nowhere: the session authenticates the
                    // website, not the API. Say it out loud rather than starting a poll loop that
                    // can only 401.
                    System.Diagnostics.Debug.WriteLine("[MainWindow] No API key extracted from settings page");
                    Services.CrashLogger.WriteDiagnostic("auth",
                        "Login succeeded but no API key was extracted; prompting the user to paste one.");

                    _viewModel.ShowError(
                        RATracker.Core.Localization.LocalizationService.Get("Status_ApiKeyScrapeFailed"));
                    ApiKeyBox.Focus();
                    return;
                }

                // Continue starting if this was triggered by Start button
                _viewModel.StartWithSession();
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("[MainWindow] Login cancelled or failed");
                _viewModel.SessionStatus = "Login cancelled";
            }
        }

        #endregion

        #region Page Navigation

        /// <summary>
        /// Navigates to a settings page with a sliding animation.
        /// </summary>
        private async void NavigateToPage(Grid targetPage)
        {
            if (_isNavigating) return;
            _isNavigating = true;

            try
            {
                // Get the current page (Dashboard by default)
                var currentPage = _currentPage ?? DashboardPage;

                // Slide out the current page to the left
                var slideOutStoryboard = (Storyboard)FindResource("SlideOutLeft");
                slideOutStoryboard.Begin(currentPage);

                await Task.Delay(250); // Wait for animation to complete

                // Hide the current page and show the target page
                currentPage.Visibility = Visibility.Collapsed;
                targetPage.Visibility = Visibility.Visible;

                // Slide in the target page from the right
                var slideInStoryboard = (Storyboard)FindResource("SlideInRight");
                slideInStoryboard.Begin(targetPage);

                _currentPage = targetPage;
            }
            finally
            {
                _isNavigating = false;
            }
        }

        /// <summary>
        /// Navigates back to the Dashboard with a sliding animation.
        /// </summary>
        private async void NavigateBackToDashboard_Click(object sender, RoutedEventArgs e)
        {
            if (_isNavigating || _currentPage == null || _currentPage == DashboardPage) return;
            _isNavigating = true;

            try
            {
                // Slide out the current page to the right
                var slideOutStoryboard = (Storyboard)FindResource("SlideOutRight");
                slideOutStoryboard.Begin(_currentPage);

                await Task.Delay(250); // Wait for animation to complete

                // Hide the current page and show the dashboard
                _currentPage.Visibility = Visibility.Collapsed;
                DashboardPage.Visibility = Visibility.Visible;

                // Slide in the dashboard from the left
                var slideInStoryboard = (Storyboard)FindResource("SlideInLeft");
                slideInStoryboard.Begin(DashboardPage);

                _currentPage = DashboardPage;
            }
            finally
            {
                _isNavigating = false;
            }
        }

        // Navigation button click handlers
        private void NavigateToFocusSettings_Click(object sender, RoutedEventArgs e) => NavigateToPage(FocusSettingsPage);
        private void NavigateToAlertsSettings_Click(object sender, RoutedEventArgs e)
        {
            InitializeAlertLayoutSettings();
            InitializeCustomAlertSettings();
            NavigateToPage(AlertsSettingsPage);
        }
        private void NavigateToUserInfoSettings_Click(object sender, RoutedEventArgs e) => NavigateToPage(UserInfoSettingsPage);
        private void NavigateToGameInfoSettings_Click(object sender, RoutedEventArgs e) => NavigateToPage(GameInfoSettingsPage);
        private void NavigateToGameProgressSettings_Click(object sender, RoutedEventArgs e) => NavigateToPage(GameProgressSettingsPage);
        private void NavigateToRecentUnlocksSettings_Click(object sender, RoutedEventArgs e) => NavigateToPage(RecentUnlocksSettingsPage);
        private void NavigateToAchievementListSettings_Click(object sender, RoutedEventArgs e) => NavigateToPage(AchievementListSettingsPage);
        private void NavigateToRelatedMediaSettings_Click(object sender, RoutedEventArgs e) => NavigateToPage(RelatedMediaSettingsPage);
        private void NavigateToGeneralSettings_Click(object sender, RoutedEventArgs e)
        {
            InitializeLanguageSetting();
            NavigateToPage(GeneralSettingsPage);
        }
        private void NavigateToGuidesPage_Click(object sender, RoutedEventArgs e)
        {
            NavigateToPage(GuidesPage);
            NavigateGuidesWebView();
        }

        #endregion

        #region Guides Page

        private string GetGuideUrl()
        {
            var gameId = _viewModel.CurrentGame?.Id ?? 0;
            return gameId > 0
                ? $"https://retroachievements.org/game/{gameId}"
                : "https://retroachievements.org";
        }

        private async void NavigateGuidesWebView()
        {
            try
            {
                if (!_guidesWebViewReady)
                {
                    await GuidesWebView.EnsureCoreWebView2Async();
                    _guidesWebViewReady = true;
                }

                var url = GetGuideUrl();
                var gameId = _viewModel.CurrentGame?.Id ?? 0;

                if (gameId != _lastGuidesGameId || GuidesWebView.Source?.ToString() != url)
                {
                    _lastGuidesGameId = gameId;
                    GuidesWebView.Source = new Uri(url);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"WebView2 navigation error: {ex.Message}");
            }
        }

        private void GuidesRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (_guidesWebViewReady)
            {
                GuidesWebView.Reload();
            }
        }

        private void OpenGuideInBrowser_Click(object sender, RoutedEventArgs e)
        {
            var url = GetGuideUrl();
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to open browser: {ex.Message}");
            }
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.CurrentGame):
                    // Push game data to all open overlays
                    PushGameDataToOverlays();
                    if (GuidesPage.Visibility == Visibility.Visible)
                        NavigateGuidesWebView();
                    break;

                case nameof(MainViewModel.UserSummary):
                    // Push user data to open User Info overlay
                    if (_userInfoOverlay?.IsVisible == true && _viewModel.UserSummary != null)
                        _userInfoOverlay.ViewModel.SetUserInfo(_viewModel.UserSummary);
                    break;

                case nameof(MainViewModel.SelectedAchievementSet):
                    // Keep the Achievement List ("Cheevos Set") overlay in sync with the dropdown's
                    // sub-set selection — it otherwise only refreshed on a full game change.
                    if (_achievementListOverlay?.IsVisible == true)
                        _achievementListOverlay.SetAchievements(_viewModel.CurrentSetAchievements);
                    break;

                case nameof(MainViewModel.CurrentFocusAchievement):
                    // Browsing with Prev/Next changes the previewed achievement on the dashboard but must
                    // NOT push it to the on-stream Focus overlay — only Set Focus (and game changes) commit
                    // to the overlay, via the FocusChanged event (OnFocusChanged). Here we only mirror the
                    // *cleared* state so a stale focus doesn't linger on the overlay when there's nothing
                    // left to focus on (e.g. a fully-mastered game).
                    if (_focusOverlay?.IsVisible == true && _viewModel.CurrentFocusAchievement == null)
                    {
                        _focusOverlay.ViewModel.ClearAchievement();
                    }
                    break;
            }
        }

        /// <summary>
        /// Pushes current game data to all open overlay windows.
        /// Called when CurrentGame changes from a poll update.
        /// </summary>
        private void PushGameDataToOverlays()
        {
            var game = _viewModel.CurrentGame;
            if (game == null) return;

            System.Diagnostics.Debug.WriteLine($"[MainWindow] Pushing game data to open overlays: {game.Title}");

            if (_gameInfoOverlay?.IsVisible == true)
                _gameInfoOverlay.ViewModel.SetGameInfo(game);

            if (_gameProgressOverlay?.IsVisible == true)
                _gameProgressOverlay.ViewModel.SetGameProgress(game);

            if (_relatedMediaOverlay?.IsVisible == true)
                _relatedMediaOverlay.ViewModel.SetGameImage(game);

            if (_recentUnlocksOverlay?.IsVisible == true && game.Achievements != null)
            {
                var unlocked = game.Achievements.Where(a => a.DateEarned.HasValue).ToList();
                _recentUnlocksOverlay.SetAchievements(unlocked);
            }

            if (_achievementListOverlay?.IsVisible == true)
                _achievementListOverlay.SetAchievements(_viewModel.CurrentSetAchievements);
        }

        #endregion
    }

