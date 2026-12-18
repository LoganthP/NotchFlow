using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Theming;
using NotchFlow.Infrastructure.Updates;
using Windows.UI;

namespace NotchFlow.UI.Settings;

/// <summary>
/// View model for the settings studio. Guards against TwoWay binding re-entrancy and floating-point
/// feedback loops so dragging sliders or changing themes can never recurse.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private static readonly string[] PriorityNames = ["Default", "Ambient", "Low", "Normal", "High", "Urgent", "Critical"];
    private readonly AppServices _s;
    private readonly Stack<AppearanceSettings> _appearanceUndo = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher;
    private DateTime _lastUndoPush;
    private int _selfUpdateDepth;
    private bool _isSyncing;
    private bool _disposed;

    public SettingsViewModel(AppServices services)
    {
        _s = services;
        _dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _s.Settings.Changed += OnStoreChanged;
        _s.Modules.StatusChanged += OnModuleStatusChanged;
        _s.Monitors.DisplaysChanged += OnDisplaysChanged;
        RebuildModules();
        RebuildMonitors();
        RefreshHealth();
    }

    private NotchFlowSettings S => _s.Settings.Current;

    public string Version => _s.Version;

    public IReadOnlyList<string> Priorities => PriorityNames;

    public ObservableCollection<ModuleItemViewModel> Modules { get; } = [];

    public ObservableCollection<MonitorOption> MonitorOptions { get; } = [];

    // ---- General --------------------------------------------------------------------------------------------------

    public bool LaunchAtSignIn
    {
        get => S.General.LaunchAtSignIn;
        set
        {
            if (_isSyncing || value == S.General.LaunchAtSignIn) return;
            try
            {
                _s.Startup.SetEnabled(value);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                StatusMessage = "Windows did not allow changing the startup setting.";
                OnPropertyChanged();
                return;
            }
            Set(s => s with { General = s.General with { LaunchAtSignIn = value } });
        }
    }

    public int AppThemeIndex
    {
        get => (int)S.General.AppTheme;
        set
        {
            var next = (AppThemeMode)Math.Clamp(value, 0, 2);
            if (_isSyncing || next == S.General.AppTheme) return;
            Set(s => s with { General = s.General with { AppTheme = next } });
        }
    }

    public bool ShowTrayIcon
    {
        get => S.General.ShowTrayIcon;
        set
        {
            if (_isSyncing || value == S.General.ShowTrayIcon) return;
            Set(s => s with { General = s.General with { ShowTrayIcon = value } });
        }
    }

    public bool SuppressInFullscreen
    {
        get => S.General.SuppressInFullscreen;
        set
        {
            if (_isSyncing || value == S.General.SuppressInFullscreen) return;
            Set(s => s with { General = s.General with { SuppressInFullscreen = value } });
        }
    }

    public bool IsPaused => _s.Commands.IsPaused;

    public bool IsSafeMode
    {
        get => _s.Commands.IsSafeMode;
        set
        {
            if (_isSyncing || value == _s.Commands.IsSafeMode) return;
            _s.Commands.SetSafeMode(value);
            OnPropertyChanged();
            RefreshHealth();
            StatusMessage = value
                ? "Safe mode enabled — only the essential clock module is running."
                : "Safe mode disabled — normal modules restored.";
        }
    }

    public string HotkeyStatus => _s.Commands.HotkeyStatus;

    [ObservableProperty] private string _healthSummary = string.Empty;
    [ObservableProperty] private string? _statusMessage;

    [RelayCommand] private void TogglePause() { _s.Commands.TogglePause(); OnPropertyChanged(nameof(IsPaused)); RefreshHealth(); }
    [RelayCommand] private void ToggleIsland() => _s.Commands.ToggleIsland();
    [RelayCommand] private void ShowIsland() => _s.Commands.ShowIsland();
    [RelayCommand] private void RestartNormal() => _s.Commands.Restart(safeMode: false);
    [RelayCommand] private void RestartSafeMode() => _s.Commands.Restart(safeMode: true);
    [RelayCommand] private void ExitApp() => _s.Commands.Exit();

    // ---- Appearance -----------------------------------------------------------------------------------------------

    public int ThemeIndex
    {
        get => (int)S.Appearance.Theme;
        set
        {
            var next = (ThemeKind)Math.Max(0, value);
            if (_isSyncing || next == S.Appearance.Theme) return;
            SetAppearance(a => a with { Theme = next });
            OnPropertyChanged(nameof(IsCustomTheme));
        }
    }

    public double CompactWidth
    {
        get => S.Appearance.CompactWidth;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Appearance.CompactWidth) < 0.05) return;
            SetAppearance(a => a with { CompactWidth = value });
        }
    }

    public double CompactHeight
    {
        get => S.Appearance.CompactHeight;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Appearance.CompactHeight) < 0.05) return;
            SetAppearance(a => a with { CompactHeight = value, CornerRadius = Math.Min(a.CornerRadius, value / 2) });
            OnPropertyChanged(nameof(CornerRadius));
        }
    }

    public double ActiveWidth
    {
        get => S.Appearance.ActiveWidth;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Appearance.ActiveWidth) < 0.05) return;
            SetAppearance(a => a with { ActiveWidth = value });
        }
    }

    public double ExpandedWidth
    {
        get => S.Appearance.ExpandedWidth;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Appearance.ExpandedWidth) < 0.05) return;
            SetAppearance(a => a with { ExpandedWidth = value });
        }
    }

    public double ExpandedHeight
    {
        get => S.Appearance.ExpandedHeight;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Appearance.ExpandedHeight) < 0.05) return;
            SetAppearance(a => a with { ExpandedHeight = value });
        }
    }

    public double CornerRadius
    {
        get => S.Appearance.CornerRadius;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Appearance.CornerRadius) < 0.05) return;
            SetAppearance(a => a with { CornerRadius = value });
        }
    }

    public double ExpandedCornerRadius
    {
        get => S.Appearance.ExpandedCornerRadius;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Appearance.ExpandedCornerRadius) < 0.05) return;
            SetAppearance(a => a with { ExpandedCornerRadius = value });
        }
    }

    public double SurfaceOpacity
    {
        get => Math.Round(S.Appearance.SurfaceOpacity * 100, 1);
        set
        {
            var normalized = Math.Round(Math.Clamp(value, 30, 100)) / 100.0;
            if (_isSyncing || Math.Abs(normalized - S.Appearance.SurfaceOpacity) < 0.005) return;
            SetAppearance(a => a with { SurfaceOpacity = normalized });
        }
    }

    public double BlurIntensity
    {
        get => Math.Round(S.Appearance.BlurIntensity * 100, 1);
        set
        {
            var normalized = Math.Round(Math.Clamp(value, 0, 100)) / 100.0;
            if (_isSyncing || Math.Abs(normalized - S.Appearance.BlurIntensity) < 0.005) return;
            SetAppearance(a => a with { BlurIntensity = normalized });
        }
    }

    public double ShadowIntensity
    {
        get => Math.Round(S.Appearance.ShadowIntensity * 100, 1);
        set
        {
            var normalized = Math.Round(Math.Clamp(value, 0, 100)) / 100.0;
            if (_isSyncing || Math.Abs(normalized - S.Appearance.ShadowIntensity) < 0.005) return;
            SetAppearance(a => a with { ShadowIntensity = normalized });
        }
    }

    public string FontFamily
    {
        get => S.Appearance.FontFamily;
        set
        {
            if (_isSyncing || string.IsNullOrWhiteSpace(value) || value == S.Appearance.FontFamily) return;
            SetAppearance(a => a with { FontFamily = value });
        }
    }

    public double FontSize
    {
        get => S.Appearance.FontSize;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Appearance.FontSize) < 0.05) return;
            SetAppearance(a => a with { FontSize = value });
        }
    }

    public bool UseArtworkAccent
    {
        get => S.Appearance.UseArtworkAccent;
        set
        {
            if (_isSyncing || value == S.Appearance.UseArtworkAccent) return;
            SetAppearance(a => a with { UseArtworkAccent = value });
        }
    }

    public bool DisableAdvancedEffects
    {
        get => S.Appearance.DisableAdvancedEffects;
        set
        {
            if (_isSyncing || value == S.Appearance.DisableAdvancedEffects) return;
            SetAppearance(a => a with { DisableAdvancedEffects = value });
        }
    }

    public bool IsCustomTheme => S.Appearance.Theme == ThemeKind.Custom;

    public Color BackgroundColor
    {
        get => ToColor(S.Appearance.BackgroundHex);
        set
        {
            var hex = ToHex(value);
            if (_isSyncing || string.Equals(hex, S.Appearance.BackgroundHex, StringComparison.OrdinalIgnoreCase)) return;
            SetAppearance(a => a with { BackgroundHex = hex });
        }
    }

    public Color AccentColor
    {
        get => ToColor(S.Appearance.AccentHex);
        set
        {
            var hex = ToHex(value);
            if (_isSyncing || string.Equals(hex, S.Appearance.AccentHex, StringComparison.OrdinalIgnoreCase)) return;
            SetAppearance(a => a with { AccentHex = hex });
        }
    }

    public bool CanUndoAppearance => _appearanceUndo.Count > 0;

    [RelayCommand]
    private void UndoAppearance()
    {
        if (_appearanceUndo.TryPop(out var previous))
        {
            _s.Settings.Update(s => s with { Appearance = previous });
            OnPropertyChanged(nameof(CanUndoAppearance));
        }
    }

    [RelayCommand]
    private void ResetAppearance()
    {
        _s.Settings.Update(s => s with { Appearance = NotchFlowSettings.Default.Appearance });
        StatusMessage = "Appearance reset to defaults.";
    }

    // ---- Motion ---------------------------------------------------------------------------------------------------

    public int MotionPresetIndex
    {
        get => (int)S.Motion.Preset;
        set
        {
            var next = (MotionPresetKind)Math.Max(0, value);
            if (_isSyncing || next == S.Motion.Preset) return;
            Set(s => s with { Motion = s.Motion with { Preset = next } });
        }
    }

    public double SpeedMultiplier
    {
        get => Math.Round(S.Motion.SpeedMultiplier, 2);
        set
        {
            var rounded = Math.Round(value, 2);
            if (_isSyncing || Math.Abs(rounded - S.Motion.SpeedMultiplier) < 0.005) return;
            Set(s => s with { Motion = s.Motion with { SpeedMultiplier = rounded } });
        }
    }

    public bool OverrideSpring
    {
        get => S.Motion.Stiffness is not null;
        set
        {
            if (_isSyncing || value == (S.Motion.Stiffness is not null)) return;
            Set(s => s with { Motion = s.Motion with { Stiffness = value ? 300 : null, DampingRatio = value ? 0.8 : null } });
            OnPropertyChanged(nameof(OverrideSpring));
            OnPropertyChanged(nameof(Stiffness));
            OnPropertyChanged(nameof(DampingRatio));
        }
    }

    public double Stiffness
    {
        get => S.Motion.Stiffness ?? 300;
        set
        {
            if (_isSyncing || S.Motion.Stiffness is null || Math.Abs(value - S.Motion.Stiffness.Value) < 0.1) return;
            Set(s => s with { Motion = s.Motion with { Stiffness = value } });
        }
    }

    public double DampingRatio
    {
        get => Math.Round(S.Motion.DampingRatio ?? 0.8, 2);
        set
        {
            var rounded = Math.Round(value, 2);
            if (_isSyncing || S.Motion.DampingRatio is null || Math.Abs(rounded - S.Motion.DampingRatio.Value) < 0.005) return;
            Set(s => s with { Motion = s.Motion with { DampingRatio = rounded } });
        }
    }

    public int ReducedMotionIndex
    {
        get => (int)S.Motion.ReducedMotion;
        set
        {
            var next = (ReducedMotionMode)Math.Max(0, value);
            if (_isSyncing || next == S.Motion.ReducedMotion) return;
            Set(s => s with { Motion = s.Motion with { ReducedMotion = next } });
        }
    }

    public bool SystemPrefersReducedMotion => _s.SystemPreferences.PrefersReducedMotion;

    [RelayCommand]
    private void ResetMotion()
    {
        _s.Settings.Update(s => s with { Motion = NotchFlowSettings.Default.Motion });
        StatusMessage = "Motion settings reset to defaults.";
    }

    // ---- Position and monitors -----------------------------------------------------------------------------------

    public int MonitorSelectionIndex
    {
        get => (int)S.Position.Monitor;
        set
        {
            var next = (MonitorSelection)Math.Max(0, value);
            if (_isSyncing || next == S.Position.Monitor) return;
            Set(s => s with { Position = s.Position with { Monitor = next } });
        }
    }

    /// <summary>Typed as object because ComboBox.SelectedItem is object (TwoWay x:Bind needs matching types).</summary>
    public object? SelectedMonitor
    {
        get => MonitorOptions.FirstOrDefault(m => m.DeviceId == S.Position.MonitorDeviceId);
        set
        {
            if (_isSyncing || value is not MonitorOption option || option.DeviceId == S.Position.MonitorDeviceId) return;
            Set(s => s with { Position = s.Position with { Monitor = MonitorSelection.Specific, MonitorDeviceId = option.DeviceId } });
            OnPropertyChanged(nameof(MonitorSelectionIndex));
        }
    }

    public bool LockPosition
    {
        get => S.Position.IsLocked;
        set
        {
            if (_isSyncing || value == S.Position.IsLocked) return;
            Set(s => s with { Position = s.Position with { IsLocked = value } });
        }
    }

    public double TopMargin
    {
        get => S.Position.TopMargin;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Position.TopMargin) < 0.05) return;
            Set(s => s with { Position = s.Position with { TopMargin = value } });
        }
    }

    public double HorizontalOffset
    {
        get => S.Position.HorizontalOffset;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Position.HorizontalOffset) < 0.05) return;
            Set(s => s with { Position = s.Position with { HorizontalOffset = value } });
        }
    }

    [RelayCommand]
    private void ResetPositions()
    {
        _s.Settings.Update(s => s with { Position = NotchFlowSettings.Default.Position with { SavedHorizontalOffsets = [] } });
        StatusMessage = "Saved monitor positions cleared.";
    }

    // ---- Cursor ---------------------------------------------------------------------------------------------------

    public int IdleModeIndex
    {
        get => (int)S.Cursor.IdleMode;
        set
        {
            var next = (IdleMode)Math.Max(0, value);
            if (_isSyncing || next == S.Cursor.IdleMode) return;
            Set(s => s with { Cursor = s.Cursor with { IdleMode = next } });
        }
    }

    public double CursorOffsetX
    {
        get => S.Cursor.OffsetX;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Cursor.OffsetX) < 0.05) return;
            Set(s => s with { Cursor = s.Cursor with { OffsetX = value } });
        }
    }

    public double CursorOffsetY
    {
        get => S.Cursor.OffsetY;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Cursor.OffsetY) < 0.05) return;
            Set(s => s with { Cursor = s.Cursor with { OffsetY = value } });
        }
    }

    public double AttractionStrength
    {
        get => Math.Round(S.Cursor.AttractionStrength * 100, 1);
        set
        {
            var normalized = Math.Round(Math.Clamp(value, 0, 100)) / 100.0;
            if (_isSyncing || Math.Abs(normalized - S.Cursor.AttractionStrength) < 0.005) return;
            Set(s => s with { Cursor = s.Cursor with { AttractionStrength = normalized } });
        }
    }

    public double TrackingSpeed
    {
        get => Math.Round(S.Cursor.TrackingSpeed * 100, 1);
        set
        {
            var normalized = Math.Round(Math.Clamp(value, 5, 100)) / 100.0;
            if (_isSyncing || Math.Abs(normalized - S.Cursor.TrackingSpeed) < 0.005) return;
            Set(s => s with { Cursor = s.Cursor with { TrackingSpeed = normalized } });
        }
    }

    public double IdleTimeoutSeconds
    {
        get => S.Cursor.IdleTimeoutSeconds;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Cursor.IdleTimeoutSeconds) < 0.05) return;
            Set(s => s with { Cursor = s.Cursor with { IdleTimeoutSeconds = value } });
        }
    }

    public double ActivationDistance
    {
        get => S.Cursor.ActivationDistance;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Cursor.ActivationDistance) < 0.05) return;
            Set(s => s with { Cursor = s.Cursor with { ActivationDistance = value } });
        }
    }

    public bool ReturnToAnchorWhenStill
    {
        get => S.Cursor.ReturnToAnchorWhenStill;
        set
        {
            if (_isSyncing || value == S.Cursor.ReturnToAnchorWhenStill) return;
            Set(s => s with { Cursor = s.Cursor with { ReturnToAnchorWhenStill = value } });
        }
    }

    [RelayCommand]
    private void ResetCursor()
    {
        _s.Settings.Update(s => s with { Cursor = NotchFlowSettings.Default.Cursor });
        StatusMessage = "Cursor behavior reset to defaults.";
    }

    // ---- Activities -----------------------------------------------------------------------------------------------

    public double ActiveAutoCollapseSeconds
    {
        get => S.Activities.ActiveAutoCollapseSeconds;
        set
        {
            if (_isSyncing || Math.Abs(value - S.Activities.ActiveAutoCollapseSeconds) < 0.05) return;
            Set(s => s with { Activities = s.Activities with { ActiveAutoCollapseSeconds = value } });
        }
    }

    public double MaxSecondaryIndicators
    {
        get => S.Activities.MaxSecondaryIndicators;
        set
        {
            var next = (int)Math.Round(value);
            if (_isSyncing || next == S.Activities.MaxSecondaryIndicators) return;
            Set(s => s with { Activities = s.Activities with { MaxSecondaryIndicators = next } });
        }
    }

    // ---- Shortcuts ------------------------------------------------------------------------------------------------

    public string SettingsHotkey
    {
        get => S.General.SettingsHotkey;
        set
        {
            if (_isSyncing || value == S.General.SettingsHotkey) return;
            SetHotkey(value, true);
        }
    }

    public string ToggleHotkey
    {
        get => S.General.ToggleHotkey;
        set
        {
            if (_isSyncing || value == S.General.ToggleHotkey) return;
            SetHotkey(value, false);
        }
    }

    [ObservableProperty] private string? _hotkeyMessage;

    // ---- Accessibility --------------------------------------------------------------------------------------------

    public bool FollowHighContrast
    {
        get => S.Accessibility.FollowHighContrast;
        set
        {
            if (_isSyncing || value == S.Accessibility.FollowHighContrast) return;
            Set(s => s with { Accessibility = s.Accessibility with { FollowHighContrast = value } });
        }
    }

    public bool AnnounceActivities
    {
        get => S.Accessibility.AnnounceActivities;
        set
        {
            if (_isSyncing || value == S.Accessibility.AnnounceActivities) return;
            Set(s => s with { Accessibility = s.Accessibility with { AnnounceActivities = value } });
        }
    }

    public double TextScale
    {
        get => Math.Round(S.Accessibility.TextScale * 100, 1);
        set
        {
            var normalized = Math.Round(Math.Clamp(value, 75, 200)) / 100.0;
            if (_isSyncing || Math.Abs(normalized - S.Accessibility.TextScale) < 0.005) return;
            Set(s => s with { Accessibility = s.Accessibility with { TextScale = normalized } });
        }
    }

    // ---- Privacy and updates --------------------------------------------------------------------------------------

    public bool CheckForUpdates
    {
        get => S.Privacy.CheckForUpdates;
        set
        {
            if (_isSyncing || value == S.Privacy.CheckForUpdates) return;
            Set(s => s with { Privacy = s.Privacy with { CheckForUpdates = value } });
        }
    }

    public bool IncludePrereleases
    {
        get => S.Privacy.IncludePrereleases;
        set
        {
            if (_isSyncing || value == S.Privacy.IncludePrereleases) return;
            Set(s => s with { Privacy = s.Privacy with { IncludePrereleases = value } });
        }
    }

    [ObservableProperty] private string? _updateMessage;
    [ObservableProperty] private Uri? _updateLink;

    [RelayCommand]
    private async Task CheckNowAsync()
    {
        UpdateMessage = "Checking…";
        UpdateLink = null;
        if (!SemanticVersion.TryParse(Version, out var current))
        {
            UpdateMessage = "This is a development build; update checks are disabled.";
            return;
        }
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var checker = new UpdateChecker(http, "LoganthP", "NotchFlow");
            var release = await checker.FindNewerAsync(current, IncludePrereleases, CancellationToken.None);
            UpdateMessage = release is null ? $"You're up to date ({Version})." : $"Version {release.Version} is available.";
            UpdateLink = release?.PageUrl;
        }
        catch (Exception ex)
        {
            UpdateMessage = $"Could not check for updates: {ex.Message}";
        }
    }

    [RelayCommand] private void OpenDataFolder() => OpenFolder(_s.Paths.Root);
    [RelayCommand] private void OpenLogFolder() => OpenFolder(_s.Paths.LogDirectory);

    [RelayCommand]
    private void DeleteLocalData()
    {
        _s.Settings.ResetToDefaults();
        foreach (var f in Directory.EnumerateFiles(_s.Paths.LogDirectory, "*.log"))
        {
            try { File.Delete(f); } catch (IOException) { }
        }
        StatusMessage = "Settings reset and logs deleted.";
    }

    // ---- Configuration files --------------------------------------------------------------------------------------

    [RelayCommand]
    private void RestoreDefaults()
    {
        _s.Settings.ResetToDefaults();
        StatusMessage = "Factory defaults restored.";
    }

    public async Task ExportAsync(string path)
    {
        await _s.Settings.ExportAsync(path);
        StatusMessage = $"Exported to {Path.GetFileName(path)}.";
    }

    public async Task ImportAsync(string path)
    {
        try
        {
            var issues = await _s.Settings.ImportAsync(path);
            StatusMessage = issues.Count == 0 ? "Configuration imported." : $"Imported; {issues.Count} invalid value(s) were corrected.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            StatusMessage = $"Import failed: {ex.Message}";
        }
    }

    public async Task ExportThemeAsync(string path)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(S.Appearance, Infrastructure.Configuration.SettingsStore.JsonOptions);
        await File.WriteAllTextAsync(path, json);
        StatusMessage = "Theme exported.";
    }

    public async Task ImportThemeAsync(string path)
    {
        if (new FileInfo(path).Length > 64 * 1024)
        {
            StatusMessage = "Theme file is too large.";
            return;
        }
        try
        {
            var appearance = System.Text.Json.JsonSerializer.Deserialize<AppearanceSettings>(await File.ReadAllTextAsync(path), Infrastructure.Configuration.SettingsStore.JsonOptions);
            if (appearance is null)
            {
                StatusMessage = "Not a NotchFlow theme.";
                return;
            }
            _s.Settings.Update(s => s with { Appearance = appearance });
            StatusMessage = "Theme imported.";
        }
        catch (System.Text.Json.JsonException)
        {
            StatusMessage = "Not a NotchFlow theme.";
        }
    }

    // ---- Performance & Health -------------------------------------------------------------------------------------

    [ObservableProperty] private string _performanceSummary = string.Empty;
    private TimeSpan _lastCpu;
    private DateTime _lastSample;

    public void SamplePerformance()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            var now = DateTime.UtcNow;
            var cpu = p.TotalProcessorTime;
            var cpuPct = _lastSample == default ? 0 : (cpu - _lastCpu).TotalMilliseconds / Math.Max(1, (now - _lastSample).TotalMilliseconds * Environment.ProcessorCount) * 100;
            _lastCpu = cpu;
            _lastSample = now;
            var frameInfo = Island.IslandMotionHost.TotalFrames > 0
                ? $" · animation {Island.IslandMotionHost.AverageFrameMs:0.0} ms/frame (~{Math.Min(240, 1000.0 / Math.Max(1.0, Island.IslandMotionHost.AverageFrameMs)):0} FPS)"
                : string.Empty;
            PerformanceSummary = $"CPU {Math.Max(0, cpuPct):0.0}% · private memory {p.PrivateMemorySize64 / (1024 * 1024)} MB{frameInfo} · artwork cache {_s.Artwork.Count} image(s), {_s.Artwork.Bytes / 1024} KB";
            RefreshHealth();
        }
        catch
        {
        }
    }

    public void RefreshHealth()
    {
        HealthSummary = _s.Commands.HealthSummary;
        OnPropertyChanged(nameof(IsSafeMode));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(HotkeyStatus));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _s.Settings.Changed -= OnStoreChanged;
        _s.Modules.StatusChanged -= OnModuleStatusChanged;
        _s.Monitors.DisplaysChanged -= OnDisplaysChanged;
    }

    // ---- Helpers --------------------------------------------------------------------------------------------------

    private void Set(Func<NotchFlowSettings, NotchFlowSettings> change)
    {
        _selfUpdateDepth++;
        try
        {
            _s.Settings.Update(change);
        }
        finally
        {
            _selfUpdateDepth--;
        }
    }

    private void SetAppearance(Func<AppearanceSettings, AppearanceSettings> change)
    {
        if ((DateTime.UtcNow - _lastUndoPush).TotalMilliseconds > 600)
        {
            _appearanceUndo.Push(S.Appearance);
            if (_appearanceUndo.Count > 50)
            {
                var keep = _appearanceUndo.Take(50).Reverse().ToList();
                _appearanceUndo.Clear();
                keep.ForEach(_appearanceUndo.Push);
            }
            OnPropertyChanged(nameof(CanUndoAppearance));
        }
        _lastUndoPush = DateTime.UtcNow;
        Set(s => s with { Appearance = change(s.Appearance) });
    }

    private void SetHotkey(string value, bool settings)
    {
        if (!HotkeyGesture.TryParse(value, out var g))
        {
            HotkeyMessage = $"\"{value}\" is not a valid shortcut. Use at least one modifier, e.g. Ctrl+Alt+N.";
            return;
        }
        HotkeyMessage = null;
        Set(s => s with { General = settings ? s.General with { SettingsHotkey = g.ToString() } : s.General with { ToggleHotkey = g.ToString() } });
        _dispatcher.TryEnqueue(() => OnPropertyChanged(nameof(HotkeyStatus)));
    }

    private void OnStoreChanged(object? sender, NotchFlowSettings e)
    {
        // Skip re-broadcasting when the change originated from a TwoWay setter in this very ViewModel;
        // that prevents synchronous/async TwoWay re-entrancy loops (stack overflows on sliders/color pickers).
        if (_selfUpdateDepth > 0 || _disposed)
        {
            return;
        }
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }
            _isSyncing = true;
            try
            {
                OnPropertyChanged(string.Empty);
                foreach (var m in Modules)
                {
                    m.Refresh(e);
                }
            }
            finally
            {
                _isSyncing = false;
            }
        });
    }

    private void OnModuleStatusChanged(object? sender, ModuleState e) => _dispatcher.TryEnqueue(() =>
    {
        if (_disposed) return;
        Modules.FirstOrDefault(m => m.Id == e.Manifest.Id)?.SetStatus(e.Status, e.Error);
        RefreshHealth();
    });

    private void OnDisplaysChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(() =>
    {
        if (_disposed) return;
        _isSyncing = true;
        try
        {
            RebuildMonitors();
            OnPropertyChanged(nameof(SelectedMonitor));
        }
        finally
        {
            _isSyncing = false;
        }
    });

    private void RebuildModules()
    {
        Modules.Clear();
        foreach (var state in _s.Modules.States)
        {
            var item = new ModuleItemViewModel(state.Manifest, _s.Settings, _s.Modules);
            item.SetStatus(state.Status, state.Error);
            Modules.Add(item);
        }
    }

    private void RebuildMonitors()
    {
        MonitorOptions.Clear();
        var i = 1;
        foreach (var m in _s.Monitors.Monitors)
        {
            MonitorOptions.Add(new MonitorOption(m.DeviceId, $"Display {i++}{(m.IsPrimary ? " (primary)" : string.Empty)} · {m.Bounds.Width * m.Scale:0}×{m.Bounds.Height * m.Scale:0} at {m.Scale * 100:0}%"));
        }
    }

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private static Color ToColor(string hex)
    {
        var c = ColorToken.FromHex(hex);
        return Color.FromArgb(c.A, c.R, c.G, c.B);
    }

    private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}

