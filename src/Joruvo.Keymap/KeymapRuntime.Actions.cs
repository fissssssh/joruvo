using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Keymap;

public sealed partial class KeymapRuntime
{
    /// <summary>Base class for timed actions. All methods run on the UI thread (the runtime is single-threaded).</summary>
    private abstract class RuntimeAction
    {
        protected RuntimeAction(KeymapRuntime owner)
        {
            Owner = owner;
        }

        protected KeymapRuntime Owner { get; }

        public bool Finished { get; protected set; }

        public abstract string Describe { get; }

        public abstract bool Start(long now);

        public abstract void Tick(long now);

        /// <summary>Key/button released: finish the action gracefully (send UP at the last point).</summary>
        public virtual void Release(long now) => Cancel(now);

        /// <summary>Force an UP and release resources immediately (focus loss, disconnect, profile switch).</summary>
        public abstract void Cancel(long now);

        protected bool TryResolve(KeymapPoint point, out int x, out int y)
        {
            var resolved = Owner.Resolve(point, jitter: true);
            if (resolved is null)
            {
                x = 0;
                y = 0;
                return false;
            }

            x = resolved.Value.X;
            y = resolved.Value.Y;
            return true;
        }

        protected bool TryAcquire(int? preferred, out int pointer) =>
            Owner._pool.TryAcquire(preferred ?? -1, out pointer);

        protected void ReleasePointer(int pointer) => Owner._pool.Release(pointer);

        protected void SendTouch(MotionAction action, int pointer, int x, int y, bool droppable) =>
            Owner.SendTouch(action, pointer, x, y, droppable);
    }

    /// <summary>Single tap or long press. With <c>hold</c> the UP waits for the key release; with
    /// <c>repeat</c> the tap is replayed while held (semi-automatic fire).</summary>
    private sealed class TapAction(KeymapRuntime owner, CompiledAction spec) : RuntimeAction(owner)
    {
        private int _pointer = -1;
        private int _x;
        private int _y;
        private int _upX;
        private int _upY;
        private bool _down;
        private bool _released;
        private long _upAt;
        private long _nextDownAt;

        public override string Describe => spec.Kind + " " + (spec.At?.ToString() ?? "?");

        public override bool Start(long now)
        {
            if (spec.At is not { } at || !TryResolve(at, out _x, out _y))
            {
                return false;
            }

            if (!TryAcquire(spec.Pointer, out _pointer))
            {
                return false;
            }

            BeginDown(now);
            return true;
        }

        public override void Tick(long now)
        {
            if (!_down)
            {
                if (spec.Repeat && !_released && now >= _nextDownAt && spec.At is { } at)
                {
                    if (TryResolve(at, out _x, out _y))
                    {
                        BeginDown(now);
                    }
                }

                return;
            }

            if (now < _upAt)
            {
                return;
            }

            SendTouch(MotionAction.Up, _pointer, _upX, _upY, droppable: false);
            _down = false;

            if (spec.Repeat && !_released)
            {
                // `interval` is the start-to-start period: the next DOWN is due at the time the
                // current DOWN started plus the interval, so a hold does not drift by duration.
                return;
            }

            if (!spec.Hold)
            {
                Finish();
            }
        }

        public override void Release(long now)
        {
            _released = true;
            if (_down)
            {
                SendTouch(MotionAction.Up, _pointer, _upX, _upY, droppable: false);
                _down = false;
            }

            Finish();
        }

        public override void Cancel(long now)
        {
            if (_down)
            {
                SendTouch(MotionAction.Up, _pointer, _upX, _upY, droppable: false);
                _down = false;
            }

            Finish();
        }

        private void BeginDown(long now)
        {
            (_upX, _upY) = Owner.JitterLiftPoint(_x, _y);
            SendTouch(MotionAction.Down, _pointer, _x, _y, droppable: false);
            _down = true;
            _upAt = spec.Hold
                ? long.MaxValue
                : now + Math.Max(1, Owner.JitterDuration(spec.DurationMs));
            _nextDownAt = now + Math.Max(10, spec.IntervalMs);
        }

