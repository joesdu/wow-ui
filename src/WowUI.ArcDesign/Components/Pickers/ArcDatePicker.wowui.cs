using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Date input paired with an interactive <see cref="ArcCalendar"/> popup (<c>ArcDatePicker.wowui</c> + <c>ArcDatePicker.wowui.cs</c>),
/// supporting clear button, <c>Today</c> shortcut, custom <see cref="Format"/>, and <see cref="MinDate"/>/<see cref="MaxDate"/> constraints.
/// </summary>
public partial class ArcDatePicker
{
    private readonly ArcPopupPortalHost _popupHost = new("ArcDatePickerPopup")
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

    /// <summary>Preferred anchor placement for the calendar popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Date display format string (default <c>"yyyy-MM-dd"</c>).</summary>
    public string Format { get; set; } = "yyyy-MM-dd";

    /// <summary>When true, displays a clear action when a date is selected.</summary>
    public bool AllowClear { get; set; } = true;

    /// <summary>Optional predicate disabling individual calendar days.</summary>
    public Func<DateOnly, bool>? DisabledDate { get; set; }

    /// <summary>Optional deterministic <see cref="TimeProvider"/> used by <see cref="SelectToday"/>.</summary>
    public TimeProvider? TimeProvider { get; set; }

    /// <summary>Callback invoked when the popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger button node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Today's local date from <see cref="TimeProvider"/>.</summary>
    public DateOnly Today => DateOnly.FromDateTime((TimeProvider ?? global::System.TimeProvider.System).GetLocalNow().DateTime);

    /// <summary>Formatted active date string, or empty when unset.</summary>
    public string FormattedValue => Value.HasValue
        ? Value.Value.ToString(string.IsNullOrWhiteSpace(Format) ? "yyyy-MM-dd" : Format, CultureInfo.InvariantCulture)
        : string.Empty;

    private string DisplayText => Value.HasValue ? FormattedValue : Placeholder;
    private string TodayLabel => AmbientLocale.TodayText;
    private string ClearLabel => AmbientLocale.ClearText;

    /// <summary>Selects <paramref name="date"/> (honoring constraints), closes the popup, and invokes <see cref="OnChange"/>.</summary>
    public void SelectDate(DateOnly? date)
    {
        if (Disabled) return;
        if (date.HasValue)
        {
            if (MinDate.HasValue && date.Value < MinDate.Value) return;
            if (MaxDate.HasValue && date.Value > MaxDate.Value) return;
            if (DisabledDate is not null && DisabledDate(date.Value)) return;
        }
        Value = date;
        Open = false;
        OnOpenChange?.Invoke(false);
        OnChange?.Invoke(date);
    }

    /// <summary>Selects <see cref="Today"/> and closes the popup.</summary>
    public void SelectToday() => SelectDate(Today);

    /// <summary>Clears the selected date.</summary>
    public void Clear() => SelectDate(null);

    /// <summary>Toggles the calendar popup open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled) return;
        var next = !Open;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void HandleCalendarSelect(DateOnly date) => SelectDate(date);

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
        });
    }
}
