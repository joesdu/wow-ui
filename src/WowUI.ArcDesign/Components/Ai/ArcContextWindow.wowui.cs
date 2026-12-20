using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Segmented context-window budget meter (<c>ArcContextWindow.wowui</c> + <c>ArcContextWindow.wowui.cs</c>)
/// visualizing System, History, Tools, and Response token allocations via a GPU <see cref="VectorPathTable"/> bar.
/// </summary>
public partial class ArcContextWindow
{
    internal readonly record struct ContextSegmentLegend(
        string Key,
        string Label,
        string CountText,
        ColorRgba SwatchColor);

    private readonly record struct BarSegmentGeometry(
        string Key,
        string Label,
        int Tokens,
        float StartX,
        float EndX,
        ColorRgba Color,
        bool IsFree);

    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltipHost = new();
    private readonly List<BarSegmentGeometry> _barSegments = new(5);
    private NodeId _rootNode = NodeId.None;
    private NodeId _barCanvasNode = NodeId.None;
    private int _hoveredSegmentIndex = -1;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector bar canvas node.</summary>
    public NodeId BarCanvasNode => _barCanvasNode;

    /// <summary>Currently active floating hover tooltip payload, or <see langword="null"/> when not hovering the bar.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltipHost.Current;

    /// <summary>Total tokens allocated across System, History, Tools, and Response buckets.</summary>
    public int UsedTokens =>
        Math.Max(0, SystemTokens)
        + Math.Max(0, HistoryTokens)
        + Math.Max(0, ToolTokens)
        + Math.Max(0, ResponseTokens);

    /// <summary>Normalized utilization ratio in <c>[0, 1]</c>.</summary>
    public double UtilizationRatio => MaxTokens > 0
        ? Math.Clamp((double)UsedTokens / MaxTokens, 0.0, 1.0)
        : 0.0;

    /// <summary>Remaining free context budget in tokens.</summary>
    public int RemainingTokens => Math.Max(0, Math.Max(0, MaxTokens) - UsedTokens);

    private bool IsWarning => UtilizationRatio >= 0.75 && UtilizationRatio < 0.90;

    private bool IsDanger => UtilizationRatio >= 0.90;

    private float ResolvedBarWidth => float.IsFinite(BarWidthPx) && BarWidthPx >= 80f ? BarWidthPx : 320f;

    private float ResolvedBarHeight => Compact ? 8f : 12f;

    private string PercentLabel =>
        string.Create(CultureInfo.InvariantCulture, $"{UtilizationRatio * 100.0:0.#}%");

    private string BudgetSummary =>
        $"{ArcAiHelper.FormatTokenCount(UsedTokens)} / {ArcAiHelper.FormatTokenCount(MaxTokens)} tokens";

    private string RemainingLabel => ArcAiHelper.FormatTokenCount(RemainingTokens);

