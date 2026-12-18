using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Widgets;

namespace NotchFlow.Infrastructure.Weather;

/// <summary>
/// Resolves city search queries into coordinates via Open-Meteo's documented Geocoding API, and reverse-geocodes
/// approximate coordinates into human-readable city/region/country names. Never throws on network failures.
/// </summary>
public sealed class GeocodingService : IGeocodingService
{
    private readonly HttpClient _http;
    private readonly ILogger _logger;
    private readonly Dictionary<string, IReadOnlyList<WeatherLocation>> _searchCache = new(StringComparer.OrdinalIgnoreCase);

    public GeocodingService(HttpClient? http = null, ILogger<GeocodingService>? logger = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 256 * 1024 };
        _logger = logger ?? NullLogger<GeocodingService>.Instance;
    }

    public async Task<IReadOnlyList<WeatherLocation>> SearchCitiesAsync(string query, CancellationToken ct = default)
    {
        var q = query?.Trim() ?? string.Empty;
        if (q.Length < 2)
        {
            return [];
        }
        if (_searchCache.TryGetValue(q, out var cached))
        {
            return cached;
        }
        try
        {
            var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(q)}&count=6&language=en&format=json";
            var json = await _http.GetStringAsync(url, ct).ConfigureAwait(false);
            var parsed = ParseSearchResponse(json);
            if (_searchCache.Count >= 32)
            {
                _searchCache.Clear();
            }
            _searchCache[q] = parsed;
            return parsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return [];
        }
        catch (Exception ex)
        {
            _logger.LogInformation(ex, "City search failed for query");
            return [];
        }
    }

    public async Task<WeatherLocation?> ReverseGeocodeAsync(double latitude, double longitude, CancellationToken ct = default)
    {
        if (latitude is not (>= -90 and <= 90) || longitude is not (>= -180 and <= 180))
        {
            return null;
        }
        var lat = Math.Round(latitude, 2);
        var lon = Math.Round(longitude, 2);
        try
        {
            var url = FormattableString.Invariant(
                $"https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={lat:0.##}&longitude={lon:0.##}&localityLanguage=en");
            var json = await _http.GetStringAsync(url, ct).ConfigureAwait(false);
            var parsed = ParseReverseResponse(json, lat, lon);
            if (parsed is not null)
            {
                return parsed;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogInformation(ex, "Reverse geocoding unavailable; using approximate label");
        }
        return new WeatherLocation("auto", "Current location", null, null, lat, lon, IsAutomatic: true);
    }

    public static IReadOnlyList<WeatherLocation> ParseSearchResponse(string json)
    {
        var list = new List<WeatherLocation>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return list;
        }
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return list; }
        using (doc)
        {
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in results.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var n) ? n.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }
            if (!item.TryGetProperty("latitude", out var latEl) || latEl.ValueKind != JsonValueKind.Number
                || !item.TryGetProperty("longitude", out var lonEl) || lonEl.ValueKind != JsonValueKind.Number)
            {
                continue;
            }
            var lat = Math.Round(latEl.GetDouble(), 4);
            var lon = Math.Round(lonEl.GetDouble(), 4);
            var region = item.TryGetProperty("admin1", out var r) ? r.GetString()?.Trim() : null;
            var country = item.TryGetProperty("country", out var c) ? c.GetString()?.Trim() : null;
            var id = item.TryGetProperty("id", out var idEl)
                ? "city-" + idEl.ToString()
                : FormattableString.Invariant($"city-{lat:0.##}-{lon:0.##}");
            list.Add(new WeatherLocation(id, name, region, country, lat, lon, IsAutomatic: false));
        }
        }
        return list;
    }

    public static WeatherLocation? ParseReverseResponse(string json, double lat, double lon)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
        using (doc)
        {
        var root = doc.RootElement;
        var city = ReadString(root, "city") ?? ReadString(root, "locality");
        var region = ReadString(root, "principalSubdivision");
        var country = ReadString(root, "countryName");
        if (string.IsNullOrWhiteSpace(city))
        {
            city = region ?? country;
        }
        if (string.IsNullOrWhiteSpace(city))
        {
            return null;
        }
        // Avoid duplicating region when it matches city
        if (string.Equals(region, city, StringComparison.OrdinalIgnoreCase))
        {
            region = null;
        }
        return new WeatherLocation("auto", city, region, country, lat, lon, IsAutomatic: true);
        }
    }

    private static string? ReadString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? (prop.GetString()?.Trim() is { Length: > 0 } s ? s : null)
            : null;
}
