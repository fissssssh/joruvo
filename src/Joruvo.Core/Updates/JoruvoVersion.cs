using System.Globalization;

namespace Joruvo.Core.Updates;

/// <summary>
/// Application version in the form <c>major.minor.patch[.revision][-pre.release]</c>. Release tags and
/// assembly versions are normalised to this shape before comparison. A pre-release keeps its suffix
/// and sorts below the same numeric version, so a nightly build is offered the stable release it
/// previews while staying above the previous stable version.
/// </summary>
public readonly record struct JoruvoVersion(
    int Major,
    int Minor,
    int Patch,
    int Revision = 0,
    string? PreRelease = null)
    : IComparable<JoruvoVersion>
{
    /// <summary>Parses <c>0.6.2</c>, <c>v0.6.2</c>, <c>0.6.2-beta.1</c> or <c>0.6.2.0</c>.</summary>
    public static bool TryParse(string? text, out JoruvoVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
        {
            value = value[1..];
        }

        // Build metadata does not participate in ordering.
        var metadata = value.IndexOf('+');
        if (metadata >= 0)
        {
            value = value[..metadata];
        }

        // The pre-release suffix identifies nightly builds and must survive parsing so the update
        // check does not mistake them for the stable release with the same numeric version.
        string? preRelease = null;
        var dash = value.IndexOf('-');
        if (dash >= 0)
        {
            preRelease = value[(dash + 1)..].Trim();
            value = value[..dash];
        }

        var parts = value.Split('.');
        if (parts.Length is < 1 or > 4)
        {
            return false;
        }

        Span<int> numbers = stackalloc int[4];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return false;
            }

            numbers[index] = number;
        }

        version = new JoruvoVersion(
            numbers[0],
            numbers[1],
            numbers[2],
            numbers[3],
            string.IsNullOrEmpty(preRelease) ? null : preRelease);
        return true;
    }

    public static JoruvoVersion Parse(string text)
    {
        return TryParse(text, out var version)
            ? version
            : throw new FormatException($"'{text}' is not a valid Joruvo version.");
    }

    public int CompareTo(JoruvoVersion other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);
        if (result != 0)
        {
            return result;
        }

        result = Patch.CompareTo(other.Patch);
        if (result != 0)
        {
            return result;
        }

        result = Revision.CompareTo(other.Revision);
        return result != 0 ? result : ComparePreRelease(PreRelease, other.PreRelease);
    }

    public static bool operator <(JoruvoVersion left, JoruvoVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(JoruvoVersion left, JoruvoVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(JoruvoVersion left, JoruvoVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(JoruvoVersion left, JoruvoVersion right) => left.CompareTo(right) >= 0;

    public override string ToString()
    {
        var numeric = Revision > 0
            ? $"{Major}.{Minor}.{Patch}.{Revision}"
            : $"{Major}.{Minor}.{Patch}";
        return PreRelease is null ? numeric : $"{numeric}-{PreRelease}";
    }

    /// <summary>
    /// Compares dot-separated pre-release identifiers using the SemVer rules: numeric identifiers by
    /// value, numeric before alphanumeric, alphanumeric by ordinal text, shorter lists first.
    /// </summary>
    private static int ComparePreRelease(string? left, string? right)
    {
        if (left is null)
        {
            return right is null ? 0 : 1;
        }

        if (right is null)
        {
            return -1;
        }

        var leftIds = left.Split('.');
        var rightIds = right.Split('.');
        var shared = Math.Min(leftIds.Length, rightIds.Length);
        for (var index = 0; index < shared; index++)
        {
            var result = CompareIdentifier(leftIds[index], rightIds[index]);
            if (result != 0)
            {
                return result;
            }
        }

        return leftIds.Length.CompareTo(rightIds.Length);
    }

    private static int CompareIdentifier(string left, string right)
    {
        var leftIsNumeric = long.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out var leftNumber);
        var rightIsNumeric = long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var rightNumber);
        if (leftIsNumeric && rightIsNumeric)
        {
            return leftNumber.CompareTo(rightNumber);
        }

        if (leftIsNumeric)
        {
            return -1;
        }

        return rightIsNumeric ? 1 : string.CompareOrdinal(left, right);
    }
}
