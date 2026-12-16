using System.Collections.Concurrent;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Classifies CSS property mutations so color-only theme switches skip layout completely.
/// </summary>
[Flags]
public enum StyleChangeImpact : byte
{
    None = 0,
    CompositorOnly = 1 << 0,
    PaintOnly = 1 << 1,
    LayoutAffecting = 1 << 2
}

/// <summary>Global integer interning table for CSS class/scope names (zero string comparisons on hot paths).</summary>
public static class CssAtomRegistry
{
    private static readonly ConcurrentDictionary<string, ushort> _toAtom = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<ushort, string> _toName = new();
    private static int _nextId;

    public static ushort Intern(string name)
    {
        return _toAtom.GetOrAdd(name, static key =>
        {
            var id = (ushort)Interlocked.Increment(ref _nextId);
            _toName[id] = key;
            return id;
        });
    }

    public static string? GetName(ushort atom) => _toName.TryGetValue(atom, out var name) ? name : null;
}

public readonly record struct ComponentStyleKey(ushort ScopeId, string Name)
{
    public static ComponentStyleKey Register(string name) => new(CssAtomRegistry.Intern($"scope:{name}"), name);
}

public readonly record struct StyleSheetHandle(uint Value)
{
    public static readonly StyleSheetHandle None = new(0);
}

public sealed class StyleDeclaration
{
    public Optional<bool> IsFlexRow { get; set; }
    public Optional<float> Width { get; set; }
    public Optional<float> Height { get; set; }
    public Optional<float> Gap { get; set; }
    public Optional<float> FlexGrow { get; set; }
    public Optional<EdgeInsets> Padding { get; set; }
    public Optional<EdgeInsets> Margin { get; set; }
    public Optional<EdgeInsets> Border { get; set; }
    public Optional<ColorRgba> Background { get; set; }
    public Optional<ColorRgba> BorderColor { get; set; }
    public Optional<ColorRgba> Color { get; set; }
    public Optional<float> BorderRadius { get; set; }
    public Optional<float> FontSize { get; set; }
    public Optional<float> Opacity { get; set; }
    public Optional<float> TranslateX { get; set; }
    public Optional<float> TranslateY { get; set; }
    public Optional<byte> JustifyContent { get; set; }
    public Optional<byte> AlignItems { get; set; }
}

public sealed record StyleRule(
    ushort PrimaryClassAtom,
    ushort ExtraClassAtom,
    ElementStateFlags RequiredState,
    StyleDeclaration Declarations);

public sealed class ResolvedStyleSheet(ushort scopeId, uint themeHash, IReadOnlyList<StyleRule> rules)
{
    public ushort ScopeId { get; } = scopeId;
    public uint ThemeHash { get; } = themeHash;
    public IReadOnlyList<StyleRule> Rules { get; } = rules;
}

/// <summary>
/// Fluent zero-string CSS-in-C# builder used both by Roslyn-compiled .wowui &lt;style&gt; blocks and pure C# AntD components.
/// </summary>
public sealed class StyleSheetBuilder(ushort scopeId, uint themeHash = 0)
{
    private readonly List<StyleRule> _rules = new();

    public RuleBuilder Rule(ushort primaryClassAtom, ushort extraClassAtom = 0, ElementStateFlags state = ElementStateFlags.None)
    {
        var decl = new StyleDeclaration();
        var rule = new StyleRule(primaryClassAtom, extraClassAtom, state, decl);
        _rules.Add(rule);
        return new RuleBuilder(this, primaryClassAtom, extraClassAtom, state, decl);
    }

    public ResolvedStyleSheet Build() => new(scopeId, themeHash, _rules.ToArray());

