using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// HSV/OKLCH interactive color picker (<c>ArcColorPicker.wowui</c> + <c>ArcColorPicker.wowui.cs</c>)
/// featuring a 2D saturation/brightness pad, GPU spectrum hue slider, optional alpha slider,
/// live hex input + OKLCH coordinate readout, and the 8 curated Arc Design accent preset swatches.
/// </summary>
public partial class ArcColorPicker
{
    internal readonly record struct ColorPresetEntry(int Index, ColorRgba Color, bool IsSelected);

    private const float PadWidthPx = 224f;
    private const float PadHeightPx = 112f;
    private const float BarWidthPx = 224f;
    private const float BarHeightPx = 12f;

    private static readonly ColorRgba DefaultSeedColor = ArcPalette.GetSeed(ArcAccentPreset.Blue);

    private static readonly ColorRgba[] DefaultArcPresets =
    [
        ArcPalette.GetSeed(ArcAccentPreset.Neutral),
        ArcPalette.GetSeed(ArcAccentPreset.Violet),
        ArcPalette.GetSeed(ArcAccentPreset.Blue),
        ArcPalette.GetSeed(ArcAccentPreset.Green),
        ArcPalette.GetSeed(ArcAccentPreset.Amber),
        ArcPalette.GetSeed(ArcAccentPreset.Orange),
        ArcPalette.GetSeed(ArcAccentPreset.Coral),
        ArcPalette.GetSeed(ArcAccentPreset.Rose)
    ];

    private readonly ArcScopedState<float> _hue = new(215f);
    private readonly ArcScopedState<float> _sat = new(0.98f);
    private readonly ArcScopedState<float> _val = new(0.94f);
    private readonly ArcScopedState<float> _alpha = new(1f);
    private readonly ArcScopedState<string> _hexDraft = new(string.Empty);
    private readonly ArcPopupPortalHost _popupHost = new("ArcColorPickerPopup")
    {
        Kind = OverlayKind.Popover,
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        EstimatedWidth = 250f,
        EstimatedHeight = 264f
    };
    private NodeId _popupNode = NodeId.None;
    private NodeId _svPadNode = NodeId.None;
    private NodeId _svPathNode = NodeId.None;
    private NodeId _lastSvPathNode = NodeId.None;
    private NodeId _hueBarNode = NodeId.None;
    private NodeId _huePathNode = NodeId.None;
    private NodeId _alphaBarNode = NodeId.None;
    private NodeId _lastHuePathNode = NodeId.None;

    private bool _draggingSv;
    private bool _draggingHue;
    private bool _draggingAlpha;
    private bool _hasExplicitValue;
    private uint _lastObservedPacked;

    /// <summary>When true, displays the formatted hex text alongside the swatch in the trigger.</summary>
    public bool ShowHexText { get; set; } = true;

    /// <summary>Trigger size preset.</summary>
    public ArcControlSize Size { get; set; } = ArcControlSize.Medium;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Preferred anchor placement for the color picker popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Callback invoked when the color picker popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Resolved effective RGBA color (defaults to Arc Blue when <see cref="Value"/> is default-initialized).</summary>
    public ColorRgba EffectiveColor
    {
        get
        {
            var raw = Value;
            if (!_hasExplicitValue && raw.Packed == 0u)
            {
                return DefaultSeedColor;
            }
            return ShowAlpha ? raw : new ColorRgba(raw.R, raw.G, raw.B, 255);
        }
    }

    private ColorRgba EffectiveOpaqueColor
    {
        get
        {
            var c = EffectiveColor;
            return new ColorRgba(c.R, c.G, c.B, 255);
        }
    }

    private ColorRgba PureHueColor => HsvToRgba(_hue.Value, 1f, 1f, 1f);

    /// <summary>Formatted uppercase hex color string (<c>#RRGGBB</c> or <c>#RRGGBBAA</c>).</summary>
    public string FormattedHex => EffectiveColor.ToHex();

