using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Scrollable column time picker (<c>ArcTimePicker.wowui</c> + <c>ArcTimePicker.wowui.cs</c>)
/// supporting <c>HH:mm</c> and <c>HH:mm:ss</c> precision, 12-hour AM/PM or 24-hour format, and a <c>Now</c> shortcut.
/// </summary>
public partial class ArcTimePicker
{
    internal readonly record struct TimeUnitItem(int Value, string Label, bool IsSelected);

    private readonly ArcPopupPortalHost _popupHost = new("ArcTimePickerPopup")
    {
        Kind = OverlayKind.Popover,
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        EstimatedWidth = 188f,
        EstimatedHeight = 264f
    };
    private NodeId _popupNode = NodeId.None;
    private NodeId _hourColNode = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Preferred anchor placement for the time picker popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;
    private NodeId _minuteColNode = NodeId.None;
    private NodeId _secondColNode = NodeId.None;

    /// <summary>Placeholder text displayed when <see cref="Value"/> is <see langword="null"/>.</summary>
    public string Placeholder { get; set; } = "Select time";

    /// <summary>When true, displays a clear action button when a time is selected.</summary>
    public bool AllowClear { get; set; } = true;

    /// <summary>Trigger size preset.</summary>
    public ArcControlSize Size { get; set; } = ArcControlSize.Medium;

    /// <summary>Optional deterministic <see cref="TimeProvider"/> used by <see cref="SelectNow"/>.</summary>
    public TimeProvider? TimeProvider { get; set; }

    /// <summary>Callback invoked when the time popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    private TimeOnly ActiveTime => Value ?? new TimeOnly(0, 0, 0);
    private bool IsPm => ActiveTime.Hour >= 12;

    /// <summary>Formatted active time string, or empty when <see cref="Value"/> is unset.</summary>
    public string FormattedValue
    {
        get
        {
            if (!Value.HasValue) return string.Empty;
            var t = Value.Value;
            if (Use12Hour)
            {
                return t.ToString(ShowSeconds ? "hh:mm:ss tt" : "hh:mm tt", CultureInfo.InvariantCulture);
            }
            return t.ToString(ShowSeconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);
        }
    }

    private string DisplayText => Value.HasValue ? FormattedValue : Placeholder;
    private string NowLabel => AmbientLocale.NowText;
    private string OkLabel => AmbientLocale.OkText;

    private float PopupWidthPx
    {
        get
        {
            var colCount = 2 + (ShowSeconds ? 1 : 0);
            var colsWidth = (colCount * 52f) + (Use12Hour ? 48f : 0f);
            var gaps = (colCount + (Use12Hour ? 1 : 0) - 1) * 4f;
            return MathF.Max(144f, colsWidth + gaps + 20f);
        }
    }

    internal IReadOnlyList<TimeUnitItem> HourItems
    {
        get
        {
            var cur = ActiveTime.Hour;
            if (Use12Hour)
            {
                var cur12 = cur % 12;
                if (cur12 == 0) cur12 = 12;
                var items = new TimeUnitItem[12];
                for (var h = 1; h <= 12; h++)
                {
                    items[h - 1] = new TimeUnitItem(h, h.ToString("00", CultureInfo.InvariantCulture), h == cur12);
                }
                return items;
            }
            else
            {
                var items = new TimeUnitItem[24];
                for (var h = 0; h < 24; h++)
                {
                    items[h] = new TimeUnitItem(h, h.ToString("00", CultureInfo.InvariantCulture), h == cur);
                }
                return items;
            }
        }
    }

    internal IReadOnlyList<TimeUnitItem> MinuteItems => BuildSixtyItems(ActiveTime.Minute);
    internal IReadOnlyList<TimeUnitItem> SecondItems => BuildSixtyItems(ActiveTime.Second);

    private static TimeUnitItem[] BuildSixtyItems(int selected)
    {
        var items = new TimeUnitItem[60];
        for (var i = 0; i < 60; i++)
        {
            items[i] = new TimeUnitItem(i, i.ToString("00", CultureInfo.InvariantCulture), i == selected);
        }
        return items;
    }

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    /// <summary>Updates the selected hour (<c>0..23</c> in 24h mode, <c>1..12</c> in 12h mode).</summary>
    public void SelectHour(int hour)
    {
        if (EffectiveDisabled) return;
        var cur = ActiveTime;
        int hour24;
        if (Use12Hour)
        {
            var h12 = Math.Clamp(hour, 1, 12) % 12;
            hour24 = IsPm ? h12 + 12 : h12;
        }
        else
        {
            hour24 = Math.Clamp(hour, 0, 23);
        }
        CommitTime(new TimeOnly(hour24, cur.Minute, ShowSeconds ? cur.Second : 0));
    }

    /// <summary>Updates the selected minute (<c>0..59</c>).</summary>
    public void SelectMinute(int minute)
    {
        if (EffectiveDisabled) return;
        var cur = ActiveTime;
        CommitTime(new TimeOnly(cur.Hour, Math.Clamp(minute, 0, 59), ShowSeconds ? cur.Second : 0));
    }

    /// <summary>Updates the selected second (<c>0..59</c>).</summary>
    public void SelectSecond(int second)
    {
        if (EffectiveDisabled) return;
        var cur = ActiveTime;
        CommitTime(new TimeOnly(cur.Hour, cur.Minute, Math.Clamp(second, 0, 59)));
    }

    /// <summary>Switches AM/PM period when <see cref="Use12Hour"/> is enabled.</summary>
    public void SelectPeriod(bool pm)
    {
        if (EffectiveDisabled) return;
        var cur = ActiveTime;
        var h12 = cur.Hour % 12;
        var nextHour = pm ? h12 + 12 : h12;
        CommitTime(new TimeOnly(nextHour, cur.Minute, ShowSeconds ? cur.Second : 0));
    }

    /// <summary>Sets the active time to the current clock time from <see cref="TimeProvider"/> and closes the popup.</summary>
    public void SelectNow()
    {
        if (EffectiveDisabled) return;
        var now = (TimeProvider ?? global::System.TimeProvider.System).GetLocalNow().DateTime;
        CommitTime(new TimeOnly(now.Hour, now.Minute, ShowSeconds ? now.Second : 0));
        Open = false;
        OnOpenChange?.Invoke(false);
    }

    /// <summary>Confirms the active time (defaulting to 00:00 if unset) and closes the popup.</summary>
    public void Confirm()
    {
        if (EffectiveDisabled) return;
        if (!Value.HasValue) CommitTime(new TimeOnly(0, 0, 0));
        Open = false;
        OnOpenChange?.Invoke(false);
    }

    /// <summary>Clears the selected time.</summary>
    public void Clear()
    {
        if (EffectiveDisabled) return;
        Value = null;
        OnChange?.Invoke(null);
    }

    /// <summary>Toggles the time picker popup open or closed.</summary>
    public void ToggleOpen()
    {
        if (EffectiveDisabled) return;
        var next = !Open;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void SelectAm() => SelectPeriod(pm: false);
    private void SelectPm() => SelectPeriod(pm: true);

    private void CommitTime(TimeOnly next)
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
        var cur = ActiveTime;
        var hourIdx = Use12Hour ? ((cur.Hour % 12) == 0 ? 11 : (cur.Hour % 12) - 1) : cur.Hour;
        ScrollColumnToIndex(arena, _hourColNode, hourIdx, stride);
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
            _ = Use12Hour;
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
        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
            SyncSelectedColumnScroll(a);
        });
    }
}
