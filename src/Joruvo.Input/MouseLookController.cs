using System.Diagnostics;

namespace Joruvo.Input;

/// <summary>Counters sampled by the diagnostics log to show the effective look injection rate.</summary>
public readonly record struct MouseLookIoCounters(long Flushes, long Moves, long Recenters)
{
    public static MouseLookIoCounters operator +(MouseLookIoCounters left, MouseLookIoCounters right) =>
        new(left.Flushes + right.Flushes, left.Moves + right.Moves, left.Recenters + right.Recenters);
}

/// <summary>
/// Converts relative mouse deltas into touch DOWN/MOVE/UP events for a mobile FPS camera.
/// Android touch coordinates are absolute, so movement is confined to a circle; when the edge
/// is reached the controller can lift and re-press at the center (mode <see cref="MouseLookMode.Recenter"/>).
/// </summary>
public sealed class MouseLookController
{
    private readonly ITouchSink _sink;
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private PixelSize _screen;
    private bool _active;
    private int _centerX;
    private int _centerY;
    private int _radiusX;
    private int _radiusY;
    private double _offsetX;
    private double _offsetY;
    private double _pendingX;
    private double _pendingY;
    private int _lastX;
    private int _lastY;
    private long _lastRecenterMs = long.MinValue;
    private int _recenterCount;
    private long _flushCount;
    private long _moveCount;
    private long _sampledRecenters;
    private bool _downWithoutMove;
    private int _lastDirX;
    private int _lastDirY;

