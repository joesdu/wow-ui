using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Typed zero-reflection drag payload identifying a dock tab being dragged within or across dock groups.</summary>
public sealed record ArcDockDragPayload(string SourceGroupId, string PaneId);

/// <summary>
/// Individual IDE dock tab strip item (<c>ArcDockTab.wowui</c> + <c>ArcDockTab.wowui.cs</c>)
/// displaying an optional vector icon, pane title, unsaved modified dot, active accent indicator, drag-to-reorder handle, and close trigger.
/// </summary>
public partial class ArcDockTab
{
    /// <summary>MIME format key used when dragging <see cref="ArcDockTab"/> items.</summary>
    public const string DragFormat = "application/x-wowui-dock-pane";

    private readonly ArcScopedState<bool> _isDragOver = new(false);

    /// <summary>Owning dock group identifier propagated by <see cref="ArcDockGroupView"/> for cross-group tab drags.</summary>
    public string GroupId { get; set; } = string.Empty;

    /// <summary>True while another dock tab is hovering over this tab as a drop target.</summary>
    public bool IsDragOver => _isDragOver.Value;

    /// <summary>Optional callback invoked when another dock pane tab is dropped onto this tab (payload, targetPaneId, insertAfter).</summary>
    public Action<ArcDockDragPayload, string, bool>? OnPaneDropped { get; set; }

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
        _isDragOver.Attach(ref disposables);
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

    private void HandleDragStart(RoutedEvent evt)
    {
        if (evt.DataTransfer is not { } dt || string.IsNullOrEmpty(PaneId)) return;
        dt.AllowedEffects = DragDropEffect.Move;
        dt.SetData(DragFormat, PaneId);
        dt.LocalPayload = new ArcDockDragPayload(GroupId, PaneId);
        dt.DragPreviewText = string.IsNullOrEmpty(Title) ? PaneId : Title;
        evt.StopPropagation();
    }

    private void HandleDragOver(RoutedEvent evt)
    {
        if (evt.DataTransfer?.LocalPayload is not ArcDockDragPayload payload
            || string.Equals(payload.PaneId, PaneId, StringComparison.Ordinal))
        {
            return;
        }
        _isDragOver.Value = true;
        evt.DataTransfer.DropEffect = DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleDragLeave(RoutedEvent _) => _isDragOver.Value = false;

    private void HandleDragEnd(RoutedEvent _) => _isDragOver.Value = false;

    private void HandleDrop(RoutedEvent evt)
    {
        _isDragOver.Value = false;
        if (evt.DataTransfer?.LocalPayload is not ArcDockDragPayload payload
            || string.Equals(payload.PaneId, PaneId, StringComparison.Ordinal))
        {
            return;
        }

        var insertAfter = false;
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var box = OverlayPositioner.ComputeNodeViewportRect(arena, RootNode);
            if (box.Width > 1f)
            {
                insertAfter = evt.PointerX >= box.X + box.Width * 0.5f;
            }
        }

        OnPaneDropped?.Invoke(payload, PaneId, insertAfter);
        evt.DataTransfer.DropEffect = DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }
}
