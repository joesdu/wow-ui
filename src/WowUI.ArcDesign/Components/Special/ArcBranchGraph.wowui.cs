using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Git-style commit/branch DAG visualization (<c>ArcBranchGraph.wowui</c> + <c>ArcBranchGraph.wowui.cs</c>)
/// rendering color-coded branch lanes, smooth cubic Bezier merge/fork curves, and interactive commit nodes
/// via GPU <see cref="VectorPath"/> alongside a selectable commit log.
/// </summary>
public partial class ArcBranchGraph
{
    private const float LaneSpacingPx = 22f;
    private const float RailPadX = 16f;

    internal readonly record struct CommitRowView(
        int Index,
        string ShortSha,
        bool Selected,
        ColorRgba LaneColor,
        ColorRgba BranchBg,
        ArcBranchCommit Commit);

    private readonly ArcScopedState<int> _themeRev = new(0);
    private NodeId _graphNode = NodeId.None;

    /// <summary>Mounted GPU DAG vector canvas node.</summary>
    public NodeId GraphCanvasNode => _graphNode;

    private float SafeWidthPx => ArcSpecialVectorHelper.SanitizeDimension(WidthPx, 460f, 220f);
    private float SafeHeightPx => ArcSpecialVectorHelper.SanitizeDimension(HeightPx, 220f, 96f);

    private float GraphRailWidth
    {
        get
        {
            var maxLane = ComputeMaxLane();
            var computed = RailPadX * 2f + maxLane * LaneSpacingPx + 12f;
            return Math.Clamp(computed, 56f, SafeWidthPx * 0.42f);
        }
    }

    internal CommitRowView[] CommitRows
    {
        get
        {
            _ = _themeRev.Value;
            var commits = Commits;
            if (commits is null || commits.Count == 0) return Array.Empty<CommitRowView>();

            var token = ResolveCurrentSpecialToken();
            var sel = SelectedSha;
            var rows = new CommitRowView[commits.Count];
            for (var i = 0; i < commits.Count; i++)
            {
                var c = commits[i];
                var sha = c.Sha ?? string.Empty;
                var shortSha = sha.Length > 7 ? sha[..7] : sha;
                var laneColor = c.Color ?? token.ResolveSeriesColor(Math.Max(0, c.Lane));
                var branchBg = ArcOklch.WithAlpha(laneColor, token.IsDark ? 0.22 : 0.14);
                rows[i] = new CommitRowView(
                    i,
                    shortSha,
                    string.Equals(sha, sel, StringComparison.Ordinal),
                    laneColor,
                    branchBg,
                    c);
            }
            return rows;
        }
    }

