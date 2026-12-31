using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Granularity of <see cref="AntDatePicker"/>.</summary>
public enum AntDatePickerMode : byte
{
    Date = 0,
    Week = 1,
    Month = 2,
    Quarter = 3,
    Year = 4
}

/// <summary>Quick-select date preset displayed in the <see cref="AntDatePicker"/> sidebar.</summary>
public sealed record AntDatePreset(string Label, DateOnly Date);

/// <summary>
/// Ant Design v5 DatePicker (<c>AntDatePicker.wowui</c> + <c>AntDatePicker.wowui.cs</c>)
/// supporting Date/Week/Month/Quarter/Year modes, optional <see cref="ShowTime"/> side-by-side HH/mm/ss time columns,
/// presets, <see cref="DisabledDate"/>, and anchored mini <see cref="AntCalendar"/> popup via <see cref="PortalOverlayManager"/>.
/// </summary>
public partial class AntDatePicker : IAntFormStatusTarget
{
    private readonly ScopedState<DateOnly?> _uncontrolledDate = new(null);
    private readonly ScopedState<TimeOnly> _selectedTime = new(new TimeOnly(0, 0, 0));
    private NodeId _triggerNode = NodeId.None;
    private NodeId _timeHeaderNode = NodeId.None;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;

    /// <summary>Optional quick-select date presets.</summary>
    public IReadOnlyList<AntDatePreset>? Presets { get; set; }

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

    private DateOnly? _todayOverride;

    /// <summary>Reference "today" date (defaults to <see cref="TimeProvider"/> local date; override in tests for determinism).</summary>
    public DateOnly Today
    {
        get => _todayOverride ?? DateOnly.FromDateTime(TimeProvider.GetLocalNow().DateTime);
        set => _todayOverride = value;
    }

    /// <summary>Optional initial time when <see cref="ShowTime"/> is enabled.</summary>
    public TimeOnly? DefaultTime { get; set; }

    /// <summary>Controllable clock used by <see cref="SelectNow"/> when <see cref="ShowTime"/> is enabled.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Active selected date.</summary>
    public DateOnly? CurrentDate => Value ?? _uncontrolledDate.Value;

    /// <summary>Active selected time component (used when <see cref="ShowTime"/> is <see langword="true"/>).</summary>
    public TimeOnly SelectedTime
    {
        get => _selectedTime.Value;
        set
        {
            _selectedTime.Value = value;
            SyncTimeHeaderText();
        }
    }

    /// <summary>Combined selected date and time when a date is selected, or <see langword="null"/> when empty.</summary>
    public DateTime? CurrentDateTime => CurrentDate is { } d ? d.ToDateTime(SelectedTime) : null;

    /// <summary>True while the calendar popup is open.</summary>
    public bool IsPanelOpen => _openEntry is not null;

    /// <summary>Formatted active date (or date+time) string per <see cref="Picker"/>, <see cref="ShowTime"/>, and <see cref="Format"/>.</summary>
    public string FormattedDate => CurrentDate.HasValue ? FormatDate(CurrentDate.Value) : string.Empty;

    private string DisplayText => CurrentDate.HasValue
        ? FormatDate(CurrentDate.Value)
        : (Placeholder ?? AntConfigContext.GetLocale(MountedArena).DatePlaceholder);

    /// <summary>Commits <paramref name="date"/> (ignoring disabled dates) and notifies <see cref="OnChange"/> / <see cref="OnDateTimeChange"/>.</summary>
    public void SelectDate(DateOnly? date)
    {
        if (Disabled) return;
        if (date.HasValue && DisabledDate is not null && DisabledDate(date.Value)) return;
        if (!Value.HasValue) _uncontrolledDate.Value = date;
        var formatted = date.HasValue ? FormatDate(date.Value) : string.Empty;
        OnChange?.Invoke(date, formatted);
        OnDateTimeChange?.Invoke(date is { } d ? d.ToDateTime(_selectedTime.Peek()) : null, formatted);
    }

    private bool IsDateDisabled(DateOnly date) => DisabledDate is not null && DisabledDate(date);

