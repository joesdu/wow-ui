using System.Globalization;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.ArcGallery;

/// <summary>Category pages available in <see cref="ArcGalleryShowcase"/>.</summary>
public enum ArcGalleryPage : byte
{
    Overview = 0,
    Charts = 1,
    Workspace = 2,
    Editors = 3,
    AiSpecial = 4,
    BlocksMobile = 5
}

public partial class ArcGalleryShowcase
{
    private readonly Signal<int> _clicks = new(0);
    private readonly ArcScopedState<string> _targetFpsLabel = new("VSync");
    private readonly ArcScopedState<bool> _isCustomFps = new(false);
    private readonly ArcScopedState<string> _executionModeLabel = new("DualThread");
    private readonly ArcScopedState<bool> _isSingleThreaded = new(false);

    public IReadOnlyList<ArcSegmentedOption> ViewOptions { get; } =
    [
        new("default", "Default"),
        new("compact", "Compact"),
        new("dense", "Dense")
    ];

    public IReadOnlyList<ArcChartPoint> BarPoints { get; } =
    [
        new("Core", 150),
        new("Adv", 10),
        new("Dock", 15),
        new("Pro", 9),
        new("Spec", 50),
        new("Blk", 32)
    ];

    public IReadOnlyList<ArcChartPoint> DonutSlices { get; } =
    [
        new("Core", 160),
        new("Special/AI", 50),
        new("Workspace", 34),
        new("Blocks/Mob", 32)
    ];

    public IReadOnlyList<string> RadarAxes { get; } = ["AOT", "GPU", "Density", "Tokens", "Motion", "A11y"];

    public IReadOnlyList<ArcChartSeries> RadarSeries { get; } =
    [
        new("ArcDesign", [98, 96, 95, 99, 92, 94]),
        new("Baseline", [72, 78, 64, 70, 75, 68])
    ];

    public ArcSunburstNode SunburstRoot { get; } = new(
        "ArcDesign",
        0,
        [
            new ArcSunburstNode("Core", 0, [new("Buttons", 20), new("Inputs", 20), new("Selects", 20)]),
            new ArcSunburstNode("Data", 0, [new("Charts", 23), new("Tables", 10), new("Cards", 20)]),
            new ArcSunburstNode("Pro", 0, [new("AI", 22), new("Special", 28), new("Blocks", 32)])
        ]);

    public IReadOnlyList<ArcChartPoint> FunnelStages { get; } =
    [
        new("Visit", 1000),
        new("Trial", 640),
        new("Active", 420),
        new("Deploy", 290)
    ];

    public IReadOnlyList<ArcSankeyNode> SankeyNodes { get; } =
    [
        new("tokens", "OKLCH", 0),
        new("less", "C+D LESS", 0),
        new("style", "StyleIR", 1),
        new("gpu", "Impeller", 2),
        new("wasm", "Skwasm", 2)
    ];

    public IReadOnlyList<ArcSankeyLink> SankeyLinks { get; } =
    [
        new("tokens", "style", 60),
        new("less", "style", 40),
        new("style", "gpu", 70),
        new("style", "wasm", 30)
    ];

    public IReadOnlyList<ArcDataGridColumn> GridColumns { get; } =
    [
        new("pkg", "Package", 260f),
        new("count", "Components", 150f, Numeric: true, Align: ArcDataGridColumnAlign.Right),
        new("radius", "Control Radius", 180f),
        new("aot", "Native AOT", 180f)
    ];

    public IReadOnlyList<ArcDataGridRow> GridRows { get; } =
    [
        new("1", new Dictionary<string, string> { ["pkg"] = "Core 27 Groups", ["count"] = "160", ["radius"] = "6px / 4px", ["aot"] = "0 IL warn" }),
        new("2", new Dictionary<string, string> { ["pkg"] = "AdvancedCharts + Grid", ["count"] = "10", ["radius"] = "8px / 6px", ["aot"] = "0 IL warn" }),
        new("3", new Dictionary<string, string> { ["pkg"] = "Dock / Flow / Ribbon", ["count"] = "15", ["radius"] = "6px / 4px", ["aot"] = "0 IL warn" }),
        new("4", new Dictionary<string, string> { ["pkg"] = "Special + AI + Blocks", ["count"] = "91", ["radius"] = "6px / 4px", ["aot"] = "0 IL warn" })
    ];

