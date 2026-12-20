using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.ArcGallery;

/// <summary>Category pages available in <see cref="ArcGalleryShowcase"/>, covering all 276 ArcDesign components.</summary>
public enum ArcGalleryPage : byte
{
    Overview = 0,
    Buttons = 1,
    Toggles = 2,
    Inputs = 3,
    Selects = 4,
    Overlays = 5,
    Feedback = 6,
    CardsContent = 7,
    Tables = 8,
    Charts = 9,
    AdvancedCharts = 10,
    LayoutMedia = 11,
    Editors = 12,
    Workspace = 13,
    Special = 14,
    Ai = 15,
    Blocks = 16,
    Mobile = 17
}

/// <summary>Sidebar category descriptor with component count and icon.</summary>
public sealed record ArcGalleryCategoryInfo(
    ArcGalleryPage Page,
    string Title,
    ArcIconName Icon,
    int ComponentCount,
    string Subtitle);

/// <summary>Runtime services passed to catalog factories so every demo component is genuinely interactive.</summary>
public sealed class ArcGalleryContext
{
    public required ArcConfigProvider Config { get; init; }
    public PortalOverlayManager? Overlays { get; init; }
    public IClipboard? Clipboard { get; init; }
    public required Action<string> LogInteraction { get; init; }
    public bool IsCompact => Config.CurrentConfig.Density == ArcDensity.Compact;
}

/// <summary>Single strongly-typed, zero-reflection catalog entry for one ArcDesign component.</summary>
public sealed record ArcCatalogEntry(
    string ComponentName,
    Type ComponentType,
    ArcGalleryPage Category,
    string GroupName,
    string Summary,
    bool WideCard,
    Func<ArcGalleryContext, WowComponent> Factory);

/// <summary>
/// Lightweight host component that mounts a trigger button alongside an overlay/modal/drawer/sheet component
/// so users can click to open and interact with full-screen or floating components without blocking initial page view.
/// </summary>
public sealed class ArcOverlayDemoHost : ArcComponentBase
{
    private readonly string _triggerText;
    private readonly string _hintText;
    private readonly WowComponent _overlayComponent;
    private readonly Action _onOpen;
    private readonly Action? _onToggleExtra;
    private readonly string? _extraButtonText;
    private readonly ArcScopedState<string> _statusText = new("Ready — click to preview");

    public ArcOverlayDemoHost(
        string triggerText,
        string hintText,
        WowComponent overlayComponent,
        Action onOpen,
        string? extraButtonText = null,
        Action? onToggleExtra = null)
    {
        _triggerText = triggerText;
        _hintText = hintText;
        _overlayComponent = overlayComponent;
        _onOpen = onOpen;
        _extraButtonText = extraButtonText;
        _onToggleExtra = onToggleExtra;
    }

    public void SetStatus(string status) => _statusText.Value = status;

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);
        _statusText.Attach(ref disposables);

        var root = ctx.CreateElement(ElementTag.Div, "ArcOverlayDemoHost");
        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.Display = LayoutDisplayMode.Flex;
        rootExt.HasFlexDirection = true;
        rootExt.FlexDirection = FlexDirection.Column;
        rootExt.SetGap(8f);

        var row = ctx.CreateElement(ElementTag.Div, "ArcOverlayDemoRow");
        ref var rowExt = ref LayoutStyleTable.Edit(arena, row);
        rowExt.Display = LayoutDisplayMode.Flex;
        rowExt.HasFlexDirection = true;
        rowExt.FlexDirection = FlexDirection.Row;
        rowExt.HasAlignItems = true;
        rowExt.AlignItems = AlignItems.Center;
        rowExt.FlexWrap = FlexWrap.Wrap;
        rowExt.SetGap(8f);
        arena.AppendChild(root, row);

        var openBtn = new ArcButton
        {
            Text = _triggerText,
            Variant = ArcButtonVariant.Primary,
            Size = ArcControlSize.Small,
            Icon = ArcIconName.ExternalLink,
            OnClick = () =>
            {
                _statusText.Value = "Opened";
                _onOpen();
            }
        };

        var childList = new List<WowComponent>(3) { openBtn };
        var childCtx = ctx.ForChildContainer();
        MountDeclarativeChildren([openBtn], ref childCtx, row, ref disposables);

        if (!string.IsNullOrEmpty(_extraButtonText) && _onToggleExtra is not null)
        {
            var extraBtn = new ArcButton
            {
                Text = _extraButtonText,
                Variant = ArcButtonVariant.Outline,
                Size = ArcControlSize.Small,
                OnClick = _onToggleExtra
            };
            childList.Add(extraBtn);
            MountDeclarativeChildren([extraBtn], ref childCtx, row, ref disposables);
        }

        var statusNode = ctx.CreateElement(ElementTag.Text, "ArcOverlayDemoStatus");
        arena.AppendChild(root, statusNode);
        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(statusNode))
            {
                arena.SetText(statusNode, $"{_hintText} · {_statusText.Value}");
                StyleResolver.SetInlineStyle(arena, statusNode, new StyleDeclaration
                {
                    FontSize = 12f,
                    Color = CurrentArcToken.TextSecondary
                });
            }
        }, ReactiveScheduler.Current));

        MountDeclarativeChildren([_overlayComponent], ref childCtx, root, ref disposables);
        BindConfigThemeIfPresent(arena, root, ref disposables);
        return root;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        // Styling is delegated to child ArcDesign components and inline text token styling.
    }
}