    /// <summary>Commits <paramref name="time"/> (defaulting the date to <see cref="Today"/> if unset) and notifies change callbacks.</summary>
    public void SelectTime(TimeOnly time)
    {
        if (Disabled) return;
        var effectiveDate = CurrentDate ?? Today;
        if (IsDateDisabled(effectiveDate)) return;
        _selectedTime.Value = time;
        SyncTimeHeaderText();
        if (!Value.HasValue && !_uncontrolledDate.Peek().HasValue)
        {
            _uncontrolledDate.Value = effectiveDate;
        }
        var formatted = FormatDate(effectiveDate);
        OnChange?.Invoke(effectiveDate, formatted);
        OnDateTimeChange?.Invoke(effectiveDate.ToDateTime(time), formatted);
    }

    /// <summary>Commits both date and time together and notifies <see cref="OnChange"/> and <see cref="OnDateTimeChange"/>.</summary>
    public void SelectDateTime(DateTime? dateTime)
    {
        if (Disabled) return;
        if (!dateTime.HasValue)
        {
            SelectDate(null);
            return;
        }

        var d = DateOnly.FromDateTime(dateTime.Value);
        if (DisabledDate is not null && DisabledDate(d)) return;
        var t = TimeOnly.FromDateTime(dateTime.Value);
        _selectedTime.Value = t;
        SyncTimeHeaderText();
        if (!Value.HasValue) _uncontrolledDate.Value = d;
        var formatted = FormatDate(d);
        OnChange?.Invoke(d, formatted);
        OnDateTimeChange?.Invoke(d.ToDateTime(t), formatted);
    }

    public void SelectToday()
    {
        if (Disabled || IsDateDisabled(Today)) return;
        SelectDate(Today);
        ClosePanel();
    }

