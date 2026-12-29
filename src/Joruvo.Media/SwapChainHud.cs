using System.Drawing;
using System.Numerics;
using Joruvo.Core.Media;
using Vortice;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using DrawingRectangleF = System.Drawing.RectangleF;
using DWriteFontStyle = Vortice.DirectWrite.FontStyle;

namespace Joruvo.Media;

/// <summary>
/// Direct2D/DirectWrite HUD drawn directly into the swap-chain back buffer. The HwndHost video
/// surface has "airspace": WPF controls cannot overlay it, so the stats are part of the same D3D
/// frame as the video. Layouts are rebuilt only when the text changes (a few times per second).
///
/// The HUD is a single status line plus a right-aligned chip row. Both are placed by
/// <see cref="HudLayout"/>: in fullscreen the picture is usually letterboxed, so they move into the
/// black bars and never cover the device screen; only when there is no bar do they overlay the
/// video, and then they are kept to one line high with a translucent scrim.
/// </summary>
internal sealed class SwapChainHud : IDisposable
{
    private const string TitleFontFamily = "Microsoft YaHei UI";
    private const string BodyFontFamily = "Consolas";

    // All key-cap layouts use the same box so the centred format can be positioned by the circle
    // centre; the glyphs themselves are clipped to the circle.
    private const float KeyCapTextWidth = 64f;
    private const float KeyCapTextHeight = 34f;

    private const float StatusPaddingX = 10f;
    private const float StatusPaddingY = 5f;
    private const float StatusTextGap = 6f;
    private const float StatusDividerGap = 8f;
    private const float StatusCellGap = 4f;
    private const float StatusDotDiameter = 9f;
    private const float MaxTitleWidth = 210f;

    private const float ChipHeight = 21f;
    private const float ChipPaddingX = 7f;
    private const float ChipGap = 6f;
    private const float ChipKeyGap = 5f;

    private const float HintPaddingX = 10f;
    private const float HintPaddingY = 5f;

    private readonly IDWriteFactory _write;
    private readonly IDWriteTextFormat _titleFormat;
    private readonly IDWriteTextFormat _bodyFormat;
    private readonly IDWriteTextFormat _hintFormat;
    private readonly IDWriteTextFormat _liveFormat;
    private readonly IDWriteTextFormat _controlsFormat;
    private readonly IDWriteTextFormat _metricLabelFormat;
    private readonly IDWriteTextFormat _metricValueFormat;
    private readonly IDWriteTextFormat _modeFormat;
    private readonly IDWriteTextFormat _chipKeyFormat;
    private readonly IDWriteTextFormat _chipLabelFormat;
    private readonly IDWriteTextFormat _chipFormat;
    private readonly IDWriteTextFormat _chipFormatSmall;
    private readonly IDWriteTextFormat _chipFormatTiny;
    private readonly IDWriteTextFormat _chipFormatMicro;
    private readonly float _scale;

    private ID2D1SolidColorBrush? _panelBrush;
    private ID2D1SolidColorBrush? _statusPanelBrush;
    private ID2D1SolidColorBrush? _accentBrush;
    private ID2D1SolidColorBrush? _titleBrush;
    private ID2D1SolidColorBrush? _bodyBrush;
    private ID2D1SolidColorBrush? _mutedBrush;
    private ID2D1SolidColorBrush? _dividerBrush;
    private ID2D1SolidColorBrush? _noticeBrush;
    private ID2D1SolidColorBrush? _chipFillBrush;
    private ID2D1SolidColorBrush? _chipOutlineBrush;
    private ID2D1SolidColorBrush? _buttonBrush;
    private ID2D1SolidColorBrush? _joystickBrush;
    private ID2D1SolidColorBrush? _lookBrush;
    private ID2D1SolidColorBrush? _pathBrush;
    private ID2D1SolidColorBrush? _liveBrush;
    private ID2D1SolidColorBrush? _warningBrush;
    private ID2D1SolidColorBrush? _dangerBrush;
    private ID2D1SolidColorBrush? _metricLabelBrush;
    private ID2D1StrokeStyle? _dashedStroke;

    private HudSnapshot _snapshot = HudSnapshot.Hidden;
    private HudSnapshot? _built;
    private IDWriteTextLayout? _titleLayout;
    private IDWriteTextLayout? _noticeLayout;
    private IDWriteTextLayout? _hintLayout;
    private IDWriteTextLayout? _controlsLayout;
    private IDWriteTextLayout? _liveLayout;
    private IDWriteTextLayout? _modeLayout;
    private IDWriteTextLayout? _chipKeyLayout;
    private IDWriteTextLayout? _chipLabelLayout;
    private List<MetricLayout> _metricLayouts = [];
    private List<StatusPart> _statusParts = [];
    private List<(HudOverlayItem Item, IDWriteTextLayout? Layout)> _overlayLayouts = [];
    private float _statusContentHeight;

    private sealed record MetricLayout(
        HudMetric Metric,
        IDWriteTextLayout Label,
        IDWriteTextLayout Value);

    /// <summary>
    /// One element of the status line. <see cref="DropRank"/> controls what disappears first when
    /// the available width shrinks (title first, then DECODE/LINK/RES; never the live state).
    /// </summary>
    private sealed record StatusPart(
        IDWriteTextLayout? Text,
        ID2D1SolidColorBrush? TextBrush,
        IDWriteTextLayout? Label,
        IDWriteTextLayout? Value,
        ID2D1SolidColorBrush? ValueBrush,
        float Width,
        float Height,
        bool Dot,
        bool SeparatorBefore,
        int DropRank);

