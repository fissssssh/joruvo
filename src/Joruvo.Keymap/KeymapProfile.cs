using System.Text.Json;
using System.Text.Json.Serialization;

namespace Joruvo.Keymap;

/// <summary>
/// JSON keymap profile (schema version 1). The DTO keeps the file format close to the design
/// document; semantic validation and normalization happen in <see cref="KeymapCompiler"/>.
/// Unknown properties are rejected so a typo fails the hot reload instead of silently disabling a key.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class KeymapProfile
{
    public const int CurrentVersion = 1;

    /// <summary>Schema version. Only version 1 is understood by this build.</summary>
    public int Version { get; set; } = CurrentVersion;

    /// <summary>Human readable profile name, also used by the quick-switch list and HUD.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional foreground application match. Without a match the profile is a fallback.</summary>
    public KeymapMatch? Match { get; set; }

    /// <summary>Higher priority wins when several profiles match the same package.</summary>
    public int Priority { get; set; }

    public KeymapCanvas? Canvas { get; set; }

    /// <summary>Optional key that toggles the whole keymap layer on/off (for example "F12").</summary>
    public string? SwitchKey { get; set; }

    public string? Description { get; set; }

    /// <summary>
    /// Human-like input variation (default true): random touch landing/lift points, slightly
    /// varied tap durations and, for joysticks/swipes, a non-straight thumb path. Turning it off
    /// makes every replay byte-for-byte deterministic.
    /// </summary>
    public bool RandomOffset { get; set; } = true;

    /// <summary>
    /// Base jitter radius in video pixels (0 disables it; default 4). Besides the touch landing
    /// point it scales tap-duration variation and joystick angle/distance/path bow, so increasing
    /// it (max 32) makes the humanization more pronounced.
    /// </summary>
    public int RandomOffsetPixels { get; set; } = 4;

    /// <summary>Mouse button / wheel behaviour, keyed by left, right, middle, x1, x2 or wheel.</summary>
    public Dictionary<string, KeymapMouseBinding>? Mouse { get; set; }

    public List<KeymapBinding>? Bindings { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class KeymapMatch
{
    /// <summary>Exact Android package name, for example com.example.app.</summary>
    public string? Package { get; set; }

    /// <summary>Optional activity suffix (unused by the current selector, kept for future profiles).</summary>
    public string? Activity { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class KeymapCanvas
{
    /// <summary>normalized (0-1, default) or absolute (pixels of Width x Height).</summary>
    public string? Mode { get; set; }

    /// <summary>landscape, portrait or null (any). Used for a HUD warning only.</summary>
    public string? Orientation { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class KeymapMouseBinding
{
    /// <summary>tap, longPress, key, mouseLook, wheel or none.</summary>
    public string? Type { get; set; }

    /// <summary>Mouse-look multiplier (1.0 = one frame pixel per raw count). Null uses the global setting.</summary>
    public double? Sensitivity { get; set; }

    public bool? InvertY { get; set; }

    /// <summary>Explicit touch pointer for mouse look (0-9); defaults to 0 and is reserved from the pool.</summary>
    public int? Pointer { get; set; }

    /// <summary>Mouse-look circle centre in canvas coordinates; defaults to 0.5/0.5.</summary>
    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? Center { get; set; }

    /// <summary>Mouse-look circle radius in canvas coordinates; defaults to 0.20/0.26.</summary>
    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? Radius { get; set; }

    /// <summary>recenter (default), clamp or unbounded.</summary>
    public string? Mode { get; set; }

    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? At { get; set; }

    public int? Duration { get; set; }

    public bool? Hold { get; set; }

    /// <summary>Android key name for a key mouse binding (for example BACK).</summary>
    public string? Key { get; set; }

    /// <summary>Android key name or numeric code, alternative to Key.</summary>
    [JsonPropertyName("keycode")]
    public JsonElement? AndroidKey { get; set; }

    /// <summary>tap (default), down or up for a key mouse binding.</summary>
    [JsonPropertyName("action")]
    public string? KeyAction { get; set; }

    public double? Dx { get; set; }

    public double? Dy { get; set; }

    public string? Text { get; set; }

    public bool? Paste { get; set; }

    public string? Description { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class KeymapBinding
{
    /// <summary>Optional stable button id for logs and future overlays.</summary>
    public string? Id { get; set; }

    /// <summary>
    /// Keep this button out of the live projection overlay (for example an FPS cap at the screen
    /// centre that would hide the crosshair). Triggers, touch injection and editing are unaffected.
    /// </summary>
    public bool? Hidden { get; set; }

    /// <summary>Free-form comment/description (for editor/HUD).</summary>
    public string? Comment { get; set; }

    /// <summary>Windows key name (W, Space, LeftCtrl, VK:0x57, ...).</summary>
    public string? Key { get; set; }

    /// <summary>Several keyboard triggers for one button (for example ["F", "G"]).</summary>
    public List<string>? Keys { get; set; }

    /// <summary>Joystick direction map: up/down/left/right to a unified keycode.</summary>
    public Dictionary<string, string>? Directions { get; set; }

    /// <summary>Joystick movement distance as a multiple of its radius (0.1–2; 1 = one full radius).</summary>
    public double? Strength { get; set; }

    /// <summary>
    /// Joystick boost key. While this key and the Up direction are held together, the upward
    /// movement distance is doubled. Only keyboard keys are supported.
    /// </summary>
    public string? BoostKey { get; set; }

    /// <summary>
    /// Joystick movement smoothing time in milliseconds (0 = automatic when <c>randomOffset</c> is
    /// enabled, otherwise immediate). It scales how quickly the virtual finger reaches the target.
    /// </summary>
    public int? Smoothing { get; set; }

    /// <summary>
    /// Joystick radial jitter (default true). Every press reaches a slightly shorter distance, so a
    /// full deflection is never bit-identical between presses. Disable it when the game maps the
    /// stick distance to movement speed and a short push would turn a run into a walk.
    /// </summary>
    public bool? StrengthJitter { get; set; }

    /// <summary>Host cursor position (normalized) after leaving FPS mode; for tapToggle/fps.</summary>
    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? CursorAt { get; set; }

    /// <summary>fps mode: toggle (default) or hold.</summary>
    public string? Mode { get; set; }

    /// <summary>Number of taps for a multiTap button (2–10).</summary>
    public int? Count { get; set; }

    /// <summary>lookPad/fps sensitivity (1.0 = one pixel per raw count); other types use the profile value.</summary>
    public double? Sensitivity { get; set; }

    /// <summary>FPS look mode: recenter (default), clamp or unbounded.</summary>
    public string? LookMode { get; set; }

    /// <summary>FPS/lookPad look: invert the vertical mouse axis (null = off).</summary>
    public bool? InvertY { get; set; }

    /// <summary>
    /// Action type: tap, longPress, doubleTap, multiTap, swipe, joystick, fire, lookPad, fps,
    /// tapToggle, wheel or macro. <c>key</c>/<c>text</c> remain accepted for macro steps and
    /// mouse mappings.
    /// </summary>
    public string? Type { get; set; }

    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? At { get; set; }

    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? From { get; set; }

    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? To { get; set; }

    /// <summary>
    /// Radius in canvas coordinates. lookPad and an <c>fps</c> button use the X/Y ellipse form
    /// (the FPS camera clamp range around <see cref="At"/>); a <c>joystick</c> is always a circle
    /// and uses one value (a scalar or <c>[r, r]</c>, normalized to the shorter video side).
    /// </summary>
    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? Radius { get; set; }

    /// <summary>
    /// Optional on-screen button box [width, height] in canvas coordinates (normalized 0–1 or
    /// absolute pixels like every other point). It only controls how large the mapping button is
    /// drawn in the projection overlay/editor; the injected finger still lands on <see cref="At"/>.
    /// </summary>
    [JsonConverter(typeof(KeymapPointConverter))]
    public double[]? Box { get; set; }

    public int? Duration { get; set; }

    /// <summary>For swipe: how long the finger stays down before the swipe starts (0 = immediate).</summary>
    public int? HoldDuration { get; set; }

    /// <summary>
    /// Explicit touch pointer (0-9). On an <c>fps</c> button it is the reserved camera pointer
    /// (default 0); other actions omit it to auto-allocate.
    /// </summary>
    public int? Pointer { get; set; }

    /// <summary>Keep the pointer down until the key is released.</summary>
    public bool? Hold { get; set; }

    /// <summary>Repeat interval in milliseconds for tap <c>repeat</c> and multiTap.</summary>
    public int? Interval { get; set; }

    /// <summary>Either the number of interpolation steps for a swipe, or (for macro) the array of steps.</summary>
    public JsonElement? Steps { get; set; }

    /// <summary>linear (default) or easeOut.</summary>
    public string? Easing { get; set; }

    /// <summary>Conditional match: shift, ctrl, alt and/or win, joined by '+'.</summary>
    public string? When { get; set; }

    /// <summary>Macro-only: wait this many milliseconds before this step.</summary>
    public int? Wait { get; set; }

    /// <summary>Label of the button (also used by the HUD and this editor).</summary>
    public string? Name { get; set; }

    public double? Dx { get; set; }

    public double? Dy { get; set; }

    public string? Text { get; set; }

    public bool? Paste { get; set; }

    /// <summary>Android key name or numeric code for a key action (for example "HOME" or 4).</summary>
    [JsonPropertyName("keycode")]
    public JsonElement? AndroidKey { get; set; }

    /// <summary>tap (default), down or up for a key action.</summary>
    [JsonPropertyName("action")]
    public string? KeyAction { get; set; }

    /// <summary>Re-run a held tap every Interval milliseconds.</summary>
    public bool? Repeat { get; set; }

    public string? Description { get; set; }
}

/// <summary>
/// Accepts either [x, y] or a single number (applied to both axes) so a circular radius can be
/// written as "radius": 0.1. Semantic checks happen in the compiler.
/// </summary>
internal sealed class KeymapPointConverter : JsonConverter<double[]>
{
    public override double[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            var value = reader.GetDouble();
            return [value, value];
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("A point must be [x, y] or a single number.");
        }

        var values = new List<double>(2);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return [.. values];
            }

            if (reader.TokenType != JsonTokenType.Number)
            {
                throw new JsonException("A point must contain numbers only.");
            }

            values.Add(reader.GetDouble());
        }

        throw new JsonException("Unterminated point array.");
    }

    public override void Write(Utf8JsonWriter writer, double[] value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value)
        {
            writer.WriteNumberValue(item);
        }

        writer.WriteEndArray();
    }
}