    private string HexInput
    {
        get
        {
            var draft = _hexDraft.Value;
            return !string.IsNullOrEmpty(draft) ? draft : FormattedHex;
        }
        set
        {
            var next = value ?? string.Empty;
            _hexDraft.Value = next;
            if (ColorRgba.TryParse(next.Trim(), out var parsed))
            {
                SetColor(parsed, clearDraft: false);
            }
        }
    }

    private string OklchReadout
    {
        get
        {
            var (l, c, h) = ArcOklch.FromColor(EffectiveOpaqueColor);
            return string.Format(CultureInfo.InvariantCulture, "L{0:0.00} C{1:0.00} H{2:0}", l, c, h);
        }
    }

    private float SvCursorX => Math.Clamp(_sat.Value, 0f, 1f) * PadWidthPx;
    private float SvCursorY => (1f - Math.Clamp(_val.Value, 0f, 1f)) * PadHeightPx;
    private float HueThumbX => Math.Clamp(_hue.Value / 360f, 0f, 1f) * BarWidthPx;
    private float AlphaThumbX => Math.Clamp(_alpha.Value, 0f, 1f) * BarWidthPx;
    private float AlphaFillWidth => AlphaThumbX;

    internal IReadOnlyList<ColorPresetEntry> PresetEntries
    {
        get
        {
            var list = Presets is { Count: > 0 } ? Presets : DefaultArcPresets;
            var current = EffectiveColor;
            var entries = new ColorPresetEntry[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var isSelected = c.R == current.R && c.G == current.G && c.B == current.B && (!ShowAlpha || c.A == current.A);
                entries[i] = new ColorPresetEntry(i, c, isSelected);
            }
            return entries;
        }
    }

    /// <summary>Sets the active RGBA color, updates HSV channels, and invokes <see cref="OnChange"/>.</summary>
    public void SetColor(ColorRgba color) => SetColor(color, clearDraft: true);

    private void SetColor(ColorRgba color, bool clearDraft)
    {
        if (Disabled) return;
        var effective = ShowAlpha ? color : new ColorRgba(color.R, color.G, color.B, 255);
        _hasExplicitValue = true;
        _lastObservedPacked = effective.Packed;
        SyncHsvFromColor(effective);
        if (clearDraft) _hexDraft.Value = string.Empty;
        Value = effective;
        OnChange?.Invoke(effective);
    }

    /// <summary>Sets the active color from HSV + alpha components (<c>hue: 0..360</c>, <c>sat/val/alpha: 0..1</c>).</summary>
    public void SetHsv(float hueDeg, float saturation, float value, float alpha = 1f)
    {
        if (Disabled) return;
        var h = ((hueDeg % 360f) + 360f) % 360f;
        var s = Math.Clamp(saturation, 0f, 1f);
        var v = Math.Clamp(value, 0f, 1f);
        var a = ShowAlpha ? Math.Clamp(alpha, 0f, 1f) : 1f;

        _hue.Value = h;
        _sat.Value = s;
        _val.Value = v;
        _alpha.Value = a;
        _hexDraft.Value = string.Empty;
        _hasExplicitValue = true;

        var rgba = HsvToRgba(h, s, v, a);
        _lastObservedPacked = rgba.Packed;
        Value = rgba;
        OnChange?.Invoke(rgba);
    }

    /// <summary>Sets the active color from perceptual OKLCH coordinates via <see cref="ArcOklch.ToColor"/>.</summary>
    public void SetOklch(double lightness, double chroma, double hueDeg, double alpha = 1.0)
    {
        var rgba = ArcOklch.ToColor(lightness, chroma, hueDeg, ShowAlpha ? alpha : 1.0);
        SetColor(rgba);
    }

    /// <summary>Parses a CSS color or hex string and commits it if valid.</summary>
    public bool TrySetHex(string hex)
    {
        if (Disabled || !ColorRgba.TryParse(hex, out var parsed)) return false;
        SetColor(parsed);
        return true;
    }

