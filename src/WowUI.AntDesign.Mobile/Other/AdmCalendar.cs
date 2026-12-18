using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Date selection cardinality for <see cref="AdmCalendar"/> and <see cref="AdmCalendarPicker"/>.</summary>
public enum AdmCalendarSelectionMode : byte
{
    /// <summary>Select a single calendar date.</summary>
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Matches Ant Design Mobile v5 Calendar selectionMode ('single' | 'range') API.")]
    Single = 0,

    /// <summary>Select an inclusive start..end date range.</summary>
    Range = 1
}

/// <summary>
/// Ant Design Mobile v5 Calendar month grid supporting single-date and start/end date-range selection,
/// month navigation, min/max date bounds, and localized weekday headers.
/// </summary>
public sealed class AdmCalendar : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCalendar"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCalendar");

    private AdmCalendarSelectionMode _selectionMode = AdmCalendarSelectionMode.Single;
    private Signal<AdmCalendarSelectionMode>? _selectionModeSig;

    private DateOnly? _value;
    private Signal<DateOnly?>? _valueSig;

    private (DateOnly Start, DateOnly End)? _rangeValue;
    private Signal<(DateOnly Start, DateOnly End)?>? _rangeValueSig;

    private DateOnly _displayMonth = new(2026, 1, 1);
    private Signal<DateOnly>? _displayMonthSig;

    private DateOnly? _min;
    private Signal<DateOnly?>? _minSig;

    private DateOnly? _max;
    private Signal<DateOnly?>? _maxSig;

    private DateOnly? _pendingRangeStart;
    private readonly NodeRef _gridRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Single date or date range selection mode.</summary>
    public AdmCalendarSelectionMode SelectionMode
    {
        get => _selectionModeSig is not null ? _selectionModeSig.Value : _selectionMode;
        set
        {
            if (_selectionModeSig is not null) _selectionModeSig.Value = value;
            _selectionMode = value;
            _pendingRangeStart = null;
        }
    }

    /// <summary>Selected single date (used when <see cref="SelectionMode"/> is <see cref="AdmCalendarSelectionMode.Single"/>).</summary>
    public DateOnly? Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            if (_valueSig is not null) _valueSig.Value = value;
            _value = value;
            if (value is { } d)
            {
                DisplayMonth = new DateOnly(d.Year, d.Month, 1);
            }
        }
    }

    /// <summary>Selected date range (used when <see cref="SelectionMode"/> is <see cref="AdmCalendarSelectionMode.Range"/>).</summary>
    public (DateOnly Start, DateOnly End)? RangeValue
    {
        get => _rangeValueSig is not null ? _rangeValueSig.Value : _rangeValue;
        set
        {
            var normalized = value is { } r
                ? (r.Start <= r.End ? (r.Start, r.End) : (r.End, r.Start))
                : ((DateOnly, DateOnly)?)null;
            if (_rangeValueSig is not null) _rangeValueSig.Value = normalized;
            _rangeValue = normalized;
            if (normalized is { } n)
            {
                DisplayMonth = new DateOnly(n.Item1.Year, n.Item1.Month, 1);
            }
        }
    }

    /// <summary>First day of the currently displayed calendar month.</summary>
    public DateOnly DisplayMonth
    {
        get => _displayMonthSig is not null ? _displayMonthSig.Value : _displayMonth;
        set
        {
            var normalized = new DateOnly(value.Year, value.Month, 1);
            if (_displayMonthSig is not null) _displayMonthSig.Value = normalized;
            _displayMonth = normalized;
        }
    }

    /// <summary>Optional inclusive minimum selectable date.</summary>
    public DateOnly? Min
    {
        get => _minSig is not null ? _minSig.Value : _min;
        set
        {
            if (_minSig is not null) _minSig.Value = value;
            _min = value;
        }
    }

    /// <summary>Optional inclusive maximum selectable date.</summary>
    public DateOnly? Max
    {
        get => _maxSig is not null ? _maxSig.Value : _max;
        set
        {
            if (_maxSig is not null) _maxSig.Value = value;
            _max = value;
        }
    }

    /// <summary>Raised when a single date is selected.</summary>
    public Action<DateOnly?>? OnChange { get; set; }

    /// <summary>Raised when a date range is selected or updated.</summary>
    public Action<(DateOnly Start, DateOnly End)?>? OnRangeChange { get; set; }

    /// <summary>Navigates the visible calendar grid to the previous month.</summary>
    public void PrevMonth() => DisplayMonth = DisplayMonth.AddMonths(-1);

    /// <summary>Navigates the visible calendar grid to the next month.</summary>
    public void NextMonth() => DisplayMonth = DisplayMonth.AddMonths(1);

    /// <summary>Returns true when <paramref name="date"/> falls outside <see cref="Min"/>..<see cref="Max"/>.</summary>
    public bool IsDisabled(DateOnly date)
        => (Min is { } min && date < min) || (Max is { } max && date > max);

    /// <summary>Selects <paramref name="date"/> according to <see cref="SelectionMode"/>.</summary>
    public void SelectDate(DateOnly date)
    {
        if (IsDisabled(date)) return;

        if (SelectionMode == AdmCalendarSelectionMode.Single)
        {
            Value = date;
            OnChange?.Invoke(date);
            return;
        }

        if (_pendingRangeStart is not { } start)
        {
            _pendingRangeStart = date;
            var singleDayRange = (date, date);
            RangeValue = singleDayRange;
            OnRangeChange?.Invoke(singleDayRange);
        }
        else
        {
            _pendingRangeStart = null;
            var ordered = start <= date ? (start, date) : (date, start);
            RangeValue = ordered;
            OnRangeChange?.Invoke(ordered);
        }
    }

    /// <summary>True when <paramref name="date"/> is selected (endpoint or single value).</summary>
    public bool IsSelectedEndpoint(DateOnly date)
    {
        if (SelectionMode == AdmCalendarSelectionMode.Single)
        {
            return Value == date;
        }

        return RangeValue is { } r && (r.Start == date || r.End == date);
    }

    /// <summary>True when <paramref name="date"/> lies strictly within the selected date range.</summary>
    public bool IsInSelectedRange(DateOnly date)
        => SelectionMode == AdmCalendarSelectionMode.Range
           && RangeValue is { } r
           && date > r.Start
           && date < r.End;

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-calendar")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground)
           .Padding(8f, 12f)
           .Gap(8f);

        css.Rule(".adm-calendar-header")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Height(40f);

        css.Rule(".adm-calendar-title")
           .FontSize(token.FontSizeBase)
           .FontWeight(600)
           .Color(token.ColorText);

        css.Rule(".adm-calendar-nav")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(32f)
           .Height(32f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorTextSecondary);

        css.Rule(".adm-calendar-weekdays")
           .FlexRow()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-calendar-weekday")
           .FlexGrow(1f)
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(28f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeSM);

        css.Rule(".adm-calendar-grid")
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-calendar-cell")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(40f)
           .BorderRadius(token.RadiusS)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-calendar-cell-selected")
           .Background(token.ColorPrimary)
           .Color(token.ColorWhite)
           .FontWeight(600);

        css.Rule(".adm-calendar-cell-range")
           .Background(token.ColorPrimaryLight)
           .Color(token.ColorPrimary);

        css.Rule(".adm-calendar-cell-disabled")
           .Opacity(0.35f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _selectionModeSig = new Signal<AdmCalendarSelectionMode>(_selectionMode, scheduler);
        _valueSig = new Signal<DateOnly?>(_value, scheduler);
        _rangeValueSig = new Signal<(DateOnly, DateOnly)?>(_rangeValue, scheduler);
        _displayMonthSig = new Signal<DateOnly>(_displayMonth, scheduler);
        _minSig = new Signal<DateOnly?>(_min, scheduler);
        _maxSig = new Signal<DateOnly?>(_max, scheduler);

        var root = Ui.Div("adm-calendar", b =>
        {
            b.Div("adm-calendar-header", hdr =>
            {
                hdr.Button()
                   .Class("adm-calendar-nav")
                   .OnClick(PrevMonth)
                   .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.LeftOutline, Size = 16f }));

                hdr.Text(() => string.Create(CultureInfo.InvariantCulture, $"{DisplayMonth.Year}-{DisplayMonth.Month:00}"))
                   .Class("adm-calendar-title");

                hdr.Button()
                   .Class("adm-calendar-nav")
                   .OnClick(NextMonth)
                   .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.RightOutline, Size = 16f }));
            });

            b.Div("adm-calendar-weekdays", wk =>
            {
                wk.Dynamic(inner =>
                {
                    var names = ResolvedConfig.Strings.WeekdayShortNames;
                    for (var i = 0; i < names.Count; i++)
                    {
                        inner.Div("adm-calendar-weekday", cell => cell.Text(names[i]));
                    }
                });
            });

            b.Div("adm-calendar-grid", grid =>
            {
                grid.Dynamic(inner =>
                {
                    var month = DisplayMonth;
                    _ = Value;
                    _ = RangeValue;
                    _ = SelectionMode;
                    _ = Min;
                    _ = Max;

                    var firstDay = new DateOnly(month.Year, month.Month, 1);
                    var leadOffset = (int)firstDay.DayOfWeek;
                    var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);

                    inner.Repeat(leadOffset, _ => Ui.Div("adm-calendar-cell"));
                    for (var day = 1; day <= daysInMonth; day++)
                    {
                        var date = new DateOnly(month.Year, month.Month, day);
                        var disabled = IsDisabled(date);
                        var selected = IsSelectedEndpoint(date);
                        var inRange = IsInSelectedRange(date);

                        inner.Button(day.ToString(CultureInfo.InvariantCulture))
                             .Class("adm-calendar-cell")
                             .ClassWhen("adm-calendar-cell-selected", () => selected)
                             .ClassWhen("adm-calendar-cell-range", () => inRange)
                             .ClassWhen("adm-calendar-cell-disabled", () => disabled)
                             .StateWhen(ElementStateFlags.Disabled, () => disabled)
                             .StateWhen(ElementStateFlags.Selected, () => selected)
                             .OnClick(() => SelectDate(date));
                    }
                });
            }).Ref(_gridRef);
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "Calendar");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        var grid = _gridRef.Current;
        if (!grid.IsNone && arena.IsAlive(grid))
        {
            ref var ext = ref LayoutStyleTable.Edit(arena, grid);
            ext.Display = LayoutDisplayMode.Grid;
            ext.GridTemplateColumns = GridTemplateTracks.Repeat(7, GridTrackSize.Fr(1f));
            ext.SetGap(4f);
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _selectionModeSig = null;
        _valueSig = null;
        _rangeValueSig = null;
        _displayMonthSig = null;
        _minSig = null;
        _maxSig = null;
    }
}
