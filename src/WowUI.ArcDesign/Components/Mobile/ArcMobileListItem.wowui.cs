using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// 44px touch-friendly mobile list cell (<c>ArcMobileListItem.wowui</c> + <c>ArcMobileListItem.wowui.cs</c>)
/// supporting leading Lucide icon, title and subtitle, trailing value text, custom <c>trailing</c> slot,
/// optional navigation chevron, disabled state, and keyboard/pointer activation.
/// </summary>
public partial class ArcMobileListItem : IArcFormDisabledTarget
{
    private readonly ArcScopedState<bool> _showDivider = new(true);

    /// <summary>Whether to render a bottom hairline divider beneath this row (default <see langword="true"/>).</summary>
    public bool ShowDivider
    {
        get => _showDivider.Value;
        set => _showDivider.Value = value;
    }

    private bool IsInteractive => !Disabled && (OnClick is not null || ShowChevron);

    /// <summary>Programmatically activates this list item when enabled.</summary>
    public void Activate()
    {
        if (Disabled) return;
        OnClick?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _showDivider.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Subtitle;
            _ = TrailingText;
            _ = Disabled;
            _ = ShowChevron;
            _ = OnClick;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.ListItem,
            name: !string.IsNullOrEmpty(Title) ? Title : "List item",
            value: TrailingText,
            helpText: Subtitle,
            isEnabled: !Disabled,
            isFocusable: IsInteractive);
    }

    private void HandleClick() => Activate();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            Activate();
        }
    }
}
