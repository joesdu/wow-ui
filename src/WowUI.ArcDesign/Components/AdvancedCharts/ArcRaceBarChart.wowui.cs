using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Steppable and <see cref="System.TimeProvider"/>-driven animated horizontal bar chart race
/// (<c>ArcRaceBarChart.wowui</c> + <c>ArcRaceBarChart.wowui.cs</c>) rendering ranked horizontal bars
/// via <see cref="VectorPathTable"/> with consistent per-entity palette identity across frames.
/// </summary>
public partial class ArcRaceBarChart
{
    private const float PadLeft = 10f;
    private const float PadRight = 12f;
    private const float PadTop = 10f;
    private const float PadBottom = 10f;
    private const int DefaultStepIntervalMs = 650;

    private readonly ArcScopedState<int> _currentFrame = new(0);
    private readonly ArcScopedState<bool> _isPlaying = new(false);
    private readonly ArcScopedState<int> _hoveredRank = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _playTimer;
    private int _lastExternalFrameIndex;
    private bool _lastExternalPlaying;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Hovered rank index in current frame, or <c>-1</c>.</summary>
    public int HoveredRankIndex => _hoveredRank.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    /// <summary>Total number of frames currently provided in <see cref="Frames"/>.</summary>
    public int FrameCount => Frames?.Count ?? 0;

    /// <summary>Active clamped zero-based frame index.</summary>
    public int CurrentFrameIndex => ClampFrameIndex(_currentFrame.Value, Frames?.Count ?? 0);

    /// <summary>True while automatic frame playback is active.</summary>
    public bool IsPlaying => _isPlaying.Value;

