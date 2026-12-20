using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.Layout;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Desktop;

/// <summary>Grid element density tier for the interactive GPU Performance Lab.</summary>
public enum PerfLoadTier : byte
{
    Normal = 0, // 6x6 = 36 animated matrix cells
    Heavy = 1,  // 10x8 = 80 animated matrix cells
    Ultra = 2   // 16x10 = 160 animated matrix cells
}

/// <summary>
/// C# business logic, real AnimationController (@keyframes + CSS Transitions),
/// procedural RGBA image synthesis, and zero-allocation per-frame telemetry driver
/// paired with the declarative <c>PerfLabApp.wowui</c> template &amp; LESS stylesheet.
/// </summary>
public sealed partial class PerfLabApp
{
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

    private static readonly string[] TileGradients =
    [
        "linear-gradient(135deg, #1677FF, #13C2C2)",
        "linear-gradient(135deg, #722ED1, #EB2F96)",
        "linear-gradient(135deg, #52C41A, #13C2C2)",
        "linear-gradient(135deg, #FA8C16, #F5222D)",
        "linear-gradient(135deg, #2F54EB, #4096FF)",
        string.Empty // Tile 5 drives dynamic HSL solid color live
    ];

    private static readonly string[] SpringFillGradients =
    [
        "linear-gradient(90deg, #1677FF, #36CFC9)",
        "linear-gradient(90deg, #722ED1, #EB2F96)",
        "linear-gradient(90deg, #52C41A, #13C2C2)"
    ];

    private static readonly (string Name, ColorRgba CardBg, ColorRgba Border, ColorRgba BtnBg, float Radius)[] TransitionPalettes =
    [
        ("Ocean Blue", new ColorRgba(21, 52, 89, 255), new ColorRgba(22, 119, 255, 255), new ColorRgba(22, 119, 255, 255), 10f),
        ("Royal Violet", new ColorRgba(44, 24, 78, 255), new ColorRgba(146, 84, 222, 255), new ColorRgba(114, 46, 209, 255), 24f),
        ("Emerald Pulse", new ColorRgba(18, 60, 42, 255), new ColorRgba(82, 196, 26, 255), new ColorRgba(56, 158, 13, 255), 6f),
        ("Sunset Amber", new ColorRgba(72, 38, 16, 255), new ColorRgba(250, 140, 22, 255), new ColorRgba(212, 107, 8, 255), 18f)
    ];

    private static readonly ImageKey CompatEmblemKey = ImageKey.FromUri("wowui:compat:emblem");
    private static readonly string[] PercentStrings = CreatePercentStrings();

    private static string[] CreatePercentStrings()
    {
        var arr = new string[101];
        for (var i = 0; i < arr.Length; i++) arr[i] = string.Concat(i.ToString(CultureInfo.InvariantCulture), "%");
        return arr;
    }

    private struct Shockwave
    {
        public bool Active;
        public float OriginX;
        public float OriginY;
        public float AgeSec;
        public float HueDeg;
    }

    private NodeArena? _arena;
    private RenderFramePipeline? _pipeline;
    private AnimationController? _animations;
    private Func<double>? _rasterMsProvider;
    private Func<string>? _executionModeProvider;
    private Func<long>? _presentedFramesProvider;
    private Func<ResolvedTheme>? _themeProvider;
    private StyleSheetCache? _styleCache;

    // Frame timing & real wall-clock FPS ring buffer (512 slots supports accurate 0.5s window up to 1000+ FPS, zero alloc)
    private readonly long[] _frameTimestamps = new long[512];
    private int _frameTsWrite;
    private int _frameTsCount;
    private readonly float[] _frameMsHistory = new float[28];
    private int _frameMsWrite;
    private int _frameMsCount;
    private double _minFrameMs = double.MaxValue;
    private double _maxFrameMs;
    private double _emaFrameMs;
    private FramePaceMode _paceMode = FramePaceMode.Fps120;

    // Animation state
    private double _simTimeSec;
    private double _lastTransitionCycleSec;
    private int _transitionPaletteIdx;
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
    private PerfLoadTier _loadTier = PerfLoadTier.Heavy;
    private bool _staticKpiInitialized;
    private bool? _initializedTabBranch;
    private bool _keyframesRegistered;

    // Dynamically generated bar/cell/feed node pools (populated once per mount/load change)
    private readonly NodeId[] _fpsSparkBars = new NodeId[28];
    private readonly NodeId[] _stageSegs = new NodeId[5];
    private NodeId[] _matrixCells = [];
    private int _matrixCols;
    private int _matrixRows;
    private readonly Dictionary<uint, (int Row, int Col)> _cellLookup = new(192);
    private readonly NodeId[] _eqBars = new NodeId[16];
    private readonly NodeId[] _feedBadges = new NodeId[7];
    private readonly NodeId[] _feedFills = new NodeId[7];
    private readonly NodeId[] _feedMetrics = new NodeId[7];
    private readonly NodeId[] _miniScrollRows = new NodeId[6];

    // Host callbacks wired by Program.cs
    public Action? OnCycleTheme { get; set; }
    public Action? OnToggleF12 { get; set; }
    public Action? OnSwitchToBasicDemo { get; set; }
    public Action<FramePaceMode>? OnPaceModeChanged { get; set; }
    public Action? OnRequestThemeReapply { get; set; }
    public Action<bool>? OnTabChanged { get; set; }

    /// <summary>Current frame pacing mode (VSync / 120 Hz / 240 Hz / Uncapped).</summary>
    public FramePaceMode PaceMode => _paceMode;

    /// <summary>Current stress matrix density tier.</summary>
    public PerfLoadTier LoadTier => _loadTier;

    /// <summary>Most recent real wall-clock presented FPS computed over a 0.5s sliding window.</summary>
    public double LiveWallFps { get; private set; }

    /// <summary>Total animation frames ticked since mount.</summary>
    public int AnimationTicks => _animTickCount;

    /// <summary>Number of matrix cells currently mounted (0 when on Compat tab).</summary>
    public int MatrixCellCount => _matrixCells.Length;

    /// <summary>Number of active AnimationController animations + transitions.</summary>
    public int ActiveEngineAnimations => (_animations?.ActiveKeyframeCount ?? 0) + (_animations?.ActiveTransitionCount ?? 0);

    /// <summary>Attaches host rendering pipeline, telemetry providers, and AnimationController after mount.</summary>
    public void AttachRuntime(
        NodeArena arena,
        RenderFramePipeline pipeline,
        StyleSheetCache styleCache,
        Func<ResolvedTheme> themeProvider,
        Func<double> rasterMsProvider,
        Func<string> executionModeProvider,
        Func<long> presentedFramesProvider)
    {
        _arena = arena;
        _pipeline = pipeline;
        _styleCache = styleCache;
        _themeProvider = themeProvider;
        _rasterMsProvider = rasterMsProvider;
        _executionModeProvider = executionModeProvider;
        _presentedFramesProvider = presentedFramesProvider;

        _animations = new AnimationController { TransformSink = pipeline };
        _animations.AttachToArena(arena);
        RegisterKeyframes(_animations);

        _lastTickTimestamp = Stopwatch.GetTimestamp();
        _lastHudUpdateTimestamp = 0;
        _staticKpiInitialized = false;
        _initializedTabBranch = null;

        EnsureStaticKpiChildren(arena);
        EnsureActiveTabDecorations(arena);
    }

    public void SetF12Active(bool active) => IsF12Active.Value = active;

    public void SelectPerfTab() => SwitchLabTab(perfTab: true);

    public void SelectCompatTab() => SwitchLabTab(perfTab: false);

    public void ToggleLabTab() => SwitchLabTab(!IsPerfTab.Peek());

