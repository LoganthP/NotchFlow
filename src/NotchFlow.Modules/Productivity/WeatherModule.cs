using System.Globalization;
using System.Text.Json;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Widgets;

namespace NotchFlow.Modules.Productivity;

public record WeatherRequest(TaskCompletionSource<IReadOnlyList<Forecast>> Result, bool ForceRefresh = false);
public record WeatherUpdated(Forecast Primary);

public record Forecast(
    string Place,
    string Status,
    DateTimeOffset Updated,
    string Temperature = "",
    string Condition = "",
    string Range = "",
    string Details = "",
    string Hours = "",
    string Days = "",
    int Code = -1,
    bool Night = false,
    string High = "",
    string Low = "");

/// <summary>
/// Demand-driven weather provider using Open-Meteo (non-commercial, CC BY 4.0).
/// Resolves user-selected saved cities or consented approximate automatic location — never silently defaults
/// to an unrelated city. Only coordinates necessary for the weather query are transmitted.
/// </summary>
public sealed class WeatherModule : ModuleBase
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 512000 };
    private static readonly SemaphoreSlim Gate = new(1);
    private readonly Dictionary<string, (DateTimeOffset Next, Forecast Data)> _cache = [];

    public static Forecast? LatestPrimary { get; private set; }

    public override ModuleManifest Manifest { get; } = Manifest_("weather", "Weather",
        "Current weather and forecasts from Open-Meteo using automatic approximate location or saved cities.",
        ModuleCapability.Network, [], enabledByDefault: false);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        var stop = new CancellationTokenSource();
        var token = stop.Token;
        Track(Context.Events.Subscribe<WeatherRequest>(q => _ = RespondAsync(q, Context.Settings.Options.Weather, token)));
        Track(stop.Cancel);
        Track(stop);
        return Task.CompletedTask;
    }

    /// <summary>Resolves the ordered list of active locations from structured settings (with legacy fallback).</summary>
    public static IReadOnlyList<WeatherLocation> ResolveActiveLocations(WeatherOptions options)
    {
        var list = new List<WeatherLocation>();
        if (options.UseAutomaticLocation && options.DetectedLocation is { } auto)
        {
            list.Add(auto);
        }

        if (options.SavedLocations is { Count: > 0 })
        {
            var primary = options.PrimaryLocationId is { } pid
                ? options.SavedLocations.FirstOrDefault(l => l.Id == pid)
                : null;
            if (primary is not null && !list.Any(x => x.Id == primary.Id))
            {
                list.Add(primary);
            }
            foreach (var loc in options.SavedLocations)
            {
                if (!list.Any(x => x.Id == loc.Id))
                {
                    list.Add(loc);
                }
            }
        }

        // Legacy fallback only when no structured locations exist yet and manual coordinates were explicitly set.
        if (list.Count == 0 && !string.IsNullOrWhiteSpace(options.Locations))
        {
            var i = 0;
            foreach (var entry in options.Locations.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(3))
            {
                if (TryLocationCoords(entry, out var name, out var lat, out var lon))
                {
                    list.Add(new WeatherLocation($"legacy-{++i}", name, null, null, lat, lon, false));
                }
            }
        }

        return list.Take(3).ToList();
    }

    private async Task RespondAsync(WeatherRequest request, WeatherOptions options, CancellationToken token)
    {
        var list = new List<Forecast>();
        try
        {
            await Gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var locations = ResolveActiveLocations(options);
                if (locations.Count == 0)
                {
                    // Never fabricate weather or silently default to London.
                    request.Result.TrySetResult([]);
                    return;
                }

                foreach (var loc in locations)
                {
                    if (loc.Latitude is not (>= -90 and <= 90) || loc.Longitude is not (>= -180 and <= 180))
                    {
                        list.Add(new(loc.Name, "Invalid location", default));
                        continue;
                    }
                    var coords = FormattableString.Invariant($"latitude={loc.Latitude:0.####}&longitude={loc.Longitude:0.####}");
                    var key = $"{coords}/{options.Fahrenheit}/{options.Days}";
                    var now = DateTimeOffset.UtcNow;
                    _cache.TryGetValue(key, out var cached);
                    if (!request.ForceRefresh && cached.Next > now)
                    {
                        var item = cached.Data with { Place = loc.Name, Status = cached.Data.Status == "Live" ? "Cached" : cached.Data.Status };
                        list.Add(item);
                        continue;
                    }
                    var url = "https://api.open-meteo.com/v1/forecast?" + coords +
                        "&timezone=auto&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,wind_speed_10m,is_day" +
                        "&hourly=temperature_2m,precipitation_probability&daily=temperature_2m_max,temperature_2m_min,sunrise,sunset" +
                        "&forecast_days=" + Math.Clamp(options.Days, 1, 7) + (options.Fahrenheit ? "&temperature_unit=fahrenheit" : "");
                    Forecast data;
                    try
                    {
                        var json = await Client.GetStringAsync(url, token).ConfigureAwait(false);
                        data = Parse(loc.Name, json, now);
                    }
                    catch (HttpRequestException) when (!token.IsCancellationRequested)
                    {
                        data = cached.Data is { Temperature.Length: > 0 } old
                            ? old with { Place = loc.Name, Status = "Stale (offline)" }
                            : new(loc.Name, "Offline · unable to reach weather service", default);
                    }
                    catch (Exception) when (!token.IsCancellationRequested)
                    {
                        data = cached.Data is { Temperature.Length: > 0 } old
                            ? old with { Place = loc.Name, Status = "Stale" }
                            : new(loc.Name, "Weather provider unavailable", default);
                    }
                    if (_cache.Count >= 16)
                    {
                        _cache.Remove(_cache.Keys.First());
                    }
                    _cache[key] = (now.AddMinutes(data.Status == "Live" ? Math.Clamp(options.Minutes, 15, 180) : 10), data);
                    list.Add(data);
                }

                if (list.FirstOrDefault(f => f.Code >= 0) is { } primary)
                {
                    LatestPrimary = primary;
                    Context.Events.Publish(new WeatherUpdated(primary));
                }
            }
            finally
            {
                Gate.Release();
            }
        }
        catch (Exception)
        {
            list.Clear();
        }
        finally
        {
            request.Result.TrySetResult(list);
        }
    }

    public static bool TryLocation(string value, out string name, out string coordinates)
    {
        if (TryLocationCoords(value, out name, out var lat, out var lon))
        {
            coordinates = FormattableString.Invariant($"latitude={lat}&longitude={lon}");
            return true;
        }
        coordinates = "";
        return false;
    }

    public static bool TryLocationCoords(string value, out string name, out double lat, out double lon)
    {
        var parts = value.Split('|', StringSplitOptions.TrimEntries);
        name = parts.Length > 0 ? parts[0] : "";
        lat = lon = 0;
        return parts.Length == 3 && name.Length > 0
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out lat) && lat is >= -90 and <= 90
            && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out lon) && lon is >= -180 and <= 180;
    }

    public static Forecast Parse(string place, string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var c = root.GetProperty("current");
        var h = root.GetProperty("hourly");
        var d = root.GetProperty("daily");
        var units = root.GetProperty("current_units").GetProperty("temperature_2m").GetString();
        var code = c.GetProperty("weather_code").GetInt32();
        var night = c.GetProperty("is_day").GetInt32() == 0;
        var condition = code switch
        {
            0 => night ? "Clear night" : "Sunny",
            1 or 2 => night ? "Partly cloudy night" : "Partly cloudy",
            3 => "Overcast",
            45 or 48 => "Fog",
            >= 95 => "Thunderstorm",
            >= 71 and <= 77 or 85 or 86 => "Snow",
            >= 51 and <= 57 => "Drizzle",
            _ => "Rain",
        };
        string Temp(JsonElement e) => e.ValueKind == JsonValueKind.Number ? $"{e.GetDouble():0.#}°" : "—";
        var high0 = Temp(d.GetProperty("temperature_2m_max")[0]);
        var low0 = Temp(d.GetProperty("temperature_2m_min")[0]);
        string Range(int i) => $"↑ {Temp(d.GetProperty("temperature_2m_max")[i])}   ↓ {Temp(d.GetProperty("temperature_2m_min")[i])}";
        var time = c.GetProperty("time").GetDateTime();
        var times = h.GetProperty("time");
        var i = Math.Max(0, times.EnumerateArray().Count(x => x.GetDateTime() <= time) - 1);
        var hours = Enumerable.Range(i, Math.Min(6, times.GetArrayLength() - i)).Select(j =>
            $"{times[j].GetDateTime():HH:mm}  {Temp(h.GetProperty("temperature_2m")[j])}");
        var days = Enumerable.Range(0, d.GetProperty("time").GetArrayLength()).Select(j => $"{d.GetProperty("time")[j].GetDateTime():ddd}   {Range(j)}");
        return new(
            place,
            "Live",
            now,
            $"{c.GetProperty("temperature_2m").GetDouble():0.#}{units}",
            condition,
            Range(0),
            $"Feels like {Temp(c.GetProperty("apparent_temperature"))}   ·   Humidity {c.GetProperty("relative_humidity_2m")}%   ·   Rain {h.GetProperty("precipitation_probability")[i]}%\nWind {c.GetProperty("wind_speed_10m")} km/h   ·   Sunrise {d.GetProperty("sunrise")[0].GetDateTime():HH:mm}   ·   Sunset {d.GetProperty("sunset")[0].GetDateTime():HH:mm}",
            string.Join("    ", hours),
            string.Join("\n", days),
            code,
            night,
            high0,
            low0);
    }
}