    /// <summary>Selects the commit matching <paramref name="sha"/> and invokes <see cref="OnSelectCommit"/>.</summary>
    public bool SelectCommit(string sha)
    {
        var commits = Commits;
        if (commits is null || string.IsNullOrEmpty(sha)) return false;

        for (var i = 0; i < commits.Count; i++)
        {
            if (string.Equals(commits[i].Sha, sha, StringComparison.Ordinal))
            {
                SelectedSha = sha;
                OnSelectCommit?.Invoke(sha);
                return true;
            }
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _themeRev.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var graph = _graphNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Commits;
            _ = WidthPx;
            _ = HeightPx;
            _ = SelectedSha;
            SyncGraphVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncGraphVector(arena);
            if (IsMountedAlive)
            {
                _themeRev.Value = _themeRev.Peek() + 1;
            }
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!graph.IsNone && arena.IsAlive(graph))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, graph);
            }
            _graphNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncGraphVector(arena);
        if (IsMountedAlive)
        {
            _themeRev.Value = _themeRev.Peek() + 1;
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Branch Graph",
            value: SelectedSha,
            isEnabled: true);
    }

    private ArcSpecialToken ResolveCurrentSpecialToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcSpecialToken.FromTheme(in theme, cfg, out _);
    }

    private int ComputeMaxLane()
    {
        var commits = Commits;
        if (commits is null || commits.Count == 0) return 0;
        var max = 0;
        for (var i = 0; i < commits.Count; i++)
        {
            if (commits[i].Lane > max) max = commits[i].Lane;
        }
        return Math.Min(max, 6);
    }

    private static (float X, float Y) ComputeNodePosition(int index, int count, int lane, float railW, float railH)
    {
        var x = Math.Clamp(RailPadX + Math.Max(0, lane) * LaneSpacingPx, 10f, MathF.Max(12f, railW - 10f));
        var padY = 18f;
        var spanY = MathF.Max(1f, railH - padY * 2f);
        var y = count <= 1 ? railH * 0.5f : padY + (spanY * index) / (count - 1);
        return (x, y);
    }

    private void HandleCanvasPointerDown(RoutedEvent evt)
    {
        var commits = Commits;
        if (commits is null || commits.Count == 0 || MountedArena is not { } arena || _graphNode.IsNone || !arena.IsAlive(_graphNode))
        {
            return;
        }

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _graphNode);
        var railW = box.Width > 1f ? box.Width : GraphRailWidth;
        var railH = box.Height > 1f ? box.Height : SafeHeightPx;
        var localX = evt.PointerX - box.X;
        var localY = evt.PointerY - box.Y;

        var bestIdx = -1;
        var bestDistSq = 400f; // 20px hit radius
        for (var i = 0; i < commits.Count; i++)
        {
            var (nx, ny) = ComputeNodePosition(i, commits.Count, commits[i].Lane, railW, railH);
            var dx = localX - nx;
            var dy = localY - ny;
            var dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestIdx = i;
            }
        }

        if (bestIdx >= 0)
        {
            _ = SelectCommit(commits[bestIdx].Sha);
        }
    }

    private void SyncGraphVector(NodeArena arena)
    {
        if (_graphNode.IsNone || !arena.IsAlive(_graphNode)) return;

        var commits = Commits;
        if (commits is null || commits.Count == 0)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _graphNode);
            return;
        }

        var token = ResolveCurrentSpecialToken();
        var railW = GraphRailWidth;
        var railH = SafeHeightPx;
        var count = commits.Count;

        var indexBySha = new Dictionary<string, int>(count, StringComparer.Ordinal);
        var positions = new (float X, float Y)[count];
        for (var i = 0; i < count; i++)
        {
            var sha = commits[i].Sha ?? string.Empty;
            if (!string.IsNullOrEmpty(sha))
            {
                indexBySha[sha] = i;
            }
            positions[i] = ComputeNodePosition(i, count, commits[i].Lane, railW, railH);
        }

        var layers = new List<VectorPathLayer>(count * 3);

        // Draw parent-child edges first
        for (var i = 0; i < count; i++)
        {
            var c = commits[i];
            var (x1, y1) = positions[i];
            var laneColor = c.Color ?? token.ResolveSeriesColor(Math.Max(0, c.Lane));

            var parents = c.ParentShas;
            if (parents is { Count: > 0 })
            {
                for (var p = 0; p < parents.Count; p++)
                {
                    if (!indexBySha.TryGetValue(parents[p], out var parentIdx)) continue;
                    var (x2, y2) = positions[parentIdx];
                    var edge = new VectorPathBuilder(4);
                    var midY = (y1 + y2) * 0.5f;
                    edge.MoveTo(x1, y1).CubicTo(x1, midY, x2, midY, x2, y2);
                    layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(edge.Build(), railW, railH, laneColor, 2.2f, opacity: 0.85f));
                }
            }
            else if (i + 1 < count && commits[i + 1].Lane == c.Lane)
            {
                var (x2, y2) = positions[i + 1];
                var edge = new VectorPathBuilder(2);
                edge.MoveTo(x1, y1).LineTo(x2, y2);
                layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(edge.Build(), railW, railH, laneColor, 2.2f, opacity: 0.75f));
            }
        }

        // Draw commit nodes on top
        var sel = SelectedSha;
        for (var i = 0; i < count; i++)
        {
            var c = commits[i];
            var (nx, ny) = positions[i];
            var laneColor = c.Color ?? token.ResolveSeriesColor(Math.Max(0, c.Lane));
            var isSelected = string.Equals(c.Sha, sel, StringComparison.Ordinal);

            if (isSelected)
            {
                var halo = new VectorPathBuilder(8);
                ArcSpecialVectorHelper.AppendCircle(halo, nx, ny, 9f);
                layers.Add(ArcSpecialVectorHelper.CreateFillLayer(halo.Build(), railW, railH, ArcOklch.WithAlpha(laneColor, 0.24)));
            }

            var node = new VectorPathBuilder(8);
            ArcSpecialVectorHelper.AppendCircle(node, nx, ny, isSelected ? 5.2f : 4.2f);
            layers.Add(ArcSpecialVectorHelper.CreateFillLayer(
                node.Build(),
                railW,
                railH,
                isSelected ? laneColor : token.Surface,
                strokeColor: laneColor,
                strokeWidth: 2.2f));
        }

        VectorPathTable.For(arena).Set(arena, _graphNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