public sealed record MonitorOption(string DeviceId, string Label);

/// <summary>One module in "Widgets and activities" / "Troubleshooting".</summary>
public sealed partial class ModuleItemViewModel : ObservableObject
{
    private readonly Infrastructure.Configuration.ISettingsStore _store;
    private readonly ModuleHost _host;
    private bool _isSyncing;

    public ModuleItemViewModel(ModuleManifest manifest, Infrastructure.Configuration.ISettingsStore store, ModuleHost host)
    {
        Manifest = manifest;
        _store = store;
        _host = host;
        foreach (var d in manifest.Settings)
        {
            Settings.Add(new ModuleSettingViewModel(manifest.Id, d, store));
        }
    }

    public ModuleManifest Manifest { get; }
    public string Id => Manifest.Id;
    public string Name => Manifest.Name;
    public string Description => Manifest.Description;
    public ObservableCollection<ModuleSettingViewModel> Settings { get; } = [];

    [ObservableProperty] private string _status = string.Empty;

    public bool Enabled
    {
        get => Current?.Enabled ?? Manifest.EnabledByDefault;
        set
        {
            if (_isSyncing || value == Enabled) return;
            Update(m => m with { Enabled = value });
        }
    }

    /// <summary>0 = module default, then Ambient..Critical.</summary>
    public int PriorityIndex
    {
        get => Current?.Priority is { } p ? Array.IndexOf(Enum.GetValues<ActivityPriority>(), p) + 1 : 0;
        set
        {
            if (_isSyncing || value < 0 || value == PriorityIndex) return;
            var values = Enum.GetValues<ActivityPriority>();
            Update(m => m with { Priority = value == 0 || value > values.Length ? null : values[value - 1] });
        }
    }

