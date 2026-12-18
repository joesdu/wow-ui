using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>View mode of <see cref="ArcCalendar"/>.</summary>
public enum ArcCalendarViewMode : byte
{
    Month = 0,
    Year = 1
}

/// <summary>
/// Full month/year interactive calendar grid (<c>ArcCalendar.wowui</c> + <c>ArcCalendar.wowui.cs</c>)
/// with 6x7 day grid, 3x4 month picker, <see cref="MinDate"/>/<see cref="MaxDate"/>/<see cref="DisabledDate"/>
/// validation, <see cref="TimeProvider"/> determinism, and range span highlighting.
/// </summary>
public partial class ArcCalendar
{
    internal sealed record CalendarDayCell(
        string Key,
        DateOnly Date,
        string DayLabel,
        bool InCurrentMonth,
        bool IsToday,
        bool IsSelected,
        bool IsInRange,
        bool IsRangeEdge,
        bool IsDisabled);

    internal sealed record CalendarMonthItem(int Month, string Label, bool IsSelected);

    private static readonly string[] WeekdayNames = ["Su", "Mo", "Tu", "We", "Th", "Fr", "Sa"];
    private static readonly string[] MonthNames = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private readonly ArcScopedState<DateOnly> _activeMonth = new(new DateOnly(2026, 1, 1));
    private readonly ArcScopedState<ArcCalendarViewMode> _viewMode = new(ArcCalendarViewMode.Month);
    private readonly ArcScopedState<DateOnly?> _rangeStart = new(null);
    private readonly ArcScopedState<DateOnly?> _rangeEnd = new(null);

    /// <summary>Optional range start date highlighted by <see cref="ArcDateRangePicker"/>.</summary>
    public DateOnly? RangeStart
    {
        get => _rangeStart.Value;
        set => _rangeStart.Value = value;
    }

    /// <summary>Optional range end date highlighted by <see cref="ArcDateRangePicker"/>.</summary>
    public DateOnly? RangeEnd
    {
        get => _rangeEnd.Value;
        set => _rangeEnd.Value = value;
    }

    /// <summary>Callback invoked when the displayed month/year changes.</summary>
    public Action<DateOnly>? OnMonthChange { get; set; }

    /// <summary>Active calendar view mode (<see cref="ArcCalendarViewMode.Month"/> or <see cref="ArcCalendarViewMode.Year"/>).</summary>
    public ArcCalendarViewMode ViewMode => _viewMode.Value;

    /// <summary>Today's local date derived from <see cref="TimeProvider"/>.</summary>
    public DateOnly Today => DateOnly.FromDateTime((TimeProvider ?? global::System.TimeProvider.System).GetLocalNow().DateTime);

    /// <summary>First day of the currently visible month.</summary>
    public DateOnly CurrentDisplayMonth => _activeMonth.Value;

    private static IReadOnlyList<string> WeekdayHeaders => WeekdayNames;

    private string HeaderTitle
    {
        get
        {
            var m = _activeMonth.Value;
            return _viewMode.Value == ArcCalendarViewMode.Month
                ? $"{MonthNames[m.Month - 1]} {m.Year.ToString(CultureInfo.InvariantCulture)}"
                : m.Year.ToString(CultureInfo.InvariantCulture);
        }
    }

    internal IReadOnlyList<CalendarDayCell> MonthCells
    {
        get
        {
            var month = _activeMonth.Value;
            var first = new DateOnly(month.Year, month.Month, 1);
            var startOffset = (int)first.DayOfWeek;
            var gridStart = first.AddDays(-startOffset);
            var today = Today;
            var selected = SelectedDate;
            var rStart = _rangeStart.Value;
            var rEnd = _rangeEnd.Value;
            if (rStart.HasValue && rEnd.HasValue && rStart.Value > rEnd.Value)
            {
                (rStart, rEnd) = (rEnd, rStart);
            }

            var cells = new CalendarDayCell[42];
            for (var i = 0; i < 42; i++)
            {
                var d = gridStart.AddDays(i);
                var isEdge = (rStart.HasValue && d == rStart.Value) || (rEnd.HasValue && d == rEnd.Value);
                var inRange = rStart.HasValue && rEnd.HasValue && d > rStart.Value && d < rEnd.Value;
                cells[i] = new CalendarDayCell(
                    Key: d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Date: d,
                    DayLabel: d.Day.ToString(CultureInfo.InvariantCulture),
                    InCurrentMonth: d.Year == month.Year && d.Month == month.Month,
                    IsToday: d == today,
                    IsSelected: selected.HasValue && d == selected.Value,
                    IsInRange: inRange,
                    IsRangeEdge: isEdge,
                    IsDisabled: IsDateDisabled(d));
            }
            return cells;
        }
    }