    /// <summary>Selects the current local date and time from <see cref="TimeProvider"/> (used by the <c>Now</c> button in <see cref="ShowTime"/> mode).</summary>
    public void SelectNow()
    {
        if (Disabled) return;
        if (!ShowTime)
        {
            SelectToday();
            return;
        }

        var now = TimeProvider.GetLocalNow();
        var nowDate = new DateOnly(now.Year, now.Month, now.Day);
        if (IsDateDisabled(nowDate)) return;
        SelectDateTime(new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second));
        ClosePanel();
    }

    /// <summary>Confirms the active date+time selection (defaulting to <see cref="Today"/> if unset) and closes the popup.</summary>
    public void ConfirmSelection()
    {
        if (Disabled) return;
        if (!CurrentDate.HasValue)
        {
            if (IsDateDisabled(Today)) return;
            SelectDate(Today);
        }
        ClosePanel();
    }

    public void Clear()
    {
        SelectDate(null);
        ClosePanel();
    }

    public void OpenPanel()
    {
        if (Disabled || _openEntry is not null || MountedArena is not { } arena || _activeOverlays is null || _triggerNode.IsNone) return;

        var clsPopup = CssAtomRegistry.Intern("ant-date-popup");
        var clsPresets = CssAtomRegistry.Intern("ant-date-presets");
        var clsVDivider = CssAtomRegistry.Intern("ant-date-vdivider");
        var clsHDivider = CssAtomRegistry.Intern("ant-date-hdivider");
        var clsRight = CssAtomRegistry.Intern("ant-date-right");
        var clsBodyRow = CssAtomRegistry.Intern("ant-date-body-row");
        var clsMain = CssAtomRegistry.Intern("ant-date-panel-main");
        var clsTimePanel = CssAtomRegistry.Intern("ant-date-time-panel");
        var clsTimeHeader = CssAtomRegistry.Intern("ant-date-time-header");
        var clsTimeCols = CssAtomRegistry.Intern("ant-date-time-columns");
        var clsTimeCol = CssAtomRegistry.Intern("ant-date-time-col");
        var clsTimeCell = CssAtomRegistry.Intern("ant-date-time-cell");
        var clsTimeCellSel = CssAtomRegistry.Intern("ant-date-time-cell-selected");
        var clsFooter = CssAtomRegistry.Intern("ant-date-footer");
        var clsFooterTime = CssAtomRegistry.Intern("ant-date-footer-time");
        var locale = AntConfigContext.GetLocale(arena, RootNode);

        var hasPresets = Presets is { Count: > 0 };
        var showTimePanel = ShowTime && Picker == AntDatePickerMode.Date;
        var panelWidth = DatePickerToken.FromAlias(CurrentTheme.Alias).PanelWidth;
        var popupWidth = 2f + (hasPresets ? 105f : 0f) + panelWidth + (showTimePanel ? 187f : 0f);
        const float popupHeight = 316f;

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Popover,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: popupWidth,
            popupHeight: popupHeight,
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var popup = c.CreateElement(ElementTag.Div, "ant-date-popup");
                StyleResolver.SetNodeScope(arena, popup, StyleKey.ScopeId);
                arena.ToggleClass(popup, clsPopup, true);
                c.AttachChild(host, popup, before);

                var theme = CurrentTheme;
                var cache = ResolveStyleCache();

                if (hasPresets)
                {
                    var presetCol = c.CreateElement(ElementTag.Div, "ant-date-presets");
                    StyleResolver.SetNodeScope(arena, presetCol, StyleKey.ScopeId);
                    arena.ToggleClass(presetCol, clsPresets, true);
                    arena.AppendChild(popup, presetCol);

                    for (var i = 0; i < Presets!.Count; i++)
                    {
                        var preset = Presets[i];
                        var presetBlocked = IsDateDisabled(preset.Date);
                        var pBtn = new AntButton
                        {
                            Type = AntButtonType.Text,
                            Size = AntButtonSize.Small,
                            Text = preset.Label,
                            Disabled = presetBlocked,
                            OnClick = () =>
                            {
                                if (IsDateDisabled(preset.Date)) return;
                                SelectDate(preset.Date);
                                ClosePanel();
                            }
                        };
                        c.MountChild(pBtn, presetCol, ref d);
                        pBtn.ApplyTheme(arena, in theme, cache);
                    }

                    var presetDivider = c.CreateElement(ElementTag.Div, "ant-date-vdivider");
                    StyleResolver.SetNodeScope(arena, presetDivider, StyleKey.ScopeId);
                    arena.ToggleClass(presetDivider, clsVDivider, true);
                    arena.AppendChild(popup, presetDivider);
                }

                var rightCol = c.CreateElement(ElementTag.Div, "ant-date-right");
                StyleResolver.SetNodeScope(arena, rightCol, StyleKey.ScopeId);
                arena.ToggleClass(rightCol, clsRight, true);
                arena.AppendChild(popup, rightCol);

                var bodyRow = c.CreateElement(ElementTag.Div, "ant-date-body-row");
                StyleResolver.SetNodeScope(arena, bodyRow, StyleKey.ScopeId);
                arena.ToggleClass(bodyRow, clsBodyRow, true);
                arena.AppendChild(rightCol, bodyRow);

                var main = c.CreateElement(ElementTag.Div, "ant-date-panel-main");
                StyleResolver.SetNodeScope(arena, main, StyleKey.ScopeId);
                arena.ToggleClass(main, clsMain, true);
                arena.AppendChild(bodyRow, main);

                if (Picker == AntDatePickerMode.Quarter)
                {
                    BuildQuarterPanel(ref c, ref d, arena, main, CurrentDate ?? Today, in theme, cache);
                }
                else if (Picker == AntDatePickerMode.Year)
                {
                    BuildYearPanel(ref c, ref d, arena, main, CurrentDate ?? Today, in theme, cache);
                }
                else
                {
                    var cal = new AntCalendar
                    {
                        Fullscreen = false,
                        ShowModeSwitch = false,
                        Bordered = false,
                        Today = Today,
                        DefaultValue = CurrentDate ?? Today,
                        Mode = Picker == AntDatePickerMode.Month ? AntCalendarMode.Year : AntCalendarMode.Month,
                        SelectMonthDirectly = Picker == AntDatePickerMode.Month,
                        DisabledDate = DisabledDate,
                        OnSelect = picked => { SelectDate(picked); if (!showTimePanel) ClosePanel(); }
                    };
                    c.MountChild(cal, main, ref d);
                    cal.ApplyTheme(arena, in theme, cache);
                }

                if (showTimePanel)
                {
                    var timeDivider = c.CreateElement(ElementTag.Div, "ant-date-vdivider");
                    StyleResolver.SetNodeScope(arena, timeDivider, StyleKey.ScopeId);
                    arena.ToggleClass(timeDivider, clsVDivider, true);
                    arena.AppendChild(bodyRow, timeDivider);

                    var timePanel = c.CreateElement(ElementTag.Div, "ant-date-time-panel");
                    StyleResolver.SetNodeScope(arena, timePanel, StyleKey.ScopeId);
                    arena.ToggleClass(timePanel, clsTimePanel, true);
                    arena.AppendChild(bodyRow, timePanel);

                    var curTime = _selectedTime.Peek();
                    var timeHdr = c.CreateElement(ElementTag.Text, "ant-date-time-header");
                    StyleResolver.SetNodeScope(arena, timeHdr, StyleKey.ScopeId);
                    arena.ToggleClass(timeHdr, clsTimeHeader, true);
                    arena.SetText(timeHdr, curTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
                    arena.AppendChild(timePanel, timeHdr);
                    _timeHeaderNode = timeHdr;

                    var timeHdrDiv = c.CreateElement(ElementTag.Div, "ant-date-hdivider");
                    StyleResolver.SetNodeScope(arena, timeHdrDiv, StyleKey.ScopeId);
                    arena.ToggleClass(timeHdrDiv, clsHDivider, true);
                    arena.AppendChild(timePanel, timeHdrDiv);

                    var cols = c.CreateElement(ElementTag.Div, "ant-date-time-columns");
                    StyleResolver.SetNodeScope(arena, cols, StyleKey.ScopeId);
                    arena.ToggleClass(cols, clsTimeCols, true);
                    arena.AppendChild(timePanel, cols);

                    void BuildTimeCol(ref ComponentMountContext ctxRef, ref DisposableBag bagRef, int maxExclusive, int selectedVal, Action<int> onPick)
                    {
                        var col = ctxRef.CreateElement(ElementTag.ScrollView, "ant-date-time-col");
                        StyleResolver.SetNodeScope(arena, col, StyleKey.ScopeId);
                        arena.ToggleClass(col, clsTimeCol, true);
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

                        var colCells = new List<(int Val, NodeId Node)>(maxExclusive);
                        for (var v = 0; v < maxExclusive; v++)
                        {
                            var val = v;
                            var cell = ctxRef.CreateElement(ElementTag.Button, "ant-date-time-cell");
                            StyleResolver.SetNodeScope(arena, cell, StyleKey.ScopeId);
                            arena.ToggleClass(cell, clsTimeCell, true);
                            arena.ToggleClass(cell, clsTimeCellSel, val == selectedVal);
                            ref var cellExt = ref LayoutStyleTable.Edit(arena, cell);
                            cellExt.HasFlexShrink = true;
                            cellExt.FlexShrink = 0f;
                            arena.AppendChild(col, cell);
                            colCells.Add((val, cell));
                            _ = ctxRef.CreateText(cell, val.ToString("00", CultureInfo.InvariantCulture), "ant-date-time-cell-text");

                            void Handler(RoutedEvent _)
                            {
                                if (Disabled || IsDateDisabled(CurrentDate ?? Today)) return;
                                for (var k = 0; k < colCells.Count; k++)
                                {
                                    var item = colCells[k];
                                    if (!arena.IsAlive(item.Node)) continue;
                                    arena.ToggleClass(item.Node, clsTimeCellSel, item.Val == val);
                                    StyleResolver.ResolveNode(arena, item.Node);
                                }
                                onPick(val);
                            }
                            arena.AddEventListener(cell, EventKind.Click, Handler);
                            bagRef.Add(new ActionDisposable(() => { if (arena.IsAlive(cell)) arena.RemoveEventListener(cell, EventKind.Click, Handler); }));
                        }

                        if (selectedVal > 0)
                        {
                            scroller.ScrollTo(0f, MathF.Max(0f, (selectedVal * 30f) - 60f), animated: false);
                        }
                    }

                    BuildTimeCol(ref c, ref d, 24, curTime.Hour, h => SelectTime(new TimeOnly(h, _selectedTime.Peek().Minute, _selectedTime.Peek().Second)));
                    BuildTimeCol(ref c, ref d, 60, curTime.Minute, m => SelectTime(new TimeOnly(_selectedTime.Peek().Hour, m, _selectedTime.Peek().Second)));
                    BuildTimeCol(ref c, ref d, 60, curTime.Second, s => SelectTime(new TimeOnly(_selectedTime.Peek().Hour, _selectedTime.Peek().Minute, s)));
                }

                var footerDiv = c.CreateElement(ElementTag.Div, "ant-date-hdivider");
                StyleResolver.SetNodeScope(arena, footerDiv, StyleKey.ScopeId);
                arena.ToggleClass(footerDiv, clsHDivider, true);
                arena.AppendChild(rightCol, footerDiv);

                var footer = c.CreateElement(ElementTag.Div, "ant-date-footer");
                StyleResolver.SetNodeScope(arena, footer, StyleKey.ScopeId);
                arena.ToggleClass(footer, clsFooter, true);
                arena.ToggleClass(footer, clsFooterTime, showTimePanel);
                if (showTimePanel)
                {
                    ref var footerExt = ref LayoutStyleTable.Edit(arena, footer);
                    footerExt.HasJustifyContent = true;
                    footerExt.JustifyContent = JustifyContent.SpaceBetween;
                }
                arena.AppendChild(rightCol, footer);

                if (showTimePanel)
                {
                    var todayBlocked = IsDateDisabled(Today);
                    var nowBtn = new AntButton { Type = AntButtonType.Link, Size = AntButtonSize.Small, Text = locale.NowText, Disabled = todayBlocked, OnClick = SelectNow };
                    c.MountChild(nowBtn, footer, ref d);
                    nowBtn.ApplyTheme(arena, in theme, cache);

                    var okBtn = new AntButton { Type = AntButtonType.Primary, Size = AntButtonSize.Small, Text = locale.OkText, Disabled = !CurrentDate.HasValue && todayBlocked, OnClick = ConfirmSelection };
                    c.MountChild(okBtn, footer, ref d);
                    okBtn.ApplyTheme(arena, in theme, cache);
                }
                else
                {
                    var todayBtn = new AntButton { Type = AntButtonType.Link, Size = AntButtonSize.Small, Text = locale.TodayText, Disabled = IsDateDisabled(Today), OnClick = SelectToday };
                    c.MountChild(todayBtn, footer, ref d);
                    todayBtn.ApplyTheme(arena, in theme, cache);
                }

                StyleResolver.ResolveTree(arena, popup);
            },
            onClosed: (_, _) => { _openEntry = null; _timeHeaderNode = NodeId.None; });
    }

    public void ClosePanel()
    {
        if (_openEntry is not null && _activeOverlays is not null)
        {
            var e = _openEntry;
            _openEntry = null;
            _timeHeaderNode = NodeId.None;
            _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
        }
    }

    public void TogglePanel()
    {
        if (IsPanelOpen) ClosePanel();
        else OpenPanel();
    }

    private void SyncTimeHeaderText()
    {
        if (MountedArena is { } arena && !_timeHeaderNode.IsNone && arena.IsAlive(_timeHeaderNode))
        {
            arena.SetText(_timeHeaderNode, _selectedTime.Peek().ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        }
    }

    private string FormatDate(DateOnly d)
    {
        var t = _selectedTime.Value;
        if (!string.IsNullOrEmpty(Format))
        {
            return ShowTime
                ? d.ToDateTime(t).ToString(Format, CultureInfo.InvariantCulture)
                : d.ToString(Format, CultureInfo.InvariantCulture);
        }
        return Picker switch
        {
            AntDatePickerMode.Year => d.Year.ToString(CultureInfo.InvariantCulture),
            AntDatePickerMode.Quarter => $"{d.Year}-Q{((d.Month - 1) / 3) + 1}",
            AntDatePickerMode.Month => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            AntDatePickerMode.Week => FormatIsoWeek(d),
            _ => ShowTime
                ? d.ToDateTime(t).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
    }

    private static string FormatIsoWeek(DateOnly d)
    {
        var dt = d.ToDateTime(TimeOnly.MinValue);
        return $"{ISOWeek.GetYear(dt)}-W{ISOWeek.GetWeekOfYear(dt):00}";
    }

    private void BuildQuarterPanel(
        ref ComponentMountContext c,
        ref DisposableBag d,
        NodeArena arena,
        NodeId parent,
        DateOnly referenceDate,
        in ResolvedTheme theme,
        StyleSheetCache cache)
    {
        var displayYear = referenceDate.Year;
        var wrap = c.CreateElement(ElementTag.Div, "ant-date-quarter-panel");
        arena.GetLayoutSpec(wrap).Padding = EdgeInsets.All(8f);
        arena.GetLayoutSpec(wrap).Gap = 8f;
        arena.AppendChild(parent, wrap);

        var hdr = c.CreateElement(ElementTag.Div, "ant-date-quarter-header");
        arena.GetLayoutSpec(hdr).IsFlexRow = true;
        arena.GetLayoutSpec(hdr).JustifyContent = 3; // space-between
        arena.GetLayoutSpec(hdr).AlignItems = 2; // center
        arena.AppendChild(wrap, hdr);

        var title = c.CreateElement(ElementTag.Text, "ant-date-quarter-year");
        arena.SetText(title, displayYear.ToString(CultureInfo.InvariantCulture));
        StyleResolver.SetInlineStyle(arena, title, new StyleDeclaration { Color = theme.Alias.ColorText, FontWeight = 600 });

        var prevBtn = new AntButton { Type = AntButtonType.Text, Size = AntButtonSize.Small, Text = "«", OnClick = () => { displayYear = Math.Max(1, displayYear - 1); if (arena.IsAlive(title)) arena.SetText(title, displayYear.ToString(CultureInfo.InvariantCulture)); } };
        var nextBtn = new AntButton { Type = AntButtonType.Text, Size = AntButtonSize.Small, Text = "»", OnClick = () => { displayYear = Math.Min(9999, displayYear + 1); if (arena.IsAlive(title)) arena.SetText(title, displayYear.ToString(CultureInfo.InvariantCulture)); } };
        c.MountChild(prevBtn, hdr, ref d);
        arena.AppendChild(hdr, title);
        c.MountChild(nextBtn, hdr, ref d);
        prevBtn.ApplyTheme(arena, in theme, cache);
        nextBtn.ApplyTheme(arena, in theme, cache);

        var row = c.CreateElement(ElementTag.Div, "ant-date-quarter-grid");
        arena.GetLayoutSpec(row).IsFlexRow = true;
        arena.GetLayoutSpec(row).Gap = 8f;
        arena.AppendChild(wrap, row);

        for (var q = 1; q <= 4; q++)
        {
            var quarter = q;
            var isSelected = CurrentDate is { } cd && cd.Year == displayYear && (((cd.Month - 1) / 3) + 1) == quarter;
            var qDate = new DateOnly(displayYear, ((quarter - 1) * 3) + 1, 1);
            var qBtn = new AntButton
            {
                Type = isSelected ? AntButtonType.Primary : AntButtonType.Text,
                Size = AntButtonSize.Small,
                Text = $"Q{quarter}",
                Disabled = IsDateDisabled(qDate),
                OnClick = () =>
                {
                    var targetDate = new DateOnly(Math.Clamp(displayYear, 1, 9999), ((quarter - 1) * 3) + 1, 1);
                    if (IsDateDisabled(targetDate)) return;
                    SelectDate(targetDate);
                    ClosePanel();
                }
            };
            c.MountChild(qBtn, row, ref d);
            qBtn.ApplyTheme(arena, in theme, cache);
        }
    }

    private void BuildYearPanel(
        ref ComponentMountContext c,
        ref DisposableBag d,
        NodeArena arena,
        NodeId parent,
        DateOnly referenceDate,
        in ResolvedTheme theme,
        StyleSheetCache cache)
    {
        var decadeStart = Math.Clamp((referenceDate.Year / 10) * 10, 0, 9990);
        var wrap = c.CreateElement(ElementTag.Div, "ant-date-year-panel");
        arena.GetLayoutSpec(wrap).Padding = EdgeInsets.All(8f);
        arena.GetLayoutSpec(wrap).Gap = 8f;
        arena.AppendChild(parent, wrap);

        var hdr = c.CreateElement(ElementTag.Div, "ant-date-year-header");
        arena.GetLayoutSpec(hdr).IsFlexRow = true;
        arena.GetLayoutSpec(hdr).JustifyContent = 3;
        arena.GetLayoutSpec(hdr).AlignItems = 2;
        arena.AppendChild(wrap, hdr);

        var title = c.CreateElement(ElementTag.Text, "ant-date-year-range");
        StyleResolver.SetInlineStyle(arena, title, new StyleDeclaration { Color = theme.Alias.ColorText, FontWeight = 600 });

        var buttons = new AntButton[12];
        var years = new int[12];
        void RefreshDecade()
        {
            var rangeLo = Math.Max(1, decadeStart);
            var rangeHi = Math.Min(9999, decadeStart + 9);
            if (arena.IsAlive(title))
            {
                arena.SetText(title, $"{rangeLo}-{rangeHi}");
            }
            for (var idx = 0; idx < 12; idx++)
            {
                var y = decadeStart - 1 + idx;
                years[idx] = y;
                if (buttons[idx] is { } b)
                {
                    var inDomain = y is >= 1 and <= 9999;
                    b.Text = inDomain ? y.ToString(CultureInfo.InvariantCulture) : string.Empty;
                    b.Disabled = !inDomain || IsDateDisabled(new DateOnly(y, 1, 1));
                    b.Type = inDomain && CurrentDate is { } cd && cd.Year == y ? AntButtonType.Primary : AntButtonType.Text;
                }
            }
        }

        var prevBtn = new AntButton { Type = AntButtonType.Text, Size = AntButtonSize.Small, Text = "«", OnClick = () => { decadeStart = Math.Max(0, decadeStart - 10); RefreshDecade(); } };
        var nextBtn = new AntButton { Type = AntButtonType.Text, Size = AntButtonSize.Small, Text = "»", OnClick = () => { decadeStart = Math.Min(9990, decadeStart + 10); RefreshDecade(); } };
        c.MountChild(prevBtn, hdr, ref d);
        arena.AppendChild(hdr, title);
        c.MountChild(nextBtn, hdr, ref d);
        prevBtn.ApplyTheme(arena, in theme, cache);
        nextBtn.ApplyTheme(arena, in theme, cache);

        for (var r = 0; r < 4; r++)
        {
            var row = c.CreateElement(ElementTag.Div, "ant-date-year-row");
            arena.GetLayoutSpec(row).IsFlexRow = true;
            arena.GetLayoutSpec(row).Gap = 6f;
            arena.AppendChild(wrap, row);
            for (var col = 0; col < 3; col++)
            {
                var cellIdx = (r * 3) + col;
                var yBtn = new AntButton
                {
                    Type = AntButtonType.Text,
                    Size = AntButtonSize.Small,
                    Text = Math.Clamp(decadeStart - 1 + cellIdx, 1, 9999).ToString(CultureInfo.InvariantCulture),
                    OnClick = () =>
                    {
                        var yr = years[cellIdx];
                        if (yr is < 1 or > 9999) return;
                        var candidate = new DateOnly(yr, 1, 1);
                        if (IsDateDisabled(candidate)) return;
                        SelectDate(candidate);
                        ClosePanel();
                    }
                };
                buttons[cellIdx] = yBtn;
                c.MountChild(yBtn, row, ref d);
                yBtn.ApplyTheme(arena, in theme, cache);
            }
        }

        RefreshDecade();
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledDate.Value = DefaultValue;
        _selectedTime.Value = DefaultTime ?? new TimeOnly(0, 0, 0);
        _uncontrolledDate.Attach(ref disposables);
        _selectedTime.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null) _activeOverlays = OverlayManager;
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays) _activeOverlays = ambientOverlays;
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-datepicker-portal");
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
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Button, name: !string.IsNullOrEmpty(Placeholder) ? Placeholder : "Date Picker", isEnabled: !Disabled, isFocusable: !Disabled);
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
