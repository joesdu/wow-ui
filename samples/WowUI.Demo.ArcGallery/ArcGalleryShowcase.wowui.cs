using System.Globalization;
using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.ArcGallery;

public partial class ArcGalleryShowcase
{
    private readonly ArcScopedState<int> _interactions = new(0);
    private readonly ArcScopedState<string> _lastInteraction = new("Hover any chart for floating data tooltip · Click any control");
    private readonly ArcScopedState<string> _searchQuery = new(string.Empty);
    private readonly ArcScopedState<string> _targetFpsLabel = new("VSync");
    private readonly ArcScopedState<bool> _isCustomFps = new(false);
    private readonly ArcScopedState<string> _executionModeLabel = new("DualThread");
    private readonly ArcScopedState<bool> _isSingleThreaded = new(false);

    private NodeId _sidebarScrollNode = NodeId.None;
    private NodeId _mainScrollNode = NodeId.None;
    private NodeId _catalogHostNode = NodeId.None;
    private ArcBarChart? _overviewBarChart;
    private DisposableBag _catalogDisposables;
    private readonly List<WowComponent> _mountedCatalogCards = new(32);

    /// <summary>Ambient <see cref="PortalOverlayManager"/> injected by the desktop host for modals, drawers, sheets, and tooltips.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Platform clipboard injected by the desktop host for <see cref="ArcCopyButton"/> and editors.</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>Overview featured <see cref="ArcBarChart"/> instance for smoke verification.</summary>
    public ArcBarChart? OverviewBarChart => _overviewBarChart;

    /// <summary>Total recorded user interactions across all mounted components.</summary>
    public int InteractionCount => _interactions.Value;

    /// <summary>Most recent live interaction event description.</summary>
    public string LastInteraction => _lastInteraction.Value;

    /// <summary>Currently mounted catalog card components on the active category/search page.</summary>
    public IReadOnlyList<WowComponent> MountedCatalogCards => _mountedCatalogCards;

    /// <summary>Live search query filtering all 276 components.</summary>
    public string SearchQuery
    {
        get => _searchQuery.Value;
        set => _searchQuery.Value = value ?? string.Empty;
    }

    private bool IsSearchActive => !string.IsNullOrWhiteSpace(_searchQuery.Value);

    public IReadOnlyList<ArcGalleryCategoryInfo> SidebarCategories => ArcComponentCatalog.Categories;

    public IReadOnlyList<ArcGalleryCategoryInfo> JumpCategories
    {
        get
        {
            var all = ArcComponentCatalog.Categories;
            var result = new ArcGalleryCategoryInfo[all.Count - 1];
            for (var i = 1; i < all.Count; i++) result[i - 1] = all[i];
            return result;
        }
    }

    public IReadOnlyList<ArcSegmentedOption> ViewOptions { get; } =
    [
        new("default", "Default"),
        new("compact", "Compact"),
        new("dense", "Dense")
    ];

    public IReadOnlyList<ArcChartPoint> BarPoints { get; } =
    [
        new("Core", 160),
        new("Charts", 23),
        new("Dock/Pro", 28),
        new("Special", 28),
        new("AI", 22),
        new("Blk/Mob", 32)
    ];

    public IReadOnlyList<ArcChartPoint> DonutSlices { get; } =
    [
        new("Core", 160),
        new("Special/AI", 50),
        new("Workspace", 34),
        new("Blocks/Mob", 32)
    ];

    public Action? ThemeChanged { get; set; }
    public bool ShowRuntimeControls { get; set; }
    public Action? OnCycleTargetFps { get; set; }
    public Action? OnToggleExecutionMode { get; set; }

    public string TargetFpsLabel
    {
        get => _targetFpsLabel.Value;
        set => _targetFpsLabel.Value = value;
    }

    public bool IsCustomFps
    {
        get => _isCustomFps.Value;
        set => _isCustomFps.Value = value;
    }

