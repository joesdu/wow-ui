using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Card container with collapsible body, summary slot, and chevron toggle
/// (<c>ArcExpandableCard.wowui</c> + <c>ArcExpandableCard.wowui.cs</c>).
/// </summary>
public partial class ArcExpandableCard
{
    private readonly ArcScopedState<bool> _localExpanded = new(false);
    private bool _lastSyncedExpanded;

    /// <summary>Optional named slot rendered in the header summary area alongside the chevron.</summary>
    public WowSlot? SummarySlot
    {
        get => GetSlot("summary");
        set => SetSlot("summary", value);
    }

    /// <summary>Current expanded state.</summary>
    public bool IsExpanded => _localExpanded.Value;

    internal bool HasSummarySlot => HasSlot("summary");

    /// <summary>Toggles expanded state and invokes <see cref="OnExpandedChange"/>.</summary>
    public void Toggle() => SetExpanded(!_localExpanded.Peek());

    /// <summary>Expands the card body.</summary>
    public void Expand() => SetExpanded(true);

    /// <summary>Collapses the card body.</summary>
    public void Collapse() => SetExpanded(false);

    /// <summary>Sets the expanded state explicitly.</summary>
    public void SetExpanded(bool next)
    {
        if (Disabled || _localExpanded.Peek() == next) return;
        _localExpanded.Value = next;
        OnExpandedChange?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedExpanded = Expanded;
        _localExpanded.Value = Expanded;
        _localExpanded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Expanded;
            if (next != _lastSyncedExpanded)
            {
                _lastSyncedExpanded = next;
                _localExpanded.Value = next;
            }
        }, scheduler));

        ApplyRootSemantics(
            ctx.Arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Expandable Card",
            isEnabled: !Disabled);
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
