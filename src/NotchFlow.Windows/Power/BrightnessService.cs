using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Platform;

namespace NotchFlow.Windows.Power;

/// <summary>
/// Display brightness through WMI (root\WMI WmiMonitorBrightness), which most laptop panels support
/// without elevation. External monitors without WMI support degrade gracefully and cache unsupported status.
/// </summary>
public sealed class BrightnessService(ILogger<BrightnessService>? logger = null) : IBrightnessService
{
    private readonly ILogger _logger = logger ?? NullLogger<BrightnessService>.Instance;
    private bool? _supported;

    public BrightnessState Get()
    {
        if (_supported == false)
        {
            return new BrightnessState(false, 0);
        }
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\WMI"), new SelectQuery("WmiMonitorBrightness"));
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    _supported = true;
                    return new BrightnessState(true, Convert.ToInt32(mo["CurrentBrightness"], System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or PlatformNotSupportedException or TypeInitializationException or InvalidOperationException)
        {
            _logger.LogInformation("Brightness control not supported on this display: {Message}", ex.Message);
        }
        _supported = false;
        return new BrightnessState(false, 0);
    }

    public bool TrySet(int percent)
    {
        if (_supported == false)
        {
            return false;
        }
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\WMI"), new SelectQuery("WmiMonitorBrightnessMethods"));
            using var results = searcher.Get();
            var any = false;
            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    mo.InvokeMethod("WmiSetBrightness", [1u, (byte)Math.Clamp(percent, 0, 100)]);
                    any = true;
                }
            }
            _supported = any;
            return any;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or PlatformNotSupportedException or TypeInitializationException or InvalidOperationException)
        {
            _logger.LogInformation("Setting brightness failed: {Message}", ex.Message);
            _supported = false;
            return false;
        }
    }
}