        private void Finish()
        {
            if (_pointer >= 0)
            {
                ReleasePointer(_pointer);
                _pointer = -1;
            }

            Finished = true;
        }
    }

    /// <summary>
    /// Linear/ease-out swipe. <c>holdDuration</c> delays the MOVE phase while the finger stays down;
    /// with <c>hold</c> the final point stays pressed until release.
    /// </summary>
    private sealed class SwipeAction : RuntimeAction
    {
        private readonly KeymapPoint _from;
        private readonly KeymapPoint _to;
        private readonly int _duration;
        private readonly int _delay;
        private readonly int _steps;
        private readonly KeymapEasing _easing;
        private readonly bool _hold;
        private readonly int? _preferredPointer;

        private int _pointer = -1;
        private int _startX;
        private int _startY;
        private int _endX;
        private int _endY;
        private int _controlX;
        private int _controlY;
        private int _effectiveDuration;
        private int _lastX;
        private int _lastY;
        private int _step;
        private long _startAt;
        private bool _down;
        private bool _arrived;

        public SwipeAction(KeymapRuntime owner, CompiledAction spec)
            : this(owner, spec.From!.Value, spec.To!.Value, spec.DurationMs, spec.DelayMs, spec.Steps, spec.Easing, spec.Hold, spec.Pointer)
        {
        }

        private SwipeAction(
            KeymapRuntime owner,
            KeymapPoint from,
            KeymapPoint to,
            int duration,
            int delay,
            int steps,
            KeymapEasing easing,
            bool hold,
            int? preferredPointer)
            : base(owner)
        {
            _from = from;
            _to = to;
            _duration = duration;
            _delay = delay;
            _steps = Math.Max(1, steps);
            _easing = easing;
            _hold = hold;
            _preferredPointer = preferredPointer;
        }

        public override string Describe => $"swipe {_from}->{_to}";

        public override bool Start(long now)
        {
            if (!TryResolve(_from, out _startX, out _startY) ||
                !TryResolve(_to, out _endX, out _endY))
            {
                return false;
            }

            if (!TryAcquire(_preferredPointer, out _pointer))
            {
                return false;
            }

            _effectiveDuration = Owner.JitterDuration(_duration);
            (_controlX, _controlY) = Owner.AddPathBend(_startX, _startY, _endX, _endY, maxFraction: 0.12);
            _lastX = _startX;
            _lastY = _startY;
            SendTouch(MotionAction.Down, _pointer, _startX, _startY, droppable: false);
            _down = true;
            _startAt = now + _delay;
            _step = _effectiveDuration <= 0 ? 0 : 1;
            if (_effectiveDuration <= 0 && _delay <= 0)
            {
                ApplyStep(now);
            }

            return true;
        }

        public override void Tick(long now)
        {
            if (!_down || _arrived)
            {
                return;
            }

            while (_step <= _steps)
            {
                var due = _startAt + (long)Math.Round(_effectiveDuration * (double)_step / _steps);
                if (now < due)
                {
                    break;
                }

                ApplyStep(now);
            }
        }

        public override void Release(long now)
        {
            if (_down)
            {
                var (upX, upY) = Owner.JitterLiftPoint(_lastX, _lastY);
                SendTouch(MotionAction.Up, _pointer, upX, upY, droppable: false);
                _down = false;
            }

            Finish();
        }

        public override void Cancel(long now)
        {
            if (_down)
            {
                var (upX, upY) = Owner.JitterLiftPoint(_lastX, _lastY);
                SendTouch(MotionAction.Up, _pointer, upX, upY, droppable: false);
                _down = false;
            }

            Finish();
        }

