using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Start/end date range selector (<c>ArcDateRangePicker.wowui</c> + <c>ArcDateRangePicker.wowui.cs</c>)
/// featuring two-click range selection, auto-ordering, highlighted intermediate range span, and quick presets.
/// </summary>
public partial class ArcDateRangePicker
{
    private readonly ArcScopedState<DateOnly?> _minDate = new(null);
    private readonly ArcScopedState<DateOnly?> _maxDate = new(null);
    private readonly ArcScopedState<Func<DateOnly, bool>?> _disabledDate = new(null);
    private readonly ArcScopedState<TimeProvider?> _timeProvider = new(null);
    private readonly ArcPopupPortalHost _popupHost = new("ArcDateRangePickerPopup")
    {
        Kind = OverlayKind.Popover,
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        EstimatedWidth = 286f,
        EstimatedHeight = 348f
    };
    private NodeId _popupNode = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Preferred anchor placement for the range picker popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Date format string (default <c>"yyyy-MM-dd"</c>).</summary>
    public string Format { get; set; } = "yyyy-MM-dd";

    /// <summary>Placeholder displayed when <see cref="StartDate"/> is unset.</summary>
    public string StartPlaceholder { get; set; } = "Start date";

    /// <summary>Placeholder displayed when <see cref="EndDate"/> is unset.</summary>
    public string EndPlaceholder { get; set; } = "End date";

    /// <summary>When true, displays a clear button when either endpoint is set.</summary>
    public bool AllowClear { get; set; } = true;

    /// <summary>Optional minimum selectable date.</summary>
    public DateOnly? MinDate
    {
        get => _minDate.Value;
        set => _minDate.Value = value;
    }

    /// <summary>Optional maximum selectable date.</summary>
    public DateOnly? MaxDate
    {
        get => _maxDate.Value;
        set => _maxDate.Value = value;
    }

    /// <summary>Optional custom disabled-date predicate.</summary>
    public Func<DateOnly, bool>? DisabledDate
    {
        get => _disabledDate.Value;
        set => _disabledDate.Value = value;
    }

    /// <summary>Optional deterministic <see cref="TimeProvider"/>.</summary>
    public TimeProvider? TimeProvider
    {
        get => _timeProvider.Value;
        set => _timeProvider.Value = value;
    }

    /// <summary>Callback invoked when the range popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Today's date from <see cref="TimeProvider"/>.</summary>
    public DateOnly Today => DateOnly.FromDateTime((TimeProvider ?? global::System.TimeProvider.System).GetLocalNow().DateTime);

    private string EffectiveFormat => string.IsNullOrWhiteSpace(Format) ? "yyyy-MM-dd" : Format;

    private string StartDisplayText => StartDate.HasValue
        ? StartDate.Value.ToString(EffectiveFormat, CultureInfo.InvariantCulture)
        : StartPlaceholder;

    private string EndDisplayText => EndDate.HasValue
        ? EndDate.Value.ToString(EffectiveFormat, CultureInfo.InvariantCulture)
        : EndPlaceholder;

    private string ClearLabel => AmbientLocale.ClearText;

    /// <summary>Returns <see langword="true"/> when <paramref name="date"/> violates <see cref="MinDate"/>, <see cref="MaxDate"/>, or <see cref="DisabledDate"/>.</summary>
    public bool IsDateDisabled(DateOnly date)
    {
        if (MinDate.HasValue && date < MinDate.Value) return true;
        if (MaxDate.HasValue && date > MaxDate.Value) return true;
        var predicate = DisabledDate;
        return predicate is not null && predicate(date);
    }

    /// <summary>True when the trailing 7-day preset can form a valid selectable range under active date constraints.</summary>
    public bool CanSelectLast7Days
    {
        get
        {
            var t = Today;
            return TryResolvePresetRange(t.AddDays(-6), t, out _, out _);
        }
    }

    /// <summary>True when the current-month preset can form a valid selectable range under active date constraints.</summary>
    public bool CanSelectThisMonth
    {
        get
        {
            var t = Today;
            var first = new DateOnly(t.Year, t.Month, 1);
            var last = first.AddMonths(1).AddDays(-1);
            return TryResolvePresetRange(first, last, out _, out _);
        }
    }

