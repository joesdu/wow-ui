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
public partial class AntTimePicker : IAntFormStatusTarget
{
    private readonly ScopedState<TimeOnly?> _uncontrolledTime = new(null);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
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
            popupWidth: Use12Hours ? 250f : 200f,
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
                    var colCells = new List<(int Val, NodeId Node)>((maxExclusive / inc) + 1);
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
                        var stride = DatePickerToken.FromAlias(CurrentTheme.Alias).CellHeight + 2f;
                        var selectedIdx = selectedVal / inc;
                        scroller.ScrollTo(0f, MathF.Max(0f, (selectedIdx * stride) - (stride * 2f)), animated: false);
                    }
                }

                if (Use12Hours)
                {
                    var isPm = cur.Hour >= 12;
                    var hour12 = cur.Hour % 12;
                    if (hour12 == 0) hour12 = 12;

                    void Build12HourCol(ref ComponentMountContext ctxRef, ref DisposableBag bagRef)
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

                        var inc = Math.Max(1, HourStep);
                        var colCells = new List<(int Val, NodeId Node)>(12);
                        for (var idx = 0; idx < 12; idx += inc)
                        {
                            var dispHour = idx == 0 ? 12 : idx;
                            var cell = ctxRef.CreateElement(ElementTag.Button, "ant-time-cell");
                            StyleResolver.SetNodeScope(arena, cell, StyleKey.ScopeId);
                            arena.ToggleClass(cell, clsCell, true);
                            arena.ToggleClass(cell, clsSel, dispHour == hour12);
                            ref var cellExt = ref LayoutStyleTable.Edit(arena, cell);
                            cellExt.HasFlexShrink = true;
                            cellExt.FlexShrink = 0f;
                            arena.AppendChild(col, cell);
                            colCells.Add((dispHour, cell));
                            _ = ctxRef.CreateText(cell, dispHour.ToString("00", CultureInfo.InvariantCulture), "ant-time-cell-text");
                            void Handler(RoutedEvent _)
                            {
                                for (var k = 0; k < colCells.Count; k++)
                                {
                                    var item = colCells[k];
                                    if (!arena.IsAlive(item.Node)) continue;
                                    arena.ToggleClass(item.Node, clsSel, item.Val == dispHour);
                                    StyleResolver.ResolveNode(arena, item.Node);
                                }
                                var active = CurrentTime ?? cur;
                                var activePm = active.Hour >= 12;
                                var h24 = (dispHour % 12) + (activePm ? 12 : 0);
                                SelectTime(new TimeOnly(h24, active.Minute, active.Second));
                            }
                            arena.AddEventListener(cell, EventKind.Click, Handler);
                            bagRef.Add(new ActionDisposable(() => { if (arena.IsAlive(cell)) arena.RemoveEventListener(cell, EventKind.Click, Handler); }));
                        }
                        var selIdx12 = (hour12 == 12 ? 0 : hour12) / inc;
                        if (selIdx12 > 0)
                        {
                            var stride = DatePickerToken.FromAlias(CurrentTheme.Alias).CellHeight + 2f;
                            scroller.ScrollTo(0f, MathF.Max(0f, (selIdx12 * stride) - (stride * 2f)), animated: false);
                        }
                    }

                    void BuildMeridiemCol(ref ComponentMountContext ctxRef, ref DisposableBag bagRef)
                    {
                        var col = ctxRef.CreateElement(ElementTag.Div, "ant-time-col");
                        StyleResolver.SetNodeScope(arena, col, StyleKey.ScopeId);
                        arena.ToggleClass(col, clsCol, true);
                        arena.AppendChild(cols, col);

                        var cells = new (bool Pm, NodeId Node)[2];
                        for (var m = 0; m < 2; m++)
                        {
                            var targetPm = m == 1;
                            var cell = ctxRef.CreateElement(ElementTag.Button, "ant-time-cell");
                            StyleResolver.SetNodeScope(arena, cell, StyleKey.ScopeId);
                            arena.ToggleClass(cell, clsCell, true);
                            arena.ToggleClass(cell, clsSel, targetPm == isPm);
                            ref var cellExt = ref LayoutStyleTable.Edit(arena, cell);
                            cellExt.HasFlexShrink = true;
                            cellExt.FlexShrink = 0f;
                            arena.AppendChild(col, cell);
                            cells[m] = (targetPm, cell);
                            _ = ctxRef.CreateText(cell, targetPm ? "PM" : "AM", "ant-time-cell-text");
                            void Handler(RoutedEvent _)
                            {
                                for (var k = 0; k < cells.Length; k++)
                                {
                                    if (!arena.IsAlive(cells[k].Node)) continue;
                                    arena.ToggleClass(cells[k].Node, clsSel, cells[k].Pm == targetPm);
                                    StyleResolver.ResolveNode(arena, cells[k].Node);
                                }
                                var active = CurrentTime ?? cur;
                                var h12 = active.Hour % 12;
                                var h24 = h12 + (targetPm ? 12 : 0);
                                SelectTime(new TimeOnly(h24, active.Minute, active.Second));
                            }
                            arena.AddEventListener(cell, EventKind.Click, Handler);
                            bagRef.Add(new ActionDisposable(() => { if (arena.IsAlive(cell)) arena.RemoveEventListener(cell, EventKind.Click, Handler); }));
                        }
                    }

                    Build12HourCol(ref c, ref d);
                    BuildCol(ref c, ref d, 60, MinuteStep, cur.Minute, m => SelectTime(new TimeOnly((CurrentTime ?? cur).Hour, m, (CurrentTime ?? cur).Second)));
                    BuildCol(ref c, ref d, 60, SecondStep, cur.Second, s => SelectTime(new TimeOnly((CurrentTime ?? cur).Hour, (CurrentTime ?? cur).Minute, s)));
                    BuildMeridiemCol(ref c, ref d);
                }
                else
                {
                    BuildCol(ref c, ref d, 24, HourStep, cur.Hour, h => SelectTime(new TimeOnly(h, (CurrentTime ?? cur).Minute, (CurrentTime ?? cur).Second)));
                    BuildCol(ref c, ref d, 60, MinuteStep, cur.Minute, m => SelectTime(new TimeOnly((CurrentTime ?? cur).Hour, m, (CurrentTime ?? cur).Second)));
                    BuildCol(ref c, ref d, 60, SecondStep, cur.Second, s => SelectTime(new TimeOnly((CurrentTime ?? cur).Hour, (CurrentTime ?? cur).Minute, s)));
                }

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
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays) _activeOverlays = ambientOverlays;
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-timepicker-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            var ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = ownedOverlays;
            disposables.Add(ownedOverlays);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            ClosePanel();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Button, name: !string.IsNullOrEmpty(Placeholder) ? Placeholder : "Time Picker", isEnabled: !Disabled, isFocusable: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DatePickerToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        if (_openEntry is { IsOpen: true } entry && arena.IsAlive(entry.ContentNode))
        {
            StyleResolver.ResolveTree(arena, entry.ContentNode);
        }
    }
}