    internal IReadOnlyList<CalendarMonthItem> MonthItems
    {
        get
        {
            var month = _activeMonth.Value;
            var selected = SelectedDate;
            var items = new CalendarMonthItem[12];
            for (var m = 1; m <= 12; m++)
            {
                var isSel = (selected.HasValue && selected.Value.Year == month.Year && selected.Value.Month == m)
                    || (!selected.HasValue && month.Month == m);
                items[m - 1] = new CalendarMonthItem(m, MonthNames[m - 1], isSel);
            }
            return items;
        }
    }

    /// <summary>Returns true when <paramref name="date"/> violates <see cref="MinDate"/>, <see cref="MaxDate"/>, or <see cref="DisabledDate"/>.</summary>
    public bool IsDateDisabled(DateOnly date)
    {
        if (MinDate.HasValue && date < MinDate.Value) return true;
        if (MaxDate.HasValue && date > MaxDate.Value) return true;
        return DisabledDate is not null && DisabledDate(date);
    }

    /// <summary>Selects <paramref name="date"/> if enabled, aligns the visible month, and notifies <see cref="OnSelect"/>.</summary>
    public void SelectDate(DateOnly date)
    {
        if (IsDateDisabled(date)) return;
        SelectedDate = date;
        var nextMonth = new DateOnly(date.Year, date.Month, 1);
        _activeMonth.Value = nextMonth;
        DisplayMonth = nextMonth;
        OnSelect?.Invoke(date);
    }

    /// <summary>Selects a month in Year view and returns to Month view.</summary>
    public void SelectMonth(int month)
    {
        var current = _activeMonth.Peek();
        var next = new DateOnly(current.Year, Math.Clamp(month, 1, 12), 1);
        _activeMonth.Value = next;
        DisplayMonth = next;
        _viewMode.Value = ArcCalendarViewMode.Month;
        OnMonthChange?.Invoke(next);
    }

    /// <summary>Moves to the previous month.</summary>
    public void PrevMonth() => ShiftMonths(-1);

    /// <summary>Moves to the next month.</summary>
    public void NextMonth() => ShiftMonths(1);

    /// <summary>Moves back one year.</summary>
    public void PrevYear() => ShiftMonths(-12);

    /// <summary>Moves forward one year.</summary>
    public void NextYear() => ShiftMonths(12);

    /// <summary>Navigates the visible month to <see cref="Today"/>.</summary>
    public void GoToToday()
    {
        var t = Today;
        var next = new DateOnly(t.Year, t.Month, 1);
        _activeMonth.Value = next;
        DisplayMonth = next;
        _viewMode.Value = ArcCalendarViewMode.Month;
        OnMonthChange?.Invoke(next);
    }

    /// <summary>Switches between Month and Year grid views.</summary>
    public void ToggleViewMode()
    {
        _viewMode.Value = _viewMode.Peek() == ArcCalendarViewMode.Month
            ? ArcCalendarViewMode.Year
            : ArcCalendarViewMode.Month;
    }

    private void ShiftMonths(int delta)
    {
        var next = _activeMonth.Peek().AddMonths(delta);
        var normalized = new DateOnly(next.Year, next.Month, 1);
        _activeMonth.Value = normalized;
        DisplayMonth = normalized;
        OnMonthChange?.Invoke(normalized);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var seed = DisplayMonth ?? SelectedDate ?? Today;
        _activeMonth.Value = new DateOnly(seed.Year, seed.Month, 1);
        _activeMonth.Attach(ref disposables);
        _viewMode.Attach(ref disposables);
        _rangeStart.Attach(ref disposables);
        _rangeEnd.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var dm = DisplayMonth;
            if (!dm.HasValue) return;
            var normalized = new DateOnly(dm.Value.Year, dm.Value.Month, 1);
            if (_activeMonth.Peek() != normalized)
            {
                _activeMonth.Value = normalized;
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Calendar",
                value: SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? HeaderTitle,
                isEnabled: true);
        }, scheduler));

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
    }
}
