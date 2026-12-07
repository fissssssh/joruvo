using System.Globalization;

namespace Joruvo.Core.Updates;

/// <summary>
/// Numeric application version in the form <c>major.minor.patch[.revision]</c>. Release tags and
/// assembly versions are normalised to this shape before comparison.
/// </summary>
public readonly record struct JoruvoVersion(int Major, int Minor, int Patch, int Revision = 0)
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

        // Pre-release and build metadata do not participate in ordering.
        var suffix = value.IndexOfAny(['-', '+']);
        if (suffix >= 0)
        {
            value = value[..suffix];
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

        version = new JoruvoVersion(numbers[0], numbers[1], numbers[2], numbers[3]);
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
        return result != 0 ? result : Revision.CompareTo(other.Revision);
    }

    public static bool operator <(JoruvoVersion left, JoruvoVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(JoruvoVersion left, JoruvoVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(JoruvoVersion left, JoruvoVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(JoruvoVersion left, JoruvoVersion right) => left.CompareTo(right) >= 0;

    public override string ToString()
    {
        return Revision > 0
            ? $"{Major}.{Minor}.{Patch}.{Revision}"
            : $"{Major}.{Minor}.{Patch}";
    }
}