    public IReadOnlyList<ArcRibbonCommandItem> QuickAccessItems { get; } =
    [
        new("save", "Save", ArcIconName.Download),
        new("undo", "Undo", ArcIconName.Undo2),
        new("redo", "Redo", ArcIconName.Redo2)
    ];

    public IReadOnlyList<ArcRibbonTabModel> RibbonTabs { get; } =
    [
        new("home", "Home",
        [
            new("clip", "Clipboard", [new("paste", "Paste", ArcIconName.ClipboardPaste, ArcRibbonButtonSize.Large), new("copy", "Copy", ArcIconName.Copy)]),
            new("theme", "Theme", [new("antd", "AntD Radius", ArcIconName.Sparkles, ArcRibbonButtonSize.Large, Active: true), new("compact", "Compact", ArcIconName.SlidersHorizontal)])
        ]),
        new("view", "View",
        [
            new("layout", "Workspace", [new("split", "Split", ArcIconName.Columns2, ArcRibbonButtonSize.Large)])
        ])
    ];

    public IReadOnlyList<ArcDockGroupModel> DockGroups { get; } =
    [
        new("editor",
        [
            new("app", "App.wowui", ArcIconName.FileCode, Modified: true, ContentText: "@component App() {\n  return <ArcCard Title=\"Live\" />;\n}"),
            new("tokens", "Tokens.cs", ArcIconName.Code, ContentText: "public readonly record struct ArcGlobalToken(...);")
        ], "app"),
        new("inspector",
        [
            new("props", "Props", ArcIconName.SlidersHorizontal, ContentText: "RadiusControl: 6px (4px compact)\nBackend: NImpeller Vulkan GPU"),
            new("term", "Term", ArcIconName.Terminal, ContentText: "$ dotnet test -> 276 components PASS")
        ], "props")
    ];

    public IReadOnlyList<ArcWorkflowNode> WorkflowNodes { get; } =
    [
        new("n1", "OKLCH Seed", 24f, 40f, 136f, 58f, "8 Presets", ArcIconName.Sparkles, ArcWorkflowNodeKind.Trigger),
        new("n2", "AntD Radii", 184f, 110f, 136f, 58f, "6/8/10px", ArcIconName.SlidersHorizontal, ArcWorkflowNodeKind.Action),
        new("n3", "Impeller GPU", 330f, 40f, 136f, 58f, "Native AOT", ArcIconName.Cpu, ArcWorkflowNodeKind.Output)
    ];

    public IReadOnlyList<ArcWorkflowEdge> WorkflowEdges { get; } =
    [
        new("e1", "n1", "n2"),
        new("e2", "n2", "n3")
    ];

    public string SampleCSharpCode { get; } = """
        var theme = new ArcThemeConfig
        {
            Appearance = ArcAppearance.Dark,
            Density = ArcDensity.Compact,
            CornerStyle = ArcCornerStyle.AntD
        };
        """;

    public string DiffBefore { get; } = "RadiusControl = 18px;\nRadiusPanel = 26px;\nControlHeight = 44px;";
    public string DiffAfter { get; } = "RadiusControl = 6px;\nRadiusPanel = 8px;\nControlHeight = 28px; // Compact";

    public string ToolCallArgsJson { get; } = "{\"cornerStyle\":\"AntD\",\"density\":\"Compact\"}";

    public string SampleA2UiJson { get; } = """
        {
          "type": "column",
          "children": [
            { "type": "heading", "text": "A2UI 1.0 Live Card" },
            { "type": "alert", "status": "success", "title": "Zero-Reflection JSON", "text": "Rendered directly via System.Text.Json." },
            { "type": "progress", "label": "AOT Coverage", "value": 100 }
          ]
        }
        """;

    public IReadOnlyList<ArcAgentPlanStep> AgentSteps { get; } =
    [
        new("s1", "Migrate Core 27 Groups (160)", ArcAgentStepStatus.Done, "Zero warnings", "arc-worker", 14),
        new("s2", "Migrate Extended Ecosystem (116)", ArcAgentStepStatus.Done, "Dock/Flow/AI/Blocks", "arc-worker", 18),
        new("s3", "Verify Native AOT & Vulkan GPU", ArcAgentStepStatus.Running, "276 components", "verify-gpu", 9)
    ];

