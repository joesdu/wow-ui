using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Panel view mode for <see cref="AntCalendar"/>.</summary>
public enum AntCalendarMode : byte
{
    Month = 0,
    Year = 1
}

/// <summary>
/// Ant Design v5 Calendar (<c>AntCalendar.wowui</c> + <c>AntCalendar.wowui.cs</c>)
/// rendering a 6x7 day grid (Month view) and 3x4 month grid (Year view) with CSS Grid,
/// date selection, disabled-date predicate, and panel navigation.
/// </summary>
public partial class AntCalendar
{
    internal sealed record CalendarDayCell(
        string Key,
        DateOnly Date,
        bool InCurrentMonth,
        bool IsToday,
        bool IsSelected,
        bool Disabled,
        string? ExtraText);

    internal sealed record CalendarMonthCell(int Month, string Label, bool IsSelected);

    private static readonly string[] WeekdayNames = ["Su", "Mo", "Tu", "We", "Th", "Fr", "Sa"];
    private static readonly string[] MonthNames = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private readonly ScopedState<DateOnly> _selectedDate = new(DateOnly.FromDateTime(DateTime.Today));
    private readonly ScopedState<DateOnly> _panelDate = new(new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1));
    private readonly ScopedState<AntCalendarMode> _mode = new(AntCalendarMode.Month);
    private DateOnly? _todayOverride;

    /// <summary>Controllable clock used when <see cref="Today"/> is not explicitly overridden.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Reference "today" date (defaults to <see cref="TimeProvider"/> local date; override in tests for determinism).</summary>
    public DateOnly Today
    {
        get => _todayOverride ?? DateOnly.FromDateTime(TimeProvider.GetLocalNow().DateTime);
        set => _todayOverride = value;
    }

    /// <summary>When true, clicking a month in Year view selects that month directly instead of drilling into Month view.</summary>
    public bool SelectMonthDirectly { get; set; }

    /// <summary>Effective selected date.</summary>
    public DateOnly SelectedDate => Value ?? _selectedDate.Value;

    /// <summary>First day of the currently displayed panel month/year.</summary>
    public DateOnly PanelDate => _panelDate.Value;

    /// <summary>Effective view mode.</summary>
    public AntCalendarMode ActiveMode => _mode.Value;

    private static IReadOnlyList<string> WeekdayHeaders => WeekdayNames;

    private string HeaderTitle => ActiveMode == AntCalendarMode.Month
        ? $"{MonthNames[_panelDate.Value.Month - 1]} {_panelDate.Value.Year.ToString(CultureInfo.InvariantCulture)}"
        : _panelDate.Value.Year.ToString(CultureInfo.InvariantCulture);

    internal IReadOnlyList<CalendarDayCell> MonthGridCells
    {
        get
        {
            var panel = _panelDate.Value;
            var firstOfMonth = new DateOnly(panel.Year, panel.Month, 1);
            var startOffset = (int)firstOfMonth.DayOfWeek; // Sunday = 0
            var gridStart = firstOfMonth.AddDays(-startOffset);
            var selected = SelectedDate;
            var cells = new CalendarDayCell[42];

            for (var i = 0; i < 42; i++)
            {
                var d = gridStart.AddDays(i);
                var disabled = DisabledDate is not null && DisabledDate(d);
                var extra = CellFormatter?.Invoke(d);
                cells[i] = new CalendarDayCell(
                    d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    d,
                    InCurrentMonth: d.Month == panel.Month && d.Year == panel.Year,
                    IsToday: d == Today,
                    IsSelected: d == selected,
                    Disabled: disabled,
                    ExtraText: extra);
            }
            return cells;
        }
    }

    internal IReadOnlyList<CalendarMonthCell> YearGridMonths
    {
        get
        {
            var panel = _panelDate.Value;
            var selected = SelectedDate;
            var res = new CalendarMonthCell[12];
            for (var m = 1; m <= 12; m++)
            {
                res[m - 1] = new CalendarMonthCell(m, MonthNames[m - 1], selected.Year == panel.Year && selected.Month == m);
            }
            return res;
        }
    }

    /// <summary>Selects <paramref name="date"/> if not disabled and moves the active panel accordingly.</summary>
    public void SelectDate(DateOnly date)
    {
        if (DisabledDate is not null && DisabledDate(date)) return;
        if (!Value.HasValue) _selectedDate.Value = date;
        _panelDate.Value = new DateOnly(date.Year, date.Month, 1);
        OnSelect?.Invoke(date);
        OnChange?.Invoke(date);
    }

    public void SelectMonth(int month)
    {
        var panel = _panelDate.Value;
        var next = new DateOnly(panel.Year, Math.Clamp(month, 1, 12), 1);
        _panelDate.Value = next;
        if (SelectMonthDirectly)
        {
            SelectDate(next);
            return;
        }
        _mode.Value = AntCalendarMode.Month;
        OnPanelChange?.Invoke(next, AntCalendarMode.Month);
    }

    public void PrevMonth() => ShiftPanel(months: -1);
    public void NextMonth() => ShiftPanel(months: 1);
    public void PrevYear() => ShiftPanel(months: -12);
    public void NextYear() => ShiftPanel(months: 12);

    public void SetMode(AntCalendarMode mode)
    {
        if (_mode.Peek() == mode) return;
        _mode.Value = mode;
        OnPanelChange?.Invoke(_panelDate.Peek(), mode);
    }

    private void SwitchToMonthMode() => SetMode(AntCalendarMode.Month);
    private void SwitchToYearMode() => SetMode(AntCalendarMode.Year);
    private void ToggleMode() => SetMode(_mode.Peek() == AntCalendarMode.Month ? AntCalendarMode.Year : AntCalendarMode.Month);

    private void ShiftPanel(int months)
    {
        var next = _panelDate.Peek().AddMonths(months);
        _panelDate.Value = new DateOnly(next.Year, next.Month, 1);
        OnPanelChange?.Invoke(_panelDate.Peek(), _mode.Peek());
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var initial = Value ?? DefaultValue ?? Today;
        _selectedDate.Value = initial;
        _panelDate.Value = new DateOnly(initial.Year, initial.Month, 1);
        _mode.Value = Mode;
        _selectedDate.Attach(ref disposables);
        _panelDate.Attach(ref disposables);
        _mode.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = CalendarToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
