using System.Globalization;

namespace WhisperDesk.Update;

public sealed class SemanticVersion : IComparable<SemanticVersion>, IEquatable<SemanticVersion>
{
    private readonly string[] prereleaseIdentifiers;

    private SemanticVersion(int major, int minor, int patch, string? prerelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = prerelease;
        prereleaseIdentifiers = prerelease?.Split('.') ?? [];
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    public string? Prerelease { get; }

    public bool IsPrerelease => Prerelease is not null;

    public static SemanticVersion Parse(string value) =>
        TryParse(value, out var version)
            ? version
            : throw new FormatException($"'{value}' is not a valid semantic version.");

    public static bool TryParse(string? value, out SemanticVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var candidate = value.Trim();
        if (candidate.StartsWith('v'))
        {
            candidate = candidate[1..];
        }

        var buildIndex = candidate.IndexOf('+');
        if (buildIndex >= 0)
        {
            var build = candidate[(buildIndex + 1)..];
            if (candidate.IndexOf('+', buildIndex + 1) >= 0 || !IsValidIdentifiers(build, allowNumericLeadingZero: true))
            {
                return false;
            }

            candidate = candidate[..buildIndex];
        }

        var prereleaseIndex = candidate.IndexOf('-');
        var core = prereleaseIndex >= 0 ? candidate[..prereleaseIndex] : candidate;
        var prerelease = prereleaseIndex >= 0 ? candidate[(prereleaseIndex + 1)..] : null;
        var coreParts = core.Split('.');
        if (coreParts.Length != 3 ||
            !TryParseCore(coreParts[0], out var major) ||
            !TryParseCore(coreParts[1], out var minor) ||
            !TryParseCore(coreParts[2], out var patch) ||
            (prerelease is not null && !IsValidPrerelease(prerelease)))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, prerelease);
        return true;
    }

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var coreComparison = Major.CompareTo(other.Major);
        if (coreComparison == 0) coreComparison = Minor.CompareTo(other.Minor);
        if (coreComparison == 0) coreComparison = Patch.CompareTo(other.Patch);
        if (coreComparison != 0) return coreComparison;

        if (Prerelease is null) return other.Prerelease is null ? 0 : 1;
        if (other.Prerelease is null) return -1;

        var commonLength = Math.Min(prereleaseIdentifiers.Length, other.prereleaseIdentifiers.Length);
        for (var index = 0; index < commonLength; index++)
        {
            var left = prereleaseIdentifiers[index];
            var right = other.prereleaseIdentifiers[index];
            var leftNumeric = left.All(char.IsAsciiDigit);
            var rightNumeric = right.All(char.IsAsciiDigit);
            int comparison;
            if (leftNumeric && rightNumeric)
            {
                comparison = left.Length.CompareTo(right.Length);
                if (comparison == 0)
                {
                    comparison = string.CompareOrdinal(left, right);
                }
            }
            else if (leftNumeric != rightNumeric)
            {
                comparison = leftNumeric ? -1 : 1;
            }
            else
            {
                comparison = string.CompareOrdinal(left, right);
            }

            if (comparison != 0) return comparison;
        }

        return prereleaseIdentifiers.Length.CompareTo(other.prereleaseIdentifiers.Length);
    }

    public bool Equals(SemanticVersion? other) => CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is SemanticVersion other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, Prerelease);

    public override string ToString() => $"{Major}.{Minor}.{Patch}{(Prerelease is null ? string.Empty : $"-{Prerelease}")}";

    public static bool operator >(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) > 0;

    public static bool operator <(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) < 0;

    public static bool operator >=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) >= 0;

    public static bool operator <=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) <= 0;

    public static bool operator ==(SemanticVersion? left, SemanticVersion? right) =>
        ReferenceEquals(left, right) || (left is not null && left.Equals(right));

    public static bool operator !=(SemanticVersion? left, SemanticVersion? right) => !(left == right);

    private static bool TryParseCore(string value, out int parsed)
    {
        parsed = 0;
        return value.Length > 0 &&
            (value.Length == 1 || value[0] != '0') &&
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed);
    }

    private static bool IsValidPrerelease(string value)
    {
        return IsValidIdentifiers(value, allowNumericLeadingZero: false);
    }

    private static bool IsValidIdentifiers(string value, bool allowNumericLeadingZero) =>
        value.Split('.').All(identifier =>
            identifier.Length > 0 &&
            identifier.All(character => char.IsAsciiLetterOrDigit(character) || character == '-') &&
            (allowNumericLeadingZero || !identifier.All(char.IsAsciiDigit) || identifier.Length == 1 || identifier[0] != '0'));
}
