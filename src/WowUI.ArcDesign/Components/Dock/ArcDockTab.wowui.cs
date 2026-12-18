using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Individual IDE dock tab strip item (<c>ArcDockTab.wowui</c> + <c>ArcDockTab.wowui.cs</c>)
/// displaying an optional vector icon, pane title, unsaved modified dot, active accent indicator, and close trigger.
/// </summary>
public partial class ArcDockTab
{
    /// <summary>Programmatically selects this tab and invokes <see cref="OnSelect"/>.</summary>
    public void Select() => OnSelect?.Invoke(PaneId);

    /// <summary>Programmatically requests closing this tab when <see cref="CanClose"/> is enabled.</summary>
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
            _ = Title;
            _ = PaneId;
            _ = Active;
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
            role: SemanticsRole.TabItem,
            name: name,
            value: Modified ? "modified" : null,
            isEnabled: true,
            isFocusable: true,
            isChecked: Active);
    }

    private void HandleSelect() => Select();

    private void HandleCloseClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Close();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            Select();
            evt.PreventDefault();
            evt.StopPropagation();
        }
        else if (CanClose && (key == VirtualKey.Delete || (key == VirtualKey.W && (evt.Modifiers & KeyModifiers.Control) != 0)))
        {
            Close();
            evt.PreventDefault();
            evt.StopPropagation();
        }
    }
}
