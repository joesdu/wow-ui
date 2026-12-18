using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Single dockable IDE tool or document pane (<c>ArcDockPane.wowui</c> + <c>ArcDockPane.wowui.cs</c>)
/// featuring a compact title bar, unsaved indicator, subtitle, pin toggle, close button, and body slot.
/// </summary>
public partial class ArcDockPane
{
    /// <summary>Toggles <see cref="Pinned"/> when <see cref="CanPin"/> is true and notifies <see cref="OnPinToggle"/>.</summary>
    public void TogglePin()
    {
        if (!CanPin) return;
        var next = !Pinned;
        Pinned = next;
        OnPinToggle?.Invoke(PaneId, next);
    }

    /// <summary>Closes this pane when <see cref="CanClose"/> is true and notifies <see cref="OnClose"/>.</summary>
    public void Close()
    {
        if (!CanClose) return;
        OnClose?.Invoke(PaneId);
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
            _ = PaneId;
            _ = Title;
            _ = Subtitle;
            _ = Pinned;
            _ = Modified;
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
        var token = ArcDockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var name = string.IsNullOrEmpty(Title) ? PaneId : Title;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: name,
            value: Pinned ? "pinned" : "unpinned",
            helpText: Subtitle);
    }
}
