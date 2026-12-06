namespace Joruvo.App;

/// <summary>No usable adb device was found when a mirror session was requested.</summary>
internal sealed class NoDeviceException(string message) : Exception(message);
