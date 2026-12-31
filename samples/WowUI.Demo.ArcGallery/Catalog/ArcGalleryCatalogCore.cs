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
public sealed class ArcOverlayDemoHost(
    string triggerText,
    string hintText,
    WowComponent overlayComponent,
    Action onOpen,
    string? extraButtonText = null,
    Action? onToggleExtra = null) : ArcComponentBase
{
    private readonly string _triggerText = triggerText;
    private readonly string _hintText = hintText;
    private readonly WowComponent _overlayComponent = overlayComponent;
    private readonly Action _onOpen = onOpen;
    private readonly Action? _onToggleExtra = onToggleExtra;
    private readonly string? _extraButtonText = extraButtonText;
    private readonly ArcScopedState<string> _statusText = new("Ready — click to preview");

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
public sealed class ArcDemoGroup(IReadOnlyList<WowComponent> children, bool horizontal = false, float gap = 8f) : ArcComponentBase
{
    private readonly IReadOnlyList<WowComponent> _children = children;
    private readonly bool _horizontal = horizontal;
    private readonly float _gap = gap;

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
    /// <summary>All 276 ArcDesign catalog entries.</summary>
    public static IReadOnlyList<ArcCatalogEntry> AllEntries => field ??= BuildAllEntries();

    /// <summary>Sidebar category metadata (Overview + 17 category groups summing to 276 components).</summary>
    public static IReadOnlyList<ArcGalleryCategoryInfo> Categories => field ??= BuildCategories();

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
        if (string.IsNullOrEmpty(q)) return [];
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
        new(ArcGalleryPage.Overview, "Overview", ArcIconName.LayoutGrid, AllEntries.Count, "Featured highlights, live charts & theme controls"),
        new(ArcGalleryPage.Buttons, "Buttons & Theme", ArcIconName.Sparkles, GetEntriesForPage(ArcGalleryPage.Buttons).Count, "Icons, ThemeProvider & Buttons"),
        new(ArcGalleryPage.Toggles, "Toggles & Sliders", ArcIconName.SlidersHorizontal, GetEntriesForPage(ArcGalleryPage.Toggles).Count, "Toggles, Sliders & Ranges"),
        new(ArcGalleryPage.Inputs, "Inputs & Forms", ArcIconName.Type, GetEntriesForPage(ArcGalleryPage.Inputs).Count, "TextFields, SpecialInputs & Forms"),
        new(ArcGalleryPage.Selects, "Selects & Pickers", ArcIconName.ListFilter, GetEntriesForPage(ArcGalleryPage.Selects).Count, "Selects, Lookup & Date/Time/Color Pickers"),
        new(ArcGalleryPage.Overlays, "Overlays & Menus", ArcIconName.Layers, GetEntriesForPage(ArcGalleryPage.Overlays).Count, "Overlays & Context/Dropdown/Radial/User Menus"),
        new(ArcGalleryPage.Feedback, "Feedback & Nav", ArcIconName.Bell, GetEntriesForPage(ArcGalleryPage.Feedback).Count, "Messages, Navigation, Progress & Gestures"),
        new(ArcGalleryPage.CardsContent, "Cards & Content", ArcIconName.FileText, GetEntriesForPage(ArcGalleryPage.CardsContent).Count, "Cards, Avatars, Activity, Expand & Content"),
        new(ArcGalleryPage.Tables, "Tables & DataGrid", ArcIconName.Table, GetEntriesForPage(ArcGalleryPage.Tables).Count, "Tables/Tree/Filters/JSON & Spreadsheet DataGrid"),
        new(ArcGalleryPage.Charts, "Charts (14)", ArcIconName.ChartBar, GetEntriesForPage(ArcGalleryPage.Charts).Count, "All 14 GPU VectorPath charts with live hover tooltips"),
        new(ArcGalleryPage.AdvancedCharts, "Adv. Charts (9)", ArcIconName.Activity, GetEntriesForPage(ArcGalleryPage.AdvancedCharts).Count, "All 9 advanced GPU charts with live hover tooltips"),
        new(ArcGalleryPage.LayoutMedia, "Layout, Media & Art", ArcIconName.Image, GetEntriesForPage(ArcGalleryPage.LayoutMedia).Count, "Layout, Media, TextEffects, QR/Barcode & Illustrations"),
        new(ArcGalleryPage.Editors, "Editors & Media Pro", ArcIconName.Code, GetEntriesForPage(ArcGalleryPage.Editors).Count, "Editors, Code/Diff/RichText/Terminal/PDF/Audio/Video/A2UI"),
        new(ArcGalleryPage.Workspace, "Dock, Flow & Ribbon", ArcIconName.GitBranch, GetEntriesForPage(ArcGalleryPage.Workspace).Count, "IDE Dock, Workflow DAG & Office Ribbon"),
        new(ArcGalleryPage.Special, "Special (28)", ArcIconName.Sparkles, GetEntriesForPage(ArcGalleryPage.Special).Count, "Glass, Holo, MagnifyDock, ActivityRings, TimeDial, Voice & more"),
        new(ArcGalleryPage.Ai, "AI Suite (22)", ArcIconName.Brain, GetEntriesForPage(ArcGalleryPage.Ai).Count, "Agent Plan, ContextWindow tooltip, CommandPalette, CostCalc & more"),
        new(ArcGalleryPage.Blocks, "Blocks & Screens", ArcIconName.PanelLeft, GetEntriesForPage(ArcGalleryPage.Blocks).Count, "Full SaaS screens, auth, pricing, checkout, kanban & dashboards"),
        new(ArcGalleryPage.Mobile, "Mobile Suite", ArcIconName.Smartphone, GetEntriesForPage(ArcGalleryPage.Mobile).Count, "Touch-first 44px/36px navigation, sheets, PIN, wheel & swipe")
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
