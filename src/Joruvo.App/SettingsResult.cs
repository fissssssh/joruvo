namespace Joruvo.App;

/// <summary>Outcome of the settings dialog. <see cref="ApplyNow"/> asks the mirror window to apply
/// compatible changes immediately (local audio/HUD) or reconnect the device session.</summary>
public sealed record SettingsResult(bool Saved, bool ApplyNow);
