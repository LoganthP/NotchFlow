using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Widgets;
using NotchFlow.Modules.Productivity;
using NotchFlow.UI.Controls;
using NotchFlow.UI.Visuals;

namespace NotchFlow.UI.Widgets;

/// <summary>
/// Expressive animated weather widget supporting 6 visual styles (Soft 3D, Atmospheric, Illustrated,
/// Detailed, Compact, Minimal), configurable illustration scale/placement/animation, honest offline &amp; stale
/// status reporting, and privacy-respecting automatic location setup.
/// </summary>
public sealed partial class WeatherWidget : WidgetView
{
    private readonly StackPanel _body = new() { Spacing = 8 };
    private readonly WeatherOptions? _optionsOverride;
    private readonly Forecast? _forecastOverride;
    private int _version;
    private bool _busy;

    public WeatherWidget(
        WidgetContext ctx,
        WidgetDescriptor d,
        WidgetPresentation mode,
        WeatherOptions? optionsOverride = null,
        Forecast? forecastOverride = null) : base(ctx, d, mode)
    {
        _optionsOverride = optionsOverride;
        _forecastOverride = forecastOverride;
        Content = _body;
        Unloaded += (_, _) => _version++;
    }

    private WeatherOptions Options => _optionsOverride ?? Ctx.Settings.Widgets.Weather;

    protected override IEnumerable<IDisposable> Subscribe()
    {
        if (_forecastOverride is not null)
        {
            yield break;
        }
        yield return Every(TimeSpan.FromMinutes(Math.Clamp(Options.Minutes, 5, 180)), Refresh);
    }

    public override void Refresh()
    {
        if (!_busy) _ = FetchAsync(++_version);
    }

    private async Task FetchAsync(int version)
    {
        _busy = true;
        var o = Options;
        try
        {
            IReadOnlyList<Forecast> data;
            if (_forecastOverride is not null)
            {
                data = [_forecastOverride];
            }
            else if (Ctx.Simulated)
            {
                data = [SampleForecast(o.Fahrenheit, 2, false)];
            }
            else if (Ctx.Preview && !Ctx.S.Modules.States.Any(m => m.Manifest.Id == "weather" && m.Status == Core.Modules.ModuleStatus.Running))
            {
                _body.Children.Clear();
                _body.Children.Add(Ui.Caption("Enable Weather in Integrations to show live forecasts.", P));
                return;
            }
            else
            {
                if (_body.Children.Count == 0) _body.Children.Add(Ui.Caption("Fetching weather…", P));
                var result = new TaskCompletionSource<IReadOnlyList<Forecast>>(TaskCreationOptions.RunContinuationsAsynchronously);
                Ctx.S.Events.Publish(new WeatherRequest(result));
                data = await result.Task.WaitAsync(TimeSpan.FromSeconds(28));
            }
            if (version != _version) return;

            _body.Children.Clear();
            if (data.Count == 0)
            {
                _body.Children.Add(BuildNoLocationView(o));
                Ctx.ContentChanged?.Invoke();
                return;
            }

            var animate = o.Animated && !Ctx.ReducedMotion && !Ctx.Settings.Appearance.DisableAdvancedEffects;
            var maxCards = Mode == WidgetPresentation.Workspace && IsLargeCard ? 2 : 1;
            foreach (var f in data.Take(maxCards))
            {
                _body.Children.Add(RenderForecast(f, o, animate));
            }
            Ctx.ContentChanged?.Invoke();
        }
        catch (Exception)
        {
            if (version != _version) return;
            _body.Children.Clear();
            _body.Children.Add(Ui.Column(4,
                Ui.Row(6, Ui.Icon("\uE7BA", 14, P.Warning), Ui.Text("Weather unavailable", Fs(13), P.Text, FontWeights.SemiBold)),
                Ui.Caption("Could not reach Open-Meteo. Check your internet connection.", P)));
        }
        finally { _busy = false; }
    }

