using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Start/end date range selector (<c>ArcDateRangePicker.wowui</c> + <c>ArcDateRangePicker.wowui.cs</c>)
/// featuring two-click range selection, auto-ordering, highlighted intermediate range span, and quick presets.
/// </summary>
public partial class ArcDateRangePicker
{
    private NodeId _triggerNode = NodeId.None;

    /// <summary>Date format string (default <c>"yyyy-MM-dd"</c>).</summary>
    public string Format { get; set; } = "yyyy-MM-dd";

    /// <summary>Placeholder displayed when <see cref="StartDate"/> is unset.</summary>
    public string StartPlaceholder { get; set; } = "Start date";

    /// <summary>Placeholder displayed when <see cref="EndDate"/> is unset.</summary>
    public string EndPlaceholder { get; set; } = "End date";

    /// <summary>When true, displays a clear button when either endpoint is set.</summary>
    public bool AllowClear { get; set; } = true;

    /// <summary>Optional minimum selectable date.</summary>
    public DateOnly? MinDate { get; set; }

    /// <summary>Optional maximum selectable date.</summary>
    public DateOnly? MaxDate { get; set; }

    /// <summary>Optional custom disabled-date predicate.</summary>
    public Func<DateOnly, bool>? DisabledDate { get; set; }

    /// <summary>Optional deterministic <see cref="TimeProvider"/>.</summary>
    public TimeProvider? TimeProvider { get; set; }

    /// <summary>Callback invoked when the range popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode => _triggerNode;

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

    /// <summary>Sets an explicit ordered date range and notifies <see cref="OnRangeChange"/>.</summary>
    public void SetRange(DateOnly? start, DateOnly? end)
    {
        if (Disabled) return;
        if (start.HasValue && end.HasValue && start.Value > end.Value)
        {
            (start, end) = (end, start);
        }
        StartDate = start;
        EndDate = end;
        OnRangeChange?.Invoke(start, end);
    }

    /// <summary>Clears both endpoints of the date range.</summary>
    public void Clear()
    {
        if (Disabled) return;
        StartDate = null;
        EndDate = null;
        OnRangeChange?.Invoke(null, null);
    }

    /// <summary>Selects the trailing 7-day window ending on <see cref="Today"/>.</summary>
    public void SelectLast7Days()
    {
        var t = Today;
        SetRange(t.AddDays(-6), t);
        Open = false;
        OnOpenChange?.Invoke(false);
    }

    /// <summary>Selects the full calendar month containing <see cref="Today"/>.</summary>
    public void SelectThisMonth()
    {
        var t = Today;
        var first = new DateOnly(t.Year, t.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        SetRange(first, last);
        Open = false;
        OnOpenChange?.Invoke(false);
    }

    /// <summary>Toggles the range picker popup open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled) return;
        var next = !Open;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void HandleDatePick(DateOnly date)
    {
        if (Disabled) return;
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
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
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
    }
}
