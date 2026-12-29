using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Joruvo.App.Interop;
using Joruvo.Core.Updates;
using Joruvo.Keymap;

namespace Joruvo.App;

/// <summary>
/// Settings page for the scrcpy server options and a few local playback settings. Edits are
/// applied only after "保存" and take effect on the next mirror session.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly App _app;
    private readonly bool _sessionActive;
    private bool _loading;
    private bool _fadePlayed;
    private bool _sectionNavReady;
    private bool _syncingSectionNav;
    private bool _checkingUpdate;
    private UpdateCheckResult? _lastUpdateResult;

    public SettingsWindow(AppSettings settings, bool sessionActive = false)
    {
        InitializeComponent();
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _app = (App)Application.Current;
        _sessionActive = sessionActive;
        SessionHint.Visibility = sessionActive ? Visibility.Visible : Visibility.Collapsed;
        ApplyNowToggle.Visibility = sessionActive ? Visibility.Visible : Visibility.Collapsed;
        ClampToWorkArea();
    }

    /// <summary>True when the user asked to apply compatible changes to the running mirror.</summary>
    public bool ApplyNow { get; private set; }

    /// <summary>Keep the page usable on 1366×768 / 1280×720 laptops.</summary>
    private void ClampToWorkArea()
    {
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(480, work.Width - 32));
        Height = Math.Min(Height, Math.Max(480, work.Height - 32));
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowTheme.Apply(this);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_fadePlayed)
        {
            _fadePlayed = true;
            Opacity = 0;
            BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                });
        }

        PopulateOptions();
        ApplyToForm(_settings.Mirror);
        foreach (var box in new[]
                 {
                     MaxSizeBox, MaxFpsBox, BitrateBox, AudioCodecBox, AudioSourceBox,
                     AudioBitrateBox, AudioBufferBox, VolumeBox, KeymapTransparencyBox, TunnelBox, DecodeBox, RendererBox,
                     TouchInjectionBox,
                 })
        {
            box.SelectionChanged += OnOptionChanged;
        }

        FooterHint.Text = _sessionActive
            ? $"设置保存在 {AppSettings.FilePath} · 本地音频/输入保存后立即生效"
            : $"设置保存在 {AppSettings.FilePath} · 下次投屏生效";
        FooterHint.ToolTip = AppSettings.FilePath;
        KeymapDirectoryHint.Text =
            "留空使用默认目录： " + AppPaths.KeymapsDirectory +
            "（打开设置或首次投屏时从程序目录复制示例配置）；也可用“浏览…”直接选 JSON 文件";
        UpdateAudioDependencies();
        UpdateControlDependencies();
        UpdateCodecHint();
        UpdateEffectiveHint();

        CurrentVersionText.Text = AppVersion.Display;
        SelectOption(
            UpdateChannelBox,
            _settings.Update.Channel,
            DescribeUpdateChannel(_settings.Update.Channel));
        UpdateAutoCheckToggle.IsChecked = _settings.Update.AutoCheck;
        _lastUpdateResult = _app.LastUpdateResult ?? _app.GetCachedUpdateResult();
        RefreshUpdateStatus();

        _sectionNavReady = true;
    }

    /// <summary>
    /// Settings is a long, single-scroll document with a persistent section index. Selecting an
    /// index item scrolls that card to the top; scrolling manually keeps the index selection in
    /// sync via <see cref="OnBodyScrollChanged"/>.
    /// </summary>
    private void OnSectionNavChecked(object sender, RoutedEventArgs e)
    {
        if (!_sectionNavReady || _syncingSectionNav ||
            sender is not RadioButton { Tag: string cardName } ||
            FindName(cardName) is not FrameworkElement card)
        {
            return;
        }

        var offset = card.TranslatePoint(new Point(0, 0), SettingsStack).Y;
        BodyScroll.ScrollToVerticalOffset(Math.Max(0, offset - 2));
    }

    private void OnBodyScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_sectionNavReady || _syncingSectionNav || e.VerticalChange == 0)
        {
            return;
        }

        RadioButton? active = null;
        foreach (var nav in SectionNav.Children.OfType<RadioButton>())
        {
            if (nav.Tag is not string name || FindName(name) is not FrameworkElement card)
            {
                continue;
            }

            var top = card.TranslatePoint(new Point(0, 0), SettingsStack).Y;
            if (top <= BodyScroll.VerticalOffset + 12)
            {
                active = nav;
            }
            else
            {
                break;
            }
        }

        // At the end of the document the final card may never reach the top; select it explicitly.
        if (BodyScroll.ScrollableHeight - BodyScroll.VerticalOffset < 2 &&
            SectionNav.Children.OfType<RadioButton>().LastOrDefault() is { } last)
        {
            active = last;
        }

        if (active is null || active.IsChecked == true)
        {
            return;
        }

        _syncingSectionNav = true;
        try
        {
            active.IsChecked = true;
        }
        finally
        {
            _syncingSectionNav = false;
        }
    }

    private void OnOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            UpdateEffectiveHint();
        }
    }

    private void PopulateOptions()
    {
        MaxSizeBox.Items.Clear();
        AddOption(MaxSizeBox, 0, "原始分辨率（设备默认）");
        AddOption(MaxSizeBox, 2560, "最长边 2560 px（2K）");
        AddOption(MaxSizeBox, 1920, "最长边 1920 px（1080p 档，推荐）");
        AddOption(MaxSizeBox, 1600, "最长边 1600 px");
        AddOption(MaxSizeBox, 1440, "最长边 1440 px");
        AddOption(MaxSizeBox, 1280, "最长边 1280 px（720p 档）");
        AddOption(MaxSizeBox, 1080, "最长边 1080 px");
        AddOption(MaxSizeBox, 720, "最长边 720 px（省流量）");

        MaxFpsBox.Items.Clear();
        AddOption(MaxFpsBox, 30.0, "30 fps");
        AddOption(MaxFpsBox, 60.0, "60 fps（推荐）");
        AddOption(MaxFpsBox, 90.0, "90 fps");
        AddOption(MaxFpsBox, 120.0, "120 fps");
        AddOption(MaxFpsBox, 144.0, "144 fps");
        AddOption(MaxFpsBox, 0.0, "不限（由内容和设备决定）");

        BitrateBox.Items.Clear();
        AddOption(BitrateBox, 2_000_000, "2 Mbps（省流量）");
        AddOption(BitrateBox, 4_000_000, "4 Mbps");
        AddOption(BitrateBox, 6_000_000, "6 Mbps");
        AddOption(BitrateBox, 8_000_000, "8 Mbps（推荐）");
        AddOption(BitrateBox, 10_000_000, "10 Mbps");
        AddOption(BitrateBox, 12_000_000, "12 Mbps");
        AddOption(BitrateBox, 16_000_000, "16 Mbps");
        AddOption(BitrateBox, 20_000_000, "20 Mbps");
        AddOption(BitrateBox, 30_000_000, "30 Mbps（高画质）");
        AddOption(BitrateBox, 50_000_000, "50 Mbps（USB）");

        VideoCodecBox.Items.Clear();
        AddOption(VideoCodecBox, "h264", "H.264（兼容性最好，推荐）");
        AddOption(VideoCodecBox, "h265", "H.265（同码率更清晰）");
        AddOption(VideoCodecBox, "av1", "AV1（设备需支持编码）");

        AudioCodecBox.Items.Clear();
        AddOption(AudioCodecBox, "opus", "Opus（推荐）");
        AddOption(AudioCodecBox, "aac", "AAC");
        AddOption(AudioCodecBox, "flac", "FLAC（无损）");

        AudioSourceBox.Items.Clear();
        AddOption(AudioSourceBox, "output", "设备输出（推荐）");
        AddOption(AudioSourceBox, "mic", "麦克风");

        AudioBitrateBox.Items.Clear();
        AddOption(AudioBitrateBox, 64_000, "64 kbps");
        AddOption(AudioBitrateBox, 96_000, "96 kbps");
        AddOption(AudioBitrateBox, 128_000, "128 kbps（推荐）");
        AddOption(AudioBitrateBox, 192_000, "192 kbps");
        AddOption(AudioBitrateBox, 256_000, "256 kbps");
        AddOption(AudioBitrateBox, 320_000, "320 kbps");

        KeymapTransparencyBox.Items.Clear();
        for (var percent = 0; percent <= 100; percent += 10)
        {
            AddOption(KeymapTransparencyBox, percent, $"{percent}%");
        }

        VolumeBox.Items.Clear();
        for (var volume = 0; volume <= 100; volume += 10)
        {
            AddOption(VolumeBox, volume, volume == 0 ? "0%（静音）" : $"{volume}%");
        }

        AudioBufferBox.Items.Clear();
        AddOption(AudioBufferBox, 60, "60 ms（低延迟，Wi-Fi 抖动下可能补静音）");
        AddOption(AudioBufferBox, 80, "80 ms");
        AddOption(AudioBufferBox, 100, "100 ms（推荐）");
        AddOption(AudioBufferBox, 150, "150 ms");
        AddOption(AudioBufferBox, 200, "200 ms（弱网）");
        AddOption(AudioBufferBox, 300, "300 ms（高抖动网络）");

        TunnelBox.Items.Clear();
        AddOption(TunnelBox, false, "自动（优先 adb reverse）");
        AddOption(TunnelBox, true, "强制 adb forward（兼容模式）");

        DecodeBox.Items.Clear();
        AddOption(DecodeBox, false, "自动（优先 D3D11VA 硬解）");
        AddOption(DecodeBox, true, "强制软解（排错 / 旧显卡）");

        RendererBox.Items.Clear();
        AddOption(RendererBox, "swapchain", "交换链（无边框全屏，低延迟，推荐）");
        AddOption(RendererBox, "d3dimage", "D3DImage（窗口 / 远程桌面兼容）");

        TouchInjectionBox.Items.Clear();
        AddOption(TouchInjectionBox, MirrorSettings.DefaultTouchInjection, "SDK 注入（默认）");
        AddOption(TouchInjectionBox, "uhid", "虚拟触摸屏（UHID）");

        UpdateChannelBox.Items.Clear();
        AddOption(UpdateChannelBox, UpdateChannel.Stable, DescribeUpdateChannel(UpdateChannel.Stable));
        AddOption(UpdateChannelBox, UpdateChannel.Nightly, DescribeUpdateChannel(UpdateChannel.Nightly));
    }

    private static string DescribeUpdateChannel(UpdateChannel channel)
    {
        return channel == UpdateChannel.Nightly ? "先行版（Nightly）" : "稳定版（推荐）";
    }

    private static void AddOption(ComboBox box, object value, string label)
    {
        box.Items.Add(new Option(value, label));
    }

    private void ApplyToForm(MirrorSettings settings)
    {
        _loading = true;
        try
        {
            SelectOption(MaxSizeBox, settings.MaxSize, settings.MaxSize == 0
                ? "原始分辨率（设备默认）"
                : $"最长边 {settings.MaxSize} px（当前）");
            SelectOption(MaxFpsBox, settings.MaxFps, $"{settings.MaxFps:0.###} fps（当前）");
            SelectOption(BitrateBox, settings.VideoBitRate, $"{settings.VideoBitRate / 1_000_000.0:0.##} Mbps（当前）");
            SelectOption(VideoCodecBox, settings.VideoCodec, settings.VideoCodec.ToUpperInvariant());
            SelectOption(AudioCodecBox, settings.AudioCodec, settings.AudioCodec.ToUpperInvariant());
            SelectOption(AudioSourceBox, settings.AudioSource, settings.AudioSource);
            SelectOption(AudioBitrateBox, settings.AudioBitRate, $"{settings.AudioBitRate / 1000} kbps（当前）");
            SelectOption(VolumeBox, settings.VolumePercent, $"{settings.VolumePercent}%（当前）");
            SelectOption(AudioBufferBox, settings.AudioBufferMs, $"{settings.AudioBufferMs} ms（当前）");
            SelectOption(TunnelBox, settings.TunnelForward, settings.TunnelForward ? "强制 adb forward" : "自动（优先 adb reverse）");
            SelectOption(DecodeBox, settings.SoftwareDecode, settings.SoftwareDecode ? "强制软解" : "自动（优先硬解）");
            SelectOption(RendererBox, settings.Renderer, settings.Renderer);
            SelectOption(TouchInjectionBox, settings.TouchInjection, settings.TouchInjection);

            AudioToggle.IsChecked = settings.Audio;
            MuteToggle.IsChecked = settings.Muted;
            StayAwakeToggle.IsChecked = settings.StayAwake;
            PowerOnToggle.IsChecked = settings.PowerOn;
            ClipboardToggle.IsChecked = settings.ClipboardAutosync;
            ShowTouchesToggle.IsChecked = settings.ShowTouches;
            ControlToggle.IsChecked = settings.Control;
            KeymapToggle.IsChecked = settings.KeymapEnabled;
            KeymapHudToggle.IsChecked = settings.ShowKeymapHud;
            KeymapOverlayToggle.IsChecked = settings.ShowKeymapOverlay;
            SelectOption(KeymapTransparencyBox, settings.KeymapTransparencyPercent, $"{settings.KeymapTransparencyPercent}%");
            KeymapDirectoryBox.Text = settings.KeymapDirectory ?? string.Empty;
            RefreshKeymapProfiles(settings.KeymapProfile);
            FullscreenToggle.IsChecked = settings.StartFullscreen;
            HudToggle.IsChecked = settings.ShowHud;
            VsyncToggle.IsChecked = settings.VSync;
        }
        finally
        {
            _loading = false;
        }
    }

    private static void SelectOption(ComboBox box, object value, string customLabel)
    {
        foreach (var item in box.Items)
        {
            if (item is Option option && Equals(option.Value, value))
            {
                box.SelectedItem = item;
                return;
            }
        }

        var custom = new Option(value, customLabel);
        box.Items.Add(custom);
        box.SelectedItem = custom;
    }

    private MirrorSettings ReadForm()
    {
        return new MirrorSettings
        {
            MaxSize = GetValue(MaxSizeBox, MirrorSettings.DefaultMaxSize),
            MaxFps = GetValue(MaxFpsBox, MirrorSettings.DefaultMaxFps),
            VideoBitRate = GetValue(BitrateBox, MirrorSettings.DefaultVideoBitRate),
            VideoCodec = GetValue(VideoCodecBox, MirrorSettings.DefaultVideoCodec),
            Audio = AudioToggle.IsChecked == true,
            AudioCodec = GetValue(AudioCodecBox, MirrorSettings.DefaultAudioCodec),
            AudioSource = GetValue(AudioSourceBox, MirrorSettings.DefaultAudioSource),
            AudioBitRate = GetValue(AudioBitrateBox, MirrorSettings.DefaultAudioBitRate),
            AudioBufferMs = GetValue(AudioBufferBox, MirrorSettings.DefaultAudioBufferMs),
            VolumePercent = GetValue(VolumeBox, 100),
            Muted = MuteToggle.IsChecked == true,
            StayAwake = StayAwakeToggle.IsChecked == true,
            PowerOn = PowerOnToggle.IsChecked == true,
            ClipboardAutosync = ClipboardToggle.IsChecked == true,
            ShowTouches = ShowTouchesToggle.IsChecked == true,
            Control = ControlToggle.IsChecked == true,
            TouchInjection = GetValue(TouchInjectionBox, MirrorSettings.DefaultTouchInjection),
            KeymapEnabled = KeymapToggle.IsChecked == true,
            KeymapAutoSwitch = false,
            KeymapDirectory = string.IsNullOrWhiteSpace(KeymapDirectoryBox.Text)
                ? null
                : KeymapDirectoryBox.Text.Trim(),
            KeymapProfile = SelectedKeymapProfile(),
            ShowKeymapHud = KeymapHudToggle.IsChecked == true,
            ShowKeymapOverlay = KeymapOverlayToggle.IsChecked == true,
            KeymapTransparencyPercent = GetValue(KeymapTransparencyBox, 30),
            TunnelForward = GetValue(TunnelBox, false),
            SoftwareDecode = GetValue(DecodeBox, false),
            Renderer = GetValue(RendererBox, MirrorSettings.DefaultRenderer),
            StartFullscreen = FullscreenToggle.IsChecked == true,
            ShowHud = HudToggle.IsChecked == true,
            VSync = VsyncToggle.IsChecked == true,
        };
    }

    private static T GetValue<T>(ComboBox box, T fallback)
    {
        return box.SelectedItem is Option { Value: T value } ? value : fallback;
    }

    private void OnAudioToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            UpdateAudioDependencies();
            UpdateEffectiveHint();
        }
    }

    private void UpdateAudioDependencies()
    {
        var enabled = AudioToggle.IsChecked == true;
        foreach (var row in new[]
                 {
                     AudioCodecRow, AudioSourceRow, AudioBitrateRow,
                     VolumeRow, MuteRow, AudioBufferRow,
                 })
        {
            row.IsEnabled = enabled;
            row.Opacity = enabled ? 1.0 : 0.45;
        }
    }

    private void OnMuteToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            UpdateEffectiveHint();
        }
    }

    private void OnControlInputChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            UpdateControlDependencies();
            UpdateEffectiveHint();
        }
    }

    private void OnKeymapChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            UpdateControlDependencies();
            UpdateEffectiveHint();
        }
    }

    private void OnKeymapDirectoryChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        RefreshKeymapProfiles(resetSelection: true);
        UpdateControlDependencies();
        UpdateEffectiveHint();
    }

    private void OnRefreshKeymapProfiles(object sender, RoutedEventArgs e)
    {
        RefreshKeymapProfiles();
        UpdateEffectiveHint();
    }

    /// <summary>Rebuilds the profile list from the configured directory, keeping the current selection.</summary>
    private void RefreshKeymapProfiles(string? preferred = null, bool resetSelection = false)
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            var previous = resetSelection
                ? null
                : preferred ?? SelectedKeymapProfile() ?? _settings.Mirror.KeymapProfile;
            var selected = false;
            KeymapProfileBox.Items.Clear();
            AddOption(KeymapProfileBox, string.Empty, "（不使用键位配置）");

            var directory = ResolveKeymapDirectory();
            if (IsDefaultKeymapDirectory(directory))
            {
                // Make the shipped examples selectable even before the first mirror session.
                KeymapDefaults.EnsureSeeded(directory, _ => { });
            }

            if (Directory.Exists(directory))
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
                             .Order(StringComparer.OrdinalIgnoreCase))
                {
                    var result = KeymapLoader.LoadFile(file);
                    var name = Path.GetFileName(file);
                    var label = result.IsValid
                        ? $"{result.Compiled!.Name}（{name}）"
                        : $"{name}（无效，可用 keymap 命令查看原因）";
                    AddOption(KeymapProfileBox, name, label);

                    if (MatchesProfile(previous, name, file))
                    {
                        KeymapProfileBox.SelectedIndex = KeymapProfileBox.Items.Count - 1;
                        selected = true;
                    }
                }
            }

            if (!selected && !string.IsNullOrWhiteSpace(previous))
            {
                if (File.Exists(previous))
                {
                    AddOption(KeymapProfileBox, previous, $"{Path.GetFileName(previous)}（目录外文件）");
                }
                else
                {
                    AddOption(KeymapProfileBox, previous, $"{previous}（未找到）");
                }

                KeymapProfileBox.SelectedIndex = KeymapProfileBox.Items.Count - 1;
            }
            else if (!selected)
            {
                KeymapProfileBox.SelectedIndex = 0;
            }
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    private static bool MatchesProfile(string? preferred, string fileName, string fullPath)
    {
        if (string.IsNullOrWhiteSpace(preferred))
        {
            return false;
        }

        return string.Equals(preferred, fileName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(Path.GetFileName(preferred), fileName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(preferred, fullPath, StringComparison.OrdinalIgnoreCase);
    }

    private string? SelectedKeymapProfile()
    {
        return KeymapProfileBox.SelectedItem is Option { Value: string value } && !string.IsNullOrEmpty(value)
            ? value
            : null;
    }

    private string ResolveKeymapDirectory()
    {
        return string.IsNullOrWhiteSpace(KeymapDirectoryBox.Text)
            ? AppPaths.KeymapsDirectory
            : KeymapDirectoryBox.Text.Trim();
    }

    private static bool IsDefaultKeymapDirectory(string directory)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(directory),
                Path.GetFullPath(AppPaths.KeymapsDirectory),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void OnBrowseKeymapFile(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 keymap 配置文件",
            Filter = "keymap JSON (*.json)|*.json|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            InitialDirectory = Directory.Exists(ResolveKeymapDirectory())
                ? ResolveKeymapDirectory()
                : AppPaths.KeymapsDirectory,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var directory = Path.GetDirectoryName(dialog.FileName);
        if (!string.IsNullOrEmpty(directory) &&
            !string.Equals(KeymapDirectoryBox.Text.Trim(), directory, StringComparison.OrdinalIgnoreCase))
        {
            KeymapDirectoryBox.Text = directory;
        }

        RefreshKeymapProfiles(Path.GetFileName(dialog.FileName));
        UpdateControlDependencies();
        UpdateEffectiveHint();
    }

    private void OnBrowseKeymapDirectory(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择键位配置目录",
            InitialDirectory = Directory.Exists(KeymapDirectoryBox.Text)
                ? KeymapDirectoryBox.Text
                : AppPaths.KeymapsDirectory,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (string.Equals(KeymapDirectoryBox.Text, dialog.FolderName, StringComparison.OrdinalIgnoreCase))
        {
            RefreshKeymapProfiles();
        }
        else
        {
            KeymapDirectoryBox.Text = dialog.FolderName;
        }

        UpdateEffectiveHint();
    }

    private void OnOpenKeymapDirectory(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = ResolveKeymapDirectory();
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + directory + "\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ShowError("无法打开键位目录：" + ex.Message);
        }
    }

    private void UpdateControlDependencies()
    {
        var control = ControlToggle.IsChecked == true;
        var keymap = control && KeymapToggle.IsChecked == true;

        SetRowEnabled(KeymapEnabledRow, control);
        SetRowEnabled(KeymapProfileRow, keymap);
        SetRowEnabled(KeymapHudRow, keymap);
        SetRowEnabled(KeymapOverlayRow, keymap);
        SetRowEnabled(KeymapTransparencyRow, keymap && KeymapOverlayToggle.IsChecked == true);
        SetRowEnabled(KeymapDirectoryRow, keymap);
    }

    private static void SetRowEnabled(FrameworkElement row, bool enabled)
    {
        row.IsEnabled = enabled;
        row.Opacity = enabled ? 1.0 : 0.45;
    }

    private void OnVideoCodecChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            UpdateCodecHint();
            UpdateEffectiveHint();
        }
    }

    private void UpdateCodecHint()
    {
        CodecHint.Text = GetValue(VideoCodecBox, "h264") switch
        {
            "h265" => "H.265 同码率画质更好，但部分旧设备/显卡不支持硬解。",
            "av1" => "AV1 需要设备支持 AV1 编码（较少），否则 scrcpy-server 会启动失败。",
            _ => "H.264 兼容性最好；H.265 同码率画质更好。",
        };
    }

    private void UpdateEffectiveHint()
    {
        if (MaxSizeBox.SelectedItem is null)
        {
            return;
        }

        var form = ReadForm();
        form.Normalize();
        var renderer = form.Renderer == "d3dimage" ? "D3DImage" : "交换链";
        var window = form.StartFullscreen ? "启动全屏" : "窗口模式";
        var localAudio = form.Audio
            ? $" · 本地音量 {(form.Muted ? "静音" : form.VolumePercent + "%")} · 缓冲 {form.AudioBufferMs} ms"
            : string.Empty;
        var input = !form.Control
            ? "控制关"
            : form.KeymapEnabled
                ? "键位映射优先"
                : "直控键鼠";
        var touch = form.TouchInjection == "uhid" ? "虚拟触摸屏（UHID）" : "SDK 注入";
        var keymap = !form.Control || !form.KeymapEnabled
            ? string.Empty
            : SelectedKeymapProfile() is { } profile
                ? $" · 键位 {Path.GetFileNameWithoutExtension(profile)}" +
                  (form.ShowKeymapOverlay ? "（显示映射按钮）" : string.Empty)
                : " · 未选择键位（直控）";
        var apply = _sessionActive
            ? "保存后本地音频立即生效，勾选“立即应用”会重连以应用视频参数。"
            : "保存后在新投屏中生效。";
        EffectiveHint.Text =
            "本次配置预览：" + form.Describe() +
            $" · {renderer} · {window}{localAudio} · 输入 {input} · 触摸 {touch}{keymap}。" + apply;
    }

    private void OnUpdateChannelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _lastUpdateResult = null;
        RefreshUpdateStatus();
    }

    private UpdateChannel SelectedUpdateChannel()
    {
        return GetValue(UpdateChannelBox, _settings.Update.Channel);
    }

    private void RefreshUpdateStatus()
    {
        if (SelectedUpdateChannel() != _settings.Update.Channel)
        {
            UpdateStatusText.Text = "保存后按所选通道检查更新。";
            UpdateStatusText.Foreground = (Brush)FindResource("MutedBrush");
            ViewUpdateButton.Visibility = Visibility.Collapsed;
            return;
        }

        if (_lastUpdateResult is { } result)
        {
            ShowUpdateStatus(result);
            return;
        }

        UpdateStatusText.Text = _settings.Update.LastCheckUtc is { } lastCheck
            ? "上次检查：" + lastCheck.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "。"
            : "尚未检查更新。";
        UpdateStatusText.Foreground = (Brush)FindResource("MutedBrush");
        ViewUpdateButton.Visibility = Visibility.Collapsed;
    }

    private void ShowUpdateStatus(UpdateCheckResult result)
    {
        switch (result.Status)
        {
            case UpdateCheckStatus.UpToDate:
                UpdateStatusText.Text = $"已是最新版本 {result.CurrentVersion}。";
                UpdateStatusText.Foreground = (Brush)FindResource("LiveBrush");
                break;
            case UpdateCheckStatus.UpdateAvailable when result.Release is { } available:
                UpdateStatusText.Text = $"发现新版本 {available.Version}" +
                                        (available.Severity == UpdateSeverity.Security
                                            ? "（安全更新）。"
                                            : "。");
                UpdateStatusText.Foreground = (Brush)FindResource("AccentBrush");
                break;
            case UpdateCheckStatus.Mandatory when result.Release is { } required:
                UpdateStatusText.Text = $"{required.Version} 为强制更新版本，请更新后继续使用。";
                UpdateStatusText.Foreground = (Brush)FindResource("WarningBrush");
                break;
            default:
                UpdateStatusText.Text = result.Error ?? "检查更新失败。";
                UpdateStatusText.Foreground = (Brush)FindResource("DangerBrush");
                break;
        }

        ViewUpdateButton.Visibility = result.HasUpdate && result.Release is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate)
        {
            return;
        }

        _checkingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content = "检查中…";
        UpdateStatusText.Text = "正在检查 GitHub Releases…";
        UpdateStatusText.Foreground = (Brush)FindResource("MutedBrush");
        try
        {
            var result = await _app.CheckForUpdatesAsync(
                manual: true,
                channelOverride: SelectedUpdateChannel());
            if (!IsLoaded)
            {
                return;
            }

            if (result is null)
            {
                UpdateStatusText.Text = "未执行更新检查。";
                UpdateStatusText.Foreground = (Brush)FindResource("MutedBrush");
                return;
            }

            _lastUpdateResult = result;
            ShowUpdateStatus(result);
        }
        catch (Exception ex)
        {
            if (!IsLoaded)
            {
                return;
            }

            UpdateStatusText.Text = "检查更新失败：" + ex.Message;
            UpdateStatusText.Foreground = (Brush)FindResource("DangerBrush");
        }
        finally
        {
            _checkingUpdate = false;
            if (IsLoaded)
            {
                CheckUpdateButton.IsEnabled = true;
                CheckUpdateButton.Content = "立即检查";
            }
        }
    }

    private void OnViewUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_lastUpdateResult is { Release: not null } result)
        {
            _app.ShowUpdateDetails(this, result);
        }
    }

    private void OnRestoreDefaultsClick(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        ApplyToForm(new MirrorSettings());
        SelectOption(
            UpdateChannelBox,
            UpdateSettings.DefaultChannel,
            DescribeUpdateChannel(UpdateSettings.DefaultChannel));
        UpdateAutoCheckToggle.IsChecked = true;
        _lastUpdateResult = null;
        RefreshUpdateStatus();
        UpdateAudioDependencies();
        UpdateControlDependencies();
        UpdateCodecHint();
        UpdateEffectiveHint();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var form = ReadForm();
        form.Normalize();

        var previous = _settings.Mirror;
        var previousAutoCheck = _settings.Update.AutoCheck;
        var previousChannel = _settings.Update.Channel;
        _settings.Mirror = form;
        _settings.Update.AutoCheck = UpdateAutoCheckToggle.IsChecked == true;
        var channel = SelectedUpdateChannel();
        if (channel != previousChannel)
        {
            // Discards the previous channel's cached release and daily throttle so the next check
            // uses the new channel immediately.
            _app.SetUpdateChannel(channel);
        }

        if (!_settings.Save())
        {
            _settings.Mirror = previous;
            _settings.Update.AutoCheck = previousAutoCheck;
            _settings.Update.Channel = previousChannel;
            ShowError(
                "无法写入设置文件。请检查 " + AppSettings.FilePath +
                " 是否可写，或设置环境变量 JORUVO_DATA_DIR 到可写目录后重试。");
            return;
        }

        _app.OnSettingsSaved();
        ApplyNow = _sessionActive && ApplyNowToggle.IsChecked == true;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private async void OnExportDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var app = Application.Current as App;
            var path = await DiagnosticsExporter.ExportAsync(
                app?.EffectiveAdbPath ?? "adb",
                _settings.LastDeviceSerial);
            if (!IsLoaded)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                FooterHint.Text = "诊断包已导出：" + path;
                FooterHint.ToolTip = path;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                "导出诊断包失败：\n" + ex.Message,
                "Joruvo",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    private void ShowError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ErrorBanner.Visibility = Visibility.Collapsed;
            ErrorText.Text = string.Empty;
            return;
        }

        ErrorBanner.Visibility = Visibility.Visible;
        ErrorText.Text = message;
        BodyScroll.ScrollToTop();
    }

    private sealed class Option(object value, string label)
    {
        public object Value { get; } = value;

        public string Label { get; } = label;

        public override string ToString() => Label;
    }
}