    private UIElement RenderForecast(Forecast f, WeatherOptions o, bool animate)
    {
        var place = o.ShowLocation ? f.Place : string.Empty;
        var status = f.Status + (f.Updated == default ? string.Empty : $" · {f.Updated.LocalDateTime:t}");
        if (f.Code < 0)
        {
            return Ui.Column(4,
                Ui.Row(6, Ui.Icon("\uE7BA", 14, P.Warning), Ui.Text(string.IsNullOrEmpty(place) ? "Weather unavailable" : place, Fs(13), P.Text, FontWeights.SemiBold)),
                Ui.Caption(status, P));
        }

        var scale = Math.Clamp(o.IllustrationScale, 0.6, 1.5);
        var style = o.Style;
        if (IsCompact)
        {
            var icon = WeatherVisuals.DrawCondition(f.Code, f.Night, 22 * Math.Clamp(scale, 0.8, 1.2), style, animate, o.AnimationIntensity, o.AnimationSpeed);
            var temp = Ui.Text(f.Temperature, Fs(12), P.Text, FontWeights.SemiBold, tabular: true);
            var extra = (f.Status == "Stale" ? "Stale " : string.Empty) + place;
            var row = string.IsNullOrWhiteSpace(extra)
                ? Ui.Row(5, icon, temp)
                : Ui.Row(5, icon, temp, Ui.Text(extra, Fs(11), P.TextSecondary));
            ToolTipService.SetToolTip(row, $"{f.Condition} · {status} · Open-Meteo");
            return row;
        }

        var artSize = style switch
        {
            WeatherIllustrationStyle.Compact => 48 * scale,
            WeatherIllustrationStyle.Minimal => 46 * scale,
            WeatherIllustrationStyle.Detailed => 72 * scale,
            WeatherIllustrationStyle.Atmospheric => 78 * scale,
            _ => 68 * scale,
        };
        var art = WeatherVisuals.DrawCondition(f.Code, f.Night, artSize, style, animate, o.AnimationIntensity, o.AnimationSpeed);
        art.VerticalAlignment = VerticalAlignment.Center;
        art.HorizontalAlignment = HorizontalAlignment.Center;

        var tempSize = style == WeatherIllustrationStyle.Compact ? Fs(24) : Fs(30);
        var tempBlock = Ui.Text(f.Temperature, tempSize, P.Text, FontWeights.SemiBold, tabular: true);

        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(place)) metaParts.Add(place);
        if (o.ShowCondition && !string.IsNullOrWhiteSpace(f.Condition)) metaParts.Add(f.Condition);
        var metaLine = Ui.Text(string.Join(" · ", metaParts), Fs(12), P.TextSecondary);

        var infoCol = Ui.Column(2, tempBlock);
        if (metaParts.Count > 0) infoCol.Children.Add(metaLine);
        if (o.ShowHighLow && !string.IsNullOrWhiteSpace(f.Range))
        {
            infoCol.Children.Add(Ui.Text(f.Range, Fs(11.5), P.TextSecondary, tabular: true));
        }
        infoCol.VerticalAlignment = VerticalAlignment.Center;

        UIElement hero = o.Placement switch
        {
            WeatherIllustrationPlacement.Right => Ui.Grid2(infoCol, art),
            WeatherIllustrationPlacement.Above => Ui.Column(6, art, CenterH(infoCol)),
            WeatherIllustrationPlacement.Background => BuildBackgroundHero(art, infoCol),
            _ => Ui.Row(14, art, infoCol),
        };

        var stack = Ui.Column(8, hero);
        if (o.ShowDetails && style != WeatherIllustrationStyle.Compact && !string.IsNullOrWhiteSpace(f.Details))
        {
            stack.Children.Add(Ui.Caption(f.Details, P));
        }

        if ((style == WeatherIllustrationStyle.Detailed || Mode == WidgetPresentation.Expanded) && !string.IsNullOrWhiteSpace(f.Hours))
        {
            stack.Children.Add(Ui.Text(f.Hours, Fs(11.5), P.TextSecondary, tabular: true, wrap: true, maxLines: 2));
        }

        if ((style == WeatherIllustrationStyle.Detailed || (Mode == WidgetPresentation.Workspace && IsLargeCard)) && !string.IsNullOrWhiteSpace(f.Days))
        {
            stack.Children.Add(Ui.Text(f.Days, Fs(11.5), P.Text, wrap: true, maxLines: 6));
        }

        if (style != WeatherIllustrationStyle.Compact)
        {
            var statusColor = f.Status == "Stale" ? P.Warning : P.TextSecondary;
            stack.Children.Add(Ui.Text(status + " · Open-Meteo", Fs(10.5), statusColor));
        }

        var showBg = o.ShowBackground && style is WeatherIllustrationStyle.Atmospheric or WeatherIllustrationStyle.Soft3D or WeatherIllustrationStyle.Detailed;
        if (!showBg)
        {
            return stack;
        }

