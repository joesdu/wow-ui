using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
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
/// supporting Date/Week/Month/Quarter/Year modes, optional <see cref="ShowTime"/>, presets,
/// <see cref="DisabledDate"/>, and anchored mini <see cref="AntCalendar"/> popup via <see cref="PortalOverlayManager"/>.
/// </summary>
public partial class AntDatePicker
{
    private readonly ScopedState<DateOnly?> _uncontrolledDate = new(null);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;

    /// <summary>Optional quick-select date presets.</summary>
    public IReadOnlyList<AntDatePreset>? Presets { get; set; }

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

    /// <summary>Reference "today" date (override in tests for determinism).</summary>
    public DateOnly Today { get; set; } = new(2026, 12, 17);

    /// <summary>Active selected date.</summary>
    public DateOnly? CurrentDate => Value ?? _uncontrolledDate.Value;

    /// <summary>True while the calendar popup is open.</summary>
    public bool IsPanelOpen => _openEntry is not null;

    /// <summary>Formatted active date string per <see cref="Picker"/> and <see cref="Format"/>.</summary>
    public string FormattedDate => CurrentDate.HasValue ? FormatDate(CurrentDate.Value) : string.Empty;

    private string DisplayText => CurrentDate.HasValue
        ? FormatDate(CurrentDate.Value)
        : (Placeholder ?? AntConfigContext.GetLocale(MountedArena).DatePlaceholder);

    /// <summary>Commits <paramref name="date"/> (ignoring disabled dates) and notifies <see cref="OnChange"/>.</summary>
    public void SelectDate(DateOnly? date)
    {
        if (Disabled) return;
        if (date.HasValue && DisabledDate is not null && DisabledDate(date.Value)) return;
        if (!Value.HasValue) _uncontrolledDate.Value = date;
        OnChange?.Invoke(date, date.HasValue ? FormatDate(date.Value) : string.Empty);
    }

    public void SelectToday()
    {
        SelectDate(Today);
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
        var clsMain = CssAtomRegistry.Intern("ant-date-panel-main");
        var clsFooter = CssAtomRegistry.Intern("ant-date-footer");
        var locale = AntConfigContext.GetLocale(arena);

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Popover,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: Presets is { Count: > 0 } ? 476f : 348f,
            popupHeight: 368f,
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

                if (Presets is { Count: > 0 })
                {
                    var presetCol = c.CreateElement(ElementTag.Div, "ant-date-presets");
                    StyleResolver.SetNodeScope(arena, presetCol, StyleKey.ScopeId);
                    arena.ToggleClass(presetCol, clsPresets, true);
                    arena.AppendChild(popup, presetCol);

                    for (var i = 0; i < Presets.Count; i++)
                    {
                        var preset = Presets[i];
                        var pBtn = new AntButton
                        {
                            Type = AntButtonType.Text,
                            Size = AntButtonSize.Small,
                            Text = preset.Label,
                            OnClick = () => { SelectDate(preset.Date); ClosePanel(); }
                        };
                        c.MountChild(pBtn, presetCol, ref d);
                        pBtn.ApplyTheme(arena, in theme, cache);
                    }
                }

                var main = c.CreateElement(ElementTag.Div, "ant-date-panel-main");
                StyleResolver.SetNodeScope(arena, main, StyleKey.ScopeId);
                arena.ToggleClass(main, clsMain, true);
                arena.AppendChild(popup, main);

                var cal = new AntCalendar
                {
                    Fullscreen = false,
                    Today = Today,
                    DefaultValue = CurrentDate ?? Today,
                    Mode = Picker is AntDatePickerMode.Month or AntDatePickerMode.Quarter or AntDatePickerMode.Year
                        ? AntCalendarMode.Year
                        : AntCalendarMode.Month,
                    DisabledDate = DisabledDate,
                    OnSelect = picked => { SelectDate(picked); if (!ShowTime) ClosePanel(); }
                };
                c.MountChild(cal, main, ref d);
                cal.ApplyTheme(arena, in theme, cache);

                var footer = c.CreateElement(ElementTag.Div, "ant-date-footer");
                StyleResolver.SetNodeScope(arena, footer, StyleKey.ScopeId);
                arena.ToggleClass(footer, clsFooter, true);
                arena.AppendChild(main, footer);

                var todayBtn = new AntButton { Type = AntButtonType.Link, Size = AntButtonSize.Small, Text = locale.TodayText, OnClick = SelectToday };
                c.MountChild(todayBtn, footer, ref d);
                todayBtn.ApplyTheme(arena, in theme, cache);
                StyleResolver.ResolveTree(arena, popup);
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

    private string FormatDate(DateOnly d)
    {
        if (!string.IsNullOrEmpty(Format)) return d.ToString(Format, CultureInfo.InvariantCulture);
        return Picker switch
        {
            AntDatePickerMode.Year => d.Year.ToString(CultureInfo.InvariantCulture),
            AntDatePickerMode.Quarter => $"{d.Year}-Q{(d.Month - 1) / 3 + 1}",
            AntDatePickerMode.Month => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            AntDatePickerMode.Week => $"{d.Year}-W{ISOWeek.GetWeekOfYear(d.ToDateTime(TimeOnly.MinValue)):00}",
            _ => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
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
        _uncontrolledDate.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null) _activeOverlays = OverlayManager;
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-datepicker-portal");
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
