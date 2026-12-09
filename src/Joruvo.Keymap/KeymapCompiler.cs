using System.Text.Json;
using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Keymap;

/// <summary>
/// Validates a parsed <see cref="KeymapProfile"/> and turns it into an immutable
/// <see cref="CompiledProfile"/>: key names resolved, coordinates normalized, defaults applied,
/// trigger conflicts and pointer reservations checked. A profile with any error is not compiled,
/// so a bad hot reload can never half-apply.
/// </summary>
public static class KeymapCompiler
{
    public const int MaxMacroDepth = 3;
    public const int MaxMacroSteps = 256;

    public static KeymapCompileResult Compile(KeymapProfile profile, string source = "<memory>")
    {
        ArgumentNullException.ThrowIfNull(profile);
        var context = new Context(profile, source);
        var compiled = context.Build();
        return new KeymapCompileResult
        {
            Profile = context.HasErrors ? null : compiled,
            Issues = context.Issues,
        };
    }

    private sealed class Context
    {
        private readonly KeymapProfile _profile;
        private readonly string _source;
        private readonly List<KeymapIssue> _issues = [];
        private readonly List<CompiledBinding> _bindings = [];
        private readonly Dictionary<int, List<CompiledBinding>> _byKey = [];
        private readonly Dictionary<PointerButton, List<CompiledBinding>> _byMouse = [];
        private readonly HashSet<string> _bindingIdentities = new(StringComparer.Ordinal);

        private string _canvasMode = "normalized";
        private int _canvasWidth;
        private int _canvasHeight;
        private int _lookPointer = -1;
        private int? _switchKey;
        private string? _orientation;
        private CompiledMouseConfig _mouse = new();
        private CompiledMouseLook? _mouseLook;
        private CompiledMouseLook? _buttonLook;
        private CompiledBinding? _buttonLookOwner;

        public Context(KeymapProfile profile, string source)
        {
            _profile = profile;
            _source = string.IsNullOrWhiteSpace(source) ? "<memory>" : source;
        }

        public IReadOnlyList<KeymapIssue> Issues => _issues;

        public bool HasErrors => _issues.Any(issue => issue.Severity == KeymapIssueSeverity.Error);

        public CompiledProfile? Build()
        {
            if (_profile.Version != KeymapProfile.CurrentVersion)
            {
                Error("version", $"不支持的 keymap version={_profile.Version}；当前只支持 {KeymapProfile.CurrentVersion}。");
            }

            var name = _profile.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = System.IO.Path.GetFileNameWithoutExtension(_source);
                if (string.IsNullOrWhiteSpace(name) || name == "<memory>")
                {
                    name = "未命名键位";
                }

                Warn("name", "profile 没有 name，已使用文件名。");
            }

            if (_profile.RandomOffsetPixels is < 0 or > 32)
            {
                Error("randomOffsetPixels", "randomOffsetPixels 必须在 0–32 像素之间。");
            }

            CompileCanvas();
            CompileSwitchKey();
            _mouse = CompileMouse();
            ValidateMousePointers();

            if (_profile.Bindings is { Count: > 0 } bindings)
            {
                for (var i = 0; i < bindings.Count; i++)
                {
                    CompileBinding(bindings[i], $"bindings[{i}]");
                }
            }

            if (_buttonLook is not null && _mouseLook is not null)
            {
                Error("look", "mouse.mouseLook 与 FPS 视角只能配置一个。");
            }

            var look = _buttonLook ?? _mouseLook;
            var hasFpsOrFire = _bindings.Any(
                binding => binding.Action.Kind is KeymapActionKind.Fps or KeymapActionKind.Fire);
            // tapToggle can enter FPS too, so it also needs the reserved camera pointer even when
            // the profile has no dedicated fps button (the camera uses the default centre/radius).
            var needsLookPointer = _bindings.Any(
                binding => binding.Action.Kind is KeymapActionKind.Fps or KeymapActionKind.Fire or
                    KeymapActionKind.TapToggle);
            var effectiveLookPointer = look?.Pointer ?? (needsLookPointer ? 0 : -1);
            if (look is null && hasFpsOrFire)
            {
                Warn("bindings", "fps/fire 没有配置 look；运行时保留 pointer 0 作为视角手指。");
            }

            if (effectiveLookPointer >= 0)
            {
                foreach (var binding in _bindings)
                {
                    if (UsesPointer(binding.Action, effectiveLookPointer))
                    {
                        Error("bindings", $"按钮 {binding.KeyName} 的动作显式使用了保留指针 {effectiveLookPointer}。");
                    }
                }
            }

            ValidateSwitchKeyCollision();

            if (HasErrors)
            {
                return null;
            }

            var byKey = new Dictionary<int, IReadOnlyList<CompiledBinding>>(_byKey.Count);
            foreach (var (key, list) in _byKey)
            {
                byKey[key] = list;
            }

            var byMouse = new Dictionary<PointerButton, IReadOnlyList<CompiledBinding>>(_byMouse.Count);
            foreach (var (button, list) in _byMouse)
            {
                byMouse[button] = list;
            }

            return new CompiledProfile
            {
                Name = name!,
                Description = _profile.Description,
                SourcePath = _source,
                Priority = _profile.Priority,
                Package = Blank(_profile.Match?.Package),
                Activity = Blank(_profile.Match?.Activity),
                Orientation = _orientation,
                SwitchKey = _switchKey,
                Bindings = _bindings,
                BindingsByKey = byKey,
                BindingsByMouse = byMouse,
                Mouse = _mouse,
                Look = look,
                LookOwner = _buttonLookOwner,
                LookPointer = effectiveLookPointer,
                RandomOffset = _profile.RandomOffset,
                RandomOffsetPixels = Math.Clamp(_profile.RandomOffsetPixels, 0, 32),
            };
        }

        private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private void CompileCanvas()
        {
            if (_profile.Canvas is not { } canvas)
            {
                return;
            }

            var mode = string.IsNullOrWhiteSpace(canvas.Mode) ? "normalized" : canvas.Mode.Trim().ToLowerInvariant();
            switch (mode)
            {
                case "normalized":
                    break;
                case "absolute":
                    if (canvas.Width <= 0 || canvas.Height <= 0)
                    {
                        Error("canvas", "canvas.mode=absolute 时必须同时提供 width 和 height（像素）。");
                    }
                    else if (canvas.Width > 10_000 || canvas.Height > 10_000)
                    {
                        Error("canvas", "canvas.width/height 超出合理范围（1–10000）。");
                    }
                    else
                    {
                        _canvasMode = "absolute";
                        _canvasWidth = canvas.Width;
                        _canvasHeight = canvas.Height;
                    }

                    break;
                default:
                    Error("canvas.mode", $"未知的 canvas.mode=\"{canvas.Mode}\"；应为 normalized 或 absolute。");
                    break;
            }

            _orientation = NormalizeOrientation(canvas.Orientation);
        }
        private string? NormalizeOrientation(string? orientation)
        {
            if (string.IsNullOrWhiteSpace(orientation))
            {
                return null;
            }

            var value = orientation.Trim().ToLowerInvariant();
            if (value is "landscape" or "portrait")
            {
                return value;
            }

            Error("canvas.orientation", $"未知的 orientation=\"{orientation}\"；应为 landscape、portrait 或省略。");
            return null;
        }

