using WowUI.Core;
using WowUI.Lucide.Icons;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.Browser;

/// <summary>
/// On-demand Lucide v1.94.0 showcase card mounted inside <see cref="BrowserShowcaseHost"/> to verify
/// WebAssembly Skwasm (<see cref="WowUI.Rendering.Web.SkiaWasmRenderBackend"/>) rendering of stroked icons,
/// two-layer <c>fill="currentColor"</c> icons, custom <c>Fill</c>, <c>AbsoluteStrokeWidth</c>, rotation,
/// interactive clicks, and live AntD Light/Dark <c>currentColor</c> inheritance without rooting the full catalog.
/// </summary>
public sealed class BrowserLucideCard : WowComponent
{
    private static readonly ComponentStyleKey CardStyleKey = ComponentStyleKey.Register("BrowserLucideCard");
    private static readonly ushort ClassCard = CssAtomRegistry.Intern("lucide-wasm-card");
    private static readonly ushort ClassHeader = CssAtomRegistry.Intern("lucide-wasm-header");
    private static readonly ushort ClassTitle = CssAtomRegistry.Intern("lucide-wasm-title");
    private static readonly ushort ClassBadge = CssAtomRegistry.Intern("lucide-wasm-badge");
    private static readonly ushort ClassRow = CssAtomRegistry.Intern("lucide-wasm-row");
    private static readonly ushort ClassTile = CssAtomRegistry.Intern("lucide-wasm-tile");
    private static readonly ushort ClassTileLabel = CssAtomRegistry.Intern("lucide-wasm-tile-label");

    private readonly List<LucideIconBase> _icons = new(20);
    private readonly Signal<string> _statusBadge = new("Click any icon | Alias: LucideHome -> LucideHouse");

    /// <summary>Invoked when a Lucide icon tile is clicked so the browser host can schedule a fresh frame.</summary>
    public Action<string>? OnIconClicked { get; set; }

    /// <summary>Live status label displayed in the card header badge.</summary>
    public Signal<string> StatusBadge => _statusBadge;

    /// <summary>Number of mounted Lucide icon components inside this card.</summary>
    public int IconCount => _icons.Count;

    /// <inheritdoc />
    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _icons.Clear();

        var card = ctx.CreateElement(ElementTag.Div, "BrowserLucideCard");
        StyleResolver.SetNodeScope(arena, card, CardStyleKey.ScopeId);
        arena.ToggleClass(card, ClassCard, true);

        var header = ctx.CreateElement(ElementTag.Div, "LucideWasmHeader");
        StyleResolver.SetNodeScope(arena, header, CardStyleKey.ScopeId);
        arena.ToggleClass(header, ClassHeader, true);
        ctx.AttachChild(card, header);

        var title = ctx.CreateText(header, "Lucide Icons v1.94.0 (Skwasm GPU Vectors - On-Demand 20 / 2,199)", "LucideWasmTitle");
        StyleResolver.SetNodeScope(arena, title, CardStyleKey.ScopeId);
        arena.ToggleClass(title, ClassTitle, true);

