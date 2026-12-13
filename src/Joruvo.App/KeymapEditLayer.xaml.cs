using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Joruvo.App.Interop;
using Joruvo.Keymap;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Joruvo.App;

/// <summary>
/// In-place keymap editor (M6.2). It is hosted in a transparent, topmost owned window over the
/// live mirror window, draws high-contrast mapping buttons with drag/resize handles, and edits
/// button properties in a docked inspector. The editor works on a deep-copied working profile:
/// property/type/trigger changes are written to the model immediately and raised through
/// <see cref="ProfileChanged"/> for a debounced runtime preview; the original file is only
/// overwritten by <see cref="Save"/>.
/// </summary>
public partial class KeymapEditLayer : UserControl
{
    private static readonly Brush ChipFill = Freeze(new SolidColorBrush(Color.FromArgb(0xD9, 0x0B, 0x11, 0x18)));
    private static readonly Brush ChipText = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0xF8, 0xFC)));
    private static readonly Brush SelectedStroke = Freeze(new SolidColorBrush(Color.FromRgb(0x5C, 0xC8, 0xFF)));
    private static readonly Brush HandleFill = Freeze(new SolidColorBrush(Colors.White));
    private static readonly Brush HandleStroke = Freeze(new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x20)));
    private static readonly Brush HaloStroke = Freeze(new SolidColorBrush(Color.FromArgb(0xB0, 0x00, 0x00, 0x00)));
    private static readonly Brush ButtonColor = Freeze(new SolidColorBrush(Color.FromRgb(0x8C, 0xF0, 0xB0)));
    private static readonly Brush JoystickColor = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0xC9, 0x6B)));
    private static readonly Brush LookColor = Freeze(new SolidColorBrush(Color.FromRgb(0x5C, 0xC8, 0xFF)));
    private static readonly Brush SwipeColor = Freeze(new SolidColorBrush(Color.FromRgb(0xC8, 0xA8, 0xFF)));
    private static readonly Brush CursorColor = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
    private static readonly Brush GuideStroke = Freeze(new SolidColorBrush(Color.FromArgb(0x38, 0x5C, 0xC8, 0xFF)));
    private static readonly Brush GuideAxis = Freeze(new SolidColorBrush(Color.FromArgb(0x22, 0x8C, 0xF0, 0xB0)));
    private const double MinButtonDiameter = 40;
    private const double MaxButtonDiameter = 96;
    private const double HiddenMarkerOpacity = 0.45;

    private readonly List<KeymapBinding> _bindings = [];
    private readonly List<Marker> _markers = [];
    private readonly List<BindingChoice> _choices = [];
    private readonly List<TypeOption> _types = [];
    private KeymapProfile _profile = NewProfile();
    private string? _path;
    private string _directory = AppPaths.KeymapsDirectory;
    private (int Width, int Height) _videoSize = (1280, 720);
    private KeymapBinding? _selected;
    private bool _dirty;
    private bool _opened;
    private bool _updatingInspector;
    private bool _syncingRandomOffset;
    private bool _autoLayoutApplied;
    private bool _capturingKey;
    private bool _suppressKeyBoxTextInput;
    private bool _captureInputHook;
    private IntPtr _imeSuspendedHwnd;
    private IntPtr _savedImeContext;
    private KeymapBinding? _captureNewBinding;
    private bool _dirtyBeforeNewBinding;
    private KeyCaptureTarget _captureTarget = KeyCaptureTarget.Trigger;
    private Button? _captureButton;
    private KeyPicker? _capturePicker;
    private bool _suppressNextContextMenu;
    private long _suppressNextContextMenuAt;
    private ContextMenu? _canvasMenu;
    private ContextMenu? _markerMenu;
    private MenuItem? _markerTypeMenu;
    private MenuItem? _markerRecordItem;
    private MenuItem? _markerHoldItem;
    private MenuItem? _markerRepeatItem;
    private KeymapPoint _menuPosition = new(0.5, 0.5);
    private int _loadIssueCount;
    private string _lastStatus = "就绪";

    private DragMode _dragMode;
    private ResizeHandleKind _resizeHandle;
    private KeymapBinding? _dragBinding;
    private Point _dragStart;
    private Rect _dragStartBounds;
    private Rect _dragStartVideoRect;
    private KeymapPoint? _dragStartAnchor;
    private KeymapPoint? _dragStartTo;
    private KeymapPoint? _dragStartCursor;
    private bool _dragMoved;

    public KeymapEditLayer()
    {
        InitializeComponent();
        ResetTypeOptions();
        TypeCombo.ItemsSource = _types;
        HookInspectorEvents();
        BuildContextMenus();

        // KeyPicker disables IME on its own inner text box: key names must stay canonical ASCII
        // (KeyW/MouseLeft/LeftShift/...), while Name/Comment remain normal editable text so users
        // can still write Chinese labels.
    }

    /// <summary>Raised after a successful save; the window applies the file to the running mirror.</summary>
    public event Action<string>? Saved;

    /// <summary>
    /// Raised whenever the working copy changes (typing, type switch, drag, add/delete, key capture).
    /// The host debounces this and compiles the profile as a live preview; the file on disk is not
    /// touched until <see cref="Save"/>.
    /// </summary>
    public event Action<KeymapProfile>? ProfileChanged;

    /// <summary>Raised when the user wants to leave in-place edit mode.</summary>
    public event Action? DoneRequested;

    /// <summary>
    /// Raised by the toolbar “取消” after the user confirms discarding the working copy. The host
    /// exits edit mode without saving; the file on disk and the pre-edit runtime profile are kept.
    /// </summary>
    public event Action? CancelRequested;

    /// <summary>
    /// Raised right before a modal dialog (MessageBox / SaveFileDialog) is shown. The host hides the
    /// editor window because it is topmost and would otherwise cover the dialog.
    /// </summary>
    public event EventHandler? DialogOpening;

    /// <summary>Raised after the modal dialog closed; the host restores the editor window.</summary>
    public event EventHandler? DialogClosed;

    /// <summary>Owner used for modal dialogs (the mirror window; the editor window delegates here).</summary>
    public Window? DialogOwner { get; set; }

    public bool IsDirty => _dirty;

    public string? FilePath => _path;

    public KeymapProfile Profile => _profile;

    public KeymapBinding? SelectedBinding => _selected;

    public int SelectedBindingIndex => _selected is null ? -1 : _bindings.IndexOf(_selected);

    /// <summary>Loads a profile (or creates a new one) and prepares the layer for editing.</summary>
    public bool Open(string directory, string? path, (int Width, int Height) videoSize)
    {
        _directory = string.IsNullOrWhiteSpace(directory) ? AppPaths.KeymapsDirectory : directory;
        _videoSize = videoSize.Width > 0 && videoSize.Height > 0 ? videoSize : (1280, 720);
        _path = path;
        _loadIssueCount = 0;

        KeymapProfile profile;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            var result = KeymapLoader.LoadFile(path);
            if (result.Profile is null)
            {
                ShowMessage(
                    "无法解析该配置：\n" + string.Join('\n', result.Issues.Take(8)),
                    "键位编辑",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return false;
            }

            profile = result.Profile;
            _path = result.FilePath;
            _loadIssueCount = result.Issues.Count(issue => issue.Severity == KeymapIssueSeverity.Error) +
                              result.Issues.Count(issue => issue.Severity == KeymapIssueSeverity.Warning);
        }
        else
        {
            profile = NewProfile();
            _dirty = true;
        }

        _profile = CloneProfile(profile);
        _bindings.Clear();
        _bindings.AddRange(_profile.Bindings ?? []);
        foreach (var binding in _bindings)
        {
            NormalizeRetiredType(binding);
        }

        _profile.Bindings = _bindings;
        ResetTypeOptions();
        _selected = _bindings.FirstOrDefault();
        _dirty = string.IsNullOrWhiteSpace(path) || !File.Exists(path);
        _opened = true;
        _dragMode = DragMode.None;
        _dragBinding = null;
        _capturingKey = false;
        _captureNewBinding = null;
        _captureTarget = KeyCaptureTarget.Trigger;
        ResetCaptureButtons();
        TriggerConflictText.Visibility = Visibility.Collapsed;
        CloseContextMenus();
        RefreshChoices();
        LoadInspector();
        ShowInspector();
        UpdateChrome();
        SetStatus(_loadIssueCount > 0
            ? $"已加载工作副本 · {_loadIssueCount} 个校验问题（保存时会再校验）"
            : "工作副本编辑：属性修改即时生效，保存后才写回原文件");
        if (ActualWidth > 0 && ActualWidth < 980)
        {
            LeftPanel.Visibility = Visibility.Collapsed;
        }

        if (ActualWidth > 0 && ActualWidth < 800)
        {
            HideInspector();
        }

        UpdatePanelToggleVisuals();
        ScheduleRender();
        Focus();
        return true;
    }

    /// <summary>Clears the layer when edit mode ends.</summary>
    public void Close()
    {
        _opened = false;
        _capturingKey = false;
        _captureNewBinding = null;
        _captureTarget = KeyCaptureTarget.Trigger;
        _captureButton = null;
        _capturePicker = null;
        EndCaptureInputHook();
        CloseContextMenus();
        ClosePickerDropDowns();
        if (EditCanvas.IsMouseCaptured)
        {
            EditCanvas.ReleaseMouseCapture();
        }

        _bindings.Clear();
        _markers.Clear();
        _choices.Clear();
        _selected = null;
        _dragMode = DragMode.None;
        _dragBinding = null;
        EditCanvas.Children.Clear();
        InspectorPanel.Visibility = Visibility.Collapsed;
        RecordingBanner.Visibility = Visibility.Collapsed;
        TriggerConflictText.Visibility = Visibility.Collapsed;
        UpdatePanelToggleVisuals();
    }

    public void SetVideoSize((int Width, int Height) videoSize)
    {
        if (videoSize.Width <= 0 || videoSize.Height <= 0 || videoSize == _videoSize)
        {
            return;
        }

        _videoSize = videoSize;
        ScheduleRender();
    }

    /// <summary>Deletes the selected binding (Delete key / toolbar).</summary>
    public void DeleteSelected()
    {
        if (!_opened || _selected is null)
        {
            return;
        }

        _dragMode = DragMode.None;
        _dragBinding = null;
        if (EditCanvas.IsMouseCaptured)
        {
            EditCanvas.ReleaseMouseCapture();
        }

        var index = _bindings.IndexOf(_selected);
        _bindings.Remove(_selected);
        _selected = _bindings.Count == 0
            ? null
            : _bindings[Math.Clamp(index, 0, _bindings.Count - 1)];
        RefreshChoices();
        LoadInspector();
        MarkDirty();
        Render();
        SetStatus(_selected is null ? "已删除按钮" : "已删除按钮；可继续拖动或 Delete");
    }

    /// <summary>Moves the selected marker by a small pixel delta (arrow keys in the mirror window).</summary>
    public void NudgeSelected(int dxPixels, int dyPixels)
    {
        if (!_opened || _selected is null)
        {
            return;
        }

        var rect = GetVideoRect();
        if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var dx = dxPixels / rect.Width;
        var dy = dyPixels / rect.Height;
        var anchor = GetAnchorNormalized(_selected);
        if (anchor is not { } point)
        {
            return;
        }

        var marker = _markers.FirstOrDefault(item => ReferenceEquals(item.Binding, _selected));
        MoveBindingBy(_selected, point, dx, dy, rect, marker?.Bounds.Size ?? Size.Empty);
        RefreshInspectorCoordinates();
        MarkDirty();
        Render();
        SetStatus($"位置：{Format(GetAnchorNormalized(_selected)?.X ?? 0)}, {Format(GetAnchorNormalized(_selected)?.Y ?? 0)}");
    }

    private void MoveBindingBy(
        KeymapBinding binding,
        KeymapPoint start,
        double dx,
        double dy,
        Rect videoRect,
        Size markerSize,
        KeymapPoint? startTo = null)
    {
        var type = binding.Type?.ToLowerInvariant();
        if (IsSwipeKind(type))
        {
            var from = ClampPoint(start.X + dx, start.Y + dy);
            SetAnchor(binding, from);
            var currentTarget = startTo ??
                                (binding.To is { } target
                                    ? KeymapCanvasCoordinates.ToNormalized(_profile, target)
                                    : null);
            if (currentTarget is { } to)
            {
                binding.To = KeymapCanvasCoordinates.ToProfile(
                    _profile,
                    ClampPoint(to.X + dx, to.Y + dy));
            }

            return;
        }

        var halfWidth = markerSize.Width / 2 / videoRect.Width;
        var halfHeight = markerSize.Height / 2 / videoRect.Height;
        SetAnchor(binding, new KeymapPoint(
            ClampWithHalf(start.X + dx, halfWidth),
            ClampWithHalf(start.Y + dy, halfHeight)));
    }

    /// <summary>Prompts (when dirty) and saves the profile. Returns false when the user cancels.</summary>
    public bool ConfirmClose()
    {
        if (!_dirty)
        {
            return true;
        }

        var answer = Ask(
            "当前键位工作副本尚未保存：\n“是”：覆盖原文件并退出；\n“否”：放弃修改并退出；\n“取消”：继续编辑。",
            "键位编辑",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    /// <summary>Saves (optionally with Save As), validates through the Keymap loader and raises Saved.</summary>
    public bool Save(bool saveAs = false)
    {
        if (!_opened)
        {
            return false;
        }

        var path = _path;
        if (saveAs || string.IsNullOrWhiteSpace(path))
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存 keymap 配置",
                Filter = "keymap JSON (*.json)|*.json",
                DefaultExt = ".json",
                AddExtension = true,
                FileName = string.IsNullOrWhiteSpace(_profile.Name) ? "keymap.json" : _profile.Name + ".json",
                InitialDirectory = Directory.Exists(_directory) ? _directory : AppPaths.KeymapsDirectory,
            };
            var owner = OwnerWindow;
            var choice = WithDialog(() => owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner));
            if (choice != true)
            {
                return false;
            }

            path = dialog.FileName;
        }

        _profile.Bindings = _bindings;
        if (string.IsNullOrWhiteSpace(_profile.Name))
        {
            _profile.Name = Path.GetFileNameWithoutExtension(path);
        }

        var saved = KeymapWriter.SaveFile(_profile, path);
        if (!saved.Success)
        {
            SetStatus("保存失败：配置未通过校验");
            ShowMessage(
                "配置未通过校验，未保存：\n" +
                string.Join('\n', saved.Issues.Take(10).Select(issue => issue.ToString())),
                "键位编辑",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        _path = saved.FilePath;
        _dirty = false;
        UpdateChrome();
        SetStatus("已覆盖原文件：" + Path.GetFileName(_path) + " · 工作副本已写回并应用");
        if (_path is not null)
        {
            try
            {
                Saved?.Invoke(_path);
            }
            catch (Exception ex)
            {
                SetStatus("已保存，但应用回调失败：" + ex.Message);
            }
        }
        Render();
        return true;
    }

    public void FocusEditor()
    {
        FocusEditorWindow();
        Focus();
    }

    /// <summary>
    /// Gives the editor host HWND the real (Win32) keyboard focus. The editor lives in a separate
    /// borderless window, so moving only WPF's logical focus is not enough: without this call the
    /// keystrokes can keep going to the mirror window and inspector inputs stay empty.
    /// </summary>
    private void FocusEditorWindow()
    {
        if (!IsVisible)
        {
            return;
        }

        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            WindowFocus.Set(source.Handle);
        }
    }

    /// <summary>
    /// True while a typing/selector control inside the editor owns the keyboard. Host key handlers
    /// must leave those keys alone so digits, letters, Delete and the caret keys reach the focused
    /// field; shortcuts (Ctrl+S / Ctrl+Shift+E) still work because this editor's own
    /// <see cref="OnPreviewKeyDown"/> handles them before its field check.
    /// </summary>
    public bool IsEditingTextField =>
        Keyboard.FocusedElement is TextBox or ComboBox or CheckBox;


    /// <summary>
    /// Property fields write straight into the selected binding; there is no separate Apply step.
    /// TextChanged is already guarded by <see cref="_updatingInspector"/> while the inspector reloads.
    /// </summary>
    private void HookInspectorEvents()
    {
        TextBox[] boxes =
        [
            NameBox, CommentBox,
            AtXBox, AtYBox, CursorAtXBox, CursorAtYBox, FromXBox, FromYBox, ToXBox, ToYBox,
            HoldDurationBox,
            RadiusXBox, RadiusYBox, JoystickRadiusBox, StrengthBox,
            BoxWBox, BoxHBox,
            DurationBox, IntervalBox, CountBox, DxBox, DyBox, PointerBox, SensitivityBox,
        ];
        foreach (var box in boxes)
        {
            box.TextChanged += OnInspectorTextChanged;
        }

        // KeyPicker keeps the free-form text box (multi-key triggers, VK:0x..) but also offers the
        // dropdown list; every pick/typing goes through the same TextChanged → SyncInspector path.
        KeyPicker[] pickers = [KeyBox, BoostKeyBox, DirectionUpBox, DirectionDownBox, DirectionLeftBox, DirectionRightBox];
        foreach (var picker in pickers)
        {
            picker.TextChanged += OnInspectorTextChanged;
        }

        KeyBox.PreviewTextInput += OnKeyBoxPreviewTextInput;
    }

    /// <summary>Updates the status line (used by the mirror window for apply feedback).</summary>
    public void Notify(string message) => SetStatus(message);

    // ---------------------------------------------------------------- rendering

    private void ScheduleRender()
    {
        if (!_opened)
        {
            return;
        }

        if (IsVisible && ActualWidth > 0 && ActualHeight > 0)
        {
            Render();
        }
        else
        {
            Dispatcher.BeginInvoke(new Action(Render), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void Render()
    {
        if (!_opened || EditCanvas is null)
        {
            return;
        }

        var videoRect = GetVideoRect();
        if (videoRect.IsEmpty || videoRect.Width <= 0 || videoRect.Height <= 0)
        {
            return;
        }

        EditCanvas.Children.Clear();
        _markers.Clear();

        DrawEditorGuides(videoRect);
        for (var i = 0; i < _bindings.Count; i++)
        {
            var binding = _bindings[i];
            var type = binding.Type?.ToLowerInvariant();
            var anchor = GetEditorAnchor(binding);
            if (anchor is null)
            {
                continue;
            }

            var center = ToDisplay(anchor.Value, videoRect);
            if (IsSwipeKind(type))
            {
                DrawSwipeMarker(binding, videoRect);
            }
            else if (IsRingKind(type))
            {
                DrawRingMarker(binding, type, center, videoRect);
            }
            else
            {
                DrawButtonMarker(binding, center, videoRect);
            }
        }

        DrawSelection(videoRect);
        DrawCursorMarker(videoRect);
        UpdateChrome();
    }

    /// <summary>
    /// Non-interactive canvas guides: a dashed safe frame and centre axes help place buttons
    /// without turning the live video into a technical grid. They sit behind every marker.
    /// </summary>
    private void DrawEditorGuides(Rect videoRect)
    {
        if (videoRect.Width < 80 || videoRect.Height < 80)
        {
            return;
        }

        var insetX = videoRect.Width * 0.05;
        var insetY = videoRect.Height * 0.05;
        var safe = new Rectangle
        {
            Width = Math.Max(10, videoRect.Width - insetX * 2),
            Height = Math.Max(10, videoRect.Height - insetY * 2),
            Stroke = GuideStroke,
            StrokeThickness = 1,
            StrokeDashArray = [3, 6],
            RadiusX = 3,
            RadiusY = 3,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(safe, videoRect.Left + insetX);
        Canvas.SetTop(safe, videoRect.Top + insetY);
        EditCanvas.Children.Add(safe);

        var centerX = videoRect.Left + videoRect.Width / 2;
        var centerY = videoRect.Top + videoRect.Height / 2;
        EditCanvas.Children.Add(new Line
        {
            X1 = centerX,
            Y1 = videoRect.Top,
            X2 = centerX,
            Y2 = videoRect.Bottom,
            Stroke = GuideAxis,
            StrokeThickness = 1,
            StrokeDashArray = [2, 8],
            IsHitTestVisible = false,
        });
        EditCanvas.Children.Add(new Line
        {
            X1 = videoRect.Left,
            Y1 = centerY,
            X2 = videoRect.Right,
            Y2 = centerY,
            Stroke = GuideAxis,
            StrokeThickness = 1,
            StrokeDashArray = [2, 8],
            IsHitTestVisible = false,
        });
    }

    private void DrawButtonMarker(KeymapBinding binding, Point center, Rect videoRect)
    {
        var box = GetBoxNormalized(binding, videoRect);
        // The visible marker is a circle, so its bounds are a square. `box` still stores the
        // normalized width/height (they differ on non-square video), but only the shorter side
        // defines the diameter; the selection box, hit area and handles all use that square.
        var diameter = Math.Clamp(
            Math.Min(box.Width * videoRect.Width, box.Height * videoRect.Height),
            MinButtonDiameter,
            MaxButtonDiameter);
        var bounds = new Rect(center.X - diameter / 2, center.Y - diameter / 2, diameter, diameter);
        var caption = KeymapKeyCaption.ForBinding(binding);
        var hidden = binding.Hidden == true;
        var tooltip = $"{BindingTitle(binding)}\n{BindingDetail(binding)}\n键位：{caption} · 拖动移动；拖动四角缩放" +
                      (hidden ? "\n该按钮已从投屏叠加层隐藏，编辑器内仅作占位显示" : string.Empty);

        var hit = new Rectangle
        {
            Width = diameter,
            Height = diameter,
            Fill = Brushes.Transparent,
            Tag = binding,
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
        };
        hit.MouseLeftButtonDown += OnMarkerMouseDown;
        Canvas.SetLeft(hit, bounds.Left);
        Canvas.SetTop(hit, bounds.Top);
        EditCanvas.Children.Add(hit);

        var cap = CreateKeyCap(caption, ButtonColor, diameter, tooltip);
        cap.Tag = binding;
        cap.Opacity = hidden ? HiddenMarkerOpacity : 1.0;
        cap.MouseLeftButtonDown += OnMarkerMouseDown;
        Canvas.SetLeft(cap, center.X - diameter / 2);
        Canvas.SetTop(cap, center.Y - diameter / 2);
        EditCanvas.Children.Add(cap);
        _markers.Add(new Marker(binding, bounds, MarkerMode.Button, Resizable: true)
        {
            CornerHandlesOnly = true,
        });
    }

    private void DrawRingMarker(KeymapBinding binding, string? type, Point center, Rect videoRect)
    {
        var fps = type == "fps";
        var lookPad = type == "lookpad";
        double rx;
        double ry;
        if (IsJoystick(type))
        {
            // A joystick is always circular: one radius, normalized to the shorter video side.
            rx = ry = Math.Max(14, GetJoystickRadiusNormalized(binding) * Math.Min(videoRect.Width, videoRect.Height));
        }
        else
        {
            // lookPad and FPS share the X/Y radius form; an FPS button uses it as the camera clamp
            // range around `at` (the button position). The runtime keeps the ellipse inside the
            // frame (and shrinks it symmetrically when it would stick out), so draw that boundary.
            var radius = GetRadiusNormalized(
                binding,
                fps ? new KeymapPoint(0.20, 0.26) : new KeymapPoint(0.10, 0.10));
            rx = Math.Max(14, Math.Min(radius.X, 0.45) * videoRect.Width);
            ry = Math.Max(14, Math.Min(radius.Y, 0.45) * videoRect.Height);

            var roomX = Math.Min(center.X - videoRect.Left, videoRect.Right - center.X);
            var roomY = Math.Min(center.Y - videoRect.Top, videoRect.Bottom - center.Y);
            rx = Math.Min(rx, Math.Max(4, roomX));
            ry = Math.Min(ry, Math.Max(4, roomY));
        }

        var bounds = new Rect(center.X - rx, center.Y - ry, rx * 2, ry * 2);
        var color = fps || lookPad ? LookColor : JoystickColor;
        var caption = KeymapKeyCaption.ForBinding(binding);
        var hidden = binding.Hidden == true;
        var tooltip = fps
            ? $"{BindingTitle(binding)}\n{BindingDetail(binding)}\n键位：{caption} · " +
              "拖动键帽移动 at（相机中心/按钮位置）；选中后拖动手柄缩放视角范围 radius"
            : $"{BindingTitle(binding)}\n{BindingDetail(binding)}\n键位：{caption} · 拖动移动；选中后拖动手柄缩放半径";

        // An FPS camera range is only a clamp boundary, so it is dashed like the old look circle.
        AddEllipse(center, rx, ry, color, dashed: fps, opacity: hidden ? HiddenMarkerOpacity : 0.95);

        // A joystick's circle is its actual touch area, so clicking anywhere inside selects it.
        // A lookPad's circle is only the camera Clamp range; its body is the small-eye cap at
        // `at`, so the ring must stay click-through (otherwise the whole range would be a hit box).
        // The FPS range is click-through for the same reason: only the key cap is the button.
        if (!lookPad && !fps)
        {
            var hit = new Rectangle
            {
                Width = bounds.Width,
                Height = bounds.Height,
                Fill = Brushes.Transparent,
                Tag = binding,
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
            };
            hit.MouseLeftButtonDown += OnMarkerMouseDown;
            Canvas.SetLeft(hit, bounds.Left);
            Canvas.SetTop(hit, bounds.Top);
            EditCanvas.Children.Add(hit);
        }

        var cap = CreateKeyCap(caption, color, 42, tooltip, circular: true);
        cap.Tag = binding;
        cap.Opacity = hidden ? HiddenMarkerOpacity : 1.0;
        cap.MouseLeftButtonDown += OnMarkerMouseDown;
        Canvas.SetLeft(cap, center.X - 21);
        Canvas.SetTop(cap, center.Y - 21);
        EditCanvas.Children.Add(cap);
        _markers.Add(new Marker(binding, bounds, MarkerMode.Ring, Resizable: true)
        {
            // A joystick is a circle too: its square bounds only need the four corner handles.
            CornerHandlesOnly = IsJoystick(type),
        });
    }

    private void DrawSwipeMarker(KeymapBinding binding, Rect videoRect)
    {
        var from = GetAnchorNormalized(binding);
        if (from is null)
        {
            return;
        }

        var fromPoint = ToDisplay(from.Value, videoRect);
        KeymapPoint? toNormalized = binding.To is null
            ? null
            : KeymapCanvasCoordinates.ToNormalized(_profile, binding.To);
        var toPoint = toNormalized is null ? fromPoint : ToDisplay(toNormalized.Value, videoRect);
        var bounds = new Rect(
            Math.Min(fromPoint.X, toPoint.X),
            Math.Min(fromPoint.Y, toPoint.Y),
            Math.Max(12, Math.Abs(fromPoint.X - toPoint.X)),
            Math.Max(12, Math.Abs(fromPoint.Y - toPoint.Y)));
        var caption = KeymapKeyCaption.ForBinding(binding);
        var hidden = binding.Hidden == true;
        var tooltip =
            $"{BindingTitle(binding)}\n{BindingDetail(binding)}\n键位：{caption} · " +
            "拖动线条移动整条滑动；选中后拖动白色起点/终点手柄修改目标位置";

        AddPath(fromPoint, toPoint, SwipeColor, hidden ? HiddenMarkerOpacity : 1.0);

        // A transparent, thick line makes the whole swipe path clickable (the visible dashed
        // line is non-hit-testable so it never blocks the start cap). This is the easiest way to
        // select a swipe whose endpoints are close together.
        var hitLine = new Line
        {
            X1 = fromPoint.X,
            Y1 = fromPoint.Y,
            X2 = toPoint.X,
            Y2 = toPoint.Y,
            Stroke = Brushes.Transparent,
            StrokeThickness = 20,
            Tag = binding,
            Cursor = Cursors.SizeAll,
            ToolTip = tooltip,
        };
        hitLine.MouseLeftButtonDown += OnMarkerMouseDown;
        EditCanvas.Children.Add(hitLine);

        if (toNormalized is not null)
        {
            AddSwipeArrow(fromPoint, toPoint, SwipeColor, hidden ? HiddenMarkerOpacity : 1.0);
            var target = CreateSwipeTarget(tooltip);
            target.Tag = binding;
            target.Opacity = hidden ? HiddenMarkerOpacity : 1.0;
            target.MouseLeftButtonDown += OnMarkerMouseDown;
            Canvas.SetLeft(target, toPoint.X - 15);
            Canvas.SetTop(target, toPoint.Y - 15);
            EditCanvas.Children.Add(target);
        }

        var cap = CreateKeyCap(caption, SwipeColor, 40, tooltip);
        cap.Tag = binding;
        cap.Opacity = hidden ? HiddenMarkerOpacity : 1.0;
        cap.MouseLeftButtonDown += OnMarkerMouseDown;
        Canvas.SetLeft(cap, fromPoint.X - 20);
        Canvas.SetTop(cap, fromPoint.Y - 20);
        EditCanvas.Children.Add(cap);
        _markers.Add(new Marker(binding, bounds, MarkerMode.Swipe, Resizable: false)
        {
            Start = fromPoint,
            End = toPoint,
            HasEnd = toNormalized is not null,
        });
    }

    /// <summary>A small direction arrow drawn along the swipe so the target is unambiguous.</summary>
    private void AddSwipeArrow(Point from, Point to, Brush brush, double opacity = 1)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 24)
        {
            return;
        }

        var ux = dx / length;
        var uy = dy / length;
        var tip = new Point(from.X + dx * 0.5, from.Y + dy * 0.5);
        const double size = 7;
        var baseX = tip.X - ux * size;
        var baseY = tip.Y - uy * size;
        var px = -uy * size * 0.6;
        var py = ux * size * 0.6;
        var arrow = new Polygon
        {
            Fill = brush,
            IsHitTestVisible = false,
            Opacity = opacity,
            Points =
            [
                tip,
                new Point(baseX + px, baseY + py),
                new Point(baseX - px, baseY - py),
            ],
        };
        EditCanvas.Children.Add(arrow);
    }

    /// <summary>The visual "终点" target of a swipe; clicking it selects the button.</summary>
    private Grid CreateSwipeTarget(string tooltip)
    {
        var target = new Grid
        {
            Width = 30,
            Height = 30,
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
        };
        target.Children.Add(new Ellipse
        {
            Stroke = SwipeColor,
            StrokeThickness = 2,
            Fill = ChipFill,
        });
        target.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = SwipeColor,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return target;
    }

    private void DrawSelection(Rect videoRect)
    {
        if (_selected is null)
        {
            return;
        }

        var marker = _markers.FirstOrDefault(item => ReferenceEquals(item.Binding, _selected));
        if (marker is null)
        {
            return;
        }

        var outline = new Rectangle
        {
            Width = Math.Max(12, marker.Bounds.Width) + 10,
            Height = Math.Max(12, marker.Bounds.Height) + 10,
            Stroke = SelectedStroke,
            StrokeThickness = 1.5,
            RadiusX = 5,
            RadiusY = 5,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(outline, marker.Bounds.Left - 5);
        Canvas.SetTop(outline, marker.Bounds.Top - 5);
        EditCanvas.Children.Add(outline);
        AddSelectionBadge(_selected, marker, videoRect);

        if (marker.Mode == MarkerMode.Swipe)
        {
            AddEndpointHandle(marker, marker.Start, ResizeHandleKind.EndpointStart);
            if (marker.HasEnd)
            {
                AddEndpointHandle(marker, marker.End, ResizeHandleKind.EndpointEnd);
            }

            return;
        }

        var left = marker.Bounds.Left;
        var right = marker.Bounds.Right;
        var top = marker.Bounds.Top;
        var bottom = marker.Bounds.Bottom;
        var middleX = (left + right) / 2;
        var middleY = (top + bottom) / 2;

        if (marker.CornerHandlesOnly)
        {
            // Circle/square markers resize symmetrically around their centre, so only the four
            // corners are meaningful (edge handles would imply independent width/height).
            AddResizeHandle(marker, new Point(left, top), ResizeHandleKind.NorthWest);
            AddResizeHandle(marker, new Point(right, top), ResizeHandleKind.NorthEast);
            AddResizeHandle(marker, new Point(right, bottom), ResizeHandleKind.SouthEast);
            AddResizeHandle(marker, new Point(left, bottom), ResizeHandleKind.SouthWest);
            return;
        }

        AddResizeHandle(marker, new Point(left, top), ResizeHandleKind.NorthWest);
        AddResizeHandle(marker, new Point(middleX, top), ResizeHandleKind.North);
        AddResizeHandle(marker, new Point(right, top), ResizeHandleKind.NorthEast);
        AddResizeHandle(marker, new Point(right, middleY), ResizeHandleKind.East);
        AddResizeHandle(marker, new Point(right, bottom), ResizeHandleKind.SouthEast);
        AddResizeHandle(marker, new Point(middleX, bottom), ResizeHandleKind.South);
        AddResizeHandle(marker, new Point(left, bottom), ResizeHandleKind.SouthWest);
        AddResizeHandle(marker, new Point(left, middleY), ResizeHandleKind.West);
    }

    /// <summary>Pins the selected object's name/caption just above (or below) its marker.</summary>
    private void AddSelectionBadge(KeymapBinding binding, Marker marker, Rect videoRect)
    {
        var caption = KeymapKeyCaption.ForBinding(binding);
        var text = string.IsNullOrWhiteSpace(caption) || caption == "?"
            ? BindingTitle(binding)
            : $"{BindingTitle(binding)}  ·  {caption}";
        var badge = new Border
        {
            Background = ChipFill,
            BorderBrush = SelectedStroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Cascadia Mono, Microsoft YaHei UI, Segoe UI"),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = ChipText,
            },
        };
        badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = badge.DesiredSize.Width;
        var height = badge.DesiredSize.Height;
        var left = Math.Clamp(
            marker.Bounds.Left,
            videoRect.Left + 4,
            Math.Max(videoRect.Left + 4, videoRect.Right - width - 4));
        var top = marker.Bounds.Top - height - 8;
        if (top < videoRect.Top + 4)
        {
            top = marker.Bounds.Bottom + 8;
        }

        top = Math.Clamp(
            top,
            videoRect.Top + 4,
            Math.Max(videoRect.Top + 4, videoRect.Bottom - height - 4));
        Canvas.SetLeft(badge, left);
        Canvas.SetTop(badge, top);
        EditCanvas.Children.Add(badge);
    }

    /// <summary>
    /// Shows the selected tapToggle/FPS <c>cursorAt</c> on the canvas: a small orange marker and,
    /// when it differs from the button's touch point, a dashed connector. This is the host cursor
    /// position used after leaving FPS mode; it only exists while editing.
    /// </summary>
    private void DrawCursorMarker(Rect videoRect)
    {
        if (_selected is not { } binding)
        {
            return;
        }

        var type = NormalizeEditorType(binding.Type);
        if (type is not ("toggletap" or "fps"))
        {
            return;
        }

        var configured = binding.CursorAt is not null;
        var normalized = GetEffectiveCursorAt(binding);
        if (normalized is null)
        {
            return;
        }

        var point = ToDisplay(normalized.Value, videoRect);
        var anchor = GetAnchorNormalized(binding);
        if (anchor is not null)
        {
            var from = ToDisplay(anchor.Value, videoRect);
            if (Math.Abs(from.X - point.X) > 1 || Math.Abs(from.Y - point.Y) > 1)
            {
                AddPath(from, point, CursorColor);
            }
        }

        var halo = new Ellipse
        {
            Width = 26,
            Height = 26,
            Stroke = HaloStroke,
            StrokeThickness = 4,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(halo, point.X - 13);
        Canvas.SetTop(halo, point.Y - 13);
        EditCanvas.Children.Add(halo);

        var ring = new Ellipse
        {
            Width = 26,
            Height = 26,
            Stroke = CursorColor,
            StrokeThickness = 2,
            StrokeDashArray = [3, 2],
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(ring, point.X - 13);
        Canvas.SetTop(ring, point.Y - 13);
        EditCanvas.Children.Add(ring);
        AddDot(point, CursorColor);

        var source = configured ? "cursorAt" : "at（未配置 cursorAt）";
        var cap = CreateKeyCap(
            "鼠标",
            CursorColor,
            34,
            $"鼠标出现位置（{source}）\n{Format(normalized.Value.X)}, {Format(normalized.Value.Y)}\n拖动可修改位置");
        cap.IsHitTestVisible = true;
        cap.Cursor = Cursors.SizeAll;
        cap.Tag = binding;
        cap.MouseLeftButtonDown += OnCursorMarkerMouseDown;
        // An FPS cap sits on the same point as the camera centre, so push the mouse chip further
        // down to keep the key cap draggable.
        Canvas.SetLeft(cap, point.X - 17);
        Canvas.SetTop(cap, point.Y + (type == "fps" ? 28 : 15));
        EditCanvas.Children.Add(cap);
    }

    /// <summary>
    /// Effective cursorAt in normalized canvas coordinates. tapToggle falls back to <c>at</c>
    /// (matching the compiler/runtime); fps has no fallback.
    /// </summary>
    private KeymapPoint? GetEffectiveCursorAt(KeymapBinding binding)
    {
        var normalized = KeymapCanvasCoordinates.ToNormalized(_profile, binding.CursorAt);
        if (normalized is null && NormalizeEditorType(binding.Type) == "toggletap")
        {
            normalized = KeymapCanvasCoordinates.ToNormalized(_profile, binding.At);
        }

        return normalized;
    }

    /// <summary>Starts dragging the orange cursorAt bubble; the button's touch anchor is untouched.</summary>
    private void OnCursorMarkerMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: KeymapBinding binding })
        {
            return;
        }

        Select(binding);
        var type = NormalizeEditorType(binding.Type);
        if (type is not ("toggletap" or "fps"))
        {
            return;
        }

        _dragMode = DragMode.Cursor;
        _dragBinding = binding;
        _dragStart = e.GetPosition(EditCanvas);
        _dragStartVideoRect = GetVideoRect();
        _dragStartAnchor = GetAnchorNormalized(binding);
        _dragStartTo = null;
        _dragStartCursor = GetEffectiveCursorAt(binding);
        _dragMoved = false;
        EditCanvas.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>Moves the cursorAt anchor by the normalized drag delta.</summary>
    private void MoveCursorMarker(double dx, double dy)
    {
        if (_dragBinding is null || _dragStartCursor is not { } start)
        {
            return;
        }

        var point = new KeymapPoint(
            Math.Clamp(start.X + dx, 0, 1),
            Math.Clamp(start.Y + dy, 0, 1));
        _dragBinding.CursorAt = KeymapCanvasCoordinates.ToProfile(_profile, point);
    }

    private void AddResizeHandle(Marker marker, Point center, ResizeHandleKind kind)
    {
        var handle = new Rectangle
        {
            Width = 10,
            Height = 10,
            Fill = HandleFill,
            Stroke = HandleStroke,
            StrokeThickness = 1.5,
            RadiusX = 1.5,
            RadiusY = 1.5,
            Cursor = kind switch
            {
                ResizeHandleKind.NorthWest or ResizeHandleKind.SouthEast => Cursors.SizeNWSE,
                ResizeHandleKind.NorthEast or ResizeHandleKind.SouthWest => Cursors.SizeNESW,
                ResizeHandleKind.North or ResizeHandleKind.South => Cursors.SizeNS,
                _ => Cursors.SizeWE,
            },
            Tag = new EditHandle(marker.Binding, kind),
        };
        handle.MouseLeftButtonDown += OnHandleMouseDown;
        Canvas.SetLeft(handle, center.X - 5);
        Canvas.SetTop(handle, center.Y - 5);
        EditCanvas.Children.Add(handle);
    }

    private void AddEndpointHandle(Marker marker, Point center, ResizeHandleKind kind)
    {
        var handle = new Ellipse
        {
            Width = 20,
            Height = 20,
            Fill = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF)),
            Stroke = HandleFill,
            StrokeThickness = 2.5,
            Cursor = Cursors.SizeAll,
            ToolTip = kind == ResizeHandleKind.EndpointStart
                ? "滑动起点：拖动修改起点位置"
                : "滑动终点：拖动修改目标位置",
            Tag = new EditHandle(marker.Binding, kind),
        };
        handle.MouseLeftButtonDown += OnHandleMouseDown;
        Canvas.SetLeft(handle, center.X - 10);
        Canvas.SetTop(handle, center.Y - 10);
        EditCanvas.Children.Add(handle);
    }

    /// <summary>
    /// One mapping point rendered as a keycap containing its trigger key (C, M1, M2,
    /// WASD, …). Regular buttons use a squircle; joystick/look caps stay circular to communicate
    /// their different interaction model. Text is scaled with a Viewbox so long captions fit.
    /// </summary>
    private Grid CreateKeyCap(string caption, Brush border, double diameter, string? tooltip, bool circular = false)
    {
        var cap = new Grid
        {
            Width = diameter,
            Height = diameter,
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 8,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.85,
            },
        };

        if (circular)
        {
            cap.Children.Add(new Ellipse
            {
                Fill = ChipFill,
                Stroke = border,
                StrokeThickness = 2,
            });
            cap.Children.Add(new Ellipse
            {
                Margin = new Thickness(3),
                Stroke = new SolidColorBrush(Color.FromArgb(0x30, 0xF4, 0xF8, 0xFC)),
                StrokeThickness = 1,
            });
        }
        else
        {
            var corner = Math.Max(7, diameter * 0.22);
            cap.Children.Add(new Border
            {
                Background = ChipFill,
                BorderBrush = border,
                BorderThickness = new Thickness(1.8),
                CornerRadius = new CornerRadius(corner),
            });
            cap.Children.Add(new Border
            {
                Margin = new Thickness(3),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xF4, 0xF8, 0xFC)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(Math.Max(4, corner - 3)),
            });
        }

        cap.Children.Add(new Viewbox
        {
            Margin = new Thickness(diameter * 0.2),
            Stretch = Stretch.Uniform,
            Child = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(caption) ? "?" : caption,
                FontFamily = new FontFamily("Cascadia Mono, Microsoft YaHei UI, Segoe UI"),
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = ChipText,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
        });
        return cap;
    }

    private void AddEllipse(Point center, double rx, double ry, Brush brush, bool dashed, double opacity = 1)
    {
        var halo = new Ellipse
        {
            Width = Math.Max(2, rx * 2),
            Height = Math.Max(2, ry * 2),
            Stroke = HaloStroke,
            StrokeThickness = dashed ? 4 : 5,
            IsHitTestVisible = false,
            Opacity = opacity,
        };
        Canvas.SetLeft(halo, center.X - rx);
        Canvas.SetTop(halo, center.Y - ry);
        EditCanvas.Children.Add(halo);

        var ellipse = new Ellipse
        {
            Width = Math.Max(2, rx * 2),
            Height = Math.Max(2, ry * 2),
            Stroke = brush,
            StrokeThickness = dashed ? 1.7 : 2,
            StrokeDashArray = dashed ? [5, 4] : null,
            IsHitTestVisible = false,
            Opacity = opacity,
        };
        Canvas.SetLeft(ellipse, center.X - rx);
        Canvas.SetTop(ellipse, center.Y - ry);
        EditCanvas.Children.Add(ellipse);
    }

    private void AddDot(Point center, Brush brush)
    {
        var halo = new Ellipse
        {
            Width = 15,
            Height = 15,
            Fill = HaloStroke,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(halo, center.X - 7.5);
        Canvas.SetTop(halo, center.Y - 7.5);
        EditCanvas.Children.Add(halo);

        var dot = new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = brush,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(dot, center.X - 4.5);
        Canvas.SetTop(dot, center.Y - 4.5);
        EditCanvas.Children.Add(dot);
    }

    private void AddPath(Point from, Point to, Brush brush, double opacity = 1)
    {
        EditCanvas.Children.Add(new Line
        {
            X1 = from.X,
            Y1 = from.Y,
            X2 = to.X,
            Y2 = to.Y,
            Stroke = HaloStroke,
            StrokeThickness = 5,
            Opacity = opacity,
            IsHitTestVisible = false,
        });
        EditCanvas.Children.Add(new Line
        {
            X1 = from.X,
            Y1 = from.Y,
            X2 = to.X,
            Y2 = to.Y,
            Stroke = brush,
            StrokeThickness = 2,
            StrokeDashArray = [4, 3],
            Opacity = opacity,
            IsHitTestVisible = false,
        });
    }

    // ---------------------------------------------------------------- interaction

    private void OnMarkerMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: KeymapBinding binding })
        {
            return;
        }

        Select(binding);
        if (e.ClickCount >= 2)
        {
            FocusEditorWindow();
            ShowInspector();
            FocusNameBox();
            e.Handled = true;
            return;
        }

        var marker = _markers.FirstOrDefault(item => ReferenceEquals(item.Binding, binding));
        if (marker is null)
        {
            return;
        }

        _dragMode = DragMode.Move;
        _dragBinding = binding;
        _dragStart = e.GetPosition(EditCanvas);
        _dragStartBounds = marker.Bounds;
        _dragStartVideoRect = GetVideoRect();
        _dragStartAnchor = GetAnchorNormalized(binding);
        _dragStartTo = binding.To is null
            ? null
            : KeymapCanvasCoordinates.ToNormalized(_profile, binding.To);
        _dragMoved = false;
        EditCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void OnHandleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: EditHandle handle })
        {
            return;
        }

        Select(handle.Binding);
        var marker = _markers.FirstOrDefault(item => ReferenceEquals(item.Binding, handle.Binding));
        if (marker is null)
        {
            return;
        }

        _dragMode = handle.Kind is ResizeHandleKind.EndpointStart or ResizeHandleKind.EndpointEnd
            ? DragMode.Endpoint
            : DragMode.Resize;
        _resizeHandle = handle.Kind;
        _dragBinding = handle.Binding;
        _dragStart = e.GetPosition(EditCanvas);
        _dragStartBounds = marker.Bounds;
        _dragStartVideoRect = GetVideoRect();
        _dragStartAnchor = GetAnchorNormalized(handle.Binding);
        _dragStartTo = handle.Binding.To is null
            ? null
            : KeymapCanvasCoordinates.ToNormalized(_profile, handle.Binding.To);
        _dragMoved = false;
        EditCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode != DragMode.None)
        {
            return;
        }

        if (e.ClickCount >= 2)
        {
            var videoRect = GetVideoRect();
            if (!videoRect.IsEmpty)
            {
                var point = e.GetPosition(EditCanvas);
                AddBindingAt(new KeymapPoint(
                    Math.Clamp((point.X - videoRect.Left) / videoRect.Width, 0, 1),
                    Math.Clamp((point.Y - videoRect.Top) / videoRect.Height, 0, 1)));
            }

            e.Handled = true;
            return;
        }

        Select(null);
        Focus();
        e.Handled = true;
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragMode == DragMode.None || _dragBinding is null)
        {
            return;
        }

        var position = e.GetPosition(EditCanvas);
        var videoRect = _dragStartVideoRect;
        if (videoRect.IsEmpty || videoRect.Width <= 0 || videoRect.Height <= 0)
        {
            return;
        }

        var dx = (position.X - _dragStart.X) / videoRect.Width;
        var dy = (position.Y - _dragStart.Y) / videoRect.Height;
        if (Math.Abs(position.X - _dragStart.X) > 0.5 || Math.Abs(position.Y - _dragStart.Y) > 0.5)
        {
            _dragMoved = true;
            _dirty = true;
        }

        switch (_dragMode)
        {
            case DragMode.Move:
                MoveDragBinding(dx, dy, videoRect);
                break;
            case DragMode.Resize:
                ResizeDragBinding(position, videoRect);
                break;
            case DragMode.Endpoint:
                MoveEndpoint(position, videoRect);
                break;
            case DragMode.Cursor when _dragMoved:
                MoveCursorMarker(dx, dy);
                break;
        }

        Render();
        var status = _dragMode switch
        {
            DragMode.Move => "移动：" + FormatPosition(_dragBinding),
            DragMode.Resize => "缩放：" + FormatPosition(_dragBinding),
            DragMode.Endpoint => "端点：" + FormatPosition(_dragBinding),
            DragMode.Cursor => "鼠标出现：" + FormatCursorAt(_dragBinding),
            _ => string.Empty,
        };
        if (status.Length > 0)
        {
            SetStatus(status);
        }

        e.Handled = true;
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            return;
        }

        var moved = _dragMoved;
        var mode = _dragMode;
        _dragMode = DragMode.None;
        _dragBinding = null;
        _dragMoved = false;
        if (EditCanvas.IsMouseCaptured)
        {
            EditCanvas.ReleaseMouseCapture();
        }

        if (moved)
        {
            RefreshInspectorCoordinates();
            MarkDirty();
            SetStatus(mode == DragMode.Cursor
                ? "鼠标出现位置：" + FormatCursorAt(_selected)
                : "已修改：" + FormatPosition(_selected));
        }

        Render();
        e.Handled = true;
    }

    private void OnCanvasLostCapture(object sender, MouseEventArgs e)
    {
        var moved = _dragMoved;
        _dragMode = DragMode.None;
        _dragBinding = null;
        _dragMoved = false;
        if (moved)
        {
            MarkDirty();
            Render();
        }
    }

    private void MoveDragBinding(double dx, double dy, Rect videoRect)
    {
        if (_dragBinding is null || _dragStartAnchor is null)
        {
            return;
        }

        MoveBindingBy(
            _dragBinding,
            _dragStartAnchor.Value,
            dx,
            dy,
            videoRect,
            _dragStartBounds.Size,
            _dragStartTo);
    }

    private void ResizeDragBinding(Point position, Rect videoRect)
    {
        if (_dragBinding is null)
        {
            return;
        }

        var type = _dragBinding.Type?.ToLowerInvariant();
        if (IsJoystick(type))
        {
            // Resize the circle symmetrically around its centre. The active joystick has one radius,
            // so whatever handle is dragged maps to the distance from the centre.
            var shorterSide = Math.Max(1, Math.Min(videoRect.Width, videoRect.Height));
            var centerX = _dragStartBounds.Left + _dragStartBounds.Width / 2;
            var centerY = _dragStartBounds.Top + _dragStartBounds.Height / 2;
            var radiusPx = Math.Max(
                Math.Abs(position.X - centerX),
                Math.Abs(position.Y - centerY));
            radiusPx = Math.Clamp(radiusPx, 8, Math.Max(8, shorterSide * 0.45));
            var normalized = Math.Clamp(radiusPx / shorterSide, 0.01, 0.45);
            _dragBinding.Radius = KeymapCanvasCoordinates.ToProfileRadius(_profile, normalized);
            return;
        }

        if (type is "lookpad" or "fps")
        {
            // The lookPad anchor / FPS camera centre is also the button position; resizing the
            // range must not move the touch-down point (the old ellipse code moved `at` to the new
            // box centre). Grow symmetrically around the anchor instead.
            ResizeRingAroundAnchor(position, videoRect);
            return;
        }

        if (!IsRingKind(type))
        {
            // A normal button is drawn as a circle, so its box is a square around the (immutable)
            // anchor. Only the four corner handles are exposed; dragging any corner scales the
            // square symmetrically, and `at` never changes during resize.
            var centerX = _dragStartBounds.Left + _dragStartBounds.Width / 2;
            var centerY = _dragStartBounds.Top + _dragStartBounds.Height / 2;
            var half = Math.Max(Math.Abs(position.X - centerX), Math.Abs(position.Y - centerY));
            var maxHalf = Math.Min(MaxButtonDiameter / 2, Math.Min(
                Math.Min(centerX - videoRect.Left, videoRect.Right - centerX),
                Math.Min(centerY - videoRect.Top, videoRect.Bottom - centerY)));
            var minHalf = MinButtonDiameter / 2;
            half = Math.Clamp(half, minHalf, Math.Max(minHalf, maxHalf));
            var side = half * 2;
            var box = new KeymapPoint(side / videoRect.Width, side / videoRect.Height);
            _dragBinding.Box = KeymapCanvasCoordinates.ToProfile(_profile, box);
            return;
        }

        var deltaX = position.X - _dragStart.X;
        var deltaY = position.Y - _dragStart.Y;
        var left = _dragStartBounds.Left;
        var top = _dragStartBounds.Top;
        var right = _dragStartBounds.Right;
        var bottom = _dragStartBounds.Bottom;

        if (_resizeHandle is ResizeHandleKind.NorthWest or ResizeHandleKind.West or ResizeHandleKind.SouthWest)
        {
            left += deltaX;
        }

        if (_resizeHandle is ResizeHandleKind.NorthEast or ResizeHandleKind.East or ResizeHandleKind.SouthEast)
        {
            right += deltaX;
        }

        if (_resizeHandle is ResizeHandleKind.NorthWest or ResizeHandleKind.North or ResizeHandleKind.NorthEast)
        {
            top += deltaY;
        }

        if (_resizeHandle is ResizeHandleKind.SouthWest or ResizeHandleKind.South or ResizeHandleKind.SouthEast)
        {
            bottom += deltaY;
        }

        var ring = IsRingKind(type);
        var minWidth = ring ? 32.0 : 48.0;
        var minHeight = ring ? 32.0 : 28.0;
        left = Math.Clamp(left, videoRect.Left, videoRect.Right - minWidth);
        right = Math.Clamp(right, left + minWidth, videoRect.Right);
        top = Math.Clamp(top, videoRect.Top, videoRect.Bottom - minHeight);
        bottom = Math.Clamp(bottom, top + minHeight, videoRect.Bottom);

        var width = Math.Max(minWidth, right - left);
        var height = Math.Max(minHeight, bottom - top);
        var center = new KeymapPoint(
            (left + right) / 2 / videoRect.Width,
            (top + bottom) / 2 / videoRect.Height);
        center = center.Clamp();

        if (ring)
        {
            var radius = new KeymapPoint(
                Math.Clamp(width / 2 / videoRect.Width, 0.01, 0.45),
                Math.Clamp(height / 2 / videoRect.Height, 0.01, 0.45));
            _dragBinding.Radius = KeymapCanvasCoordinates.ToProfile(_profile, radius);
            SetAnchor(_dragBinding, center);
        }
        else
        {
            var box = new KeymapPoint(
                Math.Clamp(width / videoRect.Width, 0.01, 0.95),
                Math.Clamp(height / videoRect.Height, 0.01, 0.95));
            _dragBinding.Box = KeymapCanvasCoordinates.ToProfile(_profile, box);
            SetAnchor(_dragBinding, center);
        }
    }

    /// <summary>Resizes a lookPad/FPS range symmetrically around its anchor (the button position).</summary>
    private void ResizeRingAroundAnchor(Point position, Rect videoRect)
    {
        if (_dragBinding is null || _dragStartAnchor is not { } anchor)
        {
            return;
        }

        var anchorPoint = ToDisplay(anchor, videoRect);
        var rx = Math.Max(8, _dragStartBounds.Width / 2);
        var ry = Math.Max(8, _dragStartBounds.Height / 2);
        switch (_resizeHandle)
        {
            case ResizeHandleKind.NorthWest:
                rx = anchorPoint.X - position.X;
                ry = anchorPoint.Y - position.Y;
                break;
            case ResizeHandleKind.North:
                ry = anchorPoint.Y - position.Y;
                break;
            case ResizeHandleKind.NorthEast:
                rx = position.X - anchorPoint.X;
                ry = anchorPoint.Y - position.Y;
                break;
            case ResizeHandleKind.West:
                rx = anchorPoint.X - position.X;
                break;
            case ResizeHandleKind.East:
                rx = position.X - anchorPoint.X;
                break;
            case ResizeHandleKind.SouthWest:
                rx = anchorPoint.X - position.X;
                ry = position.Y - anchorPoint.Y;
                break;
            case ResizeHandleKind.South:
                ry = position.Y - anchorPoint.Y;
                break;
            case ResizeHandleKind.SouthEast:
                rx = position.X - anchorPoint.X;
                ry = position.Y - anchorPoint.Y;
                break;
            default:
                return;
        }

        // Keep the configured ellipse inside the video area and within the compiler's 0.45 limit.
        var roomX = Math.Max(8, Math.Min(anchorPoint.X - videoRect.Left, videoRect.Right - anchorPoint.X));
        var roomY = Math.Max(8, Math.Min(anchorPoint.Y - videoRect.Top, videoRect.Bottom - anchorPoint.Y));
        var maxRx = Math.Max(8, Math.Min(roomX, videoRect.Width * 0.45));
        var maxRy = Math.Max(8, Math.Min(roomY, videoRect.Height * 0.45));
        rx = Math.Clamp(rx, 8, maxRx);
        ry = Math.Clamp(ry, 8, maxRy);

        // Radius is stored as a fraction of the video width/height; `at` stays untouched.
        _dragBinding.Radius = KeymapCanvasCoordinates.ToProfile(
            _profile,
            new KeymapPoint(
                Math.Clamp(rx / videoRect.Width, 0.005, 0.45),
                Math.Clamp(ry / videoRect.Height, 0.005, 0.45)));
    }

    private void MoveEndpoint(Point position, Rect videoRect)
    {
        if (_dragBinding is null)
        {
            return;
        }

        var type = _dragBinding.Type?.ToLowerInvariant();
        if (!IsSwipeKind(type))
        {
            return;
        }

        var point = new KeymapPoint(
            Math.Clamp((position.X - videoRect.Left) / videoRect.Width, 0, 1),
            Math.Clamp((position.Y - videoRect.Top) / videoRect.Height, 0, 1));
        if (_resizeHandle == ResizeHandleKind.EndpointStart)
        {
            _dragBinding.From = KeymapCanvasCoordinates.ToProfile(_profile, point);
        }
        else
        {
            _dragBinding.To = KeymapCanvasCoordinates.ToProfile(_profile, point);
        }
    }

    private void AddBindingAt(KeymapPoint point, string type = "tap")
    {
        // A new button starts without a trigger and immediately records one: no default key is
        // invented anymore. Esc during this first recording removes the button again. The type is
        // chosen from the right-click “添加按钮 / 动作” submenu (default: tap).
        _dirtyBeforeNewBinding = _dirty;
        var normalized = NormalizeEditorType(type);
        var binding = new KeymapBinding
        {
            Name = "新按钮",
            Type = type,
            At = KeymapCanvasCoordinates.ToProfile(_profile, point),
        };
        if (normalized == "tap")
        {
            binding.Duration = 50;
        }

        EnsureDefaults(binding);
        _bindings.Add(binding);
        _profile.Bindings = _bindings;
        _selected = binding;
        RefreshChoices();
        if (BindingList.SelectedItem is { } choice)
        {
            BindingList.ScrollIntoView(choice);
        }

        LoadInspector();
        ShowInspector();
        _dirty = true;
        UpdateChrome();
        Render();

        if (normalized == "joystick")
        {
            // A joystick has no trigger key; its default WASD directions are already valid, so the
            // working copy can be previewed immediately and the inspector can focus the name.
            MarkDirty();
            FocusNameBox();
            return;
        }

        // Do not raise ProfileChanged yet: an unbound button cannot compile, and recording is
        // about to supply the trigger. The preview is raised once the key is actually captured.
        BeginKeyCapture(isNewBinding: true);
    }

    /// <summary>Quick-add from the type palette; creates near the centre and starts recording.</summary>
    private void OnQuickAddTypeClick(object sender, RoutedEventArgs e)
    {
        if (!_opened)
        {
            return;
        }

        var type = (sender as FrameworkElement)?.Tag as string;
        if (string.IsNullOrWhiteSpace(type))
        {
            type = "tap";
        }

        AddBindingAt(NextAddPoint(), type);
    }

    /// <summary>A small deterministic offset keeps repeated quick-adds from landing on top of one another.</summary>
    private KeymapPoint NextAddPoint()
    {
        var index = _bindings.Count;
        var x = 0.5 + ((index % 3) - 1) * 0.11;
        var y = 0.44 + ((index / 3) % 3) * 0.10;
        return new KeymapPoint(Math.Clamp(x, 0.12, 0.88), Math.Clamp(y, 0.12, 0.88));
    }

    private void OnToggleObjectsClick(object sender, RoutedEventArgs e)
    {
        if (LeftPanel is null)
        {
            return;
        }

        LeftPanel.Visibility = LeftPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        UpdatePanelToggleVisuals();
    }

    private void OnToggleInspectorClick(object sender, RoutedEventArgs e)
    {
        if (InspectorPanel.IsVisible)
        {
            HideInspector();
        }
        else
        {
            ShowInspector();
        }
    }

    private void OnInspectorCloseClick(object sender, RoutedEventArgs e) => HideInspector();

    private void OnDeleteSelectedClick(object sender, RoutedEventArgs e) => DeleteSelected();

    private void UpdatePanelToggleVisuals()
    {
        if (ObjectsToggleButton is null || InspectorToggleButton is null)
        {
            return;
        }

        var visible = ResourceBrush("AccentBrush", Brushes.DeepSkyBlue);
        var muted = ResourceBrush("MutedBrush", Brushes.Gray);
        var activeFill = ResourceBrush("AccentSoftBrush", Brushes.DarkSlateBlue);
        var activeBorder = ResourceBrush("AccentBorderBrush", Brushes.SteelBlue);
        var objectsVisible = LeftPanel.Visibility == Visibility.Visible;
        var inspectorVisible = InspectorPanel.Visibility == Visibility.Visible;
        ObjectsToggleButton.Foreground = objectsVisible ? visible : muted;
        ObjectsToggleButton.Background = objectsVisible ? activeFill : Brushes.Transparent;
        ObjectsToggleButton.BorderBrush = objectsVisible ? activeBorder : Brushes.Transparent;
        InspectorToggleButton.Foreground = inspectorVisible ? visible : muted;
        InspectorToggleButton.Background = inspectorVisible ? activeFill : Brushes.Transparent;
        InspectorToggleButton.BorderBrush = inspectorVisible ? activeBorder : Brushes.Transparent;
    }

    private void OnBindingListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingInspector ||
            BindingList.SelectedItem is not BindingChoice choice ||
            ReferenceEquals(choice.Binding, _selected))
        {
            return;
        }

        Select(choice.Binding);
    }

    private void OnTypeComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingInspector || !_opened || TypeCombo.SelectedItem is not TypeOption option)
        {
            return;
        }

        ChangeType(option.Value);
    }

    private void OnHoldToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || !_opened || _selected is null)
        {
            return;
        }

        SetHold(HoldToggle.IsChecked == true);
    }

    private void OnRepeatToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || !_opened || _selected is null)
        {
            return;
        }

        SetRepeat(RepeatToggle.IsChecked == true);
    }

    /// <summary>
    /// Selects a binding without changing panel visibility. The inspector and object panels are
    /// overlays that cover the video edges, so a plain click on a key (often the first step of
    /// dragging it to the edge) must not reopen a collapsed panel. Explicit open gestures —
    /// the toolbar toggles, double-click, the marker context menu and adding a new key — still
    /// call <see cref="ShowInspector"/>.
    /// </summary>
    private void Select(KeymapBinding? binding)
    {
        var changed = !ReferenceEquals(_selected, binding);
        _selected = binding;
        if (!_updatingInspector)
        {
            RefreshChoices();
        }

        LoadInspector();
        Render();
        if (changed && binding is not null)
        {
            if (BindingList.SelectedItem is { } choice)
            {
                BindingList.ScrollIntoView(choice);
            }

            if (InspectorPanel.IsVisible)
            {
                InspectorScroll.ScrollToTop();
            }
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e) => Save();

    private void OnSaveAsClick(object sender, RoutedEventArgs e) => Save(saveAs: true);

    private void OnCancelClick(object sender, RoutedEventArgs e) => RequestCancel();

    /// <summary>
    /// “取消” discards the working copy and leaves edit mode. Unsaved changes ask once; the file on
    /// disk is never touched and the host restores the profile from before this edit session.
    /// </summary>
    public void RequestCancel()
    {
        if (!_opened)
        {
            return;
        }

        CancelKeyCapture(deletePendingNewBinding: false);
        CloseContextMenus();
        ClosePickerDropDowns();
        if (_dirty)
        {
            var answer = Ask(
                "放弃当前工作副本中未保存的修改并退出编辑？\n“是”：放弃修改并退出；\n“否”：继续编辑。",
                "键位编辑",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        CancelRequested?.Invoke();
    }

    // ---------------------------------------------------------------- context menus

    /// <summary>
    /// Builds the two right-click menus: blank canvas = add (choose the action type), marker =
    /// properties plus the common options (record trigger, type, hold/repeat) and delete. The
    /// inspector then only shows the common fields and the selected type's special fields.
    /// </summary>
    private void BuildContextMenus()
    {
        _canvasMenu = new ContextMenu();
        var add = new MenuItem { Header = "添加按钮 / 动作" };
        foreach (var option in _types)
        {
            var type = option.Value;
            var item = new MenuItem { Header = option.Label };
            item.Click += (_, _) => AddBindingAt(_menuPosition, type);
            add.Items.Add(item);
        }

        _canvasMenu.Items.Add(add);

        _markerMenu = new ContextMenu();
        var properties = new MenuItem { Header = "属性面板" };
        properties.Click += (_, _) => ShowInspectorForSelected();
        _markerMenu.Items.Add(properties);

        _markerRecordItem = new MenuItem { Header = "录制触发键…" };
        _markerRecordItem.Click += (_, _) => RecordTriggerFromMenu();
        _markerMenu.Items.Add(_markerRecordItem);

        _markerTypeMenu = new MenuItem { Header = "动作类型" };
        _markerMenu.Items.Add(_markerTypeMenu);

        _markerHoldItem = new MenuItem
        {
            Header = "按住（到终点后松手才抬起）",
            IsCheckable = true,
            StaysOpenOnClick = true,
        };
        _markerHoldItem.Click += (_, _) => SetHold(_markerHoldItem.IsChecked);
        _markerMenu.Items.Add(_markerHoldItem);

        _markerRepeatItem = new MenuItem
        {
            Header = "连发（按住时按间隔重复）",
            IsCheckable = true,
            StaysOpenOnClick = true,
        };
        _markerRepeatItem.Click += (_, _) => SetRepeat(_markerRepeatItem.IsChecked);
        _markerMenu.Items.Add(_markerRepeatItem);

        _markerMenu.Items.Add(new Separator());
        var delete = new MenuItem { Header = "删除" };
        delete.Click += (_, _) => DeleteSelected();
        _markerMenu.Items.Add(delete);
    }

    /// <summary>Starts trigger recording after the context menu closes and focus is back on the editor.</summary>
    private void RecordTriggerFromMenu()
    {
        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                if (!_opened || _selected is null)
                {
                    return;
                }

                FocusEditorWindow();
                BeginKeyCapture(isNewBinding: false, KeyCaptureTarget.Trigger);
            }),
            DispatcherPriority.Input);
    }

    /// <summary>Refreshes the marker menu's check marks/visibility for the right-clicked binding.</summary>
    private void UpdateMarkerMenu(KeymapBinding binding)
    {
        if (_markerTypeMenu is null || _markerRecordItem is null ||
            _markerHoldItem is null || _markerRepeatItem is null)
        {
            return;
        }

        var type = NormalizeEditorType(binding.Type);
        _markerRecordItem.Visibility = type == "joystick" ? Visibility.Collapsed : Visibility.Visible;
        _markerHoldItem.Visibility = type == "swipe"
            ? Visibility.Visible
            : Visibility.Collapsed;
        _markerHoldItem.IsChecked = binding.Hold != false;
        _markerRepeatItem.Visibility = type == "tap" ? Visibility.Visible : Visibility.Collapsed;
        _markerRepeatItem.IsChecked = binding.Repeat == true;

        _markerTypeMenu.Items.Clear();
        foreach (var option in _types)
        {
            var value = option.Value;
            var item = new MenuItem
            {
                Header = option.Label,
                IsCheckable = true,
                IsChecked = NormalizeEditorType(value) == type,
            };
            item.Click += (_, _) => ChangeType(value);
            _markerTypeMenu.Items.Add(item);
        }
    }

    private void ShowInspectorForSelected()
    {
        if (_selected is null)
        {
            return;
        }

        FocusEditorWindow();
        ShowInspector();
        LoadInspector();
        FocusNameBox();
    }

    /// <summary>
    /// Focuses the name box after the inspector becomes visible. The panel is collapsed most of
    /// the time, so an immediate <c>Focus()</c> fails: the TextBox has no layout yet. The deferred
    /// pass runs after the editor/inspector layout and also re-asserts native window focus.
    /// </summary>
    private void FocusNameBox()
    {
        FocusEditorWindow();
        NameBox.Focus();
        NameBox.SelectAll();
        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                if (!_opened || _selected is null || !InspectorPanel.IsVisible)
                {
                    return;
                }

                FocusEditorWindow();
                Keyboard.Focus(NameBox);
                NameBox.SelectAll();
            }),
            DispatcherPriority.Input);
    }

    private void OpenContextMenu(ContextMenu? menu)
    {
        if (menu is null)
        {
            return;
        }

        // MousePoint lets WPF keep the menu inside the monitor work area near screen edges.
        menu.PlacementTarget = EditCanvas;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private void CloseContextMenus()
    {
        if (_markerMenu is { IsOpen: true })
        {
            _markerMenu.IsOpen = false;
        }

        if (_canvasMenu is { IsOpen: true })
        {
            _canvasMenu.IsOpen = false;
        }
    }

    /// <summary>
    /// Opens the marker menu when the right-click lands on a button/handle, otherwise the canvas
    /// “add” menu at the clicked position. While recording, right-click is a MouseRight trigger and
    /// must not open a menu (the capture path sets <see cref="_suppressNextContextMenu"/>).
    /// </summary>
    private void OnCanvasContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (!_opened || _dragMode != DragMode.None)
        {
            return;
        }

        if (_capturingKey)
        {
            e.Handled = true;
            return;
        }

        // A recorded MouseRight must not also open the menu that was just enabled. The flag is
        // time-boxed: if WPF never raises ContextMenuOpening for that click, a later right-click
        // still opens the menu instead of being swallowed forever.
        if (_suppressNextContextMenu &&
            Environment.TickCount64 - _suppressNextContextMenuAt < 1000)
        {
            _suppressNextContextMenu = false;
            e.Handled = true;
            return;
        }

        _suppressNextContextMenu = false;

        var position = Mouse.GetPosition(EditCanvas);
        var binding = BindingFromSource(e.OriginalSource);
        if (binding is not null)
        {
            _selected = binding;
            RefreshChoices();
            LoadInspector();
            UpdateMarkerMenu(binding);
            Render();
            OpenContextMenu(_markerMenu);
        }
        else
        {
            _menuPosition = ToNormalizedPoint(position) ?? new KeymapPoint(0.5, 0.5);
            OpenContextMenu(_canvasMenu);
        }

        e.Handled = true;
    }

    private static KeymapBinding? BindingFromSource(object? source)
    {
        for (var current = source as DependencyObject; current is not null; current = ParentOf(current))
        {
            switch (current)
            {
                case FrameworkElement { Tag: KeymapBinding binding }:
                    return binding;
                case FrameworkElement { Tag: EditHandle handle }:
                    return handle.Binding;
                case KeymapEditLayer:
                    return null;
            }
        }

        return null;
    }

    private KeymapPoint? ToNormalizedPoint(Point position)
    {
        var videoRect = GetVideoRect();
        if (videoRect.IsEmpty || videoRect.Width <= 0 || videoRect.Height <= 0)
        {
            return null;
        }

        return new KeymapPoint(
            Math.Clamp((position.X - videoRect.Left) / videoRect.Width, 0, 1),
            Math.Clamp((position.Y - videoRect.Top) / videoRect.Height, 0, 1));
    }

    private void ClosePickerDropDowns()
    {
        if (KeyBox is null)
        {
            return;
        }

        KeyBox.CloseDropDown();
        BoostKeyBox.CloseDropDown();
        DirectionUpBox.CloseDropDown();
        DirectionDownBox.CloseDropDown();
        DirectionLeftBox.CloseDropDown();
        DirectionRightBox.CloseDropDown();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ScheduleRender();
        if (_autoLayoutApplied)
        {
            return;
        }

        _autoLayoutApplied = true;
        // The inspector is the primary property editor, so it stays visible; the object palette is
        // secondary and can be toggled back from the command bar on small mirror windows.
        if (ActualWidth > 0 && ActualWidth < 980)
        {
            LeftPanel.Visibility = Visibility.Collapsed;
        }

        if (ActualWidth > 0 && ActualWidth < 800)
        {
            HideInspector();
        }

        UpdatePanelToggleVisuals();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => ScheduleRender();

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            ScheduleRender();
            return;
        }

        // The host hides the editor window when the mirror window loses focus/minimizes. Nested
        // popups (context menus, key dropdowns) are separate topmost HWNDs, so close them with it.
        CloseContextMenus();
        ClosePickerDropDowns();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_opened || e.Handled)
        {
            return;
        }

        if (TryCaptureKey(e))
        {
            return;
        }

        var key = KeyEventHelper.EffectiveKey(e);
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (control && key == Key.S)
        {
            Save(saveAs: shift);
            e.Handled = true;
            return;
        }

        if (control && shift && key == Key.E)
        {
            DoneRequested?.Invoke();
            e.Handled = true;
            return;
        }

        if (key == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            // Close the mirror window (the editor's owner), not just this window: its Closing
            // handler asks to save before the app exits.
            e.Handled = true;
            OwnerWindow?.Close();
            return;
        }

        if (key == Key.Escape)
        {
            DoneRequested?.Invoke();
            e.Handled = true;
            return;
        }

        // Let text fields, combo boxes and checkboxes receive normal typing/navigation.
        if (IsEditingTextField)
        {
            return;
        }

        switch (key)
        {
            case Key.Delete:
                DeleteSelected();
                e.Handled = true;
                break;
            case Key.Left:
                NudgeSelected(shift ? -10 : -1, 0);
                e.Handled = true;
                break;
            case Key.Right:
                NudgeSelected(shift ? 10 : 1, 0);
                e.Handled = true;
                break;
            case Key.Up:
                NudgeSelected(0, shift ? -10 : -1);
                e.Handled = true;
                break;
            case Key.Down:
                NudgeSelected(0, shift ? 10 : 1);
                e.Handled = true;
                break;
            default:
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// Captures the next key while trigger recording is active. The mirror window calls this as a
    /// fallback because the editor and the mirror window have separate HWNDs: depending on which
    /// one owns keyboard focus, the event may tunnel through either root.
    /// </summary>
    public bool TryCaptureKey(KeyEventArgs e)
    {
        if (!_capturingKey || e.Handled)
        {
            return false;
        }

        e.Handled = true;
        var key = KeyEventHelper.EffectiveKey(e);
        if (key == Key.Escape)
        {
            // A brand-new button only exists because the user is recording its first trigger;
            // Esc is its cancel gesture. Existing buttons simply leave recording mode.
            CancelKeyCapture(deletePendingNewBinding: _captureNewBinding is not null);
            return true;
        }

        if (key == Key.None)
        {
            return true;
        }

        // Trigger recording ignores bare modifiers so a stray Ctrl/Shift press does not bind a
        // modifier-only trigger. BoostKey/directions accept them explicitly — LeftShift is the
        // canonical boost key (M6.4).
        if (_captureTarget == KeyCaptureTarget.Trigger &&
            key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            return true;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey != 0)
        {
            SetCapturedTrigger(KeymapNames.Describe(virtualKey));
        }

        return true;
    }

    /// <summary>
    /// Writes a recorded key into the active target (trigger / BoostKey / joystick direction).
    /// <para>
    /// Trigger recording suppresses the same physical key's typed character so “G” cannot become
    /// “Gg”; focus moves off the text box and the canonical name is re-applied defensively. Reserved
    /// keys (Esc/Delete/F1–F3/F11/Windows) are rejected with an immediate hint and recording stays
    /// active, so the user can simply press another key.
    /// </para>
    /// </summary>
    private void SetCapturedTrigger(string name)
    {
        if (_selected is null)
        {
            FinishKeyCapture();
            return;
        }

        if (KeyCatalog.IsReserved(name))
        {
            ShowEditorConflict(
                $"{KeymapKeyCaption.ForTrigger(name)} 是编辑器保留键（{KeyCatalog.ReservedReason(name)}），未写入。请换一个键。");
            return;
        }

        if (_captureTarget == KeyCaptureTarget.Trigger)
        {
            // Validate the trigger before writing it into the model so the duplicate is reported at
            // recording time (and the runtime preview never receives an invalid profile).
            var conflicts = KeymapTriggerConflicts.Find(_bindings, _selected, name);
            if (conflicts.Count > 0)
            {
                ShowTriggerConflict(name, conflicts);
                return;
            }

            _suppressKeyBoxTextInput = true;
            FocusEditor();
            KeyBox.Text = name;
            KeyBox.CaretIndex = name.Length;
            FinishKeyCapture();

            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (_capturingKey)
                    {
                        return;
                    }

                    _suppressKeyBoxTextInput = false;
                    if (!string.Equals(KeyBox.Text, name, StringComparison.Ordinal))
                    {
                        KeyBox.Text = name;
                        KeyBox.CaretIndex = name.Length;
                    }
                }),
                DispatcherPriority.Background);
            return;
        }

        if (!KeyCatalog.IsKeyboard(name))
        {
            ShowEditorConflict("BoostKey 与摇杆方向键只支持键盘键，鼠标键未写入。请按一个键盘键。");
            return;
        }

        if (ConflictsWithOtherJoystickKeys(name))
        {
            ShowEditorConflict(
                $"{KeymapKeyCaption.ForTrigger(name)} 已被本摇杆的其它方向键或 BoostKey 使用（相同层/条件），未写入。");
            return;
        }

        var otherConflicts = KeymapTriggerConflicts.Find(_bindings, _selected, name);
        if (otherConflicts.Count > 0)
        {
            ShowTriggerConflict(name, otherConflicts);
            return;
        }

        var picker = PickerFor(_captureTarget);
        if (picker is null)
        {
            FinishKeyCapture();
            return;
        }

        picker.Text = name;
        picker.CaretIndex = name.Length;
        FinishKeyCapture();
        SetStatus(_captureTarget == KeyCaptureTarget.Boost
            ? $"已录制 BoostKey：{KeymapKeyCaption.ForTrigger(name)}（与上方向同按时上移 ×2）"
            : $"已录制方向键：{KeymapKeyCaption.ForTrigger(name)}");
    }

    private void ShowEditorConflict(string message)
    {
        TriggerConflictText.Text = message;
        TriggerConflictText.Visibility = Visibility.Visible;
        SetStatus(message);
    }

    /// <summary>True when a BoostKey/direction candidate collides with another key of this joystick.</summary>
    private bool ConflictsWithOtherJoystickKeys(string name)
    {
        foreach (var (target, picker) in DirectionPickers())
        {
            if (target == _captureTarget)
            {
                continue;
            }

            if (KeyCatalog.SameKey(picker.Text, name))
            {
                return true;
            }
        }

        return _captureTarget != KeyCaptureTarget.Boost && KeyCatalog.SameKey(BoostKeyBox.Text, name);
    }

    private void OnKeyBoxPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (_capturingKey || _suppressKeyBoxTextInput)
        {
            e.Handled = true;
        }
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // A click in the editor must also give its HWND native keyboard focus; otherwise typing in
        // the inspector keeps going to the mirror window (issue: property inputs were dead).
        FocusEditorWindow();
        if (TryCaptureMouse(e))
        {
            e.Handled = true;
        }
    }

    /// <summary>Captures the next mouse button while recording; UI controls keep their normal clicks.</summary>
    public bool TryCaptureMouse(MouseButtonEventArgs e)
    {
        if (!_capturingKey || e.Handled)
        {
            return false;
        }

        var source = e.OriginalSource as DependencyObject;
        if (_captureTarget != KeyCaptureTarget.Trigger)
        {
            if (IsInteractiveSource(source))
            {
                return false;
            }

            // BoostKey/joystick directions are keyboard-only; a click on the canvas just leaves
            // recording instead of writing a mouse button that the compiler would reject.
            CancelKeyCapture();
            SetStatus("BoostKey 与摇杆方向键只支持键盘键：已退出录制");
            e.Handled = true;
            return true;
        }

        if (IsInteractiveSource(source))
        {
            // Clicking another control exits recording so normal editing can continue. The active
            // “录制” button is the exception: its Click handler toggles the capture off.
            if (_captureButton is null || !IsWithin(source, _captureButton))
            {
                CancelKeyCapture();
            }

            return false;
        }

        var name = e.ChangedButton switch
        {
            MouseButton.Left => "MouseLeft",
            MouseButton.Right => "MouseRight",
            MouseButton.Middle => "MouseMiddle",
            MouseButton.XButton1 => "MouseX1",
            MouseButton.XButton2 => "MouseX2",
            _ => null,
        };

        if (name is null)
        {
            return false;
        }

        if (name == "MouseRight")
        {
            // Recording MouseRight must not also open the marker/canvas context menu.
            _suppressNextContextMenu = true;
            _suppressNextContextMenuAt = Environment.TickCount64;
        }

        SetCapturedTrigger(name);
        e.Handled = true;
        return true;
    }

    /// <summary>
    /// True when the click belongs to an input control (button/checkbox/combo/text box/list). Those
    /// keep working during recording, so clicking “录制” again still cancels instead of recording.
    /// </summary>
    private bool IsInteractiveSource(DependencyObject? source)
    {
        for (var current = source; current is not null; current = ParentOf(current))
        {
            if (ReferenceEquals(current, this))
            {
                break;
            }

            if (current is ButtonBase or ComboBox or TextBox or ListBox or ListBoxItem or ScrollBar)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsWithin(DependencyObject? source, DependencyObject ancestor)
    {
        for (var current = source; current is not null; current = ParentOf(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            if (ReferenceEquals(current, this))
            {
                break;
            }
        }

        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject current) =>
        current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);

    // ---------------------------------------------------------------- geometry / model helpers

    private Rect GetVideoRect()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return Rect.Empty;
        }

        var videoWidth = _videoSize.Width > 0 ? _videoSize.Width : 1280;
        var videoHeight = _videoSize.Height > 0 ? _videoSize.Height : 720;
        var scale = Math.Min(width / videoWidth, height / videoHeight);
        var drawWidth = videoWidth * scale;
        var drawHeight = videoHeight * scale;
        return new Rect((width - drawWidth) / 2, (height - drawHeight) / 2, drawWidth, drawHeight);
    }

    private Point ToDisplay(KeymapPoint point, Rect videoRect) => new(
        videoRect.Left + point.X * videoRect.Width,
        videoRect.Top + point.Y * videoRect.Height);

    private KeymapPoint? GetAnchorNormalized(KeymapBinding binding)
    {
        var point = binding.At ?? binding.From;
        return KeymapCanvasCoordinates.ToNormalized(_profile, point);
    }

    /// <summary>
    /// Canvas anchor for a binding. An FPS button now always carries <c>at</c>; a hand-written
    /// profile without one falls back to <c>cursorAt</c> so the cap stays selectable.
    /// </summary>
    private KeymapPoint? GetEditorAnchor(KeymapBinding binding)
    {
        var anchor = GetAnchorNormalized(binding);
        if (anchor is not null)
        {
            return anchor;
        }

        if (NormalizeEditorType(binding.Type) == "fps")
        {
            return KeymapCanvasCoordinates.ToNormalized(_profile, binding.CursorAt) ?? new KeymapPoint(0.5, 0.5);
        }

        return null;
    }

    private KeymapPoint GetRadiusNormalized(KeymapBinding binding, KeymapPoint fallback)
    {
        if (binding.Radius is { Length: >= 2 } &&
            KeymapCanvasCoordinates.ToNormalized(_profile, binding.Radius) is { } radius)
        {
            return new KeymapPoint(Math.Max(0.005, radius.X), Math.Max(0.005, radius.Y));
        }

        return fallback;
    }

    /// <summary>Joystick radius normalized to the shorter video side.</summary>
    private double GetJoystickRadiusNormalized(KeymapBinding binding)
    {
        if (KeymapCanvasCoordinates.ToNormalizedRadius(_profile, binding.Radius) is { } value)
        {
            return Math.Clamp(value, 0.01, 0.45);
        }

        return 0.10;
    }

    private (double Width, double Height) GetBoxNormalized(KeymapBinding binding, Rect videoRect)
    {
        if (binding.Box is { Length: >= 2 } &&
            KeymapCanvasCoordinates.ToNormalized(_profile, binding.Box) is { } box)
        {
            return (Math.Clamp(box.X, 0.01, 0.95), Math.Clamp(box.Y, 0.01, 0.95));
        }

        var textLength = Math.Min(14, Math.Max(3, BindingTitle(binding).Length));
        var pixelWidth = Math.Clamp(96 + (textLength - 3) * 9, 96, 190);
        const double pixelHeight = 46;
        return (
            Math.Min(0.9, pixelWidth / Math.Max(1, videoRect.Width)),
            Math.Min(0.9, pixelHeight / Math.Max(1, videoRect.Height)));
    }

    private void SetAnchor(KeymapBinding binding, KeymapPoint point)
    {
        var profilePoint = KeymapCanvasCoordinates.ToProfile(_profile, point.Clamp());
        var type = binding.Type?.ToLowerInvariant();
        if (IsSwipeKind(type))
        {
            binding.From = profilePoint;
        }
        else
        {
            binding.At = profilePoint;
        }
    }

    private static KeymapPoint ClampPoint(double x, double y) =>
        new(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));

    private static double ClampWithHalf(double value, double half)
    {
        if (half >= 0.5)
        {
            return 0.5;
        }

        return Math.Clamp(value, half, 1 - half);
    }

    private static bool IsRingKind(string? type) => type is "joystick" or "lookpad" or "fps";

    private static bool IsJoystick(string? type) => type == "joystick";

    private static bool IsSwipeKind(string? type) => type == "swipe";

    private static string BindingTitle(KeymapBinding binding)
    {
        if (!string.IsNullOrWhiteSpace(binding.Name))
        {
            return binding.Name!;
        }

        if (!string.IsNullOrWhiteSpace(binding.Id))
        {
            return binding.Id!;
        }

        if (!string.IsNullOrWhiteSpace(binding.Key))
        {
            return binding.Key!;
        }

        if (binding.Keys is { Count: > 0 })
        {
            return string.Join("/", binding.Keys);
        }

        return "按钮";
    }

    private static string BindingDetail(KeymapBinding binding)
    {
        var type = TypeLabel(binding.Type);
        var trigger = binding.Key ?? binding.Keys?.FirstOrDefault();
        if (string.Equals(binding.Type, "joystick", StringComparison.OrdinalIgnoreCase))
        {
            trigger = binding.Directions is { Count: > 0 }
                ? string.Join("/", binding.Directions.Values)
                : null;
            var distance = binding.Strength ?? 1.0;
            var boost = string.IsNullOrWhiteSpace(binding.BoostKey)
                ? string.Empty
                : $" · Boost {binding.BoostKey} ×2";
            return $"{type} · {trigger} · 距离 {Format(distance)}×半径{boost}";
        }

        var detail = string.IsNullOrWhiteSpace(trigger) ? type : $"{type} · {trigger}";
        return binding.Hidden == true ? detail + " · 已隐藏" : detail;
    }

    private string FormatPosition(KeymapBinding? binding)
    {
        if (binding is null)
        {
            return "-";
        }

        var anchor = GetAnchorNormalized(binding);
        if (anchor is not { } point)
        {
            return BindingTitle(binding);
        }

        var type = binding.Type?.ToLowerInvariant();
        if (IsJoystick(type))
        {
            return $"{BindingTitle(binding)} · {Format(point.X)}, {Format(point.Y)} · 半径 {Format(GetJoystickRadiusNormalized(binding))}";
        }

        if (IsRingKind(type))
        {
            var radius = GetRadiusNormalized(
                binding,
                type == "fps" ? new KeymapPoint(0.20, 0.26) : new KeymapPoint(0.10, 0.10));
            return $"{BindingTitle(binding)} · {Format(point.X)}, {Format(point.Y)} · 半径 {Format(radius.X)}×{Format(radius.Y)}";
        }

        if (binding.Box is { Length: >= 2 } &&
            KeymapCanvasCoordinates.ToNormalized(_profile, binding.Box) is { } box)
        {
            return $"{BindingTitle(binding)} · {Format(point.X)}, {Format(point.Y)} · 尺寸 {Format(box.X)}×{Format(box.Y)}";
        }

        return $"{BindingTitle(binding)} · {Format(point.X)}, {Format(point.Y)}";
    }

    /// <summary>Formats the effective cursorAt (tapToggle falls back to <c>at</c>).</summary>
    private string FormatCursorAt(KeymapBinding? binding)
    {
        if (binding is null)
        {
            return "-";
        }

        var normalized = GetEffectiveCursorAt(binding);
        return normalized is { } point
            ? $"{Format(point.X)}, {Format(point.Y)}"
            : "-";
    }

    private void RefreshChoices()
    {
        if (BindingCombo is null)
        {
            return;
        }

        _updatingInspector = true;
        try
        {
            var selected = _selected;
            _choices.Clear();
            for (var i = 0; i < _bindings.Count; i++)
            {
                var binding = _bindings[i];
                var caption = KeymapKeyCaption.ForBinding(binding);
                _choices.Add(new BindingChoice(
                    binding,
                    i + 1,
                    BindingTitle(binding),
                    BindingDetail(binding),
                    string.IsNullOrWhiteSpace(caption) || caption == "?" ? TypeLabel(binding.Type) : caption,
                    TypeAccent(binding.Type)));
            }

            BindingCombo.ItemsSource = null;
            BindingCombo.ItemsSource = _choices;
            BindingCombo.SelectedItem = _choices.FirstOrDefault(choice => ReferenceEquals(choice.Binding, selected));

            if (BindingList is not null)
            {
                BindingList.ItemsSource = null;
                BindingList.ItemsSource = _choices;
                BindingList.SelectedItem = _choices.FirstOrDefault(choice => ReferenceEquals(choice.Binding, selected));
                BindingListEmpty.Visibility = _bindings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                BindingCountText.Text = _bindings.Count.ToString(CultureInfo.InvariantCulture);
            }
        }
        finally
        {
            _updatingInspector = false;
        }
    }

    private static Brush TypeAccent(string? type) => NormalizeEditorType(type) switch
    {
        "joystick" => JoystickColor,
        "lookpad" or "fps" => LookColor,
        "swipe" => SwipeColor,
        "wheel" or "macro" => CursorColor,
        _ => ButtonColor,
    };

    private void LoadInspector()
    {
        if (InspectorForm is null)
        {
            return;
        }

        _updatingInspector = true;
        try
        {
            var hasSelection = _selected is not null;
            InspectorForm.IsEnabled = hasSelection;
            InspectorEmpty.Visibility = hasSelection ? Visibility.Collapsed : Visibility.Visible;
            InspectorScroll.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
            DeleteBindingButton.IsEnabled = hasSelection;
            if (_selected is null)
            {
                BindingCombo.SelectedItem = null;
                TypeCombo.SelectedItem = null;
                InspectorTitle.Text = "未选择";
                InspectorSubtitle.Text = "从画布或左侧对象列表选择";
                InspectorTypeText.Text = "—";
                InspectorTypeText.Foreground = ResourceBrush("MutedBrush", Brushes.Gray);
                HoldToggle.IsChecked = false;
                RepeatToggle.IsChecked = false;
                OverlayVisibleToggle.IsChecked = true;
                HiddenRow.Visibility = Visibility.Collapsed;
                HoldRow.Visibility = Visibility.Collapsed;
                RepeatRow.Visibility = Visibility.Collapsed;
                PositionSectionTitle.Visibility = Visibility.Collapsed;
                NameBox.Text = string.Empty;
                CommentBox.Text = string.Empty;
                KeyBox.Text = string.Empty;
                TypeText.Text = string.Empty;
                AtXBox.Text = AtYBox.Text = string.Empty;
                CursorAtXBox.Text = CursorAtYBox.Text = string.Empty;
                CursorAtRow.Visibility = Visibility.Collapsed;
                CursorAtHint.Visibility = Visibility.Collapsed;
                FromXBox.Text = FromYBox.Text = string.Empty;
                ToXBox.Text = ToYBox.Text = string.Empty;
                HoldDurationBox.Text = string.Empty;
                RadiusXBox.Text = RadiusYBox.Text = string.Empty;
                JoystickRadiusBox.Text = string.Empty;
                StrengthBox.Text = string.Empty;
                StrengthJitterToggle.IsChecked = true;
                BoostKeyBox.Text = string.Empty;
                SetDirectionBoxes(null);
                JoystickOptionsPanel.Visibility = Visibility.Collapsed;
                RadiusRow.Visibility = Visibility.Visible;
                BoxWBox.Text = BoxHBox.Text = string.Empty;
                DurationBox.Text = IntervalBox.Text = PointerBox.Text = SensitivityBox.Text = string.Empty;
                CountBox.Text = DxBox.Text = DyBox.Text = string.Empty;
                FragmentBox.Text = string.Empty;
                TriggerConflictText.Visibility = Visibility.Collapsed;
                TypeHint.Text = string.Empty;
                PositionRow.Visibility = Visibility.Collapsed;
                FromRow.Visibility = Visibility.Collapsed;
                ToRow.Visibility = Visibility.Collapsed;
                HoldDurationRow.Visibility = Visibility.Collapsed;
                RadiusRow.Visibility = Visibility.Collapsed;
                BoxRow.Visibility = Visibility.Collapsed;
                DurationRow.Visibility = Visibility.Collapsed;
                IntervalRow.Visibility = Visibility.Collapsed;
                CountRow.Visibility = Visibility.Collapsed;
                WheelAmountRow.Visibility = Visibility.Collapsed;
                PointerRow.Visibility = Visibility.Collapsed;
                SensitivityRow.Visibility = Visibility.Collapsed;
                InvertYRow.Visibility = Visibility.Collapsed;
                InvertYToggle.IsChecked = false;
                LookHint.Visibility = Visibility.Collapsed;
                SpecialTitle.Visibility = Visibility.Collapsed;
                GeometryHint.Visibility = Visibility.Collapsed;
                JoystickOptionsPanel.Visibility = Visibility.Collapsed;
                CursorAtRow.Visibility = Visibility.Collapsed;
                CursorAtHint.Visibility = Visibility.Collapsed;
                return;
            }

            var model = _selected;
            var normalized = NormalizeEditorType(model.Type);
            InspectorTitle.Text = BindingTitle(model);
            InspectorSubtitle.Text = string.IsNullOrWhiteSpace(TriggerText(model))
                ? TypeLabel(model.Type)
                : $"{TypeLabel(model.Type)} · {TriggerText(model)}";
            InspectorTypeText.Text = TypeLabel(model.Type);
            InspectorTypeText.Foreground = TypeAccent(model.Type);
            TypeCombo.SelectedItem = _types.FirstOrDefault(option =>
                NormalizeEditorType(option.Value) == normalized);
            BindingCombo.SelectedItem = _choices.FirstOrDefault(choice => ReferenceEquals(choice.Binding, model));
            NameBox.Text = model.Name ?? string.Empty;
            CommentBox.Text = model.Comment ?? model.Description ?? string.Empty;
            KeyBox.Text = TriggerText(model);
            TypeText.Text = $"{TypeLabel(model.Type)} · {model.Type ?? "tap"}";
            HoldToggle.IsChecked = model.Hold != false;
            RepeatToggle.IsChecked = model.Repeat == true;
            OverlayVisibleToggle.IsChecked = model.Hidden != true;
            HiddenRow.Visibility = Visibility.Visible;
            SetPointBoxes(model.At, AtXBox, AtYBox);
            SetPointBoxes(model.CursorAt, CursorAtXBox, CursorAtYBox);
            SetPointBoxes(model.From, FromXBox, FromYBox);
            SetPointBoxes(model.To, ToXBox, ToYBox);
            HoldDurationBox.Text = FormatNullable(model.HoldDuration);
            SetPointBoxes(model.Radius, RadiusXBox, RadiusYBox);
            var joystick = string.Equals(model.Type, "joystick", StringComparison.OrdinalIgnoreCase);
            UpdateTypePanels(model.Type);
            if (joystick)
            {
                JoystickRadiusBox.Text = Format(GetJoystickRadiusNormalized(model));
                StrengthBox.Text = FormatNullable(model.Strength ?? 1.0);
                StrengthJitterToggle.IsChecked = model.StrengthJitter != false;
                BoostKeyBox.Text = model.BoostKey ?? string.Empty;
                SetDirectionBoxes(model.Directions);
            }
            else
            {
                JoystickRadiusBox.Text = string.Empty;
                StrengthBox.Text = string.Empty;
                StrengthJitterToggle.IsChecked = true;
                BoostKeyBox.Text = string.Empty;
                SetDirectionBoxes(null);
            }

            SetPointBoxes(model.Box, BoxWBox, BoxHBox);
            DurationBox.Text = FormatNullable(model.Duration);
            IntervalBox.Text = FormatNullable(model.Interval);
            CountBox.Text = FormatNullable(model.Count);
            DxBox.Text = FormatNullable(model.Dx);
            DyBox.Text = FormatNullable(model.Dy);
            PointerBox.Text = FormatNullable(model.Pointer);
            SensitivityBox.Text = FormatNullable(model.Sensitivity);
            InvertYToggle.IsChecked = model.InvertY == true;
            FragmentBox.Text = JsonSerializer.Serialize(model, KeymapWriter.Options);
        }
        finally
        {
            _updatingInspector = false;
        }

        UpdateTriggerConflictHint();
    }

    private void RefreshInspectorCoordinates()
    {
        if (_selected is null || _updatingInspector)
        {
            return;
        }

        _updatingInspector = true;
        try
        {
            SetPointBoxes(_selected.At, AtXBox, AtYBox);
            SetPointBoxes(_selected.CursorAt, CursorAtXBox, CursorAtYBox);
            SetPointBoxes(_selected.From, FromXBox, FromYBox);
            SetPointBoxes(_selected.To, ToXBox, ToYBox);
            HoldDurationBox.Text = FormatNullable(_selected.HoldDuration);
            SetPointBoxes(_selected.Radius, RadiusXBox, RadiusYBox);
            if (string.Equals(_selected.Type, "joystick", StringComparison.OrdinalIgnoreCase))
            {
                JoystickRadiusBox.Text = Format(GetJoystickRadiusNormalized(_selected));
            }

            SetPointBoxes(_selected.Box, BoxWBox, BoxHBox);
            if (!FragmentBox.IsKeyboardFocusWithin)
            {
                FragmentBox.Text = JsonSerializer.Serialize(_selected, KeymapWriter.Options);
            }
        }
        finally
        {
            _updatingInspector = false;
        }
    }

    private void OnBindingComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingInspector || BindingCombo.SelectedItem is not BindingChoice choice)
        {
            return;
        }

        _selected = choice.Binding;
        LoadInspector();
        Render();
    }

    private void ShowInspector()
    {
        if (InspectorPanel is null)
        {
            return;
        }

        InspectorPanel.Visibility = Visibility.Visible;
        UpdatePanelToggleVisuals();
    }

    private void HideInspector()
    {
        if (InspectorPanel is not null)
        {
            InspectorPanel.Visibility = Visibility.Collapsed;
        }

        UpdatePanelToggleVisuals();
    }

    private void OnInspectorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingInspector || !_opened || _selected is null)
        {
            return;
        }

        SyncInspector(refreshInspector: false, status: null);
    }

    private void OnInspectorToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || !_opened || _selected is null)
        {
            return;
        }

        SyncInspector(refreshInspector: false, status: null);
    }

    /// <summary>
    /// Copies the inspector controls into the selected binding immediately. Text changes keep the
    /// caret/focus (no inspector reload), while a type switch reloads the fields/defaults.
    /// </summary>
    private void SyncInspector(bool refreshInspector, string? status)
    {
        if (!_opened || _selected is null)
        {
            return;
        }

        var model = _selected;
        var typeValue = model.Type ?? "tap";
        var type = NormalizeEditorType(typeValue);
        model.Type = typeValue;
        model.Name = NullIfEmpty(NameBox.Text);
        model.Comment = NullIfEmpty(CommentBox.Text);
        model.Hidden = OverlayVisibleToggle.IsChecked == true ? null : true;
        NormalizeForType(model, type);

        if (type == "joystick")
        {
            model.Key = null;
            model.Keys = null;
            model.AndroidKey = null;
            model.Directions = ReadDirections();
        }
        else
        {
            SetTrigger(model, KeyBox.Text);
            model.Directions = null;
        }

        if (type == "swipe")
        {
            model.At = null;
            if (TryReadPoint(FromXBox, FromYBox, out var from))
            {
                model.From = from;
            }

            if (TryReadPoint(ToXBox, ToYBox, out var to))
            {
                model.To = to;
            }

            model.HoldDuration = ParseInt(HoldDurationBox) is { } holdDuration && holdDuration > 0
                ? Math.Clamp(holdDuration, 0, 5000)
                : null;
        }
        else
        {
            if (TryReadPoint(AtXBox, AtYBox, out var anchor))
            {
                model.At = anchor;
            }

            model.From = null;
            model.To = null;
            model.HoldDuration = null;
        }

        if (ShowsCursorAt(type))
        {
            if (TryReadPoint(CursorAtXBox, CursorAtYBox, out var cursorAt))
            {
                model.CursorAt = cursorAt;
            }
        }
        else
        {
            model.CursorAt = null;
        }

        if (type == "joystick")
        {
            var radius = ParseDouble(JoystickRadiusBox);
            model.Radius = radius is > 0
                ? KeymapCanvasCoordinates.ToProfileRadius(_profile, Math.Min(radius.Value, 0.45))
                : null;
            var strength = ParseDouble(StrengthBox);
            model.Strength = strength is null ? null : Math.Clamp(strength.Value, 0.1, 2);
            model.StrengthJitter = StrengthJitterToggle.IsChecked == true ? null : false;
            model.BoostKey = NullIfEmpty(BoostKeyBox.Text);
        }
        else
        {
            if (TryReadRadius(RadiusXBox, RadiusYBox, out var radius))
            {
                model.Radius = radius;
            }

            model.Strength = null;
            model.StrengthJitter = null;
            model.BoostKey = null;
        }

        if (type is not ("joystick" or "lookpad" or "swipe") &&
            TryReadPoint(BoxWBox, BoxHBox, out var box))
        {
            model.Box = box;
        }
        else if (type is "joystick" or "lookpad" or "swipe")
        {
            model.Box = null;
        }

        model.Duration = type is "tap" or "doubletap" or "multitap" or "swipe" or "toggletap"
            ? ParseInt(DurationBox)
            : null;
        model.Interval = type is "tap" or "doubletap" or "multitap" ? ParseInt(IntervalBox) : null;
        model.Count = type == "multitap" ? ParseInt(CountBox) : null;
        model.Dx = type == "wheel" ? ParseDouble(DxBox) : null;
        model.Dy = type == "wheel" ? ParseDouble(DyBox) : null;
        model.Pointer = ParseInt(PointerBox);
        model.Sensitivity = type is "lookpad" or "fps" ? ParseDouble(SensitivityBox) : null;
        var supportsInvert = type is "lookpad" or "fps";
        model.InvertY = supportsInvert && InvertYToggle.IsChecked == true ? true : null;

        // Hold/repeat are context-menu toggles now (the inspector no longer carries switch
        // controls); NormalizeForType above drops them when the selected type cannot use them,
        // so ordinary text edits leave the current values untouched.

        EnsureDefaults(model);

        RefreshChoices();
        if (refreshInspector)
        {
            LoadInspector();
        }
        else
        {
            UpdateTypePanels(type);
            RefreshFragment();
        }

        MarkDirty();
        Render();
        UpdateTriggerConflictHint();
        if (status is not null)
        {
            SetStatus(status);
        }
    }

    private void UpdateTypePanels(string? type)
    {
        var normalized = NormalizeEditorType(type);
        var joystick = normalized == "joystick";
        var swipe = normalized == "swipe";
        var lookPad = normalized == "lookpad";
        var fps = normalized == "fps";
        var hold = normalized == "swipe";
        var repeat = normalized == "tap";

        JoystickOptionsPanel.Visibility = joystick ? Visibility.Visible : Visibility.Collapsed;
        HiddenRow.Visibility = Visibility.Visible;
        HoldRow.Visibility = hold ? Visibility.Visible : Visibility.Collapsed;
        RepeatRow.Visibility = repeat ? Visibility.Visible : Visibility.Collapsed;
        TriggerRow.Visibility = joystick ? Visibility.Collapsed : Visibility.Visible;
        // An FPS button now sits on the canvas at `at` (also the camera centre), so its position
        // is editable like any other button.
        var position = !(joystick || swipe || normalized == "macro");
        PositionRow.Visibility = position ? Visibility.Visible : Visibility.Collapsed;
        var box = normalized is "tap" or "doubletap" or "multitap" or
            "fire" or "toggletap" or "wheel";
        BoxRow.Visibility = box ? Visibility.Visible : Visibility.Collapsed;
        PositionSectionTitle.Visibility = position || box ? Visibility.Visible : Visibility.Collapsed;
        GeometryHint.Visibility = normalized is "" or "macro"
            ? Visibility.Collapsed
            : Visibility.Visible;
        FromRow.Visibility = swipe ? Visibility.Visible : Visibility.Collapsed;
        ToRow.Visibility = swipe ? Visibility.Visible : Visibility.Collapsed;
        HoldDurationRow.Visibility = swipe ? Visibility.Visible : Visibility.Collapsed;
        RadiusRow.Visibility = lookPad || fps ? Visibility.Visible : Visibility.Collapsed;
        DurationRow.Visibility = normalized is "tap" or "doubletap" or "multitap" or
            "swipe" or "toggletap"
            ? Visibility.Visible
            : Visibility.Collapsed;
        IntervalRow.Visibility = normalized is "tap" or "doubletap" or "multitap"
            ? Visibility.Visible
            : Visibility.Collapsed;
        CountRow.Visibility = normalized == "multitap" ? Visibility.Visible : Visibility.Collapsed;
        WheelAmountRow.Visibility = normalized == "wheel" ? Visibility.Visible : Visibility.Collapsed;
        PointerRow.Visibility = normalized is "tap" or "doubletap" or "multitap" or
            "swipe" or "lookpad" or "fps" or "fire" or "toggletap"
            ? Visibility.Visible
            : Visibility.Collapsed;
        SensitivityRow.Visibility = lookPad || fps ? Visibility.Visible : Visibility.Collapsed;
        InvertYRow.Visibility = lookPad || fps ? Visibility.Visible : Visibility.Collapsed;
        LookHint.Visibility = fps ? Visibility.Visible : Visibility.Collapsed;

        var cursorAt = ShowsCursorAt(normalized);
        CursorAtRow.Visibility = cursorAt ? Visibility.Visible : Visibility.Collapsed;
        CursorAtHint.Visibility = cursorAt ? Visibility.Visible : Visibility.Collapsed;

        // "公共" rows (name/trigger/position/box) stay visible above; this section only holds the
        // rows that are specific to the selected action type.
        var hasSpecial = joystick || swipe || lookPad || fps || cursorAt || hold || repeat ||
                         DurationRow.Visibility == Visibility.Visible ||
                         IntervalRow.Visibility == Visibility.Visible ||
                         CountRow.Visibility == Visibility.Visible ||
                         WheelAmountRow.Visibility == Visibility.Visible ||
                         PointerRow.Visibility == Visibility.Visible;
        SpecialTitle.Visibility = hasSpecial ? Visibility.Visible : Visibility.Collapsed;

        TypeHint.Text = TypeHintFor(normalized);
        TypeHint.Foreground = ResourceBrush("MutedBrush", Brushes.Gray);
    }

    /// <summary>Types whose <c>cursorAt</c> places the host cursor after leaving FPS mode.</summary>
    private static bool ShowsCursorAt(string? type) =>
        NormalizeEditorType(type) is "toggletap" or "fps";

    /// <summary>
    /// Normalizes a type name for editor comparisons. The JSON canonical name is <c>tapToggle</c>,
    /// while the compiler/runtime use <c>toggletap</c>; normalizing here keeps the editor's
    /// type-specific defaults/panels in sync.
    /// </summary>
    private static string NormalizeEditorType(string? type)
    {
        var value = type?.Trim().ToLowerInvariant() ?? string.Empty;
        return value switch
        {
            "taptoggle" => "toggletap",
            "longpress" => "tap",
            _ => value,
        };
    }

    /// <summary>
    /// Rewrites the retired longPress type to a tap so the editor and the saved file only use the
    /// current types. The configured duration is kept (650 ms is the old implicit default).
    /// </summary>
    private static void NormalizeRetiredType(KeymapBinding binding)
    {
        if (!string.Equals(binding.Type?.Trim(), "longPress", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        binding.Type = "tap";
        binding.Duration ??= 650;
    }

    private void RefreshFragment()
    {
        if (_selected is null || FragmentBox.IsKeyboardFocusWithin)
        {
            return;
        }

        FragmentBox.Text = JsonSerializer.Serialize(_selected, KeymapWriter.Options);
    }

    private bool TryReadPoint(TextBox xBox, TextBox yBox, out double[]? point)
    {
        point = null;
        var xText = xBox.Text.Trim();
        var yText = yBox.Text.Trim();
        if (xText.Length == 0 && yText.Length == 0)
        {
            return true;
        }

        if (!TryParseFinite(xText, out var x) || !TryParseFinite(yText, out var y))
        {
            // A partially typed string keeps the previous point instead of making the marker
            // disappear on every keystroke.
            return false;
        }

        point = KeymapCanvasCoordinates.ToProfile(
            _profile,
            new KeymapPoint(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1)));
        return true;
    }

    private bool TryReadRadius(TextBox xBox, TextBox yBox, out double[]? radius)
    {
        radius = null;
        var xText = xBox.Text.Trim();
        var yText = yBox.Text.Trim();
        if (xText.Length == 0 && yText.Length == 0)
        {
            return true;
        }

        var hasX = TryParseFinite(xText, out var x);
        var hasY = TryParseFinite(yText, out var y);
        if ((!hasX && xText.Length > 0) || (!hasY && yText.Length > 0))
        {
            return false;
        }

        if (!hasX)
        {
            x = y;
        }

        if (!hasY)
        {
            y = x;
        }

        radius = KeymapCanvasCoordinates.ToProfile(
            _profile,
            new KeymapPoint(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1)));
        return true;
    }

    private static bool TryParseFinite(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value);

    private static void NormalizeForType(KeymapBinding model, string type)
    {
        if (type != "joystick")
        {
            model.Directions = null;
            model.Strength = null;
            model.StrengthJitter = null;
            model.BoostKey = null;
            model.Smoothing = null;
        }
        else
        {
            model.Key = null;
            model.Keys = null;
            model.AndroidKey = null;
        }

        if (type != "fps")
        {
            model.LookMode = null;
        }

        if (type is not ("fps" or "lookpad"))
        {
            model.InvertY = null;
        }

        if (!ShowsCursorAt(type))
        {
            // cursorAt is only meaningful for fps/tapToggle (it is the host cursor position after
            // leaving FPS); drop it when switching to another type so the file stays clean.
            model.CursorAt = null;
        }

        if (type == "swipe")
        {
            model.At = null;
        }
        else
        {
            model.From = null;
            model.To = null;
            model.HoldDuration = null;
        }

        // `radius` is only meaningful for the ring types; clear it when switching to another type
        // so the JSON does not keep a lookPad/FPS range on a tap button.
        if (type is not ("joystick" or "lookpad" or "fps"))
        {
            model.Radius = null;
        }

        // Hold only makes sense for a swipe; clear stale values when switching to another type
        // so the JSON stays clean (a tap always waits for its trigger).
        if (type != "swipe")
        {
            model.Hold = null;
        }

        if (type != "tap")
        {
            model.Repeat = null;
        }

        if (type != "multitap")
        {
            model.Count = null;
        }

        if (type != "wheel")
        {
            model.Dx = null;
            model.Dy = null;
        }

        if (type is not ("lookpad" or "fps"))
        {
            model.Sensitivity = null;
        }
    }

    /// <summary>Changes the selected action type from the marker context menu.</summary>
    private void ChangeType(string type)
    {
        if (!_opened || _selected is null || string.IsNullOrWhiteSpace(type))
        {
            return;
        }

        var normalized = NormalizeEditorType(type);
        if (NormalizeEditorType(_selected.Type) == normalized)
        {
            return;
        }

        _selected.Type = type;
        NormalizeForType(_selected, normalized);
        EnsureDefaults(_selected);
        RefreshChoices();
        LoadInspector();
        MarkDirty();
        Render();
        SetStatus("已切换类型：" + TypeLabel(type) + "（即时生效）");
    }

    /// <summary>Sets a swipe's “hold until release” from the marker context menu or inspector.</summary>
    private void SetHold(bool value)
    {
        if (!_opened || _selected is null)
        {
            return;
        }

        var normalized = NormalizeEditorType(_selected.Type);
        if (normalized != "swipe")
        {
            SetStatus(TypeLabel(_selected.Type) + " 不支持“按住”");
            return;
        }

        _selected.Hold = value ? null : false;

        if (_markerHoldItem is not null)
        {
            _markerHoldItem.IsChecked = _selected.Hold != false;
        }

        if (_markerRepeatItem is not null)
        {
            _markerRepeatItem.IsChecked = _selected.Repeat == true;
        }

        LoadInspector();
        MarkDirty();
        Render();
        SetStatus(value ? "已启用“按住直到松开”" : "已关闭“按住直到松开”");
    }

    /// <summary>Sets tap rapid-fire from the marker context menu.</summary>
    private void SetRepeat(bool value)
    {
        if (!_opened || _selected is null)
        {
            return;
        }

        if (NormalizeEditorType(_selected.Type) != "tap")
        {
            SetStatus(TypeLabel(_selected.Type) + " 不支持“连发”");
            return;
        }

        _selected.Repeat = value ? true : null;

        if (_markerRepeatItem is not null)
        {
            _markerRepeatItem.IsChecked = _selected.Repeat == true;
        }

        LoadInspector();
        MarkDirty();
        Render();
        SetStatus(value ? "已启用“按住连发”" : "已关闭“按住连发”");
    }

    private void OnApplyFragmentClick(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
        {
            return;
        }

        KeymapBinding? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<KeymapBinding>(FragmentBox.Text, KeymapParser.Options);
        }
        catch (JsonException ex)
        {
            ShowMessage("片段 JSON 无效：\n" + ex.Message, "键位编辑",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (parsed is null)
        {
            ShowMessage("片段 JSON 为空。", "键位编辑",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var index = _bindings.IndexOf(_selected);
        if (index < 0)
        {
            return;
        }

        NormalizeRetiredType(parsed);
        _bindings[index] = parsed;
        _profile.Bindings = _bindings;
        _selected = parsed;
        RefreshChoices();
        LoadInspector();
        MarkDirty();
        Render();
        SetStatus("已应用高级 JSON 片段并即时生效");
    }

    private void OnCaptureKeyClick(object sender, RoutedEventArgs e) => ToggleCapture(KeyCaptureTarget.Trigger);

    private void OnCaptureBoostKeyClick(object sender, RoutedEventArgs e) => ToggleCapture(KeyCaptureTarget.Boost);

    private void OnCaptureDirectionClick(object sender, RoutedEventArgs e)
    {
        var target = ((sender as FrameworkElement)?.Tag as string) switch
        {
            "up" => KeyCaptureTarget.DirectionUp,
            "down" => KeyCaptureTarget.DirectionDown,
            "left" => KeyCaptureTarget.DirectionLeft,
            "right" => KeyCaptureTarget.DirectionRight,
            _ => KeyCaptureTarget.Trigger,
        };
        ToggleCapture(target);
    }

    private void ToggleCapture(KeyCaptureTarget target)
    {
        if (_selected is null)
        {
            return;
        }

        if (_capturingKey)
        {
            var deleteNew = _captureTarget == target && _captureNewBinding is not null;
            CancelKeyCapture(deletePendingNewBinding: deleteNew);
            return;
        }

        BeginKeyCapture(isNewBinding: false, target: target);
    }

    private void BeginKeyCapture(bool isNewBinding, KeyCaptureTarget target = KeyCaptureTarget.Trigger)
    {
        if (_selected is null)
        {
            return;
        }

        _capturingKey = true;
        _captureTarget = target;
        _captureNewBinding = isNewBinding && target == KeyCaptureTarget.Trigger ? _selected : null;
        TriggerConflictText.Visibility = Visibility.Collapsed;
        RecordingText.Text = target switch
        {
            KeyCaptureTarget.Trigger when isNewBinding => "新按钮 · 按下触发键完成绑定 · Esc 取消并删除",
            KeyCaptureTarget.Trigger => "正在录制触发键 · 按下键盘或鼠标键 · Esc 退出",
            KeyCaptureTarget.Boost => "正在录制 Boost 键 · 仅键盘 · Esc 取消",
            _ => "正在录制摇杆方向键 · 仅键盘 · Esc 取消",
        };
        RecordingBanner.Visibility = Visibility.Visible;
        _captureButton = CaptureButtonFor(target);
        _capturePicker = PickerFor(target);
        if (_captureButton is not null)
        {
            _captureButton.Content = "按键…";
        }

        FocusEditorWindow();
        BeginCaptureInputHook();
        _capturePicker?.FocusEditor();
        _capturePicker?.SelectAll();
        SetStatus(target switch
        {
            KeyCaptureTarget.Trigger when isNewBinding =>
                "新按钮：请按一个键盘键或鼠标键完成绑定（Esc 取消并删除）",
            KeyCaptureTarget.Trigger =>
                "请按一个键盘键或鼠标键（Esc 退出录制；也可从下拉框选择）",
            KeyCaptureTarget.Boost =>
                "请按一个键盘键作为 BoostKey（仅键盘；Esc 取消，留空=关闭）",
            _ => "请按一个键盘键作为摇杆方向键（仅键盘；Esc 取消）",
        });
    }

    private void FinishKeyCapture()
    {
        var wasNew = _captureNewBinding is not null;
        var target = _captureTarget;
        _capturingKey = false;
        _captureNewBinding = null;
        EndCaptureInputHook();
        ResetCaptureButtons();

        UpdateTriggerConflictHint();
        SetStatus(wasNew
            ? "已录制触发键；新按钮已加入，可继续调整位置/属性"
            : target switch
            {
                KeyCaptureTarget.Boost => "已录制 BoostKey 并即时生效",
                KeyCaptureTarget.Trigger => "已录制触发键并即时生效",
                _ => "已录制方向键并即时生效",
            });
    }

    private void CancelKeyCapture(bool deletePendingNewBinding = false)
    {
        var pending = _captureNewBinding;
        _capturingKey = false;
        _captureNewBinding = null;
        EndCaptureInputHook();
        ResetCaptureButtons();

        UpdateTriggerConflictHint();
        if (deletePendingNewBinding && pending is not null)
        {
            RemovePendingNewBinding(pending);
            SetStatus("已取消录制并删除新按钮");
            return;
        }

        SetStatus(pending is null
            ? "已退出录制（原按键保持不变）"
            : "已取消录制；新按钮尚未绑定触发键，可再次点击“录制”");
    }

    private void ResetCaptureButtons()
    {
        foreach (var button in CaptureButtons())
        {
            button.Content = "录制";
        }

        _captureButton = null;
        _capturePicker = null;
        if (RecordingBanner is not null)
        {
            RecordingBanner.Visibility = Visibility.Collapsed;
        }
    }

    private IEnumerable<Button> CaptureButtons()
    {
        yield return CaptureKeyButton;
        yield return CaptureBoostKeyButton;
        yield return CaptureDirectionUpButton;
        yield return CaptureDirectionDownButton;
        yield return CaptureDirectionLeftButton;
        yield return CaptureDirectionRightButton;
    }

    private Button? CaptureButtonFor(KeyCaptureTarget target) => target switch
    {
        KeyCaptureTarget.Trigger => CaptureKeyButton,
        KeyCaptureTarget.Boost => CaptureBoostKeyButton,
        KeyCaptureTarget.DirectionUp => CaptureDirectionUpButton,
        KeyCaptureTarget.DirectionDown => CaptureDirectionDownButton,
        KeyCaptureTarget.DirectionLeft => CaptureDirectionLeftButton,
        KeyCaptureTarget.DirectionRight => CaptureDirectionRightButton,
        _ => null,
    };

    private KeyPicker? PickerFor(KeyCaptureTarget target) => target switch
    {
        KeyCaptureTarget.Trigger => KeyBox,
        KeyCaptureTarget.Boost => BoostKeyBox,
        KeyCaptureTarget.DirectionUp => DirectionUpBox,
        KeyCaptureTarget.DirectionDown => DirectionDownBox,
        KeyCaptureTarget.DirectionLeft => DirectionLeftBox,
        KeyCaptureTarget.DirectionRight => DirectionRightBox,
        _ => null,
    };

    private IEnumerable<(KeyCaptureTarget Target, KeyPicker Picker)> DirectionPickers()
    {
        yield return (KeyCaptureTarget.DirectionUp, DirectionUpBox);
        yield return (KeyCaptureTarget.DirectionDown, DirectionDownBox);
        yield return (KeyCaptureTarget.DirectionLeft, DirectionLeftBox);
        yield return (KeyCaptureTarget.DirectionRight, DirectionRightBox);
    }

    private void RemovePendingNewBinding(KeymapBinding binding)
    {
        var index = _bindings.IndexOf(binding);
        if (index < 0)
        {
            return;
        }

        _bindings.RemoveAt(index);
        _profile.Bindings = _bindings;
        _selected = _bindings.Count == 0
            ? null
            : _bindings[Math.Clamp(index, 0, _bindings.Count - 1)];
        _dirty = _dirtyBeforeNewBinding;
        RefreshChoices();
        LoadInspector();
        UpdateChrome();
        Render();
        ProfileChanged?.Invoke(_profile);
    }

    /// <summary>
    /// Shows an immediate conflict when a recorded key is already used by another button in the
    /// same when scope. The trigger is not written; recording stays active for another key.
    /// </summary>
    private void ShowTriggerConflict(string name, IReadOnlyList<KeymapTriggerConflict> conflicts)
    {
        var labels = string.Join("、", conflicts.Select(conflict =>
            $"「{BindingTitle(conflict.Binding)}」({string.Join("/", conflict.Triggers)})"));
        var caption = KeymapKeyCaption.ForTrigger(name);
        var escape = _captureNewBinding is not null ? "取消并删除新按钮" : "退出录制";
        TriggerConflictText.Text =
            $"冲突：{caption} 已被 {labels} 使用（相同层/条件），未写入。请换一个键，或按 Esc {escape}。";
        TriggerConflictText.Visibility = Visibility.Visible;
        SetStatus($"触发键冲突：{caption} 已被 {labels} 使用");
    }

    /// <summary>
    /// Live duplicate hint for manually typed/picked triggers and joystick keys. Recording conflicts
    /// block first; these hints are non-blocking and let the user fix the intermediate state before
    /// saving (the compiler is still the final authority).
    /// </summary>
    private void UpdateTriggerConflictHint()
    {
        if (TriggerConflictText is null)
        {
            return;
        }

        if (!_opened || _selected is null || _capturingKey)
        {
            if (!_capturingKey)
            {
                TriggerConflictText.Visibility = Visibility.Collapsed;
            }

            return;
        }

        var messages = new List<string>();
        var conflicts = KeymapTriggerConflicts.Find(_bindings, _selected);
        if (conflicts.Count > 0)
        {
            var labels = string.Join("、", conflicts.Select(conflict =>
                $"「{BindingTitle(conflict.Binding)}」({string.Join("/", conflict.Triggers)})"));
            messages.Add($"触发键已被 {labels} 使用（相同层/条件），保存前请修改。");
        }

        if (NormalizeEditorType(_selected.Type) == "joystick")
        {
            messages.AddRange(FindJoystickKeyDuplicates(_selected));
        }

        if (messages.Count == 0)
        {
            TriggerConflictText.Visibility = Visibility.Collapsed;
            return;
        }

        TriggerConflictText.Text = string.Join('\n', messages.Distinct(StringComparer.Ordinal));
        TriggerConflictText.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Duplicate direction/boost keys inside one joystick (typing/picking them does not go through the
    /// recording conflict path, so report it on every inspector sync).
    /// </summary>
    private static IEnumerable<string> FindJoystickKeyDuplicates(KeymapBinding binding)
    {
        var entries = new List<(string Label, string Key)>();
        if (binding.Directions is { Count: > 0 } directions)
        {
            foreach (var (direction, label) in new[] { ("up", "上"), ("down", "下"), ("left", "左"), ("right", "右") })
            {
                if (directions.TryGetValue(direction, out var value) && !string.IsNullOrWhiteSpace(value))
                {
                    entries.Add((label, value.Trim()));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(binding.BoostKey))
        {
            entries.Add(("BoostKey", binding.BoostKey.Trim()));
        }

        for (var i = 0; i < entries.Count; i++)
        {
            for (var j = i + 1; j < entries.Count; j++)
            {
                if (KeyCatalog.SameKey(entries[i].Key, entries[j].Key))
                {
                    yield return $"摇杆按键重复：{entries[i].Label}={entries[i].Key} 与 " +
                                 $"{entries[j].Label}={entries[j].Key}（保存前请修改）。";
                }
            }
        }
    }

    /// <summary>
    /// While recording, listen at the application InputManager level. The editor window and the
    /// mirror window are separate HWNDs, so the key event may never reach this UserControl's
    /// PreviewKeyDown (or the window's) depending on which HWND owns focus.
    /// </summary>
    private void BeginCaptureInputHook()
    {
        if (_captureInputHook)
        {
            return;
        }

        InputManager.Current.PreProcessInput += OnCapturePreProcessInput;
        _captureInputHook = true;
        SuspendImeForCapture();
    }

    private void EndCaptureInputHook()
    {
        if (!_captureInputHook)
        {
            return;
        }

        InputManager.Current.PreProcessInput -= OnCapturePreProcessInput;
        _captureInputHook = false;
        ResumeImeAfterCapture();
    }

    /// <summary>
    /// Trigger recording must see the physical key even when a Chinese/Japanese/Korean IME is
    /// active in the editor window. The window has its own HWND, so its IME context is detached
    /// for the duration of recording and restored afterwards (Name/Comment text boxes keep IME).
    /// </summary>
    private void SuspendImeForCapture()
    {
        if (_imeSuspendedHwnd != IntPtr.Zero)
        {
            return;
        }

        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            // Save the exact HIMC so the editor's Name/Comment boxes get their IME back after
            // recording; IACE_DEFAULT alone does not recreate it until the window is re-focused.
            _imeSuspendedHwnd = source.Handle;
            _savedImeContext = ImeInterop.DetachForWindow(source.Handle);

            // Keep focus on the editor so the next key arrives here, not in a hidden window.
            FocusEditor();
        }
    }

    private void ResumeImeAfterCapture()
    {
        if (_imeSuspendedHwnd == IntPtr.Zero)
        {
            return;
        }

        ImeInterop.AttachForWindow(_imeSuspendedHwnd, _savedImeContext);
        _imeSuspendedHwnd = IntPtr.Zero;
        _savedImeContext = IntPtr.Zero;
    }

    private void OnCapturePreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (!_capturingKey || e.StagingItem.Input is not KeyEventArgs { IsDown: true } key)
        {
            return;
        }

        if (TryCaptureKey(key))
        {
            e.Cancel();
        }
    }

    private void SetPointBoxes(double[]? point, TextBox x, TextBox y)
    {
        var normalized = KeymapCanvasCoordinates.ToNormalized(_profile, point);
        x.Text = normalized is null ? string.Empty : Format(normalized.Value.X);
        y.Text = normalized is null ? string.Empty : Format(normalized.Value.Y);
    }

    private static int? ParseInt(TextBox box) =>
        int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static double? ParseDouble(TextBox box) =>
        double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
        double.IsFinite(value)
            ? value
            : null;

    private static string FormatNullable(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatNullable(double? value) =>
        value is null ? string.Empty : value.Value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void SetTrigger(KeymapBinding binding, string text)
    {
        var parts = text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            binding.Key = null;
            binding.Keys = null;
        }
        else if (parts.Length == 1)
        {
            binding.Key = parts[0];
            binding.Keys = null;
        }
        else
        {
            binding.Key = null;
            binding.Keys = [.. parts];
        }
    }

    private static string TriggerText(KeymapBinding binding)
    {
        if (binding.Keys is { Count: > 0 })
        {
            return string.Join(", ", binding.Keys);
        }

        return binding.Key ?? string.Empty;
    }

    /// <summary>Fills the four direction pickers (null/empty clears them).</summary>
    private void SetDirectionBoxes(Dictionary<string, string>? directions)
    {
        DirectionUpBox.Text = DirectionValue(directions, "up");
        DirectionDownBox.Text = DirectionValue(directions, "down");
        DirectionLeftBox.Text = DirectionValue(directions, "left");
        DirectionRightBox.Text = DirectionValue(directions, "right");
    }

    private static string DirectionValue(Dictionary<string, string>? directions, string key) =>
        directions is not null && directions.TryGetValue(key, out var value) ? value : string.Empty;

    /// <summary>Reads the joystick directions from the four pickers (empty fields are omitted).</summary>
    private Dictionary<string, string>? ReadDirections()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Add(string direction, string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                result[direction] = text.Trim();
            }
        }

        Add("up", DirectionUpBox.Text);
        Add("down", DirectionDownBox.Text);
        Add("left", DirectionLeftBox.Text);
        Add("right", DirectionRightBox.Text);
        return result.Count == 0 ? null : result;
    }

    private static void EnsureDefaults(KeymapBinding binding)
    {
        var type = NormalizeEditorType(binding.Type);
        switch (type)
        {
            case "joystick":
                binding.At ??= [0.15, 0.8];
                binding.Radius ??= [0.10, 0.10];
                binding.Strength ??= 1.0;
                binding.Directions ??= new Dictionary<string, string>
                {
                    ["up"] = "KeyW",
                    ["down"] = "KeyS",
                    ["left"] = "KeyA",
                    ["right"] = "KeyD",
                };
                break;
            case "swipe":
                binding.From ??= [0.5, 0.7];
                binding.To ??= [0.5, 0.3];
                binding.Duration ??= 200;
                break;
            case "fire":
                binding.At ??= [0.8, 0.7];
                break;
            case "lookpad":
                binding.At ??= [0.8, 0.3];
                binding.Radius ??= [0.08, 0.08];
                binding.Hold ??= true;
                break;
            case "fps":
                // at is the camera centre and the button position. An old profile without a look
                // used the default camera centre (0.5/0.5); cursorAt only placed the host cursor
                // after leaving FPS, so it must not silently move the camera centre.
                binding.At ??= [0.5, 0.5];
                binding.Radius ??= [0.20, 0.26];
                break;
            case "toggletap":
                binding.At ??= [0.9, 0.1];
                break;
            case "wheel":
                binding.Dx ??= 0;
                binding.Dy ??= 1;
                break;
            case "macro":
                binding.Steps ??= JsonSerializer.SerializeToElement(new[]
                {
                    new { type = "tap", at = new[] { 0.5, 0.5 }, duration = 50 },
                });
                break;
        }

        if (type is "tap" or "doubletap" or "multitap" or "fire" or "toggletap" or "lookpad")
        {
            binding.At ??= [0.5, 0.5];
        }
    }

    private void ResetTypeOptions()
    {
        _types.Clear();
        _types.AddRange(CreateTypeOptions());
    }

    private static List<TypeOption> CreateTypeOptions() =>
    [
        new("tap", "点击 tap"),
        new("doubleTap", "双击 doubleTap"),
        new("multiTap", "连点 multiTap"),
        new("swipe", "滑动 swipe"),
        new("joystick", "摇杆 joystick"),
        new("fire", "开火 + 视角 fire（需 FPS）"),
        new("lookPad", "小眼睛 lookPad（需 FPS）"),
        new("fps", "FPS 视角 fps"),
        new("tapToggle", "背包 / 地图 tapToggle"),
        new("wheel", "滚轮 wheel"),
        new("macro", "宏 macro"),
    ];

    private static string TypeLabel(string? type) => NormalizeEditorType(type) switch
    {
        "tap" => "点击",
        "doubletap" => "双击",
        "multitap" => "连点",
        "swipe" => "滑动",
        "joystick" => "摇杆",
        "fire" => "开火 + 视角(FPS)",
        "lookpad" => "小眼睛",
        "fps" => "FPS 视角",
        "toggletap" => "背包 / 地图",
        "key" => "安卓按键",
        "text" => "发送文本",
        "wheel" => "滚轮",
        "macro" => "宏",
        _ => type ?? "按钮",
    };

    /// <summary>Short explanation shown under the read-only type badge.</summary>
    private static string TypeHintFor(string? type) => NormalizeEditorType(type) switch
    {
        "tap" => "单击：按下即按住触摸，松开触发键时抬起；长按就是按住不放。开启连发后，按住期间按“持续时间”和“间隔”重复点按。",
        "doubletap" => "双击：按下时完成一次点击，松开后再补一次点击。",
        "multitap" => "连点：按下后连续点击“连点次数”次（默认 2），间隔由下方设置。",
        "swipe" => "滑动：从起点滑到终点；默认到达终点后继续按住，松手才抬起；“按下停留”大于 0 时先按住再滑。选中后拖动白色起点/终点手柄即可修改目标位置。",
        "joystick" => "摇杆：四个方向键共用一个手指；拖动圆角改半径，方向键在下方设置。",
        "fire" => "开火 + 视角：只在 FPS 模式中生效；按下时额外占用一个开火手指。",
        "lookpad" => "小眼睛：只在 FPS 模式中生效；按住后鼠标相对位移拖动手指，碰到半径边缘会停住（不会抬指）。灵敏度/反转垂直视角只作用于该按钮；圆环只表示 Clamp 范围，编辑时只有键帽本体可选中。",
        "fps" => "FPS：进入/退出视角模式。at 是相机中心，也是按钮位置；radius 是视角范围（默认 recenter）。灵敏度/反转垂直视角只作用于该按钮；拖动键帽移动，拖动手柄缩放；cursorAt 是退出后宿主鼠标位置。",
        "toggletap" => "背包/地图：先点击，再切换 FPS；退出时光标落到 cursorAt。",
        "wheel" => "滚轮：在 at 位置按“滚动量”滚动；dx/dy 留空时取 0 / 1。",
        "macro" => "宏：按顺序执行 JSON 步骤（tap/swipe/key/text/wheel/macro）。",
        _ => string.Empty,
    };


    private void UpdateChrome()
    {
        var name = string.IsNullOrWhiteSpace(_profile.Name) ? "未命名" : _profile.Name;
        ProfileText.Text = _path is null
            ? $"{name} · 尚未保存"
            : $"{name} · {Path.GetFileName(_path)}";
        DirtyText.Text = _dirty ? "未保存" : "已保存";
        DirtyText.Foreground = _dirty
            ? ResourceBrush("WarningBrush", Brushes.Orange)
            : ResourceBrush("MutedBrush", Brushes.Gray);
        DirtyBadge.Background = _dirty
            ? ResourceBrush("WarningSoftBrush", Brushes.DarkGoldenrod)
            : ResourceBrush("PanelRaisedBrush", Brushes.DimGray);
        DirtyBadge.BorderBrush = _dirty
            ? ResourceBrush("BorderStrongBrush", Brushes.Gray)
            : ResourceBrush("BorderBrush", Brushes.DimGray);
        DirtyText.ToolTip = _dirty
            ? "修改只在内存工作副本中；点“保存并应用”后才写回原文件"
            : "当前工作副本已写回文件";
        BindingCountText.Text = _bindings.Count.ToString(CultureInfo.InvariantCulture);
        CanvasSizeText.Text = $"{_videoSize.Width}×{_videoSize.Height}";
        SyncRandomOffsetToggle();
        StatusText.Text = _lastStatus;
        UpdatePanelToggleVisuals();
    }

    /// <summary>Mirrors the profile-level randomOffset flag without re-entering the toggle handler.</summary>
    private void SyncRandomOffsetToggle()
    {
        if (RandomOffsetToggle is null)
        {
            return;
        }

        _syncingRandomOffset = true;
        try
        {
            RandomOffsetToggle.IsChecked = _profile.RandomOffset;
        }
        finally
        {
            _syncingRandomOffset = false;
        }
    }

    private void OnRandomOffsetToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingRandomOffset || !_opened)
        {
            return;
        }

        _profile.RandomOffset = RandomOffsetToggle.IsChecked == true;
        MarkDirty();
        SetStatus(_profile.RandomOffset
            ? "已开启拟人随机：触摸落点与时长会轻微浮动"
            : "已关闭拟人随机：触摸落点与时长固定，便于复现");
    }

    private Brush ResourceBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private Window? OwnerWindow => DialogOwner ?? Window.GetWindow(this) ?? Application.Current?.MainWindow;

    private void ShowMessage(string text, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        var owner = OwnerWindow;
        WithDialog(() =>
        {
            if (owner is null)
            {
                MessageBox.Show(text, title, buttons, image);
            }
            else
            {
                MessageBox.Show(owner, text, title, buttons, image);
            }
        });
    }

    private MessageBoxResult Ask(string text, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        var owner = OwnerWindow;
        return WithDialog(() => owner is null
            ? MessageBox.Show(text, title, buttons, image)
            : MessageBox.Show(owner, text, title, buttons, image));
    }

    /// <summary>
    /// Runs one modal dialog with the editor window temporarily hidden. A topmost HWND would cover
    /// MessageBox/SaveFileDialog, so restoring it afterwards keeps the editor usable while still
    /// letting the confirmation buttons receive clicks.
    /// </summary>
    private void WithDialog(Action show)
    {
        DialogOpening?.Invoke(this, EventArgs.Empty);
        try
        {
            show();
        }
        finally
        {
            DialogClosed?.Invoke(this, EventArgs.Empty);
        }
    }

    private T WithDialog<T>(Func<T> show)
    {
        DialogOpening?.Invoke(this, EventArgs.Empty);
        try
        {
            return show();
        }
        finally
        {
            DialogClosed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void MarkDirty()
    {
        if (!_opened)
        {
            return;
        }

        _profile.Bindings = _bindings;
        _dirty = true;
        UpdateChrome();
        ProfileChanged?.Invoke(_profile);
    }

    private void SetStatus(string message)
    {
        _lastStatus = message;
        if (StatusText is not null)
        {
            StatusText.Text = message;
        }
    }

    private static KeymapProfile NewProfile() => new()
    {
        Version = KeymapProfile.CurrentVersion,
        Name = "新建键位",
        Canvas = new KeymapCanvas { Mode = "normalized" },
        RandomOffset = true,
        RandomOffsetPixels = 4,
        Bindings = [],
    };

    /// <summary>
    /// Deep-copies the loaded DTO so the editor never mutates the object it read from disk. This is
    /// the "dump a working copy" guarantee: only <see cref="Save"/> writes the original file back.
    /// </summary>
    private static KeymapProfile CloneProfile(KeymapProfile source)
    {
        try
        {
            var json = KeymapWriter.Serialize(source);
            return KeymapLoader.LoadJson(json, "<editor>").Profile ?? source;
        }
        catch (Exception)
        {
            // Serialization is only a defensive copy; a failure should not block editing.
            return source;
        }
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private sealed record BindingChoice(
        KeymapBinding Binding,
        int Number,
        string Title,
        string Meta,
        string Caption,
        Brush Accent)
    {
        public string Label => $"{Number}. {Title}";

        public override string ToString() => Label;
    }

    private sealed record TypeOption(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record Marker(
        KeymapBinding Binding,
        Rect Bounds,
        MarkerMode Mode,
        bool Resizable)
    {
        public Point Start { get; init; }

        public Point End { get; init; }

        public bool HasEnd { get; init; }

        /// <summary>Only show the four corner resize handles (circle/square markers).</summary>
        public bool CornerHandlesOnly { get; init; }
    }

    private sealed record EditHandle(KeymapBinding Binding, ResizeHandleKind Kind);

    private enum MarkerMode
    {
        Button,
        Ring,
        Swipe,
    }

    private enum DragMode
    {
        None,
        Move,
        Resize,
        Endpoint,
        /// <summary>Dragging the orange cursorAt bubble (updates cursorAt, not at).</summary>
        Cursor,
    }

    /// <summary>Which inspector field the next recorded key is written to (M6.10).</summary>
    private enum KeyCaptureTarget
    {
        Trigger,
        Boost,
        DirectionUp,
        DirectionDown,
        DirectionLeft,
        DirectionRight,
    }

    private enum ResizeHandleKind
    {
        NorthWest,
        North,
        NorthEast,
        East,
        SouthEast,
        South,
        SouthWest,
        West,
        EndpointStart,
        EndpointEnd,
    }
}