    /// <summary>Label of the currently displayed race frame.</summary>
    public string CurrentFrameLabel
    {
        get
        {
            var list = Frames;
            if (list is null || list.Count == 0) return string.Empty;
            var idx = ClampFrameIndex(_currentFrame.Value, list.Count);
            return list[idx].Label ?? string.Empty;
        }
    }

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 360f, 64f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 220f, 48f);
    private int EffectiveMaxBars => Math.Max(1, MaxBars);
    private TimeProvider EffectiveTimeProvider => TimeProvider ?? global::System.TimeProvider.System;

    internal ArcRaceBarLegendItem[] RankedEntries
    {
        get
        {
            _ = _themeRevision.Value;
            var ranked = GetRankedEntriesForCurrentFrame();
            if (ranked.Length == 0) return Array.Empty<ArcRaceBarLegendItem>();

            var token = ResolveCurrentChartToken();
            var items = new ArcRaceBarLegendItem[ranked.Length];
            for (var i = 0; i < ranked.Length; i++)
            {
                var pt = ranked[i];
                items[i] = new ArcRaceBarLegendItem(
                    Rank: i + 1,
                    Key: $"rank:{i}:{pt.Label}",
                    Label: pt.Label,
                    ValueText: ArcChartVectorHelper.FormatCompact(Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value))),
                    SwatchColor: ResolveEntryColor(pt, in token));
            }
            return items;
        }
    }

    /// <summary>Advances to the next frame (clamping at the final frame).</summary>
    public void NextFrame()
    {
        var count = Frames?.Count ?? 0;
        if (count <= 0) return;
        var cur = ClampFrameIndex(_currentFrame.Peek(), count);
        var next = Math.Min(count - 1, cur + 1);
        _currentFrame.Value = next;
    }

    /// <summary>Steps back to the previous frame (clamping at frame <c>0</c>).</summary>
    public void PrevFrame()
    {
        var count = Frames?.Count ?? 0;
        if (count <= 0) return;
        var cur = ClampFrameIndex(_currentFrame.Peek(), count);
        var prev = Math.Max(0, cur - 1);
        _currentFrame.Value = prev;
    }

    /// <summary>Jumps directly to a specific frame index (clamped to valid bounds).</summary>
    public void SetFrame(int index)
    {
        var count = Frames?.Count ?? 0;
        _currentFrame.Value = ClampFrameIndex(index, count);
    }

    /// <summary>Toggles automatic playback driven by <see cref="TimeProvider"/>.</summary>
    public void TogglePlay()
    {
        var next = !_isPlaying.Peek();
        if (next && (Frames?.Count ?? 0) <= 1)
        {
            _isPlaying.Value = false;
            StopPlaybackTimer();
            return;
        }
        _isPlaying.Value = next;
        if (next)
        {
            StartPlaybackTimer();
        }
        else
        {
            StopPlaybackTimer();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastExternalFrameIndex = FrameIndex;
        _lastExternalPlaying = Playing;
        _currentFrame.Value = ClampFrameIndex(FrameIndex, Frames?.Count ?? 0);
        _isPlaying.Value = Playing && (Frames?.Count ?? 0) > 1;
        _currentFrame.Attach(ref disposables);
        _isPlaying.Attach(ref disposables);
        _hoveredRank.Attach(ref disposables);
        _themeRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;

        if (_isPlaying.Peek())
        {
            StartPlaybackTimer();
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var extFrame = FrameIndex;
            if (extFrame != _lastExternalFrameIndex)
            {
                _lastExternalFrameIndex = extFrame;
                _currentFrame.Value = ClampFrameIndex(extFrame, Frames?.Count ?? 0);
            }

            var extPlay = Playing;
            if (extPlay != _lastExternalPlaying)
            {
                _lastExternalPlaying = extPlay;
                _isPlaying.Value = extPlay;
                if (extPlay) StartPlaybackTimer();
                else StopPlaybackTimer();
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            var frameList = Frames;
            _ = WidthPx;
            _ = HeightPx;
            _ = MaxBars;
            _ = _currentFrame.Value;
            _ = _hoveredRank.Value;
            var playing = _isPlaying.Value;
            _ = _themeRevision.Value;

            if (playing && _playTimer is null && frameList is { Count: > 1 })
            {
                StartPlaybackTimer();
            }
            else if (!playing && _playTimer is not null)
            {
                StopPlaybackTimer();
            }

            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            BumpThemeRevision(nextTheme.ThemeHash);
            SyncVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            _tooltip.Dispose();
            StopPlaybackTimer();
            _mountedScheduler = null;
            if (!pathNode.IsNone && arena.IsAlive(pathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
            }
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcChartToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        BumpThemeRevision(theme.ThemeHash);
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = FrameCount;
        var name = string.IsNullOrWhiteSpace(Title) ? "Race bar chart" : Title;
        var frameText = count > 0
            ? string.Format(CultureInfo.InvariantCulture, "Frame {0}/{1} {2}", CurrentFrameIndex + 1, count, CurrentFrameLabel).Trim()
            : "No frames";
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: frameText);
    }

    private void BumpThemeRevision(uint themeHash)
    {
        if (_lastThemeHash != themeHash)
        {
            _lastThemeHash = themeHash;
            _themeRevision.Value = _themeRevision.Peek() + 1;
        }
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private void StartPlaybackTimer()
    {
        StopPlaybackTimer();
        var count = Frames?.Count ?? 0;
        if (count <= 1) return;

        var period = TimeSpan.FromMilliseconds(DefaultStepIntervalMs);
        _playTimer = EffectiveTimeProvider.CreateTimer(
            static state =>
            {
                var self = (ArcRaceBarChart)state!;
                if (!self._isPlaying.Peek()) return;

                if (self._mountedScheduler is { } sched)
                {
                    if (sched.CheckAccess())
                    {
                        self.AdvancePlaybackFrame();
                    }
                    else
                    {
                        sched.PostToFrame(self.AdvancePlaybackFrame);
                    }
                }
                else
                {
                    self.AdvancePlaybackFrame();
                }
            },
            this,
            period,
            period);
    }

    private void AdvancePlaybackFrame()
    {
        if (!_isPlaying.Peek()) return;
        var count = Frames?.Count ?? 0;
        if (count <= 1) return;
        var cur = ClampFrameIndex(_currentFrame.Peek(), count);
        _currentFrame.Value = (cur + 1) % count;
    }

    private void StopPlaybackTimer()
    {
        _playTimer?.Dispose();
        _playTimer = null;
    }

    private ArcChartPoint[] GetRankedEntriesForCurrentFrame()
    {
        var list = Frames;
        if (list is null || list.Count == 0) return Array.Empty<ArcChartPoint>();

        var idx = ClampFrameIndex(_currentFrame.Value, list.Count);
        var raw = list[idx].Entries;
        if (raw is null || raw.Count == 0) return Array.Empty<ArcChartPoint>();

        var sorted = new ArcChartPoint[raw.Count];
        for (var i = 0; i < raw.Count; i++) sorted[i] = raw[i];
        Array.Sort(sorted, static (a, b) =>
        {
            var va = Math.Max(0.0, ArcChartVectorHelper.Sanitize(a.Value));
            var vb = Math.Max(0.0, ArcChartVectorHelper.Sanitize(b.Value));
            var cmp = vb.CompareTo(va);
            return cmp != 0 ? cmp : string.Compare(a.Label, b.Label, StringComparison.Ordinal);
        });

        var cap = Math.Min(sorted.Length, EffectiveMaxBars);
        if (cap == sorted.Length) return sorted;

        var trimmed = new ArcChartPoint[cap];
        Array.Copy(sorted, trimmed, cap);
        return trimmed;
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        var ranked = GetRankedEntriesForCurrentFrame();
        if (ranked.Length == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedWidth, ResolvedHeight, evt, out var lx, out var ly))
        {
            HandleCanvasPointerLeave();
            return;
        }

        var plotW = MathF.Max(16f, ResolvedWidth - PadLeft - PadRight);
        var plotH = MathF.Max(16f, ResolvedHeight - PadTop - PadBottom);
        if (lx < PadLeft || lx > PadLeft + plotW || ly < PadTop || ly > PadTop + plotH)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var idx = Math.Clamp((int)((ly - PadTop) / (plotH / ranked.Length)), 0, ranked.Length - 1);
        if (_hoveredRank.Peek() != idx)
        {
            _hoveredRank.Value = idx;
        }

        var entry = ranked[idx];
        var val = Math.Max(0.0, ArcChartVectorHelper.Sanitize(entry.Value));
        var leader = Math.Max(1e-9, Math.Max(0.0, ArcChartVectorHelper.Sanitize(ranked[0].Value)));
        var pct = ArcChartVectorHelper.FormatPercent(val / leader);
        var token = ResolveCurrentChartToken();
        var color = ResolveEntryColor(entry, in token);
        var frameLabel = string.IsNullOrEmpty(CurrentFrameLabel) ? $"Frame {CurrentFrameIndex + 1}" : CurrentFrameLabel;
        var info = new ArcChartTooltipInfo(
            Title: $"#{idx + 1} {entry.Label}",
            Subtitle: !string.IsNullOrWhiteSpace(Title) ? $"{Title} · {frameLabel}" : frameLabel,
            Items: [new ArcChartTooltipItem("Score", $"{ArcChartVectorHelper.FormatCompact(val)} ({pct} of #1)", color)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredRank.Peek() != -1)
        {
            _hoveredRank.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var ranked = GetRankedEntriesForCurrentFrame();
        var layers = new List<VectorPathLayer>(ranked.Length + 4);

        var plotX = PadLeft;
        var plotY = PadTop;
        var plotW = MathF.Max(16f, w - PadLeft - PadRight);
        var plotH = MathF.Max(16f, h - PadTop - PadBottom);

        // Vertical gridlines
        var gridBuilder = new VectorPathBuilder(16);
        const int cols = 4;
        for (var g = 1; g <= cols; g++)
        {
            var gx = plotX + plotW * (g / (float)cols);
            gridBuilder.MoveTo(gx, plotY).LineTo(gx, plotY + plotH);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(gridBuilder.Build(), w, h, token.GridLine, 1f));

        // Left baseline axis
        var axisBuilder = new VectorPathBuilder(4);
        axisBuilder.MoveTo(plotX, plotY).LineTo(plotX, plotY + plotH);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(axisBuilder.Build(), w, h, token.AxisLine, 1.25f));

        if (ranked.Length > 0)
        {
            var maxVal = 0.0;
            for (var i = 0; i < ranked.Length; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(ranked[i].Value));
                if (v > maxVal) maxVal = v;
            }
            if (maxVal <= 1e-9) maxVal = 1.0;

            var slotH = plotH / ranked.Length;
            var barH = MathF.Max(6f, slotH * 0.64f);
            var offsetY = (slotH - barH) * 0.5f;
            var radius = MathF.Min(token.RadiusSM, 4f);

            var hoveredRank = _hoveredRank.Value;
            var hasHover = hoveredRank >= 0 && hoveredRank < ranked.Length;

            for (var i = 0; i < ranked.Length; i++)
            {
                var entry = ranked[i];
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(entry.Value));
                var barW = MathF.Max(3f, (float)(v / maxVal) * plotW);
                var by = plotY + i * slotH + offsetY;
                var color = ResolveEntryColor(entry, in token);

                // Subtle background track
                var trackBuilder = new VectorPathBuilder(10);
                ArcChartVectorHelper.AppendRightRoundedRect(trackBuilder, plotX, by, plotW, barH, radius);
                layers.Add(ArcChartVectorHelper.CreateFillLayer(trackBuilder.Build(), w, h, token.Track, opacity: 0.22f));

                // Value bar
                var isHov = i == hoveredRank;
                var barBuilder = new VectorPathBuilder(12);
                ArcChartVectorHelper.AppendRightRoundedRect(barBuilder, plotX, by, barW, barH, radius);
                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    barBuilder.Build(),
                    w,
                    h,
                    color,
                    strokeColor: isHov ? token.Foreground : null,
                    strokeWidth: isHov ? 1.5f : 0f,
                    opacity: !hasHover || isHov ? (i == 0 ? 1f : 0.90f) : 0.40f));
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static int ClampFrameIndex(int index, int count)
        => count <= 0 ? 0 : Math.Clamp(index, 0, count - 1);

    private static ColorRgba ResolveEntryColor(ArcChartPoint entry, in ArcChartToken token)
        => entry.Color ?? token.ResolveSeriesColor(ArcAdvancedChartGeometry.StableHashIndex(entry.Label));
}