        private void ApplyStep(long now)
        {
            if (_step <= 0)
            {
                // The duration was zero: jump straight to the end.
                _step = _steps + 1;
                MoveTo(1.0);
            }
            else
            {
                var t = (double)_step / _steps;
                MoveTo(t);
                _step++;
            }

            if (_step > _steps && !_arrived)
            {
                _arrived = true;
                if (!_hold)
                {
                    var (upX, upY) = Owner.JitterLiftPoint(_lastX, _lastY);
                    SendTouch(MotionAction.Up, _pointer, upX, upY, droppable: false);
                    _down = false;
                    Finish();
                }
            }

            _ = now;
        }

        private void MoveTo(double t)
        {
            t = Math.Clamp(t, 0, 1);
            var eased = _easing == KeymapEasing.EaseOut ? 1 - (1 - t) * (1 - t) : t;
            if (!Owner.FrameKnown)
            {
                return;
            }

            int x;
            int y;
            if (Owner.HumanizeEnabled)
            {
                // Quadratic Bézier with a bowed control point (thumb arc).
                var inverse = 1 - eased;
                x = (int)Math.Round(
                    inverse * inverse * _startX +
                    2 * inverse * eased * _controlX +
                    eased * eased * _endX);
                y = (int)Math.Round(
                    inverse * inverse * _startY +
                    2 * inverse * eased * _controlY +
                    eased * eased * _endY);
            }
            else
            {
                x = (int)Math.Round(_startX + (_endX - _startX) * eased);
                y = (int)Math.Round(_startY + (_endY - _startY) * eased);
            }

            x = Math.Clamp(x, 0, Owner._frameWidth - 1);
            y = Math.Clamp(y, 0, Owner._frameHeight - 1);
            SendTouch(MotionAction.Move, _pointer, x, y, droppable: true);
            _lastX = x;
            _lastY = y;
        }

        private void Finish()
        {
            if (_pointer >= 0)
            {
                ReleasePointer(_pointer);
                _pointer = -1;
            }

            Finished = true;
        }
    }

    /// <summary>A tap that also toggles FPS mode; used by backpack/map buttons.</summary>
    private sealed class TapToggleAction(KeymapRuntime owner, CompiledAction spec) : RuntimeAction(owner)
    {
        private int _pointer = -1;
        private int _x;
        private int _y;
        private int _upX;
        private int _upY;
        private bool _down;
        private long _upAt;

        public override string Describe => "tapToggle " + spec.At;

        public override bool Start(long now)
        {
            if (spec.At is not { } at || !TryResolve(at, out _x, out _y))
            {
                return false;
            }

            if (!TryAcquire(spec.Pointer, out _pointer))
            {
                return false;
            }

            (_upX, _upY) = Owner.JitterLiftPoint(_x, _y);
            SendTouch(MotionAction.Down, _pointer, _x, _y, droppable: false);
            _down = true;
            _upAt = now + Math.Max(1, Owner.JitterDuration(spec.DurationMs));
            return true;
        }

        public override void Tick(long now)
        {
            if (!_down || now < _upAt)
            {
                return;
            }

            SendTouch(MotionAction.Up, _pointer, _upX, _upY, droppable: false);
            _down = false;
            ReleasePointer(_pointer);
            _pointer = -1;
            // The tap can open/close the map or backpack; press the camera finger only when the
            // player actually moves, because the screen transition may swallow an immediate DOWN.
            Owner.ToggleFps(spec.CursorAt, deferLookPress: true);
            Finished = true;
        }

        public override void Release(long now)
        {
            // A tapToggle fires on key down; releasing early does not cancel the tap.
        }

        public override void Cancel(long now)
        {
            if (_down)
            {
                SendTouch(MotionAction.Up, _pointer, _upX, _upY, droppable: false);
                _down = false;
            }

            if (_pointer >= 0)
            {
                ReleasePointer(_pointer);
                _pointer = -1;
            }

            Finished = true;
        }
    }

    /// <summary>One tap on key down and a second tap on key up (double-click gesture).</summary>
    private sealed class DoubleTapAction(KeymapRuntime owner, CompiledAction spec) : RuntimeAction(owner)
    {
        private enum Phase
        {
            FirstDown,
            FirstUp,
            WaitSecond,
            SecondDown,
        }