    public MouseLookController(ITouchSink sink, MouseLookOptions? options = null)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        Options = options ?? new MouseLookOptions();
    }

    public MouseLookOptions Options { get; }

    public bool IsActive
    {
        get
        {
            lock (_gate)
            {
                return _active;
            }
        }
    }

    public int RecenterCount
    {
        get
        {
            lock (_gate)
            {
                return _recenterCount;
            }
        }
    }

    /// <summary>True when mouse counts are waiting for the next <see cref="Flush"/>.</summary>
    public bool HasPendingDelta
    {
        get
        {
            lock (_gate)
            {
                return _active && (_pendingX != 0 || _pendingY != 0);
            }
        }
    }

    public PixelSize Screen
    {
        get
        {
            lock (_gate)
            {
                return _screen;
            }
        }
    }

    /// <summary>
    /// Returns the number of flushes/MOVEs/recenters since the previous call and resets that
    /// sample. Used by the 5 s stats line to verify the real injection rate.
    /// </summary>
    public MouseLookIoCounters TakeCounters()
    {
        lock (_gate)
        {
            var counters = new MouseLookIoCounters(_flushCount, _moveCount, _sampledRecenters);
            _flushCount = 0;
            _moveCount = 0;
            _sampledRecenters = 0;
            return counters;
        }
    }

    /// <summary>Set the current video size. If a look is active it is released first.</summary>
    public void SetScreen(PixelSize size)
    {
        lock (_gate)
        {
            if (_active)
            {
                ReleaseLocked();
            }

            _screen = size;
            RecalculateGeometryLocked();
        }
    }

    public void Activate()
    {
        lock (_gate)
        {
            if (_active)
            {
                return;
            }

            RecalculateGeometryLocked();
            if (!_screen.IsValid)
            {
                throw new InvalidOperationException("The video frame size is not known yet.");
            }

            _offsetX = 0;
            _offsetY = 0;
            _pendingX = 0;
            _pendingY = 0;
            _lastX = _centerX;
            _lastY = _centerY;
            _sink.TouchDown(Options.PointerId, _centerX, _centerY, _screen.Width, _screen.Height);
            _downWithoutMove = true;
            _lastDirX = 0;
            _lastDirY = 0;
            _active = true;
        }
    }

    /// <summary>
    /// Accumulate raw mouse counts. Call <see cref="Flush"/> from the raw-input path (the caller
    /// throttles to <see cref="MouseLookOptions.TargetFlushIntervalMs"/> / ≤250 Hz).
    /// </summary>
    public void AddDelta(int deltaX, int deltaY)
    {
        lock (_gate)
        {
            if (!_active)
            {
                return;
            }

            _pendingX += deltaX;
            _pendingY += deltaY;
        }
    }

    /// <summary>Emit the accumulated movement as ACTION_MOVEs (or a recenter cycle).</summary>
    public void Flush()
    {
        lock (_gate)
        {
            if (!_active || (_pendingX == 0 && _pendingY == 0))
            {
                return;
            }

            var deltaX = _pendingX * Options.Sensitivity;
            var deltaY = _pendingY * Options.Sensitivity * (Options.InvertY ? -1 : 1);
            _pendingX = 0;
            _pendingY = 0;
            _flushCount++;

            var steps = Options.StepPixels > 0
                ? Math.Min(32, Math.Max(1, (int)Math.Ceiling(
                    Math.Max(Math.Abs(deltaX), Math.Abs(deltaY)) / Options.StepPixels)))
                : 1;
            var stepX = deltaX / steps;
            var stepY = deltaY / steps;

            for (var i = 0; i < steps; i++)
            {
                _lastDirX = Math.Sign(stepX);
                _lastDirY = Math.Sign(stepY);
                var outside = ApplyStepLocked(stepX, stepY, out var excessX, out var excessY);
                EmitPositionLocked();

                if (!outside)
                {
                    continue;
                }

                if (Options.Mode == MouseLookMode.Clamp)
                {
                    // The camera has reached the edge of the circle; no further movement and no
                    // repeated MOVEs at the same pixel (Clamp keeps the finger held).
                    break;
                }

                if (!ShouldRecenterLocked())
                {
                    continue;
                }

                RecenterLocked();

                // Carry the part of the step that was beyond the edge into the fresh press.
                // Otherwise a fast flick loses the overshoot and the camera turns less than the
                // mouse moved. At the 4 ms flush cadence this is at most a radius of excess.
                ApplyStepLocked(excessX, excessY, out _, out _);
                EmitPositionLocked();
            }
        }
    }

    /// <summary>
    /// Re-presses the camera finger at the camera centre without changing the view. Android
    /// cancels an injected touch gesture when a physical touch starts on the device, while the
    /// scrcpy server still believes the old finger is down and drops subsequent MOVE-only events.
    /// A lift and press resets that state so the next movement reaches the device again.
    ///
    /// The new press lands on the configured centre instead of the point where the drag stopped.
    /// The centre is the spot the camera finger starts from when the look begins, so it is the
    /// position the profile already treats as clear of on-screen controls; an arbitrary drag end
    /// can sit on one, and the target app may act on the fresh touch-down (buttons fire on DOWN).
    /// Android only uses the movement between events, so moving the press point does not rotate
    /// the view.
    /// </summary>
    public void Rebase()
    {
        lock (_gate)
        {
            if (!_active || !_screen.IsValid)
            {
                return;
            }

            PressAtCentreLocked();
        }
    }

    /// <summary>Emits the current virtual finger position when it changed by at least one pixel.</summary>
    private void EmitPositionLocked()
    {
        // Round half away from zero, not to-even. With sensitivity < 1 a controlled offset lands
        // exactly on .5 very often; banker's rounding then emits two pixels at one batch and none
        // at the next, which reads as a periodic camera judder. Half-away keeps the pixel steps
        // evenly spaced.
        var x = Math.Clamp(_centerX + (int)Math.Round(_offsetX, MidpointRounding.AwayFromZero), 0, _screen.Width - 1);
        var y = Math.Clamp(_centerY + (int)Math.Round(_offsetY, MidpointRounding.AwayFromZero), 0, _screen.Height - 1);
        if (x == _lastX && y == _lastY)
        {
            // Clamp keeps the finger down at the edge; do not flood the control channel with
            // identical MOVEs while the user keeps pushing against the boundary.
            return;
        }

        _lastX = x;
        _lastY = y;
        _sink.TouchMove(Options.PointerId, x, y, _screen.Width, _screen.Height);
        _moveCount++;
        _downWithoutMove = false;
    }

    /// <summary>Lift the finger where it is and press it again at the camera centre.</summary>
    private void PressAtCentreLocked()
    {
        _sink.TouchUp(Options.PointerId, _lastX, _lastY, _screen.Width, _screen.Height);
        _sink.TouchDown(Options.PointerId, _centerX, _centerY, _screen.Width, _screen.Height);
        _downWithoutMove = true;
        _offsetX = 0;
        _offsetY = 0;
        _lastX = _centerX;
        _lastY = _centerY;
    }

    /// <summary>Lift at the edge and press again at the center (Recenter mode).</summary>
    private void RecenterLocked()
    {
        PressAtCentreLocked();
        _lastRecenterMs = _clock.ElapsedMilliseconds;
        _recenterCount++;
        _sampledRecenters++;
    }

    /// <summary>
    /// Apply one step; returns true when the step crossed the configured bound. For bounded modes
    /// <paramref name="excessX"/>/<paramref name="excessY"/> receive the movement that did not fit
    /// inside the circle (used to carry rotation across a recenter).
    /// </summary>
    private bool ApplyStepLocked(double deltaX, double deltaY, out double excessX, out double excessY)
    {
        excessX = 0;
        excessY = 0;
        _offsetX += deltaX;
        _offsetY += deltaY;

        if (Options.Mode == MouseLookMode.Unbounded)
        {
            // Stay inside the real screen: Android clamps injected touch coordinates at the
            // display edge, which would silently stop the camera and feel "sticky".
            var factor = Math.Max(1.0, Options.UnboundedFactor);
            var margin = Math.Max(0, Options.EdgeMarginPixels);
            var leftRoom = Math.Max(8, _centerX - margin);
            var rightRoom = Math.Max(8, _screen.Width - 1 - _centerX - margin);
            var upRoom = Math.Max(8, _centerY - margin);
            var downRoom = Math.Max(8, _screen.Height - 1 - _centerY - margin);
            var maxLeft = Math.Min(leftRoom, _radiusX * factor);
            var maxRight = Math.Min(rightRoom, _radiusX * factor);
            var maxUp = Math.Min(upRoom, _radiusY * factor);
            var maxDown = Math.Min(downRoom, _radiusY * factor);
            return _offsetX < -maxLeft || _offsetX > maxRight ||
                   _offsetY < -maxUp || _offsetY > maxDown;
        }

        var nx = _radiusX == 0 ? 0 : _offsetX / _radiusX;
        var ny = _radiusY == 0 ? 0 : _offsetY / _radiusY;
        var length = Math.Sqrt(nx * nx + ny * ny);
        if (length <= 1.0)
        {
            return false;
        }

        nx /= length;
        ny /= length;
        var clampedX = nx * _radiusX;
        var clampedY = ny * _radiusY;
        excessX = _offsetX - clampedX;
        excessY = _offsetY - clampedY;
        _offsetX = clampedX;
        _offsetY = clampedY;
        return true;
    }

    /// <summary>Release the finger (sends ACTION_UP if active).</summary>
    public void Deactivate()
    {
        lock (_gate)
        {
            if (!_active)
            {
                return;
            }

            if (_pendingX != 0 || _pendingY != 0)
            {
                Flush();
            }

            GuardTapLocked();
            _sink.TouchUp(Options.PointerId, _lastX, _lastY, _screen.Width, _screen.Height);
            _active = false;
            _pendingX = 0;
            _pendingY = 0;
            _downWithoutMove = false;
        }
    }

    /// <summary>Force an UP even if the controller thinks it is inactive (safety on focus loss).</summary>
    public void Release()
    {
        lock (_gate)
        {
            if (!_screen.IsValid)
            {
                return;
            }

            GuardTapLocked();
            _sink.TouchUp(Options.PointerId, _lastX, _lastY, _screen.Width, _screen.Height);
            _active = false;
            _pendingX = 0;
            _pendingY = 0;
            _downWithoutMove = false;
            _offsetX = 0;
            _offsetY = 0;
        }
    }

    private void ReleaseLocked()
    {
        if (_screen.IsValid)
        {
            GuardTapLocked();
            _sink.TouchUp(Options.PointerId, _lastX, _lastY, _screen.Width, _screen.Height);
        }

        _active = false;
        _pendingX = 0;
        _pendingY = 0;
        _downWithoutMove = false;
        _offsetX = 0;
        _offsetY = 0;
    }

    /// <summary>
    /// Android interprets a DOWN followed by an UP without movement as a click. A recenter can
    /// leave the virtual finger freshly pressed at the center, so emit a small drag in the last
    /// movement direction before lifting to cancel an unintended tap on the game/window below.
    /// </summary>
    private void GuardTapLocked()
    {
        if (!Options.GuardTap || !_downWithoutMove || !_screen.IsValid)
        {
            return;
        }

        const int guardPixels = 32;
        var dirX = _lastDirX;
        var dirY = _lastDirY;
        if (dirX == 0 && dirY == 0)
        {
            dirX = 0;
            dirY = -1;
        }

        var guardX = Math.Clamp(_lastX + dirX * guardPixels, 0, _screen.Width - 1);
        var guardY = Math.Clamp(_lastY + dirY * guardPixels, 0, _screen.Height - 1);
        if (guardX == _lastX && guardY == _lastY)
        {
            // The last position is already at the edge; drag back toward the center instead.
            guardX = Math.Clamp(_centerX - dirX * guardPixels, 0, _screen.Width - 1);
            guardY = Math.Clamp(_centerY - dirY * guardPixels, 0, _screen.Height - 1);
        }

        if (guardX == _lastX && guardY == _lastY)
        {
            _downWithoutMove = false;
            return;
        }

        _sink.TouchMove(Options.PointerId, guardX, guardY, _screen.Width, _screen.Height);
        _lastX = guardX;
        _lastY = guardY;
        _downWithoutMove = false;
    }

    private bool ShouldRecenterLocked()
    {
        var now = _clock.ElapsedMilliseconds;
        if (_lastRecenterMs != long.MinValue &&
            now - _lastRecenterMs < Math.Max(0, Options.RecenterCooldownMs))
        {
            return false;
        }

        return true;
    }

    private void RecalculateGeometryLocked()
    {
        if (!_screen.IsValid)
        {
            _centerX = _centerY = _radiusX = _radiusY = 0;
            return;
        }

        _centerX = (int)Math.Round(Math.Clamp(Options.CenterX, 0.01, 0.99) * _screen.Width);
        _centerY = (int)Math.Round(Math.Clamp(Options.CenterY, 0.01, 0.99) * _screen.Height);

        // Keep the whole clamp ellipse inside the frame. Without this, a circle that sticks out
        // would silently use the screen edge as its boundary on that side (the final safety clamp
        // in EmitPositionLocked), so "to the radius edge" would really mean "to the screen edge".
        // Shrinking the radius symmetrically around the anchor preserves the Clamp semantics
        // (the finger stops at center + radius) without moving the touch-down anchor.
        var requestedRadiusX = Math.Max(8, (int)Math.Round(Math.Clamp(Options.RadiusX, 0.01, 0.45) * _screen.Width));
        var requestedRadiusY = Math.Max(8, (int)Math.Round(Math.Clamp(Options.RadiusY, 0.01, 0.45) * _screen.Height));
        var roomX = Math.Max(1, Math.Min(_centerX, _screen.Width - 1 - _centerX));
        var roomY = Math.Max(1, Math.Min(_centerY, _screen.Height - 1 - _centerY));
        _radiusX = Math.Clamp(requestedRadiusX, 1, roomX);
        _radiusY = Math.Clamp(requestedRadiusY, 1, roomY);
    }
}
