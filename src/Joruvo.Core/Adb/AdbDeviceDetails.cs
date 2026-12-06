namespace Joruvo.Core.Adb;

/// <summary>Read-only details used by the device manager's detail pane.</summary>
public sealed record AdbDeviceDetails(
    string? Manufacturer = null,
    string? MarketName = null,
    string? Model = null,
    string? AndroidVersion = null,
    int? Sdk = null,
    int? Width = null,
    int? Height = null,
    int? Density = null)
{
    public static readonly AdbDeviceDetails Empty = new();

    /// <summary>Friendliest available name: marketing name, then model.</summary>
    public string? DisplayName =>
        FirstNonEmpty(MarketName, Model);

    public string? Resolution =>
        Width is > 0 && Height is > 0 ? $"{Width} × {Height}" : null;

    public string? AndroidDescription =>
        AndroidVersion is null && Sdk is null
            ? null
            : AndroidVersion is null
                ? $"API {Sdk}"
                : Sdk is null
                    ? $"Android {AndroidVersion}"
                    : $"Android {AndroidVersion} · API {Sdk}";

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }
}