    public string ExecutionModeLabel
    {
        get => _executionModeLabel.Value;
        set => _executionModeLabel.Value = value;
    }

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
        "buttons" or "icons" or "theme" => ArcGalleryPage.Buttons,
        "toggles" or "sliders" => ArcGalleryPage.Toggles,
        "inputs" or "textfields" or "forms" => ArcGalleryPage.Inputs,
        "selects" or "pickers" => ArcGalleryPage.Selects,
        "overlays" or "menus" => ArcGalleryPage.Overlays,
        "feedback" or "messages" or "navigation" or "progress" or "gestures" => ArcGalleryPage.Feedback,
        "cards" or "avatars" or "content" or "expand" or "activity" => ArcGalleryPage.CardsContent,
        "tables" or "datagrid" => ArcGalleryPage.Tables,
        "charts" => ArcGalleryPage.Charts,
        "advancedcharts" or "advcharts" => ArcGalleryPage.AdvancedCharts,
        "layout" or "media" or "text" or "illustrations" or "qr" => ArcGalleryPage.LayoutMedia,
        "editors" or "code" or "terminal" or "a2ui" => ArcGalleryPage.Editors,
        "workspace" or "dock" or "workflow" or "ribbon" => ArcGalleryPage.Workspace,
        "special" => ArcGalleryPage.Special,
        "ai" or "aispecial" => ArcGalleryPage.Ai,
        "blocks" or "blocksmobile" => ArcGalleryPage.Blocks,
        "mobile" => ArcGalleryPage.Mobile,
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

    public ArcAccentPreset ActiveAccent => ActiveConfig.Accent;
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

    private ArcGalleryCategoryInfo ActiveCategoryInfo
    {
        get
        {
            var cats = ArcComponentCatalog.Categories;
            for (var i = 0; i < cats.Count; i++)
            {
                if (cats[i].Page == ActivePage) return cats[i];
            }
            return cats[0];
        }
    }

    private string ActiveBannerTitle => IsSearchActive
        ? $"Search: \"{_searchQuery.Value.Trim()}\""
        : ActiveCategoryInfo.Title;

    private string ActiveBannerSubtitle => IsSearchActive
        ? "Live interactive components matching across all 276 ArcDesign components"
        : ActiveCategoryInfo.Subtitle;

    private string ActiveBannerCountText
    {
        get
        {
            if (IsSearchActive)
            {
                var found = ArcComponentCatalog.Search(_searchQuery.Value).Count;
                return string.Create(CultureInfo.InvariantCulture, $"{found} / {ArcComponentCatalog.AllEntries.Count} matches");
            }
            var info = ActiveCategoryInfo;
            return info.Page == ArcGalleryPage.Overview
                ? "276 / 276 Components"
                : string.Create(CultureInfo.InvariantCulture, $"{info.ComponentCount} components on this page");
        }
    }

    private string FooterText => string.IsNullOrWhiteSpace(TelemetryText)
        ? $"WowUI.ArcDesign Gallery (276/276 Components) | Page={ActivePage} | Events={_interactions.Value} | {CornerBadgeText}"
        : $"{TelemetryText} | Page={ActivePage} | Events={_interactions.Value}";

    private string LastInteractionText => $"Live: {_lastInteraction.Value}";

    public void RecordInteraction(string message)
    {
        _interactions.Value = _interactions.Peek() + 1;
        _lastInteraction.Value = message;
    }

    private void HandleSearchChange(string query)
    {
        _searchQuery.Value = query ?? string.Empty;
        ResetMainScroll();
    }

    public void SelectPage(ArcGalleryPage page)
    {
        _searchQuery.Value = string.Empty;
        ActivePage = page;
        ResetMainScroll();
        RecordInteraction($"Switched page -> {page}");
        ThemeChanged?.Invoke();
    }

    public void SelectLight()
    {
        Config?.SetAppearance(ArcAppearance.Light);
        RecordInteraction("Appearance -> Light");
        ThemeChanged?.Invoke();
    }

    public void SelectDark()
    {
        Config?.SetAppearance(ArcAppearance.Dark);
        RecordInteraction("Appearance -> Dark");
        ThemeChanged?.Invoke();
    }

    public void SelectDefaultDensity()
    {
        Config?.SetDensity(ArcDensity.Default);
        RecordInteraction("Density -> Default (36px)");
        ThemeChanged?.Invoke();
    }

    public void SelectCompactDensity()
    {
        Config?.SetDensity(ArcDensity.Compact);
        RecordInteraction("Density -> Compact (28px)");
        ThemeChanged?.Invoke();
    }

    public void SelectAccent(ArcAccentPreset accent)
    {
        Config?.SetAccent(accent);
        RecordInteraction($"Accent -> {accent}");
        ThemeChanged?.Invoke();
    }

    public void SelectCornerStyle(ArcCornerStyle cornerStyle)
    {
        Config?.SetCornerStyle(cornerStyle);
        RecordInteraction($"Corners -> {FormatCornerStyle(cornerStyle)}");
        ThemeChanged?.Invoke();
    }

