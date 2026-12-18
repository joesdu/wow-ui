using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Compact floating workflow toolbar (<c>ArcWorkflowZoomControls.wowui</c> + <c>ArcWorkflowZoomControls.wowui.cs</c>)
/// providing Zoom Out / Zoom Percentage / Zoom In, Fit View, Auto-Arrange, Undo, and Redo triggers.
/// </summary>
public partial class ArcWorkflowZoomControls
{
    /// <summary>Formatted zoom percentage readout (e.g. <c>"100%"</c>).</summary>
    public string ZoomPercentLabel
    {
        get
        {
            var clamped = ArcWorkflowVectorHelper.SanitizeZoom(Zoom);
            return string.Format(CultureInfo.InvariantCulture, "{0:0}%", MathF.Round(clamped * 100f));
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
            _ = Zoom;
            _ = CanUndo;
            _ = CanRedo;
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
        var token = ArcWorkflowToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Workflow zoom controls", value: ZoomPercentLabel);
    }

    private void HandleZoomIn() => OnZoomIn?.Invoke();
    private void HandleZoomOut() => OnZoomOut?.Invoke();
    private void HandleFitView() => OnFitView?.Invoke();
    private void HandleAutoArrange() => OnAutoArrange?.Invoke();

    private void HandleUndo()
    {
        if (CanUndo) OnUndo?.Invoke();
    }

    private void HandleRedo()
    {
        if (CanRedo) OnRedo?.Invoke();
    }
}