    public readonly struct RuleBuilder(
        StyleSheetBuilder owner,
        ushort primaryClass,
        ushort extraClass,
        ElementStateFlags state,
        StyleDeclaration decl)
    {
        public RuleBuilder FlexRow() { decl.IsFlexRow = true; return this; }
        public RuleBuilder FlexColumn() { decl.IsFlexRow = false; return this; }
        public RuleBuilder Width(float px) { decl.Width = px; return this; }
        public RuleBuilder Height(float px) { decl.Height = px; return this; }
        public RuleBuilder Gap(float px) { decl.Gap = px; return this; }
        public RuleBuilder FlexGrow(float grow) { decl.FlexGrow = grow; return this; }
        public RuleBuilder Padding(float all) { decl.Padding = EdgeInsets.All(all); return this; }
        public RuleBuilder Padding(float vertical, float horizontal) { decl.Padding = EdgeInsets.Symmetric(vertical, horizontal); return this; }
        public RuleBuilder Margin(float all) { decl.Margin = EdgeInsets.All(all); return this; }
        public RuleBuilder Border(float width, ColorRgba color) { decl.Border = EdgeInsets.All(width); decl.BorderColor = color; return this; }
        public RuleBuilder Background(ColorRgba color) { decl.Background = color; return this; }
        public RuleBuilder BorderColor(ColorRgba color) { decl.BorderColor = color; return this; }
        public RuleBuilder Color(ColorRgba color) { decl.Color = color; return this; }
        public RuleBuilder BorderRadius(float px) { decl.BorderRadius = px; return this; }
        public RuleBuilder FontSize(float px) { decl.FontSize = px; return this; }
        public RuleBuilder Opacity(float alpha) { decl.Opacity = alpha; return this; }
        public RuleBuilder Translate(float x, float y) { decl.TranslateX = x; decl.TranslateY = y; return this; }
        public RuleBuilder JustifyCenter() { decl.JustifyContent = 1; return this; }
        public RuleBuilder AlignCenter() { decl.AlignItems = 2; return this; }

        public RuleBuilder When(ElementStateFlags nestedState, Action<RuleBuilder> configure)
        {
            var nested = owner.Rule(primaryClass, extraClass, state | nestedState);
            configure(nested);
            return this;
        }
    }
}

public delegate ResolvedStyleSheet TokenStyleFactory<TToken>(in TToken token);

/// <summary>
/// AntD-style hash cache: 10,000 instances of a component under the same theme evaluate CSS-in-C# rules only ONCE.
/// </summary>
public sealed class StyleSheetCache
{
    private readonly record struct CacheKey(uint ThemeHash, ushort ScopeId, uint ComponentTokenHash);

    private readonly Dictionary<CacheKey, StyleSheetHandle> _keyToHandle = new();
    private readonly Dictionary<StyleSheetHandle, ResolvedStyleSheet> _sheets = new();
    private uint _nextHandle = 1;

    public int CachedSheetCount => _sheets.Count;
    public long CacheHits { get; private set; }
    public long CacheMisses { get; private set; }

    public StyleSheetHandle GetOrCreate<TToken>(
        in ResolvedTheme theme,
        ComponentStyleKey styleKey,
        in TToken token,
        uint componentTokenHash,
        TokenStyleFactory<TToken> factory)
    {
        var key = new CacheKey(theme.ThemeHash, styleKey.ScopeId, componentTokenHash);
        if (_keyToHandle.TryGetValue(key, out var existing))
        {
            CacheHits++;
            return existing;
        }

        CacheMisses++;
        var sheet = factory(in token);
        var handle = new StyleSheetHandle(_nextHandle++);
        _keyToHandle[key] = handle;
        _sheets[handle] = sheet;
        return handle;
    }

    public bool TryGetSheet(StyleSheetHandle handle, out ResolvedStyleSheet? sheet)
        => _sheets.TryGetValue(handle, out sheet);
}

