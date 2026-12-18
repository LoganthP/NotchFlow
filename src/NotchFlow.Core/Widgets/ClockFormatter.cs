using System.Globalization;

namespace NotchFlow.Core.Widgets;

public readonly record struct ClockReading(DateTimeOffset Local, string Main, string Seconds, string Period, string Date)
{
    public string Time => Main + Seconds + Period;
}

public static class ClockFormatter
{
    public static ClockReading Read(DateTimeOffset instant, ClockOptions options, TimeZoneInfo? fallback = null, CultureInfo? culture = null)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(options.Zone, out var found) ? found : fallback ?? TimeZoneInfo.Local;
        var local = TimeZoneInfo.ConvertTime(instant, zone);
        culture ??= CultureInfo.CurrentCulture;
        try
        {
            if (!string.IsNullOrWhiteSpace(options.Locale)) culture = CultureInfo.GetCultureInfo(options.Locale);
        }
        catch (CultureNotFoundException) { }
        var hour = options.Use24Hour ? (options.LeadingZero ? "HH" : "%H") : (options.LeadingZero ? "hh" : "%h");
        var main = local.ToString(hour, culture) + options.Separator + local.ToString("mm", culture);
        var seconds = options.ShowSeconds || options.Style == ClockStyle.WithSeconds ? options.Separator + local.ToString("ss", culture) : "";
        var period = options.Use24Hour || !options.ShowPeriod ? "" : (" " + local.ToString("tt", culture)).TrimEnd();
        var format = options.DateFormat ?? "ddd d MMM";
        if (!options.ShowWeekday) format = format.Replace("dddd", "").Replace("ddd", "").Trim(' ', ',', '-', '/');
        else if (!format.Contains("ddd", StringComparison.Ordinal)) format = "ddd " + format;
        string date = "";
        if (options.ShowDate && format.Length > 0)
        {
            try { date = local.ToString(format.Length == 1 ? "%" + format : format, culture); }
            catch (FormatException) { date = local.ToString("d", culture); }
        }
        return new(local, main, seconds, period, date);
    }
}