        private int _pointer = -1;
        private int _x;
        private int _y;
        private int _upX;
        private int _upY;
        private bool _down;
        private bool _released;
        private Phase _phase;
        private long _upAt;
        private long _secondAt;

        public override string Describe => "doubleTap " + spec.At;

        public override bool Start(long now)
        {
            if (spec.At is not { } at || !TryResolve(at, out _x, out _y))
            {
                return false;
            }

            if (!TryAcquire(spec.Pointer, out _pointer))
            {
                return false;
            }

            BeginDown(now);
            _phase = Phase.FirstDown;
            return true;
        }

        private void BeginDown(long now)
        {
            (_upX, _upY) = Owner.JitterLiftPoint(_x, _y);
            SendTouch(MotionAction.Down, _pointer, _x, _y, droppable: false);
            _down = true;
            _upAt = now + Math.Max(1, Owner.JitterDuration(spec.DurationMs));
        }

        public override void Tick(long now)
        {
            switch (_phase)
            {
                case Phase.FirstDown when now >= _upAt:
                    Lift();
                    if (_released)
                    {
                        _phase = Phase.WaitSecond;
                        _secondAt = now + Math.Max(20, spec.IntervalMs);
                    }
                    else
                    {
                        _phase = Phase.FirstUp;
                    }

                    break;

                case Phase.FirstUp when _released:
                    _phase = Phase.WaitSecond;
                    _secondAt = now + Math.Max(20, spec.IntervalMs);
                    break;

                case Phase.WaitSecond when now >= _secondAt:
                    if (spec.At is { } at && TryResolve(at, out _x, out _y))
                    {
                        BeginDown(now);
                    }

                    _phase = Phase.SecondDown;
                    break;

                case Phase.SecondDown when now >= _upAt:
                    Lift();
                    ReleasePointer(_pointer);
                    _pointer = -1;
                    Finished = true;
                    break;
            }
        }

        public override void Release(long now)
        {
            _released = true;
            if (_phase == Phase.FirstUp)
            {
                _phase = Phase.WaitSecond;
                _secondAt = now + Math.Max(20, spec.IntervalMs);
            }
            else if (_phase == Phase.WaitSecond && _secondAt < now)
            {
                _secondAt = now;
            }
        }

        public override void Cancel(long now)
        {
            if (_down)
            {
                Lift();
            }

            if (_pointer >= 0)
            {
                ReleasePointer(_pointer);
                _pointer = -1;
            }

            Finished = true;
        }

        private void Lift()
        {
            if (!_down)
            {
                return;
            }

            SendTouch(MotionAction.Up, _pointer, _upX, _upY, droppable: false);
            _down = false;
        }
    }

    /// <summary>Hold a fire finger and lease the camera finger at the same time (hold-and-look button).</summary>
    private sealed class FireAction(KeymapRuntime owner, CompiledAction spec) : RuntimeAction(owner)
    {
        private int _pointer = -1;
        private int _x;
        private int _y;
        private int _upX;
        private int _upY;
        private bool _down;

        public override string Describe => "fire " + spec.At;

        public override bool Start(long now)
        {
            if (!Owner.IsFpsMode)
            {
                return false;
            }

            if (spec.At is not { } at || !TryResolve(at, out _x, out _y))
            {
                return false;
            }

            if (!TryAcquire(spec.Pointer, out _pointer))
            {
                return false;
            }

            (_upX, _upY) = Owner.JitterLiftPoint(_x, _y);
            SendTouch(MotionAction.Down, _pointer, _x, _y, droppable: false);
            _down = true;
            if (!Owner.AcquireLook("fire"))
            {
                SendTouch(MotionAction.Up, _pointer, _upX, _upY, droppable: false);
                ReleasePointer(_pointer);
                _pointer = -1;
                _down = false;
                return false;
            }

            return true;
        }