/// <summary>
/// Applies Layer-1 Token StyleSheets and Layer-2 high-frequency Inline overrides to NodeArena with impact classification.
/// </summary>
public static class StyleResolver
{
    public static StyleChangeImpact ApplyStyleSheet(NodeArena arena, NodeId node, ResolvedStyleSheet sheet)
    {
        var classes = arena.GetClassAtoms(node);
        var state = arena.GetState(node);
        ref var layout = ref arena.GetLayoutSpec(node);
        ref var visual = ref arena.GetVisualStyle(node);
        ref var box = ref arena.GetBoxModel(node);

        var impact = StyleChangeImpact.None;

        foreach (var rule in sheet.Rules)
        {
            if (rule.PrimaryClassAtom != 0 && !classes.Contains(rule.PrimaryClassAtom)) continue;
            if (rule.ExtraClassAtom != 0 && !classes.Contains(rule.ExtraClassAtom)) continue;
            if ((state & rule.RequiredState) != rule.RequiredState) continue;

            var d = rule.Declarations;
            if (d.IsFlexRow.HasValue && layout.IsFlexRow != d.IsFlexRow.Value) { layout.IsFlexRow = d.IsFlexRow.Value; impact |= StyleChangeImpact.LayoutAffecting; }
            if (d.Width.HasValue) { layout.HasExplicitWidth = true; if (layout.Width != d.Width.Value) { layout.Width = d.Width.Value; impact |= StyleChangeImpact.LayoutAffecting; } }
            if (d.Height.HasValue) { layout.HasExplicitHeight = true; if (layout.Height != d.Height.Value) { layout.Height = d.Height.Value; impact |= StyleChangeImpact.LayoutAffecting; } }
            if (d.Gap.HasValue && layout.Gap != d.Gap.Value) { layout.Gap = d.Gap.Value; impact |= StyleChangeImpact.LayoutAffecting; }
            if (d.FlexGrow.HasValue && layout.FlexGrow != d.FlexGrow.Value) { layout.FlexGrow = d.FlexGrow.Value; impact |= StyleChangeImpact.LayoutAffecting; }
            if (d.Padding.HasValue && layout.Padding != d.Padding.Value) { layout.Padding = d.Padding.Value; box.Padding = d.Padding.Value; impact |= StyleChangeImpact.LayoutAffecting; }
            if (d.Margin.HasValue && layout.Margin != d.Margin.Value) { layout.Margin = d.Margin.Value; box.Margin = d.Margin.Value; impact |= StyleChangeImpact.LayoutAffecting; }
            if (d.Border.HasValue && layout.Border != d.Border.Value) { layout.Border = d.Border.Value; box.Border = d.Border.Value; impact |= StyleChangeImpact.LayoutAffecting; }
            if (d.JustifyContent.HasValue && layout.JustifyContent != d.JustifyContent.Value) { layout.JustifyContent = d.JustifyContent.Value; impact |= StyleChangeImpact.LayoutAffecting; }
            if (d.AlignItems.HasValue && layout.AlignItems != d.AlignItems.Value) { layout.AlignItems = d.AlignItems.Value; impact |= StyleChangeImpact.LayoutAffecting; }

            if (d.Background.HasValue && visual.BackgroundRgba != d.Background.Value.Packed) { visual.BackgroundRgba = d.Background.Value.Packed; impact |= StyleChangeImpact.PaintOnly; }
            if (d.BorderColor.HasValue && visual.BorderColorRgba != d.BorderColor.Value.Packed) { visual.BorderColorRgba = d.BorderColor.Value.Packed; impact |= StyleChangeImpact.PaintOnly; }
            if (d.Color.HasValue && visual.TextColorRgba != d.Color.Value.Packed) { visual.TextColorRgba = d.Color.Value.Packed; impact |= StyleChangeImpact.PaintOnly; }
            if (d.BorderRadius.HasValue && visual.BorderRadius != d.BorderRadius.Value) { visual.BorderRadius = d.BorderRadius.Value; impact |= StyleChangeImpact.PaintOnly; }
            if (d.FontSize.HasValue && visual.FontSize != d.FontSize.Value) { visual.FontSize = d.FontSize.Value; impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly; }

            if (d.Opacity.HasValue && visual.Opacity != d.Opacity.Value) { visual.Opacity = d.Opacity.Value; impact |= StyleChangeImpact.CompositorOnly; }
            if (d.TranslateX.HasValue && visual.TranslateX != d.TranslateX.Value) { visual.TranslateX = d.TranslateX.Value; impact |= StyleChangeImpact.CompositorOnly; }
            if (d.TranslateY.HasValue && visual.TranslateY != d.TranslateY.Value) { visual.TranslateY = d.TranslateY.Value; impact |= StyleChangeImpact.CompositorOnly; }
        }

        visual.ThemeHash = sheet.ThemeHash;
        var dirty = DirtyFlags.None;
        if ((impact & StyleChangeImpact.LayoutAffecting) != 0) dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        else if ((impact & StyleChangeImpact.PaintOnly) != 0) dirty |= DirtyFlags.Paint;
        else if ((impact & StyleChangeImpact.CompositorOnly) != 0) dirty |= DirtyFlags.Compositor;

        if (dirty != DirtyFlags.None) arena.MarkDirty(node, dirty);
        arena.ClearDirty(node, DirtyFlags.Style);
        return impact;
    }

    /// <summary>Layer-2 fast path: applies high-frequency dynamic transforms/opacity without touching StyleSheet cache.</summary>
    public static void SetInlineTransform(NodeArena arena, NodeId node, float translateX, float translateY, float opacity = 1f)
    {
        ref var visual = ref arena.GetVisualStyle(node);
        visual.TranslateX = translateX;
        visual.TranslateY = translateY;
        visual.Opacity = opacity;
        arena.MarkDirty(node, DirtyFlags.Compositor);
    }
}
