using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Platform;

namespace NotchFlow.Windows.Audio;

/// <summary>
/// Master volume of the default render endpoint via Core Audio. Change notifications are push-based
/// (IAudioEndpointVolumeCallback); default-device changes re-bind automatically.
/// All COM access is synchronized and fault-isolated so disconnecting devices never crashes the host.
/// </summary>
public sealed class AudioEndpointService : IAudioEndpointService, IDisposable
{
    private const uint CLSCTX_ALL = 0x17;
    private const uint DEVICE_STATE_ACTIVE = 0x1;
    private static Guid s_iidEndpointVolume = typeof(IAudioEndpointVolume).GUID;

    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly Guid _ownContext = Guid.NewGuid();
    private readonly VolumeCallback _volumeCallback;
    private readonly DeviceCallback _deviceCallback;
    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _endpoint;
    private AudioEndpointInfo? _device;
    private VolumeState _state = new(0, false, null);
    private bool _disposed;

    public AudioEndpointService(ILogger<AudioEndpointService>? logger = null)
    {
        _logger = logger ?? NullLogger<AudioEndpointService>.Instance;
        _volumeCallback = new VolumeCallback(this);
        _deviceCallback = new DeviceCallback(this);
        try
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCoClass();
            _enumerator.RegisterEndpointNotificationCallback(_deviceCallback);
            Bind();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or PlatformNotSupportedException)
        {
            _logger.LogWarning(ex, "Core Audio is unavailable");
            _enumerator = null;
        }
    }

    public bool IsSupported
    {
        get { lock (_gate) { return !_disposed && _endpoint is not null; } }
    }

    public VolumeState State
    {
        get { lock (_gate) { return _state; } }
    }

    public event EventHandler<(VolumeState State, bool IsOwnChange)>? Changed;

    public event EventHandler? DevicesChanged;

    public void SetLevel(double level)
    {
        lock (_gate)
        {
            if (_disposed || _endpoint is null)
            {
                return;
            }
            try
            {
                var ctx = _ownContext;
                _endpoint.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), ref ctx);
            }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException)
            {
                _logger.LogDebug(ex, "SetLevel failed on current audio endpoint");
            }
        }
    }

    public void SetMuted(bool muted)
    {
        lock (_gate)
        {
            if (_disposed || _endpoint is null)
            {
                return;
            }
            try
            {
                var ctx = _ownContext;
                _endpoint.SetMute(muted, ref ctx);
            }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException)
            {
                _logger.LogDebug(ex, "SetMuted failed on current audio endpoint");
            }
        }
    }

    public IReadOnlyList<AudioEndpointInfo> GetOutputDevices()
    {
        var result = new List<AudioEndpointInfo>();
        lock (_gate)
        {
            if (_disposed || _enumerator is null)
            {
                return result;
            }
            IMMDeviceCollection? collection = null;
            try
            {
                if (_enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out collection) != 0 || collection is null)
                {
                    return result;
                }
                var defaultId = _device?.Id;
                collection.GetCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice? device = null;
                    try
                    {
                        if (collection.Item(i, out device) == 0 && device is not null && device.GetId(out var id) == 0)
                        {
                            result.Add(new AudioEndpointInfo(id, FriendlyName(device) ?? "Audio device", id == defaultId));
                        }
                    }
                    finally
                    {
                        ReleaseCom(device);
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException)
            {
                _logger.LogDebug(ex, "Enumerating audio output devices failed");
            }
            finally
            {
                ReleaseCom(collection);
            }
        }
        return result;
    }

    /// <summary>
    /// Windows has no documented API for changing the default audio device. NotchFlow does not use the
    /// undocumented IPolicyConfig interface; the UI opens the Windows sound settings instead.
    /// </summary>
    public bool TrySetDefaultDevice(string deviceId) => false;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            UnbindLocked();
            if (_enumerator is not null)
            {
                try
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_deviceCallback);
                }
                catch (COMException)
                {
                }
                ReleaseCom(_enumerator);
                _enumerator = null;
            }
        }
    }

    private void Bind()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            UnbindLocked();
            if (_enumerator is null)
            {
                _state = new VolumeState(0, false, null);
                return;
            }

            IMMDevice? device = null;
            try
            {
                if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device) != 0 || device is null)
                {
                    _device = null;
                    _state = new VolumeState(0, false, null);
                    return;
                }
                device.GetId(out var id);
                _device = new AudioEndpointInfo(id, FriendlyName(device) ?? "Speakers", true);
                if (device.Activate(ref s_iidEndpointVolume, CLSCTX_ALL, 0, out var obj) != 0 || obj is not IAudioEndpointVolume endpoint)
                {
                    return;
                }
                _endpoint = endpoint;
                _endpoint.RegisterControlChangeNotify(_volumeCallback);
                _endpoint.GetMasterVolumeLevelScalar(out var level);
                _endpoint.GetMute(out var muted);
                _state = new VolumeState(level, muted, _device);
            }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException)
            {
                _logger.LogWarning(ex, "Binding to default audio endpoint failed");
                UnbindLocked();
                _state = new VolumeState(0, false, null);
            }
            finally
            {
                ReleaseCom(device);
            }
        }
    }

    private void UnbindLocked()
    {
        if (_endpoint is not null)
        {
            try
            {
                _endpoint.UnregisterControlChangeNotify(_volumeCallback);
            }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException)
            {
            }
            ReleaseCom(_endpoint);
            _endpoint = null;
        }
    }

    private static string? FriendlyName(IMMDevice device)
    {
        IPropertyStore? store = null;
        try
        {
            if (device.OpenPropertyStore(0 /* STGM_READ */, out store) != 0 || store is null)
            {
                return null;
            }
            var key = PROPERTYKEY.DeviceFriendlyName;
            if (store.GetValue(ref key, out var value) != 0)
            {
                return null;
            }
            try
            {
                return value.AsString();
            }
            finally
            {
                Ole32.PropVariantClear(ref value);
            }
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            ReleaseCom(store);
        }
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try
            {
                Marshal.ReleaseComObject(obj);
            }
            catch
            {
            }
        }
    }

    private void OnVolumeNotify(nint data)
    {
        if (data == 0 || _disposed)
        {
            return;
        }
        var n = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(data);
        VolumeState state;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            state = _state = new VolumeState(n.fMasterVolume, n.bMuted != 0, _device);
        }
        Changed?.Invoke(this, (state, n.guidEventContext == _ownContext));
    }

    private void OnDefaultDeviceChanged()
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            Bind();
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Handling default audio device change failed");
        }
    }

    [ComVisible(true)]
    private sealed class VolumeCallback(AudioEndpointService owner) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(nint notifyData)
        {
            try
            {
                owner.OnVolumeNotify(notifyData);
            }
            catch (Exception ex)
            {
                owner._logger.LogDebug(ex, "Volume notification failed");
            }
            return 0;
        }
    }

    [ComVisible(true)]
    private sealed class DeviceCallback(AudioEndpointService owner) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, uint newState)
        {
            try
            {
                if (!owner._disposed)
                {
                    owner.DevicesChanged?.Invoke(owner, EventArgs.Empty);
                }
            }
            catch
            {
            }
            return 0;
        }

        public int OnDeviceAdded(string deviceId) => OnDeviceStateChanged(deviceId, 0);

        public int OnDeviceRemoved(string deviceId) => OnDeviceStateChanged(deviceId, 0);

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
        {
            if (!owner._disposed && flow == EDataFlow.eRender && role == ERole.eMultimedia)
            {
                // Re-binding inside the callback can deadlock Core Audio; hop to the thread pool.
                ThreadPool.QueueUserWorkItem(_ => owner.OnDefaultDeviceChanged());
            }
            return 0;
        }

        public int OnPropertyValueChanged(string deviceId, PROPERTYKEY key) => 0;
    }
}
