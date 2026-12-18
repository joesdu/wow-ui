using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Display and serialization color format for <see cref="AntColorPicker"/>.</summary>
public enum AntColorFormat : byte
{
    Hex = 0,
    Rgb = 1,
    Hsb = 2
}

/// <summary>Named group of preset swatches displayed inside <see cref="AntColorPicker"/>.</summary>
public sealed record AntColorPreset(string Label, IReadOnlyList<ColorRgba> Colors);

/// <summary>
/// Ant Design v5 ColorPicker (<c>AntColorPicker.wowui</c> + <c>AntColorPicker.wowui.cs</c>)
/// featuring pure-C# HSV/RGB/HEX conversion, Hue/Saturation/Brightness/Alpha manipulation,
/// preset swatches, allow-clear, and an anchored picker overlay via <see cref="PortalOverlayManager"/>.
/// </summary>
public partial class AntColorPicker
{
    private readonly ScopedState<ColorRgba> _uncontrolledColor = new(ColorRgba.FromHex("#1677FF"));
    private readonly ScopedState<AntColorFormat> _activeFormat = new(AntColorFormat.Hex);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private NodeId _readoutNode = NodeId.None;
    private AntSlider? _hueSlider;
    private AntSlider? _alphaSlider;
    private bool _syncingSliders;
    private float _hue;
    private float _saturation = 1f;
    private float _brightness = 1f;
    private float _alpha = 1f;

    /// <summary>Optional preset color groups shown inside the picker panel.</summary>
    public IReadOnlyList<AntColorPreset>? Presets { get; set; }

