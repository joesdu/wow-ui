using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Combined date and time picker (<c>ArcDateTimePicker.wowui</c> + <c>ArcDateTimePicker.wowui.cs</c>)
/// pairing <see cref="ArcCalendar"/> with side-by-side <c>HH / mm (/ ss)</c> time columns, <c>Now</c>, and <c>OK</c> confirmation.
/// </summary>
public partial class ArcDateTimePicker
{
    internal readonly record struct DateTimeUnitItem(int Value, string Label, bool IsSelected);

    private readonly ArcPopupPortalHost _popupHost = new("ArcDateTimePickerPopup")
    {
        Kind = OverlayKind.Popover,
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        EstimatedWidth = 400f,
        EstimatedHeight = 352f
    };
    private NodeId _popupNode = NodeId.None;
    private NodeId _hourColNode = NodeId.None;
    private NodeId _minuteColNode = NodeId.None;
    private NodeId _secondColNode = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Preferred anchor placement for the date-time popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Placeholder displayed when <see cref="Value"/> is <see langword="null"/>.</summary>
    public string Placeholder { get; set; } = "Select date & time";

    /// <summary>When true, displays a clear button on the trigger.</summary>
    public bool AllowClear { get; set; } = true;

    /// <summary>Trigger size preset.</summary>
    public ArcControlSize Size { get; set; } = ArcControlSize.Medium;

    /// <summary>Optional minimum selectable date.</summary>
    public DateOnly? MinDate { get; set; }

    /// <summary>Optional maximum selectable date.</summary>
    public DateOnly? MaxDate { get; set; }

    /// <summary>Optional deterministic <see cref="TimeProvider"/>.</summary>
    public TimeProvider? TimeProvider { get; set; }

    /// <summary>Callback invoked when the popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    private DateTime LocalNow => (TimeProvider ?? global::System.TimeProvider.System).GetLocalNow().DateTime;
    private DateOnly TodayDate => DateOnly.FromDateTime(LocalNow);
    private DateOnly? ActiveDateOnly => Value.HasValue ? DateOnly.FromDateTime(Value.Value) : null;
    private TimeOnly ActiveTimeOnly => Value.HasValue ? TimeOnly.FromDateTime(Value.Value) : new TimeOnly(0, 0, 0);

    /// <summary>Formatted active date-time string, or empty when unset.</summary>
    public string FormattedValue => Value.HasValue
        ? Value.Value.ToString(ShowSeconds ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
        : string.Empty;

    private string DisplayText => Value.HasValue ? FormattedValue : Placeholder;
    private string TimeHeaderText => ActiveTimeOnly.ToString(ShowSeconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);
    private string NowLabel => AmbientLocale.NowText;
    private string OkLabel => AmbientLocale.OkText;

    internal IReadOnlyList<DateTimeUnitItem> HourItems => BuildRange(24, ActiveTimeOnly.Hour);
    internal IReadOnlyList<DateTimeUnitItem> MinuteItems => BuildRange(60, ActiveTimeOnly.Minute);
    internal IReadOnlyList<DateTimeUnitItem> SecondItems => BuildRange(60, ActiveTimeOnly.Second);

    private static DateTimeUnitItem[] BuildRange(int count, int selected)
    {
        var arr = new DateTimeUnitItem[count];
        for (var i = 0; i < count; i++)
        {
            arr[i] = new DateTimeUnitItem(i, i.ToString("00", CultureInfo.InvariantCulture), i == selected);
        }
        return arr;
    }

    /// <summary>Updates the date portion while preserving the active time component.</summary>
    public void SelectDate(DateOnly date)
    {
        if (Disabled) return;
        if (MinDate.HasValue && date < MinDate.Value) return;
        if (MaxDate.HasValue && date > MaxDate.Value) return;
        var t = ActiveTimeOnly;
        var next = date.ToDateTime(ShowSeconds ? t : new TimeOnly(t.Hour, t.Minute, 0));
        CommitDateTime(next);
    }

    /// <summary>Updates the time portion while preserving the active date (defaulting to today if unset).</summary>
    public void SelectTime(TimeOnly time)
    {
        if (Disabled) return;
        var d = ActiveDateOnly ?? TodayDate;
        var next = d.ToDateTime(ShowSeconds ? time : new TimeOnly(time.Hour, time.Minute, 0));
        CommitDateTime(next);
    }

    /// <summary>Updates the hour component (<c>0..23</c>).</summary>
    public void SelectHour(int hour)
    {
        var t = ActiveTimeOnly;
        SelectTime(new TimeOnly(Math.Clamp(hour, 0, 23), t.Minute, ShowSeconds ? t.Second : 0));
    }

    /// <summary>Updates the minute component (<c>0..59</c>).</summary>
    public void SelectMinute(int minute)
    {
        var t = ActiveTimeOnly;
        SelectTime(new TimeOnly(t.Hour, Math.Clamp(minute, 0, 59), ShowSeconds ? t.Second : 0));
    }

    /// <summary>Updates the second component (<c>0..59</c>).</summary>
    public void SelectSecond(int second)
    {
        var t = ActiveTimeOnly;
        SelectTime(new TimeOnly(t.Hour, t.Minute, Math.Clamp(second, 0, 59)));
    }

    /// <summary>Selects the current local date and time from <see cref="TimeProvider"/> and closes the popup.</summary>
    public void SelectNow()
    {
        if (Disabled) return;
        var now = LocalNow;
        CommitDateTime(new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, ShowSeconds ? now.Second : 0));
        Open = false;
        OnOpenChange?.Invoke(false);
    }