    public SwapChainHud(ID2D1DeviceContext deviceContext, float scale)
    {
        ArgumentNullException.ThrowIfNull(deviceContext);
        _scale = Math.Clamp(scale, 0.75f, 4f);
        _write = DWrite.DWriteCreateFactory<IDWriteFactory>(Vortice.DirectWrite.FactoryType.Shared);

        _titleFormat = CreateFormat(TitleFontFamily, FontWeight.Normal, 11f * _scale);
        _bodyFormat = CreateFormat(BodyFontFamily, FontWeight.Normal, 11f * _scale);
        _hintFormat = CreateFormat(TitleFontFamily, FontWeight.Normal, 10f * _scale);
        _liveFormat = CreateFormat(BodyFontFamily, FontWeight.Bold, 8.5f * _scale);
        _controlsFormat = CreateFormat(BodyFontFamily, FontWeight.Bold, 8.5f * _scale);
        _metricLabelFormat = CreateFormat(BodyFontFamily, FontWeight.SemiBold, 8f * _scale);
        _metricValueFormat = CreateFormat(BodyFontFamily, FontWeight.SemiBold, 11f * _scale);
        _modeFormat = CreateFormat(TitleFontFamily, FontWeight.Normal, 9.5f * _scale);
        _chipKeyFormat = CreateFormat(BodyFontFamily, FontWeight.Bold, 8.5f * _scale);
        _chipLabelFormat = CreateFormat(TitleFontFamily, FontWeight.Normal, 9.5f * _scale);

        _chipFormat = CreateFormat(TitleFontFamily, FontWeight.SemiBold, 13f * _scale);
        _chipFormat.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
        _chipFormat.ParagraphAlignment = Vortice.DirectWrite.ParagraphAlignment.Center;

        _chipFormatSmall = CreateFormat(TitleFontFamily, FontWeight.SemiBold, 10.5f * _scale);
        _chipFormatSmall.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
        _chipFormatSmall.ParagraphAlignment = Vortice.DirectWrite.ParagraphAlignment.Center;

        _chipFormatTiny = CreateFormat(TitleFontFamily, FontWeight.SemiBold, 8.5f * _scale);
        _chipFormatTiny.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
        _chipFormatTiny.ParagraphAlignment = Vortice.DirectWrite.ParagraphAlignment.Center;

        _chipFormatMicro = CreateFormat(TitleFontFamily, FontWeight.SemiBold, 7f * _scale);
        _chipFormatMicro.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
        _chipFormatMicro.ParagraphAlignment = Vortice.DirectWrite.ParagraphAlignment.Center;

        _panelBrush = deviceContext.CreateSolidColorBrush(new Color4(0.039f, 0.059f, 0.086f, 0.90f), null);
        _statusPanelBrush = deviceContext.CreateSolidColorBrush(new Color4(0.02f, 0.031f, 0.047f, 0.72f), null);
        _accentBrush = deviceContext.CreateSolidColorBrush(new Color4(0.361f, 0.784f, 1f, 1f), null);
        _titleBrush = deviceContext.CreateSolidColorBrush(new Color4(0.957f, 0.973f, 0.988f, 1f), null);
        _bodyBrush = deviceContext.CreateSolidColorBrush(new Color4(0.796f, 0.835f, 0.882f, 1f), null);
        _mutedBrush = deviceContext.CreateSolidColorBrush(new Color4(0.580f, 0.635f, 0.710f, 1f), null);
        _dividerBrush = deviceContext.CreateSolidColorBrush(new Color4(0.443f, 0.506f, 0.580f, 0.45f), null);
        _noticeBrush = deviceContext.CreateSolidColorBrush(new Color4(0.956f, 0.788f, 0.420f, 1f), null);
        _chipFillBrush = deviceContext.CreateSolidColorBrush(new Color4(0.031f, 0.059f, 0.086f, 0.66f), null);
        _chipOutlineBrush = deviceContext.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 0.62f), null);
        _buttonBrush = deviceContext.CreateSolidColorBrush(new Color4(0.549f, 0.941f, 0.690f, 1f), null);
        _joystickBrush = deviceContext.CreateSolidColorBrush(new Color4(0.984f, 0.749f, 0.141f, 1f), null);
        _lookBrush = deviceContext.CreateSolidColorBrush(new Color4(0.220f, 0.741f, 0.973f, 1f), null);
        _pathBrush = deviceContext.CreateSolidColorBrush(new Color4(0.753f, 0.518f, 0.988f, 1f), null);
        _liveBrush = deviceContext.CreateSolidColorBrush(new Color4(0.549f, 0.941f, 0.690f, 1f), null);
        _warningBrush = deviceContext.CreateSolidColorBrush(new Color4(0.956f, 0.788f, 0.420f, 1f), null);
        _dangerBrush = deviceContext.CreateSolidColorBrush(new Color4(1f, 0.541f, 0.576f, 1f), null);
        _metricLabelBrush = deviceContext.CreateSolidColorBrush(new Color4(0.510f, 0.580f, 0.659f, 1f), null);

        var dashedProperties = new StrokeStyleProperties { DashStyle = DashStyle.Dash };
        try
        {
            _dashedStroke = deviceContext.Factory.CreateStrokeStyle(dashedProperties);
        }
        catch
        {
            // A missing dashed style only affects the look circle; keep the HUD alive.
            _dashedStroke = null;
        }
    }

    /// <summary>Physical-pixel scale of the HUD (matches the window DPI scale).</summary>
    public float Scale => _scale;

    private float SeparatorWidth => StatusDividerGap * 2f * _scale + 1f * _scale;

    private float StatusLineHeight => _statusContentHeight + StatusPaddingY * 2f * _scale;

    /// <summary>Latest content; the media thread picks it up on the next frame.</summary>
    public void Update(HudSnapshot snapshot) => Volatile.Write(ref _snapshot, snapshot);

    public void Draw(ID2D1DeviceContext deviceContext, float width, float height, DrawingRectangleF videoViewport)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        EnsureLayouts(snapshot);
        if (_overlayLayouts.Count > 0 && snapshot.OverlayOpacity > 0)
        {
            if (snapshot.OverlayOpacity >= 1f)
            {
                DrawOverlay(deviceContext, videoViewport);
            }
            else
            {
                var layer = new LayerParameters1
                {
                    ContentBounds = new RawRectF(0, 0, width, height),
                    MaskTransform = Matrix3x2.Identity,
                    Opacity = snapshot.OverlayOpacity,
                };
                deviceContext.PushLayer(ref layer, null);
                try
                {
                    DrawOverlay(deviceContext, videoViewport);
                }
                finally
                {
                    deviceContext.PopLayer();
                }
            }
        }

        if (!snapshot.Visible)
        {
            return;
        }

        var statusPanel = DrawStatusLine(deviceContext, width, height, videoViewport);
        DrawChips(deviceContext, width, height, videoViewport, statusPanel);
        DrawHint(deviceContext, width, height, videoViewport);
        DrawNotice(deviceContext, videoViewport);
    }

    // ---------------------------------------------------------------------------------------
    // Status line
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Draws the one-line telemetry (live dot, LIVE, source and the metrics that fit) in the first
    /// usable letterbox bar, or over the video when there is none. Returns the painted rectangle so
    /// the chip row can avoid it.
    /// </summary>
    private DrawingRectangleF? DrawStatusLine(
        ID2D1DeviceContext deviceContext,
        float surfaceWidth,
        float surfaceHeight,
        DrawingRectangleF viewport)
    {
        if (_statusParts.Count == 0)
        {
            return null;
        }

        var all = (1 << _statusParts.Count) - 1;
        var desired = MeasureStatus(all) + StatusPaddingX * 2f * _scale;
        var slot = HudLayout.PlaceStatusLine(
            ToViewport(viewport),
            surfaceWidth,
            surfaceHeight,
            _scale,
            desired,
            StatusLineHeight);

        var maxContent = Math.Max(0f, (float)slot.Width - StatusPaddingX * 2f * _scale);
        var mask = all;
        while (MeasureStatus(mask) > maxContent)
        {
            var dropIndex = -1;
            var dropRank = -1;
            for (var i = 0; i < _statusParts.Count; i++)
            {
                if ((mask & (1 << i)) == 0)
                {
                    continue;
                }

                var rank = _statusParts[i].DropRank;
                if (rank > dropRank)
                {
                    dropRank = rank;
                    dropIndex = i;
                }
            }

            if (dropIndex < 0)
            {
                break;
            }

            mask &= ~(1 << dropIndex);
        }

        var contentWidth = MeasureStatus(mask);
        var width = contentWidth + StatusPaddingX * 2f * _scale;
        var panel = new DrawingRectangleF((float)slot.Left, (float)slot.Top, width, StatusLineHeight);
        if (!slot.Docked && width > 0)
        {
            // The scrim exists only where the line covers the picture; in a black bar the text
            // stands on its own.
            deviceContext.FillRoundedRectangle(
                new RoundedRectangle(panel, 6f * _scale, 6f * _scale),
                _statusPanelBrush!);
        }

        if (width > 0)
        {
            deviceContext.PushAxisAlignedClip(
                new RawRectF(panel.Left, panel.Top, panel.Right, panel.Bottom),
                AntialiasMode.PerPrimitive);
            DrawStatusParts(deviceContext, mask, panel);
            deviceContext.PopAxisAlignedClip();
        }

        return panel;
    }

    private void DrawStatusParts(ID2D1DeviceContext deviceContext, int mask, DrawingRectangleF panel)
    {
        var contentTop = panel.Top + StatusPaddingY * _scale;
        var cursor = panel.Left + StatusPaddingX * _scale;
        var first = true;
        for (var i = 0; i < _statusParts.Count; i++)
        {
            if ((mask & (1 << i)) == 0)
            {
                continue;
            }

            var part = _statusParts[i];
            if (!first)
            {
                if (part.SeparatorBefore)
                {
                    var lineX = cursor + StatusDividerGap * _scale;
                    deviceContext.DrawLine(
                        new Vector2(lineX, contentTop + 2f * _scale),
                        new Vector2(lineX, contentTop + _statusContentHeight - 2f * _scale),
                        _dividerBrush!,
                        1f * _scale);
                    cursor += SeparatorWidth;
                }
                else
                {
                    cursor += StatusTextGap * _scale;
                }
            }

            if (part.Dot)
            {
                deviceContext.FillEllipse(
                    new Ellipse(
                        new Vector2(cursor + part.Width / 2f, contentTop + _statusContentHeight / 2f),
                        part.Width / 2f,
                        part.Width / 2f),
                    _liveBrush!);
            }
            else if (part.Label is not null && part.Value is not null)
            {
                var labelWidth = part.Label.Metrics.WidthIncludingTrailingWhitespace;
                deviceContext.DrawTextLayout(
                    new Vector2(cursor, contentTop + _statusContentHeight - part.Label.Metrics.Height),
                    part.Label,
                    _metricLabelBrush!);
                deviceContext.DrawTextLayout(
                    new Vector2(
                        cursor + labelWidth + StatusCellGap * _scale,
                        contentTop + _statusContentHeight - part.Value.Metrics.Height),
                    part.Value,
                    part.ValueBrush!);
            }
            else if (part.Text is not null)
            {
                deviceContext.DrawTextLayout(
                    new Vector2(cursor, contentTop + _statusContentHeight - part.Height),
                    part.Text,
                    part.TextBrush!);
            }

            cursor += part.Width;
            first = false;
        }
    }

    private float MeasureStatus(int mask)
    {
        var total = 0f;
        var first = true;
        for (var i = 0; i < _statusParts.Count; i++)
        {
            if ((mask & (1 << i)) == 0)
            {
                continue;
            }

            if (!first)
            {
                total += _statusParts[i].SeparatorBefore ? SeparatorWidth : StatusTextGap * _scale;
            }

            total += _statusParts[i].Width;
            first = false;
        }

        return total;
    }

    // ---------------------------------------------------------------------------------------
    // Chips (keymap loadout + help)
    // ---------------------------------------------------------------------------------------

    private void DrawChips(
        ID2D1DeviceContext deviceContext,
        float surfaceWidth,
        float surfaceHeight,
        DrawingRectangleF viewport,
        DrawingRectangleF? statusPanel)
    {
        var helpWidth = HelpChipWidth();
        var modeWidth = ModeChipWidth();
        var gap = ChipGap * _scale;
        var desired = helpWidth + (modeWidth > 0 ? gap + modeWidth : 0);
        var chipHeight = ChipHeight * _scale;
        var slot = HudLayout.PlaceChipCluster(
            ToViewport(viewport),
            surfaceWidth,
            surfaceHeight,
            _scale,
            desired,
            chipHeight);

        var showMode = modeWidth > 0 && slot.Width + 0.01f >= desired;
        if (!showMode)
        {
            desired = helpWidth;
            slot = HudLayout.PlaceChipCluster(
                ToViewport(viewport),
                surfaceWidth,
                surfaceHeight,
                _scale,
                desired,
                chipHeight);
        }

        // The chip row must never collide with the status line (same bar, or both over the video).
        var left = (float)(slot.Left + Math.Max(0, slot.Width - desired));
        if (statusPanel is { } status &&
            Intersects(status, new DrawingRectangleF(left, (float)slot.Top, desired, chipHeight)))
        {
            return;
        }

        var top = (float)slot.Top;
        if (showMode)
        {
            DrawChipSurface(deviceContext, left, top, modeWidth, _pathBrush!, _chipFillBrush!);
            if (_modeLayout is not null)
            {
                deviceContext.PushAxisAlignedClip(
                    new RawRectF(left + 1f, top + 1f, left + modeWidth - 1f, top + chipHeight - 1f),
                    AntialiasMode.PerPrimitive);
                deviceContext.DrawTextLayout(
                    new Vector2(left + ChipPaddingX * _scale, top + (chipHeight - _modeLayout.Metrics.Height) / 2f),
                    _modeLayout,
                    _pathBrush!);
                deviceContext.PopAxisAlignedClip();
            }

            left += modeWidth + gap;
        }

        DrawHelpChip(deviceContext, left, top, helpWidth);
    }

    private float ModeChipWidth()
    {
        if (_modeLayout is null)
        {
            return 0f;
        }

        return Math.Min(
            250f * _scale,
            _modeLayout.Metrics.WidthIncludingTrailingWhitespace + ChipPaddingX * 2f * _scale);
    }

    private float HelpChipWidth()
    {
        var keyWidth = _chipKeyLayout?.Metrics.WidthIncludingTrailingWhitespace ?? 0f;
        var labelWidth = _chipLabelLayout?.Metrics.WidthIncludingTrailingWhitespace ?? 0f;
        return ChipPaddingX * 2f * _scale + keyWidth + ChipKeyGap * _scale + labelWidth;
    }

    private void DrawHelpChip(ID2D1DeviceContext deviceContext, float left, float top, float width)
    {
        var chipHeight = ChipHeight * _scale;
        DrawChipSurface(deviceContext, left, top, width, _chipOutlineBrush!, _chipFillBrush!);
        var cursor = left + ChipPaddingX * _scale;
        var keyHeight = _chipKeyLayout?.Metrics.Height ?? 0f;
        var labelHeight = _chipLabelLayout?.Metrics.Height ?? 0f;
        var textHeight = Math.Max(keyHeight, labelHeight);
        var textTop = top + (chipHeight - textHeight) / 2f;
        if (_chipKeyLayout is not null)
        {
            deviceContext.DrawTextLayout(
                new Vector2(cursor, textTop + (textHeight - keyHeight) / 2f),
                _chipKeyLayout,
                _accentBrush!);
            cursor += _chipKeyLayout.Metrics.WidthIncludingTrailingWhitespace + ChipKeyGap * _scale;
        }

        if (_chipLabelLayout is not null)
        {
            deviceContext.DrawTextLayout(
                new Vector2(cursor, textTop + (textHeight - labelHeight) / 2f),
                _chipLabelLayout,
                _mutedBrush!);
        }
    }

    private void DrawChipSurface(
        ID2D1DeviceContext deviceContext,
        float left,
        float top,
        float width,
        ID2D1SolidColorBrush border,
        ID2D1SolidColorBrush fill)
    {
        var rect = new DrawingRectangleF(left, top, width, ChipHeight * _scale);
        var radius = 5f * _scale;
        deviceContext.FillRoundedRectangle(new RoundedRectangle(rect, radius, radius), fill);
        deviceContext.DrawRoundedRectangle(new RoundedRectangle(rect, radius, radius), border, 1f * _scale);
    }

    // ---------------------------------------------------------------------------------------
    // Hint strip and transient notice
    // ---------------------------------------------------------------------------------------

    /// <summary>Draws the transient shortcut strip, docked in the bottom bar when there is one.</summary>
    private void DrawHint(ID2D1DeviceContext deviceContext, float surfaceWidth, float surfaceHeight, DrawingRectangleF viewport)
    {
        if (_hintLayout is null)
        {
            return;
        }

        var accentWidth = 3f * _scale;
        var controlsWidth = _controlsLayout?.Metrics.WidthIncludingTrailingWhitespace ?? 0f;
        var controlsGap = _controlsLayout is null ? 0f : 9f * _scale;
        var textWidth = _hintLayout.Metrics.WidthIncludingTrailingWhitespace;
        var contentWidth = accentWidth + 5f * _scale +
                           (controlsWidth > 0 ? controlsWidth + controlsGap : 0f) + textWidth;
        var panelWidth = contentWidth + HintPaddingX * 2f * _scale;
        var panelHeight = _hintLayout.Metrics.Height + HintPaddingY * 2f * _scale;

        var slot = HudLayout.PlaceHint(
            ToViewport(viewport),
            surfaceWidth,
            surfaceHeight,
            _scale,
            panelWidth,
            panelHeight);
        var width = (float)Math.Min(slot.Width, panelWidth);
        var panel = new DrawingRectangleF((float)slot.Left, (float)slot.Top, width, panelHeight);
        if (!slot.Docked && width > 0)
        {
            deviceContext.FillRoundedRectangle(
                new RoundedRectangle(panel, 6f * _scale, 6f * _scale),
                _statusPanelBrush!);
        }

        if (width <= 0)
        {
            return;
        }

        deviceContext.PushAxisAlignedClip(
            new RawRectF(panel.Left, panel.Top, panel.Right, panel.Bottom),
            AntialiasMode.PerPrimitive);
        deviceContext.FillRectangle(
            new RawRectF(
                panel.Left + 1f,
                panel.Top + HintPaddingY * _scale,
                panel.Left + 1f + accentWidth,
                panel.Bottom - HintPaddingY * _scale),
            _accentBrush!);

        var textX = panel.Left + HintPaddingX * _scale + accentWidth + 5f * _scale;
        if (_controlsLayout is not null)
        {
            deviceContext.DrawTextLayout(
                new Vector2(textX, panel.Top + HintPaddingY * _scale),
                _controlsLayout,
                _accentBrush!);
            textX += controlsWidth + controlsGap;
        }

        deviceContext.DrawTextLayout(
            new Vector2(textX, panel.Top + HintPaddingY * _scale),
            _hintLayout,
            _mutedBrush!);
        deviceContext.PopAxisAlignedClip();
    }

    /// <summary>Draws the transient notice (toast) centred below the status line.</summary>
    private void DrawNotice(ID2D1DeviceContext deviceContext, DrawingRectangleF viewport)
    {
        if (_noticeLayout is null)
        {
            return;
        }

        var margin = (float)(HudLayout.Edge * _scale);
        var paddingX = 12f * _scale;
        var paddingY = 6f * _scale;
        var textWidth = _noticeLayout.Metrics.WidthIncludingTrailingWhitespace;
        var textHeight = _noticeLayout.Metrics.Height;
        var available = Math.Max(0f, viewport.Width - margin * 2f);
        var panelWidth = Math.Min(textWidth + paddingX * 2, available);
        if (panelWidth <= 0)
        {
            return;
        }

        var left = viewport.Left + Math.Max(margin, (viewport.Width - panelWidth) / 2f);
        var top = viewport.Top + margin + StatusLineHeight + 6f * _scale;
        var panel = new DrawingRectangleF(left, top, panelWidth, textHeight + paddingY * 2);
        deviceContext.FillRoundedRectangle(
            new RoundedRectangle(panel, 7f * _scale, 7f * _scale),
            _panelBrush!);
        deviceContext.DrawRoundedRectangle(
            new RoundedRectangle(panel, 7f * _scale, 7f * _scale),
            _noticeBrush!,
            1f * _scale);
        deviceContext.PushAxisAlignedClip(
            new RawRectF(panel.Left, panel.Top, panel.Right, panel.Bottom),
            AntialiasMode.PerPrimitive);
        deviceContext.DrawTextLayout(
            new Vector2(panel.Left + paddingX, panel.Top + paddingY),
            _noticeLayout,
            _noticeBrush!);
        deviceContext.PopAxisAlignedClip();
    }

    // ---------------------------------------------------------------------------------------
    // Keymap overlay
    // ---------------------------------------------------------------------------------------

    private void DrawOverlay(ID2D1DeviceContext deviceContext, DrawingRectangleF viewport)
    {
        if (_overlayLayouts.Count == 0 || viewport.Width <= 0 || viewport.Height <= 0)
        {
            return;
        }

        foreach (var (item, layout) in _overlayLayouts)
        {
            var x = viewport.Left + (float)(item.X * viewport.Width);
            var y = viewport.Top + (float)(item.Y * viewport.Height);
            var radiusX = (float)(item.RadiusX * viewport.Width);
            var radiusY = (float)(item.RadiusY * viewport.Height);

            switch (item.Shape)
            {
                case HudOverlayShape.Ring:
                    var ringX = radiusX;
                    var ringY = radiusY;
                    if (item.Radius > 0)
                    {
                        ringX = ringY = (float)(item.Radius * Math.Min(viewport.Width, viewport.Height));
                    }

                    if (ringX > 0 && ringY > 0)
                    {
                        DrawRing(deviceContext, x, y, ringX, ringY, _joystickBrush!, dashed: false);
                    }

                    break;

                case HudOverlayShape.Look:
                    if (radiusX > 0 && radiusY > 0)
                    {
                        DrawRing(deviceContext, x, y, radiusX, radiusY, _lookBrush!, dashed: true);
                    }

                    break;

                case HudOverlayShape.Path:
                    if (item.HasTarget)
                    {
                        var toX = viewport.Left + (float)(item.ToX * viewport.Width);
                        var toY = viewport.Top + (float)(item.ToY * viewport.Height);
                        deviceContext.DrawLine(
                            new Vector2(x, y),
                            new Vector2(toX, toY),
                            _chipOutlineBrush!,
                            4.5f * _scale);
                        if (_dashedStroke is not null)
                        {
                            deviceContext.DrawLine(
                                new Vector2(x, y),
                                new Vector2(toX, toY),
                                _pathBrush!,
                                2f * _scale,
                                _dashedStroke);
                        }
                        else
                        {
                            deviceContext.DrawLine(
                                new Vector2(x, y),
                                new Vector2(toX, toY),
                                _pathBrush!,
                                2f * _scale);
                        }

                        DrawDot(deviceContext, toX, toY, _pathBrush!);
                    }

                    break;
            }

            var accent = item.Shape switch
            {
                HudOverlayShape.Ring => _joystickBrush!,
                HudOverlayShape.Look => _lookBrush!,
                HudOverlayShape.Path => _pathBrush!,
                _ => _buttonBrush!,
            };

            // The look cap is anchored at cursorAt (already in item.X); never offset it from the
            // range circle. A zero-radius Look item means the live projection only draws the cap.
            DrawKeyCap(deviceContext, layout, item, x, y, viewport, accent);
        }
    }

    /// <summary>
    /// Draws one mapping point as an on-screen keycap containing the trigger key (C, M1, M2,
    /// WASD, …). Buttons use a squircle while joystick/look markers stay circular, so their role
    /// is recognisable at a glance over bright video.
    /// </summary>
    private void DrawKeyCap(
        ID2D1DeviceContext deviceContext,
        IDWriteTextLayout? layout,
        HudOverlayItem item,
        float x,
        float y,
        DrawingRectangleF viewport,
        ID2D1SolidColorBrush accent)
    {
        var diameter = GetKeyCapDiameter(item, viewport);
        var radius = diameter / 2;
        var cx = Math.Clamp(
            x,
            viewport.Left + radius + 2f * _scale,
            Math.Max(viewport.Left + radius + 2f * _scale, viewport.Right - radius - 2f * _scale));
        var cy = Math.Clamp(
            y,
            viewport.Top + radius + 2f * _scale,
            Math.Max(viewport.Top + radius + 2f * _scale, viewport.Bottom - radius - 2f * _scale));
        var center = new Vector2(cx, cy);

        if (item.Shape == HudOverlayShape.Button)
        {
            // Squircle keycaps read as physical keycaps and leave more room for text than a
            // circle at the same diameter.
            var outer = new DrawingRectangleF(
                cx - radius - 1.5f * _scale,
                cy - radius - 1.5f * _scale,
                diameter + 3f * _scale,
                diameter + 3f * _scale);
            var cap = new DrawingRectangleF(cx - radius, cy - radius, diameter, diameter);
            var corner = Math.Max(5f, diameter * 0.22f);
            deviceContext.FillRoundedRectangle(
                new RoundedRectangle(outer, corner + 2f * _scale, corner + 2f * _scale),
                _chipOutlineBrush!);
            deviceContext.FillRoundedRectangle(
                new RoundedRectangle(cap, corner, corner),
                _chipFillBrush!);
            deviceContext.DrawRoundedRectangle(
                new RoundedRectangle(cap, corner, corner),
                accent,
                1.8f * _scale);
        }
        else
        {
            // Joystick / look markers stay circular so their role is recognisable at a glance.
            deviceContext.FillEllipse(
                new Ellipse(center, radius + 2f * _scale, radius + 2f * _scale),
                _chipOutlineBrush!);
            deviceContext.FillEllipse(new Ellipse(center, radius, radius), _chipFillBrush!);
            deviceContext.DrawEllipse(new Ellipse(center, radius, radius), accent, 2f * _scale);
        }

        if (layout is null)
        {
            return;
        }

        var textX = cx - KeyCapTextWidth / 2 * _scale;
        var textY = cy - KeyCapTextHeight / 2 * _scale;
        deviceContext.PushAxisAlignedClip(
            new RawRectF(
                cx - radius + 3f * _scale,
                cy - radius + 2f * _scale,
                cx + radius - 3f * _scale,
                cy + radius - 2f * _scale),
            AntialiasMode.PerPrimitive);
        deviceContext.DrawTextLayout(new Vector2(textX, textY), layout, _titleBrush!);
        deviceContext.PopAxisAlignedClip();
    }

    private float GetKeyCapDiameter(HudOverlayItem item, DrawingRectangleF viewport)
    {
        var fallback = item.Shape == HudOverlayShape.Button ? 34f : 30f;
        var diameter = item.HasBox
            ? (float)Math.Min(item.Width * viewport.Width, item.Height * viewport.Height)
            : fallback * _scale;
        return Math.Clamp(diameter, (fallback - 6f) * _scale, 56f * _scale);
    }

    private void DrawRing(
        ID2D1DeviceContext deviceContext,
        float x,
        float y,
        float radiusX,
        float radiusY,
        ID2D1SolidColorBrush brush,
        bool dashed)
    {
        // A dark halo keeps the ring readable over bright video (and stands in for a dashed
        // style on the look circle, since D2D dashed strokes need an extra stroke-style object).
        deviceContext.DrawEllipse(
            new Ellipse(new Vector2(x, y), radiusX, radiusY),
            _chipOutlineBrush!,
            4.5f * _scale);
        if (dashed && _dashedStroke is not null)
        {
            deviceContext.DrawEllipse(
                new Ellipse(new Vector2(x, y), radiusX, radiusY),
                brush,
                1.6f * _scale,
                _dashedStroke);
        }
        else
        {
            deviceContext.DrawEllipse(
                new Ellipse(new Vector2(x, y), radiusX, radiusY),
                brush,
                2f * _scale);
        }
    }

    private void DrawDot(ID2D1DeviceContext deviceContext, float x, float y, ID2D1SolidColorBrush brush)
    {
        deviceContext.FillEllipse(
            new Ellipse(new Vector2(x, y), 6.5f * _scale, 6.5f * _scale),
            _chipOutlineBrush!);
        deviceContext.FillEllipse(
            new Ellipse(new Vector2(x, y), 4f * _scale, 4f * _scale),
            brush);
    }

    private static ViewportRect ToViewport(DrawingRectangleF rect) =>
        new(rect.Left, rect.Top, rect.Width, rect.Height);

    private bool Intersects(DrawingRectangleF a, DrawingRectangleF b)
    {
        var gap = 3f * _scale;
        return a.Left - gap < b.Right &&
               a.Right + gap > b.Left &&
               a.Top - gap < b.Bottom &&
               a.Bottom + gap > b.Top;
    }

    private IDWriteTextFormat CreateFormat(string family, FontWeight weight, float size)
    {
        return _write.CreateTextFormat(
            family,
            null,
            weight,
            DWriteFontStyle.Normal,
            FontStretch.Normal,
            size,
            "zh-CN");
    }

    private void EnsureLayouts(HudSnapshot snapshot)
    {
        if (_built is not null && _built.Equals(snapshot))
        {
            return;
        }

        _built = snapshot;

        var maxWidth = Math.Max(80f, MaxTitleWidth * _scale);
        var maxHeight = 4000f;

        _titleLayout?.Dispose();
        _noticeLayout?.Dispose();

        _hintLayout?.Dispose();
        _controlsLayout?.Dispose();
        _liveLayout?.Dispose();
        _modeLayout?.Dispose();
        _chipKeyLayout?.Dispose();
        _chipLabelLayout?.Dispose();
        foreach (var metric in _metricLayouts)
        {
            metric.Label.Dispose();
            metric.Value.Dispose();
        }

        _metricLayouts = [];
        _statusParts = [];

        _titleLayout = string.IsNullOrEmpty(snapshot.Title)
            ? null
            : CreateTruncatedLayout(snapshot.Title, _titleFormat, maxWidth);
        _noticeLayout = string.IsNullOrEmpty(snapshot.Notice)
            ? null
            : _write.CreateTextLayout(snapshot.Notice, _bodyFormat, maxWidth, maxHeight);
        _liveLayout = _write.CreateTextLayout("LIVE", _liveFormat, 80f * _scale, 24f * _scale);
        _controlsLayout = _write.CreateTextLayout("CONTROLS", _controlsFormat, 100f * _scale, 24f * _scale);
        _modeLayout = string.IsNullOrWhiteSpace(snapshot.Mode)
            ? null
            : _write.CreateTextLayout(
                "KEYMAP · " + snapshot.Mode,
                _modeFormat,
                Math.Max(80f, 250f * _scale),
                24f * _scale);
        _chipKeyLayout = _write.CreateTextLayout("F1", _chipKeyFormat, 60f * _scale, 24f * _scale);
        _chipLabelLayout = _write.CreateTextLayout("帮助", _chipLabelFormat, 80f * _scale, 24f * _scale);

        if (snapshot.Metrics is { Count: > 0 } metrics)
        {
            foreach (var metric in metrics.Take(4))
            {
                var label = _write.CreateTextLayout(
                    metric.Label,
                    _metricLabelFormat,
                    Math.Max(50f, 110f * _scale),
                    24f * _scale);
                var value = _write.CreateTextLayout(
                    metric.Value,
                    _metricValueFormat,
                    Math.Max(60f, 190f * _scale),
                    28f * _scale);
                _metricLayouts.Add(new MetricLayout(metric, label, value));
            }
        }

        _hintLayout = string.IsNullOrEmpty(snapshot.Hint)
            ? null
            : _write.CreateTextLayout(snapshot.Hint, _hintFormat, maxWidth * 6f, maxHeight);

        BuildStatusParts();
        BuildOverlayLayouts(snapshot);
    }

    /// <summary>
    /// Flattens the snapshot into status-line elements. The live dot and LIVE are always present;
    /// the source name disappears first when space runs out, then DECODE, LINK and RES.
    /// </summary>
    private void BuildStatusParts()
    {
        var parts = new List<StatusPart>
        {
            new(
                Text: null,
                TextBrush: null,
                Label: null,
                Value: null,
                ValueBrush: null,
                Width: StatusDotDiameter * _scale,
                Height: StatusDotDiameter * _scale,
                Dot: true,
                SeparatorBefore: false,
                DropRank: 0),
        };

        if (_liveLayout is not null)
        {
            parts.Add(new StatusPart(
                _liveLayout,
                _liveBrush,
                null,
                null,
                null,
                _liveLayout.Metrics.WidthIncludingTrailingWhitespace,
                _liveLayout.Metrics.Height,
                false,
                false,
                0));
        }

        if (_titleLayout is not null)
        {
            parts.Add(new StatusPart(
                _titleLayout,
                _bodyBrush,
                null,
                null,
                null,
                _titleLayout.Metrics.WidthIncludingTrailingWhitespace,
                _titleLayout.Metrics.Height,
                false,
                true,
                5));
        }

        var ranks = new[] { 0, 2, 3, 4 };
        for (var i = 0; i < _metricLayouts.Count && i < ranks.Length; i++)
        {
            var metric = _metricLayouts[i];
            parts.Add(new StatusPart(
                null,
                null,
                metric.Label,
                metric.Value,
                ToneBrush(metric.Metric.Tone),
                metric.Label.Metrics.WidthIncludingTrailingWhitespace +
                StatusCellGap * _scale +
                metric.Value.Metrics.WidthIncludingTrailingWhitespace,
                Math.Max(metric.Label.Metrics.Height, metric.Value.Metrics.Height),
                false,
                true,
                ranks[i]));
        }

        _statusParts = parts;
        _statusContentHeight = parts
            .Where(part => !part.Dot)
            .Select(part => part.Height)
            .DefaultIfEmpty(14f * _scale)
            .Max();
    }

    private void BuildOverlayLayouts(HudSnapshot snapshot)
    {
        foreach (var (_, layout) in _overlayLayouts)
        {
            layout?.Dispose();
        }

        _overlayLayouts = [];
        if (snapshot.Overlay is not { Count: > 0 } overlay)
        {
            return;
        }

        var labelWidth = KeyCapTextWidth * _scale;
        var labelHeight = KeyCapTextHeight * _scale;
        foreach (var item in overlay.Take(80))
        {
            var caption = item.KeyCaption;
            if (string.IsNullOrWhiteSpace(caption))
            {
                _overlayLayouts.Add((item.Clamp(), null));
                continue;
            }

            var format = caption.Length switch
            {
                <= 2 => _chipFormat,
                <= 3 => _chipFormatSmall,
                <= 5 => _chipFormatTiny,
                _ => _chipFormatMicro,
            };
            var layout = _write.CreateTextLayout(caption, format, labelWidth, labelHeight);
            _overlayLayouts.Add((item.Clamp(), layout));
        }
    }

    /// <summary>Creates a single-line layout, ellipsizing the text when it exceeds the width.</summary>
    private IDWriteTextLayout CreateTruncatedLayout(string text, IDWriteTextFormat format, float maxWidth)
    {
        var layout = _write.CreateTextLayout(text, format, Math.Max(1f, maxWidth), 64f);
        if (layout.Metrics.WidthIncludingTrailingWhitespace <= maxWidth)
        {
            return layout;
        }

        layout.Dispose();
        var low = 0;
        var high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            var candidate = text[..SafeCut(text, mid)] + "…";
            using var probe = _write.CreateTextLayout(candidate, format, Math.Max(1f, maxWidth), 64f);
            if (probe.Metrics.WidthIncludingTrailingWhitespace <= maxWidth)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        var cut = SafeCut(text, low);
        return _write.CreateTextLayout(text[..cut] + "…", format, Math.Max(1f, maxWidth), 64f);
    }

    /// <summary>Never split a surrogate pair (device names may contain emoji).</summary>
    private static int SafeCut(string text, int index)
    {
        if (index > 0 && index < text.Length && char.IsHighSurrogate(text[index - 1]))
        {
            return index - 1;
        }

        return index;
    }

    private ID2D1SolidColorBrush ToneBrush(HudMetricTone tone) => tone switch
    {
        HudMetricTone.Accent => _accentBrush!,
        HudMetricTone.Live => _liveBrush!,
        HudMetricTone.Warning => _warningBrush!,
        HudMetricTone.Danger => _dangerBrush!,
        _ => _titleBrush!,
    };

    public void Dispose()
    {
        _titleLayout?.Dispose();
        _noticeLayout?.Dispose();
        _hintLayout?.Dispose();
        _controlsLayout?.Dispose();
        _liveLayout?.Dispose();
        _modeLayout?.Dispose();
        _chipKeyLayout?.Dispose();
        _chipLabelLayout?.Dispose();
        foreach (var metric in _metricLayouts)
        {
            metric.Label.Dispose();
            metric.Value.Dispose();
        }

        _metricLayouts = [];
        foreach (var (_, layout) in _overlayLayouts)
        {
            layout?.Dispose();
        }

        _overlayLayouts = [];
        _panelBrush?.Dispose();
        _statusPanelBrush?.Dispose();
        _accentBrush?.Dispose();
        _titleBrush?.Dispose();
        _bodyBrush?.Dispose();
        _mutedBrush?.Dispose();
        _dividerBrush?.Dispose();
        _noticeBrush?.Dispose();
        _chipFillBrush?.Dispose();
        _chipOutlineBrush?.Dispose();
        _buttonBrush?.Dispose();
        _joystickBrush?.Dispose();
        _lookBrush?.Dispose();
        _pathBrush?.Dispose();
        _liveBrush?.Dispose();
        _warningBrush?.Dispose();
        _dangerBrush?.Dispose();
        _metricLabelBrush?.Dispose();
        _dashedStroke?.Dispose();
        _titleFormat.Dispose();
        _bodyFormat.Dispose();
        _hintFormat.Dispose();
        _liveFormat.Dispose();
        _controlsFormat.Dispose();
        _metricLabelFormat.Dispose();
        _metricValueFormat.Dispose();
        _modeFormat.Dispose();
        _chipKeyFormat.Dispose();
        _chipLabelFormat.Dispose();
        _chipFormat.Dispose();
        _chipFormatSmall.Dispose();
        _chipFormatTiny.Dispose();
        _chipFormatMicro.Dispose();
        _write.Dispose();
    }
}