/// <summary>
/// Simple horizontal or vertical flex wrapper for composing multiple demo components inside one catalog card.
/// </summary>
public sealed class ArcDemoGroup : ArcComponentBase
{
    private readonly IReadOnlyList<WowComponent> _children;
    private readonly bool _horizontal;
    private readonly float _gap;

    public ArcDemoGroup(IReadOnlyList<WowComponent> children, bool horizontal = false, float gap = 8f)
    {
        _children = children;
        _horizontal = horizontal;
        _gap = gap;
    }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);
        var root = ctx.CreateElement(ElementTag.Div, "ArcDemoGroup");
        ref var ext = ref LayoutStyleTable.Edit(arena, root);
        ext.Display = LayoutDisplayMode.Flex;
        ext.HasFlexDirection = true;
        ext.FlexDirection = _horizontal ? FlexDirection.Row : FlexDirection.Column;
        if (_horizontal)
        {
            ext.FlexWrap = FlexWrap.Wrap;
            ext.HasAlignItems = true;
            ext.AlignItems = AlignItems.Center;
        }
        ext.SetGap(_gap);

        var childCtx = ctx.ForChildContainer();
        MountDeclarativeChildren(_children, ref childCtx, root, ref disposables);
        BindConfigThemeIfPresent(arena, root, ref disposables);
        return root;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
    }
}

/// <summary>
/// Exhaustive zero-reflection catalog covering all 276 <see cref="WowUI.ArcDesign"/> components.
/// </summary>
public static partial class ArcComponentCatalog
{
    private static IReadOnlyList<ArcCatalogEntry>? s_allEntries;
    private static IReadOnlyList<ArcGalleryCategoryInfo>? s_categories;

    /// <summary>All 276 ArcDesign catalog entries.</summary>
    public static IReadOnlyList<ArcCatalogEntry> AllEntries => s_allEntries ??= BuildAllEntries();

    /// <summary>Sidebar category metadata (Overview + 17 category groups summing to 276 components).</summary>
    public static IReadOnlyList<ArcGalleryCategoryInfo> Categories => s_categories ??= BuildCategories();

