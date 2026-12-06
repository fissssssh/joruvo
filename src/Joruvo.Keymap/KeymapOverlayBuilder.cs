namespace Joruvo.Keymap;

/// <summary>How an overlay marker should be drawn.</summary>
public enum KeymapOverlayKind
{
    /// <summary>A button anchored at one point (tap/hold/fire/fps/...).</summary>
    Button,

    /// <summary>A virtual joystick: anchor point plus a radius circle.</summary>
    Joystick,

    /// <summary>The mouse-look circle (recenter/clamp circle) from the profile.</summary>
    Look,

    /// <summary>A swipe path from <see cref="KeymapOverlayItem.At"/> to <see cref="KeymapOverlayItem.To"/>.</summary>
    Swipe,
}

/// <summary>
/// One normalized marker for the editor canvas and the live video overlay. This is a pure
/// presentation model; it contains no WPF or Direct2D types so both renderers can share it.
/// </summary>
public sealed record KeymapOverlayItem(
    string Label,
    KeymapOverlayKind Kind,
    KeymapPoint At,
    KeymapPoint? To = null,
    double RadiusX = 0,
    double RadiusY = 0,
    string? Detail = null,
    double Width = 0,
    double Height = 0,
    string? Caption = null,
    double Radius = 0)
{
    /// <summary>True when the profile declared an explicit visual button box.</summary>
    public bool HasBox => Width > 0 && Height > 0;

    /// <summary>True when this marker has a single circular radius (joystick).</summary>
    public bool HasCircle => Radius > 0;

    /// <summary>Short key-cap text drawn inside the marker circle (falls back to <see cref="Label"/>).</summary>
    public string KeyCaption => string.IsNullOrWhiteSpace(Caption) ? Label : Caption!;
}

/// <summary>Builds the overlay marker list from a compiled profile.</summary>
public static class KeymapOverlayBuilder
{
    /// <summary>
    /// Builds the overlay markers. The live projection calls this with
    /// <paramref name="includeLookRange"/> = false: the camera range is an editing aid, while the
    /// FPS key cap is a normal button marker on the button's <c>at</c> (the camera centre).
    /// </summary>
    public static IReadOnlyList<KeymapOverlayItem> Build(
        CompiledProfile profile,
        bool includeLook = true,
        bool includeLookRange = true)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var items = new List<KeymapOverlayItem>();

        if (includeLook && profile.Look is { } look && profile.LookOwner?.Hidden != true)
        {
            var owner = profile.LookOwner;
            var ownerHasTouchPoint = owner is not null &&
                (owner.Action.At is not null || owner.Action.Center is not null || owner.Action.From is not null);

            // The FPS button already has its own button marker at `at` (the camera centre), so the
            // live projection only needs that marker and the camera range is an editing aid.
            if (!ownerHasTouchPoint || includeLookRange)
            {
                var caption = owner is not null
                    ? KeymapKeyCaption.ForCompiledBinding(owner)
                    : MouseLookCaption(profile);
                items.Add(new KeymapOverlayItem(
                    "视角",
                    KeymapOverlayKind.Look,
                    look.Center,
                    RadiusX: includeLookRange ? look.Radius.X : 0,
                    RadiusY: includeLookRange ? look.Radius.Y : 0,
                    Detail: look.Mode.ToString().ToLowerInvariant() + $" · pointer {look.Pointer}",
                    Caption: caption));
            }
        }

        foreach (var binding in profile.Bindings)
        {
            if (binding.Hidden)
            {
                continue;
            }

            var action = binding.Action;
            var at = action.At ?? action.Center ?? action.From;
            if (at is null)
            {
                // multiTap and user macros only carry coordinates on their macro steps. Show the
                // marker at the first touch point so every button with a visible touch position is
                // represented in the overlay/editor rather than silently disappearing.
                foreach (var step in action.MacroSteps)
                {
                    if (step.Action?.At is { } stepAt)
                    {
                        at = stepAt;
                        break;
                    }
                }
            }

            if (at is null)
            {
                // key/text/wheel actions have no touch point; they are not drawn on the canvas.
                continue;
            }

            var kind = action.Kind switch
            {
                KeymapActionKind.Joystick => KeymapOverlayKind.Joystick,
                KeymapActionKind.Swipe => KeymapOverlayKind.Swipe,
                _ => KeymapOverlayKind.Button,
            };

            var label = !string.IsNullOrWhiteSpace(binding.Label)
                ? binding.Label!
                : !string.IsNullOrWhiteSpace(binding.Id)
                    ? binding.Id!
                    : binding.KeyName;

            items.Add(new KeymapOverlayItem(
                label,
                kind,
                at.Value,
                To: action.To,
                RadiusX: action.RadiusX,
                RadiusY: action.RadiusY,
                Detail: binding.KeyName,
                Width: binding.Box?.X ?? 0,
                Height: binding.Box?.Y ?? 0,
                Caption: KeymapKeyCaption.ForCompiledBinding(binding),
                Radius: kind == KeymapOverlayKind.Joystick ? action.Radius : 0));
        }

        return items;
    }

    /// <summary>Mouse button caption for a <c>mouse.*.type=mouseLook</c> block.</summary>
    private static string MouseLookCaption(CompiledProfile profile)
    {
        var mouse = profile.Mouse;
        if (ReferenceEquals(mouse.Right?.Look, profile.Look))
        {
            return "M2";
        }

        if (ReferenceEquals(mouse.Left?.Look, profile.Look))
        {
            return "M1";
        }

        if (ReferenceEquals(mouse.Middle?.Look, profile.Look))
        {
            return "M3";
        }

        if (ReferenceEquals(mouse.X1?.Look, profile.Look))
        {
            return "M4";
        }

        return ReferenceEquals(mouse.X2?.Look, profile.Look) ? "M5" : "视角";
    }
}