    public IReadOnlyList<ArcRingMetric> ActivityRings { get; } =
    [
        new("Core", 1.0, ValueText: "160"),
        new("Extended", 0.94, ValueText: "116"),
        new("AOT", 1.0, ValueText: "100%")
    ];

    public IReadOnlyList<ArcDockIconItem> DockIconItems { get; } =
    [
        new("arc", "ArcDesign", ArcIconName.Sparkles),
        new("code", "Editor", ArcIconName.Code),
        new("flow", "Workflow", ArcIconName.GitBranch),
        new("term", "Terminal", ArcIconName.Terminal),
        new("ai", "Agents", ArcIconName.Brain)
    ];

    public IReadOnlyList<ArcServerUnit> ServerUnits { get; } =
    [
        new("u1", "impeller-vk-01", ArcServerUnitStatus.Online, 0.34, 0.42, "Vulkan", "win-x64"),
        new("u2", "skwasm-web-02", ArcServerUnitStatus.Online, 0.28, 0.38, "WebGL2", "wasm")
    ];

    public IReadOnlyList<ArcMobileTabItem> MobileTabs { get; } =
    [
        new("home", "Home", ArcIconName.House),
        new("search", "Explore", ArcIconName.Search),
        new("alerts", "Inbox", ArcIconName.Bell, BadgeCount: 3),
        new("profile", "Profile", ArcIconName.User)
    ];

    public Action? ThemeChanged { get; set; }

    /// <summary>When true, renders live FPS pacing and render-thread controls wired to the desktop host.</summary>
    public bool ShowRuntimeControls { get; set; }

    /// <summary>Callback invoked when the user cycles target FPS pacing from the UI.</summary>
    public Action? OnCycleTargetFps { get; set; }

    /// <summary>Callback invoked when the user toggles DualThread vs SingleThread execution mode from the UI.</summary>
    public Action? OnToggleExecutionMode { get; set; }

    /// <summary>Displayed label for the active target FPS cap (e.g. <c>VSync</c>, <c>120 FPS</c>, <c>Uncapped</c>).</summary>
    public string TargetFpsLabel
    {
        get => _targetFpsLabel.Value;
        set => _targetFpsLabel.Value = value;
    }

    /// <summary>True when a non-VSync target FPS mode is active.</summary>
    public bool IsCustomFps
    {
        get => _isCustomFps.Value;
        set => _isCustomFps.Value = value;
    }

    /// <summary>Displayed label for the active renderer execution mode (<c>DualThread</c> or <c>SingleThread</c>).</summary>
    public string ExecutionModeLabel
    {
        get => _executionModeLabel.Value;
        set => _executionModeLabel.Value = value;
    }

    /// <summary>True when the renderer is running in <c>SingleThreaded</c> mode.</summary>
    public bool IsSingleThreaded
    {
        get => _isSingleThreaded.Value;
        set => _isSingleThreaded.Value = value;
    }

    public static string FormatCornerStyle(ArcCornerStyle cornerStyle)
    {
        if (cornerStyle == ArcCornerStyle.AntD) return "AntD";
        if (cornerStyle == ArcCornerStyle.Compact) return "Compact";
        if (cornerStyle.IsSquare) return "Square";
        if (cornerStyle == ArcCornerStyle.ArcOriginal) return "Original";
        return string.Create(CultureInfo.InvariantCulture, $"{cornerStyle.BaseControlRadius:0}px");
    }

    public static ArcGalleryPage ParsePage(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "charts" or "datagrid" => ArcGalleryPage.Charts,
        "workspace" or "dock" or "workflow" or "ribbon" => ArcGalleryPage.Workspace,
        "editors" or "code" or "terminal" or "a2ui" => ArcGalleryPage.Editors,
        "ai" or "special" => ArcGalleryPage.AiSpecial,
        "blocks" or "mobile" => ArcGalleryPage.BlocksMobile,
        _ => ArcGalleryPage.Overview
    };

    private ArcThemeConfig ActiveConfig
    {
        get
        {
            if (Config is { } cfg)
            {
                _ = cfg.Theme.Value;
                return cfg.CurrentConfig;
            }
            return ArcThemeConfig.LightDefault;
        }
    }

