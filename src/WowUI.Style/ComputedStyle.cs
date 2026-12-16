using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// CSS selector specificity tuple (IDs, class-like selectors, type selectors) used for cascade ordering.
/// </summary>
public readonly record struct SelectorSpecificity(ushort IdCount, ushort ClassLikeCount, ushort TypeCount)
    : IComparable<SelectorSpecificity>
{
    /// <summary>Zero specificity (universal selector).</summary>
    public static readonly SelectorSpecificity Zero = new(0, 0, 0);

    /// <summary>Creates a specificity value from non-negative component counts.</summary>
    public static SelectorSpecificity FromCounts(int idCount, int classLikeCount, int typeCount) => new(
        (ushort)Math.Clamp(idCount, 0, ushort.MaxValue),
        (ushort)Math.Clamp(classLikeCount, 0, ushort.MaxValue),
        (ushort)Math.Clamp(typeCount, 0, ushort.MaxValue));

    /// <summary>Compares this specificity to another in standard CSS (A, B, C) lexicographic order.</summary>
    public int CompareTo(SelectorSpecificity other)
    {
        var cmp = IdCount.CompareTo(other.IdCount);
        if (cmp != 0) return cmp;
        cmp = ClassLikeCount.CompareTo(other.ClassLikeCount);
        if (cmp != 0) return cmp;
        return TypeCount.CompareTo(other.TypeCount);
    }

    public static bool operator <(SelectorSpecificity left, SelectorSpecificity right) => left.CompareTo(right) < 0;
    public static bool operator <=(SelectorSpecificity left, SelectorSpecificity right) => left.CompareTo(right) <= 0;
    public static bool operator >(SelectorSpecificity left, SelectorSpecificity right) => left.CompareTo(right) > 0;
    public static bool operator >=(SelectorSpecificity left, SelectorSpecificity right) => left.CompareTo(right) >= 0;
}

/// <summary>
/// Full computed style snapshot resolved from defaults, cascaded stylesheet rules, and Layer-2 inline overrides.
/// </summary>
public struct ComputedStyle
{
    public bool IsFlexRow;
    public bool HasExplicitWidth;
    public bool HasExplicitHeight;
    public float Width;
    public float Height;
    public float Gap;
    public float FlexGrow;
    public EdgeInsets Padding;
    public EdgeInsets Margin;
    public EdgeInsets Border;
    public byte JustifyContent;
    public byte AlignItems;

    public uint BackgroundRgba;
    public uint BorderColorRgba;
    public uint TextColorRgba;
    public float BorderRadius;
    public float FontSize;
    public float Opacity;
    public float TranslateX;
    public float TranslateY;
    public uint ThemeHash;

    /// <summary>Initial CSS default values before any stylesheet rule or inline override is applied.</summary>
    public static ComputedStyle Default => new()
    {
        TextColorRgba = NodeVisualStyle.Default.TextColorRgba,
        FontSize = NodeVisualStyle.Default.FontSize,
        Opacity = NodeVisualStyle.Default.Opacity
    };

    internal static ComputedStyle FromArena(NodeArena arena, NodeId node)
    {
        ref var layout = ref arena.GetLayoutSpec(node);
        ref var visual = ref arena.GetVisualStyle(node);
        return new ComputedStyle
        {
            IsFlexRow = layout.IsFlexRow,
            HasExplicitWidth = layout.HasExplicitWidth,
            HasExplicitHeight = layout.HasExplicitHeight,
            Width = layout.Width,
            Height = layout.Height,
            Gap = layout.Gap,
            FlexGrow = layout.FlexGrow,
            Padding = layout.Padding,
            Margin = layout.Margin,
            Border = layout.Border,
            JustifyContent = layout.JustifyContent,
            AlignItems = layout.AlignItems,
            BackgroundRgba = visual.BackgroundRgba,
            BorderColorRgba = visual.BorderColorRgba,
            TextColorRgba = visual.TextColorRgba,
            BorderRadius = visual.BorderRadius,
            FontSize = visual.FontSize,
            Opacity = visual.Opacity,
            TranslateX = visual.TranslateX,
            TranslateY = visual.TranslateY,
            ThemeHash = visual.ThemeHash
        };
    }
}

/// <summary>
/// Per-arena SoA side table storing generation-validated computed styles and Layer-2 inline overrides
/// without adding style-layer dependencies into WowUI.Core.
/// </summary>
internal sealed class ArenaStyleState
{
    private static readonly ConditionalWeakTable<NodeArena, ArenaStyleState> Tables = new();