    /// <summary>Toggles the color picker popup open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled) return;
        var next = !Open;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void SyncHsvFromColor(ColorRgba c)
    {
        var r = c.R / 255f;
        var g = c.G / 255f;
        var b = c.B / 255f;
        var max = MathF.Max(r, MathF.Max(g, b));
        var min = MathF.Min(r, MathF.Min(g, b));
        var delta = max - min;

        var h = _hue.Peek();
        if (delta > 0.0001f)
        {
            if (max == r) h = 60f * (((g - b) / delta) % 6f);
            else if (max == g) h = 60f * (((b - r) / delta) + 2f);
            else h = 60f * (((r - g) / delta) + 4f);
            if (h < 0f) h += 360f;
        }

        _hue.Value = h;
        _sat.Value = max > 0.0001f ? delta / max : 0f;
        _val.Value = max;
        _alpha.Value = c.A / 255f;
    }

    private static ColorRgba HsvToRgba(float h, float s, float v, float a)
    {
        var c = v * s;
        var x = c * (1f - MathF.Abs(((h / 60f) % 2f) - 1f));
        var m = v - c;
        float r1, g1, b1;
        if (h < 60f) { r1 = c; g1 = x; b1 = 0f; }
        else if (h < 120f) { r1 = x; g1 = c; b1 = 0f; }
        else if (h < 180f) { r1 = 0f; g1 = c; b1 = x; }
        else if (h < 240f) { r1 = 0f; g1 = x; b1 = c; }
        else if (h < 300f) { r1 = x; g1 = 0f; b1 = c; }
        else { r1 = c; g1 = 0f; b1 = x; }

        return new ColorRgba(
            (byte)Math.Clamp(MathF.Round((r1 + m) * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round((g1 + m) * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round((b1 + m) * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(a * 255f), 0f, 255f));
    }

    private void UpdateSvFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _svPadNode.IsNone || !arena.IsAlive(_svPadNode)) return;
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _svPadNode);
        var w = box.Width > 1f ? box.Width : PadWidthPx;
        var h = box.Height > 1f ? box.Height : PadHeightPx;
        var s = Math.Clamp((evt.PointerX - box.X) / w, 0f, 1f);
        var v = 1f - Math.Clamp((evt.PointerY - box.Y) / h, 0f, 1f);
        SetHsv(_hue.Peek(), s, v, _alpha.Peek());
    }

