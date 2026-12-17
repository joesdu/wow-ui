using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Desktop;

/// <summary>Grid element density tier for the interactive GPU Performance Lab.</summary>
public enum PerfLoadTier : byte
{
    Normal = 0, // 6x6 = 36 animated matrix cells (~210 total live nodes)
    Heavy = 1,  // 10x8 = 80 animated matrix cells (~260 total live nodes)
    Ultra = 2   // 16x10 = 160 animated matrix cells (~350+ total live nodes)
}

/// <summary>
/// High-density, multi-animation native Vulkan/Impeller performance showcase dashboard.
/// Combines real wall-clock FPS telemetry, 28-frame rolling frame-time sparkline,
/// 6-stage pipeline meter, Matrix3x2 compositor motion gallery, interactive 2D ripple stress grid,
/// 16-band spectrum equalizer, and live-ticking data rows — with zero steady-state allocations
/// on the per-frame animation hot path and full Native AOT compatibility.
/// </summary>
public sealed class PerfStressDashboard : WowComponent
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("WowUiPerfStressDashboard");

    private static readonly ushort ClsShell = CssAtomRegistry.Intern("pl-shell");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("pl-header");
    private static readonly ushort ClsCard = CssAtomRegistry.Intern("pl-card");
    private static readonly ushort ClsWell = CssAtomRegistry.Intern("pl-well");
    private static readonly ushort ClsRow = CssAtomRegistry.Intern("pl-row");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("pl-title");
    private static readonly ushort ClsCardTitle = CssAtomRegistry.Intern("pl-card-title");
    private static readonly ushort ClsMuted = CssAtomRegistry.Intern("pl-muted");
    private static readonly ushort ClsBtn = CssAtomRegistry.Intern("pl-btn");
    private static readonly ushort ClsBtnActive = CssAtomRegistry.Intern("pl-btn-active");
    private static readonly ushort ClsBtnPrimary = CssAtomRegistry.Intern("pl-btn-primary");
    private static readonly ushort ClsFooter = CssAtomRegistry.Intern("pl-footer");
    private static readonly ushort ClsFeedRow = CssAtomRegistry.Intern("pl-feed-row");
    private static readonly ushort ClsSpringCard = CssAtomRegistry.Intern("pl-spring-card");

    private static readonly string[] WorkerNames =
    [
        "Vulkan-Swap",
        "Impeller-DL",
        "Flex-Solver",
        "Style-SIMD",
        "Text-Atlas",
        "Signal-DAG",
        "Arena-SoA"
    ];

    private static readonly (string Title, string Sub, string GradientCss)[] MotionTileSpecs =
    [
        ("SPIN", "360°", "linear-gradient(135deg, #1677FF, #13C2C2)"),
        ("ORBIT", "Scale", "linear-gradient(135deg, #722ED1, #EB2F96)"),
        ("TILT", "±16°", "linear-gradient(135deg, #52C41A, #13C2C2)"),
        ("PULSE", "Alpha", "linear-gradient(135deg, #FA8C16, #F5222D)"),
        ("MORPH", "Radius", "linear-gradient(135deg, #2F54EB, #4096FF)"),
        ("CHROMA", "HSL", "linear-gradient(135deg, #00B96B, #1677FF)")
    ];

    private static readonly (string Title, string GradientCss, ColorRgba Accent)[] SpringCardSpecs =
    [
        ("Vulkan Swapchain Queue", "linear-gradient(90deg, #1677FF, #36CFC9)", new ColorRgba(22, 119, 255, 255)),
        ("Impeller DisplayList Cache", "linear-gradient(90deg, #722ED1, #EB2F96)", new ColorRgba(146, 84, 222, 255)),
        ("Reactive Signal Scheduler", "linear-gradient(90deg, #52C41A, #13C2C2)", new ColorRgba(82, 196, 26, 255))
    ];

    private struct Shockwave
    {
        public bool Active;
        public float OriginX;
        public float OriginY;
        public float AgeSec;
        public float HueDeg;
    }

    private readonly RenderFramePipeline _pipeline;
    private readonly Func<double> _rasterMsProvider;
    private readonly Func<string> _executionModeProvider;
    private readonly Func<long> _presentedFramesProvider;

    // Frame timing & real wall-clock FPS ring buffer (zero allocations per frame)
    private readonly long[] _frameTimestamps = new long[64];
    private int _frameTsWrite;
    private int _frameTsCount;
    private readonly float[] _frameMsHistory = new float[28];
    private int _frameMsWrite;
    private int _frameMsCount;
    private double _minFrameMs = double.MaxValue;
    private double _maxFrameMs;
    private double _emaFrameMs;

    // Animation state
    private double _simTimeSec;
    private long _lastTickTimestamp;
    private long _lastHudUpdateTimestamp;
    private int _animTickCount;
    private int _hoverHits;
    private int _clickHits;
    private int _hoveredCellRow = -1;
    private int _hoveredCellCol = -1;
    private float _bassBoost;
    private readonly Shockwave[] _ripples = new Shockwave[8];
    private int _nextRippleSlot;
    private readonly float[] _eqLevels = new float[16];

    // Live interactive toggles
    private bool _isPlaying = true;
    private bool _waveEnabled = true;
    private bool _spinCellsEnabled;
    private bool _motionCardsEnabled = true;
    private bool _equalizerEnabled = true;
    private bool _liveTextEnabled = true;
    private bool _vsyncEnabled = true;
    private PerfLoadTier _loadTier = PerfLoadTier.Heavy;

    // Theme & runtime references
    private NodeArena? _arena;
    private ResolvedTheme _activeTheme;
    private bool _hasTheme;
    private ResolvedStyleSheet? _activeSheet;

    // Header & HUD nodes
    private NodeId _fpsPillNode = NodeId.None;
    private NodeId _playBtnNode = NodeId.None;
    private NodeId _loadBtnNode = NodeId.None;
    private NodeId _vsyncBtnNode = NodeId.None;
    private NodeId _f12BtnNode = NodeId.None;
    private NodeId _waveToggleBtn = NodeId.None;
    private NodeId _spinToggleBtn = NodeId.None;
    private NodeId _motionToggleBtn = NodeId.None;
    private NodeId _eqToggleBtn = NodeId.None;
    private NodeId _textToggleBtn = NodeId.None;

    // KPI readouts & bars
    private NodeId _kpiFpsVal = NodeId.None;
    private NodeId _kpiFpsSub = NodeId.None;
    private readonly NodeId[] _fpsSparkBars = new NodeId[28];

    private NodeId _kpiPipeVal = NodeId.None;
    private NodeId _kpiPipeSub = NodeId.None;
    private NodeId _kpiPipeFoot = NodeId.None;
    private readonly NodeId[] _stageSegs = new NodeId[5];

    private NodeId _kpiAnimVal = NodeId.None;
    private NodeId _kpiAnimSub = NodeId.None;
    private NodeId _kpiAnimFoot = NodeId.None;
    private NodeId _kpiAnimDot = NodeId.None;
    private NodeId _kpiAnimSweep = NodeId.None;

    private NodeId _kpiMemVal = NodeId.None;
    private NodeId _kpiMemSub = NodeId.None;
    private NodeId _kpiMemFoot = NodeId.None;
    private NodeId _kpiArenaFill = NodeId.None;

    // Column A: Compositor motion tiles & spring cards
    private readonly NodeId[] _motionTiles = new NodeId[6];
    private readonly NodeId[] _springCards = new NodeId[3];
    private readonly NodeId[] _springBarFills = new NodeId[3];
    private readonly NodeId[] _springPctTexts = new NodeId[3];

    // Column B: Dynamic stress matrix
    private NodeId _matrixBadge = NodeId.None;
    private NodeId _matrixWell = NodeId.None;
    private NodeId[] _matrixCells = [];
    private int _matrixCols;
    private int _matrixRows;
    private readonly Dictionary<uint, (int Row, int Col)> _cellLookup = new(192);

    // Column C: Equalizer & live worker feed
    private NodeId _eqPeakText = NodeId.None;
    private readonly NodeId[] _eqBars = new NodeId[16];
    private readonly NodeId[] _feedBadges = new NodeId[7];
    private readonly NodeId[] _feedFills = new NodeId[7];
    private readonly NodeId[] _feedMetrics = new NodeId[7];

    // Footer status
    private NodeId _footerStats = NodeId.None;

    public PerfStressDashboard(
        RenderFramePipeline pipeline,
        Func<double> rasterMsProvider,
        Func<string> executionModeProvider,
        Func<long> presentedFramesProvider)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(rasterMsProvider);
        ArgumentNullException.ThrowIfNull(executionModeProvider);
        ArgumentNullException.ThrowIfNull(presentedFramesProvider);

        _pipeline = pipeline;
        _rasterMsProvider = rasterMsProvider;
        _executionModeProvider = executionModeProvider;
        _presentedFramesProvider = presentedFramesProvider;
    }

    /// <summary>Host callbacks wired by Demo.Desktop.</summary>
    public Action? OnCycleTheme { get; set; }
    public Action? OnToggleF12 { get; set; }
    public Action? OnSwitchToBasicDemo { get; set; }
    public Action<bool>? OnVsyncChanged { get; set; }

    /// <summary>True when continuous frame animations are playing.</summary>
    public bool IsPlaying => _isPlaying;

    /// <summary>True when VSync wait is enabled in the host loop.</summary>
    public bool IsVsyncEnabled => _vsyncEnabled;

    /// <summary>Current stress matrix density tier.</summary>
    public PerfLoadTier LoadTier => _loadTier;

    /// <summary>Most recent real wall-clock presented FPS computed over a 0.5s sliding window.</summary>
    public double LiveWallFps { get; private set; }

    /// <summary>Total animation frames ticked since mount.</summary>
    public int AnimationTicks => _animTickCount;

    /// <summary>Number of matrix cells currently mounted.</summary>
    public int MatrixCellCount => _matrixCells.Length;

    /// <summary>Active stylesheet for external style queries.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet => _activeSheet;

    public void TogglePlaying()
    {
        _isPlaying = !_isPlaying;
        _lastTickTimestamp = Stopwatch.GetTimestamp();
        UpdateToggleButtonVisuals();
        _pipeline.RequestFrame();
    }

    public void ToggleVsync()
    {
        _vsyncEnabled = !_vsyncEnabled;
        OnVsyncChanged?.Invoke(_vsyncEnabled);
        UpdateToggleButtonVisuals();
        _pipeline.RequestFrame();
    }

    public void SetF12Active(bool active)
    {
        if (_arena is null || _f12BtnNode.IsNone || !_arena.IsAlive(_f12BtnNode)) return;
        _arena.ToggleClass(_f12BtnNode, ClsBtnActive, active);
        StyleResolver.ResolveNode(_arena, _f12BtnNode);
    }

    public void CycleLoadTier()
    {
        var next = (PerfLoadTier)(((int)_loadTier + 1) % 3);
        SetLoadTier(next);
    }

    public void SetLoadTier(PerfLoadTier tier)
    {
        if (_loadTier == tier && _matrixCells.Length > 0) return;
        _loadTier = tier;
        if (_arena is not null && !_matrixWell.IsNone && _arena.IsAlive(_matrixWell))
        {
            RebuildMatrixCells(_arena);
            UpdateToggleButtonVisuals();
            UpdateMatrixBadgeText();
            _arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
            _pipeline.RequestFrame();
        }
    }

    public void TriggerCenterShockwave()
    {
        SpawnRipple(0.5f, 0.5f, (float)((_simTimeSec * 90.0) % 360.0));
        _bassBoost = 1.0f;
        _pipeline.RequestFrame();
    }

    /// <summary>Notifies the stress matrix of the currently hovered node so mouse motion bends the wave.</summary>
    public void NotifyHoveredNode(NodeId hitNode)
    {
        if (!hitNode.IsNone && _cellLookup.TryGetValue(hitNode.RawValue, out var coord))
        {
            if (_hoveredCellRow != coord.Row || _hoveredCellCol != coord.Col)
            {
                _hoveredCellRow = coord.Row;
                _hoveredCellCol = coord.Col;
                _hoverHits++;
            }
        }
        else
        {
            _hoveredCellRow = -1;
            _hoveredCellCol = -1;
        }
    }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        _arena = ctx.Arena;
        var arena = ctx.Arena;
        _lastTickTimestamp = Stopwatch.GetTimestamp();
        _lastHudUpdateTimestamp = 0;

        var shell = CreateNode(arena, ElementTag.Div, "PerfLabShell", ClsShell);

        // ---- 1. Top Command & Real-Time FPS Header ----
        BuildHeader(arena, shell);

        // ---- 2. Row 1: 4 Real-Time Telemetry KPI Cards ----
        BuildKpiRow(arena, shell);

        // ---- 3. Row 2: 3-Column Visual Stress Arena ----
        var arenaRow = CreateNode(arena, ElementTag.Div, "PerfArenaRow", ClsRow);
        StyleResolver.SetInlineStyle(arena, arenaRow, new StyleDeclaration { FlexGrow = 1f, Gap = 8f, AlignItems = (byte)AlignItems.Stretch });
        arena.AppendChild(shell, arenaRow);

        BuildMotionColumn(arena, arenaRow);
        BuildStressMatrixColumn(arena, arenaRow);
        BuildEqualizerAndFeedColumn(arena, arenaRow);

        // ---- 4. Bottom Hotkey & Detailed Telemetry Footer ----
        BuildFooter(arena, shell);

        UpdateToggleButtonVisuals();
        UpdateMatrixBadgeText();
        return shell;
    }

    protected override void OnUnmounting()
    {
        ClearPipelineDecorations();
        _cellLookup.Clear();
        _matrixCells = [];
        _arena = null;
        base.OnUnmounting();
    }

    /// <summary>Applies the active Ant Design v5 theme and refreshes all gradients, shadows, and scoped rules.</summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme)
    {
        _arena = arena;
        _activeTheme = theme;
        _hasTheme = true;

        var sheet = BuildStyleSheet(in theme);
        _activeSheet = sheet;
        StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            StyleResolver.ResolveTree(arena, RootNode);
            ApplyElevationAndGradients(arena, in theme);
            arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    /// <summary>
    /// Advances all concurrent animations by one real-time frame (zero heap allocations on the motion hot path)
    /// and updates the live FPS/pipeline/memory HUD.
    /// </summary>
    public void TickAnimation(in FrameMetrics lastMetrics, DevToolsAgent? devTools = null)
    {
        if (_arena is null || RootNode.IsNone || !_arena.IsAlive(RootNode)) return;
        var arena = _arena;
        var now = Stopwatch.GetTimestamp();

        // Record presented wall-clock timestamp & frame-time sample
        RecordFrameSample(now, in lastMetrics);

        var dt = _lastTickTimestamp == 0 ? 1.0 / 60.0 : (now - _lastTickTimestamp) / (double)Stopwatch.Frequency;
        _lastTickTimestamp = now;
        dt = Math.Clamp(dt, 0.001, 0.05);

        if (_isPlaying)
        {
            _simTimeSec += dt;
            _animTickCount++;
            _bassBoost = MathF.Max(0f, _bassBoost - (float)dt * 1.8f);

            UpdateShockwaves((float)dt);
            AnimateMotionTiles(arena);
            AnimateSpringCards(arena);
            AnimateStressMatrix(arena);
            AnimateEqualizer(arena);
            AnimateWorkerFeed(arena);
            AnimateKpiVisuals(arena);
        }

        // Refresh numeric HUD text cleanly at ~10 Hz (avoids illegible 144Hz digit flicker & keeps paragraph cache hot)
        if (_lastHudUpdateTimestamp == 0 || (now - _lastHudUpdateTimestamp) * 1000.0 / Stopwatch.Frequency >= 100.0)
        {
            _lastHudUpdateTimestamp = now;
            UpdateHudText(arena, in lastMetrics, devTools);
        }
    }

    private void BuildHeader(NodeArena arena, NodeId shell)
    {
        var header = CreateNode(arena, ElementTag.Div, "PerfHeader", ClsHeader);
        arena.SetBoundaries(header, NodeBoundaryFlags.RepaintBoundary);
        ref var headerExt = ref LayoutStyleTable.Edit(arena, header);
        headerExt.HasFlexShrink = true;
        headerExt.FlexShrink = 0f;
        arena.AppendChild(shell, header);

        var titleCol = CreateNode(arena, ElementTag.Div, "PerfTitleCol");
        StyleResolver.SetInlineStyle(arena, titleCol, new StyleDeclaration { IsFlexRow = false, FlexGrow = 1f, Gap = 1f });
        arena.AppendChild(header, titleCol);

        var title = CreateNode(arena, ElementTag.Text, "PerfHeaderTitle", ClsTitle);
        arena.SetText(title, "WowUI Native GPU Performance Lab");
        _pipeline.SetNodeTextStyle(title, new TextParagraphStyle { FontWeight = 700 });
        arena.AppendChild(titleCol, title);

        var sub = CreateNode(arena, ElementTag.Text, "PerfHeaderSub", ClsMuted);
        arena.SetText(sub, ".NET 11 + Avalonia.NImpeller (Vulkan) | Concurrent Matrix3x2, Gradients, Shadows, Ripple Grid & Equalizer");
        arena.AppendChild(titleCol, sub);

        // High-visibility live FPS badge
        _fpsPillNode = CreateNode(arena, ElementTag.Div, "PerfFpsPill");
        StyleResolver.SetInlineStyle(arena, _fpsPillNode, new InlineStyleBuilder(new StyleDeclaration())
            .Width(178f)
            .Height(30f)
            .Padding(6f, 10f)
            .BorderRadius(6f)
            .Background(new ColorRgba(17, 54, 38, 255))
            .Border(1f, new ColorRgba(82, 196, 26, 220))
            .Color(new ColorRgba(149, 222, 100, 255))
            .FontSize(13f)
            .Declaration);
        _pipeline.SetNodeTextStyle(_fpsPillNode, new TextParagraphStyle { FontWeight = 700 });
        arena.SetText(_fpsPillNode, "60.0 FPS  (0.0ms)");
        arena.AppendChild(header, _fpsPillNode);

        _playBtnNode = AddHeaderButton(arena, header, "PerfBtnPlay", "Pause", TogglePlaying, ClsBtnActive);
        _loadBtnNode = AddHeaderButton(arena, header, "PerfBtnLoad", "Load: Heavy", CycleLoadTier, ClsBtnPrimary);
        _vsyncBtnNode = AddHeaderButton(arena, header, "PerfBtnVsync", "VSync: ON", ToggleVsync, ClsBtnActive);
        _ = AddHeaderButton(arena, header, "PerfBtnTheme", "Theme (T)", () => OnCycleTheme?.Invoke());
        _f12BtnNode = AddHeaderButton(arena, header, "PerfBtnF12", "F12", () => OnToggleF12?.Invoke());
        _ = AddHeaderButton(arena, header, "PerfBtnBasic", "Basic (M)", () => OnSwitchToBasicDemo?.Invoke());
    }

    private void BuildKpiRow(NodeArena arena, NodeId shell)
    {
        var kpiRow = CreateNode(arena, ElementTag.Div, "PerfKpiRow", ClsRow);
        StyleResolver.SetInlineStyle(arena, kpiRow, new StyleDeclaration { Height = 104f, Gap = 8f, AlignItems = (byte)AlignItems.Stretch });
        ref var kpiExt = ref LayoutStyleTable.Edit(arena, kpiRow);
        kpiExt.HasFlexShrink = true;
        kpiExt.FlexShrink = 0f;
        arena.AppendChild(shell, kpiRow);

        // KPI 1: Live FPS & 28-frame rolling sparkline
        var kpi1 = CreateKpiCard(arena, kpiRow, "KpiFps", "REAL-TIME FPS", "60.0 fps", new ColorRgba(115, 209, 61, 255), out _kpiFpsVal);
        _kpiFpsSub = CreateNode(arena, ElementTag.Text, "KpiFpsSub", ClsMuted);
        arena.SetText(_kpiFpsSub, "Cap: -- fps | P95: --ms | Pres: 0");
        arena.AppendChild(kpi1, _kpiFpsSub);

        var sparkWell = CreateNode(arena, ElementTag.Div, "KpiFpsSpark", ClsWell);
        var sparkDecl = new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(36f)
            .Gap(2f)
            .Padding(4f)
            .BorderRadius(4f)
            .Declaration;
        sparkDecl.AlignItems = (byte)AlignItems.End;
        StyleResolver.SetInlineStyle(arena, sparkWell, sparkDecl);
        arena.AppendChild(kpi1, sparkWell);

        for (var i = 0; i < _fpsSparkBars.Length; i++)
        {
            var bar = CreateNode(arena, ElementTag.Div, $"FpsSpark_{i}");
            StyleResolver.SetInlineStyle(arena, bar, new InlineStyleBuilder(new StyleDeclaration())
                .FlexGrow(1f)
                .Height(6f)
                .BorderRadius(2f)
                .Background(new ColorRgba(54, 207, 201, 220))
                .Declaration);
            arena.AppendChild(sparkWell, bar);
            _fpsSparkBars[i] = bar;
        }

        // KPI 2: 6-Stage Engine Pipeline
        var kpi2 = CreateKpiCard(arena, kpiRow, "KpiPipe", "PIPELINE FRAME", "0.00 ms", new ColorRgba(64, 150, 255, 255), out _kpiPipeVal);
        _kpiPipeSub = CreateNode(arena, ElementTag.Text, "KpiPipeSub", ClsMuted);
        arena.SetText(_kpiPipeSub, "Lay 0.0 | Pnt 0.0 | GPU 0.0 | Rst 0.0");
        arena.AppendChild(kpi2, _kpiPipeSub);

        var segTrack = CreateNode(arena, ElementTag.Div, "KpiStageTrack", ClsWell);
        StyleResolver.SetInlineStyle(arena, segTrack, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(14f)
            .Gap(2f)
            .Padding(2f)
            .BorderRadius(4f)
            .Declaration);
        arena.AppendChild(kpi2, segTrack);

        ColorRgba[] segColors =
        [
            new(146, 84, 222, 255), // Style
            new(250, 173, 20, 255), // Layout
            new(64, 150, 255, 255), // Paint
            new(82, 196, 26, 255),  // GPU Submit
            new(247, 89, 171, 255)  // Raster
        ];
        for (var i = 0; i < _stageSegs.Length; i++)
        {
            var seg = CreateNode(arena, ElementTag.Div, $"StageSeg_{i}");
            StyleResolver.SetInlineStyle(arena, seg, new InlineStyleBuilder(new StyleDeclaration())
                .Width(28f)
                .Height(10f)
                .BorderRadius(2f)
                .Background(segColors[i])
                .Declaration);
            arena.AppendChild(segTrack, seg);
            _stageSegs[i] = seg;
        }

        _kpiPipeFoot = CreateNode(arena, ElementTag.Text, "KpiPipeFoot", ClsMuted);
        arena.SetText(_kpiPipeFoot, "DrawCmds: 0 | LaidOut: 0 | Skipped: 0");
        arena.AppendChild(kpi2, _kpiPipeFoot);

        // KPI 3: Active Animations & Compositor
        var kpi3 = CreateKpiCard(arena, kpiRow, "KpiAnim", "ACTIVE MOTION", "112 live", new ColorRgba(179, 127, 235, 255), out _kpiAnimVal, out var kpi3Hdr);
        _kpiAnimDot = CreateNode(arena, ElementTag.Div, "KpiAnimDot");
        StyleResolver.SetInlineStyle(arena, _kpiAnimDot, new InlineStyleBuilder(new StyleDeclaration())
            .Width(10f)
            .Height(10f)
            .BorderRadius(5f)
            .Background(new ColorRgba(54, 207, 201, 255))
            .Declaration);
        arena.AppendChild(kpi3Hdr, _kpiAnimDot);

        _kpiAnimSub = CreateNode(arena, ElementTag.Text, "KpiAnimSub", ClsMuted);
        arena.SetText(_kpiAnimSub, "Tiles: 6 | Grid: 80 | EQ: 16 | Feed: 7");
        arena.AppendChild(kpi3, _kpiAnimSub);

        var sweepTrack = CreateNode(arena, ElementTag.Div, "KpiAnimSweepTrack", ClsWell);
        StyleResolver.SetInlineStyle(arena, sweepTrack, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(12f)
            .Padding(2f)
            .BorderRadius(6f)
            .Declaration);
        arena.AppendChild(kpi3, sweepTrack);

        _kpiAnimSweep = CreateNode(arena, ElementTag.Div, "KpiAnimSweep");
        StyleResolver.SetInlineStyle(arena, _kpiAnimSweep, new InlineStyleBuilder(new StyleDeclaration())
            .Width(64f)
            .Height(8f)
            .BorderRadius(4f)
            .Background(new ColorRgba(146, 84, 222, 255))
            .Declaration);
        arena.AppendChild(sweepTrack, _kpiAnimSweep);

        _kpiAnimFoot = CreateNode(arena, ElementTag.Text, "KpiAnimFoot", ClsMuted);
        arena.SetText(_kpiAnimFoot, "RB Hit: 0% | Hover: 0 | Clicks: 0");
        arena.AppendChild(kpi3, _kpiAnimFoot);

        // KPI 4: Memory & Native NodeArena
        var kpi4 = CreateKpiCard(arena, kpiRow, "KpiMem", "MEMORY & ARENA", "0.0 MB", new ColorRgba(250, 173, 20, 255), out _kpiMemVal);
        _kpiMemSub = CreateNode(arena, ElementTag.Text, "KpiMemSub", ClsMuted);
        arena.SetText(_kpiMemSub, "Arena: 0/0 | GC Gen0/1/2: 0/0/0");
        arena.AppendChild(kpi4, _kpiMemSub);

        var arenaTrack = CreateNode(arena, ElementTag.Div, "KpiArenaTrack", ClsWell);
        StyleResolver.SetInlineStyle(arena, arenaTrack, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(12f)
            .Padding(2f)
            .BorderRadius(6f)
            .Declaration);
        arena.AppendChild(kpi4, arenaTrack);

        _kpiArenaFill = CreateNode(arena, ElementTag.Div, "KpiArenaFill");
        StyleResolver.SetInlineStyle(arena, _kpiArenaFill, new InlineStyleBuilder(new StyleDeclaration())
            .Width(80f)
            .Height(8f)
            .BorderRadius(4f)
            .Background(new ColorRgba(82, 196, 26, 255))
            .Declaration);
        arena.AppendChild(arenaTrack, _kpiArenaFill);

        _kpiMemFoot = CreateNode(arena, ElementTag.Text, "KpiMemFoot", ClsMuted);
        arena.SetText(_kpiMemFoot, "WorkingSet: -- MB | Paragraphs: 0");
        arena.AppendChild(kpi4, _kpiMemFoot);
    }

    private void BuildMotionColumn(NodeArena arena, NodeId arenaRow)
    {
        var col = CreateNode(arena, ElementTag.Div, "PerfMotionCol");
        StyleResolver.SetInlineStyle(arena, col, new StyleDeclaration { IsFlexRow = false, Width = 334f, Gap = 8f });
        ref var colExt = ref LayoutStyleTable.Edit(arena, col);
        colExt.HasFlexShrink = true;
        colExt.FlexShrink = 0f;
        arena.AppendChild(arenaRow, col);

        // Card A1: 6 Compositor Motion Tiles (Matrix3x2 Rotation / Scale / Tilt / Alpha / BorderRadius / Hue)
        var card1 = CreateNode(arena, ElementTag.Div, "MotionGalleryCard", ClsCard);
        StyleResolver.SetInlineStyle(arena, card1, new StyleDeclaration { Height = 236f, Gap = 6f });
        ref var c1Ext = ref LayoutStyleTable.Edit(arena, card1);
        c1Ext.HasFlexShrink = true;
        c1Ext.FlexShrink = 0f;
        arena.AppendChild(col, card1);

        var hdr1 = CreateNode(arena, ElementTag.Div, "MotionHdr1", ClsRow);
        arena.AppendChild(card1, hdr1);

        var t1 = CreateNode(arena, ElementTag.Text, "MotionTitle1", ClsCardTitle);
        StyleResolver.SetInlineStyle(arena, t1, new StyleDeclaration { FlexGrow = 1f });
        arena.SetText(t1, "1. GPU Compositor Transforms");
        _pipeline.SetNodeTextStyle(t1, new TextParagraphStyle { FontWeight = 600 });
        arena.AppendChild(hdr1, t1);

        _motionToggleBtn = AddCompactButton(arena, hdr1, "MotionToggleBtn", "Motion: ON", () =>
        {
            _motionCardsEnabled = !_motionCardsEnabled;
            if (!_motionCardsEnabled) ResetMotionTransforms();
            UpdateToggleButtonVisuals();
            _pipeline.RequestFrame();
        });

        var sub1 = CreateNode(arena, ElementTag.Text, "MotionSub1", ClsMuted);
        arena.SetText(sub1, "Matrix3x2 spin/scale/tilt, gradients, morphing radius & HSL");
        arena.AppendChild(card1, sub1);

        var tileWell = CreateNode(arena, ElementTag.Div, "MotionTileWell", ClsWell);
        StyleResolver.SetInlineStyle(arena, tileWell, new InlineStyleBuilder(new StyleDeclaration())
            .FlexColumn()
            .FlexGrow(1f)
            .Padding(12f)
            .Gap(16f)
            .BorderRadius(6f)
            .Declaration);
        arena.AppendChild(card1, tileWell);

        for (var r = 0; r < 2; r++)
        {
            var tileRow = CreateNode(arena, ElementTag.Div, $"MotionRow_{r}", ClsRow);
            StyleResolver.SetInlineStyle(arena, tileRow, new StyleDeclaration { FlexGrow = 1f, Gap = 16f, AlignItems = (byte)AlignItems.Center });
            arena.AppendChild(tileWell, tileRow);

            for (var c = 0; c < 3; c++)
            {
                var idx = r * 3 + c;
                var spec = MotionTileSpecs[idx];
                var tile = CreateNode(arena, ElementTag.Button, $"MotionTile_{spec.Title}");
                arena.SetBoundaries(tile, NodeBoundaryFlags.RepaintBoundary);
                StyleResolver.SetInlineStyle(arena, tile, new InlineStyleBuilder(new StyleDeclaration())
                    .FlexColumn()
                    .FlexGrow(1f)
                    .Height(54f)
                    .Padding(6f)
                    .Gap(2f)
                    .BorderRadius(10f)
                    .Background(new ColorRgba(22, 119, 255, 255))
                    .Border(1f, new ColorRgba(255, 255, 255, 70))
                    .Declaration);
                if (idx != 5)
                {
                    _pipeline.SetNodeBackgroundGradient(tile, GradientBrush.Parse(spec.GradientCss));
                }

                var lbl = CreateNode(arena, ElementTag.Text, $"MotionTileLbl_{idx}");
                StyleResolver.SetInlineStyle(arena, lbl, new StyleDeclaration { FontSize = 11.5f, Color = ColorRgba.FromHex("#FFFFFF") });
                _pipeline.SetNodeTextStyle(lbl, new TextParagraphStyle { FontWeight = 700 });
                arena.SetText(lbl, spec.Title);
                arena.AppendChild(tile, lbl);

                var tag = CreateNode(arena, ElementTag.Text, $"MotionTileTag_{idx}");
                StyleResolver.SetInlineStyle(arena, tag, new StyleDeclaration { FontSize = 10f, Color = new ColorRgba(235, 245, 255, 225) });
                arena.SetText(tag, spec.Sub);
                arena.AppendChild(tile, tag);

                arena.BindEvent(tile, EventKind.Click, () =>
                {
                    _clickHits++;
                    TriggerCenterShockwave();
                });

                arena.AppendChild(tileRow, tile);
                _motionTiles[idx] = tile;
            }
        }

        // Card A2: 3 Levitating Spring Cards with Gradient Progress Bars
        var card2 = CreateNode(arena, ElementTag.Div, "SpringCardsPanel", ClsCard);
        StyleResolver.SetInlineStyle(arena, card2, new StyleDeclaration { FlexGrow = 1f, Gap = 8f });
        arena.AppendChild(col, card2);

        var t2 = CreateNode(arena, ElementTag.Text, "SpringTitle", ClsCardTitle);
        arena.SetText(t2, "2. Levitating Spring Cards & Pipelines");
        _pipeline.SetNodeTextStyle(t2, new TextParagraphStyle { FontWeight = 600 });
        arena.AppendChild(card2, t2);

        for (var i = 0; i < SpringCardSpecs.Length; i++)
        {
            var spec = SpringCardSpecs[i];
            var sc = CreateNode(arena, ElementTag.Div, $"SpringCard_{i}", ClsSpringCard);
            arena.SetBoundaries(sc, NodeBoundaryFlags.RepaintBoundary);
            arena.AppendChild(card2, sc);
            _springCards[i] = sc;

            var topRow = CreateNode(arena, ElementTag.Div, $"SpringTop_{i}", ClsRow);
            arena.AppendChild(sc, topRow);

            var nameLbl = CreateNode(arena, ElementTag.Text, $"SpringName_{i}", ClsCardTitle);
            StyleResolver.SetInlineStyle(arena, nameLbl, new StyleDeclaration { FlexGrow = 1f, FontSize = 11.5f });
            arena.SetText(nameLbl, spec.Title);
            arena.AppendChild(topRow, nameLbl);

            var pctLbl = CreateNode(arena, ElementTag.Text, $"SpringPct_{i}", ClsMuted);
            StyleResolver.SetInlineStyle(arena, pctLbl, new StyleDeclaration { Width = 42f, Color = spec.Accent, FontSize = 11f });
            ref var pctExt = ref LayoutStyleTable.Edit(arena, pctLbl);
            pctExt.HasFlexShrink = true;
            pctExt.FlexShrink = 0f;
            _pipeline.SetNodeTextStyle(pctLbl, new TextParagraphStyle { FontWeight = 700, MaxLines = 1 });
            arena.SetText(pctLbl, "50%");
            arena.AppendChild(topRow, pctLbl);
            _springPctTexts[i] = pctLbl;

            var barTrack = CreateNode(arena, ElementTag.Div, $"SpringBarTrack_{i}", ClsWell);
            StyleResolver.SetInlineStyle(arena, barTrack, new InlineStyleBuilder(new StyleDeclaration())
                .FlexRow()
                .Height(10f)
                .Padding(1f)
                .BorderRadius(5f)
                .Declaration);
            arena.AppendChild(sc, barTrack);

            var barFill = CreateNode(arena, ElementTag.Div, $"SpringBarFill_{i}");
            StyleResolver.SetInlineStyle(arena, barFill, new InlineStyleBuilder(new StyleDeclaration())
                .Width(120f)
                .Height(8f)
                .BorderRadius(4f)
                .Background(spec.Accent)
                .Declaration);
            _pipeline.SetNodeBackgroundGradient(barFill, GradientBrush.Parse(spec.GradientCss));
            arena.AppendChild(barTrack, barFill);
            _springBarFills[i] = barFill;
        }

        var springActions = CreateNode(arena, ElementTag.Div, "SpringActions", ClsRow);
        StyleResolver.SetInlineStyle(arena, springActions, new StyleDeclaration { Gap = 6f });
        arena.AppendChild(card2, springActions);

        var burstBtn = AddCompactButton(arena, springActions, "BtnBurst", "Trigger Shockwave!", TriggerCenterShockwave, ClsBtnPrimary);
        StyleResolver.SetInlineStyle(arena, burstBtn, new StyleDeclaration { FlexGrow = 1f });

        var resetBtn = AddCompactButton(arena, springActions, "BtnResetCounters", "Reset Stats", () =>
        {
            _minFrameMs = double.MaxValue;
            _maxFrameMs = 0;
            _hoverHits = 0;
            _clickHits = 0;
            Array.Clear(_ripples);
            _pipeline.RequestFrame();
        });
        StyleResolver.SetInlineStyle(arena, resetBtn, new StyleDeclaration { FlexGrow = 1f });
    }

    private void BuildStressMatrixColumn(NodeArena arena, NodeId arenaRow)
    {
        var card = CreateNode(arena, ElementTag.Div, "StressMatrixCard", ClsCard);
        StyleResolver.SetInlineStyle(arena, card, new StyleDeclaration { FlexGrow = 1f, Gap = 6f });
        arena.AppendChild(arenaRow, card);

        var hdr = CreateNode(arena, ElementTag.Div, "MatrixHdr", ClsRow);
        arena.AppendChild(card, hdr);

        var title = CreateNode(arena, ElementTag.Text, "MatrixTitle", ClsCardTitle);
        StyleResolver.SetInlineStyle(arena, title, new StyleDeclaration { FlexGrow = 1f });
        arena.SetText(title, "3. Interactive 2D Ripple Stress Matrix (Hover / Click)");
        _pipeline.SetNodeTextStyle(title, new TextParagraphStyle { FontWeight = 600 });
        arena.AppendChild(hdr, title);

        _matrixBadge = CreateNode(arena, ElementTag.Text, "MatrixBadge", ClsMuted);
        arena.SetText(_matrixBadge, "10x8 = 80 Cells");
        arena.AppendChild(hdr, _matrixBadge);

        _matrixWell = CreateNode(arena, ElementTag.Div, "MatrixWell", ClsWell);
        StyleResolver.SetInlineStyle(arena, _matrixWell, new InlineStyleBuilder(new StyleDeclaration())
            .FlexColumn()
            .FlexGrow(1f)
            .Padding(6f)
            .Gap(3f)
            .BorderRadius(6f)
            .Declaration);
        arena.AppendChild(card, _matrixWell);

        RebuildMatrixCells(arena);

        var foot = CreateNode(arena, ElementTag.Div, "MatrixControls", ClsRow);
        StyleResolver.SetInlineStyle(arena, foot, new StyleDeclaration { Height = 26f, Gap = 6f });
        ref var footExt = ref LayoutStyleTable.Edit(arena, foot);
        footExt.HasFlexShrink = true;
        footExt.FlexShrink = 0f;
        arena.AppendChild(card, foot);

        _waveToggleBtn = AddCompactButton(arena, foot, "BtnWaveToggle", "Wave: ON", () =>
        {
            _waveEnabled = !_waveEnabled;
            UpdateToggleButtonVisuals();
            _pipeline.RequestFrame();
        });
        _spinToggleBtn = AddCompactButton(arena, foot, "BtnSpinToggle", "Spin Cells: OFF", () =>
        {
            _spinCellsEnabled = !_spinCellsEnabled;
            if (!_spinCellsEnabled)
            {
                for (var i = 0; i < _matrixCells.Length; i++)
                {
                    _pipeline.SetNodeTransform(_matrixCells[i], null);
                }
            }
            UpdateToggleButtonVisuals();
            _pipeline.RequestFrame();
        });
        _ = AddCompactButton(arena, foot, "BtnLoadNormal", "36", () => SetLoadTier(PerfLoadTier.Normal));
        _ = AddCompactButton(arena, foot, "BtnLoadHeavy", "80", () => SetLoadTier(PerfLoadTier.Heavy));
        _ = AddCompactButton(arena, foot, "BtnLoadUltra", "160", () => SetLoadTier(PerfLoadTier.Ultra));
        _ = AddCompactButton(arena, foot, "BtnClearRipples", "Clear Ripples", () =>
        {
            Array.Clear(_ripples);
            _pipeline.RequestFrame();
        });
    }

    private void RebuildMatrixCells(NodeArena arena)
    {
        // Clear previous matrix transforms & child nodes cleanly
        for (var i = 0; i < _matrixCells.Length; i++)
        {
            if (!_matrixCells[i].IsNone)
            {
                _pipeline.SetNodeTransform(_matrixCells[i], null);
            }
        }
        _cellLookup.Clear();
        ClearChildren(arena, _matrixWell);

        (_matrixCols, _matrixRows) = _loadTier switch
        {
            PerfLoadTier.Normal => (6, 6),
            PerfLoadTier.Ultra => (16, 10),
            _ => (10, 8)
        };

        var total = _matrixCols * _matrixRows;
        _matrixCells = new NodeId[total];
        var gap = _loadTier == PerfLoadTier.Ultra ? 2f : 4f;
        var baseRadius = _loadTier == PerfLoadTier.Ultra ? 3f : 6f;

        var idx = 0;
        for (var r = 0; r < _matrixRows; r++)
        {
            var rowNode = CreateNode(arena, ElementTag.Div, $"MatrixRow_{r}");
            StyleResolver.SetInlineStyle(arena, rowNode, new StyleDeclaration
            {
                IsFlexRow = true,
                FlexGrow = 1f,
                Gap = gap,
                AlignItems = (byte)AlignItems.Stretch
            });
            arena.AppendChild(_matrixWell, rowNode);

            for (var c = 0; c < _matrixCols; c++)
            {
                var cell = CreateNode(arena, ElementTag.Button, $"Cell_{r}_{c}");
                StyleResolver.SetInlineStyle(arena, cell, new InlineStyleBuilder(new StyleDeclaration())
                    .FlexGrow(1f)
                    .BorderRadius(baseRadius)
                    .Background(new ColorRgba(30, 90, 160, 255))
                    .Border(1f, new ColorRgba(255, 255, 255, 36))
                    .Declaration);

                var capturedR = r;
                var capturedC = c;
                arena.BindEvent(cell, EventKind.Click, () =>
                {
                    _clickHits++;
                    var nx = _matrixCols > 1 ? (float)capturedC / (_matrixCols - 1) : 0.5f;
                    var ny = _matrixRows > 1 ? (float)capturedR / (_matrixRows - 1) : 0.5f;
                    SpawnRipple(nx, ny, (float)((_simTimeSec * 120.0 + capturedC * 19 + capturedR * 29) % 360.0));
                    _bassBoost = 1.0f;
                    _pipeline.RequestFrame();
                });

                arena.AppendChild(rowNode, cell);
                _matrixCells[idx++] = cell;
                _cellLookup[cell.RawValue] = (r, c);
            }
        }
    }

    private void BuildEqualizerAndFeedColumn(NodeArena arena, NodeId arenaRow)
    {
        var col = CreateNode(arena, ElementTag.Div, "PerfRightCol");
        StyleResolver.SetInlineStyle(arena, col, new StyleDeclaration { IsFlexRow = false, Width = 352f, Gap = 8f });
        ref var colExt = ref LayoutStyleTable.Edit(arena, col);
        colExt.HasFlexShrink = true;
        colExt.FlexShrink = 0f;
        arena.AppendChild(arenaRow, col);

        // Card C1: 16-Band Live Spectrum Equalizer
        var eqCard = CreateNode(arena, ElementTag.Div, "EqCard", ClsCard);
        StyleResolver.SetInlineStyle(arena, eqCard, new StyleDeclaration { Height = 198f, Gap = 6f });
        ref var eqExt = ref LayoutStyleTable.Edit(arena, eqCard);
        eqExt.HasFlexShrink = true;
        eqExt.FlexShrink = 0f;
        arena.AppendChild(col, eqCard);

        var eqHdr = CreateNode(arena, ElementTag.Div, "EqHdr", ClsRow);
        arena.AppendChild(eqCard, eqHdr);

        var eqTitle = CreateNode(arena, ElementTag.Text, "EqTitle", ClsCardTitle);
        StyleResolver.SetInlineStyle(arena, eqTitle, new StyleDeclaration { FlexGrow = 1f });
        arena.SetText(eqTitle, "4. 16-Band Live Spectrum");
        _pipeline.SetNodeTextStyle(eqTitle, new TextParagraphStyle { FontWeight = 600 });
        arena.AppendChild(eqHdr, eqTitle);

        _eqPeakText = CreateNode(arena, ElementTag.Text, "EqPeak", ClsMuted);
        arena.SetText(_eqPeakText, "Peak #08 · 84%");
        arena.AppendChild(eqHdr, _eqPeakText);

        var eqWell = CreateNode(arena, ElementTag.Div, "EqWell", ClsWell);
        var eqWellDecl = new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(114f)
            .Padding(6f, 8f)
            .Gap(4f)
            .BorderRadius(6f)
            .Declaration;
        eqWellDecl.AlignItems = (byte)AlignItems.End;
        StyleResolver.SetInlineStyle(arena, eqWell, eqWellDecl);
        arena.AppendChild(eqCard, eqWell);

        for (var i = 0; i < _eqBars.Length; i++)
        {
            var bar = CreateNode(arena, ElementTag.Div, $"EqBar_{i}");
            StyleResolver.SetInlineStyle(arena, bar, new InlineStyleBuilder(new StyleDeclaration())
                .FlexGrow(1f)
                .Height(24f)
                .BorderRadius(3f)
                .Background(new ColorRgba(54, 207, 201, 255))
                .Declaration);
            arena.AppendChild(eqWell, bar);
            _eqBars[i] = bar;
        }

        var eqCtrl = CreateNode(arena, ElementTag.Div, "EqCtrlRow", ClsRow);
        StyleResolver.SetInlineStyle(arena, eqCtrl, new StyleDeclaration { Gap = 6f });
        arena.AppendChild(eqCard, eqCtrl);

        _eqToggleBtn = AddCompactButton(arena, eqCtrl, "BtnEqToggle", "Equalizer: ON", () =>
        {
            _equalizerEnabled = !_equalizerEnabled;
            UpdateToggleButtonVisuals();
            _pipeline.RequestFrame();
        });
        _ = AddCompactButton(arena, eqCtrl, "BtnBassBoost", "Pulse Bass!", () =>
        {
            _bassBoost = 1.0f;
            _pipeline.RequestFrame();
        }, ClsBtnPrimary);

        // Card C2: Live Multi-Worker Activity Feed (7 live rows)
        var feedCard = CreateNode(arena, ElementTag.Div, "FeedCard", ClsCard);
        StyleResolver.SetInlineStyle(arena, feedCard, new StyleDeclaration { FlexGrow = 1f, Gap = 5f });
        arena.AppendChild(col, feedCard);

        var feedHdr = CreateNode(arena, ElementTag.Div, "FeedHdr", ClsRow);
        arena.AppendChild(feedCard, feedHdr);

        var feedTitle = CreateNode(arena, ElementTag.Text, "FeedTitle", ClsCardTitle);
        StyleResolver.SetInlineStyle(arena, feedTitle, new StyleDeclaration { FlexGrow = 1f });
        arena.SetText(feedTitle, "5. Live Ticking Worker Feed");
        _pipeline.SetNodeTextStyle(feedTitle, new TextParagraphStyle { FontWeight = 600 });
        arena.AppendChild(feedHdr, feedTitle);

        _textToggleBtn = AddCompactButton(arena, feedHdr, "BtnLiveText", "Live Text: ON", () =>
        {
            _liveTextEnabled = !_liveTextEnabled;
            UpdateToggleButtonVisuals();
            _pipeline.RequestFrame();
        });

        for (var i = 0; i < WorkerNames.Length; i++)
        {
            var row = CreateNode(arena, ElementTag.Div, $"FeedRow_{i}", ClsFeedRow);
            arena.AppendChild(feedCard, row);

            var badge = CreateNode(arena, ElementTag.Text, $"FeedBadge_{i}");
            StyleResolver.SetInlineStyle(arena, badge, new InlineStyleBuilder(new StyleDeclaration())
                .Width(42f)
                .Height(18f)
                .Padding(2f, 5f)
                .BorderRadius(4f)
                .Background(new ColorRgba(22, 66, 44, 255))
                .Color(new ColorRgba(115, 209, 61, 255))
                .FontSize(9.5f)
                .Declaration);
            _pipeline.SetNodeTextStyle(badge, new TextParagraphStyle { FontWeight = 700 });
            arena.SetText(badge, "RUN");
            arena.AppendChild(row, badge);
            _feedBadges[i] = badge;

            var name = CreateNode(arena, ElementTag.Text, $"FeedName_{i}", ClsCardTitle);
            StyleResolver.SetInlineStyle(arena, name, new StyleDeclaration { Width = 86f, FontSize = 11f });
            arena.SetText(name, WorkerNames[i]);
            arena.AppendChild(row, name);

            var track = CreateNode(arena, ElementTag.Div, $"FeedTrack_{i}", ClsWell);
            StyleResolver.SetInlineStyle(arena, track, new InlineStyleBuilder(new StyleDeclaration())
                .FlexRow()
                .FlexGrow(1f)
                .Height(8f)
                .Padding(1f)
                .BorderRadius(4f)
                .Declaration);
            arena.AppendChild(row, track);

            var fill = CreateNode(arena, ElementTag.Div, $"FeedFill_{i}");
            StyleResolver.SetInlineStyle(arena, fill, new InlineStyleBuilder(new StyleDeclaration())
                .Width(50f)
                .Height(6f)
                .BorderRadius(3f)
                .Background(new ColorRgba(64, 150, 255, 255))
                .Declaration);
            arena.AppendChild(track, fill);
            _feedFills[i] = fill;

            var metric = CreateNode(arena, ElementTag.Text, $"FeedMetric_{i}", ClsMuted);
            StyleResolver.SetInlineStyle(arena, metric, new StyleDeclaration { Width = 58f, FontSize = 10.5f });
            arena.SetText(metric, "0.42ms");
            arena.AppendChild(row, metric);
            _feedMetrics[i] = metric;
        }
    }

    private void BuildFooter(NodeArena arena, NodeId shell)
    {
        var footer = CreateNode(arena, ElementTag.Div, "PerfFooter", ClsFooter);
        ref var fExt = ref LayoutStyleTable.Edit(arena, footer);
        fExt.HasFlexShrink = true;
        fExt.FlexShrink = 0f;
        arena.AppendChild(shell, footer);

        var hotkeys = CreateNode(arena, ElementTag.Text, "PerfHotkeys", ClsMuted);
        StyleResolver.SetInlineStyle(arena, hotkeys, new StyleDeclaration { FlexGrow = 1f });
        arena.SetText(hotkeys, "Hotkeys: Space (Play/Pause) · 1/2/3 (36/80/160 Cells) · V (VSync) · T (Theme) · F12 (DevTools) · Ctrl+Shift+C (Pick) · M (Basic Demo)");
        arena.AppendChild(footer, hotkeys);

        _footerStats = CreateNode(arena, ElementTag.Text, "PerfFooterStats", ClsMuted);
        arena.SetText(_footerStats, "Min: --ms | Avg: --ms | P95: --ms | DualThread");
        arena.AppendChild(footer, _footerStats);
    }

    private void AnimateMotionTiles(NodeArena arena)
    {
        if (!_motionCardsEnabled) return;
        var t = (float)_simTimeSec;

        // 0: Smooth continuous 360° clockwise rotation
        if (IsAlive(arena, _motionTiles[0]))
        {
            _pipeline.SetNodeTransform(_motionTiles[0], Matrix3x2.CreateRotation(t * 1.6f));
        }

        // 1: Counter-clockwise spin + harmonic scale breathing
        if (IsAlive(arena, _motionTiles[1]))
        {
            var sc = 0.88f + 0.14f * MathF.Sin(t * 3.1f);
            _pipeline.SetNodeTransform(_motionTiles[1], Matrix3x2.CreateScale(sc, sc) * Matrix3x2.CreateRotation(-t * 1.1f));
        }

        // 2: Pendulum ±16° tilt + horizontal slide
        if (IsAlive(arena, _motionTiles[2]))
        {
            var rad = MathF.Sin(t * 2.8f) * (16f * MathF.PI / 180f);
            _pipeline.SetNodeTransform(_motionTiles[2], Matrix3x2.CreateRotation(rad));
            ref var vs = ref arena.GetVisualStyle(_motionTiles[2]);
            vs.TranslateX = MathF.Sin(t * 2.8f) * 8f;
            arena.MarkDirty(_motionTiles[2], DirtyFlags.Compositor);
        }

        // 3: Smooth opacity pulse + gentle scale
        if (IsAlive(arena, _motionTiles[3]))
        {
            var pulse = 0.5f + 0.5f * MathF.Sin(t * 3.8f);
            var sc = 0.90f + 0.12f * pulse;
            _pipeline.SetNodeTransform(_motionTiles[3], Matrix3x2.CreateScale(sc, sc));
            ref var vs = ref arena.GetVisualStyle(_motionTiles[3]);
            vs.Opacity = 0.30f + 0.70f * pulse;
            arena.MarkDirty(_motionTiles[3], DirtyFlags.Compositor);
        }

        // 4: Corner radius morphing (4px <-> 24px) + vertical float
        if (IsAlive(arena, _motionTiles[4]))
        {
            var morph = 0.5f + 0.5f * MathF.Sin(t * 2.6f);
            ref var vs = ref arena.GetVisualStyle(_motionTiles[4]);
            vs.BorderRadius = 4f + morph * 20f;
            vs.TranslateY = MathF.Cos(t * 2.6f) * 5f;
            arena.MarkDirty(_motionTiles[4], DirtyFlags.Paint | DirtyFlags.Compositor);
        }

        // 5: Live full-spectrum HSL background shift + micro-bob
        if (IsAlive(arena, _motionTiles[5]))
        {
            var hue = (t * 75f) % 360f;
            ref var vs = ref arena.GetVisualStyle(_motionTiles[5]);
            vs.BackgroundRgba = HslToRgba(hue, 0.78f, 0.46f, 255).Packed;
            vs.TranslateY = MathF.Sin(t * 4.2f) * 4f;
            arena.MarkDirty(_motionTiles[5], DirtyFlags.Paint | DirtyFlags.Compositor);
        }
    }

    private void AnimateSpringCards(NodeArena arena)
    {
        var t = (float)_simTimeSec;
        for (var i = 0; i < _springCards.Length; i++)
        {
            if (IsAlive(arena, _springCards[i]))
            {
                ref var vs = ref arena.GetVisualStyle(_springCards[i]);
                vs.TranslateY = _motionCardsEnabled ? MathF.Sin(t * (2.2f + i * 0.55f) + i * 1.9f) * 3.5f : 0f;
                arena.MarkDirty(_springCards[i], DirtyFlags.Compositor);
            }

            var fillNode = _springBarFills[i];
            if (IsAlive(arena, fillNode))
            {
                var ratio = 0.15f + 0.85f * (0.5f + 0.5f * MathF.Sin(t * (1.3f + i * 0.45f) + i * 2.1f));
                ref var spec = ref arena.GetLayoutSpec(fillNode);
                spec.HasExplicitWidth = true;
                spec.Width = 24f + ratio * 252f;
                arena.MarkDirty(fillNode, DirtyFlags.Layout | DirtyFlags.Paint);
            }
        }
    }

    private void AnimateStressMatrix(NodeArena arena)
    {
        if (_matrixCells.Length == 0) return;

        var t = (float)_simTimeSec;
        var cols = _matrixCols;
        var rows = _matrixRows;
        var invCols = cols > 1 ? 1f / (cols - 1) : 1f;
        var invRows = rows > 1 ? 1f / (rows - 1) : 1f;
        var baseRadius = _loadTier == PerfLoadTier.Ultra ? 2.5f : 5.5f;
        var isDark = !_hasTheme || _activeTheme.Alias.Map.IsDark;

        var idx = 0;
        for (var r = 0; r < rows; r++)
        {
            var ny = r * invRows;
            for (var c = 0; c < cols; c++)
            {
                var cell = _matrixCells[idx++];
                if (!IsAlive(arena, cell)) continue;

                var nx = c * invCols;
                var energy = 0.35f;
                var hue = (nx * 160f + ny * 110f + t * 38f) % 360f;

                if (_waveEnabled)
                {
                    var dx = nx - 0.5f;
                    var dy = ny - 0.5f;
                    var dist = MathF.Sqrt(dx * dx + dy * dy);
                    var w1 = MathF.Sin(nx * 6.2f + t * 2.9f);
                    var w2 = MathF.Cos(ny * 5.4f - t * 2.3f);
                    var w3 = MathF.Sin(dist * 14f - t * 4.5f);
                    energy = Math.Clamp(0.48f + (w1 + w2 + w3) * 0.18f, 0.08f, 1.0f);
                    hue = (200f + (w1 * 55f) + (w3 * 70f) + t * 26f) % 360f;
                    if (hue < 0f) hue += 360f;
                }

                // Add interactive shockwave rings
                for (var s = 0; s < _ripples.Length; s++)
                {
                    ref readonly var rip = ref _ripples[s];
                    if (!rip.Active) continue;
                    var rx = nx - rip.OriginX;
                    var ry = ny - rip.OriginY;
                    var rDist = MathF.Sqrt(rx * rx + ry * ry);
                    var ringRadius = rip.AgeSec * 0.72f;
                    var band = MathF.Abs(rDist - ringRadius);
                    if (band < 0.14f)
                    {
                        var strength = (1f - band / 0.14f) * MathF.Max(0f, 1f - rip.AgeSec / 1.6f);
                        energy = MathF.Min(1f, energy + strength * 0.85f);
                        hue = (hue + strength * 120f + rip.HueDeg * 0.25f) % 360f;
                    }
                }

                // Interactive mouse-hover glow
                if (_hoveredCellRow >= 0 && _hoveredCellCol >= 0)
                {
                    var hdx = c - _hoveredCellCol;
                    var hdy = r - _hoveredCellRow;
                    var hDistSq = hdx * hdx + hdy * hdy;
                    if (hDistSq <= 4)
                    {
                        var boost = 1f - MathF.Sqrt(hDistSq) * 0.42f;
                        energy = MathF.Min(1f, energy + boost * 0.65f);
                    }
                }

                var lightness = isDark
                    ? 0.22f + energy * 0.36f
                    : 0.44f + energy * 0.26f;

                ref var vs = ref arena.GetVisualStyle(cell);
                vs.BackgroundRgba = HslToRgba(hue, 0.76f, lightness, 255).Packed;
                vs.Opacity = 0.62f + energy * 0.38f;
                vs.BorderRadius = baseRadius + energy * (_loadTier == PerfLoadTier.Ultra ? 4f : 9f);
                arena.MarkDirty(cell, DirtyFlags.Paint | DirtyFlags.Compositor);

                if (_spinCellsEnabled)
                {
                    var angle = (energy - 0.5f) * 1.4f + t * 1.2f;
                    var sc = 0.78f + energy * 0.28f;
                    _pipeline.SetNodeTransform(cell, Matrix3x2.CreateScale(sc, sc) * Matrix3x2.CreateRotation(angle));
                }
            }
        }
    }

    private void AnimateEqualizer(NodeArena arena)
    {
        if (!_equalizerEnabled) return;
        var t = (float)_simTimeSec;

        for (var i = 0; i < _eqBars.Length; i++)
        {
            var bar = _eqBars[i];
            if (!IsAlive(arena, bar)) continue;

            var bandRatio = i / 15f;
            var bassFactor = (1f - bandRatio) * _bassBoost * 0.55f;
            var target = 0.14f
                + 0.34f * (0.5f + 0.5f * MathF.Sin(t * (3.6f + i * 0.42f) + i * 0.65f))
                + 0.28f * (0.5f + 0.5f * MathF.Cos(t * (6.1f - i * 0.25f) + i * 1.1f))
                + 0.16f * (0.5f + 0.5f * MathF.Sin(t * 9.5f + i * 1.7f))
                + bassFactor;
            target = Math.Clamp(target, 0.08f, 1.0f);

            // Smooth attack / decay envelope
            var prev = _eqLevels[i];
            var cur = target > prev ? prev + (target - prev) * 0.45f : prev + (target - prev) * 0.18f;
            _eqLevels[i] = cur;

            ref var spec = ref arena.GetLayoutSpec(bar);
            spec.HasExplicitHeight = true;
            spec.Height = 6f + cur * 94f;

            // Color shifts cyan -> blue -> gold -> magenta with amplitude
            var hue = cur > 0.78f
                ? 330f + (cur - 0.78f) * 80f
                : 185f - cur * 135f;
            if (hue < 0f) hue += 360f;
            ref var vs = ref arena.GetVisualStyle(bar);
            vs.BackgroundRgba = HslToRgba(hue % 360f, 0.82f, 0.52f, 255).Packed;
            arena.MarkDirty(bar, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    private void AnimateWorkerFeed(NodeArena arena)
    {
        var t = (float)_simTimeSec;
        for (var i = 0; i < _feedFills.Length; i++)
        {
            var fill = _feedFills[i];
            if (!IsAlive(arena, fill)) continue;

            var load = 0.12f + 0.86f * (0.5f + 0.5f * MathF.Sin(t * (1.8f + i * 0.37f) + i * 1.4f));
            ref var spec = ref arena.GetLayoutSpec(fill);
            spec.HasExplicitWidth = true;
            spec.Width = 8f + load * 102f;

            var barCol = load > 0.82f
                ? new ColorRgba(250, 140, 22, 255)
                : load > 0.45f
                    ? new ColorRgba(64, 150, 255, 255)
                    : new ColorRgba(82, 196, 26, 255);
            ref var vs = ref arena.GetVisualStyle(fill);
            vs.BackgroundRgba = barCol.Packed;
            arena.MarkDirty(fill, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    private void AnimateKpiVisuals(NodeArena arena)
    {
        var t = (float)_simTimeSec;

        // Pulsing status dot in KPI 3
        if (IsAlive(arena, _kpiAnimDot))
        {
            var p = 0.5f + 0.5f * MathF.Sin(t * 5.0f);
            ref var vs = ref arena.GetVisualStyle(_kpiAnimDot);
            vs.Opacity = 0.35f + p * 0.65f;
            _pipeline.SetNodeTransform(_kpiAnimDot, Matrix3x2.CreateScale(0.75f + p * 0.45f, 0.75f + p * 0.45f));
            arena.MarkDirty(_kpiAnimDot, DirtyFlags.Compositor);
        }

        // Sweeping progress indicator in KPI 3
        if (IsAlive(arena, _kpiAnimSweep))
        {
            var sweep = 0.5f + 0.5f * MathF.Sin(t * 2.4f);
            ref var vs = ref arena.GetVisualStyle(_kpiAnimSweep);
            vs.TranslateX = sweep * 172f;
            arena.MarkDirty(_kpiAnimSweep, DirtyFlags.Compositor);
        }
    }

    private void UpdateHudText(NodeArena arena, in FrameMetrics lastMetrics, DevToolsAgent? devTools)
    {
        var wallFps = LiveWallFps;
        var frameMs = lastMetrics.TotalFrameMs > 0 ? lastMetrics.TotalFrameMs : _emaFrameMs;
        var rasterMs = _rasterMsProvider();
        var capFps = frameMs > 0.01 ? Math.Min(9999.0, 1000.0 / frameMs) : 999.0;
        var p95Ms = ComputeP95FrameMs();
        var presented = _presentedFramesProvider();

        // Update Top FPS Pill with color-coded performance status
        if (IsAlive(arena, _fpsPillNode))
        {
            var (bg, border, fg) = wallFps >= 55.0
                ? (new ColorRgba(17, 54, 38, 255), new ColorRgba(82, 196, 26, 220), new ColorRgba(149, 222, 100, 255))
                : wallFps >= 30.0
                    ? (new ColorRgba(62, 46, 14, 255), new ColorRgba(250, 173, 20, 220), new ColorRgba(255, 214, 102, 255))
                    : (new ColorRgba(66, 22, 28, 255), new ColorRgba(255, 77, 79, 220), new ColorRgba(255, 163, 158, 255));
            ref var vs = ref arena.GetVisualStyle(_fpsPillNode);
            vs.BackgroundRgba = bg.Packed;
            vs.BorderColorRgba = border.Packed;
            vs.TextColorRgba = fg.Packed;
            arena.SetText(_fpsPillNode, FormattableString.Invariant($"{wallFps,5:F1} FPS  ({frameMs:F2}ms)"));
        }

        // KPI 1: FPS + 28-frame sparkline bars
        if (IsAlive(arena, _kpiFpsVal))
        {
            arena.SetText(_kpiFpsVal, FormattableString.Invariant($"{wallFps:F1} fps"));
        }
        if (IsAlive(arena, _kpiFpsSub))
        {
            arena.SetText(_kpiFpsSub, FormattableString.Invariant($"Cap: {capFps:F0} | P95: {p95Ms:F2}ms | Pres: {presented}"));
        }

        var count = _frameMsCount;
        var maxMs = 4.0f;
        for (var i = 0; i < count; i++)
        {
            if (_frameMsHistory[i] > maxMs) maxMs = _frameMsHistory[i];
        }
        var startIdx = count < _frameMsHistory.Length ? 0 : _frameMsWrite;
        for (var i = 0; i < _fpsSparkBars.Length; i++)
        {
            var bar = _fpsSparkBars[i];
            if (!IsAlive(arena, bar)) continue;
            var ms = i < count ? _frameMsHistory[(startIdx + i) % _frameMsHistory.Length] : 0.4f;
            var h = Math.Clamp(ms / maxMs * 26f, 3f, 26f);
            ref var spec = ref arena.GetLayoutSpec(bar);
            spec.HasExplicitHeight = true;
            spec.Height = h;
            ref var vs = ref arena.GetVisualStyle(bar);
            vs.BackgroundRgba = (ms <= 8.33f
                ? new ColorRgba(82, 196, 26, 230)
                : ms <= 16.67f
                    ? new ColorRgba(250, 173, 20, 230)
                    : new ColorRgba(255, 77, 79, 240)).Packed;
            arena.MarkDirty(bar, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        // KPI 2: 6-Stage Pipeline
        if (IsAlive(arena, _kpiPipeVal))
        {
            arena.SetText(_kpiPipeVal, FormattableString.Invariant($"{frameMs:F2} ms"));
        }
        if (IsAlive(arena, _kpiPipeSub))
        {
            arena.SetText(_kpiPipeSub, FormattableString.Invariant($"Lay {lastMetrics.LayoutMs:F2} | Pnt {lastMetrics.PaintRecordMs:F2} | GPU {lastMetrics.GpuSubmitMs:F2} | Rst {rasterMs:F2}"));
        }
        if (IsAlive(arena, _kpiPipeFoot))
        {
            arena.SetText(_kpiPipeFoot, FormattableString.Invariant($"DrawCmds: {lastMetrics.DrawCommands} | LaidOut: {lastMetrics.NodesLaidOut} | Nodes: {arena.ActiveCount}"));
        }

        ReadOnlySpan<double> stages = stackalloc double[] { lastMetrics.StyleMs, lastMetrics.LayoutMs, lastMetrics.PaintRecordMs, lastMetrics.GpuSubmitMs, rasterMs };
        var stageSum = Math.Max(0.001, stages[0] + stages[1] + stages[2] + stages[3] + stages[4]);
        for (var i = 0; i < _stageSegs.Length; i++)
        {
            if (!IsAlive(arena, _stageSegs[i])) continue;
            ref var spec = ref arena.GetLayoutSpec(_stageSegs[i]);
            spec.HasExplicitWidth = true;
            spec.Width = Math.Clamp((float)(stages[i] / stageSum * 244.0), 8f, 220f);
            arena.MarkDirty(_stageSegs[i], DirtyFlags.Layout | DirtyFlags.Paint);
        }

        // KPI 3: Active Motion & Compositor
        var activeAnimCount = (_motionCardsEnabled ? 9 : 0) + (_waveEnabled ? _matrixCells.Length : 0) + (_equalizerEnabled ? 16 : 0) + 7 + 2;
        if (IsAlive(arena, _kpiAnimVal))
        {
            arena.SetText(_kpiAnimVal, FormattableString.Invariant($"{activeAnimCount} live"));
        }
        if (IsAlive(arena, _kpiAnimSub))
        {
            arena.SetText(_kpiAnimSub, FormattableString.Invariant($"Tiles: 6 | Grid: {_matrixCells.Length} | EQ: 16 | Feed: 7"));
        }
        if (IsAlive(arena, _kpiAnimFoot))
        {
            arena.SetText(_kpiAnimFoot, FormattableString.Invariant($"RB Hit: {_pipeline.RepaintBoundaryHitRate * 100.0:F0}% | Hover: {_hoverHits} | Clicks: {_clickHits}"));
        }

        // KPI 4: Memory & Native Arena
        var heapBytes = GC.GetTotalMemory(forceFullCollection: false);
        var gen0 = GC.CollectionCount(0);
        var gen1 = GC.CollectionCount(1);
        var gen2 = GC.CollectionCount(2);
        if (IsAlive(arena, _kpiMemVal))
        {
            arena.SetText(_kpiMemVal, FormattableString.Invariant($"{heapBytes / (1024.0 * 1024.0):F2} MB"));
        }
        if (IsAlive(arena, _kpiMemSub))
        {
            arena.SetText(_kpiMemSub, FormattableString.Invariant($"Arena: {arena.ActiveCount}/{arena.Capacity} | GC {gen0}/{gen1}/{gen2}"));
        }
        if (IsAlive(arena, _kpiArenaFill))
        {
            var ratio = arena.Capacity > 0 ? (float)arena.ActiveCount / arena.Capacity : 0f;
            ref var spec = ref arena.GetLayoutSpec(_kpiArenaFill);
            spec.HasExplicitWidth = true;
            spec.Width = Math.Clamp(ratio * 256f, 8f, 256f);
            arena.MarkDirty(_kpiArenaFill, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        if (IsAlive(arena, _kpiMemFoot))
        {
            var wsMb = Environment.WorkingSet / (1024.0 * 1024.0);
            var rbHits = _pipeline.RepaintBoundaryCacheHits;
            arena.SetText(_kpiMemFoot, FormattableString.Invariant($"WorkingSet: {wsMb:F0} MB | RB Hits: {rbHits}"));
        }

        // Spring card percentage text
        var t = (float)_simTimeSec;
        for (var i = 0; i < _springPctTexts.Length; i++)
        {
            if (IsAlive(arena, _springPctTexts[i]))
            {
                var pct = (int)MathF.Round((0.15f + 0.85f * (0.5f + 0.5f * MathF.Sin(t * (1.3f + i * 0.45f) + i * 2.1f))) * 100f);
                arena.SetText(_springPctTexts[i], FormattableString.Invariant($"{pct}%"));
            }
        }

        // Equalizer peak label
        if (IsAlive(arena, _eqPeakText))
        {
            var peakBand = 0;
            var peakVal = 0f;
            for (var i = 0; i < _eqLevels.Length; i++)
            {
                if (_eqLevels[i] > peakVal)
                {
                    peakVal = _eqLevels[i];
                    peakBand = i + 1;
                }
            }
            arena.SetText(_eqPeakText, FormattableString.Invariant($"Peak #{peakBand:D2} · {peakVal * 100f:F0}%"));
        }

        // Live worker feed text & status pills
        if (_liveTextEnabled)
        {
            for (var i = 0; i < _feedMetrics.Length; i++)
            {
                var load = 0.12f + 0.86f * (0.5f + 0.5f * MathF.Sin(t * (1.8f + i * 0.37f) + i * 1.4f));
                if (IsAlive(arena, _feedMetrics[i]))
                {
                    arena.SetText(_feedMetrics[i], FormattableString.Invariant($"{0.12f + load * 1.45f:F2}ms"));
                }
                if (IsAlive(arena, _feedBadges[i]))
                {
                    var (txt, bg, fg) = load > 0.82f
                        ? ("HOT", new ColorRgba(68, 42, 14, 255), new ColorRgba(255, 192, 105, 255))
                        : load > 0.45f
                            ? ("SYNC", new ColorRgba(17, 45, 78, 255), new ColorRgba(105, 177, 255, 255))
                            : ("RUN", new ColorRgba(20, 62, 40, 255), new ColorRgba(149, 222, 100, 255));
                    ref var bvs = ref arena.GetVisualStyle(_feedBadges[i]);
                    bvs.BackgroundRgba = bg.Packed;
                    bvs.TextColorRgba = fg.Packed;
                    arena.SetText(_feedBadges[i], txt);
                }
            }
        }

        // Matrix badge & Footer stats
        UpdateMatrixBadgeText();
        if (IsAlive(arena, _footerStats))
        {
            var minShown = _minFrameMs < double.MaxValue ? _minFrameMs : frameMs;
            arena.SetText(_footerStats, FormattableString.Invariant(
                $"Min: {minShown:F2}ms | Avg: {_emaFrameMs:F2}ms | P95: {p95Ms:F2}ms | Frames: {presented} | {_executionModeProvider()}"));
        }

        _ = devTools;
    }

    private void RecordFrameSample(long nowTimestamp, in FrameMetrics metrics)
    {
        _frameTimestamps[_frameTsWrite] = nowTimestamp;
        _frameTsWrite = (_frameTsWrite + 1) % _frameTimestamps.Length;
        if (_frameTsCount < _frameTimestamps.Length) _frameTsCount++;

        // Compute real wall-clock FPS over recent ~0.5s window
        if (_frameTsCount >= 2)
        {
            var newestIdx = (_frameTsWrite - 1 + _frameTimestamps.Length) % _frameTimestamps.Length;
            var newest = _frameTimestamps[newestIdx];
            var windowTicks = (long)(Stopwatch.Frequency * 0.5);
            var framesInWindow = 0;
            var oldestInWindow = newest;
            for (var i = 1; i < _frameTsCount; i++)
            {
                var idx = (newestIdx - i + _frameTimestamps.Length) % _frameTimestamps.Length;
                var ts = _frameTimestamps[idx];
                framesInWindow++;
                oldestInWindow = ts;
                if (newest - ts >= windowTicks) break;
            }
            var spanSec = (newest - oldestInWindow) / (double)Stopwatch.Frequency;
            if (spanSec > 0.005)
            {
                LiveWallFps = framesInWindow / spanSec;
            }
        }

        if (metrics.TotalFrameMs > 0.0)
        {
            var ms = (float)metrics.TotalFrameMs;
            _frameMsHistory[_frameMsWrite] = ms;
            _frameMsWrite = (_frameMsWrite + 1) % _frameMsHistory.Length;
            if (_frameMsCount < _frameMsHistory.Length) _frameMsCount++;

            if (metrics.TotalFrameMs < _minFrameMs) _minFrameMs = metrics.TotalFrameMs;
            if (metrics.TotalFrameMs > _maxFrameMs) _maxFrameMs = metrics.TotalFrameMs;
            _emaFrameMs = _emaFrameMs <= 0.0 ? metrics.TotalFrameMs : _emaFrameMs * 0.92 + metrics.TotalFrameMs * 0.08;
        }
    }

    private float ComputeP95FrameMs()
    {
        if (_frameMsCount == 0) return 0f;
        Span<float> copy = stackalloc float[28];
        var n = _frameMsCount;
        for (var i = 0; i < n; i++) copy[i] = _frameMsHistory[i];
        copy[..n].Sort();
        var p95Idx = Math.Clamp((int)MathF.Floor((n - 1) * 0.95f), 0, n - 1);
        return copy[p95Idx];
    }

    private void SpawnRipple(float nx, float ny, float hueDeg)
    {
        _ripples[_nextRippleSlot] = new Shockwave
        {
            Active = true,
            OriginX = nx,
            OriginY = ny,
            AgeSec = 0f,
            HueDeg = hueDeg
        };
        _nextRippleSlot = (_nextRippleSlot + 1) % _ripples.Length;
    }

    private void UpdateShockwaves(float dt)
    {
        for (var i = 0; i < _ripples.Length; i++)
        {
            if (!_ripples[i].Active) continue;
            _ripples[i].AgeSec += dt;
            if (_ripples[i].AgeSec >= 1.6f)
            {
                _ripples[i].Active = false;
            }
        }
    }

    private void ResetMotionTransforms()
    {
        for (var i = 0; i < _motionTiles.Length; i++)
        {
            if (!_motionTiles[i].IsNone)
            {
                _pipeline.SetNodeTransform(_motionTiles[i], null);
                if (_arena is not null && _arena.IsAlive(_motionTiles[i]))
                {
                    ref var vs = ref _arena.GetVisualStyle(_motionTiles[i]);
                    vs.TranslateX = 0f;
                    vs.TranslateY = 0f;
                    vs.Opacity = 1f;
                }
            }
        }
    }

    private void ClearPipelineDecorations()
    {
        for (var i = 0; i < _motionTiles.Length; i++)
        {
            if (!_motionTiles[i].IsNone)
            {
                _pipeline.SetNodeTransform(_motionTiles[i], null);
                _pipeline.SetNodeBackgroundGradient(_motionTiles[i], null);
                _pipeline.SetNodeBoxShadows(_motionTiles[i], (IReadOnlyList<BoxShadowEffect>?)null);
            }
        }
        for (var i = 0; i < _springCards.Length; i++)
        {
            if (!_springCards[i].IsNone)
            {
                _pipeline.SetNodeBoxShadows(_springCards[i], (IReadOnlyList<BoxShadowEffect>?)null);
            }
            if (!_springBarFills[i].IsNone)
            {
                _pipeline.SetNodeBackgroundGradient(_springBarFills[i], null);
            }
        }
        for (var i = 0; i < _matrixCells.Length; i++)
        {
            if (!_matrixCells[i].IsNone)
            {
                _pipeline.SetNodeTransform(_matrixCells[i], null);
            }
        }
        if (!_kpiAnimDot.IsNone) _pipeline.SetNodeTransform(_kpiAnimDot, null);
    }

    private void ApplyElevationAndGradients(NodeArena arena, in ResolvedTheme theme)
    {
        var shadowColor = theme.Alias.Map.IsDark
            ? new ColorRgba(0, 0, 0, 120).Packed
            : new ColorRgba(15, 23, 42, 34).Packed;
        var cardShadow = new BoxShadowEffect(0f, 4f, 12f, 0f, shadowColor);

        for (var i = 0; i < _motionTiles.Length; i++)
        {
            if (IsAlive(arena, _motionTiles[i]))
            {
                _pipeline.SetNodeBoxShadow(_motionTiles[i], cardShadow);
            }
        }
        for (var i = 0; i < _springCards.Length; i++)
        {
            if (IsAlive(arena, _springCards[i]))
            {
                _pipeline.SetNodeBoxShadow(_springCards[i], cardShadow);
            }
        }
    }

    private void UpdateToggleButtonVisuals()
    {
        if (_arena is null) return;
        var arena = _arena;

        if (IsAlive(arena, _playBtnNode))
        {
            arena.SetText(_playBtnNode, _isPlaying ? "Pause" : "Resume");
            arena.ToggleClass(_playBtnNode, ClsBtnActive, _isPlaying);
            StyleResolver.ResolveNode(arena, _playBtnNode);
        }

        if (IsAlive(arena, _loadBtnNode))
        {
            var label = _loadTier switch
            {
                PerfLoadTier.Normal => "Load: Normal",
                PerfLoadTier.Ultra => "Load: Ultra",
                _ => "Load: Heavy"
            };
            arena.SetText(_loadBtnNode, label);
        }

        if (IsAlive(arena, _vsyncBtnNode))
        {
            arena.SetText(_vsyncBtnNode, _vsyncEnabled ? "VSync: ON" : "VSync: OFF");
            arena.ToggleClass(_vsyncBtnNode, ClsBtnActive, _vsyncEnabled);
            StyleResolver.ResolveNode(arena, _vsyncBtnNode);
        }

        UpdateCompactToggle(arena, _waveToggleBtn, _waveEnabled ? "Wave: ON" : "Wave: OFF", _waveEnabled);
        UpdateCompactToggle(arena, _spinToggleBtn, _spinCellsEnabled ? "Spin Cells: ON" : "Spin Cells: OFF", _spinCellsEnabled);
        UpdateCompactToggle(arena, _motionToggleBtn, _motionCardsEnabled ? "Motion: ON" : "Motion: OFF", _motionCardsEnabled);
        UpdateCompactToggle(arena, _eqToggleBtn, _equalizerEnabled ? "Equalizer: ON" : "Equalizer: OFF", _equalizerEnabled);
        UpdateCompactToggle(arena, _textToggleBtn, _liveTextEnabled ? "Live Text: ON" : "Live Text: OFF", _liveTextEnabled);
    }

    private static void UpdateCompactToggle(NodeArena arena, NodeId btn, string text, bool active)
    {
        if (btn.IsNone || !arena.IsAlive(btn)) return;
        arena.SetText(btn, text);
        arena.ToggleClass(btn, ClsBtnActive, active);
        StyleResolver.ResolveNode(arena, btn);
    }

    private void UpdateMatrixBadgeText()
    {
        if (_arena is null || !IsAlive(_arena, _matrixBadge)) return;
        var activeRipples = 0;
        for (var i = 0; i < _ripples.Length; i++)
        {
            if (_ripples[i].Active) activeRipples++;
        }
        _arena.SetText(_matrixBadge, FormattableString.Invariant($"{_matrixCols}x{_matrixRows} = {_matrixCells.Length} Cells · Ripples: {activeRipples}"));
    }

    private NodeId CreateKpiCard(
        NodeArena arena,
        NodeId parent,
        string name,
        string label,
        string initialValue,
        ColorRgba accent,
        out NodeId valueNode)
        => CreateKpiCard(arena, parent, name, label, initialValue, accent, out valueNode, out _);

    private NodeId CreateKpiCard(
        NodeArena arena,
        NodeId parent,
        string name,
        string label,
        string initialValue,
        ColorRgba accent,
        out NodeId valueNode,
        out NodeId headerRow)
    {
        var card = CreateNode(arena, ElementTag.Div, name, ClsCard);
        StyleResolver.SetInlineStyle(arena, card, new StyleDeclaration { FlexGrow = 1f, Gap = 4f });
        arena.AppendChild(parent, card);

        headerRow = CreateNode(arena, ElementTag.Div, $"{name}_Hdr", ClsRow);
        arena.AppendChild(card, headerRow);

        var lbl = CreateNode(arena, ElementTag.Text, $"{name}_Lbl", ClsMuted);
        StyleResolver.SetInlineStyle(arena, lbl, new StyleDeclaration { FlexGrow = 1f, FontSize = 10f });
        _pipeline.SetNodeTextStyle(lbl, new TextParagraphStyle { FontWeight = 700 });
        arena.SetText(lbl, label);
        arena.AppendChild(headerRow, lbl);

        valueNode = CreateNode(arena, ElementTag.Text, $"{name}_Val");
        StyleResolver.SetInlineStyle(arena, valueNode, new StyleDeclaration { Width = 88f, FontSize = 14.5f, Color = accent });
        ref var valExt = ref LayoutStyleTable.Edit(arena, valueNode);
        valExt.HasFlexShrink = true;
        valExt.FlexShrink = 0f;
        _pipeline.SetNodeTextStyle(valueNode, new TextParagraphStyle { FontWeight = 700, MaxLines = 1 });
        arena.SetText(valueNode, initialValue);
        arena.AppendChild(headerRow, valueNode);

        return card;
    }

    private static NodeId AddHeaderButton(NodeArena arena, NodeId parent, string name, string text, Action onClick, ushort extraClass = 0)
    {
        var btn = CreateNode(arena, ElementTag.Button, name, ClsBtn);
        if (extraClass != 0) arena.ToggleClass(btn, extraClass, true);
        arena.SetText(btn, text);
        arena.BindEvent(btn, EventKind.Click, onClick);
        arena.AppendChild(parent, btn);
        return btn;
    }

    private static NodeId AddCompactButton(NodeArena arena, NodeId parent, string name, string text, Action onClick, ushort extraClass = 0)
    {
        var btn = CreateNode(arena, ElementTag.Button, name, ClsBtn);
        if (extraClass != 0) arena.ToggleClass(btn, extraClass, true);
        StyleResolver.SetInlineStyle(arena, btn, new InlineStyleBuilder(new StyleDeclaration())
            .Height(24f)
            .Padding(3f, 8f)
            .FontSize(10.5f)
            .Declaration);
        arena.SetText(btn, text);
        arena.BindEvent(btn, EventKind.Click, onClick);
        arena.AppendChild(parent, btn);
        return btn;
    }

    private static NodeId CreateNode(NodeArena arena, ElementTag tag, string debugName, ushort classAtom = 0)
    {
        var node = arena.CreateNode(tag, debugName);
        StyleResolver.SetNodeScope(arena, node, StyleKey.ScopeId);
        if (classAtom != 0)
        {
            arena.ToggleClass(node, classAtom, true);
        }
        return node;
    }

    private static void ClearChildren(NodeArena arena, NodeId parent)
    {
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            var next = arena.GetTopology(child).NextSibling;
            arena.DestroySubtree(child);
            child = next;
        }
    }

    private static bool IsAlive(NodeArena arena, NodeId node) => !node.IsNone && arena.IsAlive(node);

    private static ResolvedStyleSheet BuildStyleSheet(in ResolvedTheme theme)
    {
        var a = theme.Alias;
        var isDark = a.Map.IsDark;

        var shellBg = isDark ? new ColorRgba(11, 15, 23, 255) : a.ColorBgLayout;
        var cardBg = isDark ? new ColorRgba(18, 24, 36, 255) : a.ColorBgContainer;
        var wellBg = isDark ? new ColorRgba(12, 16, 25, 255) : new ColorRgba(240, 244, 250, 255);
        var cardBorder = isDark ? new ColorRgba(40, 52, 74, 255) : a.ColorBorderSecondary;
        var btnBg = isDark ? new ColorRgba(27, 35, 50, 255) : a.ColorBgContainer;
        var btnHoverBg = isDark ? new ColorRgba(37, 50, 72, 255) : a.ColorPrimaryBg;
        var btnActiveBg = isDark ? new ColorRgba(21, 52, 89, 255) : a.ColorPrimaryBg;
        var feedBg = isDark ? new ColorRgba(14, 19, 30, 255) : new ColorRgba(246, 249, 253, 255);

        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(".pl-shell")
            .FlexColumn()
            .FlexGrow(1f)
            .Padding(10f)
            .Gap(8f)
            .Background(shellBg)
            .Color(a.ColorText)
            .FontSize(12f);

        css.Rule(".pl-header")
            .FlexRow()
            .Height(48f)
            .Padding(8f, 12f)
            .Gap(6f)
            .AlignCenter()
            .Background(cardBg)
            .Border(1f, cardBorder)
            .BorderRadius(8f);

        css.Rule(".pl-card")
            .FlexColumn()
            .Padding(9f)
            .Gap(5f)
            .Background(cardBg)
            .Border(1f, cardBorder)
            .BorderRadius(8f);

        css.Rule(".pl-well")
            .Background(wellBg)
            .Border(1f, cardBorder)
            .BorderRadius(6f);

        css.Rule(".pl-row")
            .FlexRow()
            .Gap(6f)
            .AlignCenter();

        css.Rule(".pl-title")
            .FontSize(14.5f)
            .Color(a.ColorText);

        css.Rule(".pl-card-title")
            .FontSize(12f)
            .Color(a.ColorText);

        css.Rule(".pl-muted")
            .FontSize(10.5f)
            .Color(a.ColorTextSecondary);

        css.Rule(".pl-btn")
            .Height(28f)
            .Padding(4f, 9f)
            .Background(btnBg)
            .Border(1f, cardBorder)
            .BorderRadius(5f)
            .Color(a.ColorText)
            .FontSize(11f);

        css.Rule(".pl-btn:hover")
            .Background(btnHoverBg)
            .BorderColor(a.ColorPrimary);

        css.Rule(".pl-btn.pl-btn-active")
            .Background(btnActiveBg)
            .BorderColor(a.ColorPrimary)
            .Color(isDark ? new ColorRgba(105, 177, 255, 255) : a.ColorPrimary);

        css.Rule(".pl-btn.pl-btn-primary")
            .Background(a.ColorPrimary)
            .BorderColor(a.ColorPrimary)
            .Color(ColorRgba.FromHex("#FFFFFF"));

        css.Rule(".pl-btn.pl-btn-primary:hover")
            .Background(a.ColorPrimaryHover)
            .BorderColor(a.ColorPrimaryHover);

        css.Rule(".pl-spring-card")
            .FlexColumn()
            .Height(62f)
            .Padding(8f, 10f)
            .Gap(6f)
            .Background(feedBg)
            .Border(1f, cardBorder)
            .BorderRadius(7f);

        css.Rule(".pl-feed-row")
            .FlexRow()
            .Height(30f)
            .Padding(4f, 8f)
            .Gap(6f)
            .AlignCenter()
            .Background(feedBg)
            .Border(1f, cardBorder)
            .BorderRadius(5f);

        css.Rule(".pl-footer")
            .FlexRow()
            .Height(28f)
            .Padding(4f, 10f)
            .Gap(8f)
            .AlignCenter()
            .Background(cardBg)
            .Border(1f, cardBorder)
            .BorderRadius(6f);

        return css.Build();
    }

    private static ColorRgba HslToRgba(float hueDeg, float s, float l, byte alpha)
    {
        var h = ((hueDeg % 360f) + 360f) % 360f / 60f;
        var c = (1f - MathF.Abs(2f * l - 1f)) * s;
        var x = c * (1f - MathF.Abs(h % 2f - 1f));
        float r1, g1, b1;
        if (h < 1f) { r1 = c; g1 = x; b1 = 0f; }
        else if (h < 2f) { r1 = x; g1 = c; b1 = 0f; }
        else if (h < 3f) { r1 = 0f; g1 = c; b1 = x; }
        else if (h < 4f) { r1 = 0f; g1 = x; b1 = c; }
        else if (h < 5f) { r1 = x; g1 = 0f; b1 = c; }
        else { r1 = c; g1 = 0f; b1 = x; }

        var m = l - c * 0.5f;
        return new ColorRgba(
            (byte)Math.Clamp(MathF.Round((r1 + m) * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round((g1 + m) * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round((b1 + m) * 255f), 0f, 255f),
            alpha);
    }

    private readonly struct InlineStyleBuilder(StyleDeclaration decl)
    {
        public StyleDeclaration Declaration { get; } = decl;
        public InlineStyleBuilder FlexRow() { Declaration.IsFlexRow = true; return this; }
        public InlineStyleBuilder FlexColumn() { Declaration.IsFlexRow = false; return this; }
        public InlineStyleBuilder FlexGrow(float v) { Declaration.FlexGrow = v; return this; }
        public InlineStyleBuilder Width(float v) { Declaration.Width = v; return this; }
        public InlineStyleBuilder Height(float v) { Declaration.Height = v; return this; }
        public InlineStyleBuilder Gap(float v) { Declaration.Gap = v; return this; }
        public InlineStyleBuilder Padding(float all) { Declaration.Padding = EdgeInsets.All(all); return this; }
        public InlineStyleBuilder Padding(float v, float h) { Declaration.Padding = new EdgeInsets(v, h, v, h); return this; }
        public InlineStyleBuilder BorderRadius(float r) { Declaration.BorderRadius = r; return this; }
        public InlineStyleBuilder Background(ColorRgba c) { Declaration.Background = c; return this; }
        public InlineStyleBuilder Color(ColorRgba c) { Declaration.Color = c; return this; }
        public InlineStyleBuilder FontSize(float px) { Declaration.FontSize = px; return this; }
        public InlineStyleBuilder Border(float width, ColorRgba color)
        {
            Declaration.Border = EdgeInsets.All(width);
            Declaration.BorderColor = color;
            return this;
        }
    }
}
