using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Visual form of <see cref="AntProgress"/>.</summary>
public enum AntProgressType : byte
{
    Line = 0,
    Circle = 1,
    Dashboard = 2
}

/// <summary>Semantic status of <see cref="AntProgress"/>.</summary>
public enum AntProgressStatus : byte
{
    Normal = 0,
    Active = 1,
    Exception = 2,
    Success = 3
}

/// <summary>
/// Ant Design v5 Progress (<c>AntProgress.wowui</c> + <c>AntProgress.wowui.cs</c>) supporting
/// Line, segmented Steps, and native GPU vector Circle/Dashboard arcs via <see cref="VectorPath.CreateCircleArc"/>.
/// </summary>
public partial class AntProgress
{
    internal readonly record struct ProgressStep(int Index, bool Filled);

    private NodeId _innerTrackNode = NodeId.None;
    private NodeId _fillBarNode = NodeId.None;

    /// <summary>Clamped progress percentage in <c>[0, 100]</c>.</summary>
    public float ClampedPercent => Math.Clamp(Percent, 0f, 100f);

    /// <summary>Effective status (automatically promotes <see cref="AntProgressStatus.Normal"/> to <see cref="AntProgressStatus.Success"/> at 100%).</summary>
    public AntProgressStatus EffectiveStatus => Status == AntProgressStatus.Normal && ClampedPercent >= 100f
        ? AntProgressStatus.Success
        : Status;

    /// <summary>Mounted native vector arc node for Circle/Dashboard modes.</summary>
    public NodeId ArcPathNode { get; private set; } = NodeId.None;

    private float EffectiveLineStrokeWidth => StrokeWidth ?? 8f;
    private float CircleFontSize => Math.Clamp(Size * 0.22f, 11f, 20f);

    private ColorRgba ResolvedStrokeColor
    {
        get
        {
            _ = ThemeRevision;
            if (StrokeColor.HasValue) return StrokeColor.Value;
            var alias = CurrentTheme.Alias;
            return EffectiveStatus switch
            {
                AntProgressStatus.Success => alias.ColorSuccess,
                AntProgressStatus.Exception => alias.ColorError,
                _ => alias.ColorInfo
            };
        }
    }

    private ColorRgba ResolvedTrailColor
    {
        get
        {
            _ = ThemeRevision;
            return TrailColor ?? CurrentTheme.Alias.ColorFillSecondary;
        }
    }

    private string FormattedInfo => Format is not null
        ? Format(ClampedPercent)
        : $"{MathF.Round(ClampedPercent).ToString(CultureInfo.InvariantCulture)}%";

    internal IReadOnlyList<ProgressStep> StepSegments
    {
        get
        {
            var count = Math.Max(0, Steps);
            if (count == 0) return [];
            var filledCount = (int)MathF.Round(count * (ClampedPercent / 100f));
            var arr = new ProgressStep[count];
            for (var i = 0; i < count; i++)
            {
                arr[i] = new ProgressStep(i, i < filledCount);
            }
            return arr;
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

        disposables.Add(new ActionDisposable(() =>
        {
            if (!ArcPathNode.IsNone)
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, ArcPathNode);
            }
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Type;
            _ = Percent;
            _ = Status;
            _ = StrokeWidth;
            _ = StrokeColor;
            _ = TrailColor;
            _ = GapDegree;
            SyncArcVectorPath(arena);
            SyncExplicitBarColors(arena);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Progress",
                value: string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0}%", ClampedPercent));
        }, scheduler));

        disposables.Add(AntdFullThemeRegistry.SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncArcVectorPath(arena);
            SyncExplicitBarColors(arena);
        }));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = ProgressToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        SyncArcVectorPath(arena);
        SyncExplicitBarColors(arena);
    }

    private void SyncExplicitBarColors(NodeArena arena)
    {
        if (Type != AntProgressType.Line) return;
        if (!_fillBarNode.IsNone && arena.IsAlive(_fillBarNode))
        {
            LayoutStyleTable.Edit(arena, _fillBarNode).Width = LayoutLength.Percent(ClampedPercent);
            arena.MarkDirty(_fillBarNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        MergeInlineBackground(arena, _innerTrackNode, TrailColor);
        MergeInlineBackground(arena, _fillBarNode, StrokeColor);
    }

    private static void MergeInlineBackground(NodeArena arena, NodeId node, ColorRgba? color)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;
        var existing = StyleResolver.GetInlineStyle(arena, node);
        if (!color.HasValue && (existing is null || !existing.Background.HasValue)) return;
        var next = new StyleDeclaration
        {
            Width = existing?.Width ?? Optional<float>.None,
            WidthLength = existing?.WidthLength ?? Optional<CssLength>.None,
            Height = existing?.Height ?? Optional<float>.None,
            HeightLength = existing?.HeightLength ?? Optional<CssLength>.None,
            Background = color.HasValue ? color.Value : Optional<ColorRgba>.None
        };
        StyleResolver.SetInlineStyle(arena, node, next);
    }

    private void SyncArcVectorPath(NodeArena arena)
    {
        if (Type == AntProgressType.Line || ArcPathNode.IsNone || !arena.IsAlive(ArcPathNode))
        {
            return;
        }

        var strokeW = StrokeWidth ?? 6f;
        var radius = MathF.Max(4f, 50f - (strokeW * 0.5f));
        var isDashboard = Type == AntProgressType.Dashboard;
        var gap = isDashboard ? Math.Clamp(GapDegree, 0f, 295f) : 0f;
        var maxSweep = 360f - gap;
        var startDeg = isDashboard ? 90f + (gap * 0.5f) : -90f;
        var activeSweep = maxSweep * (ClampedPercent / 100f);

        var trackPath = VectorPath.CreateCircleArc(50f, 50f, radius, startDeg, maxSweep);
        var trackLayer = VectorPathLayer.Stroked(
            trackPath,
            viewBoxSize: 100f,
            strokeRgba: ResolvedTrailColor.Packed,
            strokeWidth: strokeW,
            strokeCap: VectorStrokeCap.Round);

        if (activeSweep >= 0.01f)
        {
            var valuePath = VectorPath.CreateCircleArc(50f, 50f, radius, startDeg, activeSweep);
            var valueLayer = VectorPathLayer.Stroked(
                valuePath,
                viewBoxSize: 100f,
                strokeRgba: ResolvedStrokeColor.Packed,
                strokeWidth: strokeW,
                strokeCap: VectorStrokeCap.Round);
            VectorPathTable.For(arena).Set(arena, ArcPathNode, new NodeVectorPathSpec(trackLayer, valueLayer));
        }
        else
        {
            VectorPathTable.For(arena).SetLayer(arena, ArcPathNode, in trackLayer);
        }
    }
}
