using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Action item descriptor shared by <see cref="ArcExpandingButtonGroup"/>,
/// <see cref="ArcFloatingButtonGroup"/>, and <see cref="ArcSplitButton"/>.
/// </summary>
public sealed record ArcButtonItem(
    string Key,
    string Label = "",
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false,
    bool Danger = false,
    string? Shortcut = null);

/// <summary>
/// Expandable trigger button revealing a strip of child action items
/// (<c>ArcExpandingButtonGroup.wowui</c> + <c>ArcExpandingButtonGroup.wowui.cs</c>).
/// </summary>
public partial class ArcExpandingButtonGroup
{
    /// <summary>When <see langword="true"/>, selecting an action item automatically collapses the group.</summary>
    public bool CollapseOnSelect { get; set; } = true;

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    internal IReadOnlyList<ArcButtonItem> SafeItems => Items ?? Array.Empty<ArcButtonItem>();

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 18f,
        _ => 15f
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

    /// <summary>Invokes <see cref="OnItemClick"/> for an enabled item and collapses if <see cref="CollapseOnSelect"/> is set.</summary>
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
                name: string.IsNullOrEmpty(TriggerLabel) ? "Expanding Actions" : TriggerLabel,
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