        public override void Tick(long now)
        {
            // The look controller is flushed by KeymapRuntime.Flush.
        }

        public override void Release(long now)
        {
            if (_down)
            {
                SendTouch(MotionAction.Up, _pointer, _upX, _upY, droppable: false);
                _down = false;
            }

            if (_pointer >= 0)
            {
                ReleasePointer(_pointer);
                _pointer = -1;
            }

            Owner.ReleaseLook("fire");
            Finished = true;
        }

        public override void Cancel(long now) => Release(now);
    }

    /// <summary>
    /// Relative drag camera pad anchored at the button position. The first finger lands on the button;
    /// mouse movement drags it inside a radius circle and clamps at the edge (hold-to-look pad).
    /// Clamp is required for hold semantics: recentering would lift the finger and release the
    /// target's held look state.
    /// </summary>
    private sealed class LookPadAction(KeymapRuntime owner, CompiledAction spec) : RuntimeAction(owner)
    {
        private int _pointer = -1;

        public override string Describe => "lookPad " + spec.At;

        public override bool Start(long now)
        {
            // lookPad is a game look control like fire: it only acts inside FPS mode.
            if (!Owner.IsFpsMode || Owner._padLook.IsActive)
            {
                return false;
            }

            if (spec.At is not { } at || !TryResolve(at, out var x, out var y))
            {
                return false;
            }

            if (!TryAcquire(spec.Pointer, out _pointer))
            {
                return false;
            }

            var options = Owner._padLook.Options;
            options.PointerId = _pointer;
            options.CenterX = (double)x / Math.Max(1, Owner._frameWidth);
            options.CenterY = (double)y / Math.Max(1, Owner._frameHeight);
            options.RadiusX = Math.Clamp(spec.RadiusX, 0.01, 0.45);
            options.RadiusY = Math.Clamp(spec.RadiusY, 0.01, 0.45);
            options.Sensitivity = spec.LookSensitivity > 0 ? spec.LookSensitivity : 1.0;
            options.InvertY = spec.LookInvertY ?? false;
            // Clamp keeps the look finger down at the circle edge. Recenter would lift/re-press,
            // which some targets interpret as releasing the held button.
            options.Mode = MouseLookMode.Clamp;
            // Hold-style pad: no synthetic tap-guard MOVE on release (it would leave the radius).
            options.GuardTap = false;
            Owner._padLook.SetScreen(new PixelSize(Owner._frameWidth, Owner._frameHeight));

            try
            {
                Owner._padLook.Activate();
            }
            catch (InvalidOperationException)
            {
                ReleasePointer(_pointer);
                _pointer = -1;
                return false;
            }

            Owner._lastLookInputMs = now;
            Owner.NotifyLookState();
            return true;
        }

        public override void Tick(long now)
        {
            // MouseLookController is flushed by KeymapRuntime.Flush.
        }

        public override void Release(long now)
        {
            if (Owner._padLook.IsActive)
            {
                Owner._padLook.Deactivate();
            }

            if (_pointer >= 0)
            {
                ReleasePointer(_pointer);
                _pointer = -1;
            }

            Owner.NotifyLookState();
            Owner.TryFlushCursor();
            Owner.StateChanged?.Invoke();
            Finished = true;
        }

        public override void Cancel(long now) => Release(now);
    }

    /// <summary>
    /// Digital joystick sharing one finger between several direction keys. The finger lands at a
    /// jittered centre, tilt can be limited with <c>strength</c>, and direction changes can be
    /// interpolated over at least <c>smoothing</c> milliseconds. With humanization on, the actual
    /// duration is distance-limited and the path is a small S curve instead of a straight snap.
    /// </summary>
    private sealed class JoystickAction : RuntimeAction
    {
        /// <summary>Human thumb speed cap for a joystick transition, in video short sides per second.</summary>
        private const double MaxSpeedShortSidesPerSecond = 1.8;

        /// <summary>Safety cap for an unusually long joystick travel (max radius with strength 2).</summary>
        private const int MaxTransitionMs = 400;