    [RelayCommand]
    private Task RestartModuleAsync() => _host.RestartModuleAsync(Manifest.Id, CancellationToken.None);

    private ModuleSettings? Current => _store.Current.Modules.GetValueOrDefault(Manifest.Id);

    public void SetStatus(ModuleStatus status, string? error) => Status = status switch
    {
        ModuleStatus.Running => "Running",
        ModuleStatus.Stopped => "Off",
        ModuleStatus.Unavailable => string.IsNullOrWhiteSpace(error) ? "Unavailable on this device" : $"Unavailable: {error}",
        ModuleStatus.Faulted => $"Faulted: {error}",
        ModuleStatus.Incompatible => "Incompatible with this version",
        _ => "Starting…",
    };

    public void Refresh(NotchFlowSettings settings)
    {
        _isSyncing = true;
        try
        {
            OnPropertyChanged(nameof(Enabled));
            OnPropertyChanged(nameof(PriorityIndex));
            foreach (var s in Settings)
            {
                s.Refresh();
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void Update(Func<ModuleSettings, ModuleSettings> change) => _store.Update(s =>
    {
        var modules = new Dictionary<string, ModuleSettings>(s.Modules)
        {
            [Manifest.Id] = change(s.Modules.GetValueOrDefault(Manifest.Id) ?? new ModuleSettings { Enabled = Manifest.EnabledByDefault }),
        };
        return s with { Modules = modules };
    });
}

/// <summary>A generic editor row for one <see cref="SettingDescriptor"/>.</summary>
public sealed partial class ModuleSettingViewModel(string moduleId, SettingDescriptor descriptor, Infrastructure.Configuration.ISettingsStore store) : ObservableObject
{
    private bool _isSyncing;

    public SettingDescriptor Descriptor => descriptor;
    public string Label => descriptor.Label;
    public bool IsToggle => descriptor.Kind == SettingKind.Toggle;
    public bool IsNumber => descriptor.Kind == SettingKind.Number;
    public bool IsText => descriptor.Kind is SettingKind.Text or SettingKind.Choice;
    public double Min => descriptor.Min ?? double.MinValue;
    public double Max => descriptor.Max ?? double.MaxValue;

    private string Raw => store.Current.Modules.GetValueOrDefault(moduleId)?.Values.GetValueOrDefault(descriptor.Key) ?? descriptor.DefaultValue;

    public bool BoolValue
    {
        get => bool.TryParse(Raw, out var b) && b;
        set
        {
            if (_isSyncing || value == BoolValue) return;
            Write(value ? "true" : "false");
        }
    }

    public double NumberValue
    {
        get => double.TryParse(Raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
        set
        {
            if (_isSyncing || double.IsNaN(value)) return;
            var clamped = Math.Clamp(value, Min, Max);
            if (Math.Abs(clamped - NumberValue) < 1e-4) return;
            Write(clamped.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public string TextValue
    {
        get => Raw;
        set
        {
            if (_isSyncing || value == Raw) return;
            Write(value.Length > 256 ? value[..256] : value);
        }
    }

    public void Refresh()
    {
        _isSyncing = true;
        try
        {
            OnPropertyChanged(nameof(BoolValue));
            OnPropertyChanged(nameof(NumberValue));
            OnPropertyChanged(nameof(TextValue));
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void Write(string value) => store.Update(s =>
    {
        var current = s.Modules.GetValueOrDefault(moduleId) ?? new ModuleSettings();
        var values = new Dictionary<string, string>(current.Values) { [descriptor.Key] = value };
        return s with { Modules = new Dictionary<string, ModuleSettings>(s.Modules) { [moduleId] = current with { Values = values } } };
    });
}