    /// <summary>Confirms the active date-time value and closes the popup.</summary>
    public void Confirm()
    {
        if (Disabled) return;
        if (!Value.HasValue) CommitDateTime(TodayDate.ToDateTime(new TimeOnly(0, 0, 0)));
        Open = false;
        OnOpenChange?.Invoke(false);
    }

    /// <summary>Clears the active date-time value.</summary>
    public void Clear()
    {
        if (Disabled) return;
        Value = null;
        OnChange?.Invoke(null);
    }

    /// <summary>Toggles the combined popup open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled) return;
        var next = !Open;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void CommitDateTime(DateTime next)
    {
        Value = next;
        OnChange?.Invoke(next);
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

    private void HandleHourScroll(RoutedEvent evt) => ScrollColumn(_hourColNode, evt);
    private void HandleMinuteScroll(RoutedEvent evt) => ScrollColumn(_minuteColNode, evt);
    private void HandleSecondScroll(RoutedEvent evt) => ScrollColumn(_secondColNode, evt);

    private void ScrollColumn(NodeId colNode, RoutedEvent evt)
    {
        if (MountedArena is { } arena && !colNode.IsNone && arena.IsAlive(colNode))
        {
            if (LayoutStyleTable.ScrollBy(arena, colNode, 0f, evt.DeltaY))
            {
                evt.StopPropagation();
            }
        }
    }

    private void SyncSelectedColumnScroll(NodeArena arena)
    {
        if (!Open) return;
        var global = CurrentArcToken;
        var token = ArcPickerToken.FromGlobal(in global);
        var stride = token.CellSize + 2f;
        var cur = ActiveTimeOnly;
        ScrollColumnToIndex(arena, _hourColNode, cur.Hour, stride);
        ScrollColumnToIndex(arena, _minuteColNode, cur.Minute, stride);
        if (ShowSeconds)
        {
            ScrollColumnToIndex(arena, _secondColNode, cur.Second, stride);
        }
    }

    private static void ScrollColumnToIndex(NodeArena arena, NodeId colNode, int index, float stride)
    {
        if (colNode.IsNone || !arena.IsAlive(colNode) || index < 0) return;
        LayoutStyleTable.Edit(arena, colNode).OverflowY = OverflowMode.Scroll;
        var targetY = MathF.Max(0f, (index - 1) * stride);
        LayoutStyleTable.SetScrollOffset(arena, colNode, 0f, targetY);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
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
                SyncSelectedColumnScroll(a);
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
            _ = Open;
            _ = Value;
            _ = ShowSeconds;
            if (!arena.IsAlive(rootNode)) return;
            SyncSelectedColumnScroll(arena);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: Placeholder,
                value: FormattedValue,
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
            SyncSelectedColumnScroll(a);
        });
    }
}