        private readonly CompiledAction _spec;
        private readonly int _centerX;
        private readonly int _centerY;
        private readonly int _radius;
        private readonly int _shortSide;
        private readonly double _strength;
        private readonly int _smoothing;
        private readonly Dictionary<int, JoystickDirection> _keys = [];
        private int _pointer = -1;
        private int _currentX;
        private int _currentY;
        private int _lastX;
        private int _lastY;
        private int _targetX;
        private int _targetY;
        private int _control1X;
        private int _control1Y;
        private int _control2X;
        private int _control2Y;
        private int _fromX;
        private int _fromY;
        private int _transitionMs;
        private long _transitionStart;
        private bool _transitioning;
        private bool _boostHeld;
        private bool _down;
        private long _nextAt;

        public JoystickAction(KeymapRuntime owner, CompiledAction spec)
            : base(owner)
        {
            _spec = spec;
            _ = TryResolve(spec.At!.Value, out _centerX, out _centerY);
            _shortSide = Math.Max(1, Math.Min(owner._frameWidth, owner._frameHeight) - 1);
            _radius = Math.Max(8, (int)Math.Round(spec.Radius * _shortSide));
            _strength = Math.Clamp(spec.Strength, 0.1, 2);
            _smoothing = Math.Clamp(spec.SmoothingMs, 0, 200);
            _boostHeld = spec.BoostKeys.Any(owner._heldBoostKeys.Contains);
        }

        public CompiledAction Spec => _spec;

        public override string Describe => "joystick " + _spec.At;

        public override bool Start(long now)
        {
            if (!Owner.FrameKnown || !TryAcquire(_spec.Pointer, out _pointer))
            {
                return false;
            }

            _currentX = _centerX;
            _currentY = _centerY;
            _lastX = _centerX;
            _lastY = _centerY;
            SendTouch(MotionAction.Down, _pointer, _centerX, _centerY, droppable: false);
            _down = true;
            _nextAt = now;
            return true;
        }

        public void Press(int virtualKey, JoystickDirection direction, long now)
        {
            if (!_down || !_keys.TryAdd(virtualKey, direction))
            {
                return;
            }

            SetTarget(now);
        }

        /// <summary>Recomputes the target when a boost key is pressed or released.</summary>
        public void UpdateBoost(IReadOnlySet<int> heldKeys, long now)
        {
            var boosted = _spec.BoostKeys.Any(heldKeys.Contains);
            if (boosted == _boostHeld)
            {
                return;
            }

            _boostHeld = boosted;
            if (_down)
            {
                SetTarget(now);
            }
        }

        public void ReleaseKey(int virtualKey, long now)
        {
            if (!_down || !_keys.Remove(virtualKey))
            {
                return;
            }

            if (_keys.Count == 0)
            {
                var (upX, upY) = Owner.JitterLiftPoint(_lastX, _lastY);
                SendTouch(MotionAction.Up, _pointer, upX, upY, droppable: false);
                _down = false;
                ReleasePointer(_pointer);
                _pointer = -1;
                Finished = true;
                return;
            }

            SetTarget(now);
        }

        public override void Tick(long now)
        {
            if (!_down || !_transitioning || now < _nextAt)
            {
                return;
            }

            // Four milliseconds (the runtime tick) gives the pointer-trace overlay enough points to
            // show a curve instead of one straight segment between the old and the new target.
            _nextAt = now + KeymapRuntime.TickIntervalMs;
            Advance(now);
        }

        public override void Release(long now) => Cancel(now);

        public override void Cancel(long now)
        {
            if (_down)
            {
                var (upX, upY) = Owner.JitterLiftPoint(_lastX, _lastY);
                SendTouch(MotionAction.Up, _pointer, upX, upY, droppable: false);
                _down = false;
            }

            if (_pointer >= 0)
            {
                ReleasePointer(_pointer);
                _pointer = -1;
            }

            Finished = true;
        }