    private void UpdateHueFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _hueBarNode.IsNone || !arena.IsAlive(_hueBarNode)) return;
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _hueBarNode);
        var w = box.Width > 1f ? box.Width : BarWidthPx;
        var ratio = Math.Clamp((evt.PointerX - box.X) / w, 0f, 1f);
        SetHsv(ratio * 360f, _sat.Peek(), _val.Peek(), _alpha.Peek());
    }

    private void UpdateAlphaFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _alphaBarNode.IsNone || !arena.IsAlive(_alphaBarNode)) return;
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _alphaBarNode);
        var w = box.Width > 1f ? box.Width : BarWidthPx;
        var ratio = Math.Clamp((evt.PointerX - box.X) / w, 0f, 1f);
        SetHsv(_hue.Peek(), _sat.Peek(), _val.Peek(), ratio);
    }

    private void HandleSvDown(RoutedEvent evt)
    {
        if (Disabled) return;
        _draggingSv = true;
        if (MountedArena is { } arena && !_svPadNode.IsNone && arena.IsAlive(_svPadNode))
        {
            arena.SetPointerCapture(_svPadNode, evt.PointerId);
        }
        UpdateSvFromPointer(evt);
    }

    private void HandleSvMove(RoutedEvent evt)
    {
        if (_draggingSv && !Disabled) UpdateSvFromPointer(evt);
    }

    private void HandleSvUp(RoutedEvent evt)
    {
        if (!_draggingSv) return;
        _draggingSv = false;
        if (MountedArena is { } arena && !_svPadNode.IsNone && arena.IsAlive(_svPadNode))
        {
            arena.ReleasePointerCapture(_svPadNode, evt.PointerId);
        }
    }

    private void HandleHueDown(RoutedEvent evt)
    {
        if (Disabled) return;
        _draggingHue = true;
        if (MountedArena is { } arena && !_hueBarNode.IsNone && arena.IsAlive(_hueBarNode))
        {
            arena.SetPointerCapture(_hueBarNode, evt.PointerId);
        }
        UpdateHueFromPointer(evt);
    }

    private void HandleHueMove(RoutedEvent evt)
    {
        if (_draggingHue && !Disabled) UpdateHueFromPointer(evt);
    }

    private void HandleHueUp(RoutedEvent evt)
    {
        if (!_draggingHue) return;
        _draggingHue = false;
        if (MountedArena is { } arena && !_hueBarNode.IsNone && arena.IsAlive(_hueBarNode))
        {
            arena.ReleasePointerCapture(_hueBarNode, evt.PointerId);
        }
    }

    private void HandleAlphaDown(RoutedEvent evt)
    {
        if (Disabled || !ShowAlpha) return;
        _draggingAlpha = true;
        if (MountedArena is { } arena && !_alphaBarNode.IsNone && arena.IsAlive(_alphaBarNode))
        {
            arena.SetPointerCapture(_alphaBarNode, evt.PointerId);
        }
        UpdateAlphaFromPointer(evt);
    }

    private void HandleAlphaMove(RoutedEvent evt)
    {
        if (_draggingAlpha && !Disabled) UpdateAlphaFromPointer(evt);
    }

    private void HandleAlphaUp(RoutedEvent evt)
    {
        if (!_draggingAlpha) return;
        _draggingAlpha = false;
        if (MountedArena is { } arena && !_alphaBarNode.IsNone && arena.IsAlive(_alphaBarNode))
        {
            arena.ReleasePointerCapture(_alphaBarNode, evt.PointerId);
        }
    }

    private void HandleTriggerClick(RoutedEvent evt)
    {
        if (Disabled) return;
        evt.StopPropagation();
        ToggleOpen();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Escape && Open)
        {
            Open = false;
            OnOpenChange?.Invoke(false);
            evt.PreventDefault();
        }
    }

    private static NodeVectorPathSpec BuildHueSpectrumSpec()
    {
        const int segments = 36;
        var layers = new VectorPathLayer[segments];
        var segW = BarWidthPx / segments;
        for (var i = 0; i < segments; i++)
        {
            var x0 = i * segW;
            var x1 = x0 + segW + 0.5f;
            var builder = new VectorPathBuilder(5);
            builder.MoveTo(x0, 0f)
                   .LineTo(x1, 0f)
                   .LineTo(x1, BarHeightPx)
                   .LineTo(x0, BarHeightPx)
                   .Close();
            var color = HsvToRgba((i / (float)segments) * 360f, 1f, 1f, 1f);
            layers[i] = new VectorPathLayer(
                builder.Build(),
                ViewBoxWidth: BarWidthPx,
                ViewBoxHeight: BarHeightPx,
                FillRgba: color.Packed,
                UseCurrentColorForFill: false);
        }
        return new NodeVectorPathSpec(layers);
    }

    private static readonly NodeVectorPathSpec SharedHueSpectrumSpec = BuildHueSpectrumSpec();

    private static NodeVectorPathSpec BuildSvOverlaySpec()
    {
        // Exact 2D HSV gradient over PureHueColor background:
        // 1) Horizontal white fade (alpha 1 -> 0) provides saturation axis S: 0..1.
        // 2) Vertical black fade (alpha 0 -> 1) provides value/brightness axis V: 1..0.
        const int satSteps = 28;
        const int valSteps = 24;
        var layers = new VectorPathLayer[satSteps + valSteps];

        var satW = PadWidthPx / satSteps;
        for (var i = 0; i < satSteps; i++)
        {
            var x0 = i * satW;
            var x1 = x0 + satW + 0.5f;
            var builder = new VectorPathBuilder(5);
            builder.MoveTo(x0, 0f)
                   .LineTo(x1, 0f)
                   .LineTo(x1, PadHeightPx)
                   .LineTo(x0, PadHeightPx)
                   .Close();
            var t = (i + 0.5f) / satSteps;
            var alpha = (byte)Math.Clamp(MathF.Round((1f - t) * 255f), 0f, 255f);
            var color = new ColorRgba(255, 255, 255, alpha);
            layers[i] = new VectorPathLayer(
                builder.Build(),
                ViewBoxWidth: PadWidthPx,
                ViewBoxHeight: PadHeightPx,
                FillRgba: color.Packed,
                UseCurrentColorForFill: false);
        }

        var valH = PadHeightPx / valSteps;
        for (var j = 0; j < valSteps; j++)
        {
            var y0 = j * valH;
            var y1 = y0 + valH + 0.5f;
            var builder = new VectorPathBuilder(5);
            builder.MoveTo(0f, y0)
                   .LineTo(PadWidthPx, y0)
                   .LineTo(PadWidthPx, y1)
                   .LineTo(0f, y1)
                   .Close();
            var t = (j + 0.5f) / valSteps;
            var alpha = (byte)Math.Clamp(MathF.Round(t * 255f), 0f, 255f);
            var color = new ColorRgba(0, 0, 0, alpha);
            layers[satSteps + j] = new VectorPathLayer(
                builder.Build(),
                ViewBoxWidth: PadWidthPx,
                ViewBoxHeight: PadHeightPx,
                FillRgba: color.Packed,
                UseCurrentColorForFill: false);
        }

        return new NodeVectorPathSpec(layers);
    }

    private static readonly NodeVectorPathSpec SharedSvOverlaySpec = BuildSvOverlaySpec();

    private void SyncHueSpectrum(NodeArena arena)
    {
        if (!_lastHuePathNode.IsNone && _lastHuePathNode != _huePathNode)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _lastHuePathNode);
        }
        _lastHuePathNode = _huePathNode;
        if (!_huePathNode.IsNone && arena.IsAlive(_huePathNode))
        {
            VectorPathTable.For(arena).Set(arena, _huePathNode, SharedHueSpectrumSpec);
        }

        if (!_lastSvPathNode.IsNone && _lastSvPathNode != _svPathNode)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _lastSvPathNode);
        }
        _lastSvPathNode = _svPathNode;
        if (!_svPathNode.IsNone && arena.IsAlive(_svPathNode))
        {
            VectorPathTable.For(arena).Set(arena, _svPathNode, SharedSvOverlaySpec);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _hasExplicitValue = Value.Packed != 0u;
        _lastObservedPacked = Value.Packed;
        SyncHsvFromColor(EffectiveColor);
        _hue.Attach(ref disposables);
        _sat.Attach(ref disposables);
        _val.Attach(ref disposables);
        _alpha.Attach(ref disposables);
        _hexDraft.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextVal = Value;
            if (nextVal.Packed != _lastObservedPacked)
            {
                _lastObservedPacked = nextVal.Packed;
                _hasExplicitValue = true;
                SyncHsvFromColor(EffectiveColor);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Open;
            if (!arena.IsAlive(rootNode)) return;
            SyncHueSpectrum(arena);
        }, scheduler));

        _popupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => Open,
            getPopupNode: () => _popupNode,
            getAnchorNode: () => TriggerNode,
            getViewportRect: () => ResolveViewportRect(ViewportRect),
            refreshPopup: (a, popup) =>
            {
                var theme = CurrentTheme;
                var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
                var token = ArcPickerToken.FromGlobal(in globalToken);
                ApplyExtendedLayoutTree(a, popup, in token);
                StyleResolver.ResolveTree(a, popup);
                SyncHueSpectrum(a);
            },
            onDismissed: () =>
            {
                if (Open)
                {
                    Open = false;
                    OnOpenChange?.Invoke(false);
                }
            },
            isBlocked: () => Disabled || AmbientDisabled);

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: "ColorPicker",
                value: FormattedHex,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_lastHuePathNode.IsNone)
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _lastHuePathNode);
            }
            if (!_lastSvPathNode.IsNone)
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _lastSvPathNode);
            }
            _lastHuePathNode = NodeId.None;
            _lastSvPathNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var globalToken = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcPickerToken.FromGlobal(in globalToken);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }
}
