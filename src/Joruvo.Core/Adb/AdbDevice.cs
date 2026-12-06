namespace Joruvo.Core.Adb;

public enum AdbDeviceState
{
    Device,
    Offline,
    Unauthorized,
    NoPermissions,
    Unknown,
}

/// <summary>A device as reported by `adb devices -l`.</summary>
public sealed record AdbDevice(
    string Serial,
    AdbDeviceState State,
    string? Model = null,
    string? Product = null,
    string? Device = null,
    int? TransportId = null)
{
    public bool IsUsable => State == AdbDeviceState.Device;

    public AdbDeviceKind Kind => AdbDeviceKinds.Classify(Serial);

    public bool IsWireless => Kind == AdbDeviceKind.Wireless;

    public override string ToString()
    {
        var model = Model is null ? string.Empty : $" model={Model}";
        return $"{Serial} [{State}]{model}";
    }
}