    private ArcGlobalToken LiveArcToken
    {
        get
        {
            if (Config is { } cfg)
            {
                var theme = cfg.Theme.Value;
                var alias = theme.Alias;
                var patch = cfg.GlobalTokenOverride;
                return ArcGlobalToken.FromAlias(in alias, in patch);
            }
            return CurrentArcToken;
        }
    }

    /// <summary>Currently active accent preset.</summary>
    public ArcAccentPreset ActiveAccent => ActiveConfig.Accent;

    /// <summary>Currently active corner radius style.</summary>
    public ArcCornerStyle ActiveCornerStyle => ActiveConfig.CornerStyle;

    private bool IsLight => ActiveConfig.Appearance != ArcAppearance.Dark;
    private bool IsDark => ActiveConfig.Appearance == ArcAppearance.Dark;
    private bool IsCompactMode => ActiveConfig.Density == ArcDensity.Compact;
    private bool IsAntDCorners => ActiveConfig.CornerStyle == ArcCornerStyle.AntD;
    private bool IsCompactCorners => ActiveConfig.CornerStyle == ArcCornerStyle.Compact;
    private bool IsSquare => ActiveConfig.CornerStyle.IsSquare;
    private bool IsOriginalCorners => ActiveConfig.CornerStyle == ArcCornerStyle.ArcOriginal;
    private string TargetFpsButtonText => $"FPS: {TargetFpsLabel}";

    private string CornerBadgeText
    {
        get
        {
            var t = LiveArcToken;
            return string.Create(CultureInfo.InvariantCulture, $"Radius {t.RadiusControl:0}/{t.RadiusPanel:0}/{t.RadiusSurface:0}px");
        }
    }

    private string DensityBadgeText => IsCompactMode ? "Compact (28px)" : "Default (36px)";

    private string RadiusSummaryText
    {
        get
        {
            var t = LiveArcToken;
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Control={t.RadiusControl:0}px, Panel={t.RadiusPanel:0}px, Surface={t.RadiusSurface:0}px | CtrlH={t.ControlSizeMD:0}px | RowH={t.TableRowHeight:0}px");
        }
    }

    private string FooterText => string.IsNullOrWhiteSpace(TelemetryText)
        ? $"WowUI.ArcDesign Gallery (276 Components) | Page={ActivePage} | Clicks={_clicks.Value} | {CornerBadgeText} | {DensityBadgeText}"
        : $"{TelemetryText} | Page={ActivePage} | Clicks={_clicks.Value}";

    private void IncrementClicks() => _clicks.Value++;

    public void SelectPage(ArcGalleryPage page)
    {
        ActivePage = page;
        ThemeChanged?.Invoke();
    }

    public void SelectLight()
    {
        Config?.SetAppearance(ArcAppearance.Light);
        ThemeChanged?.Invoke();
    }

    public void SelectDark()
    {
        Config?.SetAppearance(ArcAppearance.Dark);
        ThemeChanged?.Invoke();
    }

    public void SelectDefaultDensity()
    {
        Config?.SetDensity(ArcDensity.Default);
        ThemeChanged?.Invoke();
    }

    public void SelectCompactDensity()
    {
        Config?.SetDensity(ArcDensity.Compact);
        ThemeChanged?.Invoke();
    }

    public void SelectAccent(ArcAccentPreset accent)
    {
        Config?.SetAccent(accent);
        ThemeChanged?.Invoke();
    }

    public void SelectCornerStyle(ArcCornerStyle cornerStyle)
    {
        Config?.SetCornerStyle(cornerStyle);
        ThemeChanged?.Invoke();
    }

    public void ResetThemeOptions()
    {
        Config?.UpdateTheme(ArcThemeConfig.LightDefault);
        ThemeChanged?.Invoke();
    }

    public void HandleCycleTargetFps() => OnCycleTargetFps?.Invoke();

    public void HandleToggleExecutionMode() => OnToggleExecutionMode?.Invoke();

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _targetFpsLabel.Attach(ref disposables);
        _isCustomFps.Attach(ref disposables);
        _executionModeLabel.Attach(ref disposables);
        _isSingleThreaded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