    /// <summary>Returns all catalog entries belonging to <paramref name="page"/>.</summary>
    public static IReadOnlyList<ArcCatalogEntry> GetEntriesForPage(ArcGalleryPage page)
    {
        var all = AllEntries;
        var list = new List<ArcCatalogEntry>(32);
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Category == page)
            {
                list.Add(all[i]);
            }
        }
        return list;
    }

    /// <summary>Filters all 276 components by case-insensitive substring against name, group, or summary.</summary>
    public static IReadOnlyList<ArcCatalogEntry> Search(string? query)
    {
        var q = query?.Trim();
        if (string.IsNullOrEmpty(q)) return Array.Empty<ArcCatalogEntry>();
        var all = AllEntries;
        var list = new List<ArcCatalogEntry>(24);
        for (var i = 0; i < all.Count; i++)
        {
            var e = all[i];
            if (e.ComponentName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.GroupName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Summary.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(e);
            }
        }
        return list;
    }

    private static ArcCatalogEntry[] BuildAllEntries()
    {
        var list = new List<ArcCatalogEntry>(280);
        AddCoreControlEntries(list);
        AddDataAndChartEntries(list);
        AddWorkspaceSpecialAiEntries(list);
        AddBlocksAndMobileEntries(list);
        return list.ToArray();
    }

    private static IReadOnlyList<ArcGalleryCategoryInfo> BuildCategories() =>
    [
        new(ArcGalleryPage.Overview, "Overview", ArcIconName.LayoutGrid, 276, "Featured highlights, live charts & theme controls"),
        new(ArcGalleryPage.Buttons, "Buttons & Theme", ArcIconName.Sparkles, 13, "Icons (1), ThemeProvider (1), Buttons (11)"),
        new(ArcGalleryPage.Toggles, "Toggles & Sliders", ArcIconName.SlidersHorizontal, 14, "Toggles (9), Sliders & Ranges (5)"),
        new(ArcGalleryPage.Inputs, "Inputs & Forms", ArcIconName.Type, 20, "TextFields (9), SpecialInputs (9), Forms (2)"),
        new(ArcGalleryPage.Selects, "Selects & Pickers", ArcIconName.ListFilter, 15, "Selects (9), Date/Time/Color Pickers (6)"),
        new(ArcGalleryPage.Overlays, "Overlays & Menus", ArcIconName.Layers, 11, "Overlays (7), Context/Dropdown/Radial/User Menus (4)"),
        new(ArcGalleryPage.Feedback, "Feedback & Nav", ArcIconName.Bell, 19, "Messages (5), Navigation (4), Progress (7), Gestures (3)"),
        new(ArcGalleryPage.CardsContent, "Cards & Content", ArcIconName.FileText, 19, "Cards (4), Avatars (4), Activity (2), Expand (5), Content (4)"),
        new(ArcGalleryPage.Tables, "Tables & DataGrid", ArcIconName.Table, 10, "Tables/Tree/Filters/JSON (9), Spreadsheet DataGrid (1)"),
        new(ArcGalleryPage.Charts, "Charts (14)", ArcIconName.ChartBar, 14, "All 14 GPU VectorPath charts with live hover tooltips"),
        new(ArcGalleryPage.AdvancedCharts, "Adv. Charts (9)", ArcIconName.Activity, 9, "All 9 advanced GPU charts with live hover tooltips"),
        new(ArcGalleryPage.LayoutMedia, "Layout, Media & Art", ArcIconName.Image, 22, "Layout (7), Media (4), TextEffects (6), QR (1), Illustrations (4)"),
        new(ArcGalleryPage.Editors, "Editors & Media Pro", ArcIconName.Code, 13, "Editors (4), Code/Diff/RichText/Terminal/PDF/Audio/Video/A2UI (9)"),
        new(ArcGalleryPage.Workspace, "Dock, Flow & Ribbon", ArcIconName.GitBranch, 15, "IDE Dock (6), Workflow DAG (3), Office Ribbon (6)"),
        new(ArcGalleryPage.Special, "Special (28)", ArcIconName.Sparkles, 28, "Glass, Holo, MagnifyDock, ActivityRings, TimeDial, Voice & more"),
        new(ArcGalleryPage.Ai, "AI Suite (22)", ArcIconName.Brain, 22, "Agent Plan, ContextWindow tooltip, CommandPalette, CostCalc & more"),
        new(ArcGalleryPage.Blocks, "Blocks & Screens", ArcIconName.PanelLeft, 16, "Full SaaS screens, auth, pricing, checkout, kanban & dashboards"),
        new(ArcGalleryPage.Mobile, "Mobile Suite", ArcIconName.Smartphone, 16, "Touch-first 44px/36px navigation, sheets, PIN, wheel & swipe")
    ];

    internal static WowSlot TextSlot(string text, float fontSize = 13f) =>
        (ref ComponentMountContext c, NodeId parent, NodeId before, ref DisposableBag _) =>
        {
            var node = c.CreateElement(ElementTag.Text, "DemoSlotText");
            c.Arena.SetText(node, text);
            StyleResolver.SetInlineStyle(c.Arena, node, new StyleDeclaration { FontSize = fontSize });
            c.AttachChild(parent, node, before);
        };

    internal static WowSlot ChildSlot(Func<WowComponent> factory) =>
        (ref ComponentMountContext c, NodeId parent, NodeId before, ref DisposableBag d) =>
        {
            var child = factory();
            c.MountChild(child, parent, ref d, before);
        };
}
