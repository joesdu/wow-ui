using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Circular GPU vector progress ring (<c>ArcProgressRing.wowui</c> + <c>ArcProgressRing.wowui.cs</c>)
/// drawn using <see cref="VectorPath.CreateCircleArc"/> into <see cref="VectorPathTable"/> with crisp
/// rounded stroke caps, semantic status colors, and centered progress readout.
/// </summary>
public partial class ArcProgressRing
{
    private NodeId _ringPathNode = NodeId.None;

    /// <summary>Mounted GPU vector path node rendering the track and active arc.</summary>
    public NodeId RingPathNode => _ringPathNode;

    /// <summary>Normalized completion ratio in <c>[0, 1]</c>.</summary>
    public float NormalizedRatio => Max > 0f && float.IsFinite(Value) && float.IsFinite(Max)
        ? Math.Clamp(Value / Max, 0f, 1f)
        : 0f;

    /// <summary>Completion percentage in <c>[0, 100]</c>.</summary>
    public float Percent => NormalizedRatio * 100f;

    /// <summary>Clamped ring diameter in logical pixels.</summary>
    public float SafeSizePx => float.IsFinite(SizePx) && SizePx > 16f ? SizePx : 72f;

    private float ValueFontSizePx => Math.Clamp(MathF.Round(SafeSizePx * 0.22f), 11f, 22f);

    private string DisplayCenterText =>
        string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(Percent):0}%");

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
            _ = Value;
            _ = Max;
            _ = SizePx;
            _ = StrokeWidth;
            _ = Status;
            _ = Label;
            SyncRingVectorPath(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncRingVectorPath(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_ringPathNode.IsNone && arena.IsAlive(_ringPathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _ringPathNode);
            }
            _ringPathNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcProgressToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncRingVectorPath(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Label) ? Label : "Progress ring",
            value: DisplayCenterText);
    }

    private void SyncRingVectorPath(NodeArena arena)
    {
        if (_ringPathNode.IsNone || !arena.IsAlive(_ringPathNode)) return;

        var size = SafeSizePx;
        var rawStroke = float.IsFinite(StrokeWidth) && StrokeWidth > 0f ? StrokeWidth : 6f;
        var vbStroke = Math.Clamp(rawStroke * (100f / size), 2f, 24f);
        var radius = MathF.Max(4f, 50f - vbStroke * 0.5f);

        var arcToken = CurrentArcToken;
        var progressToken = ArcProgressToken.FromGlobal(in arcToken);
        var activeColor = Status switch
        {
            ArcStatus.Info => progressToken.InfoBg,
            ArcStatus.Success => progressToken.SuccessBg,
            ArcStatus.Warning => progressToken.WarningBg,
            ArcStatus.Danger => progressToken.DangerBg,
            _ => progressToken.FillBg
        };

        var trackPath = VectorPath.CreateCircleArc(50f, 50f, radius, -90f, 360f);
        var trackLayer = VectorPathLayer.Stroked(
            trackPath,
            viewBoxSize: 100f,
            strokeRgba: progressToken.TrackBg.Packed,
            strokeWidth: vbStroke,
            strokeCap: VectorStrokeCap.Round);

        var sweep = 360f * NormalizedRatio;
        if (sweep >= 0.01f)
        {
            var valuePath = VectorPath.CreateCircleArc(50f, 50f, radius, -90f, sweep);
            var valueLayer = VectorPathLayer.Stroked(
                valuePath,
                viewBoxSize: 100f,
                strokeRgba: activeColor.Packed,
                strokeWidth: vbStroke,
                strokeCap: VectorStrokeCap.Round);
            VectorPathTable.For(arena).Set(arena, _ringPathNode, new NodeVectorPathSpec(trackLayer, valueLayer));
        }
        else
        {
            VectorPathTable.For(arena).SetLayer(arena, _ringPathNode, in trackLayer);
        }
    }
}
