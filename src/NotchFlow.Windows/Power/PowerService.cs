using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Platform;
using NotchFlow.Windows.Interop;
using Windows.System.Power;
using static NotchFlow.Windows.Interop.NativeMethods;

namespace NotchFlow.Windows.Power;

/// <summary>
/// Battery and power state from Windows.System.Power.PowerManager (event-driven, no polling).
/// Suspend/resume comes from WM_POWERBROADCAST forwarded by the island window.
/// Degrades gracefully on desktops/VMs where WinRT power events are unavailable.
/// </summary>
public sealed class PowerService : IPowerService, IDisposable
{
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private PowerState _state;
    private bool _subscribed;
    private bool _disposed;

    public PowerService(ILogger<PowerService>? logger = null)
    {
        _logger = logger ?? NullLogger<PowerService>.Instance;
        _state = ReadSafe();
        try
        {
            PowerManager.BatteryStatusChanged += OnChanged;
            PowerManager.RemainingChargePercentChanged += OnChanged;
            PowerManager.PowerSupplyStatusChanged += OnChanged;
            PowerManager.EnergySaverStatusChanged += OnChanged;
            PowerManager.RemainingDischargeTimeChanged += OnChanged;
            _subscribed = true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or PlatformNotSupportedException)
        {
            _logger.LogWarning(ex, "PowerManager events are unavailable on this system");
        }
    }

    public PowerState State
    {
        get { lock (_gate) { return _state; } }
    }

    public event EventHandler<PowerState>? Changed;

    public event EventHandler<bool>? SuspendResume;

    public void Attach(WindowSubclass messages) => messages.Add((msg, wParam, _) =>
    {
        if (msg == WM_POWERBROADCAST)
        {
            switch ((int)wParam)
            {
                case PBT_APMSUSPEND:
                    SuspendResume?.Invoke(this, true);
                    break;
                case PBT_APMRESUMEAUTOMATIC:
                case PBT_APMRESUMESUSPEND:
                    SuspendResume?.Invoke(this, false);
                    OnChanged(null, null);
                    break;
            }
        }
        return null;
    });

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (_subscribed)
        {
            try
            {
                PowerManager.BatteryStatusChanged -= OnChanged;
                PowerManager.RemainingChargePercentChanged -= OnChanged;
                PowerManager.PowerSupplyStatusChanged -= OnChanged;
                PowerManager.EnergySaverStatusChanged -= OnChanged;
                PowerManager.RemainingDischargeTimeChanged -= OnChanged;
            }
            catch
            {
            }
            _subscribed = false;
        }
    }

    private PowerState ReadSafe()
    {
        try
        {
            var battery = PowerManager.BatteryStatus;
            if (battery == BatteryStatus.NotPresent)
            {
                return new PowerState(false, null, BatteryChargeState.NotPresent, PowerManager.EnergySaverStatus == EnergySaverStatus.On, null);
            }
            var charge = battery switch
            {
                BatteryStatus.Charging => BatteryChargeState.Charging,
                BatteryStatus.Discharging => BatteryChargeState.Discharging,
                BatteryStatus.Idle => PowerManager.PowerSupplyStatus == PowerSupplyStatus.NotPresent ? BatteryChargeState.Discharging : BatteryChargeState.Full,
                _ => BatteryChargeState.Unknown,
            };
            var remaining = PowerManager.RemainingDischargeTime;
            TimeSpan? estimate = charge == BatteryChargeState.Discharging && remaining > TimeSpan.Zero && remaining < TimeSpan.FromDays(2) ? remaining : null;
            return new PowerState(true, PowerManager.RemainingChargePercent, charge, PowerManager.EnergySaverStatus == EnergySaverStatus.On, estimate);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or PlatformNotSupportedException)
        {
            _logger.LogDebug(ex, "Reading power state failed");
            return new PowerState(false, null, BatteryChargeState.NotPresent, false, null);
        }
    }

    private void OnChanged(object? sender, object? e)
    {
        if (_disposed)
        {
            return;
        }
        PowerState next;
        lock (_gate)
        {
            next = ReadSafe();
            if (next == _state)
            {
                return;
            }
            _state = next;
        }
        Changed?.Invoke(this, next);
    }
}
