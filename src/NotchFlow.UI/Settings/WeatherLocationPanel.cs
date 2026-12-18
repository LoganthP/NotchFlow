using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Widgets;
using NotchFlow.Modules.Productivity;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Settings;

/// <summary>
/// User-friendly weather location configuration panel:
/// - Automatic approximate Windows location with consent &amp; permission status
/// - City search via Open-Meteo Geocoding (e.g. "Mysuru, Karnataka, India")
/// - Saved locations list (primary selection, reorder, rename, remove)
/// - Optional collapsed Advanced manual coordinates expander
/// </summary>
public sealed partial class WeatherLocationPanel : UserControl
{
    private readonly AppServices _s;
    private readonly UiPalette _p;
    private readonly Action<Func<WeatherOptions, WeatherOptions>> _change;
    private readonly Action _rebuild;
    private readonly TextBox _searchBox = new() { PlaceholderText = "Search city (e.g. Mysuru, Bengaluru, Tokyo)" };
    private readonly StackPanel _resultsHost = new() { Spacing = 4 };
    private readonly TextBlock _statusText;
    private int _searchVersion;

    public WeatherLocationPanel(
        AppServices s,
        UiPalette p,
        Action<Func<WeatherOptions, WeatherOptions>> change,
        Action rebuild)
    {
        _s = s;
        _p = p;
        _change = change;
        _rebuild = rebuild;
        _statusText = Ui.Text(string.Empty, 11.5, p.TextSecondary, wrap: true, maxLines: 3);

        var o = s.Settings.Current.Widgets.Weather;
        var root = Ui.Column(Ui.S3);

        // 1. Automatic location section
        var permText = FormatPermission(o.PermissionStatus);
        var permBrush = o.PermissionStatus == LocationPermissionState.Allowed ? p.Success
            : o.PermissionStatus is LocationPermissionState.Denied or LocationPermissionState.Disabled ? p.Warning
            : p.TextSecondary;

        var autoHeader = Ui.Grid2(
            Ui.Column(2,
                Ui.Text("Automatic location (recommended)", 13, p.Text, FontWeights.SemiBold),
                Ui.Text("Uses approximate Windows location only to find your city for weather. Never tracks precise GPS.", 11.5, p.TextSecondary, wrap: true, maxLines: 3)),
            Studio.Toggle(o.UseAutomaticLocation, on =>
            {
                if (on && o.DetectedLocation is null)
                {
                    _ = DetectLocationAsync(userTriggered: true);
                }
                else
                {
                    _change(x => x with { UseAutomaticLocation = on, AutoLocationDecided = true });
                    TriggerWeatherRefresh();
                    _rebuild();
                }
            }));

        var detectedRow = Ui.Grid2(
            Ui.Column(1,
                Ui.Text("Detected city", 11.5, p.TextSecondary),
                Ui.Text(o.DetectedLocation?.DisplayName ?? (o.UseAutomaticLocation ? "Not detected yet" : "Automatic location off"), 13, p.Text, FontWeights.SemiBold)),
            Ui.Status(permText, permBrush, p));

        var autoActions = Ui.Row(Ui.S2,
            Ui.Pill("Use my current location", p, () => _ = DetectLocationAsync(userTriggered: true), primary: o.DetectedLocation is null, glyph: "\uE81D"),
            Ui.Pill("Refresh location", p, () => _ = DetectLocationAsync(userTriggered: true), glyph: "\uE72C"));

        root.Children.Add(autoHeader);
        root.Children.Add(detectedRow);
        root.Children.Add(autoActions);
        root.Children.Add(_statusText);

        // 2. City search section
        AutomationProperties.SetName(_searchBox, "Search city or region");
        Studio.OnEnter(_searchBox, () => _ = SearchCitiesAsync());
        var searchBar = Ui.Grid2(_searchBox, Ui.Pill("Search", p, () => _ = SearchCitiesAsync(), glyph: "\uE721"));
        searchBar.ColumnSpacing = 6;

        root.Children.Add(Ui.Column(Ui.S2,
            Ui.Text("Search city or region", 13, p.Text, FontWeights.SemiBold),
            Ui.Caption("Type a city name such as Mysuru, Bengaluru, London, New York, or Tokyo.", p),
            searchBar,
            _resultsHost));

        // 3. Saved locations section
        root.Children.Add(BuildSavedLocations(o));

        // 4. Optional collapsed Advanced manual coordinates
        root.Children.Add(BuildAdvancedCoordinates());

        Unloaded += (_, _) => _searchVersion++;

        Content = root;
    }

