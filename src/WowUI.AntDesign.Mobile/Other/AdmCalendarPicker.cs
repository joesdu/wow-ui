using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 CalendarPickerView inline date/range selection view powered by <see cref="AdmCalendar"/>.
/// </summary>
public sealed class AdmCalendarPickerView : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCalendarPickerView"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCalendarPickerView");

    private AdmCalendarSelectionMode _selectionMode = AdmCalendarSelectionMode.Single;
    private Signal<AdmCalendarSelectionMode>? _selectionModeSig;

    private DateOnly? _value;
    private Signal<DateOnly?>? _valueSig;

    private (DateOnly Start, DateOnly End)? _rangeValue;
    private Signal<(DateOnly Start, DateOnly End)?>? _rangeValueSig;

    private DateOnly _displayMonth = new(2026, 1, 1);
    private bool _displayMonthExplicit;
    private Signal<DateOnly>? _displayMonthSig;

    private DateOnly? _min;
    private Signal<DateOnly?>? _minSig;

    private DateOnly? _max;
    private Signal<DateOnly?>? _maxSig;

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
        }
    }

    /// <summary>Selected single date.</summary>
    public DateOnly? Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            if (_valueSig is not null) _valueSig.Value = value;
            _value = value;
            if (!_displayMonthExplicit && value is { } d)
            {
                var norm = new DateOnly(d.Year, d.Month, 1);
                if (_displayMonthSig is not null) _displayMonthSig.Value = norm;
                _displayMonth = norm;
            }
        }
    }

    /// <summary>Selected date range.</summary>
    public (DateOnly Start, DateOnly End)? RangeValue
    {
        get => _rangeValueSig is not null ? _rangeValueSig.Value : _rangeValue;
        set
        {
            if (_rangeValueSig is not null) _rangeValueSig.Value = value;
            _rangeValue = value;
            if (!_displayMonthExplicit && value is { } r)
            {
                var norm = new DateOnly(r.Start.Year, r.Start.Month, 1);
                if (_displayMonthSig is not null) _displayMonthSig.Value = norm;
                _displayMonth = norm;
            }
        }
    }

    /// <summary>Displayed calendar month.</summary>
    public DateOnly DisplayMonth
    {
        get => _displayMonthSig is not null ? _displayMonthSig.Value : _displayMonth;
        set
        {
            var norm = new DateOnly(value.Year, value.Month, 1);
            _displayMonthExplicit = true;
            if (_displayMonthSig is not null) _displayMonthSig.Value = norm;
            _displayMonth = norm;
        }
    }

    /// <summary>Optional minimum selectable date.</summary>
    public DateOnly? Min
    {
        get => _minSig is not null ? _minSig.Value : _min;
        set
        {
            if (_minSig is not null) _minSig.Value = value;
            _min = value;
        }
    }

    /// <summary>Optional maximum selectable date.</summary>
    public DateOnly? Max
    {
        get => _maxSig is not null ? _maxSig.Value : _max;
        set
        {
            if (_maxSig is not null) _maxSig.Value = value;
            _max = value;
        }
    }

    /// <summary>Raised when single date changes.</summary>
    public Action<DateOnly?>? OnChange { get; set; }

    /// <summary>Raised when date range changes.</summary>
    public Action<(DateOnly Start, DateOnly End)?>? OnRangeChange { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-calendar-picker-view")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);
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

        var root = Ui.Div("adm-calendar-picker-view", b =>
        {
            b.Component(() => new AdmCalendar())
             .Bind(cal =>
             {
                 cal.SelectionMode = SelectionMode;
                 cal.Value = Value;
                 cal.RangeValue = RangeValue;
                 if (_displayMonthExplicit || (Value is null && RangeValue is null))
                 {
                     cal.DisplayMonth = DisplayMonth;
                 }
                 cal.Min = Min;
                 cal.Max = Max;
                 cal.OnChange = d =>
                 {
                     Value = d;
                     OnChange?.Invoke(d);
                 };
                 cal.OnRangeChange = r =>
                 {
                     RangeValue = r;
                     OnRangeChange?.Invoke(r);
                 };
             });
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "CalendarPickerView");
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

/// <summary>
/// Ant Design Mobile v5 CalendarPicker bottom sheet modal wrapping <see cref="AdmCalendarPickerView"/>
/// with Confirm and Cancel actions.
/// </summary>
public sealed class AdmCalendarPicker : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCalendarPicker"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCalendarPicker");

    private bool _visible;
    private Signal<bool>? _visibleSig;

    private string? _title;
    private Signal<string?>? _titleSig;

    private AdmCalendarSelectionMode _selectionMode = AdmCalendarSelectionMode.Single;
    private Signal<AdmCalendarSelectionMode>? _selectionModeSig;

    private DateOnly? _value;
    private Signal<DateOnly?>? _valueSig;

    private (DateOnly Start, DateOnly End)? _rangeValue;
    private Signal<(DateOnly Start, DateOnly End)?>? _rangeValueSig;

    private DateOnly _displayMonth = new(2026, 1, 1);
    private bool _displayMonthExplicit;
    private readonly NodeRef _overlayRef = new();
    private DateOnly? _draftValue;
    private (DateOnly Start, DateOnly End)? _draftRange;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Controls visibility of the calendar picker modal sheet.</summary>
    public bool Visible
    {
        get => _visibleSig is not null ? _visibleSig.Value : _visible;
        set
        {
            if (_visibleSig is not null) _visibleSig.Value = value;
            _visible = value;
            if (value)
            {
                _draftValue = Value;
                _draftRange = RangeValue;
                SyncDisplayMonthFromSelection();
            }
        }
    }

    /// <summary>Optional header title.</summary>
    public string? Title
    {
        get => _titleSig is not null ? _titleSig.Value : _title;
        set
        {
            if (_titleSig is not null) _titleSig.Value = value;
            _title = value;
        }
    }

    /// <summary>Single date or date range selection mode.</summary>
    public AdmCalendarSelectionMode SelectionMode
    {
        get => _selectionModeSig is not null ? _selectionModeSig.Value : _selectionMode;
        set
        {
            if (_selectionModeSig is not null) _selectionModeSig.Value = value;
            _selectionMode = value;
        }
    }

    /// <summary>Confirmed single date value.</summary>
    public DateOnly? Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            if (_valueSig is not null) _valueSig.Value = value;
            _value = value;
            _draftValue = value;
            SyncDisplayMonthFromSelection();
        }
    }

    /// <summary>Confirmed date range value.</summary>
    public (DateOnly Start, DateOnly End)? RangeValue
    {
        get => _rangeValueSig is not null ? _rangeValueSig.Value : _rangeValue;
        set
        {
            if (_rangeValueSig is not null) _rangeValueSig.Value = value;
            _rangeValue = value;
            _draftRange = value;
            SyncDisplayMonthFromSelection();
        }
    }

    /// <summary>Initial calendar month displayed when opened.</summary>
    public DateOnly DisplayMonth
    {
        get => _displayMonth;
        set
        {
            _displayMonth = new DateOnly(value.Year, value.Month, 1);
            _displayMonthExplicit = true;
        }
    }

    private void SyncDisplayMonthFromSelection()
    {
        if (_displayMonthExplicit) return;
        if (_draftValue is { } d)
        {
            _displayMonth = new DateOnly(d.Year, d.Month, 1);
        }
        else if (_draftRange is { } r)
        {
            _displayMonth = new DateOnly(r.Start.Year, r.Start.Month, 1);
        }
    }

    /// <summary>Optional inclusive minimum selectable date.</summary>
    public DateOnly? Min { get; set; }

    /// <summary>Optional inclusive maximum selectable date.</summary>
    public DateOnly? Max { get; set; }

    /// <summary>Optional confirm label (defaults to locale Confirm).</summary>
    public string? ConfirmText { get; set; }

    /// <summary>Optional cancel label (defaults to locale Cancel).</summary>
    public string? CancelText { get; set; }

    /// <summary>Raised when single-date selection is confirmed.</summary>
    public Action<DateOnly?>? OnConfirm { get; set; }

    /// <summary>Raised when range selection is confirmed.</summary>
    public Action<(DateOnly Start, DateOnly End)?>? OnRangeConfirm { get; set; }

    /// <summary>Raised when the sheet closes.</summary>
    public Action? OnClose { get; set; }

    /// <summary>Commits the draft date/range (honoring <see cref="Min"/>/<see cref="Max"/>), hides the picker, and raises the confirm callback.</summary>
    public void Confirm()
    {
        if (SelectionMode == AdmCalendarSelectionMode.Single)
        {
            if (_draftValue is { } d && ((Min.HasValue && d < Min.Value) || (Max.HasValue && d > Max.Value)))
            {
                return;
            }
            Value = _draftValue;
            Visible = false;
            OnConfirm?.Invoke(_draftValue);
        }
        else
        {
            if (_draftRange is { } r)
            {
                var lo = r.Start <= r.End ? r.Start : r.End;
                var hi = r.Start <= r.End ? r.End : r.Start;
                if ((Min.HasValue && lo < Min.Value) || (Max.HasValue && hi > Max.Value))
                {
                    return;
                }
                _draftRange = (lo, hi);
            }
            RangeValue = _draftRange;
            Visible = false;
            OnRangeConfirm?.Invoke(_draftRange);
        }
        OnClose?.Invoke();
    }

    /// <summary>Closes the sheet without committing draft changes.</summary>
    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        OnClose?.Invoke();
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-calendar-picker-overlay")
           .FlexColumn()
           .JustifyContent((byte)JustifyContent.End)
           .Background(token.ColorMask);

        css.Rule(".adm-calendar-picker-sheet")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground)
           .BorderRadius(token.RadiusL);

        css.Rule(".adm-calendar-picker-header")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Height(46f)
           .Padding(0f, 12f)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-calendar-picker-title")
           .FontSize(token.FontSizeBase)
           .FontWeight(600)
           .Color(token.ColorText);

        css.Rule(".adm-calendar-picker-footer")
           .Padding(12f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _visibleSig = new Signal<bool>(_visible, scheduler);
        _titleSig = new Signal<string?>(_title, scheduler);
        _selectionModeSig = new Signal<AdmCalendarSelectionMode>(_selectionMode, scheduler);
        _valueSig = new Signal<DateOnly?>(_value, scheduler);
        _rangeValueSig = new Signal<(DateOnly, DateOnly)?>(_rangeValue, scheduler);
        _draftValue = _value;
        _draftRange = _rangeValue;
        SyncDisplayMonthFromSelection();

        var root = Ui.Div("adm-calendar-picker-host", b =>
        {
            b.If(() => Visible, () => Ui.Div("adm-calendar-picker-overlay")
                .Ref(_overlayRef)
                .OnClick(Close)
                .Child(Ui.Div("adm-calendar-picker-sheet", sheet =>
                {
                    sheet.Div("adm-calendar-picker-header", hdr =>
                    {
                        hdr.Button(() => CancelText ?? ResolvedConfig.Strings.Cancel)
                           .Style(s => s.Background(new ColorRgba(0, 0, 0, 0)).BorderWidth(0f))
                           .OnClick(Close);
                        hdr.Text(() => Title ?? string.Empty).Class("adm-calendar-picker-title");
                        hdr.Button()
                           .Style(s => s.Background(new ColorRgba(0, 0, 0, 0)).BorderWidth(0f))
                           .OnClick(Close)
                           .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.CloseOutline, Size = 18f }));
                    });

                    sheet.Component(() => new AdmCalendarPickerView())
                         .Bind(v =>
                         {
                             v.SelectionMode = SelectionMode;
                             v.Value = _draftValue;
                             v.RangeValue = _draftRange;
                             v.DisplayMonth = DisplayMonth;
                             v.Min = Min;
                             v.Max = Max;
                             v.OnChange = d => _draftValue = d;
                             v.OnRangeChange = r => _draftRange = r;
                         });

                    sheet.Div("adm-calendar-picker-footer", foot =>
                    {
                        foot.Component(() => new AdmButton
                        {
                            Color = AdmButtonColor.Primary,
                            Block = true,
                            Shape = AdmButtonShape.Rounded,
                            OnClick = Confirm
                        }).Bind(btn => btn.Text = ConfirmText ?? ResolvedConfig.Strings.Confirm);
                    });
                }).OnClick((RoutedEvent e) => e.StopPropagation())));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Dialog,
            defaultNameGetter: () => Title ?? "CalendarPicker",
            hiddenGetter: () => !Visible);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            var ov = _overlayRef.Current;
            if (!ov.IsNone && arena.IsAlive(ov))
            {
                ref var ext = ref LayoutStyleTable.Edit(arena, ov);
                ext.Position = PositionType.Fixed;
                ext.SetInset(LayoutLength.Px(0f));
                ext.SetZIndex(1000);
            }
        }, ReactiveScheduler.Current));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _visibleSig = null;
        _titleSig = null;
        _selectionModeSig = null;
        _valueSig = null;
        _rangeValueSig = null;
    }
}
