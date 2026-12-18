using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Viewport corner anchor for <see cref="ArcFloatingButtonGroup"/>.</summary>
public enum ArcFloatingPosition : byte
{
    BottomRight = 0,
    BottomLeft = 1,
    TopRight = 2,
    TopLeft = 3
}

/// <summary>
/// Viewport-anchored floating action button group (<c>ArcFloatingButtonGroup.wowui</c> + <c>ArcFloatingButtonGroup.wowui.cs</c>)
/// expanding stacked action items above or below the primary circular FAB trigger.
/// </summary>
public partial class ArcFloatingButtonGroup
{
    /// <summary>When <see langword="true"/>, selecting an item collapses the floating menu.</summary>
    public bool CollapseOnSelect { get; set; } = true;

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    internal IReadOnlyList<ArcButtonItem> SafeItems => Items ?? Array.Empty<ArcButtonItem>();

    private string PositionKey => Position switch
    {
        ArcFloatingPosition.BottomLeft => "bottom-left",
        ArcFloatingPosition.TopRight => "top-right",
        ArcFloatingPosition.TopLeft => "top-left",
        _ => "bottom-right"
    };

    /// <summary>Sets <see cref="Expanded"/> and raises <see cref="OnExpandedChange"/> when changed.</summary>
    public void SetExpanded(bool expanded)
    {
        if (EffectiveDisabled && expanded) return;
        if (Expanded == expanded) return;
        Expanded = expanded;
        OnExpandedChange?.Invoke(expanded);
    }

    /// <summary>Toggles <see cref="Expanded"/> when enabled.</summary>
    public void ToggleExpanded() => SetExpanded(!Expanded);

    /// <summary>Invokes <see cref="OnItemClick"/> for an enabled floating action item.</summary>
    public void SelectItem(ArcButtonItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (EffectiveDisabled || item.Disabled) return;
        OnItemClick?.Invoke(item);
        if (CollapseOnSelect)
        {
            SetExpanded(false);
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
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Floating Action Group",
                value: Expanded ? "expanded" : "collapsed",
                isEnabled: !EffectiveDisabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcButtonToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private void HandleTriggerClick() => ToggleExpanded();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Escape && Expanded)
        {
            evt.PreventDefault();
            SetExpanded(false);
        }
    }
}