    public void SwitchLabTab(bool perfTab)
    {
        if (IsPerfTab.Peek() == perfTab && _initializedTabBranch == perfTab) return;
        IsPerfTab.Value = perfTab;
        if (_arena is not null)
        {
            ReactiveScheduler.Current.FlushFrame();
            if (_themeProvider is not null && _styleCache is not null)
            {
                ApplyTheme(_arena, _themeProvider(), _styleCache);
            }
            EnsureActiveTabDecorations(_arena);
            _arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
            _pipeline?.RequestFrame();
        }
        OnTabChanged?.Invoke(perfTab);
    }

    public void TogglePlaying()
    {
        var next = !IsPlaying.Peek();
        IsPlaying.Value = next;
        PlayLabel.Value = next ? "Pause" : "Resume";
        _lastTickTimestamp = Stopwatch.GetTimestamp();
        _pipeline?.RequestFrame();
    }

    public void CyclePaceMode()
    {
        var next = _paceMode switch
        {
            FramePaceMode.Fps120 => FramePaceMode.Fps240,
            FramePaceMode.Fps240 => FramePaceMode.Uncapped,
            FramePaceMode.Uncapped => FramePaceMode.VSync,
            _ => FramePaceMode.Fps120
        };
        SetPaceMode(next);
    }

    public void SetPaceMode(FramePaceMode mode)
    {
        _paceMode = mode;
        IsHighRefreshActive.Value = mode != FramePaceMode.VSync;
        PaceLabel.Value = mode switch
        {
            FramePaceMode.Fps120 => "120 Hz",
            FramePaceMode.Fps240 => "240 Hz",
            FramePaceMode.Uncapped => "FPS: Max",
            _ => "VSync"
        };
        OnPaceModeChanged?.Invoke(mode);
        _pipeline?.RequestFrame();
    }

    public void HandleCycleTheme() => OnCycleTheme?.Invoke();

    public void HandleToggleF12() => OnToggleF12?.Invoke();

    public void HandleSwitchToBasic() => OnSwitchToBasicDemo?.Invoke();

    public void CycleLoadTier() => SetLoadTier((PerfLoadTier)(((int)_loadTier + 1) % 3));

    public void SetLoadNormal() => SetLoadTier(PerfLoadTier.Normal);

    public void SetLoadHeavy() => SetLoadTier(PerfLoadTier.Heavy);

    public void SetLoadUltra() => SetLoadTier(PerfLoadTier.Ultra);

    public void SetLoadTier(PerfLoadTier tier)
    {
        _loadTier = tier;
        LoadLabel.Value = tier switch
        {
            PerfLoadTier.Normal => "Load: Normal",
            PerfLoadTier.Ultra => "Load: Ultra",
            _ => "Load: Heavy"
        };

        if (_arena is not null && IsPerfTab.Peek() && IsAlive(_arena, MatrixWellRef))
        {
            RebuildMatrixCells(_arena);
            UpdateMatrixBadgeText(_arena);
            _arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
            _pipeline?.RequestFrame();
        }
    }

    public void ToggleWave()
    {
        var next = !IsWaveEnabled.Peek();
        IsWaveEnabled.Value = next;
        WaveLabel.Value = next ? "Wave: ON" : "Wave: OFF";
        _pipeline?.RequestFrame();
    }

    public void ToggleSpinCells()
    {
        var next = !IsSpinCellsEnabled.Peek();
        IsSpinCellsEnabled.Value = next;
        SpinLabel.Value = next ? "Spin: ON" : "Spin: OFF";
        if (!next && _pipeline is not null)
        {
            for (var i = 0; i < _matrixCells.Length; i++)
            {
                if (!_matrixCells[i].IsNone) _pipeline.SetNodeTransform(_matrixCells[i], null);
            }
        }
        _pipeline?.RequestFrame();
    }

    public void ToggleMotion()
    {
        var next = !IsMotionEnabled.Peek();
        IsMotionEnabled.Value = next;
        MotionLabel.Value = next ? "Motion: ON" : "Motion: OFF";
        if (_arena is not null)
        {
            if (next)
            {
                StartPerfTileKeyframes(_arena);
            }
            else
            {
                StopPerfTileKeyframes(_arena);
            }
        }
        _pipeline?.RequestFrame();
    }

    public void ToggleEqualizer()
    {
        var next = !IsEqualizerEnabled.Peek();
        IsEqualizerEnabled.Value = next;
        EqLabel.Value = next ? "EQ: ON" : "EQ: OFF";
        _pipeline?.RequestFrame();
    }

    public void ToggleLiveText()
    {
        var next = !IsLiveTextEnabled.Peek();
        IsLiveTextEnabled.Value = next;
        LiveTextLabel.Value = next ? "Live Text: ON" : "Live Text: OFF";
        _pipeline?.RequestFrame();
    }

    public void TriggerCenterShockwave()
    {
        _clickHits++;
        SpawnRipple(0.5f, 0.5f, (float)((_simTimeSec * 90.0) % 360.0));
        _bassBoost = 1.0f;
        _pipeline?.RequestFrame();
    }

    public void TriggerBassBoost()
    {
        _bassBoost = 1.0f;
        _pipeline?.RequestFrame();
    }

    public void ClearRipples()
    {
        Array.Clear(_ripples);
        _pipeline?.RequestFrame();
    }

    public void ResetStats()
    {
        _minFrameMs = double.MaxValue;
        _maxFrameMs = 0;
        _hoverHits = 0;
        _clickHits = 0;
        Array.Clear(_ripples);
        _pipeline?.RequestFrame();
    }

    public void TriggerNextTransition()
    {
        if (_arena is null || _animations is null || !IsAlive(_arena, TransCardRef)) return;
        _transitionPaletteIdx = (_transitionPaletteIdx + 1) % TransitionPalettes.Length;
        var pal = TransitionPalettes[_transitionPaletteIdx];

        _animations.StartTransition(_arena, TransCardRef, AnimatableProperty.Background, pal.CardBg, 650f, CssEasing.MotionEaseInOut);
        _animations.StartTransition(_arena, TransCardRef, AnimatableProperty.BorderColor, pal.Border, 650f, CssEasing.MotionEaseInOut);
        _animations.StartTransition(_arena, TransCardRef, AnimatableProperty.BorderRadius, pal.Radius, 650f, CssEasing.MotionEaseOutBack);

        if (IsAlive(_arena, TransBtnRef))
        {
            _animations.StartTransition(_arena, TransBtnRef, AnimatableProperty.Background, pal.BtnBg, 650f, CssEasing.MotionEaseInOut);
        }

        TransitionStateLabel.Value = $"State #{_transitionPaletteIdx + 1} · {pal.Name} (PaintOnly)";
        _lastTransitionCycleSec = _simTimeSec;
        _pipeline?.RequestFrame();
    }