        private void SetTarget(long now)
        {
            var dx = 0.0;
            var dy = 0.0;
            var hasUp = false;
            foreach (var direction in _keys.Values)
            {
                switch (direction)
                {
                    case JoystickDirection.Up:
                        dy -= 1;
                        hasUp = true;
                        break;
                    case JoystickDirection.Down:
                        dy += 1;
                        break;
                    case JoystickDirection.Left:
                        dx -= 1;
                        break;
                    case JoystickDirection.Right:
                        dx += 1;
                        break;
                }
            }

            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 1)
            {
                dx /= length;
                dy /= length;
            }

            // Boost only affects the Up component (not Left/Right), and is applied after the
            // diagonal normalization so a plain Up press really travels 2 x the normal distance.
            if (_boostHeld && hasUp)
            {
                dy *= 2;
            }

            // A human thumb does not hit the exact 0/45/90 degree vector or distance each time.
            if (length > 0)
            {
                (dx, dy) = Owner.JitterDirection(dx, dy);
            }

            _targetX = (int)Math.Round(_centerX + dx * _radius * _strength);
            _targetY = (int)Math.Round(_centerY + dy * _radius * _strength);
            _targetX = Math.Clamp(_targetX, 0, Math.Max(0, Owner._frameWidth - 1));
            _targetY = Math.Clamp(_targetY, 0, Math.Max(0, Owner._frameHeight - 1));

            _fromX = _currentX;
            _fromY = _currentY;
            (_control1X, _control1Y, _control2X, _control2Y) =
                Owner.BuildJoystickPath(_fromX, _fromY, _targetX, _targetY);
            _transitionMs = ResolveTransitionMs(_fromX, _fromY, _targetX, _targetY);
            _transitionStart = now;
            _transitioning = true;
            _nextAt = now;

            if (_transitionMs <= 0)
            {
                _currentX = _targetX;
                _currentY = _targetY;
                _transitioning = false;
                EmitMove();
                return;
            }

            Advance(now);
        }

        /// <summary>
        /// Resolves the transition duration. <c>smoothing</c> is the minimum; with humanization on,
        /// a distance cap keeps a full deflection at roughly the speed of a thumb instead of
        /// crossing the whole joystick in 30 ms. <c>smoothing: 0</c> keeps the explicit instant mode.
        /// </summary>
        private int ResolveTransitionMs(int fromX, int fromY, int targetX, int targetY)
        {
            if (_smoothing <= 0)
            {
                return 0;
            }

            if (!Owner.HumanizeEnabled)
            {
                return _smoothing;
            }

            var dx = targetX - fromX;
            var dy = targetY - fromY;
            var distance = Math.Sqrt(dx * dx + dy * dy);

            // 1.8 short sides per second is about 110 ms for a full deflection on a 1080p frame.
            var maxSpeed = Math.Max(1.0, _shortSide * MaxSpeedShortSidesPerSecond);
            var byDistance = (int)Math.Ceiling(distance / maxSpeed * 1000);
            var duration = Math.Clamp(
                Owner.JitterSmoothing(Math.Max(_smoothing, byDistance)),
                _smoothing,
                MaxTransitionMs);
            return duration;
        }

        private void Advance(long now)
        {
            if (!_transitioning)
            {
                return;
            }

            var t = Math.Clamp((double)(now - _transitionStart) / _transitionMs, 0, 1);
            if (Owner.HumanizeEnabled)
            {
                // A thumb accelerates from rest, moves through the stick and settles at the target.
                // Smoothstep gives that acceleration/deceleration; a cubic Bézier with two slightly
                // opposed control points also gives the path a gentle S shape, so consecutive
                // pointer samples are not collinear.
                var eased = t * t * (3 - 2 * t);
                var inverse = 1 - eased;
                _currentX = (int)Math.Round(
                    inverse * inverse * inverse * _fromX +
                    3 * inverse * inverse * eased * _control1X +
                    3 * inverse * eased * eased * _control2X +
                    eased * eased * eased * _targetX);
                _currentY = (int)Math.Round(
                    inverse * inverse * inverse * _fromY +
                    3 * inverse * inverse * eased * _control1Y +
                    3 * inverse * eased * eased * _control2Y +
                    eased * eased * eased * _targetY);
            }
            else
            {
                _currentX = (int)Math.Round(_fromX + (_targetX - _fromX) * t);
                _currentY = (int)Math.Round(_fromY + (_targetY - _fromY) * t);
            }

            if (t >= 1)
            {
                _transitioning = false;
            }

            EmitMove();
        }