        private void CompileSwitchKey()
        {
            if (string.IsNullOrWhiteSpace(_profile.SwitchKey))
            {
                return;
            }

            if (!KeymapNames.TryParse(_profile.SwitchKey, out var virtualKey))
            {
                Error("switchKey", $"无法识别的按键 \"{_profile.SwitchKey}\"。可使用 W、Space、F12 或 VK:0x57。");
                return;
            }

            _switchKey = virtualKey;
        }

        private CompiledMouseConfig CompileMouse()
        {
            CompiledMouseBinding? left = null;
            CompiledMouseBinding? right = null;
            CompiledMouseBinding? middle = null;
            CompiledMouseBinding? x1 = null;
            CompiledMouseBinding? x2 = null;
            CompiledWheel? wheel = null;

            if (_profile.Mouse is not null)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (rawName, binding) in _profile.Mouse)
                {
                    var name = rawName.Trim().ToLowerInvariant();
                    var path = $"mouse.{rawName}";
                    if (!seen.Add(name))
                    {
                        Error(path, $"重复的鼠标配置 \"{rawName}\"。");
                        continue;
                    }

                    if (binding is null)
                    {
                        Error(path, "鼠标配置不能为 null。");
                        continue;
                    }

                    if (name == "wheel")
                    {
                        wheel = CompileWheel(binding, path);
                        continue;
                    }

                    var compiled = name switch
                    {
                        "left" => CompileMouseBinding(binding, path),
                        "right" => CompileMouseBinding(binding, path),
                        "middle" => CompileMouseBinding(binding, path),
                        "x1" => CompileMouseBinding(binding, path),
                        "x2" => CompileMouseBinding(binding, path),
                        _ => null,
                    };

                    if (name is not ("left" or "right" or "middle" or "x1" or "x2"))
                    {
                        Error(path, $"未知的鼠标按键 \"{rawName}\"；应为 left、right、middle、x1、x2 或 wheel。");
                        continue;
                    }

                    switch (name)
                    {
                        case "left":
                            left = compiled;
                            break;
                        case "right":
                            right = compiled;
                            break;
                        case "middle":
                            middle = compiled;
                            break;
                        case "x1":
                            x1 = compiled;
                            break;
                        case "x2":
                            x2 = compiled;
                            break;
                    }
                }
            }

            return new CompiledMouseConfig
            {
                Left = left,
                Right = right,
                Middle = middle,
                X1 = x1,
                X2 = x2,
                Wheel = wheel,
                LookPointer = _lookPointer,
            };
        }

        private CompiledWheel? CompileWheel(KeymapMouseBinding binding, string path)
        {
            var type = NormalizeType(binding.Type);
            if (type is not null && type != "wheel")
            {
                Error(path + ".type", $"mouse.wheel 的 type 必须是 wheel，当前为 \"{binding.Type}\"。");
            }

            var dx = binding.Dx ?? 0;
            var dy = binding.Dy ?? 1;
            if (!double.IsFinite(dx) || !double.IsFinite(dy))
            {
                Error(path, "滚轮 dx/dy 必须是有限数字。");
                return null;
            }

            if (Math.Abs(dx) > 16 || Math.Abs(dy) > 16)
            {
                Error(path, "滚轮 dx/dy 超出 ±16 的协议范围。");
            }

            return new CompiledWheel(dx, dy, CompilePoint(binding.At, path + ".at"));
        }

        private CompiledMouseBinding? CompileMouseBinding(KeymapMouseBinding binding, string path)
        {
            var type = NormalizeType(binding.Type);
            if (type is null)
            {
                Error(path + ".type", "缺少鼠标动作 type（tap/longPress/key/mouseLook/wheel/none）。");
                return null;
            }

            if (type == "none")
            {
                return null;
            }

            if (type == "mouselook")
            {
                if (_lookPointer >= 0)
                {
                    Error(path, "一个 profile 只能有一个 mouseLook 绑定。");
                    return null;
                }

                var look = CompileMouseLook(binding, path);
                if (look is null)
                {
                    return null;
                }

                _lookPointer = look.Pointer;
                _mouseLook = look;
                return new CompiledMouseBinding(null, look);
            }

            var action = type switch
            {
                "tap" => CompileTap(binding.At, binding.Duration ?? 50, binding.Hold ?? false, binding.Pointer, path, "tap", false, 0),
                "longpress" => CompileTap(binding.At, binding.Duration ?? 650, binding.Hold ?? false, binding.Pointer, path, "longPress", false, 0),
                "key" => CompileKeyAction(binding.Key, binding.AndroidKey, binding.KeyAction, path),
                "text" => CompileText(binding.Text, binding.Paste, path),
                _ => null,
            };

            if (action is null)
            {
                if (type is not ("tap" or "longpress" or "key" or "text"))
                {
                    Error(path + ".type", $"鼠标动作不支持 type=\"{binding.Type}\"；可用 tap、longPress、key、mouseLook、wheel、none。");
                }

                return null;
            }

            return new CompiledMouseBinding(action, null);
        }

        private CompiledMouseLook? CompileMouseLook(KeymapMouseBinding binding, string path)
        {
            var pointer = ValidatePointer(binding.Pointer ?? 0, path + ".pointer") ?? 0;
            var center = CompilePoint(binding.Center, path + ".center") ?? new KeymapPoint(0.5, 0.5);
            var radius = binding.Radius is null ? new KeymapPoint(0.20, 0.26) : CompilePoint(binding.Radius, path + ".radius");
            if (radius is null)
            {
                return null;
            }

            if (radius.Value.X <= 0 || radius.Value.Y <= 0)
            {
                Error(path + ".radius", "鼠标视角半径必须大于 0。");
                return null;
            }

            if (radius.Value.X > 0.45 || radius.Value.Y > 0.45)
            {
                Warn(path + ".radius", "鼠标视角半径大于 0.45，运行时会被钳制到 0.45。");
            }

            var mode = MouseLookMode.Recenter;
            if (!string.IsNullOrWhiteSpace(binding.Mode))
            {
                switch (binding.Mode.Trim().ToLowerInvariant())
                {
                    case "recenter":
                        break;
                    case "clamp":
                        mode = MouseLookMode.Clamp;
                        break;
                    case "unbounded":
                        mode = MouseLookMode.Unbounded;
                        break;
                    default:
                        Error(path + ".mode", $"未知的 mouseLook mode=\"{binding.Mode}\"；应为 recenter、clamp 或 unbounded。");
                        break;
                }
            }

            double? sensitivity = null;
            if (binding.Sensitivity is { } value)
            {
                if (!double.IsFinite(value) || value is <= 0 or > 20)
                {
                    Error(path + ".sensitivity", "鼠标视角灵敏度必须在 0.05–20 之间（1.0 = 每个 Raw 计数移动 1 像素）。");
                }
                else
                {
                    sensitivity = value;
                }
            }

            return new CompiledMouseLook(
                sensitivity,
                binding.InvertY,
                pointer,
                center.Clamp(),
                new KeymapPoint(Math.Min(radius.Value.X, 0.45), Math.Min(radius.Value.Y, 0.45)),
                mode);
        }

        /// <summary>
        /// FPS camera: <c>at</c> is both the button position and the camera centre, <c>radius</c>
        /// is the clamp ellipse (same shape as a lookPad) and <c>lookMode</c> defaults to recenter.
        /// </summary>
        private CompiledMouseLook? CompileFpsLook(KeymapBinding binding, string path)
        {
            KeymapPoint? center = null;
            if (binding.At is not null)
            {
                center = CompilePoint(binding.At, path + ".at");
                if (center is null)
                {
                    return null;
                }
            }

            center ??= new KeymapPoint(0.5, 0.5);

            KeymapPoint? radius = null;
            if (binding.Radius is not null)
            {
                radius = CompilePoint(binding.Radius, path + ".radius");
                if (radius is null)
                {
                    return null;
                }
            }

            radius ??= new KeymapPoint(0.20, 0.26);
            if (radius.Value.X <= 0 || radius.Value.Y <= 0)
            {
                Error(path + ".radius", "FPS 视角半径必须大于 0。");
                return null;
            }

            if (radius.Value.X > 0.45 || radius.Value.Y > 0.45)
            {
                Warn(path + ".radius", "FPS 视角半径大于 0.45，运行时会被钳制到 0.45。");
            }

            var clampedRadius = new KeymapPoint(
                Math.Min(radius.Value.X, 0.45),
                Math.Min(radius.Value.Y, 0.45));
            if (center.Value.X - clampedRadius.X < 0 || center.Value.X + clampedRadius.X > 1 ||
                center.Value.Y - clampedRadius.Y < 0 || center.Value.Y + clampedRadius.Y > 1)
            {
                Warn(path + ".radius",
                    "FPS 视角圆超出画面，运行时会被对称缩小到画面内；如需完整半径请减小 radius 或把 at 移离边缘。");
            }

            return new CompiledMouseLook(
                CompileLookSensitivity(binding.Sensitivity, path),
                binding.InvertY,
                ValidatePointer(binding.Pointer ?? 0, path + ".pointer") ?? 0,
                center.Value.Clamp(),
                clampedRadius,
                CompileLookMode(binding.LookMode, path + ".lookMode"));
        }

        /// <summary>recenter (default), clamp or unbounded.</summary>
        private MouseLookMode CompileLookMode(string? value, string path)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return MouseLookMode.Recenter;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "recenter":
                    return MouseLookMode.Recenter;
                case "clamp":
                    return MouseLookMode.Clamp;
                case "unbounded":
                    return MouseLookMode.Unbounded;
                default:
                    Error(path, $"未知的视角模式 \"{value}\"；应为 recenter、clamp 或 unbounded。");
                    return MouseLookMode.Recenter;
            }
        }

        /// <summary>Camera sensitivity: null means "use the profile/global value".</summary>
        private double? CompileLookSensitivity(double? value, string path)
        {
            if (value is null)
            {
                return null;
            }

            if (!double.IsFinite(value.Value) || value.Value is <= 0 or > 20)
            {
                Error(path + ".sensitivity", "视角灵敏度必须在 0.05–20 之间（1.0 = 每个 Raw 计数移动 1 像素）。");
                return null;
            }

            return value.Value;
        }

        /// <summary>Mouse actions compiled before the look binding may still use the reserved pointer explicitly.</summary>
        private void ValidateMousePointers()
        {
            if (_lookPointer < 0)
            {
                return;
            }

            foreach (var (name, binding) in new (string Name, CompiledMouseBinding? Binding)[]
                     {
                         ("left", _mouse.Left),
                         ("right", _mouse.Right),
                         ("middle", _mouse.Middle),
                         ("x1", _mouse.X1),
                         ("x2", _mouse.X2),
                     })
            {
                if (binding?.Action?.Pointer == _lookPointer)
                {
                    Error($"mouse.{name}.pointer", $"指针 {_lookPointer} 已被鼠标视角保留，动作不能使用。");
                }
            }
        }

        private void CompileBinding(KeymapBinding binding, string path)
        {
            var type = NormalizeType(binding.Type);
            if (type is null)
            {
                Error(path + ".type", "binding 缺少动作 type。");
                return;
            }

            var triggers = new TriggerSet();
            IReadOnlyDictionary<int, JoystickDirection>? directions = null;
            var ownsLook = false;
            KeymapPoint? fpsLookCenter = null;

            if (type == "joystick")
            {
                if (!string.IsNullOrWhiteSpace(binding.Key) || binding.Keys is { Count: > 0 } ||
                    binding.AndroidKey is not null)
                {
                    Error(path, "joystick 使用 directions 指定触发键，不能同时使用 key/keys/keycode。");
                }

                directions = CompileJoystickDirections(binding.Directions, path + ".directions", triggers.Keys);
                if (directions is null)
                {
                    return;
                }
            }
            else
            {
                if (binding.Directions is not null)
                {
                    Error(path + ".directions", "只有 joystick 支持 directions。");
                }

                if (!string.IsNullOrWhiteSpace(binding.BoostKey))
                {
                    Error(path + ".boostKey", "只有 joystick 支持 boostKey。");
                }

                AddTriggers(binding, path, triggers);
                if (type != "key" && binding.AndroidKey is { } keycode)
                {
                    if (keycode.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        AddTrigger(keycode.GetString(), path + ".keycode", triggers);
                    }
                    else
                    {
                        Error(path + ".keycode", "按钮触发用的 keycode 必须是字符串；数值 keycode 只用于 type=key。");
                    }
                }

                if (triggers.IsEmpty)
                {
                    Error(path + ".key", "button 缺少触发键 key/keys/keycode。");
                    return;
                }
            }

            if (triggers.Mouse.Count > 1)
            {
                Error(path, "一个按钮最多支持一个鼠标触发键。");
                return;
            }

            if (type == "fps")
            {
                // The FPS button's at is the camera centre and its radius the clamp ellipse
                // (same shape as lookPad); lookMode defaults to recenter.
                var declaresLook = binding.Radius is not null || binding.LookMode is not null ||
                                   binding.InvertY is not null || binding.Sensitivity is not null;
                var look = CompileFpsLook(binding, path);
                if (look is null)
                {
                    return;
                }

                if (_buttonLook is null)
                {
                    _buttonLook = look;
                    _lookPointer = look.Pointer;
                    ownsLook = true;
                    fpsLookCenter = look.Center;
                }
                else if (declaresLook)
                {
                    Warn(path, "一个 profile 只有一个视角范围；已使用前一个 FPS 按钮的 at/radius。");
                }
            }

            var mouseButton = triggers.Mouse.Count == 1 ? triggers.Mouse[0] : (PointerButton?)null;
            var action = CompileAction(binding, type, path, directions, fpsLookCenter);
            if (action is null)
            {
                return;
            }

            var when = ParseWhen(binding.When, path + ".when");

            var whenIdentity = ((int)when.Modifiers).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var identities = new List<string>(triggers.Keys.Count + 1);
            identities.AddRange(triggers.Keys.Select(virtualKey => $"key:{virtualKey}|{whenIdentity}"));
            if (mouseButton is { } button)
            {
                identities.Add($"mouse:{button}|{whenIdentity}");
            }

            foreach (var identity in identities)
            {
                if (_bindingIdentities.Contains(identity))
                {
                    Error(path, "重复绑定：该触发键在相同 when 条件下已有动作。");
                    return;
                }
            }

            foreach (var identity in identities)
            {
                _bindingIdentities.Add(identity);
            }

            var keyName = string.Join("/", triggers.Keys
                .Select(KeymapNames.Describe)
                .Concat(triggers.Mouse.Select(button => "Mouse" + button)));
            var compiled = new CompiledBinding(
                triggers.Keys.Count > 0 ? triggers.Keys[0] : 0,
                keyName,
                action,
                when)
            {
                VirtualKeys = triggers.Keys,
                MouseButton = mouseButton,
                Id = NormalizeId(binding.Id, path),
                Label = NormalizeLabel(binding.Name, path + ".name"),
                Comment = NormalizeComment(binding.Comment ?? binding.Description, path + ".comment"),
                Box = CompileBox(binding.Box, path + ".box"),
                Hidden = binding.Hidden ?? false,
            };

            if (ownsLook)
            {
                _buttonLookOwner = compiled;
            }

            _bindings.Add(compiled);
            foreach (var virtualKey in triggers.Keys)
            {
                if (!_byKey.TryGetValue(virtualKey, out var list))
                {
                    list = [];
                    _byKey[virtualKey] = list;
                }

                list.Add(compiled);
            }

            if (mouseButton is { } mouse)
            {
                if (!_byMouse.TryGetValue(mouse, out var list))
                {
                    list = [];
                    _byMouse[mouse] = list;
                }

                list.Add(compiled);
            }
        }

        private sealed class TriggerSet
        {
            public List<int> Keys { get; } = [];

            public List<PointerButton> Mouse { get; } = [];

            public bool IsEmpty => Keys.Count == 0 && Mouse.Count == 0;
        }

        private void AddTriggers(KeymapBinding binding, string path, TriggerSet triggers)
        {
            if (binding.Keys is { Count: > 0 } keys)
            {
                for (var i = 0; i < keys.Count; i++)
                {
                    AddTrigger(keys[i], $"{path}.keys[{i}]", triggers);
                }
            }

            if (!string.IsNullOrWhiteSpace(binding.Key))
            {
                AddTrigger(binding.Key, path + ".key", triggers);
            }

            if (triggers.Keys.Count > 8)
            {
                Error(path + ".keys", "一个按钮最多支持 8 个键盘触发键。");
            }
        }

        private void AddTrigger(string? key, string path, TriggerSet triggers)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                Error(path, "触发键不能为空。");
                return;
            }

            if (!KeymapNames.TryParseKeyCode(key, out var virtualKey, out var mouseButton))
            {
                Error(path, $"无法识别的按键 \"{key}\"。可使用 KeyW、Space、F12、MouseLeft 或 VK:0x57。");
                return;
            }

            if (mouseButton is { } mouse)
            {
                if (triggers.Mouse.Contains(mouse))
                {
                    Error(path, $"鼠标触发键 {key} 重复。");
                }
                else
                {
                    triggers.Mouse.Add(mouse);
                }

                return;
            }

            if (triggers.Keys.Contains(virtualKey))
            {
                Error(path, $"触发键 {key} 重复。");
                return;
            }

            triggers.Keys.Add(virtualKey);
        }

        private string? NormalizeLabel(string? value, string path)
        {
            return NormalizeText(value, path, 40);
        }

        private string? NormalizeComment(string? value, string path)
        {
            return NormalizeText(value, path, 200);
        }

        private string? NormalizeText(string? value, string path, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var text = value.Trim();
            if (text.Length > maxLength)
            {
                Warn(path, $"文本过长，已截断到 {maxLength} 字符。");
                text = text[..maxLength];
            }

            return text;
        }

        private IReadOnlyDictionary<int, JoystickDirection>? CompileJoystickDirections(
            Dictionary<string, string>? directions,
            string path,
            List<int> triggers)
        {
            if (directions is not { Count: > 0 })
            {
                Error(path, "joystick 需要 directions：up/down/left/right 到按键的映射。");
                return null;
            }

            var result = new Dictionary<int, JoystickDirection>();
            foreach (var (rawName, keyName) in directions)
            {
                var name = rawName.Trim().ToLowerInvariant();
                JoystickDirection direction;
                switch (name)
                {
                    case "up" or "u":
                        direction = JoystickDirection.Up;
                        break;
                    case "down" or "d":
                        direction = JoystickDirection.Down;
                        break;
                    case "left" or "l":
                        direction = JoystickDirection.Left;
                        break;
                    case "right" or "r":
                        direction = JoystickDirection.Right;
                        break;
                    default:
                        Error(path, $"未知方向 \"{rawName}\"；应为 up、down、left、right。");
                        continue;
                }

                if (!KeymapNames.TryParseKeyCode(keyName, out var virtualKey, out var mouseButton) ||
                    mouseButton is not null)
                {
                    Error(path, $"方向 {rawName} 的按键 \"{keyName}\" 无法识别（joystick 只接受键盘键）。");
                    continue;
                }

                foreach (var key in KeymapNames.MatchingKeys(virtualKey))
                {
                    if (result.ContainsKey(key))
                    {
                        Error(path, $"方向键 {KeymapNames.Describe(key)} 重复。");
                        continue;
                    }

                    result[key] = direction;
                    if (!triggers.Contains(key))
                    {
                        triggers.Add(key);
                    }
                }
            }

            if (result.Count < 2)
            {
                Error(path, "joystick 至少需要两个不同方向（常用 wasd 四方向）。");
                return null;
            }

            if (result.Count > 8)
            {
                Error(path, "joystick 方向键过多（最多 8 个物理键）。");
                return null;
            }

            return result;
        }

        /// <summary>
        /// Joysticks are always circles: the schema accepts a scalar radius or [r, r]; the compiled
        /// value is normalized to the shorter video/canvas side.
        /// </summary>
        private double? CompileCircleRadius(double[]? value, string path)
        {
            if (value is null)
            {
                return 0.10;
            }

            if (value.Length == 0)
            {
                Error(path, "joystick 半径不能为空。");
                return null;
            }

            if (value.Length > 2)
            {
                Error(path, "joystick 半径只接受一个数字（圆的半径）。");
                return null;
            }

            var x = value[0];
            var y = value.Length > 1 ? value[1] : x;
            if (!double.IsFinite(x) || !double.IsFinite(y))
            {
                Error(path, "joystick 半径必须是有限数字。");
                return null;
            }

            if (x <= 0 || y <= 0)
            {
                Error(path, "joystick 半径必须大于 0。");
                return null;
            }

            if (Math.Abs(x - y) > 1e-6)
            {
                Error(path, "joystick 半径只接受一个数字（圆的半径）；X/Y 不能不同。");
                return null;
            }

            var shorterSide = _canvasMode == "absolute"
                ? Math.Max(1, Math.Min(_canvasWidth, _canvasHeight))
                : 1;
            var normalized = x / shorterSide;
            if (normalized <= 0 || !double.IsFinite(normalized))
            {
                Error(path, "joystick 半径无法换算。");
                return null;
            }

            return Math.Min(normalized, 0.45);
        }

        /// <summary>Parses the optional joystick boost key (keyboard only, generic modifiers expand).</summary>
        private IReadOnlyList<int> CompileBoostKeys(
            string? value,
            IReadOnlyDictionary<int, JoystickDirection> directions,
            string path)
        {
            var result = new List<int>();
            if (string.IsNullOrWhiteSpace(value))
            {
                return result;
            }

            if (!KeymapNames.TryParseKeyCode(value, out var virtualKey, out var mouseButton) ||
                mouseButton is not null)
            {
                Error(path, $"boostKey \"{value}\" 无法识别；只支持键盘键。");
                return result;
            }

            foreach (var key in KeymapNames.MatchingKeys(virtualKey))
            {
                if (directions.ContainsKey(key))
                {
                    Error(path, $"boostKey {KeymapNames.Describe(key)} 不能与摇杆方向键重复。");
                    continue;
                }

                if (!result.Contains(key))
                {
                    result.Add(key);
                }
            }

            return result;
        }

        private string? NormalizeId(string? id, string path)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            var value = id.Trim();
            if (value.Length > 40)
            {
                Error(path + ".id", "id 过长（最多 40 字符）。");
                return null;
            }

            return value;
        }

        private CompiledAction? CompileAction(
            KeymapBinding binding,
            string type,
            string path,
            IReadOnlyDictionary<int, JoystickDirection>? directions = null,
            KeymapPoint? fpsLookCenter = null)
        {
            // An fps button's `pointer` belongs to the reserved camera finger (compiled with the
            // flat look), not to a touch action, so it is not validated as an action pointer.
            var pointer = type == "fps" ? null : ValidatePointer(binding.Pointer, path + ".pointer");
            if (pointer is not null && pointer == _lookPointer)
            {
                Error(path + ".pointer", $"指针 {pointer} 已被鼠标视角保留，动作不能使用。");
                return null;
            }

            var hold = binding.Hold ?? false;
            var duration = binding.Duration ?? type switch
            {
                "longpress" => 650,
                "swipe" => 200,
                "tap" => 50,
                "doubletap" => 50,
                "multitap" => 40,
                "toggletap" => 50,
                _ => 0,
            };

            switch (type)
            {
                case "tap":
                    return CompileTap(binding.At, duration, hold, pointer, path, type, binding.Repeat ?? false, binding.Interval ?? 100);

                case "longpress":
                    return CompileTap(binding.At, duration, hold, pointer, path, type, false, 0);

                case "fps":
                    return CompileFps(binding, path, fpsLookCenter);

                case "toggletap":
                {
                    var at = CompileRequiredPoint(binding.At, path + ".at");
                    if (at is null)
                    {
                        return null;
                    }

                    var cursorAt = binding.CursorAt is null
                        ? at
                        : CompileRequiredPoint(binding.CursorAt, path + ".cursorAt");
                    if (cursorAt is null)
                    {
                        return null;
                    }

                    return new CompiledAction
                    {
                        Kind = KeymapActionKind.TapToggle,
                        At = at,
                        CursorAt = cursorAt,
                        DurationMs = ClampDuration(duration, 1, 1000, path, 50),
                        Pointer = pointer,
                    };
                }

                case "doubletap":
                {
                    var at = CompileRequiredPoint(binding.At, path + ".at");
                    if (at is null)
                    {
                        return null;
                    }

                    return new CompiledAction
                    {
                        Kind = KeymapActionKind.DoubleTap,
                        At = at,
                        DurationMs = ClampDuration(duration, 1, 5000, path, 50),
                        IntervalMs = Math.Clamp(binding.Interval ?? 80, 20, 2000),
                        Pointer = pointer,
                    };
                }

                case "multitap":
                    return CompileMultiTap(binding, path, pointer, duration);

                case "fire":
                {
                    var at = CompileRequiredPoint(binding.At, path + ".at");
                    if (at is null)
                    {
                        return null;
                    }

                    if (pointer == 0 && _lookPointer < 0)
                    {
                        Error(path + ".pointer", "pointer 0 保留给 fps/fire 的视角手指；请省略 pointer 或改用 1–9。");
                        return null;
                    }

                    return new CompiledAction
                    {
                        Kind = KeymapActionKind.Fire,
                        At = at,
                        DurationMs = 0,
                        Hold = true,
                        Pointer = pointer,
                    };
                }

                case "lookpad":
                {
                    var at = CompileRequiredPoint(binding.At, path + ".at");
                    if (at is null)
                    {
                        return null;
                    }

                    var radius = binding.Radius is null
                        ? new KeymapPoint(0.08, 0.08)
                        : CompilePoint(binding.Radius, path + ".radius");
                    if (radius is null)
                    {
                        return null;
                    }

                    if (radius.Value.X <= 0 || radius.Value.Y <= 0)
                    {
                        Error(path + ".radius", "lookPad 半径必须大于 0。");
                        return null;
                    }

                    if (at.Value.X - radius.Value.X < 0 || at.Value.X + radius.Value.X > 1 ||
                        at.Value.Y - radius.Value.Y < 0 || at.Value.Y + radius.Value.Y > 1)
                    {
                        Warn(path + ".radius",
                            "lookPad 的 Clamp 圆超出画面，运行时会被对称缩小到画面内；" +
                            "如需完整的半径请减小 radius 或把 at 移离边缘。");
                    }

                    return new CompiledAction
                    {
                        Kind = KeymapActionKind.LookPad,
                        At = at,
                        RadiusX = Math.Min(radius.Value.X, 0.45),
                        RadiusY = Math.Min(radius.Value.Y, 0.45),
                        Hold = true,
                        Pointer = pointer,
                        LookSensitivity = CompileSensitivity(binding.Sensitivity, path),
                        LookInvertY = binding.InvertY,
                    };
                }

                case "joystick":
                {
                    var at = CompileRequiredPoint(binding.At, path + ".at");
                    if (at is null)
                    {
                        return null;
                    }

                    if (directions is not { Count: > 0 })
                    {
                        Error(path + ".directions", "joystick 缺少方向键。");
                        return null;
                    }

                    var radius = CompileCircleRadius(binding.Radius, path + ".radius");
                    if (radius is null)
                    {
                        return null;
                    }

                    var strength = binding.Strength ?? 1.0;
                    if (!double.IsFinite(strength) || strength is < 0.1 or > 2)
                    {
                        Error(path + ".strength",
                            "joystick strength（移动距离 = 半径 × strength）必须在 0.1–2 之间。");
                        strength = Math.Clamp(strength, 0.1, 2);
                    }

                    var smoothing = binding.Smoothing ?? 0;
                    if (smoothing is < 0 or > 200)
                    {
                        Error(path + ".smoothing", "joystick smoothing 必须在 0–200 毫秒之间。");
                        smoothing = Math.Clamp(smoothing, 0, 200);
                    }

                    var boostKeys = CompileBoostKeys(binding.BoostKey, directions, path + ".boostKey");
                    if (boostKeys.Count > 0)
                    {
                        // The boosted target is center.Y - 2 * radius * strength. If that is above
                        // the frame the runtime clamps both normal and boosted movement to y=0, so
                        // W+Boost looks like it does not double. Warn instead of silently failing.
                        var boostedUp = at.Value.Y - radius.Value * 2 * strength;
                        if (boostedUp < 0)
                        {
                            Warn(path + ".boostKey",
                                "Boost 后的上移目标超出画面上边，运行时会钳制到 0，W+Boost 看起来不会翻倍；" +
                                "请下移摇杆或减小半径/strength。");
                        }
                    }

                    return new CompiledAction
                    {
                        Kind = KeymapActionKind.Joystick,
                        At = at,
                        Radius = radius.Value,
                        RadiusX = radius.Value,
                        RadiusY = radius.Value,
                        Strength = strength,
                        SmoothingMs = smoothing,
                        StrengthJitter = binding.StrengthJitter ?? true,
                        BoostKeys = boostKeys,
                        Hold = true,
                        Pointer = pointer,
                        Directions = directions,
                    };
                }

                case "swipe":
                {
                    // `from` is the canonical start point; `at` is accepted as a fallback so a
                    // hand-written button can use the shared anchor field.
                    var from = CompileRequiredPoint(binding.From ?? binding.At, path + ".from");
                    var to = CompileRequiredPoint(binding.To, path + ".to");
                    if (from is null || to is null)
                    {
                        return null;
                    }

                    var holdDuration = binding.HoldDuration ?? 0;
                    if (holdDuration is < 0 or > 5000)
                    {
                        Error(path + ".holdDuration", "swipe holdDuration 必须在 0–5000 毫秒之间。");
                        return null;
                    }

                    return new CompiledAction
                    {
                        Kind = KeymapActionKind.Swipe,
                        From = from,
                        To = to,
                        DurationMs = ClampDuration(duration, 1, 10_000, path, 200),
                        DelayMs = holdDuration,
                        Steps = CompileInterpolationSteps(binding.Steps, path),
                        Easing = CompileEasing(binding.Easing, path),
                        Hold = hold,
                        Pointer = pointer,
                    };
                }

                case "key":
                    return CompileKeyAction(null, binding.AndroidKey, binding.KeyAction, path);

                case "text":
                    return CompileText(binding.Text, binding.Paste, path);

                case "wheel":
                {
                    var dx = binding.Dx ?? 0;
                    var dy = binding.Dy ?? 1;
                    if (Math.Abs(dx) > 16 || Math.Abs(dy) > 16)
                    {
                        Error(path, "滚轮 dx/dy 超出 ±16 的协议范围。");
                    }

                    return new CompiledAction
                    {
                        Kind = KeymapActionKind.Wheel,
                        At = CompilePoint(binding.At, path + ".at"),
                        WheelDx = dx,
                        WheelDy = dy,
                    };
                }

                case "macro":
                {
                    var steps = CompileMacroSteps(binding.Steps, path, 0);
                    if (steps is null)
                    {
                        return null;
                    }

                    return new CompiledAction
                    {
                        Kind = KeymapActionKind.Macro,
                        MacroSteps = steps,
                    };
                }

                default:
                    Error(path + ".type", $"未知的动作类型 \"{binding.Type}\"。");
                    return null;
            }
        }

        private CompiledAction? CompileFps(KeymapBinding binding, string path, KeymapPoint? lookCenter)
        {
            var hold = binding.Hold ?? false;
            if (!string.IsNullOrWhiteSpace(binding.Mode))
            {
                switch (binding.Mode.Trim().ToLowerInvariant())
                {
                    case "toggle":
                        hold = false;
                        break;
                    case "hold":
                        hold = true;
                        break;
                    default:
                        Error(path + ".mode", $"未知的 fps mode=\"{binding.Mode}\"；应为 toggle 或 hold。");
                        break;
                }
            }

            KeymapPoint? cursorAt = binding.CursorAt is null
                ? null
                : CompilePoint(binding.CursorAt, path + ".cursorAt");
            if (binding.CursorAt is not null && cursorAt is null)
            {
                return null;
            }

            // The FPS key cap sits on `at`, which is also the camera centre. Old keyboard-only
            // profiles have no at: fall back to the merged look centre / cursorAt so the cap keeps
            // its previous position instead of jumping to the middle of the screen.
            var at = CompilePoint(binding.At, path + ".at") ?? lookCenter ?? cursorAt ?? new KeymapPoint(0.5, 0.5);

            return new CompiledAction
            {
                Kind = KeymapActionKind.Fps,
                At = at,
                CursorAt = cursorAt,
                FpsHold = hold,
                Hold = hold,
            };
        }

        private CompiledAction? CompileMultiTap(KeymapBinding binding, string path, int? pointer, int duration)
        {
            var at = CompileRequiredPoint(binding.At, path + ".at");
            if (at is null)
            {
                return null;
            }

            var count = binding.Count ?? 2;
            if (count is < 2 or > 10)
            {
                Error(path + ".count", "multiTap count 必须在 2–10 之间。");
                return null;
            }

            var interval = Math.Clamp(binding.Interval ?? 80, 20, 2000);
            var tap = new CompiledAction
            {
                Kind = KeymapActionKind.Tap,
                At = at,
                DurationMs = ClampDuration(duration, 1, 1000, path, 40),
                Pointer = pointer,
            };

            var steps = new List<CompiledMacroStep>(count * 2 - 1);
            for (var i = 0; i < count; i++)
            {
                steps.Add(new CompiledMacroStep(0, tap));
                if (i < count - 1)
                {
                    steps.Add(new CompiledMacroStep(interval, null));
                }
            }

            return new CompiledAction
            {
                Kind = KeymapActionKind.Macro,
                MacroSteps = steps,
            };
        }

        private double CompileSensitivity(double? value, string path)
        {
            if (value is null)
            {
                return 0;
            }

            if (!double.IsFinite(value.Value) || value.Value is <= 0 or > 20)
            {
                Error(path + ".sensitivity", "灵敏度必须在 0.05–20 之间（1.0 = 每个 Raw 计数移动 1 像素）。");
                return 0;
            }

            return value.Value;
        }

        private CompiledAction? CompileTap(
            double[]? at,
            int duration,
            bool hold,
            int? pointer,
            string path,
            string type,
            bool repeat,
            int interval)
        {
            var point = CompileRequiredPoint(at, path + ".at");
            if (point is null)
            {
                return null;
            }

            if (pointer is not null && pointer == _lookPointer)
            {
                Error(path + ".pointer", $"指针 {pointer} 已被鼠标视角保留，动作不能使用。");
                return null;
            }

            var clamped = ClampDuration(duration, 0, 10_000, path, 50);
            if (repeat && clamped <= 0)
            {
                Error(path + ".duration", "repeat 的 tap duration 必须大于 0。");
            }

            return new CompiledAction
            {
                Kind = string.Equals(type, "longpress", StringComparison.OrdinalIgnoreCase)
                    ? KeymapActionKind.LongPress
                    : KeymapActionKind.Tap,
                At = point,
                DurationMs = clamped,
                // repeat means "tap again while held"; holding the finger down would make the
                // first tap never lift, so repeat always wins over hold.
                Hold = repeat ? false : hold,
                Repeat = repeat,
                IntervalMs = repeat ? Math.Clamp(interval, 10, 5000) : 0,
                Pointer = pointer,
            };
        }

        private CompiledAction? CompileKeyAction(string? androidName, JsonElement? keycode, string? action, string path)
        {
            var code = ResolveAndroidKey(androidName, keycode, path);
            if (code is null)
            {
                return null;
            }

            var mode = KeymapKeyMode.Tap;
            if (!string.IsNullOrWhiteSpace(action))
            {
                switch (action.Trim().ToLowerInvariant())
                {
                    case "tap":
                        break;
                    case "down":
                        mode = KeymapKeyMode.Down;
                        break;
                    case "up":
                        mode = KeymapKeyMode.Up;
                        break;
                    default:
                        Error(path + ".action", $"未知的 key action=\"{action}\"；应为 tap、down 或 up。");
                        break;
                }
            }

            return new CompiledAction
            {
                Kind = KeymapActionKind.Key,
                AndroidKeyCode = code.Value,
                KeyMode = mode,
            };
        }

        private CompiledAction? CompileText(string? text, bool? paste, string path)
        {
            if (string.IsNullOrEmpty(text))
            {
                Error(path + ".text", "text 动作需要非空 text。");
                return null;
            }

            if (text.Length > ScrcpyProtocol.MaxClipboardTextLength)
            {
                Warn(path + ".text", $"文本超过 {ScrcpyProtocol.MaxClipboardTextLength} 字符，运行时会被截断。");
                text = Utf8Text.TruncateString(text, ScrcpyProtocol.MaxClipboardTextLength);
            }

            return new CompiledAction
            {
                Kind = KeymapActionKind.Text,
                Text = text,
                Paste = paste ?? true,
            };
        }

        private IReadOnlyList<CompiledMacroStep>? CompileMacroSteps(JsonElement? element, string path, int depth)
        {
            if (depth >= MaxMacroDepth)
            {
                Error(path, $"macro 嵌套超过 {MaxMacroDepth} 层。");
                return null;
            }

            if (element is null || element.Value.ValueKind != JsonValueKind.Array)
            {
                Error(path + ".steps", "macro 需要 steps 数组。");
                return null;
            }

            var steps = new List<CompiledMacroStep>();
            var counter = 0;
            CompileMacroStepArray(element.Value, path + ".steps", depth, steps, ref counter);
            if (steps.Count == 0)
            {
                Error(path + ".steps", "macro 至少需要一个步骤。");
                return null;
            }

            return steps;
        }

        private void CompileMacroStepArray(
            JsonElement array,
            string path,
            int depth,
            List<CompiledMacroStep> steps,
            ref int counter)
        {
            var index = 0;
            foreach (var item in array.EnumerateArray())
            {
                var itemPath = $"{path}[{index++}]";
                if (++counter > MaxMacroSteps)
                {
                    Error(itemPath, $"macro 步骤总数超过 {MaxMacroSteps}。");
                    return;
                }

                KeymapBinding? step;
                try
                {
                    step = item.Deserialize<KeymapBinding>(KeymapParser.Options);
                }
                catch (JsonException ex)
                {
                    Error(itemPath, "macro 步骤格式错误：" + ex.Message);
                    continue;
                }

                if (step is null)
                {
                    Error(itemPath, "macro 步骤不能为 null。");
                    continue;
                }

                if (step.Wait is { } wait)
                {
                    if (wait is < 0 or > 60_000)
                    {
                        Error(itemPath + ".wait", "wait 必须在 0–60000 毫秒之间。");
                    }
                    else
                    {
                        steps.Add(new CompiledMacroStep(wait, null));
                    }
                }

                var type = NormalizeType(step.Type);
                if (type is null)
                {
                    if (step.Wait is null)
                    {
                        Error(itemPath + ".type", "macro 步骤缺少 type（或只有 wait）。");
                    }

                    continue;
                }

                if (type == "macro")
                {
                    var nested = CompileMacroSteps(step.Steps, itemPath, depth + 1);
                    if (nested is not null)
                    {
                        steps.AddRange(nested);
                    }

                    continue;
                }

                if (type is "joystick" or "fps" or "toggletap" or "doubletap" or "fire" or "lookpad")
                {
                    Error(itemPath + ".type", $"macro 步骤不支持 {step.Type}；可用 tap/longPress/swipe/key/text/wheel/macro。");
                    continue;
                }

                if (type == "key" && !string.IsNullOrWhiteSpace(step.KeyAction) &&
                    !string.Equals(step.KeyAction.Trim(), "tap", StringComparison.OrdinalIgnoreCase))
                {
                    Error(itemPath + ".action", "macro 里的 key 步骤只支持 action=tap。");
                    continue;
                }

                // A macro step must finish by itself; a held tap would never release.
                step.Hold = false;
                var action = CompileAction(step, type, itemPath);
                if (action is not null)
                {
                    steps.Add(new CompiledMacroStep(0, action));
                }
            }
        }

        private int? ResolveAndroidKey(string? androidName, JsonElement? keycode, string path)
        {
            if (keycode is { } element)
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.Number when element.TryGetInt32(out var number):
                        if (number is >= 0 and <= 1000)
                        {
                            return number;
                        }

                        Error(path + ".keycode", "Android keycode 必须在 0–1000 之间。");
                        return null;
                    case JsonValueKind.String:
                        var textKey = element.GetString();
                        if (textKey is not null && AndroidKeyCode.TryParse(textKey, out var parsed))
                        {
                            return parsed;
                        }

                        Error(path + ".keycode", $"无法识别的 Android 按键 \"{textKey}\"（可用 HOME、BACK、KEYCODE_ENTER 或数字）。");
                        return null;
                    default:
                        Error(path + ".keycode", "keycode 必须是字符串或数字。");
                        return null;
                }
            }

            if (!string.IsNullOrWhiteSpace(androidName))
            {
                if (AndroidKeyCode.TryParse(androidName, out var named))
                {
                    return named;
                }

                Error(path + ".key", $"无法识别的 Android 按键 \"{androidName}\"。");
                return null;
            }

            Error(path, "key 动作需要 keycode（例如 \"HOME\"、\"BACK\" 或 4）。");
            return null;
        }

        private int CompileInterpolationSteps(JsonElement? element, string path)
        {
            if (element is null)
            {
                return 8;
            }

            if (element.Value.ValueKind != JsonValueKind.Number || !element.Value.TryGetInt32(out var steps))
            {
                Error(path + ".steps", "swipe 的 steps 必须是数字（插值点数）。");
                return 8;
            }

            if (steps is < 1 or > 128)
            {
                Error(path + ".steps", "swipe steps 必须在 1–128 之间。");
                return Math.Clamp(steps, 1, 128);
            }

            return steps;
        }

        private KeymapEasing CompileEasing(string? easing, string path)
        {
            if (string.IsNullOrWhiteSpace(easing))
            {
                return KeymapEasing.Linear;
            }

            switch (easing.Trim().ToLowerInvariant())
            {
                case "linear":
                    return KeymapEasing.Linear;
                case "easeout":
                case "ease-out":
                    return KeymapEasing.EaseOut;
                default:
                    Error(path + ".easing", $"未知的 easing=\"{easing}\"；应为 linear 或 easeOut。");
                    return KeymapEasing.Linear;
            }
        }

        private int ClampDuration(int value, int min, int max, string path, int fallback)
        {
            if (value < min || value > max)
            {
                Error(path + ".duration", $"duration 必须在 {min}–{max} 毫秒之间。");
                return Math.Clamp(value, min, max);
            }

            return value;
        }

        private int? ValidatePointer(int? pointer, string path)
        {
            if (pointer is null)
            {
                return null;
            }

            if (pointer is < 0 or > 9)
            {
                Error(path, "pointer 必须在 0–9 之间。");
                return null;
            }

            return pointer;
        }

        private CompiledWhen ParseWhen(string? when, string path)
        {
            if (string.IsNullOrWhiteSpace(when))
            {
                return CompiledWhen.None;
            }

            var modifiers = KeymapModifiers.None;
            foreach (var raw in when.Split(['+', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                switch (raw.Trim().ToLowerInvariant())
                {
                    case "shift":
                        modifiers |= KeymapModifiers.Shift;
                        break;
                    case "ctrl":
                    case "control":
                        modifiers |= KeymapModifiers.Control;
                        break;
                    case "alt":
                        modifiers |= KeymapModifiers.Alt;
                        break;
                    case "win":
                    case "windows":
                        modifiers |= KeymapModifiers.Windows;
                        break;
                    default:
                        Error(path, $"无法识别的 when 条件 \"{raw}\"；可用 shift、ctrl、alt、win。");
                        break;
                }
            }

            return new CompiledWhen(modifiers);
        }

        private static bool UsesPointer(CompiledAction action, int pointer)
        {
            if (action.Pointer == pointer)
            {
                return true;
            }

            foreach (var step in action.MacroSteps)
            {
                if (step.Action is { } nested && UsesPointer(nested, pointer))
                {
                    return true;
                }
            }

            return false;
        }

        private void ValidateSwitchKeyCollision()
        {
            if (_switchKey is { } switchKey && _byKey.ContainsKey(switchKey))
            {
                Warn("switchKey", "switchKey 同时也是某个绑定的触发键；切换键优先。");
            }

            if (_switchKey is { } boostSwitch &&
                _bindings.Any(binding => binding.Action.BoostKeys.Contains(boostSwitch)))
            {
                Warn("switchKey", "switchKey 同时也是 joystick 的 boostKey；切换键优先，boost 不会生效。");
            }
        }

        /// <summary>
        /// Lower-cases a type name and normalizes the one spelling that differs from the JSON
        /// canonical name (<c>tapToggle</c> is stored as <c>toggletap</c> internally).
        /// </summary>
        private static string? NormalizeType(string? type)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                return null;
            }

            return type.Trim().ToLowerInvariant() switch
            {
                "tap" => "tap",
                "longpress" => "longpress",
                "doubletap" => "doubletap",
                "multitap" => "multitap",
                "swipe" => "swipe",
                "joystick" => "joystick",
                "fire" => "fire",
                "lookpad" => "lookpad",
                "fps" => "fps",
                "taptoggle" => "toggletap",
                "key" => "key",
                "text" => "text",
                "wheel" => "wheel",
                "macro" => "macro",
                "mouselook" => "mouselook",
                _ => type.Trim().ToLowerInvariant(),
            };
        }

        private KeymapPoint? CompileRequiredPoint(double[]? value, string path)
        {
            if (value is null)
            {
                Error(path, "缺少坐标。");
                return null;
            }

            return CompilePoint(value, path);
        }

        private KeymapPoint? CompilePoint(double[]? value, string path)
        {
            if (value is null)
            {
                return null;
            }

            if (value.Length != 2)
            {
                Error(path, "坐标必须是 [x, y] 两个数字。");
                return null;
            }

            var x = value[0];
            var y = value[1];
            if (!double.IsFinite(x) || !double.IsFinite(y))
            {
                Error(path, "坐标必须是有限数字。");
                return null;
            }

            if (_canvasMode == "absolute")
            {
                x /= _canvasWidth;
                y /= _canvasHeight;
            }

            if (x is < -0.05 or > 1.05 || y is < -0.05 or > 1.05)
            {
                Error(path, $"坐标 ({x:0.###}, {y:0.###}) 超出画布范围 0–1。");
                return null;
            }

            if (x is < 0 or > 1 || y is < 0 or > 1)
            {
                Warn(path, "坐标超出 0–1，已钳制到边缘。");
            }

            return new KeymapPoint(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
        }

        /// <summary>Compiles the optional overlay button box; it must be a positive width/height.</summary>
        private KeymapPoint? CompileBox(double[]? value, string path)
        {
            if (value is null)
            {
                return null;
            }

            if (value.Length != 2)
            {
                Error(path, "box 必须是 [width, height] 两个数字。");
                return null;
            }

            var box = CompilePoint(value, path);
            if (box is null)
            {
                return null;
            }

            if (box.Value.X < 0.01 || box.Value.Y < 0.01)
            {
                Error(path, "box 宽高必须大于 0.01（归一化画布）；太小的按钮无法点击。");
                return null;
            }

            if (box.Value.X > 0.95 || box.Value.Y > 0.95)
            {
                Warn(path, "box 宽高超过 0.95，已钳制到 0.95。");
            }

            return new KeymapPoint(
                Math.Clamp(box.Value.X, 0.01, 0.95),
                Math.Clamp(box.Value.Y, 0.01, 0.95));
        }

        private void Error(string path, string message) =>
            _issues.Add(new KeymapIssue(KeymapIssueSeverity.Error, _source, path, message));

        private void Warn(string path, string message) =>
            _issues.Add(new KeymapIssue(KeymapIssueSeverity.Warning, _source, path, message));
    }
}
