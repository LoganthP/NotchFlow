using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Platform;
using Windows.Devices.Geolocation;

namespace NotchFlow.Windows.Location;

/// <summary>
/// Approximate city-level location using Windows Location Services (<see cref="Geolocator"/>).
/// Requests coarse accuracy (~5 km) only on demand or on explicit user refresh — never tracks continuous GPS.
/// Respects Windows Location Privacy settings and degrades cleanly when permission is denied or disabled.
/// </summary>
public sealed class WindowsLocationService(ILogger<WindowsLocationService>? logger = null) : ILocationService
{
    private readonly ILogger _logger = logger ?? NullLogger<WindowsLocationService>.Instance;

    public async Task<LocationPermissionState> GetPermissionStatusAsync(CancellationToken ct = default)
    {
        try
        {
            var status = await Geolocator.RequestAccessAsync().AsTask(ct).ConfigureAwait(false);
            return MapAccess(status);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return LocationPermissionState.Unknown;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or PlatformNotSupportedException or InvalidOperationException)
        {
            _logger.LogInformation(ex, "Windows location access check unavailable");
            return LocationPermissionState.Unavailable;
        }
    }

    public async Task<LocationResult> DetectApproximateLocationAsync(CancellationToken ct = default)
    {
        try
        {
            var access = await Geolocator.RequestAccessAsync().AsTask(ct).ConfigureAwait(false);
            var mapped = MapAccess(access);
            if (mapped != LocationPermissionState.Allowed)
            {
                return new LocationResult(mapped, null, null, mapped switch
                {
                    LocationPermissionState.Denied => "Location access was denied in Windows settings. Search for a city instead.",
                    _ => "Windows location service is currently unavailable. Search for a city instead.",
                });
            }

            var locator = new Geolocator
            {
                DesiredAccuracy = PositionAccuracy.Default,
                DesiredAccuracyInMeters = 5000, // Approximate city-level accuracy is plenty for weather
            };

            if (locator.LocationStatus == PositionStatus.Disabled)
            {
                return new LocationResult(LocationPermissionState.Disabled, null, null,
                    "Windows location is turned off in Settings › Privacy & security › Location.");
            }
            if (locator.LocationStatus == PositionStatus.NotAvailable)
            {
                return new LocationResult(LocationPermissionState.Unavailable, null, null,
                    "No location provider is available on this PC. Search for a city instead.");
            }

            var pos = await locator.GetGeopositionAsync(
                maximumAge: TimeSpan.FromMinutes(30),
                timeout: TimeSpan.FromSeconds(10)).AsTask(ct).ConfigureAwait(false);

            var coord = pos?.Coordinate?.Point?.Position;
            if (coord is not { } pt || double.IsNaN(pt.Latitude) || double.IsNaN(pt.Longitude))
            {
                return new LocationResult(LocationPermissionState.Unavailable, null, null,
                    "Windows did not return a valid position. Search for a city instead.");
            }

            // Round to ~1 km precision (2 decimal places) so only coarse weather coordinates are stored or sent.
            return new LocationResult(LocationPermissionState.Allowed, Math.Round(pt.Latitude, 2), Math.Round(pt.Longitude, 2), "Detected approximate city location.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new LocationResult(LocationPermissionState.Unknown, null, null, "Location detection cancelled.");
        }
        catch (UnauthorizedAccessException)
        {
            return new LocationResult(LocationPermissionState.Denied, null, null, "Location access is denied by Windows privacy settings.");
        }
        catch (Exception ex) when (ex is COMException or TimeoutException or InvalidOperationException or PlatformNotSupportedException)
        {
            _logger.LogInformation(ex, "Approximate location detection failed");
            return new LocationResult(LocationPermissionState.Unavailable, null, null, "Could not detect location automatically. Search for a city instead.");
        }
    }

    private static LocationPermissionState MapAccess(GeolocationAccessStatus status) => status switch
    {
        GeolocationAccessStatus.Allowed => LocationPermissionState.Allowed,
        GeolocationAccessStatus.Denied => LocationPermissionState.Denied,
        _ => LocationPermissionState.Unavailable,
    };
}