    private StackPanel BuildSavedLocations(WeatherOptions o)
    {
        var col = Ui.Column(Ui.S2, Ui.Text("Saved locations", 13, _p.Text, FontWeights.SemiBold));
        if (o.SavedLocations.Count == 0)
        {
            col.Children.Add(Ui.Caption("No saved cities yet. Search above to add one, or enable automatic location.", _p));
            return col;
        }

        for (var i = 0; i < o.SavedLocations.Count; i++)
        {
            var idx = i;
            var loc = o.SavedLocations[i];
            var isPrimary = !o.UseAutomaticLocation && (o.PrimaryLocationId == loc.Id || (o.PrimaryLocationId is null && i == 0));

            var nameBox = new TextBlock
            {
                Text = loc.DisplayName,
                FontSize = 12.5,
                FontWeight = isPrimary ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = _p.Text,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var sub = Ui.Text(
                isPrimary ? "Primary location" : $"{loc.Latitude:0.##}, {loc.Longitude:0.##}",
                11,
                isPrimary ? _p.Accent : _p.TextSecondary);

            var btns = Ui.Row(2);
            if (!isPrimary)
            {
                btns.Children.Add(Ui.IconButton("\uE734", "Set as primary location", _p, () =>
                {
                    _change(x => x with { UseAutomaticLocation = false, PrimaryLocationId = loc.Id });
                    TriggerWeatherRefresh();
                    _rebuild();
                }, 26, 11));
            }
            if (idx > 0)
            {
                btns.Children.Add(Ui.IconButton("\uE70E", "Move up", _p, () => MoveSaved(idx, -1), 26, 11));
            }
            if (idx < o.SavedLocations.Count - 1)
            {
                btns.Children.Add(Ui.IconButton("\uE70D", "Move down", _p, () => MoveSaved(idx, +1), 26, 11));
            }
            btns.Children.Add(Ui.IconButton("\uE70F", "Rename location", _p, () => ShowRenameInline(col, loc), 26, 11));
            btns.Children.Add(Ui.IconButton("\uE74D", "Remove location", _p, () =>
            {
                var remaining = o.SavedLocations.Where(x => x.Id != loc.Id).ToList();
                var nextPrimary = o.PrimaryLocationId == loc.Id ? remaining.FirstOrDefault()?.Id : o.PrimaryLocationId;
                _change(x => x with { SavedLocations = remaining, PrimaryLocationId = nextPrimary });
                TriggerWeatherRefresh();
                _rebuild();
            }, 26, 11));

            var card = new Border
            {
                Background = _p.Interactive,
                BorderBrush = isPrimary ? _p.Accent : _p.Stroke,
                BorderThickness = new Thickness(isPrimary ? 1.5 : 1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 7, 6, 7),
                Child = Ui.Grid2(Ui.Column(1, nameBox, sub), btns),
            };
            col.Children.Add(card);
        }

        return col;
    }

    private void ShowRenameInline(StackPanel container, WeatherLocation loc)
    {
        var box = new TextBox { Text = loc.Name, PlaceholderText = "Display name", Width = 160 };
        var save = Ui.Pill("Save", _p, () =>
        {
            var trimmed = box.Text.Trim();
            if (trimmed.Length == 0) return;
            _change(x => x with
            {
                SavedLocations = [.. x.SavedLocations.Select(l => l.Id == loc.Id ? l with { Name = trimmed } : l)],
            });
            TriggerWeatherRefresh();
            _rebuild();
        }, primary: true);
        var cancel = Ui.Pill("Cancel", _p, _rebuild);
        container.Children.Add(Ui.Row(6, box, save, cancel));
    }

    private Expander BuildAdvancedCoordinates()
    {
        var nameBox = new TextBox { PlaceholderText = "Name (e.g. Observatory)" };
        var latBox = new TextBox { PlaceholderText = "Latitude (-90 to 90)", Width = 120 };
        var lonBox = new TextBox { PlaceholderText = "Longitude (-180 to 180)", Width = 120 };
        var err = Ui.Text(string.Empty, 11, _p.Error);

        var addBtn = Ui.Pill("Add coordinates", _p, () =>
        {
            if (!double.TryParse(latBox.Text.Trim(), CultureInfo.InvariantCulture, out var lat) || lat is < -90 or > 90 ||
                !double.TryParse(lonBox.Text.Trim(), CultureInfo.InvariantCulture, out var lon) || lon is < -180 or > 180)
            {
                err.Text = "Enter valid decimal latitude (-90..90) and longitude (-180..180).";
                return;
            }
            var label = string.IsNullOrWhiteSpace(nameBox.Text) ? $"{lat:0.##}, {lon:0.##}" : nameBox.Text.Trim();
            AddLocation(new WeatherLocation("coord-" + Guid.NewGuid().ToString("N")[..8], label, null, null, Math.Round(lat, 4), Math.Round(lon, 4), false));
        });

        var inner = Ui.Column(Ui.S2,
            Ui.Caption("Optional manual entry for custom coordinates. Most users should use automatic location or city search above.", _p),
            nameBox,
            Ui.Row(Ui.S2, latBox, lonBox),
            addBtn,
            err);

        return new Expander
        {
            Header = Ui.Text("Advanced: manual coordinates", 12, _p.TextSecondary),
            Content = inner,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = false,
        };
    }

    private async Task DetectLocationAsync(bool userTriggered)
    {
        _statusText.Foreground = _p.TextSecondary;
        _statusText.Text = "Requesting approximate location from Windows…";

        if (_s.Location is null)
        {
            _statusText.Foreground = _p.Warning;
            _statusText.Text = "Windows location service is unavailable on this system. Use city search below.";
            return;
        }

        var result = await _s.Location.DetectApproximateLocationAsync(CancellationToken.None);
        if (!result.HasCoordinates || result.Latitude is not { } lat || result.Longitude is not { } lon)
        {
            _change(x => x with
            {
                UseAutomaticLocation = false,
                AutoLocationDecided = true,
                PermissionStatus = result.Permission,
            });
            _statusText.Foreground = _p.Warning;
            _statusText.Text = result.Message ?? "Could not detect your location. Search for a city below instead.";
            if (userTriggered) _rebuild();
            return;
        }

        var name = "Current location";
        string? region = null, country = null;
        if (_s.Geocoding is not null)
        {
            _statusText.Text = "Resolving city name…";
            var place = await _s.Geocoding.ReverseGeocodeAsync(lat, lon, CancellationToken.None);
            if (place is not null)
            {
                name = place.Name;
                region = place.Region;
                country = place.Country;
            }
        }

        var detected = new WeatherLocation("auto", name, region, country, lat, lon, true);
        _change(x => x with
        {
            UseAutomaticLocation = true,
            AutoLocationDecided = true,
            PermissionStatus = result.Permission,
            DetectedLocation = detected,
            DetectedLocationUpdatedAt = DateTimeOffset.UtcNow,
        });
        _statusText.Foreground = _p.Success;
        _statusText.Text = $"Detected {detected.DisplayName}.";
        TriggerWeatherRefresh();
        _rebuild();
    }

    private async Task SearchCitiesAsync()
    {
        var query = _searchBox.Text?.Trim() ?? string.Empty;
        _resultsHost.Children.Clear();
        if (query.Length < 2)
        {
            _resultsHost.Children.Add(Ui.Caption("Enter at least 2 characters to search.", _p));
            return;
        }
        if (_s.Geocoding is null)
        {
            _resultsHost.Children.Add(Ui.Caption("City search service is unavailable.", _p));
            return;
        }

        var version = ++_searchVersion;

        _resultsHost.Children.Add(Ui.Caption($"Searching for \"{query}\"…", _p));
        try
        {
            var results = await _s.Geocoding.SearchCitiesAsync(query, CancellationToken.None);
            if (version != _searchVersion) return;
            _resultsHost.Children.Clear();
            if (results.Count == 0)
            {
                _resultsHost.Children.Add(Ui.Caption("No matching cities found. Check spelling or try a nearby city.", _p));
                return;
            }

            foreach (var city in results.Take(6))
            {
                var picked = city;
                var row = Ui.Grid2(
                    Ui.Column(1,
                        Ui.Text(picked.DisplayName, 12.5, _p.Text, FontWeights.SemiBold),
                        Ui.Text($"{picked.Latitude:0.##}, {picked.Longitude:0.##}", 10.5, _p.TextSecondary)),
                    Ui.Pill("Select", _p, () => AddLocation(picked), primary: true));
                _resultsHost.Children.Add(new Border
                {
                    Background = _p.Surface,
                    BorderBrush = _p.Stroke,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 6, 8, 6),
                    Child = row,
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            _resultsHost.Children.Clear();
            _resultsHost.Children.Add(Ui.Caption("City search failed. Check your internet connection and try again.", _p));
        }
    }

    private void AddLocation(WeatherLocation loc)
    {
        var cur = _s.Settings.Current.Widgets.Weather;
        var list = cur.SavedLocations.Where(x => x.Id != loc.Id).ToList();
        list.Insert(0, loc);
        if (list.Count > 10) list = list.Take(10).ToList();

        _change(x => x with
        {
            UseAutomaticLocation = false,
            AutoLocationDecided = true,
            PrimaryLocationId = loc.Id,
            SavedLocations = list,
        });
        _resultsHost.Children.Clear();
        _searchBox.Text = string.Empty;
        TriggerWeatherRefresh();
        _rebuild();
    }

    private void MoveSaved(int index, int delta)
    {
        var list = _s.Settings.Current.Widgets.Weather.SavedLocations.ToList();
        var next = Math.Clamp(index + delta, 0, list.Count - 1);
        if (next == index) return;
        var item = list[index];
        list.RemoveAt(index);
        list.Insert(next, item);
        _change(x => x with { SavedLocations = list });
        TriggerWeatherRefresh();
        _rebuild();
    }

    private void TriggerWeatherRefresh()
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<Forecast>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _s.Events.Publish(new WeatherRequest(tcs, ForceRefresh: true));
    }

    private static string FormatPermission(LocationPermissionState status) => status switch
    {
        LocationPermissionState.Allowed => "Location allowed",
        LocationPermissionState.Denied => "Permission denied",
        LocationPermissionState.Disabled => "Disabled in Windows",
        LocationPermissionState.Unavailable => "Unavailable",
        _ => "Not requested",
    };
}
