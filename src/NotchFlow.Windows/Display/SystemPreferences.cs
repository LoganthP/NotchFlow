using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Platform;
using NotchFlow.Windows.Interop;
using Windows.UI.ViewManagement;
using static NotchFlow.Windows.Interop.NativeMethods;

namespace NotchFlow.Windows.Display;

/// <summary>Reads Windows accessibility and theme preferences and reports changes safely in desktop apps.</summary>
public sealed class SystemPreferences : ISystemPreferences
{
    private readonly ILogger _logger;
    private readonly UISettings? _ui;
    private readonly AccessibilitySettings? _accessibility;

    public SystemPreferences(ILogger<SystemPreferences>? logger = null)
    {
        _logger = logger ?? NullLogger<SystemPreferences>.Instance;

        try
        {
            _ui = new UISettings();
            _ui.ColorValuesChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or PlatformNotSupportedException)
        {
            _logger.LogWarning(ex, "UISettings is unavailable; falling back to Win32 theme/motion queries");
            _ui = null;
        }

        try
        {
            // AccessibilitySettings.HighContrastChanged requires a UWP CoreWindow and throws
            // 0x80070490 in WinUI 3 desktop apps; high-contrast changes are handled via
            // WM_SETTINGCHANGE / WM_THEMECHANGED in Attach().
            _accessibility = new AccessibilitySettings();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or PlatformNotSupportedException)
        {
            _logger.LogWarning(ex, "AccessibilitySettings is unavailable");
            _accessibility = null;
        }
    }

    /// <summary>Settings → Accessibility → Visual effects → Animation effects.</summary>
    public bool PrefersReducedMotion
    {
        get
        {
            try
            {
                if (_ui is not null && !_ui.AnimationsEnabled)
                {
                    return true;
                }
            }
            catch (COMException)
            {
            }
            return SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var enabled, 0) && enabled == 0;
        }
    }

    public bool IsHighContrast
    {
        get
        {
            try
            {
                return _accessibility?.HighContrast == true;
            }
            catch (COMException)
            {
                return false;
            }
        }
    }

    public bool IsDarkMode
    {
        get
        {
            try
            {
                if (_ui is null)
                {
                    return true;
                }
                var bg = _ui.GetColorValue(UIColorType.Background);
                return ((bg.R * 299) + (bg.G * 587) + (bg.B * 114)) / 1000 < 128;
            }
            catch (COMException)
            {
                return true;
            }
        }
    }

    public event EventHandler? Changed;

    /// <summary>WM_SETTINGCHANGE and WM_THEMECHANGED cover animation, theme, and high-contrast toggles.</summary>
    public void Attach(WindowSubclass messages) => messages.Add((msg, _, _) =>
    {
        if (msg is WM_SETTINGCHANGE or WM_THEMECHANGED)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        return null;
    });
}
