using System.Globalization;

namespace NotchFlow.Infrastructure.Updates;

/// <summary>SemVer 2.0 version with precedence rules for pre-release identifiers. Build metadata is ignored.</summary>
public sealed record SemanticVersion(int Major, int Minor, int Patch, string? Prerelease = null) : IComparable<SemanticVersion>
{
    public bool IsPrerelease => !string.IsNullOrEmpty(Prerelease);

    public static bool TryParse(string? text, out SemanticVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var core = text.Split('+', 2)[0];
        var dash = core.IndexOf('-', StringComparison.Ordinal);
        var pre = dash >= 0 ? core[(dash + 1)..] : null;
        var nums = (dash >= 0 ? core[..dash] : core).Split('.');
        if (nums.Length != 3 || (pre is not null && (pre.Length == 0 || pre.Split('.').Any(string.IsNullOrEmpty))))
        {
            return false;
        }
        if (!int.TryParse(nums[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ma)
            || !int.TryParse(nums[1], NumberStyles.None, CultureInfo.InvariantCulture, out var mi)
            || !int.TryParse(nums[2], NumberStyles.None, CultureInfo.InvariantCulture, out var pa))
        {
            return false;
        }
        version = new SemanticVersion(ma, mi, pa, pre);
        return true;
    }

    public static SemanticVersion Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"'{text}' is not a semantic version.");

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        // A pre-release has lower precedence than the release.
        if (!IsPrerelease) return other.IsPrerelease ? 1 : 0;
        if (!other.IsPrerelease) return -1;

        var a = Prerelease!.Split('.');
        var b = other.Prerelease!.Split('.');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var aNum = int.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var ai);
            var bNum = int.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var bi);
            c = (aNum, bNum) switch
            {
                (true, true) => ai.CompareTo(bi),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(a[i], b[i]),
            };
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }

    public static bool operator <(SemanticVersion? left, SemanticVersion? right) => Compare(left, right) < 0;
    public static bool operator <=(SemanticVersion? left, SemanticVersion? right) => Compare(left, right) <= 0;
    public static bool operator >(SemanticVersion? left, SemanticVersion? right) => Compare(left, right) > 0;
    public static bool operator >=(SemanticVersion? left, SemanticVersion? right) => Compare(left, right) >= 0;

    private static int Compare(SemanticVersion? a, SemanticVersion? b) => a is null ? (b is null ? 0 : -1) : a.CompareTo(b);

    public override string ToString() => IsPrerelease ? $"{Major}.{Minor}.{Patch}-{Prerelease}" : $"{Major}.{Minor}.{Patch}";
}
