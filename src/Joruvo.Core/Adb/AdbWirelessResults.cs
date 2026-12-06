namespace Joruvo.Core.Adb;

public enum AdbConnectStatus
{
    Connected,
    AlreadyConnected,
    Failed,
    Unknown,
}

/// <summary>Outcome of <c>adb connect</c>.</summary>
public sealed record AdbConnectResult(AdbConnectStatus Status, string Message, string? Endpoint = null)
{
    public bool Success => Status is AdbConnectStatus.Connected or AdbConnectStatus.AlreadyConnected;
}

/// <summary>Outcome of <c>adb pair</c> (Android 11+ wireless debugging pairing).</summary>
public sealed record AdbPairResult(bool Success, string Message, string? Endpoint = null);

/// <summary>A service advertised by <c>adb mdns services</c>.</summary>
public sealed record MdnsService(string Name, string ServiceType, string Endpoint)
{
    public bool IsPairing => ServiceType.Contains("_adb-tls-pairing._tcp", StringComparison.OrdinalIgnoreCase);

    public bool IsConnect => ServiceType.Contains("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Name} {ServiceType} {Endpoint}";
}