    public void ResetThemeOptions()
    {
        Config?.UpdateTheme(ArcThemeConfig.LightDefault);
        RecordInteraction("Theme options reset");
        ThemeChanged?.Invoke();
    }

    public void HandleCycleTargetFps() => OnCycleTargetFps?.Invoke();

    public void HandleToggleExecutionMode() => OnToggleExecutionMode?.Invoke();

    private void ResetMainScroll()
    {
        if (MountedArena is { } arena && !_mainScrollNode.IsNone && arena.IsAlive(_mainScrollNode))
        {
            _ = LayoutStyleTable.SetScrollOffset(arena, _mainScrollNode, 0f, 0f);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _interactions.Attach(ref disposables);
        _lastInteraction.Attach(ref disposables);
        _searchQuery.Attach(ref disposables);
        _targetFpsLabel.Attach(ref disposables);
        _isCustomFps.Attach(ref disposables);
        _executionModeLabel.Attach(ref disposables);
        _isSingleThreaded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var page = ActivePage;
            var query = _searchQuery.Value;
            if (!arena.IsAlive(rootNode)) return;
            var isSearch = !string.IsNullOrWhiteSpace(query);
            _ = ReactiveScheduler.RunUntracked(() =>
            {
                if (!isSearch && page == ArcGalleryPage.Overview)
                {
                    DisposeCatalogCards(arena);
                }
                else
                {
                    RebuildCatalogCards(arena, page, query);
                }
                return 0;
            });
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            DisposeCatalogCards(arena);
            _catalogHostNode = NodeId.None;
            _mainScrollNode = NodeId.None;
            _sidebarScrollNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);

        // Cascade theme updates into dynamically mounted catalog cards so Dark/Light/Compact/Accent switch live.
        for (var i = 0; i < _mountedCatalogCards.Count; i++)
        {
            if (_mountedCatalogCards[i] is IArcThemedComponent themed)
            {
                if (config is not null) themed.ApplyTheme(arena, config);
                else themed.ApplyTheme(arena, in theme, cache);
            }
        }
    }

    private void DisposeCatalogCards(NodeArena arena)
    {
        for (var i = _mountedCatalogCards.Count - 1; i >= 0; i--)
        {
            var card = _mountedCatalogCards[i];
            if (!card.RootNode.IsNone && arena.IsAlive(card.RootNode))
            {
                card.Unmount(arena);
            }
        }
        _mountedCatalogCards.Clear();
        _catalogDisposables.Dispose();
        _catalogDisposables = default;

        if (!_catalogHostNode.IsNone && arena.IsAlive(_catalogHostNode))
        {
            var child = arena.GetTopology(_catalogHostNode).FirstChild;
            while (!child.IsNone)
            {
                var next = arena.GetTopology(child).NextSibling;
                arena.DestroySubtree(child);
                child = next;
            }
        }
    }

