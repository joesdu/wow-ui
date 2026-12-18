using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 TimePicker (<c>AntTimePicker.wowui</c> + <c>AntTimePicker.wowui.cs</c>)
/// with Hour/Minute/Second step columns, 12/24-hour formatting, controllable <see cref="TimeProvider"/> Now action,
/// allow-clear, and anchored overlay via <see cref="PortalOverlayManager"/>.
/// </summary>
public partial class AntTimePicker
{
    private readonly ScopedState<TimeOnly?> _uncontrolledTime = new(null);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;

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

    /// <summary>Controllable clock used by <see cref="SelectNow"/>.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Active selected time value.</summary>
    public TimeOnly? CurrentTime => Value ?? _uncontrolledTime.Value;

    /// <summary>True while the time picker popup is open.</summary>
    public bool IsPanelOpen => _openEntry is not null;

    /// <summary>Formatted active time string (empty when unset).</summary>
    public string FormattedTime => CurrentTime.HasValue ? FormatTime(CurrentTime.Value) : string.Empty;

    private string DisplayText => CurrentTime.HasValue
        ? FormatTime(CurrentTime.Value)
        : (Placeholder ?? AntConfigContext.GetLocale(MountedArena).TimePlaceholder);

    /// <summary>Commits <paramref name="next"/> and raises <see cref="OnChange"/>.</summary>
    public void SelectTime(TimeOnly? next)
    {
        if (Disabled) return;
        if (!Value.HasValue) _uncontrolledTime.Value = next;
        OnChange?.Invoke(next, next.HasValue ? FormatTime(next.Value) : string.Empty);
    }

    public void SelectNow()
    {
        var now = TimeProvider.GetLocalNow();
        SelectTime(new TimeOnly(now.Hour, now.Minute, now.Second));
        ClosePanel();
    }

    public void Clear()
    {
        SelectTime(null);
        ClosePanel();
    }