    public void ToggleZOrder()
    {
        var flipped = !IsZOrderFlipped.Peek();
        IsZOrderFlipped.Value = flipped;
        ZOrderLabel.Value = flipped ? "Z: 30 / 20 / 10 (Flipped)" : "Z: 10 / 20 / 30 (Default)";
        if (_arena is not null)
        {
            ReactiveScheduler.Current.FlushFrame();
            if (_themeProvider is not null && _styleCache is not null)
            {
                ApplyTheme(_arena, _themeProvider(), _styleCache);
            }
            _arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        _pipeline?.RequestFrame();
    }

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

    /// <summary>Advances live animations, AnimationController keyframes/transitions, and wall-clock FPS telemetry.</summary>
    public void TickAnimation(in FrameMetrics lastMetrics, DevToolsAgent? devTools = null)
    {
        if (_arena is null || _pipeline is null || RootNode.IsNone || !_arena.IsAlive(RootNode)) return;
        var arena = _arena;
        var now = Stopwatch.GetTimestamp();

        RecordFrameSample(now, in lastMetrics);

        var dt = _lastTickTimestamp == 0 ? 1.0 / 60.0 : (now - _lastTickTimestamp) / (double)Stopwatch.Frequency;
        _lastTickTimestamp = now;
        dt = Math.Clamp(dt, 0.001, 0.05);

        EnsureStaticKpiChildren(arena);
        if (_initializedTabBranch != IsPerfTab.Peek())
        {
            EnsureActiveTabDecorations(arena);
        }

        if (IsPlaying.Peek())
        {
            _simTimeSec += dt;
            _animTickCount++;
            _bassBoost = MathF.Max(0f, _bassBoost - (float)dt * 1.8f);

            // Advance real AnimationController (@keyframes + CSS Transitions) deterministically with frame dt!
            _animations?.Advance(arena, dt * 1000.0, _pipeline);

            if (IsPerfTab.Peek())
            {
                UpdateShockwaves((float)dt);
                AnimatePerfExtras(arena);
                AnimateStressMatrix(arena);
                AnimateEqualizer(arena);
                AnimateWorkerFeed(arena);
            }
            else
            {
                AnimateCompatCards(arena);
            }

            AnimateKpiVisuals(arena);
        }

        if (_lastHudUpdateTimestamp == 0 || (now - _lastHudUpdateTimestamp) * 1000.0 / Stopwatch.Frequency >= 165.0)
        {
            _lastHudUpdateTimestamp = now;
            UpdateHudText(arena, in lastMetrics, devTools);
        }
    }

    protected override void OnUnmounting()
    {
        if (_pipeline is not null)
        {
            if (ReferenceEquals(_pipeline.Animations, _animations))
            {
                _pipeline.Animations = null;
            }
            ClearAllPipelineDecorations();
        }
        _animations?.Clear();
        _cellLookup.Clear();
        _matrixCells = [];
        _initializedTabBranch = null;
        _staticKpiInitialized = false;
        _arena = null;
        base.OnUnmounting();
    }

    private void RegisterKeyframes(AnimationController controller)
    {
        if (_keyframesRegistered) return;
        _keyframesRegistered = true;

        // Tab 1: Real @keyframes for GPU Compositor Transform tiles
        controller.Registry.Register(new KeyframeAnimation(
            "pl-spin",
            [
                new KeyframeStop(0f) { RotationDeg = 0f },
                new KeyframeStop(1f) { RotationDeg = 360f }
            ]));

        controller.Registry.Register(new KeyframeAnimation(
            "pl-orbit-scale",
            [
                new KeyframeStop(0f) { ScaleX = 0.86f, ScaleY = 0.86f, RotationDeg = 0f },
                new KeyframeStop(0.5f) { ScaleX = 1.08f, ScaleY = 1.08f, RotationDeg = -180f },
                new KeyframeStop(1f) { ScaleX = 0.86f, ScaleY = 0.86f, RotationDeg = -360f }
            ]));

        controller.Registry.Register(new KeyframeAnimation(
            "pl-tilt-slide",
            [
                new KeyframeStop(0f) { TranslateX = -8f, RotationDeg = -15f },
                new KeyframeStop(0.5f) { TranslateX = 8f, RotationDeg = 15f },
                new KeyframeStop(1f) { TranslateX = -8f, RotationDeg = -15f }
            ]));

        controller.Registry.Register(new KeyframeAnimation(
            "pl-pulse-alpha",
            [
                new KeyframeStop(0f) { Opacity = 0.30f, ScaleX = 0.90f, ScaleY = 0.90f },
                new KeyframeStop(0.5f) { Opacity = 1.00f, ScaleX = 1.06f, ScaleY = 1.06f },
                new KeyframeStop(1f) { Opacity = 0.30f, ScaleX = 0.90f, ScaleY = 0.90f }
            ]));

        controller.Registry.Register(new KeyframeAnimation(
            "pl-morph-radius",
            [
                new KeyframeStop(0f) { BorderRadius = 4f, TranslateY = -4f },
                new KeyframeStop(0.5f) { BorderRadius = 24f, TranslateY = 4f },
                new KeyframeStop(1f) { BorderRadius = 4f, TranslateY = -4f }
            ]));

        // Tab 2: Easing curve race keyframe (0px -> 148px horizontal track)
        controller.Registry.Register(new KeyframeAnimation(
            "pl-ease-race",
            [
                new KeyframeStop(0f) { TranslateX = 0f },
                new KeyframeStop(1f) { TranslateX = 148f }
            ]));

        // Tab 2: SaveLayer group opacity fade (verifying unclipped outer shadow + overlap)
        controller.Registry.Register(new KeyframeAnimation(
            "pl-savelayer-fade",
            [
                new KeyframeStop(0f) { Opacity = 0.25f, ScaleX = 0.96f, ScaleY = 0.96f },
                new KeyframeStop(1f) { Opacity = 1.00f, ScaleX = 1.03f, ScaleY = 1.03f }
            ]));

        // Tab 2: Radial breathing + Inset morph
        controller.Registry.Register(new KeyframeAnimation(
            "pl-radial-breath",
            [
                new KeyframeStop(0f) { ScaleX = 0.88f, ScaleY = 0.88f, RotationDeg = -8f },
                new KeyframeStop(1f) { ScaleX = 1.08f, ScaleY = 1.08f, RotationDeg = 8f }
            ]));

        controller.Registry.Register(new KeyframeAnimation(
            "pl-inset-morph",
            [
                new KeyframeStop(0f) { BorderRadius = 4f },
                new KeyframeStop(1f) { BorderRadius = 32f }
            ]));

        // Tab 2: Decoded Image spin + scale + opacity
        controller.Registry.Register(new KeyframeAnimation(
            "pl-img-combo",
            [
                new KeyframeStop(0f) { RotationDeg = 0f, ScaleX = 0.90f, ScaleY = 0.90f, Opacity = 0.55f },
                new KeyframeStop(0.5f) { RotationDeg = 180f, ScaleX = 1.08f, ScaleY = 1.08f, Opacity = 1.0f },
                new KeyframeStop(1f) { RotationDeg = 360f, ScaleX = 0.90f, ScaleY = 0.90f, Opacity = 0.55f }
            ]));
    }

    private void EnsureStaticKpiChildren(NodeArena arena)
    {
        if (_staticKpiInitialized || _pipeline is null) return;
        if (!IsAlive(arena, SparkWellRef) || !IsAlive(arena, StageTrackRef)) return;

        if (IsAlive(arena, HeaderRef))
        {
            arena.SetBoundaries(HeaderRef, NodeBoundaryFlags.RepaintBoundary);
        }

        // Prevent KPI header values from wrapping onto two lines
        NodeId[] singleLineValues = [KpiFpsValRef, KpiPipeValRef, KpiAnimValRef, KpiMemValRef];
        for (var i = 0; i < singleLineValues.Length; i++)
        {
            if (IsAlive(arena, singleLineValues[i]))
            {
                _pipeline.SetNodeTextStyle(singleLineValues[i], new TextParagraphStyle { FontWeight = 700, MaxLines = 1 });
            }
        }

        // 28 FPS sparkline bars
        ClearChildren(arena, SparkWellRef);
        for (var i = 0; i < _fpsSparkBars.Length; i++)
        {
            var bar = arena.CreateNode(ElementTag.Div, $"FpsSpark_{i}");
            StyleResolver.SetInlineStyle(arena, bar, new StyleDeclaration
            {
                FlexGrow = 1f,
                Height = 6f,
                BorderRadius = 2f,
                Background = new ColorRgba(54, 207, 201, 220)
            });
            arena.AppendChild(SparkWellRef, bar);
            _fpsSparkBars[i] = bar;
        }

        // 5 pipeline stage segments
        ClearChildren(arena, StageTrackRef);
        ColorRgba[] segColors =
        [
            new(146, 84, 222, 255),
            new(250, 173, 20, 255),
            new(64, 150, 255, 255),
            new(82, 196, 26, 255),
            new(247, 89, 171, 255)
        ];
        for (var i = 0; i < _stageSegs.Length; i++)
        {
            var seg = arena.CreateNode(ElementTag.Div, $"StageSeg_{i}");
            StyleResolver.SetInlineStyle(arena, seg, new StyleDeclaration
            {
                Width = 28f,
                Height = 10f,
                BorderRadius = 2f,
                Background = segColors[i]
            });
            arena.AppendChild(StageTrackRef, seg);
            _stageSegs[i] = seg;
        }

        _staticKpiInitialized = true;
    }

    private void EnsureActiveTabDecorations(NodeArena arena)
    {
        if (_pipeline is null || _animations is null) return;
        var perfTab = IsPerfTab.Peek();
        _animations.Clear();
        _cellLookup.Clear();
        _matrixCells = [];

        if (perfTab)
        {
            InitializePerfTab(arena);
        }
        else
        {
            InitializeCompatTab(arena);
        }

        _initializedTabBranch = perfTab;
    }

    private void InitializePerfTab(NodeArena arena)
    {
        if (_pipeline is null) return;

        // Motion tiles: RepaintBoundary ONLY on pure compositor-animated tiles (0..3 -> ~100% RB cache hit rate!)
        // Tiles 4 (morph radius) & 5 (live HSL) repaint every frame so direct draw avoids wasted nested DisplayList builds.
        NodeId[] tiles = [Tile0Ref, Tile1Ref, Tile2Ref, Tile3Ref, Tile4Ref, Tile5Ref];
        for (var i = 0; i < tiles.Length; i++)
        {
            if (!IsAlive(arena, tiles[i])) continue;
            if (i <= 3)
            {
                arena.SetBoundaries(tiles[i], NodeBoundaryFlags.RepaintBoundary);
            }
            if (!string.IsNullOrEmpty(TileGradients[i]))
            {
                _pipeline.SetNodeBackgroundGradient(tiles[i], GradientBrush.Parse(TileGradients[i]));
            }
        }
        if (IsMotionEnabled.Peek()) StartPerfTileKeyframes(arena);

        // Spring pipeline cards: gradient fills + single-line % (no RepaintBoundary since inner progress bar resizes each frame)
        NodeId[] springFills = [SpringFill0Ref, SpringFill1Ref, SpringFill2Ref];
        NodeId[] springPcts = [SpringPct0Ref, SpringPct1Ref, SpringPct2Ref];
        for (var i = 0; i < 3; i++)
        {
            if (IsAlive(arena, springFills[i])) _pipeline.SetNodeBackgroundGradient(springFills[i], GradientBrush.Parse(SpringFillGradients[i]));
            if (IsAlive(arena, springPcts[i])) _pipeline.SetNodeTextStyle(springPcts[i], new TextParagraphStyle { FontWeight = 700, MaxLines = 1 });
        }

        // Dynamic stress matrix
        if (IsAlive(arena, MatrixWellRef))
        {
            RebuildMatrixCells(arena);
            UpdateMatrixBadgeText(arena);
        }

        // 16-band equalizer bars
        if (IsAlive(arena, EqWellRef))
        {
            ClearChildren(arena, EqWellRef);
            for (var i = 0; i < _eqBars.Length; i++)
            {
                var bar = arena.CreateNode(ElementTag.Div, $"EqBar_{i}");
                StyleResolver.SetInlineStyle(arena, bar, new StyleDeclaration
                {
                    FlexGrow = 1f,
                    Height = 24f,
                    BorderRadius = 3f,
                    Background = new ColorRgba(54, 207, 201, 255)
                });
                arena.AppendChild(EqWellRef, bar);
                _eqBars[i] = bar;
            }
        }

        // 7-row live worker feed
        if (IsAlive(arena, FeedListRef))
        {
            ClearChildren(arena, FeedListRef);
            var isDark = _themeProvider?.Invoke().Alias.Map.IsDark ?? true;
            var rowBg = isDark ? new ColorRgba(14, 19, 30, 255) : new ColorRgba(246, 249, 253, 255);
            var rowBorder = isDark ? new ColorRgba(40, 52, 74, 255) : new ColorRgba(217, 224, 234, 255);
            var txtCol = isDark ? new ColorRgba(236, 242, 252, 255) : new ColorRgba(31, 35, 41, 255);
            var subCol = isDark ? new ColorRgba(158, 172, 194, 255) : new ColorRgba(100, 110, 125, 255);

            for (var i = 0; i < WorkerNames.Length; i++)
            {
                var row = arena.CreateNode(ElementTag.Div, $"FeedRow_{i}");
                StyleResolver.SetInlineStyle(arena, row, new StyleDeclaration
                {
                    IsFlexRow = true,
                    Height = 30f,
                    Padding = new EdgeInsets(4f, 8f, 4f, 8f),
                    Gap = 6f,
                    AlignItems = (byte)AlignItems.Center,
                    Background = rowBg,
                    Border = EdgeInsets.All(1f),
                    BorderColor = rowBorder,
                    BorderRadius = 5f
                });
                arena.AppendChild(FeedListRef, row);

                var badge = arena.CreateNode(ElementTag.Text, $"FeedBadge_{i}");
                StyleResolver.SetInlineStyle(arena, badge, new StyleDeclaration
                {
                    Width = 42f,
                    Height = 18f,
                    Padding = new EdgeInsets(2f, 5f, 2f, 5f),
                    BorderRadius = 4f,
                    Background = new ColorRgba(22, 66, 44, 255),
                    Color = new ColorRgba(115, 209, 61, 255),
                    FontSize = 9.5f
                });
                _pipeline.SetNodeTextStyle(badge, new TextParagraphStyle { FontWeight = 700, MaxLines = 1 });
                arena.SetText(badge, "RUN");
                arena.AppendChild(row, badge);
                _feedBadges[i] = badge;

                var name = arena.CreateNode(ElementTag.Text, $"FeedName_{i}");
                StyleResolver.SetInlineStyle(arena, name, new StyleDeclaration { Width = 86f, FontSize = 11f, Color = txtCol });
                _pipeline.SetNodeTextStyle(name, new TextParagraphStyle { FontWeight = 600, MaxLines = 1 });
                arena.SetText(name, WorkerNames[i]);
                arena.AppendChild(row, name);

                var track = arena.CreateNode(ElementTag.Div, $"FeedTrack_{i}");
                StyleResolver.SetInlineStyle(arena, track, new StyleDeclaration
                {
                    IsFlexRow = true,
                    FlexGrow = 1f,
                    Height = 8f,
                    Padding = EdgeInsets.All(1f),
                    BorderRadius = 4f,
                    Background = isDark ? new ColorRgba(10, 14, 22, 255) : new ColorRgba(228, 234, 244, 255)
                });
                arena.AppendChild(row, track);

                var fill = arena.CreateNode(ElementTag.Div, $"FeedFill_{i}");
                StyleResolver.SetInlineStyle(arena, fill, new StyleDeclaration
                {
                    Width = 50f,
                    Height = 6f,
                    BorderRadius = 3f,
                    Background = new ColorRgba(64, 150, 255, 255)
                });
                arena.AppendChild(track, fill);
                _feedFills[i] = fill;

                var metric = arena.CreateNode(ElementTag.Text, $"FeedMetric_{i}");
                StyleResolver.SetInlineStyle(arena, metric, new StyleDeclaration { Width = 54f, FontSize = 10.5f, Color = subCol });
                _pipeline.SetNodeTextStyle(metric, new TextParagraphStyle { MaxLines = 1 });
                arena.SetText(metric, "0.42ms");
                arena.AppendChild(row, metric);
                _feedMetrics[i] = metric;
            }
        }
    }

    private void InitializeCompatTab(NodeArena arena)
    {
        if (_pipeline is null || _animations is null) return;

        // 1. Start 6 real AnimationController @keyframes easing runners simultaneously!
        NodeId[] runners = [EaseRunner0Ref, EaseRunner1Ref, EaseRunner2Ref, EaseRunner3Ref, EaseRunner4Ref, EaseRunner5Ref];
        CssEasing[] easings =
        [
            CssEasing.Linear,
            CssEasing.EaseInOut,
            CssEasing.MotionEaseOutBack,
            CssEasing.MotionEaseInBack,
            CssEasing.MotionEaseOutCirc,
            CssEasing.Steps(5)
        ];
        for (var i = 0; i < runners.Length; i++)
        {
            if (IsAlive(arena, runners[i]))
            {
                _animations.StartAnimation(
                    arena,
                    runners[i],
                    new AnimationSpec(
                        "pl-ease-race",
                        durationMs: 1600f,
                        easing: easings[i],
                        iterationCount: float.PositiveInfinity,
                        direction: AnimationDirection.Alternate));
            }
        }

        // 2. SaveLayer Group Opacity + Outer Shadow + Overlapping Children
        if (IsAlive(arena, SaveLayerBoxRef))
        {
            _animations.StartAnimation(
                arena,
                SaveLayerBoxRef,
                new AnimationSpec(
                    "pl-savelayer-fade",
                    durationMs: 1500f,
                    easing: CssEasing.EaseInOut,
                    iterationCount: float.PositiveInfinity,
                    direction: AnimationDirection.Alternate));
        }

        // 3. Rounded Clip (Intersect) + Rotating Gradient Ribbon + Sliding Orb
        if (IsAlive(arena, ClipBoxRef))
        {
            _pipeline.SetNodeClip(ClipBoxRef, enabled: true, radius: 24f, ClipOperation.Intersect);
        }
        if (IsAlive(arena, ClipSpinBarRef))
        {
            _pipeline.SetNodeBackgroundGradient(ClipSpinBarRef, GradientBrush.Parse("linear-gradient(90deg, #722ED1, #EB2F96, #13C2C2)"));
        }

        // 4. Radial Gradient + Outer Glow & Repeating-Linear Gradient + Inset Shadow + Morph
        if (IsAlive(arena, RadialBoxRef))
        {
            _pipeline.SetNodeBackgroundGradient(RadialBoxRef, GradientBrush.Parse("radial-gradient(circle, #69B1FF, #1677FF, #002C8C)"));
            _animations.StartAnimation(
                arena,
                RadialBoxRef,
                new AnimationSpec("pl-radial-breath", durationMs: 1400f, easing: CssEasing.MotionEaseInOut, iterationCount: float.PositiveInfinity, direction: AnimationDirection.Alternate));
        }
        if (IsAlive(arena, InsetBoxRef))
        {
            _pipeline.SetNodeBackgroundGradient(InsetBoxRef, GradientBrush.Parse("repeating-linear-gradient(45deg, #1F2B44 0%, #2B3D63 20%, #1677FF 20%, #13C2C2 40%)"));
            _animations.StartAnimation(
                arena,
                InsetBoxRef,
                new AnimationSpec("pl-inset-morph", durationMs: 1600f, easing: CssEasing.EaseInOut, iterationCount: float.PositiveInfinity, direction: AnimationDirection.Alternate));
        }

        // 5. Decoded RGBA Image Texture + Rounded Clip + Rotate + Scale + Opacity + Shadow
        if (IsAlive(arena, CompatImgRef))
        {
            var emblem = CreateProceduralEmblemImage(128, 128);
            _pipeline.SetNodeImage(CompatImgRef, CompatEmblemKey, emblem, ImageFit.Cover, ImageSampling.Linear);
            _animations.StartAnimation(
                arena,
                CompatImgRef,
                new AnimationSpec("pl-img-combo", durationMs: 3600f, easing: CssEasing.Linear, iterationCount: float.PositiveInfinity));
        }

        // 6. Trigger initial CSS Transition palette smoothly
        _transitionPaletteIdx = 0;
        _lastTransitionCycleSec = _simTimeSec;
        if (IsAlive(arena, TransCardRef))
        {
            TransitionStateLabel.Value = "State #1 · Ocean Blue (PaintOnly)";
        }

        // 8. Rich Multi-Span Typography + Dynamic Ellipsis + Clipped ScrollView rows
        if (IsAlive(arena, RichTextRef))
        {
            _pipeline.SetNodeTextStyle(RichTextRef, new TextParagraphStyle
            {
                MaxLines = 1,
                Ellipsis = "…",
                Spans =
                [
                    new TextSpanRun("Vulkan ", ColorRgba.FromHex("#69B1FF").Packed, 11.5f, 700),
                    new TextSpanRun("Impeller ", ColorRgba.FromHex("#95DE64").Packed, 11.5f, 700),
                    new TextSpanRun("Multi-Span ", ColorRgba.FromHex("#FFD666").Packed, 11.5f, 600),
                    new TextSpanRun("Dynamic Ellipsis Truncation Demo", ColorRgba.FromHex("#FF85C0").Packed, 11.5f, 400)
                ]
            });
        }

        if (IsAlive(arena, MiniScrollRef))
        {
            ClearChildren(arena, MiniScrollRef);
            ColorRgba[] rowColors =
            [
                new(22, 119, 255, 55),
                new(114, 46, 209, 55),
                new(19, 194, 194, 55),
                new(82, 196, 26, 55),
                new(250, 140, 22, 55),
                new(235, 47, 150, 55)
            ];
            string[] rowLabels =
            [
                "Scroll Row #1 · Clipped RRect",
                "Scroll Row #2 · Overflow Hidden",
                "Scroll Row #3 · Smooth Translate",
                "Scroll Row #4 · AntD Token Bg",
                "Scroll Row #5 · Zero Leak Pool",
                "Scroll Row #6 · Bottom Clipped"
            ];
            for (var i = 0; i < _miniScrollRows.Length; i++)
            {
                var r = arena.CreateNode(ElementTag.Div, $"MiniScrollRow_{i}");
                StyleResolver.SetInlineStyle(arena, r, new StyleDeclaration
                {
                    Height = 22f,
                    Padding = new EdgeInsets(3f, 8f, 3f, 8f),
                    BorderRadius = 4f,
                    Background = rowColors[i],
                    Color = ColorRgba.FromHex("#E6F4FF"),
                    FontSize = 10.5f
                });
                ref var rExt = ref LayoutStyleTable.Edit(arena, r);
                rExt.HasFlexShrink = true;
                rExt.FlexShrink = 0f;
                arena.SetText(r, rowLabels[i]);
                arena.AppendChild(MiniScrollRef, r);
                _miniScrollRows[i] = r;
            }
        }
    }

    private void StartPerfTileKeyframes(NodeArena arena)
    {
        if (_animations is null) return;
        if (IsAlive(arena, Tile0Ref)) _animations.StartAnimation(arena, Tile0Ref, new AnimationSpec("pl-spin", durationMs: 2800f, easing: CssEasing.Linear, iterationCount: float.PositiveInfinity));
        if (IsAlive(arena, Tile1Ref)) _animations.StartAnimation(arena, Tile1Ref, new AnimationSpec("pl-orbit-scale", durationMs: 2400f, easing: CssEasing.MotionEaseOutBack, iterationCount: float.PositiveInfinity));
        if (IsAlive(arena, Tile2Ref)) _animations.StartAnimation(arena, Tile2Ref, new AnimationSpec("pl-tilt-slide", durationMs: 1800f, easing: CssEasing.EaseInOut, iterationCount: float.PositiveInfinity));
        if (IsAlive(arena, Tile3Ref)) _animations.StartAnimation(arena, Tile3Ref, new AnimationSpec("pl-pulse-alpha", durationMs: 1500f, easing: CssEasing.EaseInOut, iterationCount: float.PositiveInfinity));
        if (IsAlive(arena, Tile4Ref)) _animations.StartAnimation(arena, Tile4Ref, new AnimationSpec("pl-morph-radius", durationMs: 1700f, easing: CssEasing.MotionEaseInOut, iterationCount: float.PositiveInfinity));
    }

    private void StopPerfTileKeyframes(NodeArena arena)
    {
        if (_animations is null) return;
        NodeId[] tiles = [Tile0Ref, Tile1Ref, Tile2Ref, Tile3Ref, Tile4Ref, Tile5Ref];
        for (var i = 0; i < tiles.Length; i++)
        {
            if (IsAlive(arena, tiles[i]))
            {
                _animations.CancelAll(tiles[i]);
                StyleResolver.SetCompositorTransform(arena, tiles[i], NodeCompositorTransform.Identity);
                ref var vs = ref arena.GetVisualStyle(tiles[i]);
                vs.TranslateX = 0f;
                vs.TranslateY = 0f;
                vs.Opacity = 1f;
                arena.MarkDirty(tiles[i], DirtyFlags.Compositor | DirtyFlags.Paint);
            }
        }
    }

    private void AnimatePerfExtras(NodeArena arena)
    {
        var t = (float)_simTimeSec;

        // Tile 5 live full-spectrum HSL color shift
        if (IsMotionEnabled.Peek() && IsAlive(arena, Tile5Ref))
        {
            ref var vs = ref arena.GetVisualStyle(Tile5Ref);
            vs.BackgroundRgba = HslToRgba((t * 75f) % 360f, 0.78f, 0.46f, 255).Packed;
            vs.TranslateY = MathF.Sin(t * 4.2f) * 4f;
            arena.MarkDirty(Tile5Ref, DirtyFlags.Paint | DirtyFlags.Compositor);
        }

        // Levitating spring cards & animated progress fills (stackalloc ReadOnlySpan = 0 heap allocation)
        ReadOnlySpan<NodeId> cards = [SpringCard0Ref, SpringCard1Ref, SpringCard2Ref];
        ReadOnlySpan<NodeId> fills = [SpringFill0Ref, SpringFill1Ref, SpringFill2Ref];
        for (var i = 0; i < 3; i++)
        {
            if (IsAlive(arena, cards[i]))
            {
                ref var vs = ref arena.GetVisualStyle(cards[i]);
                vs.TranslateY = IsMotionEnabled.Peek() ? MathF.Sin(t * (2.2f + i * 0.55f) + i * 1.9f) * 3.5f : 0f;
                arena.MarkDirty(cards[i], DirtyFlags.Compositor);
            }
            if (IsAlive(arena, fills[i]))
            {
                var ratio = 0.15f + 0.85f * (0.5f + 0.5f * MathF.Sin(t * (1.3f + i * 0.45f) + i * 2.1f));
                ref var spec = ref arena.GetLayoutSpec(fills[i]);
                spec.HasExplicitWidth = true;
                spec.Width = 24f + ratio * 252f;
                arena.MarkDirty(fills[i], DirtyFlags.Layout | DirtyFlags.Paint);
            }
        }
    }

    private void AnimateCompatCards(NodeArena arena)
    {
        if (_pipeline is null) return;
        var t = (float)_simTimeSec;

        // Card 3: Rotate ribbon & bounce orb inside rounded clipped container
        if (IsAlive(arena, ClipSpinBarRef))
        {
            _pipeline.SetNodeTransform(ClipSpinBarRef, Matrix3x2.CreateRotation(t * 1.35f));
        }
        if (IsAlive(arena, ClipOrbRef))
        {
            ref var ovs = ref arena.GetVisualStyle(ClipOrbRef);
            ovs.TranslateX = MathF.Sin(t * 2.4f) * 86f;
            ovs.TranslateY = MathF.Cos(t * 1.9f) * 44f;
            arena.MarkDirty(ClipOrbRef, DirtyFlags.Compositor);
        }

        // Card 6: Auto-cycle PaintOnly CSS Transitions every 1.6s
        if (_simTimeSec - _lastTransitionCycleSec >= 1.6)
        {
            TriggerNextTransition();
        }

        // Card 7: Overlapping z-index cards crossing over each other smoothly
        if (IsAlive(arena, ZCardARef))
        {
            ref var vs = ref arena.GetVisualStyle(ZCardARef);
            vs.TranslateX = MathF.Sin(t * 1.8f) * 44f;
            arena.MarkDirty(ZCardARef, DirtyFlags.Compositor);
        }
        if (IsAlive(arena, ZCardBRef))
        {
            ref var vs = ref arena.GetVisualStyle(ZCardBRef);
            vs.TranslateY = MathF.Cos(t * 2.1f) * 20f;
            arena.MarkDirty(ZCardBRef, DirtyFlags.Compositor);
        }
        if (IsAlive(arena, ZCardCRef))
        {
            ref var vs = ref arena.GetVisualStyle(ZCardCRef);
            vs.TranslateX = -MathF.Sin(t * 1.8f) * 44f;
            arena.MarkDirty(ZCardCRef, DirtyFlags.Compositor);
        }

        // Card 8: Dynamic width breathing for rich multi-span ellipsis + smooth scroll offset oscillation
        if (IsAlive(arena, EllipsisBoxRef))
        {
            var breath = 0.5f + 0.5f * MathF.Sin(t * 1.6f);
            ref var spec = ref arena.GetLayoutSpec(EllipsisBoxRef);
            spec.HasExplicitWidth = true;
            spec.Width = 115f + breath * 145f;
            arena.MarkDirty(EllipsisBoxRef, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        if (IsAlive(arena, MiniScrollRef))
        {
            _ = LayoutStyleTable.SetScrollOffset(arena, MiniScrollRef, 0f, (0.5f + 0.5f * MathF.Sin(t * 1.4f)) * 46f);
        }
    }

    private void RebuildMatrixCells(NodeArena arena)
    {
        if (_pipeline is null) return;
        for (var i = 0; i < _matrixCells.Length; i++)
        {
            if (!_matrixCells[i].IsNone) _pipeline.SetNodeTransform(_matrixCells[i], null);
        }
        _cellLookup.Clear();
        ClearChildren(arena, MatrixWellRef);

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
            var rowNode = arena.CreateNode(ElementTag.Div, $"MatrixRow_{r}");
            StyleResolver.SetInlineStyle(arena, rowNode, new StyleDeclaration
            {
                IsFlexRow = true,
                FlexGrow = 1f,
                Gap = gap,
                AlignItems = (byte)AlignItems.Stretch
            });
            arena.AppendChild(MatrixWellRef, rowNode);

            for (var c = 0; c < _matrixCols; c++)
            {
                var cell = arena.CreateNode(ElementTag.Button, $"Cell_{r}_{c}");
                StyleResolver.SetInlineStyle(arena, cell, new StyleDeclaration
                {
                    FlexGrow = 1f,
                    BorderRadius = baseRadius,
                    Background = new ColorRgba(30, 90, 160, 255),
                    Border = EdgeInsets.All(1f),
                    BorderColor = new ColorRgba(255, 255, 255, 36)
                });

                var capturedR = r;
                var capturedC = c;
                arena.BindEvent(cell, EventKind.Click, () =>
                {
                    _clickHits++;
                    var nx = _matrixCols > 1 ? (float)capturedC / (_matrixCols - 1) : 0.5f;
                    var ny = _matrixRows > 1 ? (float)capturedR / (_matrixRows - 1) : 0.5f;
                    SpawnRipple(nx, ny, (float)((_simTimeSec * 120.0 + capturedC * 19 + capturedR * 29) % 360.0));
                    _bassBoost = 1.0f;
                    _pipeline?.RequestFrame();
                });

                arena.AppendChild(rowNode, cell);
                _matrixCells[idx++] = cell;
                _cellLookup[cell.RawValue] = (r, c);
            }
        }
    }

    private void AnimateStressMatrix(NodeArena arena)
    {
        if (_matrixCells.Length == 0 || _pipeline is null) return;
        var t = (float)_simTimeSec;
        var cols = _matrixCols;
        var rows = _matrixRows;
        var invCols = cols > 1 ? 1f / (cols - 1) : 1f;
        var invRows = rows > 1 ? 1f / (rows - 1) : 1f;
        var baseRadius = _loadTier == PerfLoadTier.Ultra ? 2.5f : 5.5f;
        var isDark = _themeProvider?.Invoke().Alias.Map.IsDark ?? true;
        var waveOn = IsWaveEnabled.Peek();
        var spinOn = IsSpinCellsEnabled.Peek();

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

                if (waveOn)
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

                var lightness = isDark ? 0.22f + energy * 0.36f : 0.44f + energy * 0.26f;
                ref var vs = ref arena.GetVisualStyle(cell);
                vs.BackgroundRgba = HslToRgba(hue, 0.76f, lightness, 255).Packed;
                vs.Opacity = 0.62f + energy * 0.38f;
                vs.BorderRadius = baseRadius + energy * (_loadTier == PerfLoadTier.Ultra ? 4f : 9f);
                arena.MarkDirty(cell, DirtyFlags.Paint | DirtyFlags.Compositor);

                if (spinOn)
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
        if (!IsEqualizerEnabled.Peek()) return;
        var t = (float)_simTimeSec;

        for (var i = 0; i < _eqBars.Length; i++)
        {
            var bar = _eqBars[i];
            if (!IsAlive(arena, bar)) continue;

            var bandRatio = i / 15f;
            var bassFactor = (1f - bandRatio) * _bassBoost * 0.55f;
            var target = Math.Clamp(
                0.14f
                + 0.34f * (0.5f + 0.5f * MathF.Sin(t * (3.6f + i * 0.42f) + i * 0.65f))
                + 0.28f * (0.5f + 0.5f * MathF.Cos(t * (6.1f - i * 0.25f) + i * 1.1f))
                + 0.16f * (0.5f + 0.5f * MathF.Sin(t * 9.5f + i * 1.7f))
                + bassFactor,
                0.08f,
                1.0f);

            var prev = _eqLevels[i];
            var cur = target > prev ? prev + (target - prev) * 0.45f : prev + (target - prev) * 0.18f;
            _eqLevels[i] = cur;

            ref var spec = ref arena.GetLayoutSpec(bar);
            spec.HasExplicitHeight = true;
            spec.Height = 6f + cur * 92f;

            var hue = cur > 0.78f ? 330f + (cur - 0.78f) * 80f : 185f - cur * 135f;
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
            spec.Width = 8f + load * 100f;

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
        if (_pipeline is null) return;
        var t = (float)_simTimeSec;

        if (IsAlive(arena, KpiAnimDotRef))
        {
            var p = 0.5f + 0.5f * MathF.Sin(t * 5.0f);
            ref var vs = ref arena.GetVisualStyle(KpiAnimDotRef);
            vs.Opacity = 0.35f + p * 0.65f;
            _pipeline.SetNodeTransform(KpiAnimDotRef, Matrix3x2.CreateScale(0.75f + p * 0.45f, 0.75f + p * 0.45f));
            arena.MarkDirty(KpiAnimDotRef, DirtyFlags.Compositor);
        }

        if (IsAlive(arena, AnimSweepRef))
        {
            var sweep = 0.5f + 0.5f * MathF.Sin(t * 2.4f);
            ref var vs = ref arena.GetVisualStyle(AnimSweepRef);
            vs.TranslateX = sweep * 172f;
            arena.MarkDirty(AnimSweepRef, DirtyFlags.Compositor);
        }
    }

    private void UpdateHudText(NodeArena arena, in FrameMetrics lastMetrics, DevToolsAgent? devTools)
    {
        if (_pipeline is null) return;
        var wallFps = LiveWallFps;
        var frameMs = lastMetrics.TotalFrameMs > 0 ? lastMetrics.TotalFrameMs : _emaFrameMs;
        var rasterMs = _rasterMsProvider?.Invoke() ?? 0.0;
        var capFps = frameMs > 0.01 ? Math.Min(9999.0, 1000.0 / frameMs) : 999.0;
        var p95Ms = ComputeP95FrameMs();
        var presented = _presentedFramesProvider?.Invoke() ?? 0L;

        if (IsAlive(arena, FpsPillRef))
        {
            var (bg, border, fg) = wallFps >= 55.0
                ? (new ColorRgba(17, 54, 38, 255), new ColorRgba(82, 196, 26, 220), new ColorRgba(149, 222, 100, 255))
                : wallFps >= 30.0
                    ? (new ColorRgba(62, 46, 14, 255), new ColorRgba(250, 173, 20, 220), new ColorRgba(255, 214, 102, 255))
                    : (new ColorRgba(66, 22, 28, 255), new ColorRgba(255, 77, 79, 220), new ColorRgba(255, 163, 158, 255));
            ref var vs = ref arena.GetVisualStyle(FpsPillRef);
            vs.BackgroundRgba = bg.Packed;
            vs.BorderColorRgba = border.Packed;
            vs.TextColorRgba = fg.Packed;
            arena.SetText(FpsPillRef, FormattableString.Invariant($"{wallFps,5:F1} FPS  ({frameMs:F2}ms)"));
        }

        if (IsAlive(arena, KpiFpsValRef)) arena.SetText(KpiFpsValRef, FormattableString.Invariant($"{wallFps:F1} fps"));
        if (IsAlive(arena, KpiFpsSubRef)) arena.SetText(KpiFpsSubRef, FormattableString.Invariant($"Cap: {capFps:F0} | P95: {p95Ms:F2}ms | Pres: {presented}"));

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
            ref var spec = ref arena.GetLayoutSpec(bar);
            spec.HasExplicitHeight = true;
            spec.Height = Math.Clamp(ms / maxMs * 26f, 3f, 26f);
            ref var vs = ref arena.GetVisualStyle(bar);
            vs.BackgroundRgba = (ms <= 8.33f
                ? new ColorRgba(82, 196, 26, 230)
                : ms <= 16.67f
                    ? new ColorRgba(250, 173, 20, 230)
                    : new ColorRgba(255, 77, 79, 240)).Packed;
            arena.MarkDirty(bar, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        if (IsAlive(arena, KpiPipeValRef)) arena.SetText(KpiPipeValRef, FormattableString.Invariant($"{frameMs:F2} ms"));
        if (IsAlive(arena, KpiPipeSubRef)) arena.SetText(KpiPipeSubRef, FormattableString.Invariant($"Lay {lastMetrics.LayoutMs:F2} | Pnt {lastMetrics.PaintRecordMs:F2} | GPU {lastMetrics.GpuSubmitMs:F2} | Rst {rasterMs:F2}"));
        if (IsAlive(arena, KpiPipeFootRef)) arena.SetText(KpiPipeFootRef, FormattableString.Invariant($"DrawCmds: {lastMetrics.DrawCommands} | LaidOut: {lastMetrics.NodesLaidOut} | Nodes: {arena.ActiveCount}"));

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

        var activeMotion = IsPerfTab.Peek()
            ? (IsMotionEnabled.Peek() ? 9 : 0) + (IsWaveEnabled.Peek() ? _matrixCells.Length : 0) + (IsEqualizerEnabled.Peek() ? 16 : 0) + 7 + 2
            : ActiveEngineAnimations + 7;
        if (IsAlive(arena, KpiAnimValRef)) arena.SetText(KpiAnimValRef, FormattableString.Invariant($"{activeMotion} live"));
        if (IsAlive(arena, KpiAnimSubRef))
        {
            arena.SetText(KpiAnimSubRef, IsPerfTab.Peek()
                ? FormattableString.Invariant($"@keyframes: {ActiveEngineAnimations} | Grid: {_matrixCells.Length} | EQ: 16")
                : FormattableString.Invariant($"@keyframes: {_animations?.ActiveKeyframeCount ?? 0} | Transitions: {_animations?.ActiveTransitionCount ?? 0} | 8 Modes"));
        }
        if (IsAlive(arena, KpiAnimFootRef)) arena.SetText(KpiAnimFootRef, FormattableString.Invariant($"RB Hit: {_pipeline.RepaintBoundaryHitRate * 100.0:F0}% | Hover: {_hoverHits} | Clicks: {_clickHits}"));

        var heapBytes = GC.GetTotalMemory(forceFullCollection: false);
        var gen0 = GC.CollectionCount(0);
        var gen1 = GC.CollectionCount(1);
        var gen2 = GC.CollectionCount(2);
        if (IsAlive(arena, KpiMemValRef)) arena.SetText(KpiMemValRef, FormattableString.Invariant($"{heapBytes / (1024.0 * 1024.0):F2} MB"));
        if (IsAlive(arena, KpiMemSubRef)) arena.SetText(KpiMemSubRef, FormattableString.Invariant($"Arena: {arena.ActiveCount}/{arena.Capacity} | GC {gen0}/{gen1}/{gen2}"));
        if (IsAlive(arena, ArenaFillRef))
        {
            var ratio = arena.Capacity > 0 ? (float)arena.ActiveCount / arena.Capacity : 0f;
            ref var spec = ref arena.GetLayoutSpec(ArenaFillRef);
            spec.HasExplicitWidth = true;
            spec.Width = Math.Clamp(ratio * 256f, 8f, 256f);
            arena.MarkDirty(ArenaFillRef, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        if (IsAlive(arena, KpiMemFootRef))
        {
            var wsMb = Environment.WorkingSet / (1024.0 * 1024.0);
            arena.SetText(KpiMemFootRef, FormattableString.Invariant($"WorkingSet: {wsMb:F0} MB | RB Hits: {_pipeline.RepaintBoundaryCacheHits}"));
        }

        var t = (float)_simTimeSec;
        if (IsPerfTab.Peek())
        {
            ReadOnlySpan<NodeId> springPcts = [SpringPct0Ref, SpringPct1Ref, SpringPct2Ref];
            for (var i = 0; i < 3; i++)
            {
                if (IsAlive(arena, springPcts[i]))
                {
                    var pct = Math.Clamp((int)MathF.Round((0.15f + 0.85f * (0.5f + 0.5f * MathF.Sin(t * (1.3f + i * 0.45f) + i * 2.1f))) * 100f), 0, 100);
                    arena.SetText(springPcts[i], PercentStrings[pct]);
                }
            }

            if (IsAlive(arena, EqPeakRef))
            {
                var peakBand = 0;
                var peakVal = 0f;
                for (var i = 0; i < _eqLevels.Length; i++)
                {
                    if (_eqLevels[i] > peakVal) { peakVal = _eqLevels[i]; peakBand = i + 1; }
                }
                arena.SetText(EqPeakRef, FormattableString.Invariant($"Peak #{peakBand:D2} · {peakVal * 100f:F0}%"));
            }

            if (IsLiveTextEnabled.Peek())
            {
                for (var i = 0; i < _feedMetrics.Length; i++)
                {
                    var load = 0.12f + 0.86f * (0.5f + 0.5f * MathF.Sin(t * (1.8f + i * 0.37f) + i * 1.4f));
                    if (IsAlive(arena, _feedMetrics[i])) arena.SetText(_feedMetrics[i], FormattableString.Invariant($"{0.12f + load * 1.45f:F2}ms"));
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

            UpdateMatrixBadgeText(arena);
        }
        else if (IsAlive(arena, SaveLayerBoxRef) && IsAlive(arena, SaveLayerValRef))
        {
            var op = arena.GetVisualStyle(SaveLayerBoxRef).Opacity;
            arena.SetText(SaveLayerValRef, FormattableString.Invariant($"Op: {op:F2}"));
        }

        if (IsAlive(arena, FooterStatsRef))
        {
            var minShown = _minFrameMs < double.MaxValue ? _minFrameMs : frameMs;
            var modeName = _executionModeProvider?.Invoke() ?? "DualThread";
            arena.SetText(FooterStatsRef, FormattableString.Invariant(
                $"Min: {minShown:F2}ms | Avg: {_emaFrameMs:F2}ms | P95: {p95Ms:F2}ms | Frames: {presented} | {modeName}"));
        }

        _ = devTools;
    }

    private void RecordFrameSample(long nowTimestamp, in FrameMetrics metrics)
    {
        _frameTimestamps[_frameTsWrite] = nowTimestamp;
        _frameTsWrite = (_frameTsWrite + 1) % _frameTimestamps.Length;
        if (_frameTsCount < _frameTimestamps.Length) _frameTsCount++;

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
            if (spanSec > 0.005) LiveWallFps = framesInWindow / spanSec;
        }

        if (metrics.TotalFrameMs > 0.0)
        {
            _frameMsHistory[_frameMsWrite] = (float)metrics.TotalFrameMs;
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
        return copy[Math.Clamp((int)MathF.Floor((n - 1) * 0.95f), 0, n - 1)];
    }

    private void SpawnRipple(float nx, float ny, float hueDeg)
    {
        _ripples[_nextRippleSlot] = new Shockwave { Active = true, OriginX = nx, OriginY = ny, AgeSec = 0f, HueDeg = hueDeg };
        _nextRippleSlot = (_nextRippleSlot + 1) % _ripples.Length;
    }

    private void UpdateShockwaves(float dt)
    {
        for (var i = 0; i < _ripples.Length; i++)
        {
            if (!_ripples[i].Active) continue;
            _ripples[i].AgeSec += dt;
            if (_ripples[i].AgeSec >= 1.6f) _ripples[i].Active = false;
        }
    }

    private void UpdateMatrixBadgeText(NodeArena arena)
    {
        if (!IsAlive(arena, MatrixBadgeRef)) return;
        var activeRipples = 0;
        for (var i = 0; i < _ripples.Length; i++) if (_ripples[i].Active) activeRipples++;
        arena.SetText(MatrixBadgeRef, FormattableString.Invariant($"{_matrixCols}x{_matrixRows} = {_matrixCells.Length} Cells · Ripples: {activeRipples}"));
    }

    private void ClearAllPipelineDecorations()
    {
        if (_pipeline is null) return;
        NodeId[] decorated = [Tile0Ref, Tile1Ref, Tile2Ref, Tile3Ref, Tile4Ref, Tile5Ref, SpringFill0Ref, SpringFill1Ref, SpringFill2Ref, ClipBoxRef, ClipSpinBarRef, RadialBoxRef, InsetBoxRef, CompatImgRef, KpiAnimDotRef];
        for (var i = 0; i < decorated.Length; i++)
        {
            if (decorated[i].IsNone) continue;
            _pipeline.SetNodeTransform(decorated[i], null);
            _pipeline.SetNodeBackgroundGradient(decorated[i], null);
            _pipeline.SetNodeClip(decorated[i], false);
        }
        if (!CompatImgRef.IsNone) _pipeline.ClearNodeImage(CompatImgRef);
        for (var i = 0; i < _matrixCells.Length; i++)
        {
            if (!_matrixCells[i].IsNone) _pipeline.SetNodeTransform(_matrixCells[i], null);
        }
    }

    private static DecodedImage CreateProceduralEmblemImage(int width, int height)
    {
        var rgba = new byte[width * height * 4];
        var cx = width * 0.5f;
        var cy = height * 0.5f;
        var maxR = MathF.Min(cx, cy);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var dx = x - cx;
                var dy = y - cy;
                var r = MathF.Sqrt(dx * dx + dy * dy) / maxR;
                var angle = MathF.Atan2(dy, dx) * (180f / MathF.PI) + 180f;
                var ring = ((int)(r * 6f) & 1) == 0;
                var quad = ((x / 16 + y / 16) & 1) == 0;
                var col = r < 0.32f
                    ? new ColorRgba(255, 214, 102, 255)
                    : ring
                        ? HslToRgba(angle, 0.85f, quad ? 0.56f : 0.42f, 255)
                        : HslToRgba((angle + 120f) % 360f, 0.78f, quad ? 0.48f : 0.30f, 255);

                var off = (y * width + x) * 4;
                rgba[off + 0] = col.R;
                rgba[off + 1] = col.G;
                rgba[off + 2] = col.B;
                rgba[off + 3] = col.A;
            }
        }

        return new DecodedImage(width, height, rgba, isPremultiplied: true);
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
}