        var badge = ctx.CreateText(header, _statusBadge.Peek(), "LucideWasmBadge");
        StyleResolver.SetNodeScope(arena, badge, CardStyleKey.ScopeId);
        arena.ToggleClass(badge, ClassBadge, true);
        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(badge))
            {
                arena.SetText(badge, _statusBadge.Value);
            }
        }, scheduler));

        // Row 1: 10 standard stroked icons inheriting Light/Dark CSS currentColor (including official alias LucideHome).
        var row1 = CreateRow(ref ctx, card, "LucideWasmRow1");
        MountTile(ref ctx, row1, "House", new LucideHouse { Size = 24f });
        MountTile(ref ctx, row1, "Home*", new LucideHome { Size = 24f });
        MountTile(ref ctx, row1, "Search", new LucideSearch { Size = 24f });
        MountTile(ref ctx, row1, "Settings", new LucideSettings { Size = 24f });
        MountTile(ref ctx, row1, "Rocket", new LucideRocket { Size = 24f });
        MountTile(ref ctx, row1, "Sparkles", new LucideSparkles { Size = 24f });
        MountTile(ref ctx, row1, "Terminal", new LucideTerminal { Size = 24f });
        MountTile(ref ctx, row1, "Shield", new LucideShieldCheck { Size = 24f });
        MountTile(ref ctx, row1, "Sun", new LucideSun { Size = 24f });
        MountTile(ref ctx, row1, "Moon", new LucideMoon { Size = 24f });

        // Row 2: 2-layer fill="currentColor", custom dual-tone Fill, AbsoluteStrokeWidth comparison, and Rotate.
        var row2 = CreateRow(ref ctx, card, "LucideWasmRow2");
        MountTile(ref ctx, row2, "Palette 2L", new LucidePalette { Size = 24f });
        MountTile(ref ctx, row2, "Brain 2L", new LucideBrainCircuit { Size = 24f });
        MountTile(ref ctx, row2, "Vault 2L", new LucideVault { Size = 24f });
        MountTile(ref ctx, row2, "Cpu", new LucideCpu { Size = 24f });
        MountTile(ref ctx, row2, "Layers", new LucideLayers { Size = 24f });
        MountTile(ref ctx, row2, "Heart Fill", new LucideHeart
        {
            Size = 24f,
            Color = ColorRgba.FromHex("#EB2F96"),
            Fill = ColorRgba.FromHex("#FFADD2")
        });
        MountTile(ref ctx, row2, "Star Fill", new LucideStar
        {
            Size = 24f,
            Color = ColorRgba.FromHex("#FAAD14"),
            Fill = ColorRgba.FromHex("#FFF1B8")
        });
        MountTile(ref ctx, row2, "32px Scale", new LucideCompass
        {
            Size = 32f,
            StrokeWidth = 2f,
            AbsoluteStrokeWidth = false
        });
        MountTile(ref ctx, row2, "32px Abs", new LucideCompass
        {
            Size = 32f,
            StrokeWidth = 2f,
            AbsoluteStrokeWidth = true
        });
        MountTile(ref ctx, row2, "Rotate 45", new LucideArrowRight
        {
            Size = 24f,
            Rotate = 45f,
            Color = ColorRgba.FromHex("#1677FF")
        });

        return card;
    }

    /// <summary>Registers and resolves the scoped Light/Dark theme stylesheet for this showcase card.</summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var handle = cache.GetOrCreate(in theme, CardStyleKey, in alias, 0u, static (in AliasToken token) =>
        {
            var b = new StyleSheetBuilder(CardStyleKey.ScopeId);

            b.Rule(ClassCard)
                .FlexColumn()
                .Height(228f)
                .Padding(token.PaddingMD)
                .Gap(10f)
                .Background(token.ColorBgContainer)
                .Border(1f, token.ColorBorderSecondary)
                .BorderRadius(token.BorderRadiusLG)
                .Color(token.ColorText);

            b.Rule(ClassHeader)
                .FlexRow()
                .Height(24f)
                .Gap(token.MarginSM)
                .JustifyContent(3)
                .AlignItems(2);

            b.Rule(ClassTitle)
                .FontSize(token.FontSizeLG)
                .Color(token.ColorText);

            b.Rule(ClassBadge)
                .FontSize(12f)
                .Color(token.ColorPrimary);

            b.Rule(ClassRow)
                .FlexRow()
                .Height(76f)
                .Gap(8f);

            b.Rule(ClassTile)
                .FlexColumn()
                .FlexGrow(1f)
                .Height(76f)
                .Padding(8f)
                .Gap(6f)
                .JustifyContent(1)
                .AlignItems(2)
                .Background(token.ColorBgElevated)
                .Border(1f, token.ColorBorderSecondary)
                .BorderRadius(token.BorderRadius)
                .Color(token.ColorText);

            b.Rule(ClassTile, state: ElementStateFlags.Hover)
                .BorderColor(token.ColorPrimaryHover)
                .Color(token.ColorPrimaryHover);

            b.Rule(ClassTileLabel)
                .FontSize(11f)
                .Color(token.ColorTextSecondary);

            return b.Build();
        });

        if (cache.TryGetSheet(handle, out var resolvedSheet) && resolvedSheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, resolvedSheet);
        }
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            StyleResolver.ResolveTree(arena, RootNode);
        }
    }

    private static NodeId CreateRow(ref ComponentMountContext ctx, NodeId parent, string debugName)
    {
        var row = ctx.CreateElement(ElementTag.Div, debugName);
        StyleResolver.SetNodeScope(ctx.Arena, row, CardStyleKey.ScopeId);
        ctx.Arena.ToggleClass(row, ClassRow, true);
        ctx.AttachChild(parent, row);
        return row;
    }

    private void MountTile(ref ComponentMountContext ctx, NodeId row, string label, LucideIconBase icon)
    {
        var arena = ctx.Arena;
        var tile = ctx.CreateElement(ElementTag.Div, $"LucideTile:{label}");
        StyleResolver.SetNodeScope(arena, tile, CardStyleKey.ScopeId);
        arena.ToggleClass(tile, ClassTile, true);
        ctx.AttachChild(row, tile);

        icon.OnClick = () => HandleTileClick(label);
        MountChild(icon, arena, tile);
        _icons.Add(icon);

        arena.AddEventListener(tile, EventKind.Click, e =>
        {
            if (e.Target != icon.RootNode)
            {
                HandleTileClick(label);
            }
        });

        var text = ctx.CreateText(tile, label, $"LucideLbl:{label}");
        StyleResolver.SetNodeScope(arena, text, CardStyleKey.ScopeId);
        arena.ToggleClass(text, ClassTileLabel, true);
    }

    private void HandleTileClick(string label)
    {
        _statusBadge.Value = $"Selected: {label} (Skwasm Interactive)";
        OnIconClicked?.Invoke(label);
    }
}
