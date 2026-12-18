using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Empty placeholder card (<c>ArcEmptyState.wowui</c> + <c>ArcEmptyState.wowui.cs</c>)
/// showing an icon badge, localized fallback title, description, optional primary action button,
/// and custom slot content.
/// </summary>
public partial class ArcEmptyState
{
    /// <summary>Resolved title text falling back to the active <see cref="ArcLocale.EmptyText"/>.</summary>
    public string EffectiveTitle => !string.IsNullOrWhiteSpace(Title) ? Title : AmbientLocale.EmptyText;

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
            _ = Title;
            _ = Description;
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
        var token = ArcCardToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: EffectiveTitle,
            helpText: Description);
    }

    private void HandleAction() => OnAction?.Invoke();

    private void HandleActionKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            OnAction?.Invoke();
        }
    }
}