    internal ContextSegmentLegend[] BreakdownSegments
    {
        get
        {
            _ = _themeRevision.Value;
            var token = ResolveCurrentAiToken();
            return
            [
                new ContextSegmentLegend("sys", "System", ArcAiHelper.FormatTokenCount(SystemTokens), token.SegmentSystem),
                new ContextSegmentLegend("hist", "History", ArcAiHelper.FormatTokenCount(HistoryTokens), token.SegmentHistory),
                new ContextSegmentLegend("tool", "Tools", ArcAiHelper.FormatTokenCount(ToolTokens), token.SegmentTools),
                new ContextSegmentLegend("resp", "Response", ArcAiHelper.FormatTokenCount(ResponseTokens), token.SegmentResponse)
            ];
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _themeRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        _rootNode = rootNode;
        var pathNode = _barCanvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = MaxTokens;
            _ = SystemTokens;
            _ = HistoryTokens;
            _ = ToolTokens;
            _ = ResponseTokens;
            _ = Compact;
            _ = BarWidthPx;
            _ = _themeRevision.Value;
            SyncVectorBar(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            BumpThemeRevision(nextTheme.ThemeHash);
            SyncVectorBar(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            _tooltipHost.Dispose();
            _hoveredSegmentIndex = -1;
            _barSegments.Clear();
            if (!pathNode.IsNone && arena.IsAlive(pathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
            }
            _barCanvasNode = NodeId.None;
            _rootNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        BumpThemeRevision(theme.ThemeHash);
        SyncVectorBar(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Context window",
            value: $"{PercentLabel} ({BudgetSummary})");
    }

    private void BumpThemeRevision(uint themeHash)
    {
        if (_lastThemeHash != themeHash)
        {
            _lastThemeHash = themeHash;
            _themeRevision.Value = _themeRevision.Peek() + 1;
        }
    }

    private ArcAiToken ResolveCurrentAiToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcAiToken.FromTheme(in theme, cfg, out _);
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = ResolveActiveConfigProvider();
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private void HandleBarPointerMove(RoutedEvent evt)
    {
        var arena = MountedArena;
        if (arena is null || _rootNode.IsNone || !arena.IsAlive(_rootNode)) return;
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(
                arena,
                _barCanvasNode,
                ResolvedBarWidth,
                ResolvedBarHeight,
                evt,
                out var lx,
                out _))
        {
            return;
        }

        if (_barSegments.Count == 0)
        {
            SyncVectorBar(arena);
        }

        var hitIdx = -1;
        for (var i = 0; i < _barSegments.Count; i++)
        {
            var seg = _barSegments[i];
            if (lx >= seg.StartX - 1.5f && lx <= seg.EndX + 1.5f)
            {
                hitIdx = i;
                break;
            }
        }
        if (hitIdx < 0 && _barSegments.Count > 0)
        {
            var bestDist = float.PositiveInfinity;
            for (var i = 0; i < _barSegments.Count; i++)
            {
                var seg = _barSegments[i];
                var center = (seg.StartX + seg.EndX) * 0.5f;
                var d = MathF.Abs(lx - center);
                if (d < bestDist)
                {
                    bestDist = d;
                    hitIdx = i;
                }
            }
        }

        if (hitIdx < 0)
        {
            ClearHover(arena);
            return;
        }

        if (_hoveredSegmentIndex != hitIdx)
        {
            _hoveredSegmentIndex = hitIdx;
            SyncVectorBar(arena);
        }

        var hit = _barSegments[hitIdx];
        var denom = Math.Max(1, Math.Max(MaxTokens, UsedTokens));
        var budgetPct = (double)hit.Tokens / denom * 100.0;
        var subtitle = !string.IsNullOrEmpty(Title) ? Title : "Context Window";
        var items = new List<ArcChartTooltipItem>(3)
        {
            new("Tokens", ArcAiHelper.FormatTokenCount(hit.Tokens), hit.Color),
            new("Share of window", string.Create(CultureInfo.InvariantCulture, $"{budgetPct:0.#}%"), default)
        };
        if (!hit.IsFree && UsedTokens > 0)
        {
            var usedPct = (double)hit.Tokens / UsedTokens * 100.0;
            items.Add(new("Share of used", string.Create(CultureInfo.InvariantCulture, $"{usedPct:0.#}%"), default));
        }

        var chartToken = ResolveCurrentChartToken();
        var info = new ArcChartTooltipInfo(hit.Label, subtitle, items, evt.PointerX, evt.PointerY);
        _tooltipHost.Show(arena, _rootNode, in chartToken, info);
    }

    private void HandleBarPointerLeave(RoutedEvent _)
    {
        var arena = MountedArena;
        if (arena is not null)
        {
            ClearHover(arena);
        }
        else
        {
            _hoveredSegmentIndex = -1;
            _tooltipHost.Hide();
        }
    }

    private void ClearHover(NodeArena arena)
    {
        var changed = _hoveredSegmentIndex != -1;
        _hoveredSegmentIndex = -1;
        _tooltipHost.Hide();
        if (changed)
        {
            SyncVectorBar(arena);
        }
    }

    private void SyncVectorBar(NodeArena arena)
    {
        if (_barCanvasNode.IsNone || !arena.IsAlive(_barCanvasNode)) return;

        var w = ResolvedBarWidth;
        var h = ResolvedBarHeight;
        var token = ResolveCurrentAiToken();
        var outerR = MathF.Min(token.RadiusControl, h * 0.5f);

        _barSegments.Clear();
        var layers = new List<VectorPathLayer>(6);
        var trackBuilder = new VectorPathBuilder(12);
        ArcAiHelper.AppendRoundedRect(trackBuilder, 0f, 0f, w, h, outerR);
        layers.Add(ArcAiHelper.CreateFillLayer(trackBuilder.Build(), w, h, token.SegmentTrack, opacity: 0.55f));

        var denominator = Math.Max(Math.Max(1, MaxTokens), UsedTokens);
        var counts = new[]
        {
            (Key: "sys", Label: "System", Count: Math.Max(0, SystemTokens), Color: token.SegmentSystem),
            (Key: "hist", Label: "History", Count: Math.Max(0, HistoryTokens), Color: token.SegmentHistory),
            (Key: "tool", Label: "Tools", Count: Math.Max(0, ToolTokens), Color: token.SegmentTools),
            (Key: "resp", Label: "Response", Count: Math.Max(0, ResponseTokens), Color: token.SegmentResponse)
        };

        var active = new List<(string Key, string Label, int Count, ColorRgba Color)>(4);
        for (var i = 0; i < counts.Length; i++)
        {
            if (counts[i].Count > 0) active.Add(counts[i]);
        }

        var cursorX = 0f;
        if (active.Count > 0)
        {
            const float gap = 2f;
            var maxFillW = MathF.Min(w, (float)((double)UsedTokens / denominator) * w);
            var totalGaps = (active.Count - 1) * gap;
            var usableW = MathF.Max(2f, maxFillW - totalGaps);
            var sumCounts = Math.Max(1, UsedTokens);

            for (var i = 0; i < active.Count; i++)
            {
                var segW = MathF.Max(2f, (float)((double)active[i].Count / sumCounts) * usableW);
                if (cursorX + segW > w)
                {
                    segW = MathF.Max(1f, w - cursorX);
                }
                var segIdx = _barSegments.Count;
                _barSegments.Add(new BarSegmentGeometry(
                    active[i].Key,
                    active[i].Label,
                    active[i].Count,
                    cursorX,
                    cursorX + segW,
                    active[i].Color,
                    IsFree: false));

                var leftR = i == 0 ? outerR : 1.5f;
                var rightR = i == active.Count - 1 ? outerR : 1.5f;
                var segBuilder = new VectorPathBuilder(14);
                ArcAiHelper.AppendSelectiveRoundedRect(segBuilder, cursorX, 0f, segW, h, leftR, rightR);
                var segOpacity = _hoveredSegmentIndex < 0 || _hoveredSegmentIndex == segIdx ? 1f : 0.45f;
                layers.Add(ArcAiHelper.CreateFillLayer(segBuilder.Build(), w, h, active[i].Color, opacity: segOpacity));
                cursorX += segW + gap;
                if (cursorX >= w) break;
            }
        }

        if (RemainingTokens > 0 && cursorX < w - 1f)
        {
            var freeIdx = _barSegments.Count;
            _barSegments.Add(new BarSegmentGeometry(
                "free",
                "Free Budget",
                RemainingTokens,
                cursorX,
                w,
                token.SegmentTrack,
                IsFree: true));
            if (_hoveredSegmentIndex == freeIdx)
            {
                var freeBuilder = new VectorPathBuilder(12);
                ArcAiHelper.AppendSelectiveRoundedRect(freeBuilder, cursorX, 0f, MathF.Max(1f, w - cursorX), h, 1.5f, outerR);
                layers.Add(ArcAiHelper.CreateFillLayer(freeBuilder.Build(), w, h, token.SegmentTrack, opacity: 0.9f));
            }
        }

        VectorPathTable.For(arena).Set(arena, _barCanvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
