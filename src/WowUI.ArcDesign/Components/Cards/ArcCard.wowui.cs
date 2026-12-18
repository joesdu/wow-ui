using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Visual surface variant for <see cref="ArcCard"/>.</summary>
public enum ArcCardVariant : byte
{
    Default = 0,
    Elevated = 1,
    Muted = 2,
    Outline = 3
}

/// <summary>
/// Versatile Arc Design surface card (<c>ArcCard.wowui</c> + <c>ArcCard.wowui.cs</c>) supporting
/// header/extra/default/footer slots, four surface variants, hover elevation, compact density,
/// and clickable keyboard-accessible activation.
/// </summary>
public partial class ArcCard
{
    private bool HasHeader =>
        !string.IsNullOrEmpty(Title)
        || !string.IsNullOrEmpty(Subtitle)
        || HasSlot("header")
        || HasSlot("extra");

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
            _ = Subtitle;
            _ = Clickable;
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
            role: Clickable ? SemanticsRole.Button : SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Card",
            helpText: Subtitle,
            isEnabled: true,
            isFocusable: Clickable);
    }

    private void HandleClick()
    {
        if (!Clickable && OnClick is null) return;
        OnClick?.Invoke();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (!Clickable) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            OnClick?.Invoke();
        }
    }
}