    private bool TryResolvePresetRange(
        DateOnly candidateStart,
        DateOnly candidateEnd,
        out DateOnly resolvedStart,
        out DateOnly resolvedEnd)
    {
        if (candidateStart > candidateEnd)
        {
            (candidateStart, candidateEnd) = (candidateEnd, candidateStart);
        }

        if (MinDate.HasValue && MaxDate.HasValue && MinDate.Value > MaxDate.Value)
        {
            resolvedStart = default;
            resolvedEnd = default;
            return false;
        }

        var start = MinDate.HasValue && candidateStart < MinDate.Value ? MinDate.Value : candidateStart;
        var end = MaxDate.HasValue && candidateEnd > MaxDate.Value ? MaxDate.Value : candidateEnd;
        if (start > end)
        {
            resolvedStart = default;
            resolvedEnd = default;
            return false;
        }

        while (start <= end && IsDateDisabled(start))
        {
            if (start == DateOnly.MaxValue)
            {
                resolvedStart = default;
                resolvedEnd = default;
                return false;
            }
            start = start.AddDays(1);
        }

        while (end >= start && IsDateDisabled(end))
        {
            if (end == DateOnly.MinValue)
            {
                resolvedStart = default;
                resolvedEnd = default;
                return false;
            }
            end = end.AddDays(-1);
        }

        if (start > end)
        {
            resolvedStart = default;
            resolvedEnd = default;
            return false;
        }

        resolvedStart = start;
        resolvedEnd = end;
        return true;
    }

    /// <summary>Sets an explicit ordered date range if valid under active date constraints, and notifies <see cref="OnRangeChange"/>.</summary>
    public void SetRange(DateOnly? start, DateOnly? end)
    {
        if (Disabled || AmbientDisabled) return;
        if (start.HasValue && end.HasValue && start.Value > end.Value)
        {
            (start, end) = (end, start);
        }
        if ((start.HasValue && IsDateDisabled(start.Value))
            || (end.HasValue && IsDateDisabled(end.Value)))
        {
            return;
        }
        StartDate = start;
        EndDate = end;
        OnRangeChange?.Invoke(start, end);
    }

    /// <summary>Clears both endpoints of the date range.</summary>
    public void Clear()
    {
        if (Disabled || AmbientDisabled) return;
        StartDate = null;
        EndDate = null;
        OnRangeChange?.Invoke(null, null);
    }

    /// <summary>Selects the trailing 7-day window ending on <see cref="Today"/>, clamped to active date constraints.</summary>
    public void SelectLast7Days()
    {
        if (Disabled || AmbientDisabled) return;
        var t = Today;
        if (!TryResolvePresetRange(t.AddDays(-6), t, out var start, out var end))
        {
            return;
        }
        SetRange(start, end);
        Open = false;
        OnOpenChange?.Invoke(false);
    }

    /// <summary>Selects the full calendar month containing <see cref="Today"/>, clamped to active date constraints.</summary>
    public void SelectThisMonth()
    {
        if (Disabled || AmbientDisabled) return;
        var t = Today;
        var first = new DateOnly(t.Year, t.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        if (!TryResolvePresetRange(first, last, out var start, out var end))
        {
            return;
        }
        SetRange(start, end);
        Open = false;
        OnOpenChange?.Invoke(false);
    }

    /// <summary>Toggles the range picker popup open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled || AmbientDisabled) return;
        var next = !Open;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void HandleDatePick(DateOnly date)
    {
        if (Disabled || AmbientDisabled || IsDateDisabled(date)) return;
        if (!StartDate.HasValue || EndDate.HasValue)
        {
            StartDate = date;
            EndDate = null;
            OnRangeChange?.Invoke(date, null);
            return;
        }

        var start = StartDate.Value;
        var end = date;
        if (end < start) (start, end) = (end, start);
        StartDate = start;
        EndDate = end;
        Open = false;
        OnOpenChange?.Invoke(false);
        OnRangeChange?.Invoke(start, end);
    }

    private void HandleTriggerClick(RoutedEvent evt)
    {
        if (Disabled) return;
        evt.StopPropagation();
        ToggleOpen();
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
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

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _minDate.Attach(ref disposables);
        _maxDate.Attach(ref disposables);
        _disabledDate.Attach(ref disposables);
        _timeProvider.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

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
            var summary = StartDate.HasValue || EndDate.HasValue
                ? $"{StartDisplayText} - {EndDisplayText}"
                : string.Empty;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: "DateRangePicker",
                value: summary,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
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

        var calHandle = cache.GetOrCreate(in theme, ArcCalendar.StyleKey, in token, patchHash, ArcCalendar.GenerateStyles);
        if (cache.TryGetSheet(calHandle, out var calSheet) && calSheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, calSheet);
        }

        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }
}