        return new Border
        {
            Background = WeatherVisuals.AtmosphericBackdrop(f.Code, f.Night),
            BorderBrush = P.Stroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(14, 12, 14, 12),
            Child = stack,
        };
    }

    private static Grid BuildBackgroundHero(UIElement art, UIElement info)
    {
        art.Opacity = 0.35;
        if (art is FrameworkElement fe)
        {
            fe.HorizontalAlignment = HorizontalAlignment.Right;
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
        return new Grid { Children = { art, info } };
    }

    private StackPanel BuildNoLocationView(WeatherOptions o)
    {
        if (IsCompact)
        {
            return Ui.Row(5, Ui.Icon("\uE81D", 12, AccentBrush), Ui.Text("Set city", Fs(11), P.TextSecondary));
        }

        var col = Ui.Column(6,
            Ui.Row(6, Ui.Icon("\uE81D", 14, AccentBrush), Ui.Text("Choose a weather location", Fs(13), P.Text, FontWeights.SemiBold)),
            Ui.Caption("NotchFlow can detect your approximate city via Windows Location or you can search for any city.", P));

        var actions = Ui.Row(8);
        if (!Ctx.Preview && Ctx.S.Location is not null && !o.AutoLocationDecided)
        {
            var detectBtn = Ui.Pill("Use my location", P, () => _ = DetectLocationOnceAsync(), primary: true, glyph: "\uE81D");
            actions.Children.Add(detectBtn);
        }
        if (Ctx.OpenSettings is not null)
        {
            actions.Children.Add(Ui.Pill("Search city", P, () => Ctx.OpenSettings.Invoke(WidgetCatalog.Weather), glyph: "\uE721"));
        }
        if (actions.Children.Count > 0)
        {
            col.Children.Add(actions);
        }
        return col;
    }

    private async Task DetectLocationOnceAsync()
    {
        if (Ctx.S.Location is null) return;
        _body.Children.Clear();
        _body.Children.Add(Ui.Caption("Requesting approximate Windows location…", P));

        var result = await Ctx.S.Location.DetectApproximateLocationAsync(CancellationToken.None);
        var resolvedName = "Current location";
        string? region = null, country = null;
        if (result.HasCoordinates && result.Latitude is { } lat && result.Longitude is { } lon)
        {
            if (Ctx.S.Geocoding is not null)
            {
                var place = await Ctx.S.Geocoding.ReverseGeocodeAsync(lat, lon, CancellationToken.None);
                if (place is not null)
                {
                    resolvedName = place.Name;
                    region = place.Region;
                    country = place.Country;
                }
            }
            var detected = new WeatherLocation("auto", resolvedName, region, country, lat, lon, true);
            Ctx.S.Settings.Update(s => s with
            {
                Widgets = s.Widgets with
                {
                    Weather = s.Widgets.Weather with
                    {
                        UseAutomaticLocation = true,
                        AutoLocationDecided = true,
                        PermissionStatus = result.Permission,
                        DetectedLocation = detected,
                        DetectedLocationUpdatedAt = DateTimeOffset.UtcNow,
                    },
                },
            });
            Refresh();
        }
        else
        {
            Ctx.S.Settings.Update(s => s with
            {
                Widgets = s.Widgets with
                {
                    Weather = s.Widgets.Weather with
                    {
                        UseAutomaticLocation = false,
                        AutoLocationDecided = true,
                        PermissionStatus = result.Permission,
                    },
                },
            });
            _body.Children.Clear();
            _body.Children.Add(Ui.Column(4,
                Ui.Text("Automatic location unavailable", Fs(13), P.Text, FontWeights.SemiBold),
                Ui.Caption(result.Message ?? "Search for your city in Widget Studio › Weather.", P)));
        }
    }

    private static FrameworkElement CenterH(FrameworkElement e)
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        return e;
    }

    public static Forecast SampleForecast(bool fahrenheit, int code = 2, bool night = false, string place = "Mysuru")
    {
        var (cond, cTemp, cHi, cLo) = WeatherVisuals.Classify(code, night) switch
        {
            WeatherConditionKind.Sunny => ("Clear sky", 29, 32, 20),
            WeatherConditionKind.ClearNight => ("Clear night", 21, 28, 18),
            WeatherConditionKind.PartlyCloudy => ("Partly cloudy", 24, 28, 19),
            WeatherConditionKind.Cloudy => ("Overcast", 22, 25, 18),
            WeatherConditionKind.Rain => ("Rain", 19, 22, 16),
            WeatherConditionKind.Thunderstorm => ("Thunderstorm", 20, 24, 17),
            WeatherConditionKind.Snow => ("Snowfall", -2, 1, -6),
            WeatherConditionKind.Fog => ("Fog", 16, 20, 14),
            _ => ("Partly cloudy", 24, 28, 19),
        };
        string Fmt(int c) => fahrenheit ? $"{Math.Round(c * 9.0 / 5.0 + 32)}°F" : $"{c}°C";
        string FmtShort(int c) => fahrenheit ? $"{Math.Round(c * 9.0 / 5.0 + 32)}°" : $"{c}°";
        return new Forecast(
            place,
            "Sample",
            DateTimeOffset.UtcNow,
            Fmt(cTemp),
            cond,
            $"↑ {FmtShort(cHi)}   ↓ {FmtShort(cLo)}",
            $"Feels {FmtShort(cTemp + 1)} · Humidity 58% · Wind 9 km/h",
            "15h 24°   16h 25°   17h 24°   18h 22°   19h 21°",
            "Today  ↑ 28°  ↓ 19°\nTomorrow  ↑ 29°  ↓ 18°\nSun  ↑ 27°  ↓ 18°",
            code,
            night,
            FmtShort(cHi),
            FmtShort(cLo));
    }
}

/// <summary>Compatibility shim forwarding to <see cref="WeatherVisuals"/>.</summary>
internal static class Sky
{
    internal static Viewbox Draw(int code, bool night, double size, bool animate) =>
        WeatherVisuals.DrawCondition(code, night, size, WeatherIllustrationStyle.Soft3D, animate);
}