    private void RebuildCatalogCards(NodeArena arena, ArcGalleryPage page, string query)
    {
        DisposeCatalogCards(arena);

        var host = _catalogHostNode;
        if (host.IsNone || !arena.IsAlive(host)) return;

        var entries = !string.IsNullOrWhiteSpace(query)
            ? ArcComponentCatalog.Search(query)
            : ArcComponentCatalog.GetEntriesForPage(page);

        var cfg = Config ?? ResolveActiveConfigProvider() ?? new ArcConfigProvider(ArcThemeConfig.LightDefault);
        var theme = cfg.Theme.Value;
        var cache = cfg.StyleCache;
        var galleryCtx = new ArcGalleryContext
        {
            Config = cfg,
            Overlays = OverlayManager ?? PortalOverlayManager.TryGetForArena(arena),
            Clipboard = Clipboard,
            LogInteraction = RecordInteraction
        };

        var mountCtx = new ComponentMountContext(arena);

        if (entries.Count == 0)
        {
            var empty = new ArcEmptyState
            {
                Icon = ArcIconName.Search,
                Title = "No matching components",
                Description = $"No ArcDesign component matched \"{query.Trim()}\". Try \"Chart\", \"Button\", \"Mobile\", or \"AI\".",
                ActionLabel = "Clear Search",
                OnAction = () => _searchQuery.Value = string.Empty
            };
            mountCtx.MountChild(empty, host, ref _catalogDisposables);
            empty.ApplyTheme(arena, cfg);
            _mountedCatalogCards.Add(empty);
            StyleResolver.ResolveTree(arena, host);
            arena.MarkDirty(host, DirtyFlags.Layout | DirtyFlags.Paint);
            return;
        }

        // Layout cards cleanly: WideCard gets a full-width row; regular cards pair 2-per-row with min-width: 0px.
        NodeId currentPairRow = NodeId.None;
        var itemsInPairRow = 0;

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var demoComp = entry.Factory(galleryCtx);

            var card = new ArcCard
            {
                Title = entry.ComponentName,
                Subtitle = entry.Summary,
                Variant = ArcCardVariant.Default,
                Compact = cfg.CurrentConfig.Density == ArcDensity.Compact
            };
            card.SetSlot("extra", ArcComponentCatalog.ChildSlot(() => new ArcBadge { Text = entry.GroupName, Status = ArcStatus.Info }));
            card.SetSlot("default", (ref ComponentMountContext c, NodeId p, NodeId before, ref DisposableBag d) =>
            {
                c.MountChild(demoComp, p, ref d, before);
            });

            if (entry.WideCard)
            {
                currentPairRow = NodeId.None;
                itemsInPairRow = 0;

                var fullRow = arena.CreateNode(ElementTag.Div, $"CatalogWideRow:{entry.ComponentName}");
                ref var rExt = ref LayoutStyleTable.Edit(arena, fullRow);
                rExt.Display = LayoutDisplayMode.Flex;
                rExt.HasFlexDirection = true;
                rExt.FlexDirection = FlexDirection.Column;
                rExt.HasFlexShrink = true;
                rExt.FlexShrink = 0f;
                rExt.MinWidth = LayoutLength.Px(0f);
                arena.AppendChild(host, fullRow);

                mountCtx.MountChild(card, fullRow, ref _catalogDisposables);
            }
            else
            {
                if (currentPairRow.IsNone || itemsInPairRow >= 2)
                {
                    currentPairRow = arena.CreateNode(ElementTag.Div, "CatalogPairRow");
                    ref var pExt = ref LayoutStyleTable.Edit(arena, currentPairRow);
                    pExt.Display = LayoutDisplayMode.Flex;
                    pExt.HasFlexDirection = true;
                    pExt.FlexDirection = FlexDirection.Row;
                    pExt.HasAlignItems = true;
                    pExt.AlignItems = AlignItems.Stretch;
                    pExt.HasFlexShrink = true;
                    pExt.FlexShrink = 0f;
                    pExt.SetGap(12f);
                    arena.AppendChild(host, currentPairRow);
                    itemsInPairRow = 0;
                }

                var cell = arena.CreateNode(ElementTag.Div, $"CatalogCell:{entry.ComponentName}");
                ref var cExt = ref LayoutStyleTable.Edit(arena, cell);
                cExt.Display = LayoutDisplayMode.Flex;
                cExt.HasFlexDirection = true;
                cExt.FlexDirection = FlexDirection.Column;
                cExt.FlexBasis = LayoutLength.Px(0f);
                cExt.MinWidth = LayoutLength.Px(0f);
                StyleResolver.SetInlineStyle(arena, cell, new StyleDeclaration { FlexGrow = 1f });
                arena.AppendChild(currentPairRow, cell);

                mountCtx.MountChild(card, cell, ref _catalogDisposables);
                itemsInPairRow++;
            }

            card.ApplyTheme(arena, cfg);
            _mountedCatalogCards.Add(card);
        }

        // Balance an odd trailing card so it doesn't stretch awkwardly across 100% width.
        if (!currentPairRow.IsNone && itemsInPairRow == 1)
        {
            var spacer = arena.CreateNode(ElementTag.Div, "CatalogCellSpacer");
            ref var sExt = ref LayoutStyleTable.Edit(arena, spacer);
            sExt.Display = LayoutDisplayMode.Flex;
            sExt.FlexBasis = LayoutLength.Px(0f);
            sExt.MinWidth = LayoutLength.Px(0f);
            StyleResolver.SetInlineStyle(arena, spacer, new StyleDeclaration { FlexGrow = 1f });
            arena.AppendChild(currentPairRow, spacer);
        }

        ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, cache, cfg);
        StyleResolver.ResolveTree(arena, host);
        arena.MarkDirty(host, DirtyFlags.Layout | DirtyFlags.Paint);
    }
}