    public void OpenPanel()
    {
        if (Disabled || _openEntry is not null || MountedArena is not { } arena || _activeOverlays is null || _triggerNode.IsNone) return;

        var clsPanel = CssAtomRegistry.Intern("ant-time-panel");
        var clsCols = CssAtomRegistry.Intern("ant-time-columns");
        var clsCol = CssAtomRegistry.Intern("ant-time-col");
        var clsCell = CssAtomRegistry.Intern("ant-time-cell");
        var clsSel = CssAtomRegistry.Intern("ant-time-cell-selected");
        var clsDivider = CssAtomRegistry.Intern("ant-time-divider");
        var clsFooter = CssAtomRegistry.Intern("ant-time-footer");

        var cur = CurrentTime ?? new TimeOnly(0, 0, 0);
        var locale = AntConfigContext.GetLocale(arena);

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Popover,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: 200f,
            popupHeight: 242f,
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var panel = c.CreateElement(ElementTag.Div, "ant-time-panel");
                StyleResolver.SetNodeScope(arena, panel, StyleKey.ScopeId);
                arena.ToggleClass(panel, clsPanel, true);
                c.AttachChild(host, panel, before);

                var cols = c.CreateElement(ElementTag.Div, "ant-time-columns");
                StyleResolver.SetNodeScope(arena, cols, StyleKey.ScopeId);
                arena.ToggleClass(cols, clsCols, true);
                arena.AppendChild(panel, cols);

                void BuildCol(ref ComponentMountContext ctxRef, ref DisposableBag bagRef, int maxExclusive, int step, int selectedVal, Action<int> onPick)
                {
                    var col = ctxRef.CreateElement(ElementTag.ScrollView, "ant-time-col");
                    StyleResolver.SetNodeScope(arena, col, StyleKey.ScopeId);
                    arena.ToggleClass(col, clsCol, true);
                    arena.AppendChild(cols, col);
                    var scroller = new ScrollViewController(arena, col, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
                    bagRef.Add(scroller);
                    void OnColWheel(RoutedEvent evt)
                    {
                        if (evt.DeltaY == 0f) return;
                        scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
                        evt.StopPropagation();
                    }
                    arena.AddEventListener(col, EventKind.Scroll, OnColWheel);
                    bagRef.Add(new ActionDisposable(() => { if (arena.IsAlive(col)) arena.RemoveEventListener(col, EventKind.Scroll, OnColWheel); }));
                    var inc = Math.Max(1, step);
                    var colCells = new List<(int Val, NodeId Node)>(maxExclusive / inc + 1);
                    for (var v = 0; v < maxExclusive; v += inc)
                    {
                        var val = v;
                        var cell = ctxRef.CreateElement(ElementTag.Button, "ant-time-cell");
                        StyleResolver.SetNodeScope(arena, cell, StyleKey.ScopeId);
                        arena.ToggleClass(cell, clsCell, true);
                        arena.ToggleClass(cell, clsSel, val == selectedVal);
                        ref var cellExt = ref LayoutStyleTable.Edit(arena, cell);
                        cellExt.HasFlexShrink = true;
                        cellExt.FlexShrink = 0f;
                        arena.AppendChild(col, cell);
                        colCells.Add((val, cell));
                        _ = ctxRef.CreateText(cell, val.ToString("00", CultureInfo.InvariantCulture), "ant-time-cell-text");
                        void Handler(RoutedEvent _)
                        {
                            for (var k = 0; k < colCells.Count; k++)
                            {
                                var item = colCells[k];
                                if (!arena.IsAlive(item.Node)) continue;
                                arena.ToggleClass(item.Node, clsSel, item.Val == val);
                                StyleResolver.ResolveNode(arena, item.Node);
                            }
                            onPick(val);
                        }
                        arena.AddEventListener(cell, EventKind.Click, Handler);
                        bagRef.Add(new ActionDisposable(() => { if (arena.IsAlive(cell)) arena.RemoveEventListener(cell, EventKind.Click, Handler); }));
                    }
                    if (selectedVal > 0)
                    {
                        var selectedIdx = selectedVal / inc;
                        scroller.ScrollTo(0f, MathF.Max(0f, selectedIdx * 26f - 52f), animated: false);
                    }
                }

                BuildCol(ref c, ref d, Use12Hours ? 12 : 24, HourStep, cur.Hour, h => SelectTime(new TimeOnly(h, (CurrentTime ?? cur).Minute, (CurrentTime ?? cur).Second)));
                BuildCol(ref c, ref d, 60, MinuteStep, cur.Minute, m => SelectTime(new TimeOnly((CurrentTime ?? cur).Hour, m, (CurrentTime ?? cur).Second)));
                BuildCol(ref c, ref d, 60, SecondStep, cur.Second, s => SelectTime(new TimeOnly((CurrentTime ?? cur).Hour, (CurrentTime ?? cur).Minute, s)));

                var divider = c.CreateElement(ElementTag.Div, "ant-time-divider");
                StyleResolver.SetNodeScope(arena, divider, StyleKey.ScopeId);
                arena.ToggleClass(divider, clsDivider, true);
                arena.AppendChild(panel, divider);

                var footer = c.CreateElement(ElementTag.Div, "ant-time-footer");
                StyleResolver.SetNodeScope(arena, footer, StyleKey.ScopeId);
                arena.ToggleClass(footer, clsFooter, true);
                ref var footerExt = ref LayoutStyleTable.Edit(arena, footer);
                footerExt.HasJustifyContent = true;
                footerExt.JustifyContent = JustifyContent.SpaceBetween;
                arena.AppendChild(panel, footer);

                var theme = CurrentTheme;
                var cache = ResolveStyleCache();
                if (ShowNow)
                {
                    var nowBtn = new AntButton { Type = AntButtonType.Link, Size = AntButtonSize.Small, Text = locale.NowText, OnClick = SelectNow };
                    c.MountChild(nowBtn, footer, ref d);
                    nowBtn.ApplyTheme(arena, in theme, cache);
                }

                var okBtn = new AntButton { Type = AntButtonType.Primary, Size = AntButtonSize.Small, Text = locale.OkText, OnClick = ClosePanel };
                c.MountChild(okBtn, footer, ref d);
                okBtn.ApplyTheme(arena, in theme, cache);
                StyleResolver.ResolveTree(arena, panel);
            },
            onClosed: (_, _) => _openEntry = null);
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

    private string FormatTime(TimeOnly t)
    {
        var fmt = string.IsNullOrEmpty(Format) ? (Use12Hours ? "hh:mm:ss tt" : "HH:mm:ss") : Format;
        return t.ToString(fmt, CultureInfo.InvariantCulture);
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledTime.Value = DefaultValue;
        _uncontrolledTime.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null) _activeOverlays = OverlayManager;
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-timepicker-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            ClosePanel();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DatePickerToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