        private void EmitMove()
        {
            _currentX = Math.Clamp(_currentX, 0, Math.Max(0, Owner._frameWidth - 1));
            _currentY = Math.Clamp(_currentY, 0, Math.Max(0, Owner._frameHeight - 1));
            if (_currentX == _lastX && _currentY == _lastY)
            {
                return;
            }

            SendTouch(MotionAction.Move, _pointer, _currentX, _currentY, droppable: true);
            _lastX = _currentX;
            _lastY = _currentY;
        }
    }


    /// <summary>
    /// Sequential macro. Steps are flattened at compile time; waits are accumulated and sub-actions
    /// are started as their due time arrives. Releasing the key does not interrupt the macro (it is a
    /// fire-and-forget sequence); focus loss or a profile switch cancels it.
    /// </summary>
    private sealed class MacroAction : RuntimeAction
    {
        private readonly CompiledAction _spec;
        private readonly List<RuntimeAction> _subs = [];
        private long _startAt;
        private long _elapsed;
        private int _index;

        public MacroAction(KeymapRuntime owner, CompiledAction spec)
            : base(owner)
        {
            _spec = spec;
        }

        public override string Describe => $"macro({_spec.MacroSteps.Count} steps)";

        public override bool Start(long now)
        {
            _startAt = now;
            _elapsed = 0;
            _index = 0;
            Process(now);
            return true;
        }

        public override void Tick(long now)
        {
            Process(now);
            for (var i = _subs.Count - 1; i >= 0; i--)
            {
                var sub = _subs[i];
                if (!sub.Finished)
                {
                    sub.Tick(now);
                }

                if (sub.Finished)
                {
                    _subs.RemoveAt(i);
                }
            }

            if (_index >= _spec.MacroSteps.Count && _subs.Count == 0)
            {
                Finished = true;
            }
        }

        public override void Release(long now)
        {
            // A macro fires on key down and completes on its own.
        }

        public override void Cancel(long now)
        {
            foreach (var sub in _subs)
            {
                sub.Cancel(now);
            }

            _subs.Clear();
            Finished = true;
        }

        private void Process(long now)
        {
            while (_index < _spec.MacroSteps.Count)
            {
                var step = _spec.MacroSteps[_index];
                var due = _startAt + _elapsed + step.DelayMs;
                if (now < due)
                {
                    return;
                }

                _elapsed += step.DelayMs;
                _index++;
                if (step.Action is { } action)
                {
                    StartSub(action, now);
                }
            }
        }

        private void StartSub(CompiledAction action, long now)
        {
            switch (action.Kind)
            {
                case KeymapActionKind.Key:
                case KeymapActionKind.Text:
                case KeymapActionKind.Wheel:
                    Owner.StartAction(action, new PressedBinding(null, action), now);
                    return;

                case KeymapActionKind.Tap:
                case KeymapActionKind.LongPress:
                case KeymapActionKind.Swipe:
                {
                    var run = Owner.CreateRun(action);
                    if (run is not null && run.Start(now))
                    {
                        _subs.Add(run);
                    }
                    else
                    {
                        Owner._log?.Invoke("keymap: macro 子动作启动失败：" + action.Kind);
                    }

                    return;
                }

                default:
                    Owner._log?.Invoke("keymap: macro 不支持的动作：" + action.Kind);
                    return;
            }
        }
    }
}