    /// <summary>Optional external <see cref="PortalOverlayManager"/>.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _overlayManager;
        set
        {
            if (ReferenceEquals(_overlayManager, value)) return;
            _overlayManager = value;
            if (MountedArena is { } arena && value is not null && !ReferenceEquals(_activeOverlays, value))
            {
                ClosePanel();
                _activeOverlays = value;
                if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
                {
                    arena.DestroySubtree(_ownedPortalRoot);
                    _ownedPortalRoot = NodeId.None;
                }
            }
        }
    }

    /// <summary>Optional viewport rectangle for popup positioning (auto-detected from root arena bounds when unset).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>True while the color picker popover is open.</summary>
    public bool IsPanelOpen => _openEntry is not null;

    /// <summary>Active resolved color value.</summary>
    public ColorRgba CurrentColor => Value ?? _uncontrolledColor.Value;

    /// <summary>Active display format (<c>Hex</c>, <c>Rgb</c>, or <c>Hsb</c>).</summary>
    public AntColorFormat ActiveFormat => _activeFormat.Value;

    /// <summary>Active color formatted per <see cref="ActiveFormat"/>.</summary>
    public string FormattedColor => FormatColor(CurrentColor, ActiveFormat);

    /// <summary>Updates the selected color directly and synchronizes internal HSB components.</summary>
    public void SetColor(ColorRgba color)
    {
        if (Disabled) return;
        if (DisabledAlpha) color = new ColorRgba(color.R, color.G, color.B, 255);
        SyncHsbFromRgba(color);
        if (!Value.HasValue) _uncontrolledColor.Value = color;
        SyncReadoutNode();
        SyncOpenSliders();
        OnChange?.Invoke(color, FormatColor(color, ActiveFormat));
    }

    /// <summary>Updates the selected color from HSB + alpha components (<c>h: 0..360</c>, <c>s/b/a: 0..1</c>).</summary>
    public void SetHsb(float hueDeg, float saturation, float brightness, float alpha = 1f)
    {
        if (Disabled) return;
        _hue = ((hueDeg % 360f) + 360f) % 360f;
        _saturation = Math.Clamp(saturation, 0f, 1f);
        _brightness = Math.Clamp(brightness, 0f, 1f);
        _alpha = DisabledAlpha ? 1f : Math.Clamp(alpha, 0f, 1f);
        var next = HsbToRgba(_hue, _saturation, _brightness, _alpha);
        if (!Value.HasValue) _uncontrolledColor.Value = next;
        SyncReadoutNode();
        OnChange?.Invoke(next, FormatColor(next, ActiveFormat));
    }

    /// <summary>Parses a CSS color string (<c>#RRGGBB</c>, <c>rgb()</c>, <c>hsl()</c>) and commits it.</summary>
    public bool TrySetColorText(string text)
    {
        if (!ColorRgba.TryParse(text, out var parsed)) return false;
        SetColor(parsed);
        return true;
    }

    /// <summary>Switches display format and notifies <see cref="OnFormatChange"/>.</summary>
    public void SetFormat(AntColorFormat format)
    {
        if (_activeFormat.Peek() == format) return;
        _activeFormat.Value = format;
        SyncReadoutNode();
        OnFormatChange?.Invoke(format);
    }

    /// <summary>Clears the color to transparent when <see cref="AllowClear"/> is enabled.</summary>
    public void Clear()
    {
        if (!AllowClear || Disabled) return;
        var empty = new ColorRgba(0, 0, 0, 0);
        SyncHsbFromRgba(empty);
        if (!Value.HasValue) _uncontrolledColor.Value = empty;
        SyncReadoutNode();
        SyncOpenSliders();
        OnClear?.Invoke();
        OnChange?.Invoke(empty, FormatColor(empty, ActiveFormat));
    }

    private void SyncOpenSliders()
    {
        if (_syncingSliders) return;
        _syncingSliders = true;
        try
        {
            _hueSlider?.SetValue(_hue);
            _alphaSlider?.SetValue(_alpha * 100f);
        }
        finally
        {
            _syncingSliders = false;
        }
    }

    private void SyncReadoutNode()
    {
        if (MountedArena is { } arena && !_readoutNode.IsNone && arena.IsAlive(_readoutNode))
        {
            arena.SetText(_readoutNode, FormattedColor);
        }
    }

    /// <summary>Opens the anchored color picker panel.</summary>
    public void OpenPanel()
    {
        if (Disabled || _openEntry is not null || MountedArena is not { } arena || _activeOverlays is null || _triggerNode.IsNone) return;

        var clsPanel = CssAtomRegistry.Intern("ant-color-picker-panel");
        var clsPresets = CssAtomRegistry.Intern("ant-color-picker-presets");
        var clsDot = CssAtomRegistry.Intern("ant-color-picker-preset-dot");
        var clsFooter = CssAtomRegistry.Intern("ant-color-picker-footer");
        var clsReadout = CssAtomRegistry.Intern("ant-color-picker-readout");

        var hasMultiGroupPresets = Presets is { Count: > 1 };
        var presetRowsHeight = Presets is { Count: > 0 } ? Presets.Count * 36f : 32f;
        var padHeight = 96f;
        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Popover,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: 258f,
            popupHeight: (DisabledAlpha ? 132f : 164f) + padHeight + (hasMultiGroupPresets ? presetRowsHeight - 32f : 0f),
            placement: OverlayPlacement.BottomLeft,
            offset: 6f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var panel = c.CreateElement(ElementTag.Div, "ant-color-picker-panel");
                StyleResolver.SetNodeScope(arena, panel, StyleKey.ScopeId);
                arena.ToggleClass(panel, clsPanel, true);
                c.AttachChild(host, panel, before);

                // 2D Saturation (X) / Brightness (Y) interactive color pad
                var sbPad = c.CreateElement(ElementTag.Div, "ant-color-picker-sb-pad");
                StyleResolver.SetNodeScope(arena, sbPad, StyleKey.ScopeId);
                StyleResolver.SetInlineStyle(arena, sbPad, new StyleDeclaration
                {
                    Width = 220f,
                    Height = 88f,
                    BorderRadius = 4f,
                    Background = HsbToRgba(_hue, MathF.Max(0.25f, _saturation), MathF.Max(0.25f, _brightness), 1f)
                });
                arena.AppendChild(panel, sbPad);

                var sbDragging = false;
                void UpdateSbFromPointer(RoutedEvent evt)
                {
                    var vp = OverlayPositioner.ComputeNodeViewportRect(arena, sbPad);
                    var w = vp.Width > 1f ? vp.Width : 220f;
                    var h = vp.Height > 1f ? vp.Height : 88f;
                    var nextS = Math.Clamp((evt.PointerX - vp.X) / w, 0f, 1f);
                    var nextB = 1f - Math.Clamp((evt.PointerY - vp.Y) / h, 0f, 1f);
                    var nextA = _alpha <= 0.001f ? 1f : _alpha;
                    SetHsb(_hue, nextS, nextB, nextA);
                    if (arena.IsAlive(sbPad))
                    {
                        StyleResolver.SetInlineStyle(arena, sbPad, new StyleDeclaration
                        {
                            Width = 220f,
                            Height = 88f,
                            BorderRadius = 4f,
                            Background = HsbToRgba(_hue, _saturation, _brightness, 1f)
                        });
                        StyleResolver.ResolveNode(arena, sbPad);
                    }
                }
                void OnSbDown(RoutedEvent evt)
                {
                    sbDragging = true;
                    arena.SetPointerCapture(sbPad, evt.PointerId);
                    UpdateSbFromPointer(evt);
                }
                void OnSbMove(RoutedEvent evt) { if (sbDragging) UpdateSbFromPointer(evt); }
                void OnSbUp(RoutedEvent evt)
                {
                    if (!sbDragging) return;
                    sbDragging = false;
                    arena.ReleasePointerCapture(sbPad, evt.PointerId);
                }
                void OnSbLostCapture(RoutedEvent _) => sbDragging = false;
                arena.AddEventListener(sbPad, EventKind.PointerDown, OnSbDown);
                arena.AddEventListener(sbPad, EventKind.PointerMove, OnSbMove);
                arena.AddEventListener(sbPad, EventKind.PointerUp, OnSbUp);
                arena.AddEventListener(sbPad, EventKind.LostPointerCapture, OnSbLostCapture);
                d.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(sbPad))
                    {
                        arena.RemoveEventListener(sbPad, EventKind.PointerDown, OnSbDown);
                        arena.RemoveEventListener(sbPad, EventKind.PointerMove, OnSbMove);
                        arena.RemoveEventListener(sbPad, EventKind.PointerUp, OnSbUp);
                        arena.RemoveEventListener(sbPad, EventKind.LostPointerCapture, OnSbLostCapture);
                    }
                }));

                var hueSlider = new AntSlider
                {
                    Min = 0f,
                    Max = 360f,
                    Step = 1f,
                    DefaultValue = _hue,
                    TrackLengthPx = 220f,
                    OnChange = h =>
                    {
                        if (_syncingSliders) return;
                        // Recover from cleared transparent black so dragging hue immediately yields a visible color
                        var s = (_brightness <= 0.001f || _alpha <= 0.001f) ? 1f : _saturation;
                        var b = (_brightness <= 0.001f || _alpha <= 0.001f) ? 1f : _brightness;
                        var a = _alpha <= 0.001f ? 1f : _alpha;
                        SetHsb(h, s, b, a);
                        if (arena.IsAlive(sbPad))
                        {
                            StyleResolver.SetInlineStyle(arena, sbPad, new StyleDeclaration
                            {
                                Width = 220f,
                                Height = 88f,
                                BorderRadius = 4f,
                                Background = HsbToRgba(_hue, _saturation, _brightness, 1f)
                            });
                            StyleResolver.ResolveNode(arena, sbPad);
                        }
                    }
                };
                _hueSlider = hueSlider;
                c.MountChild(hueSlider, panel, ref d);

                AntSlider? alphaSlider = null;
                if (!DisabledAlpha)
                {
                    alphaSlider = new AntSlider
                    {
                        Min = 0f,
                        Max = 100f,
                        Step = 1f,
                        DefaultValue = _alpha * 100f,
                        TrackLengthPx = 220f,
                        OnChange = a => { if (!_syncingSliders) SetHsb(_hue, _saturation, _brightness, a / 100f); }
                    };
                    _alphaSlider = alphaSlider;
                    c.MountChild(alphaSlider, panel, ref d);
                }

                var groups = Presets is { Count: > 0 }
                    ? Presets
                    : new[]
                    {
                        new AntColorPreset("Recommended",
                        [
                            ColorRgba.FromHex("#1677FF"), ColorRgba.FromHex("#52C41A"), ColorRgba.FromHex("#FAAD14"),
                            ColorRgba.FromHex("#FF4D4F"), ColorRgba.FromHex("#722ED1"), ColorRgba.FromHex("#13C2C2"),
                            ColorRgba.FromHex("#EB2F96"), ColorRgba.FromHex("#262626")
                        ])
                    };

                for (var g = 0; g < groups.Count; g++)
                {
                    var group = groups[g];
                    if (groups.Count > 1 && !string.IsNullOrWhiteSpace(group.Label))
                    {
                        var gLabel = c.CreateText(panel, group.Label, "ant-color-picker-preset-label");
                        StyleResolver.SetInlineStyle(arena, gLabel, new StyleDeclaration
                        {
                            FontSize = CurrentTheme.Alias.FontSizeSM,
                            Color = CurrentTheme.Alias.ColorTextSecondary
                        });
                    }

                    var presetsRow = c.CreateElement(ElementTag.Div, "ant-color-picker-presets");
                    StyleResolver.SetNodeScope(arena, presetsRow, StyleKey.ScopeId);
                    arena.ToggleClass(presetsRow, clsPresets, true);
                    arena.AppendChild(panel, presetsRow);

                    var palette = group.Colors;
                    for (var i = 0; i < palette.Count; i++)
                    {
                        var swatchColor = palette[i];
                        var dot = c.CreateElement(ElementTag.Button, "ant-color-picker-preset-dot");
                        StyleResolver.SetNodeScope(arena, dot, StyleKey.ScopeId);
                        arena.ToggleClass(dot, clsDot, true);
                        StyleResolver.SetInlineStyle(arena, dot, new StyleDeclaration { Background = swatchColor });
                        arena.AppendChild(presetsRow, dot);
                        void OnPick(RoutedEvent _) => SetColor(swatchColor);
                        arena.AddEventListener(dot, EventKind.Click, OnPick);
                        d.Add(new ActionDisposable(() => { if (arena.IsAlive(dot)) arena.RemoveEventListener(dot, EventKind.Click, OnPick); }));
                    }
                }

                var footer = c.CreateElement(ElementTag.Div, "ant-color-picker-footer");
                StyleResolver.SetNodeScope(arena, footer, StyleKey.ScopeId);
                arena.ToggleClass(footer, clsFooter, true);
                arena.AppendChild(panel, footer);
                _readoutNode = c.CreateText(footer, FormattedColor, "ant-color-picker-value-readout");
                StyleResolver.SetNodeScope(arena, _readoutNode, StyleKey.ScopeId);
                arena.ToggleClass(_readoutNode, clsReadout, true);

                var theme = CurrentTheme;
                var cache = ResolveStyleCache();
                hueSlider.ApplyTheme(arena, in theme, cache);
                alphaSlider?.ApplyTheme(arena, in theme, cache);
                if (AllowClear)
                {
                    var clearBtn = new AntButton { Text = "Clear", Size = AntButtonSize.Small, OnClick = Clear };
                    c.MountChild(clearBtn, footer, ref d);
                    clearBtn.ApplyTheme(arena, in theme, cache);
                }
                StyleResolver.ResolveTree(arena, panel);
            },
            onClosed: (_, _) => { _openEntry = null; _readoutNode = NodeId.None; _hueSlider = null; _alphaSlider = null; });
    }

    public void ClosePanel()
    {
        if (_openEntry is not null && _activeOverlays is not null)
        {
            var e = _openEntry;
            _openEntry = null;
            _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
        }
    }

    public void TogglePanel()
    {
        if (IsPanelOpen) ClosePanel();
        else OpenPanel();
    }

    /// <summary>Converts HSB + alpha (<c>h:0..360, s/b/a:0..1</c>) to <see cref="ColorRgba"/>.</summary>
    public static ColorRgba HsbToRgba(float h, float s, float v, float a = 1f)
    {
        var hh = (((h % 360f) + 360f) % 360f) / 60f;
        var c = v * s;
        var x = c * (1f - MathF.Abs((hh % 2f) - 1f));
        var m = v - c;
        (float r, float g, float b) = hh switch
        {
            < 1f => (c, x, 0f),
            < 2f => (x, c, 0f),
            < 3f => (0f, c, x),
            < 4f => (0f, x, c),
            < 5f => (x, 0f, c),
            _ => (c, 0f, x)
        };
        return new ColorRgba(
            (byte)MathF.Round((r + m) * 255f),
            (byte)MathF.Round((g + m) * 255f),
            (byte)MathF.Round((b + m) * 255f),
            (byte)MathF.Round(Math.Clamp(a, 0f, 1f) * 255f));
    }

    /// <summary>Formats <paramref name="c"/> as HEX, RGB(A), or HSB string.</summary>
    public static string FormatColor(ColorRgba c, AntColorFormat fmt) => fmt switch
    {
        AntColorFormat.Rgb => c.A < 255
            ? string.Format(CultureInfo.InvariantCulture, "rgba({0}, {1}, {2}, {3:0.##})", c.R, c.G, c.B, c.A / 255f)
            : string.Format(CultureInfo.InvariantCulture, "rgb({0}, {1}, {2})", c.R, c.G, c.B),
        AntColorFormat.Hsb => FormatHsb(c),
        _ => c.A < 255
            ? $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}"
            : $"#{c.R:X2}{c.G:X2}{c.B:X2}"
    };

    private static string FormatHsb(ColorRgba c)
    {
        RgbaToHsb(c, out var h, out var s, out var b);
        return string.Format(CultureInfo.InvariantCulture, "hsb({0}, {1}%, {2}%)",
            MathF.Round(h), MathF.Round(s * 100f), MathF.Round(b * 100f));
    }

    private static void RgbaToHsb(ColorRgba c, out float h, out float s, out float b)
    {
        var rf = c.R / 255f;
        var gf = c.G / 255f;
        var bf = c.B / 255f;
        var max = MathF.Max(rf, MathF.Max(gf, bf));
        var min = MathF.Min(rf, MathF.Min(gf, bf));
        var delta = max - min;

        b = max;
        s = max <= 0.0001f ? 0f : delta / max;
        if (delta <= 0.0001f) h = 0f;
        else if (max == rf) h = 60f * (((gf - bf) / delta) % 6f);
        else if (max == gf) h = 60f * (((bf - rf) / delta) + 2f);
        else h = 60f * (((rf - gf) / delta) + 4f);
        if (h < 0f) h += 360f;
    }

    private void SyncHsbFromRgba(ColorRgba c)
    {
        RgbaToHsb(c, out _hue, out _saturation, out _brightness);
        _alpha = c.A / 255f;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var initial = Value ?? (DefaultValue.Packed != 0 ? DefaultValue : ColorRgba.FromHex("#1677FF"));
        _uncontrolledColor.Value = initial;
        _activeFormat.Value = Format;
        SyncHsbFromRgba(initial);
        _uncontrolledColor.Attach(ref disposables);
        _activeFormat.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null)
        {
            _activeOverlays = OverlayManager;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-colorpicker-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            ClosePanel();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Button, name: "Color Picker", value: FormattedColor, isEnabled: !Disabled, isFocusable: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = ColorPickerToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