    private byte[] _generations;
    private ComputedStyle[] _computed;
    private bool[] _hasComputed;
    private ComputedStyle[] _ruleComputed;
    private bool[] _hasRuleComputed;
    private StyleDeclaration?[] _inlineStyles;

    private ArenaStyleState(int initialCapacity)
    {
        var cap = Math.Max(16, initialCapacity);
        _generations = new byte[cap];
        _computed = new ComputedStyle[cap];
        _hasComputed = new bool[cap];
        _ruleComputed = new ComputedStyle[cap];
        _hasRuleComputed = new bool[cap];
        _inlineStyles = new StyleDeclaration?[cap];
    }

    public static ArenaStyleState GetOrCreate(NodeArena arena)
        => Tables.GetValue(arena, static a => new ArenaStyleState(a.Capacity));

    public static bool TryGet(NodeArena arena, out ArenaStyleState? state)
        => Tables.TryGetValue(arena, out state);

    public int EnsureSlot(NodeArena arena, NodeId node)
    {
        // Validates that node is alive in this arena (throws if destroyed/invalid).
        _ = arena.GetDirty(node);

        var idx = node.Index;
        if (idx >= _generations.Length)
        {
            Grow(Math.Max(arena.Capacity, idx + 1));
        }

        if (_generations[idx] != node.Generation)
        {
            _generations[idx] = node.Generation;
            _computed[idx] = ComputedStyle.Default;
            _hasComputed[idx] = false;
            _ruleComputed[idx] = ComputedStyle.Default;
            _hasRuleComputed[idx] = false;
            _inlineStyles[idx] = null;
        }

        return idx;
    }

    public ComputedStyle GetComputed(NodeArena arena, NodeId node)
    {
        var idx = EnsureSlot(arena, node);
        return _hasComputed[idx] ? _computed[idx] : ComputedStyle.FromArena(arena, node);
    }

    public void SetRuleAndComputed(int slot, in ComputedStyle ruleComputed, in ComputedStyle finalComputed)
    {
        _ruleComputed[slot] = ruleComputed;
        _hasRuleComputed[slot] = true;
        _computed[slot] = finalComputed;
        _hasComputed[slot] = true;
    }

    public StyleDeclaration? GetInlineRaw(int slot) => _inlineStyles[slot];

    public StyleDeclaration? CloneInline(NodeArena arena, NodeId node)
    {
        var idx = EnsureSlot(arena, node);
        var existing = _inlineStyles[idx];
        if (existing is null) return null;

        var copy = new StyleDeclaration();
        copy.CopyFrom(existing);
        return copy;
    }

    public ComputedStyle SetInlineAndRecompute(NodeArena arena, NodeId node, StyleDeclaration? inlineStyle)
    {
        var idx = EnsureSlot(arena, node);
        if (!_hasRuleComputed[idx])
        {
            _ruleComputed[idx] = ComputedStyle.FromArena(arena, node);
            _hasRuleComputed[idx] = true;
        }

        if (inlineStyle is null)
        {
            _inlineStyles[idx] = null;
        }
        else
        {
            var slotDecl = _inlineStyles[idx] ??= new StyleDeclaration();
            slotDecl.CopyFrom(inlineStyle);
        }

        var next = _ruleComputed[idx];
        _inlineStyles[idx]?.ApplyTo(ref next);
        _computed[idx] = next;
        _hasComputed[idx] = true;
        return next;
    }

    public void RecordInlineTransform(NodeArena arena, NodeId node, float translateX, float translateY, float opacity)
    {
        var idx = EnsureSlot(arena, node);
        if (!_hasRuleComputed[idx])
        {
            _ruleComputed[idx] = ComputedStyle.FromArena(arena, node);
            _hasRuleComputed[idx] = true;
        }

        var slotDecl = _inlineStyles[idx] ??= new StyleDeclaration();
        slotDecl.TranslateX = translateX;
        slotDecl.TranslateY = translateY;
        slotDecl.Opacity = opacity;

        var next = _hasComputed[idx] ? _computed[idx] : ComputedStyle.FromArena(arena, node);
        next.TranslateX = translateX;
        next.TranslateY = translateY;
        next.Opacity = opacity;
        _computed[idx] = next;
        _hasComputed[idx] = true;
    }

    private void Grow(int requiredCapacity)
    {
        var newCap = _generations.Length;
        while (newCap < requiredCapacity)
        {
            newCap *= 2;
        }

        Array.Resize(ref _generations, newCap);
        Array.Resize(ref _computed, newCap);
        Array.Resize(ref _hasComputed, newCap);
        Array.Resize(ref _ruleComputed, newCap);
        Array.Resize(ref _hasRuleComputed, newCap);
        Array.Resize(ref _inlineStyles, newCap);
    }
}
