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
            var next = Interlocked.Increment(ref _nextId);
            if (next <= 0 || next > ushort.MaxValue)
            {
                throw new InvalidOperationException(
                    $"CssAtomRegistry exceeded maximum 16-bit capacity ({ushort.MaxValue} unique CSS atoms).");
            }
            var id = (ushort)next;
            _toName[id] = key;
            return id;
        });
    }

    /// <summary>Looks up an already-interned atom ID for <paramref name="name"/> without allocating a new entry.</summary>
    public static bool TryGetId(string name, out ushort atom)
    {
        if (string.IsNullOrEmpty(name))
        {
            atom = 0;
            return false;
        }

        return _toAtom.TryGetValue(name, out atom);
    }

    /// <summary>Zero-allocation span lookup for an already-interned atom ID.</summary>
    public static bool TryGetId(ReadOnlySpan<char> name, out ushort atom)
    {
        if (name.IsEmpty)
        {
            atom = 0;
            return false;
        }

        return _toAtom.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out atom);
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
    private const ulong BitIsFlexRow = 1UL << 0;
    private const ulong BitWidth = 1UL << 1;
    private const ulong BitHeight = 1UL << 2;
    private const ulong BitGap = 1UL << 3;
    private const ulong BitFlexGrow = 1UL << 4;
    private const ulong BitPadding = 1UL << 5;
    private const ulong BitMargin = 1UL << 6;
    private const ulong BitBorder = 1UL << 7;
    private const ulong BitJustifyContent = 1UL << 8;
    private const ulong BitAlignItems = 1UL << 9;
    private const ulong BitBackground = 1UL << 10;
    private const ulong BitBorderColor = 1UL << 11;
    private const ulong BitColor = 1UL << 12;
    private const ulong BitBorderRadius = 1UL << 13;
    private const ulong BitFontSize = 1UL << 14;
    private const ulong BitFontWeight = 1UL << 15;
    private const ulong BitLineHeight = 1UL << 16;
    private const ulong BitOpacity = 1UL << 17;
    private const ulong BitTranslateX = 1UL << 18;
    private const ulong BitTranslateY = 1UL << 19;
    private const ulong BitWidthLength = 1UL << 20;
    private const ulong BitHeightLength = 1UL << 21;
    private const ulong BitGapLength = 1UL << 22;
    private const ulong BitPaddingLength = 1UL << 23;
    private const ulong BitMarginLength = 1UL << 24;
    private const ulong BitBorderLength = 1UL << 25;
    private const ulong BitBorderRadiusLength = 1UL << 26;
    private const ulong BitFontSizeLength = 1UL << 27;
    private const ulong BitBoxShadow = 1UL << 28;
    private const ulong BitScaleX = 1UL << 29;
    private const ulong BitScaleY = 1UL << 30;
    private const ulong BitRotationDeg = 1UL << 31;
    private const ulong BitTransitions = 1UL << 32;
    private const ulong BitAnimation = 1UL << 33;
    private const ulong BitFontFamily = 1UL << 34;
    private const ulong BitDirection = 1UL << 35;
    private const ulong BitBorderTop = 1UL << 36;
    private const ulong BitBorderRight = 1UL << 37;
    private const ulong BitBorderBottom = 1UL << 38;
    private const ulong BitBorderLeft = 1UL << 39;
    private const ulong BitBorderTopLength = 1UL << 40;
    private const ulong BitBorderRightLength = 1UL << 41;
    private const ulong BitBorderBottomLength = 1UL << 42;
    private const ulong BitBorderLeftLength = 1UL << 43;
    private const ulong BitBorderTopColor = 1UL << 44;
    private const ulong BitBorderRightColor = 1UL << 45;
    private const ulong BitBorderBottomColor = 1UL << 46;
    private const ulong BitBorderLeftColor = 1UL << 47;
    private const ulong BitTextAlign = 1UL << 48;
    private const ulong BitWhiteSpace = 1UL << 49;
    private const ulong BitTextOverflow = 1UL << 50;
    private const ulong BitBackgroundGradient = 1UL << 51;

    private const ulong LayoutGroupMask =
        BitIsFlexRow | BitWidth | BitWidthLength | BitHeight | BitHeightLength |
        BitGap | BitGapLength | BitFlexGrow | BitPadding | BitPaddingLength |
        BitMargin | BitMarginLength | BitBorder | BitBorderLength |
        BitBorderTop | BitBorderRight | BitBorderBottom | BitBorderLeft |
        BitBorderTopLength | BitBorderRightLength | BitBorderBottomLength | BitBorderLeftLength |
        BitJustifyContent | BitAlignItems | BitDirection | BitWhiteSpace;

    private const ulong VisualGroupMask =
        BitBackground | BitBackgroundGradient | BitBorderColor |
        BitBorderTopColor | BitBorderRightColor | BitBorderBottomColor | BitBorderLeftColor |
        BitColor | BitBorderRadius | BitBorderRadiusLength |
        BitFontSize | BitFontSizeLength | BitFontWeight | BitLineHeight | BitFontFamily |
        BitTextAlign | BitTextOverflow |
        BitOpacity | BitTranslateX | BitTranslateY | BitScaleX | BitScaleY | BitRotationDeg | BitBoxShadow;

    private const ulong MotionGroupMask = BitTransitions | BitAnimation;

    // Secondary property bitmask (_setMask2) for CSS-01+ extended style properties.
    private const ulong Bit2PaddingTop = 1UL << 0;
    private const ulong Bit2PaddingRight = 1UL << 1;
    private const ulong Bit2PaddingBottom = 1UL << 2;
    private const ulong Bit2PaddingLeft = 1UL << 3;
    private const ulong Bit2PaddingTopLength = 1UL << 4;
    private const ulong Bit2PaddingRightLength = 1UL << 5;
    private const ulong Bit2PaddingBottomLength = 1UL << 6;
    private const ulong Bit2PaddingLeftLength = 1UL << 7;
    private const ulong Bit2MarginTop = 1UL << 8;
    private const ulong Bit2MarginRight = 1UL << 9;
    private const ulong Bit2MarginBottom = 1UL << 10;
    private const ulong Bit2MarginLeft = 1UL << 11;
    private const ulong Bit2MarginTopLength = 1UL << 12;
    private const ulong Bit2MarginRightLength = 1UL << 13;
    private const ulong Bit2MarginBottomLength = 1UL << 14;
    private const ulong Bit2MarginLeftLength = 1UL << 15;
    private const ulong Bit2BorderStyle = 1UL << 16;
    private const ulong Bit2BorderTopStyle = 1UL << 17;
    private const ulong Bit2BorderRightStyle = 1UL << 18;
    private const ulong Bit2BorderBottomStyle = 1UL << 19;
    private const ulong Bit2BorderLeftStyle = 1UL << 20;
    private const ulong Bit2BackgroundCurrentColor = 1UL << 21;
    private const ulong Bit2BorderCurrentColor = 1UL << 22;
    private const ulong Bit2BorderTopCurrentColor = 1UL << 23;
    private const ulong Bit2BorderRightCurrentColor = 1UL << 24;
    private const ulong Bit2BorderBottomCurrentColor = 1UL << 25;
    private const ulong Bit2BorderLeftCurrentColor = 1UL << 26;
    private const ulong Bit2SkewX = 1UL << 27;
    private const ulong Bit2SkewY = 1UL << 28;
    private const ulong Bit2OriginX = 1UL << 29;
    private const ulong Bit2OriginY = 1UL << 30;
    private const ulong Bit2TransitionLonghand = 1UL << 31;
    private const ulong Bit2AnimationLonghand = 1UL << 32;
    private const ulong Bit2FontStyle = 1UL << 33;
    private const ulong Bit2TextDecorationLine = 1UL << 34;
    private const ulong Bit2TextDecorationColor = 1UL << 35;
    private const ulong Bit2TextTransform = 1UL << 36;
    private const ulong Bit2LetterSpacing = 1UL << 37;
    private const ulong Bit2WordBreak = 1UL << 38;
    private const ulong Bit2OverflowWrap = 1UL << 39;
    private const ulong Bit2TextShadow = 1UL << 40;
    private const ulong Bit2Visibility = 1UL << 41;
    private const ulong Bit2PointerEvents = 1UL << 42;
    private const ulong Bit2Cursor = 1UL << 43;
    private const ulong Bit2OutlineWidth = 1UL << 44;
    private const ulong Bit2OutlineStyle = 1UL << 45;
    private const ulong Bit2OutlineColor = 1UL << 46;
    private const ulong Bit2OutlineOffset = 1UL << 47;
    private const ulong Bit2BorderTopLeftRadius = 1UL << 48;
    private const ulong Bit2BorderTopRightRadius = 1UL << 49;
    private const ulong Bit2BorderBottomRightRadius = 1UL << 50;
    private const ulong Bit2BorderBottomLeftRadius = 1UL << 51;
    private const ulong Bit2CustomPropsOrVars = 1UL << 52;
    private const ulong Bit2TransformMatrix = 1UL << 53;
    private const ulong Bit2LetterSpacingLength = 1UL << 54;
    private const ulong Bit2OutlineOffsetLength = 1UL << 55;

    private const ulong LayoutGroupMask2 =
        Bit2PaddingTop | Bit2PaddingRight | Bit2PaddingBottom | Bit2PaddingLeft |
        Bit2PaddingTopLength | Bit2PaddingRightLength | Bit2PaddingBottomLength | Bit2PaddingLeftLength |
        Bit2MarginTop | Bit2MarginRight | Bit2MarginBottom | Bit2MarginLeft |
        Bit2MarginTopLength | Bit2MarginRightLength | Bit2MarginBottomLength | Bit2MarginLeftLength;

    private const ulong VisualGroupMask2 =
        Bit2BorderStyle | Bit2BorderTopStyle | Bit2BorderRightStyle | Bit2BorderBottomStyle | Bit2BorderLeftStyle |
        Bit2BackgroundCurrentColor | Bit2BorderCurrentColor |
        Bit2BorderTopCurrentColor | Bit2BorderRightCurrentColor | Bit2BorderBottomCurrentColor | Bit2BorderLeftCurrentColor |
        Bit2SkewX | Bit2SkewY | Bit2OriginX | Bit2OriginY |
        Bit2FontStyle | Bit2TextDecorationLine | Bit2TextDecorationColor | Bit2TextTransform |
        Bit2LetterSpacing | Bit2WordBreak | Bit2OverflowWrap | Bit2TextShadow |
        Bit2Visibility | Bit2PointerEvents | Bit2Cursor |
        Bit2OutlineWidth | Bit2OutlineStyle | Bit2OutlineColor | Bit2OutlineOffset |
        Bit2BorderTopLeftRadius | Bit2BorderTopRightRadius | Bit2BorderBottomRightRadius | Bit2BorderBottomLeftRadius |
        Bit2TransformMatrix | Bit2LetterSpacingLength | Bit2OutlineOffsetLength;

    private const ulong MotionGroupMask2 = Bit2TransitionLonghand | Bit2AnimationLonghand;

    private ulong _setMask;
    private ulong _setMask2;
    private Optional<bool> _isFlexRow;
    private Optional<float> _width;
    private Optional<CssLength> _widthLength;
    private Optional<float> _height;
    private Optional<CssLength> _heightLength;
    private Optional<float> _gap;
    private Optional<CssLength> _gapLength;
    private Optional<float> _flexGrow;
    private Optional<EdgeInsets> _padding;
    private Optional<CssEdgeInsets> _paddingLength;
    private Optional<EdgeInsets> _margin;
    private Optional<CssEdgeInsets> _marginLength;
    private Optional<EdgeInsets> _border;
    private Optional<CssEdgeInsets> _borderLength;
    private Optional<ColorRgba> _background;
    private Optional<ColorRgba> _borderColor;
    private Optional<ColorRgba> _color;
    private Optional<float> _borderRadius;
    private Optional<CssLength> _borderRadiusLength;
    private Optional<float> _fontSize;
    private Optional<CssLength> _fontSizeLength;
    private Optional<int> _fontWeight;
    private Optional<float> _lineHeight;
    private Optional<ushort> _fontFamilyAtom;
    private Optional<float> _opacity;
    private Optional<float> _translateX;
    private Optional<float> _translateY;
    private Optional<float> _scaleX;
    private Optional<float> _scaleY;
    private Optional<float> _rotationDeg;
    private Optional<byte> _justifyContent;
    private Optional<byte> _alignItems;
    private Optional<LayoutDirection> _direction;
    private Optional<BoxShadowToken> _boxShadow;
    private Optional<float> _borderTop;
    private Optional<float> _borderRight;
    private Optional<float> _borderBottom;
    private Optional<float> _borderLeft;
    private Optional<CssLength> _borderTopLength;
    private Optional<CssLength> _borderRightLength;
    private Optional<CssLength> _borderBottomLength;
    private Optional<CssLength> _borderLeftLength;
    private Optional<ColorRgba> _borderTopColor;
    private Optional<ColorRgba> _borderRightColor;
    private Optional<ColorRgba> _borderBottomColor;
    private Optional<ColorRgba> _borderLeftColor;
    private Optional<CssTextAlign> _textAlign;
    private Optional<CssWhiteSpace> _whiteSpace;
    private Optional<CssTextOverflow> _textOverflow;
    private Optional<string?> _backgroundGradientCss;
    private TransitionSpec[]? _transitions;
    private Optional<AnimationSpec> _animation;
    private Optional<float> _paddingTop;
    private Optional<float> _paddingRight;
    private Optional<float> _paddingBottom;
    private Optional<float> _paddingLeft;
    private Optional<CssLength> _paddingTopLength;
    private Optional<CssLength> _paddingRightLength;
    private Optional<CssLength> _paddingBottomLength;
    private Optional<CssLength> _paddingLeftLength;
    private Optional<float> _marginTop;
    private Optional<float> _marginRight;
    private Optional<float> _marginBottom;
    private Optional<float> _marginLeft;
    private Optional<CssLength> _marginTopLength;
    private Optional<CssLength> _marginRightLength;
    private Optional<CssLength> _marginBottomLength;
    private Optional<CssLength> _marginLeftLength;
    private Optional<CssBorderStyle> _borderStyle;
    private Optional<CssBorderStyle> _borderTopStyle;
    private Optional<CssBorderStyle> _borderRightStyle;
    private Optional<CssBorderStyle> _borderBottomStyle;
    private Optional<CssBorderStyle> _borderLeftStyle;
    private Optional<float> _skewXDeg;
    private Optional<float> _skewYDeg;
    private Optional<float> _originXRatio;
    private Optional<float> _originYRatio;
    private Optional<System.Numerics.Matrix3x2> _transformMatrix;
    private Optional<AnimatableProperty> _transitionProperty;
    private Optional<float> _transitionDurationMs;
    private Optional<CssEasing> _transitionTimingFunction;
    private Optional<float> _transitionDelayMs;
    private Optional<string?> _animationName;
    private Optional<float> _animationDurationMs;
    private Optional<CssEasing> _animationTimingFunction;
    private Optional<float> _animationDelayMs;
    private Optional<float> _animationIterationCount;
    private Optional<AnimationDirection> _animationDirection;
    private Optional<AnimationFillMode> _animationFillMode;
    private Optional<AnimationPlayState> _animationPlayState;
    private Optional<CssFontStyle> _fontStyle;
    private Optional<CssTextDecorationLine> _textDecorationLine;
    private Optional<ColorRgba> _textDecorationColor;
    private Optional<CssTextTransform> _textTransform;
    private Optional<float> _letterSpacing;
    private Optional<CssLength> _letterSpacingLength;
    private Optional<CssWordBreak> _wordBreak;
    private Optional<CssOverflowWrap> _overflowWrap;
    private Optional<TextShadowToken> _textShadow;
    private Optional<CssVisibility> _visibility;
    private Optional<CssPointerEvents> _pointerEvents;
    private Optional<CssCursor> _cursor;
    private Optional<float> _outlineWidth;
    private Optional<CssBorderStyle> _outlineStyle;
    private Optional<ColorRgba> _outlineColor;
    private Optional<float> _outlineOffset;
    private Optional<CssLength> _outlineOffsetLength;
    private Optional<float> _borderTopLeftRadius;
    private Optional<float> _borderTopRightRadius;
    private Optional<float> _borderBottomRightRadius;
    private Optional<float> _borderBottomLeftRadius;
    private Dictionary<string, string>? _customProperties;
    private List<(string Property, string RawValue)>? _varBindings;

    private void UpdateMask(ulong bit, bool hasValue)
    {
        if (hasValue) _setMask |= bit;
        else _setMask &= ~bit;
    }

    private void UpdateMask2(ulong bit, bool hasValue)
    {
        if (hasValue) _setMask2 |= bit;
        else _setMask2 &= ~bit;
    }

    public Optional<bool> IsFlexRow { get => _isFlexRow; set { _isFlexRow = value; UpdateMask(BitIsFlexRow, value.HasValue); } }
    public Optional<float> Width { get => _width; set { _width = value; UpdateMask(BitWidth, value.HasValue); } }
    public Optional<CssLength> WidthLength { get => _widthLength; set { _widthLength = value; UpdateMask(BitWidthLength, value.HasValue); } }
    public Optional<float> Height { get => _height; set { _height = value; UpdateMask(BitHeight, value.HasValue); } }
    public Optional<CssLength> HeightLength { get => _heightLength; set { _heightLength = value; UpdateMask(BitHeightLength, value.HasValue); } }
    public Optional<float> Gap { get => _gap; set { _gap = value; UpdateMask(BitGap, value.HasValue); } }
    public Optional<CssLength> GapLength { get => _gapLength; set { _gapLength = value; UpdateMask(BitGapLength, value.HasValue); } }
    public Optional<float> FlexGrow { get => _flexGrow; set { _flexGrow = value; UpdateMask(BitFlexGrow, value.HasValue); } }
    public Optional<EdgeInsets> Padding { get => _padding; set { _padding = value; UpdateMask(BitPadding, value.HasValue); } }
    public Optional<CssEdgeInsets> PaddingLength { get => _paddingLength; set { _paddingLength = value; UpdateMask(BitPaddingLength, value.HasValue); } }
    public Optional<EdgeInsets> Margin { get => _margin; set { _margin = value; UpdateMask(BitMargin, value.HasValue); } }
    public Optional<CssEdgeInsets> MarginLength { get => _marginLength; set { _marginLength = value; UpdateMask(BitMarginLength, value.HasValue); } }
    public Optional<EdgeInsets> Border { get => _border; set { _border = value; UpdateMask(BitBorder, value.HasValue); } }
    public Optional<CssEdgeInsets> BorderLength { get => _borderLength; set { _borderLength = value; UpdateMask(BitBorderLength, value.HasValue); } }
    public Optional<ColorRgba> Background { get => _background; set { _background = value; UpdateMask(BitBackground, value.HasValue); } }
    public Optional<ColorRgba> BorderColor { get => _borderColor; set { _borderColor = value; UpdateMask(BitBorderColor, value.HasValue); } }
    public Optional<ColorRgba> Color { get => _color; set { _color = value; UpdateMask(BitColor, value.HasValue); } }
    public Optional<float> BorderRadius { get => _borderRadius; set { _borderRadius = value; UpdateMask(BitBorderRadius, value.HasValue); } }
    public Optional<CssLength> BorderRadiusLength { get => _borderRadiusLength; set { _borderRadiusLength = value; UpdateMask(BitBorderRadiusLength, value.HasValue); } }
    public Optional<float> FontSize { get => _fontSize; set { _fontSize = value; UpdateMask(BitFontSize, value.HasValue); } }
    public Optional<CssLength> FontSizeLength { get => _fontSizeLength; set { _fontSizeLength = value; UpdateMask(BitFontSizeLength, value.HasValue); } }
    public Optional<int> FontWeight { get => _fontWeight; set { _fontWeight = value; UpdateMask(BitFontWeight, value.HasValue); } }
    public Optional<float> LineHeight { get => _lineHeight; set { _lineHeight = value; UpdateMask(BitLineHeight, value.HasValue); } }

    /// <summary>Interned CSS <c>font-family</c> atom (see <see cref="FontFamilyAtomRegistry"/>).</summary>
    public Optional<ushort> FontFamilyAtom { get => _fontFamilyAtom; set { _fontFamilyAtom = value; UpdateMask(BitFontFamily, value.HasValue); } }

    /// <summary>Convenience CSS <c>font-family</c> string getter/setter backed by <see cref="FontFamilyAtom"/>.</summary>
    public string? FontFamily
    {
        get => _fontFamilyAtom.HasValue ? FontFamilyAtomRegistry.Resolve(_fontFamilyAtom.Value) : null;
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                FontFamilyAtom = Optional<ushort>.None;
            }
            else
            {
                var atom = FontFamilyAtomRegistry.Intern(value);
                FontFamilyAtom = atom != 0 ? new Optional<ushort>(true, atom) : Optional<ushort>.None;
            }
        }
    }

    public Optional<float> Opacity { get => _opacity; set { _opacity = value; UpdateMask(BitOpacity, value.HasValue); } }
    public Optional<float> TranslateX { get => _translateX; set { _translateX = value; UpdateMask(BitTranslateX, value.HasValue); } }
    public Optional<float> TranslateY { get => _translateY; set { _translateY = value; UpdateMask(BitTranslateY, value.HasValue); } }
    public Optional<float> ScaleX { get => _scaleX; set { _scaleX = value; UpdateMask(BitScaleX, value.HasValue); } }
    public Optional<float> ScaleY { get => _scaleY; set { _scaleY = value; UpdateMask(BitScaleY, value.HasValue); } }
    public Optional<float> RotationDeg { get => _rotationDeg; set { _rotationDeg = value; UpdateMask(BitRotationDeg, value.HasValue); } }
    public Optional<byte> JustifyContent { get => _justifyContent; set { _justifyContent = value; UpdateMask(BitJustifyContent, value.HasValue); } }
    public Optional<byte> AlignItems { get => _alignItems; set { _alignItems = value; UpdateMask(BitAlignItems, value.HasValue); } }

    /// <summary>Inherited CSS <c>direction</c> (<see cref="LayoutDirection.Ltr"/> or <see cref="LayoutDirection.Rtl"/>).</summary>
    public Optional<LayoutDirection> Direction { get => _direction; set { _direction = value; UpdateMask(BitDirection, value.HasValue); } }

    public Optional<BoxShadowToken> BoxShadow { get => _boxShadow; set { _boxShadow = value; UpdateMask(BitBoxShadow, value.HasValue); } }
    public Optional<float> BorderTop { get => _borderTop; set { _borderTop = value; UpdateMask(BitBorderTop, value.HasValue); } }
    public Optional<float> BorderRight { get => _borderRight; set { _borderRight = value; UpdateMask(BitBorderRight, value.HasValue); } }
    public Optional<float> BorderBottom { get => _borderBottom; set { _borderBottom = value; UpdateMask(BitBorderBottom, value.HasValue); } }
    public Optional<float> BorderLeft { get => _borderLeft; set { _borderLeft = value; UpdateMask(BitBorderLeft, value.HasValue); } }
    public Optional<CssLength> BorderTopLength { get => _borderTopLength; set { _borderTopLength = value; UpdateMask(BitBorderTopLength, value.HasValue); } }
    public Optional<CssLength> BorderRightLength { get => _borderRightLength; set { _borderRightLength = value; UpdateMask(BitBorderRightLength, value.HasValue); } }
    public Optional<CssLength> BorderBottomLength { get => _borderBottomLength; set { _borderBottomLength = value; UpdateMask(BitBorderBottomLength, value.HasValue); } }
    public Optional<CssLength> BorderLeftLength { get => _borderLeftLength; set { _borderLeftLength = value; UpdateMask(BitBorderLeftLength, value.HasValue); } }
    public Optional<ColorRgba> BorderTopColor { get => _borderTopColor; set { _borderTopColor = value; UpdateMask(BitBorderTopColor, value.HasValue); } }
    public Optional<ColorRgba> BorderRightColor { get => _borderRightColor; set { _borderRightColor = value; UpdateMask(BitBorderRightColor, value.HasValue); } }
    public Optional<ColorRgba> BorderBottomColor { get => _borderBottomColor; set { _borderBottomColor = value; UpdateMask(BitBorderBottomColor, value.HasValue); } }
    public Optional<ColorRgba> BorderLeftColor { get => _borderLeftColor; set { _borderLeftColor = value; UpdateMask(BitBorderLeftColor, value.HasValue); } }
    public Optional<CssTextAlign> TextAlign { get => _textAlign; set { _textAlign = value; UpdateMask(BitTextAlign, value.HasValue); } }
    public Optional<CssWhiteSpace> WhiteSpace { get => _whiteSpace; set { _whiteSpace = value; UpdateMask(BitWhiteSpace, value.HasValue); } }
    public Optional<CssTextOverflow> TextOverflow { get => _textOverflow; set { _textOverflow = value; UpdateMask(BitTextOverflow, value.HasValue); } }
    public Optional<string?> BackgroundGradientCss { get => _backgroundGradientCss; set { _backgroundGradientCss = value; UpdateMask(BitBackgroundGradient, value.HasValue); } }
    public Optional<float> PaddingTop { get => _paddingTop; set { _paddingTop = value; UpdateMask2(Bit2PaddingTop, value.HasValue); } }
    public Optional<float> PaddingRight { get => _paddingRight; set { _paddingRight = value; UpdateMask2(Bit2PaddingRight, value.HasValue); } }
    public Optional<float> PaddingBottom { get => _paddingBottom; set { _paddingBottom = value; UpdateMask2(Bit2PaddingBottom, value.HasValue); } }
    public Optional<float> PaddingLeft { get => _paddingLeft; set { _paddingLeft = value; UpdateMask2(Bit2PaddingLeft, value.HasValue); } }
    public Optional<CssLength> PaddingTopLength { get => _paddingTopLength; set { _paddingTopLength = value; UpdateMask2(Bit2PaddingTopLength, value.HasValue); } }
    public Optional<CssLength> PaddingRightLength { get => _paddingRightLength; set { _paddingRightLength = value; UpdateMask2(Bit2PaddingRightLength, value.HasValue); } }
    public Optional<CssLength> PaddingBottomLength { get => _paddingBottomLength; set { _paddingBottomLength = value; UpdateMask2(Bit2PaddingBottomLength, value.HasValue); } }
    public Optional<CssLength> PaddingLeftLength { get => _paddingLeftLength; set { _paddingLeftLength = value; UpdateMask2(Bit2PaddingLeftLength, value.HasValue); } }
    public Optional<float> MarginTop { get => _marginTop; set { _marginTop = value; UpdateMask2(Bit2MarginTop, value.HasValue); } }
    public Optional<float> MarginRight { get => _marginRight; set { _marginRight = value; UpdateMask2(Bit2MarginRight, value.HasValue); } }
    public Optional<float> MarginBottom { get => _marginBottom; set { _marginBottom = value; UpdateMask2(Bit2MarginBottom, value.HasValue); } }
    public Optional<float> MarginLeft { get => _marginLeft; set { _marginLeft = value; UpdateMask2(Bit2MarginLeft, value.HasValue); } }
    public Optional<CssLength> MarginTopLength { get => _marginTopLength; set { _marginTopLength = value; UpdateMask2(Bit2MarginTopLength, value.HasValue); } }
    public Optional<CssLength> MarginRightLength { get => _marginRightLength; set { _marginRightLength = value; UpdateMask2(Bit2MarginRightLength, value.HasValue); } }
    public Optional<CssLength> MarginBottomLength { get => _marginBottomLength; set { _marginBottomLength = value; UpdateMask2(Bit2MarginBottomLength, value.HasValue); } }
    public Optional<CssLength> MarginLeftLength { get => _marginLeftLength; set { _marginLeftLength = value; UpdateMask2(Bit2MarginLeftLength, value.HasValue); } }
    public Optional<CssBorderStyle> BorderStyle { get => _borderStyle; set { _borderStyle = value; UpdateMask2(Bit2BorderStyle, value.HasValue); } }
    public Optional<CssBorderStyle> BorderTopStyle { get => _borderTopStyle; set { _borderTopStyle = value; UpdateMask2(Bit2BorderTopStyle, value.HasValue); } }
    public Optional<CssBorderStyle> BorderRightStyle { get => _borderRightStyle; set { _borderRightStyle = value; UpdateMask2(Bit2BorderRightStyle, value.HasValue); } }
    public Optional<CssBorderStyle> BorderBottomStyle { get => _borderBottomStyle; set { _borderBottomStyle = value; UpdateMask2(Bit2BorderBottomStyle, value.HasValue); } }
    public Optional<CssBorderStyle> BorderLeftStyle { get => _borderLeftStyle; set { _borderLeftStyle = value; UpdateMask2(Bit2BorderLeftStyle, value.HasValue); } }
    public bool BackgroundUsesCurrentColor { get => (_setMask2 & Bit2BackgroundCurrentColor) != 0UL; set => UpdateMask2(Bit2BackgroundCurrentColor, value); }
    public bool BorderColorUsesCurrentColor { get => (_setMask2 & Bit2BorderCurrentColor) != 0UL; set => UpdateMask2(Bit2BorderCurrentColor, value); }
    public bool BorderTopColorUsesCurrentColor { get => (_setMask2 & Bit2BorderTopCurrentColor) != 0UL; set => UpdateMask2(Bit2BorderTopCurrentColor, value); }
    public bool BorderRightColorUsesCurrentColor { get => (_setMask2 & Bit2BorderRightCurrentColor) != 0UL; set => UpdateMask2(Bit2BorderRightCurrentColor, value); }
    public bool BorderBottomColorUsesCurrentColor { get => (_setMask2 & Bit2BorderBottomCurrentColor) != 0UL; set => UpdateMask2(Bit2BorderBottomCurrentColor, value); }
    public bool BorderLeftColorUsesCurrentColor { get => (_setMask2 & Bit2BorderLeftCurrentColor) != 0UL; set => UpdateMask2(Bit2BorderLeftCurrentColor, value); }
    public Optional<float> SkewXDeg { get => _skewXDeg; set { _skewXDeg = value; UpdateMask2(Bit2SkewX, value.HasValue); } }
    public Optional<float> SkewYDeg { get => _skewYDeg; set { _skewYDeg = value; UpdateMask2(Bit2SkewY, value.HasValue); } }
    public Optional<float> OriginXRatio { get => _originXRatio; set { _originXRatio = value; UpdateMask2(Bit2OriginX, value.HasValue); } }
    public Optional<float> OriginYRatio { get => _originYRatio; set { _originYRatio = value; UpdateMask2(Bit2OriginY, value.HasValue); } }
    public Optional<System.Numerics.Matrix3x2> TransformMatrix { get => _transformMatrix; set { _transformMatrix = value; UpdateMask2(Bit2TransformMatrix, value.HasValue); } }
    public Optional<AnimatableProperty> TransitionProperty { get => _transitionProperty; set { _transitionProperty = value; RefreshTransitionLonghandMask(); } }
    public Optional<float> TransitionDurationMs { get => _transitionDurationMs; set { _transitionDurationMs = value; RefreshTransitionLonghandMask(); } }
    public Optional<CssEasing> TransitionTimingFunction { get => _transitionTimingFunction; set { _transitionTimingFunction = value; RefreshTransitionLonghandMask(); } }
    public Optional<float> TransitionDelayMs { get => _transitionDelayMs; set { _transitionDelayMs = value; RefreshTransitionLonghandMask(); } }
    public Optional<string?> AnimationName { get => _animationName; set { _animationName = value; RefreshAnimationLonghandMask(); } }
    public Optional<float> AnimationDurationMs { get => _animationDurationMs; set { _animationDurationMs = value; RefreshAnimationLonghandMask(); } }
    public Optional<CssEasing> AnimationTimingFunction { get => _animationTimingFunction; set { _animationTimingFunction = value; RefreshAnimationLonghandMask(); } }
    public Optional<float> AnimationDelayMs { get => _animationDelayMs; set { _animationDelayMs = value; RefreshAnimationLonghandMask(); } }
    public Optional<float> AnimationIterationCount { get => _animationIterationCount; set { _animationIterationCount = value; RefreshAnimationLonghandMask(); } }
    public Optional<AnimationDirection> AnimationDirection { get => _animationDirection; set { _animationDirection = value; RefreshAnimationLonghandMask(); } }
    public Optional<AnimationFillMode> AnimationFillMode { get => _animationFillMode; set { _animationFillMode = value; RefreshAnimationLonghandMask(); } }
    public Optional<AnimationPlayState> AnimationPlayState { get => _animationPlayState; set { _animationPlayState = value; RefreshAnimationLonghandMask(); } }
    public Optional<CssFontStyle> FontStyle { get => _fontStyle; set { _fontStyle = value; UpdateMask2(Bit2FontStyle, value.HasValue); } }
    public Optional<CssTextDecorationLine> TextDecorationLine { get => _textDecorationLine; set { _textDecorationLine = value; UpdateMask2(Bit2TextDecorationLine, value.HasValue); } }
    public Optional<ColorRgba> TextDecorationColor { get => _textDecorationColor; set { _textDecorationColor = value; UpdateMask2(Bit2TextDecorationColor, value.HasValue); } }
    public Optional<CssTextTransform> TextTransform { get => _textTransform; set { _textTransform = value; UpdateMask2(Bit2TextTransform, value.HasValue); } }
    public Optional<float> LetterSpacing { get => _letterSpacing; set { _letterSpacing = value; UpdateMask2(Bit2LetterSpacing, value.HasValue); } }
    public Optional<CssLength> LetterSpacingLength { get => _letterSpacingLength; set { _letterSpacingLength = value; UpdateMask2(Bit2LetterSpacingLength, value.HasValue); } }
    public Optional<CssWordBreak> WordBreak { get => _wordBreak; set { _wordBreak = value; UpdateMask2(Bit2WordBreak, value.HasValue); } }
    public Optional<CssOverflowWrap> OverflowWrap { get => _overflowWrap; set { _overflowWrap = value; UpdateMask2(Bit2OverflowWrap, value.HasValue); } }
    public Optional<TextShadowToken> TextShadow { get => _textShadow; set { _textShadow = value; UpdateMask2(Bit2TextShadow, value.HasValue); } }
    public Optional<CssVisibility> Visibility { get => _visibility; set { _visibility = value; UpdateMask2(Bit2Visibility, value.HasValue); } }
    public Optional<CssPointerEvents> PointerEvents { get => _pointerEvents; set { _pointerEvents = value; UpdateMask2(Bit2PointerEvents, value.HasValue); } }
    public Optional<CssCursor> Cursor { get => _cursor; set { _cursor = value; UpdateMask2(Bit2Cursor, value.HasValue); } }
    public Optional<float> OutlineWidth { get => _outlineWidth; set { _outlineWidth = value; UpdateMask2(Bit2OutlineWidth, value.HasValue); } }
    public Optional<CssBorderStyle> OutlineStyle { get => _outlineStyle; set { _outlineStyle = value; UpdateMask2(Bit2OutlineStyle, value.HasValue); } }
    public Optional<ColorRgba> OutlineColor { get => _outlineColor; set { _outlineColor = value; UpdateMask2(Bit2OutlineColor, value.HasValue); } }
    public Optional<float> OutlineOffset { get => _outlineOffset; set { _outlineOffset = value; UpdateMask2(Bit2OutlineOffset, value.HasValue); } }
    public Optional<CssLength> OutlineOffsetLength { get => _outlineOffsetLength; set { _outlineOffsetLength = value; UpdateMask2(Bit2OutlineOffsetLength, value.HasValue); } }
    public Optional<float> BorderTopLeftRadius { get => _borderTopLeftRadius; set { _borderTopLeftRadius = value; UpdateMask2(Bit2BorderTopLeftRadius, value.HasValue); } }
    public Optional<float> BorderTopRightRadius { get => _borderTopRightRadius; set { _borderTopRightRadius = value; UpdateMask2(Bit2BorderTopRightRadius, value.HasValue); } }
    public Optional<float> BorderBottomRightRadius { get => _borderBottomRightRadius; set { _borderBottomRightRadius = value; UpdateMask2(Bit2BorderBottomRightRadius, value.HasValue); } }
    public Optional<float> BorderBottomLeftRadius { get => _borderBottomLeftRadius; set { _borderBottomLeftRadius = value; UpdateMask2(Bit2BorderBottomLeftRadius, value.HasValue); } }

    internal bool HasCustomPropsOrVars => (_setMask2 & Bit2CustomPropsOrVars) != 0UL;
    internal Dictionary<string, string>? CustomProperties => _customProperties;
    internal List<(string Property, string RawValue)>? VarBindings => _varBindings;

    public void SetCustomProperty(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        (_customProperties ??= new Dictionary<string, string>(StringComparer.Ordinal))[name.Trim()] = value?.Trim() ?? string.Empty;
        UpdateMask2(Bit2CustomPropsOrVars, true);
    }

    public void AddVarBinding(string cssProperty, string rawValueWithVar)
    {
        if (string.IsNullOrWhiteSpace(cssProperty)) return;
        CssVariableResolver.s_applyExpandedHandler ??= CssVariableResolver.ApplyExpandedDeclaration;
        (_varBindings ??= new List<(string, string)>(2)).Add((cssProperty.Trim().ToLowerInvariant(), rawValueWithVar?.Trim() ?? string.Empty));
        UpdateMask2(Bit2CustomPropsOrVars, true);
    }

    private void RefreshTransitionLonghandMask()
        => UpdateMask2(Bit2TransitionLonghand, _transitionProperty.HasValue || _transitionDurationMs.HasValue || _transitionTimingFunction.HasValue || _transitionDelayMs.HasValue);

    private void RefreshAnimationLonghandMask()
        => UpdateMask2(Bit2AnimationLonghand, _animationName.HasValue || _animationDurationMs.HasValue || _animationTimingFunction.HasValue || _animationDelayMs.HasValue || _animationIterationCount.HasValue || _animationDirection.HasValue || _animationFillMode.HasValue || _animationPlayState.HasValue);

    /// <summary>Declarative CSS <c>transition</c> list applied to matching nodes.</summary>
    public IReadOnlyList<TransitionSpec>? Transitions
    {
        get => _transitions;
        set
        {
            if (value is null)
            {
                _transitions = null;
            }
            else if (value is TransitionSpec[] arr)
            {
                _transitions = arr;
            }
            else
            {
                var copy = new TransitionSpec[value.Count];
                for (var i = 0; i < value.Count; i++) copy[i] = value[i];
                _transitions = copy;
            }
            UpdateMask(BitTransitions, _transitions is not null);
        }
    }

    /// <summary>Declarative CSS <c>animation</c> specification referencing a registered <see cref="KeyframeAnimation"/>.</summary>
    public Optional<AnimationSpec> Animation
    {
        get => _animation;
        set
        {
            _animation = value;
            UpdateMask(BitAnimation, value.HasValue);
        }
    }

    internal bool HasMotion => (_setMask & MotionGroupMask) != 0UL || (_setMask2 & MotionGroupMask2) != 0UL;
    internal TransitionSpec[]? TransitionsArray => _transitions;

    internal void AddTransition(TransitionSpec spec)
    {
        if (_transitions is null || _transitions.Length == 0)
        {
            _transitions = [spec];
        }
        else
        {
            var next = new TransitionSpec[_transitions.Length + 1];
            Array.Copy(_transitions, next, _transitions.Length);
            next[_transitions.Length] = spec;
            _transitions = next;
        }
        UpdateMask(BitTransitions, hasValue: true);
    }

    internal void AddTransitions(ReadOnlySpan<TransitionSpec> specs)
    {
        if (specs.IsEmpty)
        {
            _transitions = Array.Empty<TransitionSpec>();
            UpdateMask(BitTransitions, hasValue: true);
            return;
        }
        if (_transitions is null || _transitions.Length == 0)
        {
            _transitions = specs.ToArray();
        }
        else
        {
            var next = new TransitionSpec[_transitions.Length + specs.Length];
            Array.Copy(_transitions, next, _transitions.Length);
            specs.CopyTo(next.AsSpan(_transitions.Length));
            _transitions = next;
        }
        UpdateMask(BitTransitions, hasValue: true);
    }

    internal void ApplyMotionTo(ref TransitionSpec[]? transitions, ref Optional<AnimationSpec> animation)
    {
        var mask = _setMask & MotionGroupMask;
        var mask2 = _setMask2 & MotionGroupMask2;
        if (mask == 0UL && mask2 == 0UL) return;

        if ((mask & BitTransitions) != 0UL) transitions = _transitions;
        if ((mask2 & Bit2TransitionLonghand) != 0UL)
        {
            if (transitions is { Length: > 0 })
            {
                var merged = new TransitionSpec[transitions.Length];
                for (var i = 0; i < transitions.Length; i++)
                {
                    var t = transitions[i];
                    merged[i] = new TransitionSpec(
                        _transitionProperty.HasValue ? _transitionProperty.Value : t.Property,
                        _transitionDurationMs.HasValue ? _transitionDurationMs.Value : t.DurationMs,
                        _transitionDelayMs.HasValue ? _transitionDelayMs.Value : t.DelayMs,
                        _transitionTimingFunction.HasValue ? _transitionTimingFunction.Value : t.Easing);
                }
                transitions = merged;
            }
            else if (_transitionProperty.HasValue || _transitionDurationMs.HasValue)
            {
                var prop = _transitionProperty.HasValue ? _transitionProperty.Value : AnimatableProperty.All;
                var dur = _transitionDurationMs.HasValue ? _transitionDurationMs.Value : 0f;
                var del = _transitionDelayMs.HasValue ? _transitionDelayMs.Value : 0f;
                var ease = _transitionTimingFunction.HasValue ? _transitionTimingFunction.Value : CssEasing.Ease;
                transitions = prop == AnimatableProperty.None
                    ? Array.Empty<TransitionSpec>()
                    : [new TransitionSpec(prop, dur, del, ease)];
            }
        }

        if ((mask & BitAnimation) != 0UL) animation = _animation;
        if ((mask2 & Bit2AnimationLonghand) != 0UL)
        {
            if (_animationName.HasValue && string.IsNullOrWhiteSpace(_animationName.Value))
            {
                animation = Optional<AnimationSpec>.None;
            }
            else
            {
                var baseSpec = animation.HasValue ? animation.Value : (AnimationSpec?)null;
                var animName = _animationName.HasValue ? _animationName.Value : baseSpec?.Name;
                if (!string.IsNullOrWhiteSpace(animName))
                {
                    animation = new AnimationSpec(
                        animName!,
                        _animationDurationMs.HasValue ? _animationDurationMs.Value : (baseSpec?.DurationMs ?? 0f),
                        _animationDelayMs.HasValue ? _animationDelayMs.Value : (baseSpec?.DelayMs ?? 0f),
                        _animationTimingFunction.HasValue ? _animationTimingFunction.Value : (baseSpec?.Easing ?? CssEasing.Ease),
                        _animationIterationCount.HasValue ? _animationIterationCount.Value : (baseSpec?.IterationCount ?? 1f),
                        _animationDirection.HasValue ? _animationDirection.Value : (baseSpec?.Direction ?? WowUI.Style.AnimationDirection.Normal),
                        _animationFillMode.HasValue ? _animationFillMode.Value : (baseSpec?.FillMode ?? WowUI.Style.AnimationFillMode.None),
                        _animationPlayState.HasValue ? _animationPlayState.Value : (baseSpec?.PlayState ?? WowUI.Style.AnimationPlayState.Running));
                }
            }
        }
    }

    /// <summary>Creates an independent shallow copy of all active declarations in this rule/inline block.</summary>
    public StyleDeclaration Clone()
    {
        var copy = new StyleDeclaration();
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary>Copies every declaration field and active property bitmask from <paramref name="source"/> into this instance.</summary>
    public void CopyFrom(StyleDeclaration source)
    {
        _setMask = source._setMask;
        _setMask2 = source._setMask2;
        _isFlexRow = source._isFlexRow;
        _width = source._width;
        _widthLength = source._widthLength;
        _height = source._height;
        _heightLength = source._heightLength;
        _gap = source._gap;
        _gapLength = source._gapLength;
        _flexGrow = source._flexGrow;
        _padding = source._padding;
        _paddingLength = source._paddingLength;
        _margin = source._margin;
        _marginLength = source._marginLength;
        _border = source._border;
        _borderLength = source._borderLength;
        _background = source._background;
        _borderColor = source._borderColor;
        _color = source._color;
        _borderRadius = source._borderRadius;
        _borderRadiusLength = source._borderRadiusLength;
        _fontSize = source._fontSize;
        _fontSizeLength = source._fontSizeLength;
        _fontWeight = source._fontWeight;
        _lineHeight = source._lineHeight;
        _fontFamilyAtom = source._fontFamilyAtom;
        _opacity = source._opacity;
        _translateX = source._translateX;
        _translateY = source._translateY;
        _scaleX = source._scaleX;
        _scaleY = source._scaleY;
        _rotationDeg = source._rotationDeg;
        _justifyContent = source._justifyContent;
        _alignItems = source._alignItems;
        _direction = source._direction;
        _boxShadow = source._boxShadow;
        _borderTop = source._borderTop;
        _borderRight = source._borderRight;
        _borderBottom = source._borderBottom;
        _borderLeft = source._borderLeft;
        _borderTopLength = source._borderTopLength;
        _borderRightLength = source._borderRightLength;
        _borderBottomLength = source._borderBottomLength;
        _borderLeftLength = source._borderLeftLength;
        _borderTopColor = source._borderTopColor;
        _borderRightColor = source._borderRightColor;
        _borderBottomColor = source._borderBottomColor;
        _borderLeftColor = source._borderLeftColor;
        _textAlign = source._textAlign;
        _whiteSpace = source._whiteSpace;
        _textOverflow = source._textOverflow;
        _backgroundGradientCss = source._backgroundGradientCss;
        _transitions = source._transitions;
        _animation = source._animation;
        _paddingTop = source._paddingTop;
        _paddingRight = source._paddingRight;
        _paddingBottom = source._paddingBottom;
        _paddingLeft = source._paddingLeft;
        _paddingTopLength = source._paddingTopLength;
        _paddingRightLength = source._paddingRightLength;
        _paddingBottomLength = source._paddingBottomLength;
        _paddingLeftLength = source._paddingLeftLength;
        _marginTop = source._marginTop;
        _marginRight = source._marginRight;
        _marginBottom = source._marginBottom;
        _marginLeft = source._marginLeft;
        _marginTopLength = source._marginTopLength;
        _marginRightLength = source._marginRightLength;
        _marginBottomLength = source._marginBottomLength;
        _marginLeftLength = source._marginLeftLength;
        _borderStyle = source._borderStyle;
        _borderTopStyle = source._borderTopStyle;
        _borderRightStyle = source._borderRightStyle;
        _borderBottomStyle = source._borderBottomStyle;
        _borderLeftStyle = source._borderLeftStyle;
        _skewXDeg = source._skewXDeg;
        _skewYDeg = source._skewYDeg;
        _originXRatio = source._originXRatio;
        _originYRatio = source._originYRatio;
        _transformMatrix = source._transformMatrix;
        _transitionProperty = source._transitionProperty;
        _transitionDurationMs = source._transitionDurationMs;
        _transitionTimingFunction = source._transitionTimingFunction;
        _transitionDelayMs = source._transitionDelayMs;
        _animationName = source._animationName;
        _animationDurationMs = source._animationDurationMs;
        _animationTimingFunction = source._animationTimingFunction;
        _animationDelayMs = source._animationDelayMs;
        _animationIterationCount = source._animationIterationCount;
        _animationDirection = source._animationDirection;
        _animationFillMode = source._animationFillMode;
        _animationPlayState = source._animationPlayState;
        _fontStyle = source._fontStyle;
        _textDecorationLine = source._textDecorationLine;
        _textDecorationColor = source._textDecorationColor;
        _textTransform = source._textTransform;
        _letterSpacing = source._letterSpacing;
        _letterSpacingLength = source._letterSpacingLength;
        _wordBreak = source._wordBreak;
        _overflowWrap = source._overflowWrap;
        _textShadow = source._textShadow;
        _visibility = source._visibility;
        _pointerEvents = source._pointerEvents;
        _cursor = source._cursor;
        _outlineWidth = source._outlineWidth;
        _outlineStyle = source._outlineStyle;
        _outlineColor = source._outlineColor;
        _outlineOffset = source._outlineOffset;
        _outlineOffsetLength = source._outlineOffsetLength;
        _borderTopLeftRadius = source._borderTopLeftRadius;
        _borderTopRightRadius = source._borderTopRightRadius;
        _borderBottomRightRadius = source._borderBottomRightRadius;
        _borderBottomLeftRadius = source._borderBottomLeftRadius;
        _customProperties = source._customProperties is not null ? new Dictionary<string, string>(source._customProperties, StringComparer.Ordinal) : null;
        _varBindings = source._varBindings is not null ? new List<(string, string)>(source._varBindings) : null;
    }

    internal void ApplyTo(
        ref ComputedStyle target,
        ref InheritedPropertyFlags explicitInherited,
        ref PendingLengthValues pending,
        float parentFontSize,
        float rootFontSize)
    {
        var mask = _setMask;
        var mask2 = _setMask2;
        if (mask == 0UL && mask2 == 0UL) return;

        if ((mask & LayoutGroupMask) != 0UL || (mask2 & LayoutGroupMask2) != 0UL)
        {
            if ((mask & BitIsFlexRow) != 0u) target.IsFlexRow = _isFlexRow.Value;

            if ((mask & BitWidth) != 0u)
            {
                target.HasExplicitWidth = true;
                target.Width = _width.Value;
                pending.HasWidth = false;
            }
            else if ((mask & BitWidthLength) != 0u)
            {
                pending.Width = _widthLength.Value;
                pending.HasWidth = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_widthLength.Value);
            }

            if ((mask & BitHeight) != 0u)
            {
                target.HasExplicitHeight = true;
                target.Height = _height.Value;
                pending.HasHeight = false;
            }
            else if ((mask & BitHeightLength) != 0u)
            {
                pending.Height = _heightLength.Value;
                pending.HasHeight = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_heightLength.Value);
            }

            if ((mask & BitGap) != 0u)
            {
                target.Gap = _gap.Value;
                pending.HasGap = false;
            }
            else if ((mask & BitGapLength) != 0u)
            {
                pending.Gap = _gapLength.Value;
                pending.HasGap = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_gapLength.Value);
            }

            if ((mask & BitFlexGrow) != 0u) target.FlexGrow = _flexGrow.Value;

            if ((mask & BitPadding) != 0u)
            {
                target.Padding = _padding.Value;
                pending.HasPadding = false;
                pending.HasPaddingTop = false;
                pending.HasPaddingRight = false;
                pending.HasPaddingBottom = false;
                pending.HasPaddingLeft = false;
            }
            else if ((mask & BitPaddingLength) != 0u)
            {
                pending.Padding = _paddingLength.Value;
                pending.HasPadding = true;
                pending.HasPaddingTop = false;
                pending.HasPaddingRight = false;
                pending.HasPaddingBottom = false;
                pending.HasPaddingLeft = false;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_paddingLength.Value);
            }

            if ((mask2 & Bit2PaddingTop) != 0UL)
            {
                target.Padding = target.Padding with { Top = _paddingTop.Value };
                if (pending.HasPadding) { pending.PaddingTop = CssLength.Px(_paddingTop.Value); pending.HasPaddingTop = true; }
                else pending.HasPaddingTop = false;
            }
            else if ((mask2 & Bit2PaddingTopLength) != 0UL)
            {
                pending.PaddingTop = _paddingTopLength.Value;
                pending.HasPaddingTop = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_paddingTopLength.Value);
            }

            if ((mask2 & Bit2PaddingRight) != 0UL)
            {
                target.Padding = target.Padding with { Right = _paddingRight.Value };
                if (pending.HasPadding) { pending.PaddingRight = CssLength.Px(_paddingRight.Value); pending.HasPaddingRight = true; }
                else pending.HasPaddingRight = false;
            }
            else if ((mask2 & Bit2PaddingRightLength) != 0UL)
            {
                pending.PaddingRight = _paddingRightLength.Value;
                pending.HasPaddingRight = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_paddingRightLength.Value);
            }

            if ((mask2 & Bit2PaddingBottom) != 0UL)
            {
                target.Padding = target.Padding with { Bottom = _paddingBottom.Value };
                if (pending.HasPadding) { pending.PaddingBottom = CssLength.Px(_paddingBottom.Value); pending.HasPaddingBottom = true; }
                else pending.HasPaddingBottom = false;
            }
            else if ((mask2 & Bit2PaddingBottomLength) != 0UL)
            {
                pending.PaddingBottom = _paddingBottomLength.Value;
                pending.HasPaddingBottom = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_paddingBottomLength.Value);
            }

            if ((mask2 & Bit2PaddingLeft) != 0UL)
            {
                target.Padding = target.Padding with { Left = _paddingLeft.Value };
                if (pending.HasPadding) { pending.PaddingLeft = CssLength.Px(_paddingLeft.Value); pending.HasPaddingLeft = true; }
                else pending.HasPaddingLeft = false;
            }
            else if ((mask2 & Bit2PaddingLeftLength) != 0UL)
            {
                pending.PaddingLeft = _paddingLeftLength.Value;
                pending.HasPaddingLeft = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_paddingLeftLength.Value);
            }

            if ((mask & BitMargin) != 0u)
            {
                target.Margin = _margin.Value;
                pending.HasMargin = false;
                pending.HasMarginTop = false;
                pending.HasMarginRight = false;
                pending.HasMarginBottom = false;
                pending.HasMarginLeft = false;
            }
            else if ((mask & BitMarginLength) != 0u)
            {
                pending.Margin = _marginLength.Value;
                pending.HasMargin = true;
                pending.HasMarginTop = false;
                pending.HasMarginRight = false;
                pending.HasMarginBottom = false;
                pending.HasMarginLeft = false;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_marginLength.Value);
            }

            if ((mask2 & Bit2MarginTop) != 0UL)
            {
                target.Margin = target.Margin with { Top = _marginTop.Value };
                if (pending.HasMargin) { pending.MarginTop = CssLength.Px(_marginTop.Value); pending.HasMarginTop = true; }
                else pending.HasMarginTop = false;
            }
            else if ((mask2 & Bit2MarginTopLength) != 0UL)
            {
                pending.MarginTop = _marginTopLength.Value;
                pending.HasMarginTop = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_marginTopLength.Value);
            }

            if ((mask2 & Bit2MarginRight) != 0UL)
            {
                target.Margin = target.Margin with { Right = _marginRight.Value };
                if (pending.HasMargin) { pending.MarginRight = CssLength.Px(_marginRight.Value); pending.HasMarginRight = true; }
                else pending.HasMarginRight = false;
            }
            else if ((mask2 & Bit2MarginRightLength) != 0UL)
            {
                pending.MarginRight = _marginRightLength.Value;
                pending.HasMarginRight = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_marginRightLength.Value);
            }

            if ((mask2 & Bit2MarginBottom) != 0UL)
            {
                target.Margin = target.Margin with { Bottom = _marginBottom.Value };
                if (pending.HasMargin) { pending.MarginBottom = CssLength.Px(_marginBottom.Value); pending.HasMarginBottom = true; }
                else pending.HasMarginBottom = false;
            }
            else if ((mask2 & Bit2MarginBottomLength) != 0UL)
            {
                pending.MarginBottom = _marginBottomLength.Value;
                pending.HasMarginBottom = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_marginBottomLength.Value);
            }

            if ((mask2 & Bit2MarginLeft) != 0UL)
            {
                target.Margin = target.Margin with { Left = _marginLeft.Value };
                if (pending.HasMargin) { pending.MarginLeft = CssLength.Px(_marginLeft.Value); pending.HasMarginLeft = true; }
                else pending.HasMarginLeft = false;
            }
            else if ((mask2 & Bit2MarginLeftLength) != 0UL)
            {
                pending.MarginLeft = _marginLeftLength.Value;
                pending.HasMarginLeft = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_marginLeftLength.Value);
            }

            if ((mask & BitBorder) != 0u)
            {
                target.Border = _border.Value;
                pending.HasBorder = false;
                pending.HasBorderTop = false;
                pending.HasBorderRight = false;
                pending.HasBorderBottom = false;
                pending.HasBorderLeft = false;
            }
            else if ((mask & BitBorderLength) != 0u)
            {
                pending.Border = _borderLength.Value;
                pending.HasBorder = true;
                pending.HasBorderTop = false;
                pending.HasBorderRight = false;
                pending.HasBorderBottom = false;
                pending.HasBorderLeft = false;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_borderLength.Value);
            }

            if ((mask & BitBorderTop) != 0UL)
            {
                target.Border = target.Border with { Top = _borderTop.Value };
                if (pending.HasBorder)
                {
                    pending.BorderTop = CssLength.Px(_borderTop.Value);
                    pending.HasBorderTop = true;
                }
                else
                {
                    pending.HasBorderTop = false;
                }
            }
            else if ((mask & BitBorderTopLength) != 0UL)
            {
                pending.BorderTop = _borderTopLength.Value;
                pending.HasBorderTop = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_borderTopLength.Value);
            }

            if ((mask & BitBorderRight) != 0UL)
            {
                target.Border = target.Border with { Right = _borderRight.Value };
                if (pending.HasBorder)
                {
                    pending.BorderRight = CssLength.Px(_borderRight.Value);
                    pending.HasBorderRight = true;
                }
                else
                {
                    pending.HasBorderRight = false;
                }
            }
            else if ((mask & BitBorderRightLength) != 0UL)
            {
                pending.BorderRight = _borderRightLength.Value;
                pending.HasBorderRight = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_borderRightLength.Value);
            }

            if ((mask & BitBorderBottom) != 0UL)
            {
                target.Border = target.Border with { Bottom = _borderBottom.Value };
                if (pending.HasBorder)
                {
                    pending.BorderBottom = CssLength.Px(_borderBottom.Value);
                    pending.HasBorderBottom = true;
                }
                else
                {
                    pending.HasBorderBottom = false;
                }
            }
            else if ((mask & BitBorderBottomLength) != 0UL)
            {
                pending.BorderBottom = _borderBottomLength.Value;
                pending.HasBorderBottom = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_borderBottomLength.Value);
            }

            if ((mask & BitBorderLeft) != 0UL)
            {
                target.Border = target.Border with { Left = _borderLeft.Value };
                if (pending.HasBorder)
                {
                    pending.BorderLeft = CssLength.Px(_borderLeft.Value);
                    pending.HasBorderLeft = true;
                }
                else
                {
                    pending.HasBorderLeft = false;
                }
            }
            else if ((mask & BitBorderLeftLength) != 0UL)
            {
                pending.BorderLeft = _borderLeftLength.Value;
                pending.HasBorderLeft = true;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_borderLeftLength.Value);
            }

            if ((mask & BitJustifyContent) != 0u) target.JustifyContent = _justifyContent.Value;
            if ((mask & BitAlignItems) != 0u) target.AlignItems = _alignItems.Value;
            if ((mask & BitDirection) != 0UL)
            {
                target.Direction = _direction.Value;
                explicitInherited |= InheritedPropertyFlags.Direction;
            }
            if ((mask & BitWhiteSpace) != 0UL)
            {
                target.WhiteSpace = _whiteSpace.Value;
                explicitInherited |= InheritedPropertyFlags.WhiteSpace;
            }
        }

        if ((mask & VisualGroupMask) != 0UL || (mask2 & VisualGroupMask2) != 0UL)
        {
            if ((mask & BitBackground) != 0u)
            {
                target.BackgroundRgba = _background.Value.Packed;
                target.BackgroundGradientCss = null;
                target.CurrentColorMask &= unchecked((byte)~(1 << 0));
            }
            else if ((mask2 & Bit2BackgroundCurrentColor) != 0UL)
            {
                target.BackgroundGradientCss = null;
                target.CurrentColorMask |= 1 << 0;
            }
            if ((mask & BitBackgroundGradient) != 0UL)
            {
                target.BackgroundGradientCss = _backgroundGradientCss.Value;
            }
            if ((mask & BitBorderColor) != 0u)
            {
                target.BorderColorRgba = _borderColor.Value.Packed;
                target.SideBorderColors = default;
                target.CurrentColorMask &= unchecked((byte)~((1 << 1) | (1 << 2) | (1 << 3) | (1 << 4) | (1 << 5)));
            }
            else if ((mask2 & Bit2BorderCurrentColor) != 0UL)
            {
                target.SideBorderColors = default;
                target.CurrentColorMask = (byte)((target.CurrentColorMask & ~((1 << 2) | (1 << 3) | (1 << 4) | (1 << 5))) | (1 << 1));
            }
            if ((mask & BitBorderTopColor) != 0UL)
            {
                target.SideBorderColors = target.SideBorderColors.WithTop(_borderTopColor.Value.Packed);
                target.CurrentColorMask &= unchecked((byte)~(1 << 2));
            }
            else if ((mask2 & Bit2BorderTopCurrentColor) != 0UL)
            {
                target.CurrentColorMask |= 1 << 2;
            }
            if ((mask & BitBorderRightColor) != 0UL)
            {
                target.SideBorderColors = target.SideBorderColors.WithRight(_borderRightColor.Value.Packed);
                target.CurrentColorMask &= unchecked((byte)~(1 << 3));
            }
            else if ((mask2 & Bit2BorderRightCurrentColor) != 0UL)
            {
                target.CurrentColorMask |= 1 << 3;
            }
            if ((mask & BitBorderBottomColor) != 0UL)
            {
                target.SideBorderColors = target.SideBorderColors.WithBottom(_borderBottomColor.Value.Packed);
                target.CurrentColorMask &= unchecked((byte)~(1 << 4));
            }
            else if ((mask2 & Bit2BorderBottomCurrentColor) != 0UL)
            {
                target.CurrentColorMask |= 1 << 4;
            }
            if ((mask & BitBorderLeftColor) != 0UL)
            {
                target.SideBorderColors = target.SideBorderColors.WithLeft(_borderLeftColor.Value.Packed);
                target.CurrentColorMask &= unchecked((byte)~(1 << 5));
            }
            else if ((mask2 & Bit2BorderLeftCurrentColor) != 0UL)
            {
                target.CurrentColorMask |= 1 << 5;
            }
            if ((mask2 & Bit2BorderStyle) != 0UL)
            {
                target.BorderStyle = _borderStyle.Value;
                target.SideBorderStyles = default;
            }
            if ((mask2 & Bit2BorderTopStyle) != 0UL) target.SideBorderStyles = target.SideBorderStyles.WithTop(_borderTopStyle.Value);
            if ((mask2 & Bit2BorderRightStyle) != 0UL) target.SideBorderStyles = target.SideBorderStyles.WithRight(_borderRightStyle.Value);
            if ((mask2 & Bit2BorderBottomStyle) != 0UL) target.SideBorderStyles = target.SideBorderStyles.WithBottom(_borderBottomStyle.Value);
            if ((mask2 & Bit2BorderLeftStyle) != 0UL) target.SideBorderStyles = target.SideBorderStyles.WithLeft(_borderLeftStyle.Value);
            if ((mask & BitTextAlign) != 0UL)
            {
                target.TextAlign = _textAlign.Value;
                explicitInherited |= InheritedPropertyFlags.TextAlign;
            }
            if ((mask & BitTextOverflow) != 0UL) target.TextOverflow = _textOverflow.Value;
            if ((mask & BitColor) != 0u)
            {
                target.TextColorRgba = _color.Value.Packed;
                explicitInherited |= InheritedPropertyFlags.Color;
            }

            if ((mask & BitBorderRadius) != 0u)
            {
                target.BorderRadius = _borderRadius.Value;
                target.CornerRadii = default;
                pending.HasBorderRadius = false;
            }
            else if ((mask & BitBorderRadiusLength) != 0u)
            {
                pending.BorderRadius = _borderRadiusLength.Value;
                pending.HasBorderRadius = true;
                target.CornerRadii = default;
                pending.HasAny = true;
                pending.Deps |= PendingLengthValues.TrackDeps(_borderRadiusLength.Value);
            }
            if ((mask2 & Bit2BorderTopLeftRadius) != 0UL) target.CornerRadii = target.CornerRadii.WithTopLeft(_borderTopLeftRadius.Value);
            if ((mask2 & Bit2BorderTopRightRadius) != 0UL) target.CornerRadii = target.CornerRadii.WithTopRight(_borderTopRightRadius.Value);
            if ((mask2 & Bit2BorderBottomRightRadius) != 0UL) target.CornerRadii = target.CornerRadii.WithBottomRight(_borderBottomRightRadius.Value);
            if ((mask2 & Bit2BorderBottomLeftRadius) != 0UL) target.CornerRadii = target.CornerRadii.WithBottomLeft(_borderBottomLeftRadius.Value);

            if ((mask & BitFontSize) != 0u)
            {
                target.FontSize = _fontSize.Value;
                explicitInherited |= InheritedPropertyFlags.FontSize;
            }
            else if ((mask & BitFontSizeLength) != 0u)
            {
                var fsLen = _fontSizeLength.Value;
                var fsCtx = new CssLengthContext(parentFontSize, parentFontSize, parentFontSize, rootFontSize);
                if (fsLen.TryResolve(in fsCtx, out var resolvedFs, forFontSize: true))
                {
                    target.FontSize = resolvedFs;
                    explicitInherited |= InheritedPropertyFlags.FontSize;
                    if (fsLen.UsesEm || fsLen.UsesPercent) pending.Deps |= RelativeLengthDeps.UsesParentFontSize;
                    if (fsLen.UsesRem) pending.Deps |= RelativeLengthDeps.UsesRem;
                }
            }

            if ((mask & BitFontWeight) != 0u)
            {
                target.FontWeight = _fontWeight.Value;
                explicitInherited |= InheritedPropertyFlags.FontWeight;
            }
            if ((mask & BitLineHeight) != 0u)
            {
                target.LineHeight = _lineHeight.Value;
                explicitInherited |= InheritedPropertyFlags.LineHeight;
            }
            if ((mask & BitFontFamily) != 0UL)
            {
                target.FontFamilyAtom = _fontFamilyAtom.Value;
                explicitInherited |= InheritedPropertyFlags.FontFamily;
            }

            if ((mask & BitOpacity) != 0UL) target.Opacity = _opacity.Value;
            if ((mask & BitTranslateX) != 0UL) target.TranslateX = _translateX.Value;
            if ((mask & BitTranslateY) != 0UL) target.TranslateY = _translateY.Value;
            if ((mask & BitScaleX) != 0UL) { target.ScaleX = _scaleX.Value; target.HasTransformMatrix = false; }
            if ((mask & BitScaleY) != 0UL) { target.ScaleY = _scaleY.Value; target.HasTransformMatrix = false; }
            if ((mask & BitRotationDeg) != 0UL) { target.RotationDeg = _rotationDeg.Value; target.HasTransformMatrix = false; }
            if ((mask2 & Bit2SkewX) != 0UL) { target.SkewXDeg = _skewXDeg.Value; target.HasTransformMatrix = false; }
            if ((mask2 & Bit2SkewY) != 0UL) { target.SkewYDeg = _skewYDeg.Value; target.HasTransformMatrix = false; }
            if ((mask2 & Bit2TransformMatrix) != 0UL)
            {
                var tm = _transformMatrix.Value;
                target.HasTransformMatrix = true;
                target.TransformM11 = tm.M11;
                target.TransformM12 = tm.M12;
                target.TransformM21 = tm.M21;
                target.TransformM22 = tm.M22;
            }
            if ((mask2 & Bit2OriginX) != 0UL) target.OriginXRatio = _originXRatio.Value;
            if ((mask2 & Bit2OriginY) != 0UL) target.OriginYRatio = _originYRatio.Value;
            if ((mask & BitBoxShadow) != 0UL) target.BoxShadow = _boxShadow.Value;
            if ((mask2 & Bit2FontStyle) != 0UL) { target.FontStyle = _fontStyle.Value; explicitInherited |= InheritedPropertyFlags.FontStyle; }
            if ((mask2 & Bit2TextDecorationLine) != 0UL) target.TextDecorationLine = _textDecorationLine.Value;
            if ((mask2 & Bit2TextDecorationColor) != 0UL) target.TextDecorationColorRgba = _textDecorationColor.Value.Packed;
            if ((mask2 & Bit2TextTransform) != 0UL) { target.TextTransform = _textTransform.Value; explicitInherited |= InheritedPropertyFlags.TextTransform; }
            if ((mask2 & Bit2LetterSpacing) != 0UL) { target.LetterSpacing = _letterSpacing.Value; pending.HasLetterSpacing = false; explicitInherited |= InheritedPropertyFlags.LetterSpacing; }
            else if ((mask2 & Bit2LetterSpacingLength) != 0UL) { pending.LetterSpacing = _letterSpacingLength.Value; pending.HasLetterSpacing = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(_letterSpacingLength.Value); explicitInherited |= InheritedPropertyFlags.LetterSpacing; }
            if ((mask2 & Bit2WordBreak) != 0UL) { target.WordBreak = _wordBreak.Value; explicitInherited |= InheritedPropertyFlags.WordBreak; }
            if ((mask2 & Bit2OverflowWrap) != 0UL) { target.OverflowWrap = _overflowWrap.Value; explicitInherited |= InheritedPropertyFlags.OverflowWrap; }
            if ((mask2 & Bit2TextShadow) != 0UL) target.TextShadow = _textShadow.Value;
            if ((mask2 & Bit2Visibility) != 0UL) { target.Visibility = _visibility.Value; explicitInherited |= InheritedPropertyFlags.Visibility; }
            if ((mask2 & Bit2PointerEvents) != 0UL) { target.PointerEvents = _pointerEvents.Value; explicitInherited |= InheritedPropertyFlags.PointerEvents; }
            if ((mask2 & Bit2Cursor) != 0UL) { target.Cursor = _cursor.Value; explicitInherited |= InheritedPropertyFlags.Cursor; }
            if ((mask2 & Bit2OutlineWidth) != 0UL) target.Outline = target.Outline with { Width = _outlineWidth.Value };
            if ((mask2 & Bit2OutlineStyle) != 0UL) target.Outline = target.Outline with { Style = _outlineStyle.Value };
            if ((mask2 & Bit2OutlineColor) != 0UL) target.Outline = target.Outline with { ColorRgba = _outlineColor.Value.Packed };
            if ((mask2 & Bit2OutlineOffset) != 0UL) { target.Outline = target.Outline with { Offset = _outlineOffset.Value }; pending.HasOutlineOffset = false; }
            else if ((mask2 & Bit2OutlineOffsetLength) != 0UL) { pending.OutlineOffset = _outlineOffsetLength.Value; pending.HasOutlineOffset = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(_outlineOffsetLength.Value); }
        }
    }
}

/// <summary>
/// Zero-allocation source origin metadata recording where a CSS style rule was declared.
/// </summary>
public readonly record struct StyleRuleOrigin(string? SourceFile, int SourceLine)
{
    /// <summary>True when either a source file path or a 1-based source line number was recorded.</summary>
    public bool HasOrigin => !string.IsNullOrEmpty(SourceFile) || SourceLine > 0;
}

/// <summary>
/// Matched stylesheet rule paired with its owning stylesheet's scope metadata, returned by
/// <see cref="StyleResolver.CollectMatchedRules"/> for DevTools inspection.
/// </summary>
public readonly record struct StyleRuleMatch(
    StyleRule Rule,
    ushort ScopeId,
    bool IsScoped,
    int SheetIndex = -1,
    int RuleIndex = -1);

public sealed class StyleRule
{
    public StyleRule(
        ushort primaryClassAtom,
        ushort extraClassAtom,
        ElementStateFlags requiredState,
        StyleDeclaration declarations,
        int sourceOrder = 0,
        StyleRuleOrigin origin = default)
        : this(StyleSelector.ForClass(primaryClassAtom, extraClassAtom, requiredState), declarations, sourceOrder, origin)
    {
    }

    public StyleRule(
        StyleSelector selector,
        StyleDeclaration declarations,
        int sourceOrder = 0,
        StyleRuleOrigin origin = default,
        CssMediaQuery? mediaQuery = null,
        bool isImportant = false)
    {
        Selector = selector ?? throw new ArgumentNullException(nameof(selector));
        Declarations = declarations ?? throw new ArgumentNullException(nameof(declarations));
        SourceOrder = sourceOrder;
        Origin = origin;
        MediaQuery = mediaQuery;
        IsImportant = isImportant;
    }

    /// <summary>Compiled CSS selector (supports #id, compound classes, descendant/child/sibling combinators, structural &amp; functional pseudo-classes, and [data-*]).</summary>
    public StyleSelector Selector { get; }

    /// <summary>Optional CSS <c>@media</c> query gating this rule.</summary>
    public CssMediaQuery? MediaQuery { get; }

    /// <summary>True when this rule carries <c>!important</c> priority declarations.</summary>
    public bool IsImportant { get; }

    /// <summary>Style declarations applied when <see cref="Selector"/> matches.</summary>
    public StyleDeclaration Declarations { get; }

    /// <summary>Declaration order index within the stylesheet used to break specificity ties.</summary>
    public int SourceOrder { get; }

    /// <summary>Optional source file and 1-based line number where this rule was declared.</summary>
    public StyleRuleOrigin Origin { get; }

    /// <summary>Source file path where this rule was declared, or <see langword="null"/> if unrecorded.</summary>
    public string? SourceFile => Origin.SourceFile;

    /// <summary>1-based line number where this rule was declared, or <c>0</c> if unrecorded.</summary>
    public int SourceLine => Origin.SourceLine;

    /// <summary>Primary class atom of the subject compound selector (0 if none).</summary>
    public ushort PrimaryClassAtom => Selector.Subject.PrimaryClassAtom;

    /// <summary>Second class atom of the subject compound selector (0 if none).</summary>
    public ushort ExtraClassAtom => Selector.Subject.ExtraClassAtom;

    /// <summary>Pseudo-class bitmask required on the subject element.</summary>
    public ElementStateFlags RequiredState => Selector.Subject.RequiredState;

    /// <summary>CSS selector specificity for cascade ordering.</summary>
    public SelectorSpecificity Specificity => Selector.Specificity;
}

/// <summary>
/// Telemetry returned by incremental style recalculation passes (<see cref="StyleResolver.ResolveDirtyTree(NodeArena, NodeId)"/>).
/// </summary>
public readonly record struct StyleRecalcStats(
    StyleChangeImpact Impact,
    int NodesRecomputed,
    int NodesVisited,
    int SubtreeExpansions);

internal readonly struct CombinatorAncestorEntry(
    CompoundSelector ancestorSegment,
    bool isFullSubtree,
    ulong relativeDepthMask)
{
    public CompoundSelector AncestorSegment { get; } = ancestorSegment;
    public bool IsFullSubtree { get; } = isFullSubtree;
    public ulong RelativeDepthMask { get; } = relativeDepthMask;
}

internal readonly struct RuleMatchKey(
    ElementStateFlags requiredState,
    ulong requiredClassMask,
    ulong requiredAttributeMask,
    ulong requiredAncestorClassMask,
    ulong requiredAncestorAttributeMask,
    ElementStateFlags requiredAncestorStateMask)
{
    public readonly ElementStateFlags RequiredState = requiredState;
    public readonly ulong RequiredClassMask = requiredClassMask;
    public readonly ulong RequiredAttributeMask = requiredAttributeMask;
    public readonly ulong RequiredAncestorClassMask = requiredAncestorClassMask;
    public readonly ulong RequiredAncestorAttributeMask = requiredAncestorAttributeMask;
    public readonly ElementStateFlags RequiredAncestorStateMask = requiredAncestorStateMask;
}

public sealed class ResolvedStyleSheet
{
    private readonly StyleRule[] _sortedRules;
    private readonly RuleMatchKey[] _ruleKeys;
    private readonly CombinatorAncestorEntry[] _combinatorAncestors;
    private readonly KeyframeAnimation[] _keyframes;

    public ResolvedStyleSheet(ushort scopeId, uint themeHash, IReadOnlyList<StyleRule> rules, KeyframeAnimation[]? keyframes = null)
    {
        ScopeId = scopeId;
        ThemeHash = themeHash;
        Rules = rules;
        _keyframes = keyframes is { Length: > 0 } ? keyframes : Array.Empty<KeyframeAnimation>();
        _sortedRules = SortByCascadeOrder(rules);
        _ruleKeys = BuildRuleKeys(_sortedRules);

        List<CombinatorAncestorEntry>? combinatorEntries = null;
        var hasMotion = false;
        var hasMedia = false;
        var hasImportant = false;
        var hasSibling = false;
        var hasFocusWithin = false;
        for (var i = 0; i < _sortedRules.Length; i++)
        {
            if (_sortedRules[i].Declarations.HasMotion) hasMotion = true;
            if (_sortedRules[i].MediaQuery is not null) hasMedia = true;
            if (_sortedRules[i].IsImportant) hasImportant = true;
            var selector = _sortedRules[i].Selector;
            if (selector.HasSiblingCombinator) hasSibling = true;
            for (var segIdx = 0; segIdx < selector.Segments.Count; segIdx++)
            {
                if ((selector.Segments[segIdx].StructuralPseudos & StructuralPseudoMask.FocusWithin) != 0)
                {
                    hasFocusWithin = true;
                    break;
                }
            }
            if (!selector.HasAncestors) continue;

            var segments = selector.Segments;
            var segCount = segments.Count;
            for (var k = 0; k < segCount - 1; k++)
            {
                if (segments[k + 1].CombinatorFromLeft != SelectorCombinator.Child &&
                    segments[k + 1].CombinatorFromLeft != SelectorCombinator.Descendant)
                {
                    continue;
                }
                var ancSeg = segments[k];
                var isFullSubtree = false;
                var depth = 0;
                for (var j = k + 1; j < segCount; j++)
                {
                    var comb = segments[j].CombinatorFromLeft;
                    if (comb == SelectorCombinator.Descendant)
                    {
                        isFullSubtree = true;
                        break;
                    }
                    if (comb == SelectorCombinator.Child)
                    {
                        depth++;
                    }
                }

                ulong depthMask = 0UL;
                if (!isFullSubtree)
                {
                    if (depth >= 1 && depth < 64)
                    {
                        depthMask = 1UL << depth;
                    }
                    else
                    {
                        isFullSubtree = true;
                    }
                }

                combinatorEntries ??= new List<CombinatorAncestorEntry>();
                combinatorEntries.Add(new CombinatorAncestorEntry(ancSeg, isFullSubtree, depthMask));
            }
        }

        _combinatorAncestors = combinatorEntries is not null ? combinatorEntries.ToArray() : Array.Empty<CombinatorAncestorEntry>();
        HasCombinatorRules = _combinatorAncestors.Length > 0 || hasSibling;
        HasSiblingCombinatorRules = hasSibling;
        HasFocusWithinRules = hasFocusWithin;
        HasMotionRules = hasMotion;
        HasMediaRules = hasMedia;
        HasImportantRules = hasImportant;
    }

    private ResolvedStyleSheet(
        ushort scopeId,
        uint themeHash,
        IReadOnlyList<StyleRule> rules,
        StyleRule[] sortedRules,
        RuleMatchKey[] ruleKeys,
        CombinatorAncestorEntry[] combinatorAncestors,
        bool hasMotionRules,
        KeyframeAnimation[] keyframes,
        bool hasMediaRules = false,
        bool hasImportantRules = false,
        bool hasSiblingCombinatorRules = false,
        bool hasFocusWithinRules = false)
    {
        ScopeId = scopeId;
        ThemeHash = themeHash;
        Rules = rules;
        _sortedRules = sortedRules;
        _ruleKeys = ruleKeys;
        _combinatorAncestors = combinatorAncestors;
        _keyframes = keyframes;
        HasCombinatorRules = combinatorAncestors.Length > 0 || hasSiblingCombinatorRules;
        HasSiblingCombinatorRules = hasSiblingCombinatorRules;
        HasFocusWithinRules = hasFocusWithinRules;
        HasMotionRules = hasMotionRules;
        HasMediaRules = hasMediaRules;
        HasImportantRules = hasImportantRules;
    }

    internal ResolvedStyleSheet WithThemeHash(uint themeHash)
        => ThemeHash == themeHash
            ? this
            : new ResolvedStyleSheet(ScopeId, themeHash, Rules, _sortedRules, _ruleKeys, _combinatorAncestors, HasMotionRules, _keyframes, HasMediaRules, HasImportantRules, HasSiblingCombinatorRules, HasFocusWithinRules);

    internal ResolvedStyleSheet CloneForLiveEditing()
    {
        var clonedSorted = new StyleRule[_sortedRules.Length];
        for (var i = 0; i < _sortedRules.Length; i++)
        {
            var src = _sortedRules[i];
            clonedSorted[i] = new StyleRule(src.Selector, src.Declarations.Clone(), src.SourceOrder, src.Origin, src.MediaQuery, src.IsImportant);
        }
        return new ResolvedStyleSheet(ScopeId, ThemeHash, clonedSorted, clonedSorted, _ruleKeys, _combinatorAncestors, HasMotionRules, _keyframes, HasMediaRules, HasImportantRules, HasSiblingCombinatorRules, HasFocusWithinRules);
    }

    public ushort ScopeId { get; }
    public uint ThemeHash { get; }
    public IReadOnlyList<StyleRule> Rules { get; }

    /// <summary>True when this stylesheet is isolated to a single component scope (<see cref="ScopeId"/> != 0).</summary>
    public bool IsScoped => ScopeId != 0;

    /// <summary>True when any rule in this stylesheet uses descendant, child, or sibling combinators.</summary>
    public bool HasCombinatorRules { get; }

    /// <summary>True when any rule in this stylesheet uses adjacent (<c>+</c>) or general (<c>~</c>) sibling combinators.</summary>
    public bool HasSiblingCombinatorRules { get; }

    /// <summary>True when any rule in this stylesheet uses the <c>:focus-within</c> pseudo-class.</summary>
    public bool HasFocusWithinRules { get; }

    /// <summary>True when any rule in this stylesheet declares CSS <c>transition</c> or <c>animation</c>.</summary>
    public bool HasMotionRules { get; }

    /// <summary>True when any rule in this stylesheet is gated by a CSS <c>@media</c> query.</summary>
    public bool HasMediaRules { get; }

    /// <summary>True when any rule in this stylesheet carries <c>!important</c> priority.</summary>
    public bool HasImportantRules { get; }

    /// <summary>Component or stylesheet <c>@keyframes</c> animations automatically registered when this sheet is attached to an arena.</summary>
    public KeyframeAnimation[] Keyframes => _keyframes;

    internal ReadOnlySpan<StyleRule> SortedRules => _sortedRules;
    internal ReadOnlySpan<RuleMatchKey> RuleKeys => _ruleKeys;

    private static RuleMatchKey[] BuildRuleKeys(StyleRule[] sortedRules)
    {
        if (sortedRules.Length == 0) return Array.Empty<RuleMatchKey>();
        var keys = new RuleMatchKey[sortedRules.Length];
        for (var i = 0; i < sortedRules.Length; i++)
        {
            var sel = sortedRules[i].Selector;
            var subj = sel.Subject;
            keys[i] = new RuleMatchKey(
                subj.RequiredState,
                subj.RequiredClassMask,
                subj.RequiredAttributeMask,
                sel.RequiredAncestorClassMask,
                sel.RequiredAncestorAttributeMask,
                sel.RequiredAncestorStateMask);
        }
        return keys;
    }

    internal void EvaluateCombinatorInvalidation(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ElementTag nodeTag,
        in NodeMatchSnapshot prev,
        ulong currClassMask,
        ulong currAttrMask,
        ElementStateFlags currState,
        ushort currScope,
        bool hasDirtyAttr,
        ulong dirtyAttrMask,
        ref bool forceFullSubtree,
        ref ulong forceDepthMask)
    {
        if (_combinatorAncestors.Length == 0) return;
        if (ScopeId != 0 && prev.Scope != ScopeId && currScope != ScopeId) return;

        for (var i = 0; i < _combinatorAncestors.Length; i++)
        {
            if (forceFullSubtree) return;

            var entry = _combinatorAncestors[i];
            if (!DidAncestorSegmentChange(
                    arena, arenaState, node, nodeTag, entry.AncestorSegment, ScopeId,
                    in prev, currClassMask, currAttrMask, currState, currScope,
                    hasDirtyAttr, dirtyAttrMask))
            {
                continue;
            }

            if (entry.IsFullSubtree)
            {
                forceFullSubtree = true;
                return;
            }

            forceDepthMask |= entry.RelativeDepthMask;
        }
    }

    private static bool DidAncestorSegmentChange(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ElementTag nodeTag,
        CompoundSelector seg,
        ushort sheetScopeId,
        in NodeMatchSnapshot prev,
        ulong currClassMask,
        ulong currAttrMask,
        ElementStateFlags currState,
        ushort currScope,
        bool hasDirtyAttr,
        ulong dirtyAttrMask)
    {
        if (seg.Tag.HasValue && nodeTag != seg.Tag.Value)
        {
            return false;
        }

        if (!prev.HasSnapshot)
        {
            if (sheetScopeId != 0 && currScope != sheetScopeId) return false;
            var mask = arena.GetPackedClassInfo(node, out var packed, out var exact, out _);
            return seg.MatchesNode(arena, arenaState, node, mask, currAttrMask, currState, exact, packed);
        }

        var scopeFlipped = sheetScopeId != 0 && prev.Scope != currScope;
        var stateRelevant = ((prev.State ^ currState) & seg.RequiredState) != 0;
        var attrRelevant = hasDirtyAttr && (dirtyAttrMask & seg.RequiredAttributeMask) != 0;
        var classRelevant = false;

        var reqClasses = seg.ClassAtoms;
        if (reqClasses.Count > 0)
        {
            if (prev.ClassesExact)
            {
                for (var i = 0; i < reqClasses.Count; i++)
                {
                    var atom = reqClasses[i];
                    if (atom == 0) continue;
                    var hadBefore = ArenaStyleState.PackedContainsAtom(prev.PackedClasses, atom);
                    var hasNow = arena.HasClassAtom(node, atom);
                    if (hadBefore != hasNow)
                    {
                        classRelevant = true;
                        break;
                    }
                }
            }
            else
            {
                classRelevant = ((prev.ClassMask ^ currClassMask) & seg.RequiredClassMask) != 0
                    || prev.ClassCount != arena.GetClassAtomCount(node)
                    || prev.ClassFingerprint != arena.ComputeClassFingerprint(node);
            }
        }

        if (!scopeFlipped && !stateRelevant && !attrRelevant && !classRelevant)
        {
            return false;
        }

        var couldMatchPrev = (sheetScopeId == 0 || prev.Scope == sheetScopeId)
            && (prev.State & seg.RequiredState) == seg.RequiredState
            && (prev.AttrMask & seg.RequiredAttributeMask) == seg.RequiredAttributeMask
            && (prev.ClassMask & seg.RequiredClassMask) == seg.RequiredClassMask;

        if (couldMatchPrev && prev.ClassesExact && reqClasses.Count > 0)
        {
            for (var i = 0; i < reqClasses.Count; i++)
            {
                var atom = reqClasses[i];
                if (atom != 0 && !ArenaStyleState.PackedContainsAtom(prev.PackedClasses, atom))
                {
                    couldMatchPrev = false;
                    break;
                }
            }
        }

        if (couldMatchPrev)
        {
            return true;
        }

        if (sheetScopeId != 0 && currScope != sheetScopeId)
        {
            return false;
        }

        var currMask = arena.GetPackedClassInfo(node, out var currPacked, out var currExact, out _);
        return seg.MatchesNode(arena, arenaState, node, currMask, currAttrMask, currState, currExact, currPacked);
    }

    private static StyleRule[] SortByCascadeOrder(IReadOnlyList<StyleRule> rules)
    {
        var count = rules.Count;
        if (count == 0) return Array.Empty<StyleRule>();

        var indexed = new (StyleRule Rule, int OriginalIndex)[count];
        for (var i = 0; i < count; i++)
        {
            indexed[i] = (rules[i], i);
        }

        Array.Sort(indexed, static (a, b) =>
        {
            var cmp = a.Rule.IsImportant.CompareTo(b.Rule.IsImportant);
            if (cmp != 0) return cmp;
            cmp = a.Rule.Specificity.CompareTo(b.Rule.Specificity);
            if (cmp != 0) return cmp;
            cmp = a.Rule.SourceOrder.CompareTo(b.Rule.SourceOrder);
            if (cmp != 0) return cmp;
            return a.OriginalIndex.CompareTo(b.OriginalIndex);
        });

        var sorted = new StyleRule[count];
        for (var i = 0; i < count; i++)
        {
            sorted[i] = indexed[i].Rule;
        }
        return sorted;
    }
}

/// <summary>
/// Fluent zero-string CSS-in-C# builder used both by Roslyn-compiled .wowui &lt;style&gt; blocks and pure C# AntD components.
/// </summary>
public sealed class StyleSheetBuilder(ushort scopeId, uint themeHash = 0)
{
    private struct RuleEntry
    {
        public StyleSelector Selector;
        public StyleDeclaration Declarations;
        public StyleRuleOrigin Origin;
        public CssMediaQuery? MediaQuery;
        public bool IsImportant;
    }

    private readonly List<RuleEntry> _entries = new();
    private List<KeyframeAnimation>? _keyframes;

    /// <summary>Registers a <c>@keyframes</c> animation with the resulting stylesheet so it auto-registers on any attached arena.</summary>
    public StyleSheetBuilder Keyframe(KeyframeAnimation animation)
    {
        ArgumentNullException.ThrowIfNull(animation);
        (_keyframes ??= new List<KeyframeAnimation>(2)).Add(animation);
        return this;
    }

    /// <summary>Adds a rule matching a simple or two-class compound selector with optional pseudo-class state.</summary>
    public RuleBuilder Rule(ushort primaryClassAtom, ushort extraClassAtom = 0, ElementStateFlags state = ElementStateFlags.None)
        => Rule(StyleSelector.ForClass(primaryClassAtom, extraClassAtom, state));

    /// <summary>Adds a rule matching a precompiled <see cref="StyleSelector"/>.</summary>
    public RuleBuilder Rule(StyleSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        var decl = new StyleDeclaration();
        var index = _entries.Count;
        _entries.Add(new RuleEntry { Selector = selector, Declarations = decl });
        return new RuleBuilder(this, selector, decl, index);
    }

    /// <summary>Parses a CSS selector string (e.g. <c>.card &gt; .title[data-active]:hover</c>) and adds a matching rule.</summary>
    public RuleBuilder Rule(string selectorText) => Rule(StyleSelector.Parse(selectorText));

    private void SetRuleOrigin(int index, StyleRuleOrigin origin)
    {
        if ((uint)index >= (uint)_entries.Count) return;
        var entry = _entries[index];
        entry.Origin = origin;
        _entries[index] = entry;
    }

    private void SetRuleMediaQuery(int index, CssMediaQuery? mediaQuery)
    {
        if ((uint)index >= (uint)_entries.Count) return;
        var entry = _entries[index];
        entry.MediaQuery = mediaQuery;
        _entries[index] = entry;
    }

    private void SetRuleImportant(int index, bool isImportant)
    {
        if ((uint)index >= (uint)_entries.Count) return;
        var entry = _entries[index];
        entry.IsImportant = isImportant;
        _entries[index] = entry;
    }

    private StyleRuleOrigin GetRuleOrigin(int index)
        => (uint)index < (uint)_entries.Count ? _entries[index].Origin : default;

    public ResolvedStyleSheet Build()
    {
        var kfs = _keyframes is { Count: > 0 } ? _keyframes.ToArray() : null;
        var count = _entries.Count;
        if (count == 0)
        {
            return new ResolvedStyleSheet(scopeId, themeHash, Array.Empty<StyleRule>(), kfs);
        }

        var rules = new StyleRule[count];
        for (var i = 0; i < count; i++)
        {
            var entry = _entries[i];
            rules[i] = new StyleRule(entry.Selector, entry.Declarations, i, entry.Origin, entry.MediaQuery, entry.IsImportant);
        }
        return new ResolvedStyleSheet(scopeId, themeHash, rules, kfs);
    }

    public readonly struct RuleBuilder
    {
        private readonly StyleSheetBuilder _owner;
        private readonly StyleSelector _selector;
        private readonly StyleDeclaration _decl;
        private readonly int _ruleIndex;
        private readonly StyleRuleOrigin _origin;

        public RuleBuilder(
            StyleSheetBuilder owner,
            StyleSelector selector,
            StyleDeclaration decl)
            : this(owner, selector, decl, ruleIndex: -1, origin: default)
        {
        }

        internal RuleBuilder(
            StyleSheetBuilder owner,
            StyleSelector selector,
            StyleDeclaration decl,
            int ruleIndex,
            StyleRuleOrigin origin = default)
        {
            _owner = owner;
            _selector = selector;
            _decl = decl;
            _ruleIndex = ruleIndex;
            _origin = origin;
        }

        /// <summary>Source file and 1-based line number recorded on this rule, if any.</summary>
        public StyleRuleOrigin Origin => _owner is not null && _ruleIndex >= 0
            ? _owner.GetRuleOrigin(_ruleIndex)
            : _origin;

        /// <summary>Records the source file path and 1-based line number where this rule was declared.</summary>
        public RuleBuilder FromSource(string? sourceFile, int sourceLine)
        {
            var origin = new StyleRuleOrigin(sourceFile, sourceLine);
            if (_owner is not null && _ruleIndex >= 0)
            {
                _owner.SetRuleOrigin(_ruleIndex, origin);
            }
            return new RuleBuilder(_owner!, _selector, _decl, _ruleIndex, origin);
        }

        /// <summary>Gates this rule behind a CSS <c>@media</c> query.</summary>
        public RuleBuilder Media(string mediaQuery)
            => Media(CssMediaQuery.TryParse(mediaQuery, out var parsed) ? parsed : null);

        /// <summary>Gates this rule behind a precompiled <see cref="CssMediaQuery"/>.</summary>
        public RuleBuilder Media(CssMediaQuery? mediaQuery)
        {
            if (_owner is not null && _ruleIndex >= 0)
            {
                _owner.SetRuleMediaQuery(_ruleIndex, mediaQuery);
            }
            return this;
        }

        /// <summary>Marks this rule's declarations with CSS <c>!important</c> priority.</summary>
        public RuleBuilder Important(bool isImportant = true)
        {
            if (_owner is not null && _ruleIndex >= 0)
            {
                _owner.SetRuleImportant(_ruleIndex, isImportant);
            }
            return this;
        }

        public RuleBuilder FlexRow() { _decl.IsFlexRow = true; return this; }
        public RuleBuilder FlexColumn() { _decl.IsFlexRow = false; return this; }
        public RuleBuilder Width(float px) { _decl.Width = px; _decl.WidthLength = Optional<CssLength>.None; return this; }
        public RuleBuilder Width(CssLength length) { _decl.WidthLength = length; _decl.Width = Optional<float>.None; return this; }
        public RuleBuilder Height(float px) { _decl.Height = px; _decl.HeightLength = Optional<CssLength>.None; return this; }
        public RuleBuilder Height(CssLength length) { _decl.HeightLength = length; _decl.Height = Optional<float>.None; return this; }
        public RuleBuilder Gap(float px) { _decl.Gap = px; _decl.GapLength = Optional<CssLength>.None; return this; }
        public RuleBuilder Gap(CssLength length) { _decl.GapLength = length; _decl.Gap = Optional<float>.None; return this; }
        public RuleBuilder FlexGrow(float grow) { _decl.FlexGrow = grow; return this; }
        public RuleBuilder Padding(float all) { ClearPerSidePadding(); _decl.Padding = EdgeInsets.All(all); _decl.PaddingLength = Optional<CssEdgeInsets>.None; return this; }
        public RuleBuilder Padding(float vertical, float horizontal) { ClearPerSidePadding(); _decl.Padding = EdgeInsets.Symmetric(vertical, horizontal); _decl.PaddingLength = Optional<CssEdgeInsets>.None; return this; }
        public RuleBuilder Padding(CssLength all) { ClearPerSidePadding(); _decl.PaddingLength = CssEdgeInsets.All(all); _decl.Padding = Optional<EdgeInsets>.None; return this; }
        public RuleBuilder Padding(CssLength vertical, CssLength horizontal) { ClearPerSidePadding(); _decl.PaddingLength = CssEdgeInsets.Symmetric(vertical, horizontal); _decl.Padding = Optional<EdgeInsets>.None; return this; }
        public RuleBuilder Padding(CssEdgeInsets insets) { ClearPerSidePadding(); _decl.PaddingLength = insets; _decl.Padding = Optional<EdgeInsets>.None; return this; }
        public RuleBuilder PaddingTop(float px) { _decl.PaddingTop = px; _decl.PaddingTopLength = Optional<CssLength>.None; return this; }
        public RuleBuilder PaddingTop(CssLength length) { _decl.PaddingTopLength = length; _decl.PaddingTop = Optional<float>.None; return this; }
        public RuleBuilder PaddingRight(float px) { _decl.PaddingRight = px; _decl.PaddingRightLength = Optional<CssLength>.None; return this; }
        public RuleBuilder PaddingRight(CssLength length) { _decl.PaddingRightLength = length; _decl.PaddingRight = Optional<float>.None; return this; }
        public RuleBuilder PaddingBottom(float px) { _decl.PaddingBottom = px; _decl.PaddingBottomLength = Optional<CssLength>.None; return this; }
        public RuleBuilder PaddingBottom(CssLength length) { _decl.PaddingBottomLength = length; _decl.PaddingBottom = Optional<float>.None; return this; }
        public RuleBuilder PaddingLeft(float px) { _decl.PaddingLeft = px; _decl.PaddingLeftLength = Optional<CssLength>.None; return this; }
        public RuleBuilder PaddingLeft(CssLength length) { _decl.PaddingLeftLength = length; _decl.PaddingLeft = Optional<float>.None; return this; }
        public RuleBuilder Margin(float all) { ClearPerSideMargin(); _decl.Margin = EdgeInsets.All(all); _decl.MarginLength = Optional<CssEdgeInsets>.None; return this; }
        public RuleBuilder Margin(float vertical, float horizontal) { ClearPerSideMargin(); _decl.Margin = EdgeInsets.Symmetric(vertical, horizontal); _decl.MarginLength = Optional<CssEdgeInsets>.None; return this; }
        public RuleBuilder Margin(CssLength all) { ClearPerSideMargin(); _decl.MarginLength = CssEdgeInsets.All(all); _decl.Margin = Optional<EdgeInsets>.None; return this; }
        public RuleBuilder Margin(CssLength vertical, CssLength horizontal) { ClearPerSideMargin(); _decl.MarginLength = CssEdgeInsets.Symmetric(vertical, horizontal); _decl.Margin = Optional<EdgeInsets>.None; return this; }
        public RuleBuilder Margin(CssEdgeInsets insets) { ClearPerSideMargin(); _decl.MarginLength = insets; _decl.Margin = Optional<EdgeInsets>.None; return this; }
        public RuleBuilder MarginTop(float px) { _decl.MarginTop = px; _decl.MarginTopLength = Optional<CssLength>.None; return this; }
        public RuleBuilder MarginTop(CssLength length) { _decl.MarginTopLength = length; _decl.MarginTop = Optional<float>.None; return this; }
        public RuleBuilder MarginRight(float px) { _decl.MarginRight = px; _decl.MarginRightLength = Optional<CssLength>.None; return this; }
        public RuleBuilder MarginRight(CssLength length) { _decl.MarginRightLength = length; _decl.MarginRight = Optional<float>.None; return this; }
        public RuleBuilder MarginBottom(float px) { _decl.MarginBottom = px; _decl.MarginBottomLength = Optional<CssLength>.None; return this; }
        public RuleBuilder MarginBottom(CssLength length) { _decl.MarginBottomLength = length; _decl.MarginBottom = Optional<float>.None; return this; }
        public RuleBuilder MarginLeft(float px) { _decl.MarginLeft = px; _decl.MarginLeftLength = Optional<CssLength>.None; return this; }
        public RuleBuilder MarginLeft(CssLength length) { _decl.MarginLeftLength = length; _decl.MarginLeft = Optional<float>.None; return this; }
        public RuleBuilder Border(float width, ColorRgba color) { _decl.Border = EdgeInsets.All(width); _decl.BorderLength = Optional<CssEdgeInsets>.None; _decl.BorderColor = color; _decl.BorderColorUsesCurrentColor = false; return this; }
        public RuleBuilder Border(CssLength width, ColorRgba color) { _decl.BorderLength = CssEdgeInsets.All(width); _decl.Border = Optional<EdgeInsets>.None; _decl.BorderColor = color; _decl.BorderColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderStyle(CssBorderStyle style) { _decl.BorderStyle = style; _decl.BorderTopStyle = Optional<CssBorderStyle>.None; _decl.BorderRightStyle = Optional<CssBorderStyle>.None; _decl.BorderBottomStyle = Optional<CssBorderStyle>.None; _decl.BorderLeftStyle = Optional<CssBorderStyle>.None; return this; }
        public RuleBuilder BorderTopStyle(CssBorderStyle style) { _decl.BorderTopStyle = style; return this; }
        public RuleBuilder BorderRightStyle(CssBorderStyle style) { _decl.BorderRightStyle = style; return this; }
        public RuleBuilder BorderBottomStyle(CssBorderStyle style) { _decl.BorderBottomStyle = style; return this; }
        public RuleBuilder BorderLeftStyle(CssBorderStyle style) { _decl.BorderLeftStyle = style; return this; }
        public RuleBuilder BackgroundCurrentColor() { _decl.Background = Optional<ColorRgba>.None; _decl.BackgroundGradientCss = Optional<string?>.None; _decl.BackgroundUsesCurrentColor = true; return this; }
        public RuleBuilder BorderColorCurrentColor() { _decl.BorderColor = Optional<ColorRgba>.None; _decl.BorderColorUsesCurrentColor = true; return this; }
        public RuleBuilder BorderTopColorCurrentColor() { _decl.BorderTopColor = Optional<ColorRgba>.None; _decl.BorderTopColorUsesCurrentColor = true; return this; }
        public RuleBuilder BorderRightColorCurrentColor() { _decl.BorderRightColor = Optional<ColorRgba>.None; _decl.BorderRightColorUsesCurrentColor = true; return this; }
        public RuleBuilder BorderBottomColorCurrentColor() { _decl.BorderBottomColor = Optional<ColorRgba>.None; _decl.BorderBottomColorUsesCurrentColor = true; return this; }
        public RuleBuilder BorderLeftColorCurrentColor() { _decl.BorderLeftColor = Optional<ColorRgba>.None; _decl.BorderLeftColorUsesCurrentColor = true; return this; }

        private void ClearPerSidePadding()
        {
            _decl.PaddingTop = Optional<float>.None;
            _decl.PaddingRight = Optional<float>.None;
            _decl.PaddingBottom = Optional<float>.None;
            _decl.PaddingLeft = Optional<float>.None;
            _decl.PaddingTopLength = Optional<CssLength>.None;
            _decl.PaddingRightLength = Optional<CssLength>.None;
            _decl.PaddingBottomLength = Optional<CssLength>.None;
            _decl.PaddingLeftLength = Optional<CssLength>.None;
        }

        private void ClearPerSideMargin()
        {
            _decl.MarginTop = Optional<float>.None;
            _decl.MarginRight = Optional<float>.None;
            _decl.MarginBottom = Optional<float>.None;
            _decl.MarginLeft = Optional<float>.None;
            _decl.MarginTopLength = Optional<CssLength>.None;
            _decl.MarginRightLength = Optional<CssLength>.None;
            _decl.MarginBottomLength = Optional<CssLength>.None;
            _decl.MarginLeftLength = Optional<CssLength>.None;
        }
        public RuleBuilder BorderWidth(float width) { _decl.Border = EdgeInsets.All(width); _decl.BorderLength = Optional<CssEdgeInsets>.None; return this; }
        public RuleBuilder BorderWidth(CssLength width) { _decl.BorderLength = CssEdgeInsets.All(width); _decl.Border = Optional<EdgeInsets>.None; return this; }
        public RuleBuilder BorderWidth(EdgeInsets insets) { _decl.Border = insets; _decl.BorderLength = Optional<CssEdgeInsets>.None; return this; }
        public RuleBuilder BorderWidth(CssEdgeInsets insets) { _decl.BorderLength = insets; _decl.Border = Optional<EdgeInsets>.None; return this; }
        public RuleBuilder BorderTop(float width, ColorRgba color) { _decl.BorderTop = width; _decl.BorderTopLength = Optional<CssLength>.None; _decl.BorderTopColor = color; _decl.BorderTopColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderTop(CssLength width, ColorRgba color) { _decl.BorderTopLength = width; _decl.BorderTop = Optional<float>.None; _decl.BorderTopColor = color; _decl.BorderTopColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderTopWidth(float width) { _decl.BorderTop = width; _decl.BorderTopLength = Optional<CssLength>.None; return this; }
        public RuleBuilder BorderTopWidth(CssLength width) { _decl.BorderTopLength = width; _decl.BorderTop = Optional<float>.None; return this; }
        public RuleBuilder BorderTopColor(ColorRgba color) { _decl.BorderTopColor = color; _decl.BorderTopColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderRight(float width, ColorRgba color) { _decl.BorderRight = width; _decl.BorderRightLength = Optional<CssLength>.None; _decl.BorderRightColor = color; _decl.BorderRightColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderRight(CssLength width, ColorRgba color) { _decl.BorderRightLength = width; _decl.BorderRight = Optional<float>.None; _decl.BorderRightColor = color; _decl.BorderRightColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderRightWidth(float width) { _decl.BorderRight = width; _decl.BorderRightLength = Optional<CssLength>.None; return this; }
        public RuleBuilder BorderRightWidth(CssLength width) { _decl.BorderRightLength = width; _decl.BorderRight = Optional<float>.None; return this; }
        public RuleBuilder BorderRightColor(ColorRgba color) { _decl.BorderRightColor = color; _decl.BorderRightColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderBottom(float width, ColorRgba color) { _decl.BorderBottom = width; _decl.BorderBottomLength = Optional<CssLength>.None; _decl.BorderBottomColor = color; _decl.BorderBottomColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderBottom(CssLength width, ColorRgba color) { _decl.BorderBottomLength = width; _decl.BorderBottom = Optional<float>.None; _decl.BorderBottomColor = color; _decl.BorderBottomColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderBottomWidth(float width) { _decl.BorderBottom = width; _decl.BorderBottomLength = Optional<CssLength>.None; return this; }
        public RuleBuilder BorderBottomWidth(CssLength width) { _decl.BorderBottomLength = width; _decl.BorderBottom = Optional<float>.None; return this; }
        public RuleBuilder BorderBottomColor(ColorRgba color) { _decl.BorderBottomColor = color; _decl.BorderBottomColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderLeft(float width, ColorRgba color) { _decl.BorderLeft = width; _decl.BorderLeftLength = Optional<CssLength>.None; _decl.BorderLeftColor = color; _decl.BorderLeftColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderLeft(CssLength width, ColorRgba color) { _decl.BorderLeftLength = width; _decl.BorderLeft = Optional<float>.None; _decl.BorderLeftColor = color; _decl.BorderLeftColorUsesCurrentColor = false; return this; }
        public RuleBuilder BorderLeftWidth(float width) { _decl.BorderLeft = width; _decl.BorderLeftLength = Optional<CssLength>.None; return this; }
        public RuleBuilder BorderLeftWidth(CssLength width) { _decl.BorderLeftLength = width; _decl.BorderLeft = Optional<float>.None; return this; }
        public RuleBuilder BorderLeftColor(ColorRgba color) { _decl.BorderLeftColor = color; _decl.BorderLeftColorUsesCurrentColor = false; return this; }
        public RuleBuilder Background(ColorRgba color) { _decl.Background = color; _decl.BackgroundGradientCss = Optional<string?>.None; _decl.BackgroundUsesCurrentColor = false; return this; }
        public RuleBuilder BackgroundGradient(string? cssGradient) { _decl.BackgroundGradientCss = cssGradient; return this; }
        public RuleBuilder BorderColor(ColorRgba color) { _decl.BorderColor = color; _decl.BorderColorUsesCurrentColor = false; return this; }
        public RuleBuilder Color(ColorRgba color) { _decl.Color = color; return this; }
        public RuleBuilder TextAlign(CssTextAlign align) { _decl.TextAlign = align; return this; }
        public RuleBuilder TextAlignLeft() { _decl.TextAlign = CssTextAlign.Left; return this; }
        public RuleBuilder TextAlignCenter() { _decl.TextAlign = CssTextAlign.Center; return this; }
        public RuleBuilder TextAlignRight() { _decl.TextAlign = CssTextAlign.Right; return this; }
        public RuleBuilder TextAlignStart() { _decl.TextAlign = CssTextAlign.Start; return this; }
        public RuleBuilder TextAlignEnd() { _decl.TextAlign = CssTextAlign.End; return this; }
        public RuleBuilder TextAlignJustify() { _decl.TextAlign = CssTextAlign.Justify; return this; }
        public RuleBuilder WhiteSpace(CssWhiteSpace mode) { _decl.WhiteSpace = mode; return this; }
        public RuleBuilder WhiteSpaceNormal() { _decl.WhiteSpace = CssWhiteSpace.Normal; return this; }
        public RuleBuilder WhiteSpaceNoWrap() { _decl.WhiteSpace = CssWhiteSpace.NoWrap; return this; }
        public RuleBuilder TextOverflow(CssTextOverflow mode) { _decl.TextOverflow = mode; return this; }
        public RuleBuilder TextOverflowClip() { _decl.TextOverflow = CssTextOverflow.Clip; return this; }
        public RuleBuilder TextOverflowEllipsis() { _decl.TextOverflow = CssTextOverflow.Ellipsis; return this; }
        public RuleBuilder BorderRadius(float px)
        {
            _decl.BorderRadius = px;
            _decl.BorderRadiusLength = Optional<CssLength>.None;
            _decl.BorderTopLeftRadius = Optional<float>.None;
            _decl.BorderTopRightRadius = Optional<float>.None;
            _decl.BorderBottomRightRadius = Optional<float>.None;
            _decl.BorderBottomLeftRadius = Optional<float>.None;
            return this;
        }
        public RuleBuilder BorderRadius(CssLength radius)
        {
            _decl.BorderRadiusLength = radius;
            _decl.BorderRadius = Optional<float>.None;
            _decl.BorderTopLeftRadius = Optional<float>.None;
            _decl.BorderTopRightRadius = Optional<float>.None;
            _decl.BorderBottomRightRadius = Optional<float>.None;
            _decl.BorderBottomLeftRadius = Optional<float>.None;
            return this;
        }
        public RuleBuilder BorderRadius(float topLeft, float topRight, float bottomRight, float bottomLeft)
        {
            _decl.BorderRadius = topLeft;
            _decl.BorderRadiusLength = Optional<CssLength>.None;
            _decl.BorderTopLeftRadius = topLeft;
            _decl.BorderTopRightRadius = topRight;
            _decl.BorderBottomRightRadius = bottomRight;
            _decl.BorderBottomLeftRadius = bottomLeft;
            return this;
        }
        public RuleBuilder BorderTopLeftRadius(float px) { _decl.BorderTopLeftRadius = px; return this; }
        public RuleBuilder BorderTopRightRadius(float px) { _decl.BorderTopRightRadius = px; return this; }
        public RuleBuilder BorderBottomRightRadius(float px) { _decl.BorderBottomRightRadius = px; return this; }
        public RuleBuilder BorderBottomLeftRadius(float px) { _decl.BorderBottomLeftRadius = px; return this; }
        public RuleBuilder FontStyle(CssFontStyle style) { _decl.FontStyle = style; return this; }
        public RuleBuilder TextDecoration(CssTextDecorationLine line) { _decl.TextDecorationLine = line; return this; }
        public RuleBuilder TextDecorationColor(ColorRgba color) { _decl.TextDecorationColor = color; return this; }
        public RuleBuilder TextTransform(CssTextTransform transform) { _decl.TextTransform = transform; return this; }
        public RuleBuilder LetterSpacing(float px) { _decl.LetterSpacing = px; _decl.LetterSpacingLength = Optional<CssLength>.None; return this; }
        public RuleBuilder LetterSpacing(CssLength length) { _decl.LetterSpacingLength = length; _decl.LetterSpacing = Optional<float>.None; return this; }
        public RuleBuilder WordBreak(CssWordBreak mode) { _decl.WordBreak = mode; return this; }
        public RuleBuilder OverflowWrap(CssOverflowWrap mode) { _decl.OverflowWrap = mode; return this; }
        public RuleBuilder TextShadow(TextShadowToken shadow) { _decl.TextShadow = shadow; return this; }
        public RuleBuilder Visibility(CssVisibility visibility) { _decl.Visibility = visibility; return this; }
        public RuleBuilder PointerEvents(CssPointerEvents mode) { _decl.PointerEvents = mode; return this; }
        public RuleBuilder Cursor(CssCursor cursor) { _decl.Cursor = cursor; return this; }
        public RuleBuilder Outline(float width, CssBorderStyle style, ColorRgba color) { _decl.OutlineWidth = width; _decl.OutlineStyle = style; _decl.OutlineColor = color; return this; }
        public RuleBuilder OutlineWidth(float width) { _decl.OutlineWidth = width; return this; }
        public RuleBuilder OutlineStyle(CssBorderStyle style) { _decl.OutlineStyle = style; return this; }
        public RuleBuilder OutlineColor(ColorRgba color) { _decl.OutlineColor = color; return this; }
        public RuleBuilder OutlineOffset(float offset) { _decl.OutlineOffset = offset; _decl.OutlineOffsetLength = Optional<CssLength>.None; return this; }
        public RuleBuilder OutlineOffset(CssLength offset) { _decl.OutlineOffsetLength = offset; _decl.OutlineOffset = Optional<float>.None; return this; }
        public RuleBuilder CustomProperty(string name, string value) { _decl.SetCustomProperty(name, value); return this; }
        public RuleBuilder VarProperty(string cssProperty, string rawValueWithVar) { _decl.AddVarBinding(cssProperty, rawValueWithVar); return this; }
        public RuleBuilder FontSize(float px) { _decl.FontSize = px; _decl.FontSizeLength = Optional<CssLength>.None; return this; }
        public RuleBuilder FontSize(CssLength fontSize) { _decl.FontSizeLength = fontSize; _decl.FontSize = Optional<float>.None; return this; }
        public RuleBuilder FontWeight(int weight) { _decl.FontWeight = weight; return this; }
        public RuleBuilder LineHeight(float lineHeight) { _decl.LineHeight = lineHeight; return this; }

        /// <summary>Sets the inherited CSS <c>font-family</c> stack (interned via <see cref="FontFamilyAtomRegistry"/>).</summary>
        public RuleBuilder FontFamily(string? fontFamily) { _decl.FontFamily = fontFamily; return this; }

        public RuleBuilder Opacity(float alpha) { _decl.Opacity = alpha; return this; }
        public RuleBuilder Translate(float x, float y) { _decl.TranslateX = x; _decl.TranslateY = y; return this; }
        public RuleBuilder Scale(float uniform) { _decl.ScaleX = uniform; _decl.ScaleY = uniform; return this; }
        public RuleBuilder Scale(float x, float y) { _decl.ScaleX = x; _decl.ScaleY = y; return this; }
        public RuleBuilder Rotate(float degrees) { _decl.RotationDeg = degrees; return this; }
        public RuleBuilder Skew(float xDeg, float yDeg = 0f) { _decl.SkewXDeg = xDeg; _decl.SkewYDeg = yDeg; return this; }
        public RuleBuilder TransformMatrix(float m11, float m12, float m21, float m22)
        {
            _decl.TransformMatrix = new System.Numerics.Matrix3x2(m11, m12, m21, m22, 0f, 0f);
            return this;
        }
        public RuleBuilder TransformOrigin(float originXRatio, float originYRatio) { _decl.OriginXRatio = originXRatio; _decl.OriginYRatio = originYRatio; return this; }
        public RuleBuilder Transform(string cssTransform)
        {
            if (CssTransformParser.TryParse(cssTransform, out var tr))
            {
                _decl.TranslateX = tr.TranslateX;
                _decl.TranslateY = tr.TranslateY;
                _decl.ScaleX = tr.ScaleX;
                _decl.ScaleY = tr.ScaleY;
                _decl.RotationDeg = tr.RotationDeg;
                _decl.SkewXDeg = tr.SkewXDeg;
                _decl.SkewYDeg = tr.SkewYDeg;
                _decl.TransformMatrix = tr.HasCustomMatrix
                    ? new System.Numerics.Matrix3x2(tr.M11, tr.M12, tr.M21, tr.M22, 0f, 0f)
                    : Optional<System.Numerics.Matrix3x2>.None;
            }
            return this;
        }
        public RuleBuilder TransitionProperty(AnimatableProperty property) { _decl.TransitionProperty = property; return this; }
        public RuleBuilder TransitionDuration(float durationMs) { _decl.TransitionDurationMs = durationMs; return this; }
        public RuleBuilder TransitionTimingFunction(CssEasing easing) { _decl.TransitionTimingFunction = easing; return this; }
        public RuleBuilder TransitionDelay(float delayMs) { _decl.TransitionDelayMs = delayMs; return this; }
        public RuleBuilder Transition(AnimatableProperty property, float durationMs, CssEasing? easing = null, float delayMs = 0f)
        {
            _decl.AddTransition(new TransitionSpec(property, durationMs, delayMs, easing));
            return this;
        }
        public RuleBuilder Transition(TransitionSpec spec) { _decl.AddTransition(spec); return this; }
        public RuleBuilder Transition(ReadOnlySpan<TransitionSpec> specs) { _decl.AddTransitions(specs); return this; }
        public RuleBuilder Transition(string cssTransitionList)
        {
            _decl.AddTransitions(CssTransitionParser.ParseList(cssTransitionList));
            return this;
        }
        public RuleBuilder Animation(AnimationSpec spec) { _decl.Animation = spec; return this; }
        public RuleBuilder Animation(string cssAnimation)
        {
            if (CssAnimationParser.TryParse(cssAnimation, out var spec))
            {
                _decl.Animation = spec;
            }
            return this;
        }
        public RuleBuilder Animation(
            string name,
            float durationMs,
            float iterationCount = 1f,
            AnimationDirection direction = WowUI.Style.AnimationDirection.Normal,
            AnimationFillMode fillMode = WowUI.Style.AnimationFillMode.None,
            CssEasing? easing = null,
            float delayMs = 0f,
            AnimationPlayState playState = WowUI.Style.AnimationPlayState.Running)
        {
            _decl.Animation = new AnimationSpec(name, durationMs, delayMs, easing, iterationCount, direction, fillMode, playState);
            return this;
        }
        public RuleBuilder AnimationName(string? name) { _decl.AnimationName = name; return this; }
        public RuleBuilder AnimationDuration(float durationMs) { _decl.AnimationDurationMs = durationMs; return this; }
        public RuleBuilder AnimationTimingFunction(CssEasing easing) { _decl.AnimationTimingFunction = easing; return this; }
        public RuleBuilder AnimationDelay(float delayMs) { _decl.AnimationDelayMs = delayMs; return this; }
        public RuleBuilder AnimationIterationCount(float count) { _decl.AnimationIterationCount = count; return this; }
        public RuleBuilder AnimationDirection(AnimationDirection direction) { _decl.AnimationDirection = direction; return this; }
        public RuleBuilder AnimationFillMode(AnimationFillMode fillMode) { _decl.AnimationFillMode = fillMode; return this; }
        public RuleBuilder AnimationPlayState(AnimationPlayState playState) { _decl.AnimationPlayState = playState; return this; }
        public RuleBuilder BoxShadow(BoxShadowToken shadow) { _decl.BoxShadow = shadow; return this; }
        public RuleBuilder BoxShadow(BoxShadowLayer layer) { _decl.BoxShadow = new BoxShadowToken(layer, LayerCount: 1); return this; }
        public RuleBuilder JustifyCenter() { _decl.JustifyContent = 1; return this; }
        public RuleBuilder JustifyContent(byte value) { _decl.JustifyContent = value; return this; }
        public RuleBuilder AlignCenter() { _decl.AlignItems = 2; return this; }
        public RuleBuilder AlignItems(byte value) { _decl.AlignItems = value; return this; }

        /// <summary>Sets the inherited CSS <c>direction</c> (<see cref="LayoutDirection.Ltr"/> or <see cref="LayoutDirection.Rtl"/>).</summary>
        public RuleBuilder Direction(LayoutDirection direction) { _decl.Direction = direction; return this; }

        /// <summary>Sets the inherited CSS <c>direction: ltr</c>.</summary>
        public RuleBuilder DirectionLtr() { _decl.Direction = LayoutDirection.Ltr; return this; }

        /// <summary>Sets the inherited CSS <c>direction: rtl</c>.</summary>
        public RuleBuilder DirectionRtl() { _decl.Direction = LayoutDirection.Rtl; return this; }

        public RuleBuilder When(ElementStateFlags nestedState, Action<RuleBuilder> configure)
        {
            var nested = _owner.Rule(_selector.WithAddedState(nestedState));
            var parentOrigin = Origin;
            if (parentOrigin.HasOrigin)
            {
                nested = nested.FromSource(parentOrigin.SourceFile, parentOrigin.SourceLine);
            }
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
    private readonly Queue<(CacheKey Key, StyleSheetHandle Handle)> _evictionQueue = new();
    private uint _nextHandle = 1;

    /// <summary>Maximum number of cached stylesheets retained before evicting the oldest entries (prevents unbounded growth during live color picking).</summary>
    public int MaxCachedSheets { get; set; } = 4096;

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
        if (sheet.ThemeHash == 0 && theme.ThemeHash != 0)
        {
            sheet = sheet.WithThemeHash(theme.ThemeHash);
        }
        var handle = new StyleSheetHandle(_nextHandle++);
        _keyToHandle[key] = handle;
        _sheets[handle] = sheet;
        _evictionQueue.Enqueue((key, handle));

        var maxSheets = Math.Max(1, MaxCachedSheets);
        while (_sheets.Count > maxSheets && _evictionQueue.Count > 0)
        {
            var oldest = _evictionQueue.Dequeue();
            if (_keyToHandle.TryGetValue(oldest.Key, out var currentHandle) && currentHandle == oldest.Handle)
            {
                _keyToHandle.Remove(oldest.Key);
                _sheets.Remove(oldest.Handle);
            }
        }
        return handle;
    }

    public bool TryGetSheet(StyleSheetHandle handle, out ResolvedStyleSheet? sheet)
        => _sheets.TryGetValue(handle, out sheet);

    /// <summary>Clears all cached stylesheets (e.g. during Debug Hot Reload).</summary>
    public void Clear()
    {
        _keyToHandle.Clear();
        _sheets.Clear();
        _evictionQueue.Clear();
    }

    /// <summary>Invalidates all cached stylesheets for the specified component scope and returns the number removed.</summary>
    public int InvalidateScope(ushort scopeId)
    {
        List<CacheKey>? toRemove = null;
        foreach (var kv in _keyToHandle)
        {
            if (kv.Key.ScopeId == scopeId)
            {
                toRemove ??= new List<CacheKey>();
                toRemove.Add(kv.Key);
            }
        }

        if (toRemove is null) return 0;

        foreach (var key in toRemove)
        {
            if (_keyToHandle.Remove(key, out var handle))
            {
                _sheets.Remove(handle);
            }
        }

        return toRemove.Count;
    }
}

/// <summary>
/// Applies Layer-1 Token StyleSheets and Layer-2 high-frequency Inline overrides to NodeArena with impact classification.
/// Every resolution recomputes from CSS defaults, overlays matched rules by specificity and source order,
/// and applies inline overrides last so cleared state properties never linger.
/// </summary>
public static class StyleResolver
{
    /// <summary>Sets the explicit root font size (in px) used to resolve <c>rem</c> units across this arena.</summary>
    public static void SetRootFontSize(NodeArena arena, float fontSizePx)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.SetRootFontSize(fontSizePx);
    }

    /// <summary>Gets the active root font size (in px) used to resolve <c>rem</c> units across this arena.</summary>
    public static float GetRootFontSize(NodeArena arena)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.RootFontSize;
        }
        return NodeVisualStyle.Default.FontSize;
    }

    /// <summary>Sets the fallback viewport dimensions (in px) used as containing block when a root/parent has no explicit size.</summary>
    public static void SetViewportSize(NodeArena arena, float width, float height)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.SetViewportSize(width, height);
    }

    /// <summary>Assigns a component scope identifier to a node (0 = unscoped/global).</summary>
    public static void SetNodeScope(NodeArena arena, NodeId node, ushort scopeId)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        if (arenaState.SetNodeScope(arena, node, scopeId))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    /// <summary>Returns the component scope identifier assigned to a node (0 if unscoped).</summary>
    public static ushort GetNodeScope(NodeArena arena, NodeId node)
    {
        _ = arena.GetDirty(node);
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return 0;
        }
        return arenaState.GetNodeScope(node);
    }

    /// <summary>
    /// Stamps <paramref name="scopeId"/> onto <paramref name="root"/> and any unscoped descendants (scope == 0),
    /// stopping at child subtrees that already belong to a different component scope.
    /// </summary>
    public static void SetSubtreeScope(NodeArena arena, NodeId root, ushort scopeId)
    {
        if (!arena.IsAlive(root)) return;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        SetSubtreeScopeCore(arena, arenaState, root, scopeId, isRoot: true);
    }

    private static void SetSubtreeScopeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ushort scopeId,
        bool isRoot)
    {
        if (!arena.IsAlive(node)) return;
        var existing = arenaState.GetNodeScope(node);
        if (!isRoot && existing != 0 && existing != scopeId)
        {
            return;
        }

        if (arenaState.SetNodeScope(arena, node, scopeId))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            SetSubtreeScopeCore(arena, arenaState, child, scopeId, isRoot: false);
            child = arena.GetTopology(child).NextSibling;
        }
    }

    /// <summary>Registers (or replaces) the active component-scoped stylesheet for <c>sheet.ScopeId</c> in this arena.</summary>
    /// <summary>Updates the <c>@media</c> color-scheme, reduced-motion, and scale-factor environment for <paramref name="arena"/>.</summary>
    public static void SetMediaEnvironment(NodeArena arena, bool prefersDark, bool prefersReducedMotion = false, float scaleFactor = 1f)
    {
        ArenaStyleState.GetOrCreate(arena).SetMediaEnvironment(prefersDark, prefersReducedMotion, scaleFactor);
    }

    /// <summary>Returns the current <see cref="MediaEnvironment"/> for <paramref name="arena"/>.</summary>
    public static MediaEnvironment GetMediaEnvironment(NodeArena arena)
        => ArenaStyleState.TryGet(arena, out var state) && state is not null
            ? state.GetMediaEnvironment()
            : default;

    /// <summary>Returns true when <paramref name="arena"/> has any active <c>@media</c> rules or viewport-unit lengths (<c>vw/vh/vmin/vmax</c>).</summary>
    public static bool HasViewportOrMediaDependencies(NodeArena arena)
        => ArenaStyleState.TryGet(arena, out var state) && state is not null
            && (state.HasAnyViewportUnits || state.HasAnyMediaRules());

    public static void RegisterScopedStyleSheet(NodeArena arena, ResolvedStyleSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.RegisterScopedSheet(sheet);
        arenaState.RegisterSheetKeyframes(sheet);
    }

    /// <summary>Returns <see langword="true"/> when a scoped stylesheet is already registered for <paramref name="scopeId"/> in <paramref name="arena"/>.</summary>
    public static bool HasScopedStyleSheet(NodeArena arena, ushort scopeId)
    {
        if (scopeId == 0 || !ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return false;
        }
        return arenaState.TryGetScopedSheet(scopeId, out var sheet) && sheet is not null;
    }

    /// <summary>Unregisters the scoped stylesheet for the specified component scope from this arena.</summary>
    public static bool UnregisterScopedStyleSheet(NodeArena arena, ushort scopeId)
    {
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return false;
        }
        return arenaState.UnregisterScopedSheet(scopeId);
    }

    /// <summary>Registers an unscoped global stylesheet (<c>ScopeId == 0</c>) that cascades before component-scoped sheets.</summary>
    public static void AddGlobalStyleSheet(NodeArena arena, ResolvedStyleSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.AddGlobalSheet(sheet);
        arenaState.RegisterSheetKeyframes(sheet);
    }

    /// <summary>Removes a previously registered global stylesheet from this arena.</summary>
    public static bool RemoveGlobalStyleSheet(NodeArena arena, ResolvedStyleSheet sheet)
    {
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return false;
        }
        return arenaState.RemoveGlobalSheet(sheet);
    }

    /// <summary>Clears all registered global stylesheets from this arena.</summary>
    public static void ClearGlobalStyleSheets(NodeArena arena)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            arenaState.ClearGlobalSheets();
        }
    }

    /// <summary>
    /// Diagnostic helper for DevTools style inspection that evaluates registered global sheets and
    /// <paramref name="node"/>'s component-scoped stylesheet, clearing <paramref name="results"/> and
    /// populating it with all matched rules in CSS cascade order (lowest to highest priority).
    /// Never invoked on the frame hot path.
    /// </summary>
    public static void CollectMatchedRules(NodeArena arena, NodeId node, List<StyleRuleMatch> results)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();

        if (!arena.IsAlive(node)) return;
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null) return;

        var nodeScope = arenaState.GetNodeScope(node);
        var globalSheets = arenaState.GlobalSheets;
        ResolvedStyleSheet? scopedSheet = null;
        var hasScoped = nodeScope != 0 && arenaState.TryGetScopedSheet(nodeScope, out scopedSheet) && scopedSheet is not null;

        if (globalSheets.Count == 0 && !hasScoped)
        {
            return;
        }

        var nodeClassMask = arena.GetPackedClassInfo(node, out var packedClasses, out var classesExact, out _);
        var nodeAttrMask = arenaState.GetAttributeBitmask(node);
        var nodeState = arena.GetState(node);

        if (globalSheets.Count == 0 && hasScoped)
        {
            CollectMatchedRulesSingleSheet(
                arena, arenaState, node, nodeClassMask, packedClasses, classesExact, nodeAttrMask, nodeState,
                scopedSheet!, sheetIndex: -1, results);
            return;
        }

        if (globalSheets.Count == 1 && !hasScoped)
        {
            CollectMatchedRulesSingleSheet(
                arena, arenaState, node, nodeClassMask, packedClasses, classesExact, nodeAttrMask, nodeState,
                globalSheets[0], sheetIndex: 0, results);
            return;
        }

        var combined = arenaState.GetCombinedSheetsSpan(hasScoped ? scopedSheet : null);
        Span<int> cursors = combined.Length <= 16 ? stackalloc int[combined.Length] : new int[combined.Length];
        for (var s = 0; s < combined.Length; s++)
        {
            var sh = combined[s];
            if (sh.ScopeId != 0 && sh.ScopeId != nodeScope)
            {
                cursors[s] = -1;
                continue;
            }

            cursors[s] = FindNextMatchingRule(
                arena, arenaState, node, nodeClassMask, packedClasses, classesExact, nodeAttrMask, nodeState,
                hasAncestorBloom: false, ancestorClassMask: 0UL, ancestorAttrMask: 0UL, ancestorStateMask: ElementStateFlags.None,
                sh, startIndex: 0);
        }

        while (true)
        {
            var bestSheet = -1;
            StyleRule? bestRule = null;

            for (var s = 0; s < combined.Length; s++)
            {
                var idx = cursors[s];
                if (idx < 0) continue;
                var candidate = combined[s].SortedRules[idx];
                if (bestRule is null || CompareForCascade(candidate, s, bestRule, bestSheet) < 0)
                {
                    bestRule = candidate;
                    bestSheet = s;
                }
            }

            if (bestRule is null) break;

            var matchedSheet = combined[bestSheet];
            var matchedSheetIndex = matchedSheet.IsScoped ? -1 : bestSheet;
            var matchedRuleIndex = cursors[bestSheet];
            results.Add(new StyleRuleMatch(bestRule, matchedSheet.ScopeId, matchedSheet.IsScoped, matchedSheetIndex, matchedRuleIndex));
            cursors[bestSheet] = FindNextMatchingRule(
                arena, arenaState, node, nodeClassMask, packedClasses, classesExact, nodeAttrMask, nodeState,
                hasAncestorBloom: false, ancestorClassMask: 0UL, ancestorAttrMask: 0UL, ancestorStateMask: ElementStateFlags.None,
                matchedSheet, startIndex: cursors[bestSheet] + 1);
        }
    }

    private static void CollectMatchedRulesSingleSheet(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ulong nodeClassMask,
        ulong packedClasses,
        bool classesExact,
        ulong nodeAttrMask,
        ElementStateFlags nodeState,
        ResolvedStyleSheet sheet,
        int sheetIndex,
        List<StyleRuleMatch> results)
    {
        var sortedRules = sheet.SortedRules;
        var ruleKeys = sheet.RuleKeys;
        var sheetScope = sheet.ScopeId;
        var isScoped = sheet.IsScoped;

        for (var i = 0; i < sortedRules.Length; i++)
        {
            ref readonly var key = ref ruleKeys[i];
            if ((nodeState & key.RequiredState) != key.RequiredState ||
                (nodeClassMask & key.RequiredClassMask) != key.RequiredClassMask ||
                (nodeAttrMask & key.RequiredAttributeMask) != key.RequiredAttributeMask)
            {
                continue;
            }

            var rule = sortedRules[i];
            if (rule.MediaQuery is not null)
            {
                var mediaEnv = arenaState.GetMediaEnvironment();
                if (!rule.MediaQuery.Matches(in mediaEnv)) continue;
            }
            if (!rule.Selector.Matches(
                    arena, arenaState, node, nodeClassMask, nodeAttrMask, nodeState,
                    requiredScopeId: sheetScope,
                    hasAncestorBloom: false, ancestorClassMask: 0UL, ancestorAttrMask: 0UL, ancestorStateMask: ElementStateFlags.None,
                    classesExact, packedClasses))
            {
                continue;
            }

            results.Add(new StyleRuleMatch(rule, sheetScope, isScoped, sheetIndex, i));
        }
    }

    private struct CombinatorExpansionState
    {
        public bool ForceGlobalSubtree;
        public ulong ForceGlobalDepthMask;
        public ushort ScopedId;
        public bool ForceScopedSubtree;
        public ulong ForceScopedDepthMask;

        public readonly bool IsActive
            => ForceGlobalSubtree
            || ForceGlobalDepthMask != 0UL
            || (ScopedId != 0 && (ForceScopedSubtree || ForceScopedDepthMask != 0UL));

        public readonly bool ShouldForceNode(ushort nodeScope)
        {
            if (ForceGlobalSubtree || (ForceGlobalDepthMask & 1UL) != 0) return true;
            if (ScopedId != 0 && nodeScope == ScopedId && (ForceScopedSubtree || (ForceScopedDepthMask & 1UL) != 0)) return true;
            return false;
        }

        public readonly CombinatorExpansionState StepToChildren() => new()
        {
            ForceGlobalSubtree = ForceGlobalSubtree,
            ForceGlobalDepthMask = ForceGlobalDepthMask >> 1,
            ScopedId = ScopedId,
            ForceScopedSubtree = ForceScopedSubtree,
            ForceScopedDepthMask = ForceScopedDepthMask >> 1
        };

        public bool Merge(ushort sheetScopeId, bool fullSubtree, ulong depthMask)
        {
            if (!fullSubtree && depthMask == 0UL) return false;

            if (sheetScopeId == 0)
            {
                ForceGlobalSubtree |= fullSubtree;
                ForceGlobalDepthMask |= depthMask;
            }
            else if (ScopedId == 0 || ScopedId == sheetScopeId)
            {
                ScopedId = sheetScopeId;
                ForceScopedSubtree |= fullSubtree;
                ForceScopedDepthMask |= depthMask;
            }
            else
            {
                // Two distinct non-zero scopes simultaneously forcing expansion on the same ancestor chain:
                // promote conservatively so neither scope's slotted descendants are missed.
                ForceGlobalSubtree |= ForceScopedSubtree | fullSubtree;
                ForceGlobalDepthMask |= ForceScopedDepthMask | depthMask;
                ScopedId = 0;
                ForceScopedSubtree = false;
                ForceScopedDepthMask = 0UL;
            }

            return true;
        }
    }

    /// <summary>
    /// Resolves a single node against all applicable sheets registered in this arena (global sheets followed by the
    /// node's own component-scoped sheet), respecting scope isolation, specificity cascade, inheritance, and inline overrides.
    /// Automatically expands precisely to affected children/subtree when an active combinator selector matches this node's change.
    /// </summary>
    public static StyleChangeImpact ResolveNode(NodeArena arena, NodeId node)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        var slot = arenaState.EnsureSlot(arena, node);
        var prevSnapshot = arenaState.GetMatchSnapshot(slot);
        arenaState.GetDirtyAttrState(slot, out var hasDirtyAttr, out var dirtyAttrMask);

        var impact = ResolveRegisteredNodeCore(
            arena, arenaState, node,
            propagateToChildren: false,
            hasAncestorBloom: false,
            ancestorClassMask: 0UL,
            ancestorAttrMask: 0UL,
            ancestorStateMask: ElementStateFlags.None,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState,
            out var finalComputed, out var changedInherited, out _);

        var expansion = EvaluateRegisteredCombinators(
            arena, arenaState, node, slot, in prevSnapshot,
            nodeClassMask, nodeAttrMask, nodeState, hasDirtyAttr, dirtyAttrMask);
        var childExpansion = expansion.StepToChildren();

        if (childExpansion.IsActive)
        {
            SeedAncestorBloom(arena, arenaState, node, out var ancClass, out var ancAttr, out var ancState);
            ancClass |= nodeClassMask;
            ancAttr |= nodeAttrMask;
            ancState |= nodeState;

            var recomputed = 0;
            var visited = 0;
            var expansions = 0;
            var child = arena.GetTopology(node).FirstChild;
            while (!child.IsNone)
            {
                impact |= ResolveDirtyRegisteredTreeCore(
                    arena, arenaState, child,
                    hasAnyCombinators: true,
                    resolveDirtyNodes: false,
                    rootFontSizeChanged: false,
                    parentBoxSizeChanged: false,
                    ancClass, ancAttr, ancState,
                    childExpansion, changedInherited, in finalComputed,
                    ref recomputed, ref visited, ref expansions);
                child = arena.GetTopology(child).NextSibling;
            }
        }
        else if (changedInherited != InheritedPropertyFlags.None)
        {
            arenaState.PropagateInheritedToChildren(arena, node, in finalComputed, changedInherited);
        }

        return impact;
    }

    /// <summary>
    /// Resolves a multi-component subtree in a single top-down pass using registered global sheets and each node's own
    /// component-scoped stylesheet, preserving strict scope isolation while propagating CSS inheritance across boundaries.
    /// </summary>
    public static StyleChangeImpact ResolveTree(NodeArena arena, NodeId root)
        => ResolveTree(arena, root, out _);

    /// <summary>
    /// Resolves a multi-component subtree in a single top-down pass and reports the number of nodes resolved.
    /// </summary>
    public static StyleChangeImpact ResolveTree(NodeArena arena, NodeId root, out int nodesResolved)
    {
        nodesResolved = 0;
        if (!arena.IsAlive(root)) return StyleChangeImpact.None;
        var arenaState = ArenaStyleState.GetOrCreate(arena);

        var hasCombinators = arenaState.HasAnyCombinatorRules();
        ulong initialClassMask = 0UL;
        ulong initialAttrMask = 0UL;
        var initialStateMask = ElementStateFlags.None;
        if (hasCombinators)
        {
            SeedAncestorBloom(arena, arenaState, root, out initialClassMask, out initialAttrMask, out initialStateMask);
        }

        ushort cachedScopeId = 0;
        ResolvedStyleSheet? cachedScopedSheet = null;
        return ResolveRegisteredTreeCore(
            arena, arenaState, root,
            hasCombinators,
            initialClassMask, initialAttrMask, initialStateMask,
            ref cachedScopeId, ref cachedScopedSheet, ref nodesResolved);
    }

    /// <summary>
    /// Incrementally recalculates only <see cref="DirtyFlags.Style"/> nodes in the subtree rooted at <paramref name="root"/>
    /// using registered global sheets and each node's component-scoped stylesheet. Clean subtrees are pruned in O(1);
    /// state, class, data-attribute, or scope changes recompute only the mutated node unless active stylesheets contain
    /// descendant or child combinators whose ancestor segment matches that node, in which case expansion is restricted
    /// precisely to the affected direct children or subtree.
    /// </summary>
    public static StyleRecalcStats ResolveDirtyTree(NodeArena arena, NodeId root)
    {
        if (!arena.IsAlive(root)) return new StyleRecalcStats(StyleChangeImpact.None, 0, 0, 0);
        var arenaState = ArenaStyleState.GetOrCreate(arena);

        var hasCombinators = arenaState.HasAnyCombinatorRules();
        ulong initialClassMask = 0UL;
        ulong initialAttrMask = 0UL;
        var initialStateMask = ElementStateFlags.None;
        if (hasCombinators)
        {
            SeedAncestorBloom(arena, arenaState, root, out initialClassMask, out initialAttrMask, out initialStateMask);
        }

        var rootFontSizeChanged = arenaState.RootFontSizeVersion != arenaState.LastResolvedRootFontSizeVersion;
        var viewportChanged = arenaState.ViewportVersion != arenaState.LastResolvedViewportVersion;
        var mediaChanged = arenaState.MediaVersion != arenaState.LastResolvedMediaVersion;
        if ((viewportChanged || mediaChanged) && (arenaState.HasAnyMediaRules() || arenaState.HasResponsiveLayoutCallbacks || (viewportChanged && arenaState.HasAnyViewportUnits)))
        {
            var fullImpact = ResolveTree(arena, root, out var resolvedNodes);
            if (arenaState.HasResponsiveLayoutCallbacks)
            {
                arenaState.InvokeResponsiveLayoutCallbacks();
                fullImpact |= StyleChangeImpact.LayoutAffecting;
            }
            arenaState.LastResolvedRootFontSizeVersion = arenaState.RootFontSizeVersion;
            arenaState.LastResolvedViewportVersion = arenaState.ViewportVersion;
            arenaState.LastResolvedMediaVersion = arenaState.MediaVersion;
            return new StyleRecalcStats(fullImpact, resolvedNodes, resolvedNodes, 0);
        }

        var recomputed = 0;
        var visited = 0;
        var expansions = 0;
        var dummyParentStyle = ComputedStyle.Default;
        var impact = ResolveDirtyRegisteredTreeCore(
            arena, arenaState, root,
            hasCombinators,
            resolveDirtyNodes: true,
            rootFontSizeChanged,
            parentBoxSizeChanged: false,
            initialClassMask, initialAttrMask, initialStateMask,
            expansion: default,
            incomingInherited: InheritedPropertyFlags.None,
            in dummyParentStyle,
            ref recomputed, ref visited, ref expansions);
        if ((recomputed > 0 || rootFontSizeChanged) && arenaState.HasResponsiveLayoutCallbacks)
        {
            arenaState.InvokeResponsiveLayoutCallbacks();
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        arenaState.LastResolvedRootFontSizeVersion = arenaState.RootFontSizeVersion;
        arenaState.LastResolvedViewportVersion = arenaState.ViewportVersion;
        arenaState.LastResolvedMediaVersion = arenaState.MediaVersion;

        return new StyleRecalcStats(impact, recomputed, visited, expansions);
    }

    /// <summary>
    /// Incrementally recalculates only <see cref="DirtyFlags.Style"/> nodes in the subtree rooted at <paramref name="root"/>
    /// against an explicit stylesheet, expanding to affected children/subtree only when a combinator rule in
    /// <paramref name="sheet"/> matches a mutated node.
    /// </summary>
    public static StyleRecalcStats ResolveDirtyTree(NodeArena arena, NodeId root, ResolvedStyleSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (!arena.IsAlive(root)) return new StyleRecalcStats(StyleChangeImpact.None, 0, 0, 0);
        var arenaState = ArenaStyleState.GetOrCreate(arena);

        var hasCombinators = sheet.HasCombinatorRules;
        ulong initialClassMask = 0UL;
        ulong initialAttrMask = 0UL;
        var initialStateMask = ElementStateFlags.None;
        if (hasCombinators)
        {
            SeedAncestorBloom(arena, arenaState, root, out initialClassMask, out initialAttrMask, out initialStateMask);
        }

        var rootFontSizeChanged = arenaState.RootFontSizeVersion != arenaState.LastResolvedRootFontSizeVersion;
        var recomputed = 0;
        var visited = 0;
        var expansions = 0;
        var dummyParentStyle = ComputedStyle.Default;
        var impact = ResolveDirtySingleSheetTreeCore(
            arena, arenaState, root, sheet,
            hasCombinators,
            resolveDirtyNodes: true,
            rootFontSizeChanged,
            parentBoxSizeChanged: false,
            initialClassMask, initialAttrMask, initialStateMask,
            expansion: default,
            incomingInherited: InheritedPropertyFlags.None,
            in dummyParentStyle,
            ref recomputed, ref visited, ref expansions);
        arenaState.LastResolvedRootFontSizeVersion = arenaState.RootFontSizeVersion;

        return new StyleRecalcStats(impact, recomputed, visited, expansions);
    }

    /// <summary>
    /// Incrementally recalculates only <see cref="DirtyFlags.Style"/> nodes in the subtree rooted at <paramref name="root"/>
    /// against an explicit cascade of stylesheets, expanding precisely to affected children/subtree only when a
    /// combinator rule matches a mutated node.
    /// </summary>
    public static StyleRecalcStats ResolveDirtyTree(NodeArena arena, NodeId root, ReadOnlySpan<ResolvedStyleSheet> sheets)
    {
        if (sheets.Length == 0 || !arena.IsAlive(root)) return new StyleRecalcStats(StyleChangeImpact.None, 0, 0, 0);
        if (sheets.Length == 1) return ResolveDirtyTree(arena, root, sheets[0]);

        var arenaState = ArenaStyleState.GetOrCreate(arena);

        var hasCombinators = false;
        for (var i = 0; i < sheets.Length; i++)
        {
            if (sheets[i].HasCombinatorRules) { hasCombinators = true; break; }
        }

        ulong initialClassMask = 0UL;
        ulong initialAttrMask = 0UL;
        var initialStateMask = ElementStateFlags.None;
        if (hasCombinators)
        {
            SeedAncestorBloom(arena, arenaState, root, out initialClassMask, out initialAttrMask, out initialStateMask);
        }

        var rootFontSizeChanged = arenaState.RootFontSizeVersion != arenaState.LastResolvedRootFontSizeVersion;
        var recomputed = 0;
        var visited = 0;
        var expansions = 0;
        var dummyParentStyle = ComputedStyle.Default;
        var impact = ResolveDirtyMultiSheetTreeCore(
            arena, arenaState, root, sheets,
            hasCombinators,
            resolveDirtyNodes: true,
            rootFontSizeChanged,
            parentBoxSizeChanged: false,
            initialClassMask, initialAttrMask, initialStateMask,
            expansion: default,
            incomingInherited: InheritedPropertyFlags.None,
            in dummyParentStyle,
            ref recomputed, ref visited, ref expansions);
        arenaState.LastResolvedRootFontSizeVersion = arenaState.RootFontSizeVersion;

        return new StyleRecalcStats(impact, recomputed, visited, expansions);
    }

    /// <summary>
    /// Recomputes a node's full style from defaults and parent-inherited properties, overlays matched stylesheet rules
    /// (ordered by specificity and source order), applies inline overrides last, propagates changed inherited
    /// properties down to descendants, and expands precisely to affected children/subtree when a combinator rule matches.
    /// If <paramref name="sheet"/> is component-scoped (<see cref="ResolvedStyleSheet.IsScoped"/>) and does not match
    /// the node's scope, the node is left untouched.
    /// </summary>
    public static StyleChangeImpact ApplyStyleSheet(NodeArena arena, NodeId node, ResolvedStyleSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.RegisterSheetKeyframes(sheet);
        var slot = arenaState.EnsureSlot(arena, node);
        var prevSnapshot = arenaState.GetMatchSnapshot(slot);
        arenaState.GetDirtyAttrState(slot, out var hasDirtyAttr, out var dirtyAttrMask);

        var impact = ApplySingleSheetCore(
            arena, arenaState, node, sheet,
            propagateToChildren: false,
            syncInheritedWhenSkipped: false,
            hasAncestorBloom: false,
            ancestorClassMask: 0UL,
            ancestorAttrMask: 0UL,
            ancestorStateMask: ElementStateFlags.None,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState,
            out var finalComputed, out var changedInherited, out var wasApplied);

        CombinatorExpansionState expansion = default;
        if (sheet.HasCombinatorRules)
        {
            var fullSubtree = false;
            var depthMask = 0UL;
            sheet.EvaluateCombinatorInvalidation(
                arena, arenaState, node, arena.GetTag(node), in prevSnapshot,
                nodeClassMask, nodeAttrMask, nodeState,
                arenaState.GetNodeScopeUnchecked(slot), hasDirtyAttr, dirtyAttrMask,
                ref fullSubtree, ref depthMask);
            expansion.Merge(sheet.ScopeId, fullSubtree, depthMask);
        }

        var childExpansion = expansion.StepToChildren();
        if (childExpansion.IsActive)
        {
            SeedAncestorBloom(arena, arenaState, node, out var ancClass, out var ancAttr, out var ancState);
            ancClass |= nodeClassMask;
            ancAttr |= nodeAttrMask;
            ancState |= nodeState;

            var recomputed = 0;
            var visited = 0;
            var expansions = 0;
            var child = arena.GetTopology(node).FirstChild;
            while (!child.IsNone)
            {
                impact |= ResolveDirtySingleSheetTreeCore(
                    arena, arenaState, child, sheet,
                    hasAnyCombinators: true,
                    resolveDirtyNodes: false,
                    rootFontSizeChanged: false,
                    parentBoxSizeChanged: false,
                    ancClass, ancAttr, ancState,
                    childExpansion, wasApplied ? changedInherited : InheritedPropertyFlags.None, in finalComputed,
                    ref recomputed, ref visited, ref expansions);
                child = arena.GetTopology(child).NextSibling;
            }
        }
        else if (wasApplied && changedInherited != InheritedPropertyFlags.None)
        {
            arenaState.PropagateInheritedToChildren(arena, node, in finalComputed, changedInherited);
        }

        return impact;
    }

    /// <summary>
    /// Cascades multiple stylesheets onto a single node in CSS order (<c>Specificity</c>, then sheet order, then rule
    /// source order). Scoped sheets only match nodes in their own scope; unscoped sheets (<c>ScopeId == 0</c>) match all nodes.
    /// Automatically expands precisely to affected children/subtree when a combinator rule matches.
    /// </summary>
    public static StyleChangeImpact ApplyStyleSheets(NodeArena arena, NodeId node, ReadOnlySpan<ResolvedStyleSheet> sheets)
    {
        if (sheets.Length == 0 || !arena.IsAlive(node)) return StyleChangeImpact.None;
        if (sheets.Length == 1) return ApplyStyleSheet(arena, node, sheets[0]);

        var arenaState = ArenaStyleState.GetOrCreate(arena);
        for (var i = 0; i < sheets.Length; i++) arenaState.RegisterSheetKeyframes(sheets[i]);
        var slot = arenaState.EnsureSlot(arena, node);
        var prevSnapshot = arenaState.GetMatchSnapshot(slot);
        arenaState.GetDirtyAttrState(slot, out var hasDirtyAttr, out var dirtyAttrMask);

        var impact = ApplyMultiSheetCore(
            arena, arenaState, node, sheets,
            propagateToChildren: false,
            syncInheritedWhenSkipped: false,
            hasAncestorBloom: false,
            ancestorClassMask: 0UL,
            ancestorAttrMask: 0UL,
            ancestorStateMask: ElementStateFlags.None,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState,
            out var finalComputed, out var changedInherited, out var wasApplied);

        var expansion = EvaluateMultiSheetCombinators(
            arena, arenaState, node, slot, sheets, in prevSnapshot,
            nodeClassMask, nodeAttrMask, nodeState, hasDirtyAttr, dirtyAttrMask);
        var childExpansion = expansion.StepToChildren();

        if (childExpansion.IsActive)
        {
            SeedAncestorBloom(arena, arenaState, node, out var ancClass, out var ancAttr, out var ancState);
            ancClass |= nodeClassMask;
            ancAttr |= nodeAttrMask;
            ancState |= nodeState;

            var recomputed = 0;
            var visited = 0;
            var expansions = 0;
            var child = arena.GetTopology(node).FirstChild;
            while (!child.IsNone)
            {
                impact |= ResolveDirtyMultiSheetTreeCore(
                    arena, arenaState, child, sheets,
                    hasAnyCombinators: true,
                    resolveDirtyNodes: false,
                    rootFontSizeChanged: false,
                    parentBoxSizeChanged: false,
                    ancClass, ancAttr, ancState,
                    childExpansion, wasApplied ? changedInherited : InheritedPropertyFlags.None, in finalComputed,
                    ref recomputed, ref visited, ref expansions);
                child = arena.GetTopology(child).NextSibling;
            }
        }
        else if (wasApplied && changedInherited != InheritedPropertyFlags.None)
        {
            arenaState.PropagateInheritedToChildren(arena, node, in finalComputed, changedInherited);
        }

        return impact;
    }

    /// <summary>
    /// Resolves a stylesheet across a subtree in top-down pre-order so inherited properties (<c>color</c>,
    /// <c>font-size</c>, <c>font-weight</c>, <c>line-height</c>, <c>font-family</c>) flow naturally from parents to descendants in one pass
    /// while isolating foreign-scoped child components from parent-scoped rules.
    /// </summary>
    public static StyleChangeImpact ApplyStyleTree(NodeArena arena, NodeId root, ResolvedStyleSheet sheet)
    {
        if (!arena.IsAlive(root)) return StyleChangeImpact.None;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.RegisterSheetKeyframes(sheet);

        ulong initialAncestorClassMask = 0UL;
        ulong initialAncestorAttrMask = 0UL;
        var initialAncestorStateMask = ElementStateFlags.None;

        if (sheet.HasCombinatorRules)
        {
            SeedAncestorBloom(arena, arenaState, root, out initialAncestorClassMask, out initialAncestorAttrMask, out initialAncestorStateMask);
        }

        return ApplyStyleTreeCore(
            arena, arenaState, root, sheet,
            initialAncestorClassMask, initialAncestorAttrMask, initialAncestorStateMask);
    }

    /// <summary>
    /// Resolves multiple stylesheets across a subtree in top-down pre-order with full scope isolation,
    /// multi-sheet specificity cascade, and CSS inheritance propagation.
    /// </summary>
    public static StyleChangeImpact ApplyStyleTree(NodeArena arena, NodeId root, ReadOnlySpan<ResolvedStyleSheet> sheets)
    {
        if (sheets.Length == 0 || !arena.IsAlive(root)) return StyleChangeImpact.None;
        if (sheets.Length == 1) return ApplyStyleTree(arena, root, sheets[0]);

        var arenaState = ArenaStyleState.GetOrCreate(arena);
        for (var i = 0; i < sheets.Length; i++) arenaState.RegisterSheetKeyframes(sheets[i]);

        var anyCombinators = false;
        for (var i = 0; i < sheets.Length; i++)
        {
            if (sheets[i].HasCombinatorRules) { anyCombinators = true; break; }
        }

        ulong initialClassMask = 0UL;
        ulong initialAttrMask = 0UL;
        var initialStateMask = ElementStateFlags.None;
        if (anyCombinators)
        {
            SeedAncestorBloom(arena, arenaState, root, out initialClassMask, out initialAttrMask, out initialStateMask);
        }

        return ApplyMultiSheetTreeCore(arena, arenaState, root, sheets, initialClassMask, initialAttrMask, initialStateMask);
    }

    private static void SeedAncestorBloom(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId root,
        out ulong classMask,
        out ulong attrMask,
        out ElementStateFlags stateMask)
    {
        classMask = 0UL;
        attrMask = 0UL;
        stateMask = ElementStateFlags.None;

        var ancestor = arena.GetTopology(root).Parent;
        while (!ancestor.IsNone && arena.IsAlive(ancestor))
        {
            classMask |= arena.ComputeClassBitmask(ancestor);
            attrMask |= arenaState.GetAttributeBitmask(ancestor);
            stateMask |= arena.GetState(ancestor);
            ancestor = arena.GetTopology(ancestor).Parent;
        }
    }

    private static CombinatorExpansionState EvaluateRegisteredCombinators(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        int slot,
        in NodeMatchSnapshot prevSnapshot,
        ulong currClassMask,
        ulong currAttrMask,
        ElementStateFlags currState,
        bool hasDirtyAttr,
        ulong dirtyAttrMask)
    {
        CombinatorExpansionState expansion = default;
        var globalSheets = arenaState.GlobalSheets;
        var currScope = arenaState.GetNodeScopeUnchecked(slot);
        var hasCurrScoped = arenaState.TryGetScopedSheet(currScope, out var currScopedSheet) && currScopedSheet is not null && currScopedSheet.HasCombinatorRules;
        ResolvedStyleSheet? prevScopedSheet = null;
        var hasPrevScoped = prevSnapshot.HasSnapshot && prevSnapshot.Scope != currScope
            && arenaState.TryGetScopedSheet(prevSnapshot.Scope, out prevScopedSheet)
            && prevScopedSheet is not null && prevScopedSheet.HasCombinatorRules;

        var anyGlobalCombinator = false;
        for (var i = 0; i < globalSheets.Count; i++)
        {
            if (globalSheets[i].HasCombinatorRules)
            {
                anyGlobalCombinator = true;
                break;
            }
        }

        if (!anyGlobalCombinator && !hasCurrScoped && !hasPrevScoped)
        {
            return expansion;
        }

        var nodeTag = arena.GetTag(node);

        if (anyGlobalCombinator)
        {
            var fullSubtree = false;
            var depthMask = 0UL;
            for (var i = 0; i < globalSheets.Count; i++)
            {
                var sh = globalSheets[i];
                if (!sh.HasCombinatorRules) continue;
                sh.EvaluateCombinatorInvalidation(
                    arena, arenaState, node, nodeTag, in prevSnapshot,
                    currClassMask, currAttrMask, currState, currScope,
                    hasDirtyAttr, dirtyAttrMask, ref fullSubtree, ref depthMask);
            }
            expansion.Merge(0, fullSubtree, depthMask);
        }

        if (hasCurrScoped)
        {
            var fullSubtree = false;
            var depthMask = 0UL;
            currScopedSheet!.EvaluateCombinatorInvalidation(
                arena, arenaState, node, nodeTag, in prevSnapshot,
                currClassMask, currAttrMask, currState, currScope,
                hasDirtyAttr, dirtyAttrMask, ref fullSubtree, ref depthMask);
            expansion.Merge(currScopedSheet.ScopeId, fullSubtree, depthMask);
        }

        if (hasPrevScoped)
        {
            var fullSubtree = false;
            var depthMask = 0UL;
            prevScopedSheet!.EvaluateCombinatorInvalidation(
                arena, arenaState, node, nodeTag, in prevSnapshot,
                currClassMask, currAttrMask, currState, currScope,
                hasDirtyAttr, dirtyAttrMask, ref fullSubtree, ref depthMask);
            expansion.Merge(prevScopedSheet.ScopeId, fullSubtree, depthMask);
        }

        return expansion;
    }

    private static CombinatorExpansionState EvaluateMultiSheetCombinators(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        int slot,
        ReadOnlySpan<ResolvedStyleSheet> sheets,
        in NodeMatchSnapshot prevSnapshot,
        ulong currClassMask,
        ulong currAttrMask,
        ElementStateFlags currState,
        bool hasDirtyAttr,
        ulong dirtyAttrMask)
    {
        CombinatorExpansionState expansion = default;
        var currScope = arenaState.GetNodeScopeUnchecked(slot);
        var nodeTag = arena.GetTag(node);

        for (var i = 0; i < sheets.Length; i++)
        {
            var sh = sheets[i];
            if (!sh.HasCombinatorRules) continue;

            var fullSubtree = false;
            var depthMask = 0UL;
            sh.EvaluateCombinatorInvalidation(
                arena, arenaState, node, nodeTag, in prevSnapshot,
                currClassMask, currAttrMask, currState, currScope,
                hasDirtyAttr, dirtyAttrMask, ref fullSubtree, ref depthMask);
            expansion.Merge(sh.ScopeId, fullSubtree, depthMask);
        }

        return expansion;
    }

    private static StyleChangeImpact ResolveDirtyRegisteredTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        bool hasAnyCombinators,
        bool resolveDirtyNodes,
        bool rootFontSizeChanged,
        bool parentBoxSizeChanged,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        CombinatorExpansionState expansion,
        InheritedPropertyFlags incomingInherited,
        in ComputedStyle parentComputed,
        ref int recomputed,
        ref int visited,
        ref int expansions)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;
        visited++;

        var dirty = arena.GetDirty(node);
        var slot = arenaState.EnsureSlot(arena, node);
        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);

        var isStyleDirty = resolveDirtyNodes && (dirty & DirtyFlags.Style) != 0;
        var isForced = expansion.ShouldForceNode(nodeScope)
            || (resolveDirtyNodes && (dirty & DirtyFlags.SubtreeDirty) != 0 && arenaState.HasAnyFocusWithinRules());
        if (!isStyleDirty && !isForced)
        {
            var relDeps = arenaState.GetRelativeDepsUnchecked(slot);
            if (((incomingInherited & InheritedPropertyFlags.FontSize) != 0 && (relDeps & (RelativeLengthDeps.UsesParentFontSize | RelativeLengthDeps.UsesEm)) != 0)
                || (rootFontSizeChanged && (relDeps & RelativeLengthDeps.UsesRem) != 0)
                || (parentBoxSizeChanged && (relDeps & RelativeLengthDeps.UsesPercent) != 0))
            {
                isForced = true;
            }
        }
        var shouldRecompute = isStyleDirty || isForced;

        var impact = StyleChangeImpact.None;
        var nextInherited = InheritedPropertyFlags.None;
        ComputedStyle nextParentStyle = parentComputed;
        ulong nodeClassMask = 0UL;
        ulong nodeAttrMask = 0UL;
        var nodeState = ElementStateFlags.None;
        var combinedExpansion = expansion;
        var selfBoxSizeChanged = false;
        var rootFontVersionBefore = arenaState.RootFontSizeVersion;

        if (shouldRecompute)
        {
            var prevComputedBefore = arenaState.GetPreviousComputedOrArena(arena, node, slot);
            var prevSnapshot = arenaState.GetMatchSnapshot(slot);
            arenaState.GetDirtyAttrState(slot, out var hasDirtyAttr, out var dirtyAttrMask);

            impact |= ResolveRegisteredNodeCore(
                arena, arenaState, node,
                propagateToChildren: false,
                hasAncestorBloom: hasAnyCombinators,
                ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState,
                out var finalComputed, out var changedInherited, out var wasApplied);

            if (wasApplied)
            {
                recomputed++;
            }

            nextParentStyle = finalComputed;
            nextInherited = changedInherited;
            selfBoxSizeChanged = prevComputedBefore.HasExplicitWidth != finalComputed.HasExplicitWidth
                || prevComputedBefore.Width != finalComputed.Width
                || prevComputedBefore.HasExplicitHeight != finalComputed.HasExplicitHeight
                || prevComputedBefore.Height != finalComputed.Height;
            if (arenaState.RootFontSizeVersion != rootFontVersionBefore)
            {
                rootFontSizeChanged = true;
            }

            if (hasAnyCombinators && isStyleDirty)
            {
                var localExpansion = EvaluateRegisteredCombinators(
                    arena, arenaState, node, slot, in prevSnapshot,
                    nodeClassMask, nodeAttrMask, nodeState, hasDirtyAttr, dirtyAttrMask);
                if (localExpansion.IsActive)
                {
                    expansions++;
                    if (localExpansion.ForceGlobalSubtree || localExpansion.ForceGlobalDepthMask != 0UL)
                    {
                        combinedExpansion.Merge(0, localExpansion.ForceGlobalSubtree, localExpansion.ForceGlobalDepthMask);
                    }
                    if (localExpansion.ScopedId != 0 && (localExpansion.ForceScopedSubtree || localExpansion.ForceScopedDepthMask != 0UL))
                    {
                        combinedExpansion.Merge(localExpansion.ScopedId, localExpansion.ForceScopedSubtree, localExpansion.ForceScopedDepthMask);
                    }
                }
            }
        }
        else if (incomingInherited != InheritedPropertyFlags.None)
        {
            nextInherited = arenaState.ApplyInheritedValuesToNode(arena, node, in parentComputed, incomingInherited, out var inhImpact);
            impact |= inhImpact;
            nextParentStyle = parentComputed;
        }

        var childExpansion = combinedExpansion.StepToChildren();
        var mayHaveDirtyDescendants = resolveDirtyNodes && (dirty & (DirtyFlags.SubtreeDirty | DirtyFlags.Layout)) != 0;
        if (!mayHaveDirtyDescendants && !childExpansion.IsActive && nextInherited == InheritedPropertyFlags.None && !rootFontSizeChanged && !selfBoxSizeChanged)
        {
            return impact;
        }

        ulong nextClassMask = ancestorClassMask;
        ulong nextAttrMask = ancestorAttrMask;
        var nextStateMask = ancestorStateMask;
        if (hasAnyCombinators)
        {
            if (!shouldRecompute)
            {
                nodeClassMask = arena.ComputeClassBitmask(node);
                nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
                nodeState = arena.GetState(node);
            }
            nextClassMask |= nodeClassMask;
            nextAttrMask |= nodeAttrMask;
            nextStateMask |= nodeState;
        }

        var child = arena.GetTopology(node).FirstChild;
        var propagateSiblingDirty = false;
        var checkSiblings = hasAnyCombinators && arenaState.HasAnySiblingCombinatorRules();
        while (!child.IsNone)
        {
            var childWasDirty = checkSiblings && arena.IsAlive(child) && (arena.GetDirty(child) & DirtyFlags.Style) != 0;
            if (propagateSiblingDirty && arena.IsAlive(child))
            {
                arena.MarkDirty(child, DirtyFlags.Style);
            }
            impact |= ResolveDirtyRegisteredTreeCore(
                arena, arenaState, child,
                hasAnyCombinators, resolveDirtyNodes,
                rootFontSizeChanged, selfBoxSizeChanged,
                nextClassMask, nextAttrMask, nextStateMask,
                childExpansion, nextInherited, in nextParentStyle,
                ref recomputed, ref visited, ref expansions);
            if (childWasDirty) propagateSiblingDirty = true;
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ResolveDirtySingleSheetTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ResolvedStyleSheet sheet,
        bool hasAnyCombinators,
        bool resolveDirtyNodes,
        bool rootFontSizeChanged,
        bool parentBoxSizeChanged,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        CombinatorExpansionState expansion,
        InheritedPropertyFlags incomingInherited,
        in ComputedStyle parentComputed,
        ref int recomputed,
        ref int visited,
        ref int expansions)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;
        visited++;

        var dirty = arena.GetDirty(node);
        var slot = arenaState.EnsureSlot(arena, node);
        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);

        var isStyleDirty = resolveDirtyNodes && (dirty & DirtyFlags.Style) != 0;
        var isForced = expansion.ShouldForceNode(nodeScope)
            || (resolveDirtyNodes && (dirty & DirtyFlags.SubtreeDirty) != 0 && sheet.HasFocusWithinRules);
        if (!isStyleDirty && !isForced)
        {
            var relDeps = arenaState.GetRelativeDepsUnchecked(slot);
            if (((incomingInherited & InheritedPropertyFlags.FontSize) != 0 && (relDeps & (RelativeLengthDeps.UsesParentFontSize | RelativeLengthDeps.UsesEm)) != 0)
                || (rootFontSizeChanged && (relDeps & RelativeLengthDeps.UsesRem) != 0)
                || (parentBoxSizeChanged && (relDeps & RelativeLengthDeps.UsesPercent) != 0))
            {
                isForced = true;
            }
        }
        var shouldRecompute = isStyleDirty || isForced;

        var impact = StyleChangeImpact.None;
        var nextInherited = InheritedPropertyFlags.None;
        ComputedStyle nextParentStyle = parentComputed;
        ulong nodeClassMask = 0UL;
        ulong nodeAttrMask = 0UL;
        var nodeState = ElementStateFlags.None;
        var combinedExpansion = expansion;
        var selfBoxSizeChanged = false;
        var rootFontVersionBefore = arenaState.RootFontSizeVersion;

        if (shouldRecompute)
        {
            var prevComputedBefore = arenaState.GetPreviousComputedOrArena(arena, node, slot);
            var prevSnapshot = arenaState.GetMatchSnapshot(slot);
            arenaState.GetDirtyAttrState(slot, out var hasDirtyAttr, out var dirtyAttrMask);

            impact |= ApplySingleSheetCore(
                arena, arenaState, node, sheet,
                propagateToChildren: false,
                syncInheritedWhenSkipped: false,
                hasAncestorBloom: hasAnyCombinators,
                ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState,
                out var finalComputed, out var changedInherited, out var wasApplied);

            if (wasApplied)
            {
                recomputed++;
                nextParentStyle = finalComputed;
                nextInherited = changedInherited;
                selfBoxSizeChanged = prevComputedBefore.HasExplicitWidth != finalComputed.HasExplicitWidth
                    || prevComputedBefore.Width != finalComputed.Width
                    || prevComputedBefore.HasExplicitHeight != finalComputed.HasExplicitHeight
                    || prevComputedBefore.Height != finalComputed.Height;
                if (arenaState.RootFontSizeVersion != rootFontVersionBefore)
                {
                    rootFontSizeChanged = true;
                }
            }
            else if (incomingInherited != InheritedPropertyFlags.None)
            {
                nextInherited = arenaState.ApplyInheritedValuesToNode(arena, node, in parentComputed, incomingInherited, out var inhImpact);
                impact |= inhImpact;
                nextParentStyle = parentComputed;
            }

            if (hasAnyCombinators && isStyleDirty)
            {
                var fullSubtree = false;
                var depthMask = 0UL;
                sheet.EvaluateCombinatorInvalidation(
                    arena, arenaState, node, arena.GetTag(node), in prevSnapshot,
                    nodeClassMask, nodeAttrMask, nodeState,
                    nodeScope, hasDirtyAttr, dirtyAttrMask,
                    ref fullSubtree, ref depthMask);
                if (combinedExpansion.Merge(sheet.ScopeId, fullSubtree, depthMask))
                {
                    expansions++;
                }
            }
        }
        else if (incomingInherited != InheritedPropertyFlags.None)
        {
            nextInherited = arenaState.ApplyInheritedValuesToNode(arena, node, in parentComputed, incomingInherited, out var inhImpact);
            impact |= inhImpact;
            nextParentStyle = parentComputed;
        }

        var childExpansion = combinedExpansion.StepToChildren();
        var mayHaveDirtyDescendants = resolveDirtyNodes && (dirty & (DirtyFlags.SubtreeDirty | DirtyFlags.Layout)) != 0;
        if (!mayHaveDirtyDescendants && !childExpansion.IsActive && nextInherited == InheritedPropertyFlags.None && !rootFontSizeChanged && !selfBoxSizeChanged)
        {
            return impact;
        }

        ulong nextClassMask = ancestorClassMask;
        ulong nextAttrMask = ancestorAttrMask;
        var nextStateMask = ancestorStateMask;
        if (hasAnyCombinators)
        {
            if (!shouldRecompute)
            {
                nodeClassMask = arena.ComputeClassBitmask(node);
                nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
                nodeState = arena.GetState(node);
            }
            nextClassMask |= nodeClassMask;
            nextAttrMask |= nodeAttrMask;
            nextStateMask |= nodeState;
        }

        var child = arena.GetTopology(node).FirstChild;
        var propagateSiblingDirty = false;
        var checkSiblings = hasAnyCombinators && sheet.HasSiblingCombinatorRules;
        while (!child.IsNone)
        {
            var childWasDirty = checkSiblings && arena.IsAlive(child) && (arena.GetDirty(child) & DirtyFlags.Style) != 0;
            if (propagateSiblingDirty && arena.IsAlive(child))
            {
                arena.MarkDirty(child, DirtyFlags.Style);
            }
            impact |= ResolveDirtySingleSheetTreeCore(
                arena, arenaState, child, sheet,
                hasAnyCombinators, resolveDirtyNodes,
                rootFontSizeChanged, selfBoxSizeChanged,
                nextClassMask, nextAttrMask, nextStateMask,
                childExpansion, nextInherited, in nextParentStyle,
                ref recomputed, ref visited, ref expansions);
            if (childWasDirty) propagateSiblingDirty = true;
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ResolveDirtyMultiSheetTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ReadOnlySpan<ResolvedStyleSheet> sheets,
        bool hasAnyCombinators,
        bool resolveDirtyNodes,
        bool rootFontSizeChanged,
        bool parentBoxSizeChanged,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        CombinatorExpansionState expansion,
        InheritedPropertyFlags incomingInherited,
        in ComputedStyle parentComputed,
        ref int recomputed,
        ref int visited,
        ref int expansions)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;
        visited++;

        var dirty = arena.GetDirty(node);
        var slot = arenaState.EnsureSlot(arena, node);
        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);

        var isStyleDirty = resolveDirtyNodes && (dirty & DirtyFlags.Style) != 0;
        var isForced = expansion.ShouldForceNode(nodeScope);
        if (!isStyleDirty && !isForced)
        {
            var relDeps = arenaState.GetRelativeDepsUnchecked(slot);
            if (((incomingInherited & InheritedPropertyFlags.FontSize) != 0 && (relDeps & (RelativeLengthDeps.UsesParentFontSize | RelativeLengthDeps.UsesEm)) != 0)
                || (rootFontSizeChanged && (relDeps & RelativeLengthDeps.UsesRem) != 0)
                || (parentBoxSizeChanged && (relDeps & RelativeLengthDeps.UsesPercent) != 0))
            {
                isForced = true;
            }
        }
        var shouldRecompute = isStyleDirty || isForced;

        var impact = StyleChangeImpact.None;
        var nextInherited = InheritedPropertyFlags.None;
        ComputedStyle nextParentStyle = parentComputed;
        ulong nodeClassMask = 0UL;
        ulong nodeAttrMask = 0UL;
        var nodeState = ElementStateFlags.None;
        var combinedExpansion = expansion;
        var selfBoxSizeChanged = false;
        var rootFontVersionBefore = arenaState.RootFontSizeVersion;

        if (shouldRecompute)
        {
            var prevComputedBefore = arenaState.GetPreviousComputedOrArena(arena, node, slot);
            var prevSnapshot = arenaState.GetMatchSnapshot(slot);
            arenaState.GetDirtyAttrState(slot, out var hasDirtyAttr, out var dirtyAttrMask);

            impact |= ApplyMultiSheetCore(
                arena, arenaState, node, sheets,
                propagateToChildren: false,
                syncInheritedWhenSkipped: false,
                hasAncestorBloom: hasAnyCombinators,
                ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState,
                out var finalComputed, out var changedInherited, out var wasApplied);

            if (wasApplied)
            {
                recomputed++;
                nextParentStyle = finalComputed;
                nextInherited = changedInherited;
                selfBoxSizeChanged = prevComputedBefore.HasExplicitWidth != finalComputed.HasExplicitWidth
                    || prevComputedBefore.Width != finalComputed.Width
                    || prevComputedBefore.HasExplicitHeight != finalComputed.HasExplicitHeight
                    || prevComputedBefore.Height != finalComputed.Height;
                if (arenaState.RootFontSizeVersion != rootFontVersionBefore)
                {
                    rootFontSizeChanged = true;
                }
            }
            else if (incomingInherited != InheritedPropertyFlags.None)
            {
                nextInherited = arenaState.ApplyInheritedValuesToNode(arena, node, in parentComputed, incomingInherited, out var inhImpact);
                impact |= inhImpact;
                nextParentStyle = parentComputed;
            }

            if (hasAnyCombinators && isStyleDirty)
            {
                var localExpansion = EvaluateMultiSheetCombinators(
                    arena, arenaState, node, slot, sheets, in prevSnapshot,
                    nodeClassMask, nodeAttrMask, nodeState, hasDirtyAttr, dirtyAttrMask);
                if (localExpansion.IsActive)
                {
                    expansions++;
                    if (localExpansion.ForceGlobalSubtree || localExpansion.ForceGlobalDepthMask != 0UL)
                    {
                        combinedExpansion.Merge(0, localExpansion.ForceGlobalSubtree, localExpansion.ForceGlobalDepthMask);
                    }
                    if (localExpansion.ScopedId != 0 && (localExpansion.ForceScopedSubtree || localExpansion.ForceScopedDepthMask != 0UL))
                    {
                        combinedExpansion.Merge(localExpansion.ScopedId, localExpansion.ForceScopedSubtree, localExpansion.ForceScopedDepthMask);
                    }
                }
            }
        }
        else if (incomingInherited != InheritedPropertyFlags.None)
        {
            nextInherited = arenaState.ApplyInheritedValuesToNode(arena, node, in parentComputed, incomingInherited, out var inhImpact);
            impact |= inhImpact;
            nextParentStyle = parentComputed;
        }

        var childExpansion = combinedExpansion.StepToChildren();
        var mayHaveDirtyDescendants = resolveDirtyNodes && (dirty & (DirtyFlags.SubtreeDirty | DirtyFlags.Layout)) != 0;
        if (!mayHaveDirtyDescendants && !childExpansion.IsActive && nextInherited == InheritedPropertyFlags.None && !rootFontSizeChanged && !selfBoxSizeChanged)
        {
            return impact;
        }

        ulong nextClassMask = ancestorClassMask;
        ulong nextAttrMask = ancestorAttrMask;
        var nextStateMask = ancestorStateMask;
        if (hasAnyCombinators)
        {
            if (!shouldRecompute)
            {
                nodeClassMask = arena.ComputeClassBitmask(node);
                nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
                nodeState = arena.GetState(node);
            }
            nextClassMask |= nodeClassMask;
            nextAttrMask |= nodeAttrMask;
            nextStateMask |= nodeState;
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            impact |= ResolveDirtyMultiSheetTreeCore(
                arena, arenaState, child, sheets,
                hasAnyCombinators, resolveDirtyNodes,
                rootFontSizeChanged, selfBoxSizeChanged,
                nextClassMask, nextAttrMask, nextStateMask,
                childExpansion, nextInherited, in nextParentStyle,
                ref recomputed, ref visited, ref expansions);
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ResolveRegisteredTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        bool hasCombinators,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        ref ushort cachedScopeId,
        ref ResolvedStyleSheet? cachedScopedSheet,
        ref int nodesResolved)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;

        var impact = ResolveRegisteredNodeCore(
            arena, arenaState, node,
            propagateToChildren: false,
            hasAncestorBloom: hasCombinators,
            ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            ref cachedScopeId, ref cachedScopedSheet,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState,
            out _, out _, out _);
        nodesResolved++;

        ulong nextClassMask = ancestorClassMask;
        ulong nextAttrMask = ancestorAttrMask;
        var nextStateMask = ancestorStateMask;
        if (hasCombinators)
        {
            nextClassMask |= nodeClassMask;
            nextAttrMask |= nodeAttrMask;
            nextStateMask |= nodeState;
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            impact |= ResolveRegisteredTreeCore(
                arena, arenaState, child, hasCombinators,
                nextClassMask, nextAttrMask, nextStateMask,
                ref cachedScopeId, ref cachedScopedSheet, ref nodesResolved);
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ResolveRegisteredNodeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        bool propagateToChildren,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        out ulong nodeClassMask,
        out ulong nodeAttrMask,
        out ElementStateFlags nodeState,
        out ComputedStyle finalComputed,
        out InheritedPropertyFlags changedInherited,
        out bool wasApplied)
    {
        ushort cachedScopeId = 0;
        ResolvedStyleSheet? cachedScopedSheet = null;
        return ResolveRegisteredNodeCore(
            arena, arenaState, node, propagateToChildren, hasAncestorBloom,
            ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            ref cachedScopeId, ref cachedScopedSheet,
            out nodeClassMask, out nodeAttrMask, out nodeState,
            out finalComputed, out changedInherited, out wasApplied);
    }

    private static StyleChangeImpact ResolveRegisteredNodeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        bool propagateToChildren,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        ref ushort cachedScopeId,
        ref ResolvedStyleSheet? cachedScopedSheet,
        out ulong nodeClassMask,
        out ulong nodeAttrMask,
        out ElementStateFlags nodeState,
        out ComputedStyle finalComputed,
        out InheritedPropertyFlags changedInherited,
        out bool wasApplied)
    {
        var slot = arenaState.EnsureSlot(arena, node);
        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);
        var globalSheets = arenaState.GlobalSheets;

        ResolvedStyleSheet? scopedSheet;
        bool hasScoped;
        if (nodeScope == 0)
        {
            scopedSheet = null;
            hasScoped = false;
        }
        else if (nodeScope == cachedScopeId)
        {
            scopedSheet = cachedScopedSheet;
            hasScoped = scopedSheet is not null;
        }
        else
        {
            hasScoped = arenaState.TryGetScopedSheet(nodeScope, out scopedSheet) && scopedSheet is not null;
            cachedScopeId = nodeScope;
            cachedScopedSheet = scopedSheet;
        }

        if (globalSheets.Count == 0 && !hasScoped)
        {
            nodeClassMask = arena.GetPackedClassInfo(node, out var packedClasses, out var classesExact, out var classCount);
            nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
            nodeState = arena.GetState(node);
            var previous = arenaState.GetPreviousComputedOrArena(arena, node, slot);
            var syncImpact = SyncForeignNodeInherited(arena, arenaState, node);
            finalComputed = arenaState.GetComputed(arena, node);
            changedInherited = ArenaStyleState.DiffInherited(in previous, in finalComputed);
            arenaState.RecordMatchSnapshot(slot, nodeState, arena, node, nodeClassMask, packedClasses, classesExact, classCount, nodeAttrMask, nodeScope);
            arena.ClearDirty(node, DirtyFlags.Style);
            wasApplied = false;
            return syncImpact;
        }

        if (globalSheets.Count == 0 && hasScoped)
        {
            return ApplySingleSheetCore(
                arena, arenaState, node, scopedSheet!,
                propagateToChildren, syncInheritedWhenSkipped: true,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState,
                out finalComputed, out changedInherited, out wasApplied);
        }

        if (globalSheets.Count == 1 && !hasScoped)
        {
            return ApplySingleSheetCore(
                arena, arenaState, node, globalSheets[0],
                propagateToChildren, syncInheritedWhenSkipped: true,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState,
                out finalComputed, out changedInherited, out wasApplied);
        }

        var combined = arenaState.GetCombinedSheetsSpan(hasScoped ? scopedSheet : null);
        return ApplyMultiSheetCore(
            arena, arenaState, node, combined,
            propagateToChildren, syncInheritedWhenSkipped: true,
            hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            out nodeClassMask, out nodeAttrMask, out nodeState,
            out finalComputed, out changedInherited, out wasApplied);
    }

    private static StyleChangeImpact ApplyStyleTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ResolvedStyleSheet sheet,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;

        var impact = ApplySingleSheetCore(
            arena, arenaState, node, sheet,
            propagateToChildren: false,
            syncInheritedWhenSkipped: true,
            hasAncestorBloom: true,
            ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState,
            out _, out _, out _);

        var nextAncestorClassMask = ancestorClassMask | nodeClassMask;
        var nextAncestorAttrMask = ancestorAttrMask | nodeAttrMask;
        var nextAncestorStateMask = ancestorStateMask | nodeState;

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            impact |= ApplyStyleTreeCore(
                arena, arenaState, child, sheet,
                nextAncestorClassMask, nextAncestorAttrMask, nextAncestorStateMask);
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ApplyMultiSheetTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ReadOnlySpan<ResolvedStyleSheet> sheets,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;

        var impact = ApplyMultiSheetCore(
            arena, arenaState, node, sheets,
            propagateToChildren: false,
            syncInheritedWhenSkipped: true,
            hasAncestorBloom: true,
            ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState,
            out _, out _, out _);

        var nextClassMask = ancestorClassMask | nodeClassMask;
        var nextAttrMask = ancestorAttrMask | nodeAttrMask;
        var nextStateMask = ancestorStateMask | nodeState;

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            impact |= ApplyMultiSheetTreeCore(
                arena, arenaState, child, sheets,
                nextClassMask, nextAttrMask, nextStateMask);
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ApplySingleSheetCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ResolvedStyleSheet sheet,
        bool propagateToChildren,
        bool syncInheritedWhenSkipped,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        out ulong nodeClassMask,
        out ulong nodeAttrMask,
        out ElementStateFlags nodeState,
        out ComputedStyle finalComputed,
        out InheritedPropertyFlags changedInherited,
        out bool wasApplied)
    {
        var slot = arenaState.EnsureSlot(arena, node);
        nodeClassMask = arena.GetPackedClassInfo(node, out var packedClasses, out var classesExact, out var classCount);
        nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
        nodeState = arena.GetState(node);

        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);
        if (sheet.ScopeId != 0 && nodeScope != sheet.ScopeId)
        {
            var syncImpact = syncInheritedWhenSkipped
                ? SyncForeignNodeInherited(arena, arenaState, node)
                : StyleChangeImpact.None;
            finalComputed = arenaState.GetComputed(arena, node);
            changedInherited = InheritedPropertyFlags.None;
            wasApplied = false;
            return syncImpact;
        }

        var previous = arenaState.GetPreviousComputedOrArena(arena, node, slot);
        var inherited = arenaState.GetInheritedFromParent(arena, node);
        var rootFontSize = arenaState.RootFontSize;

        var ruleComputed = ComputedStyle.FromInherited(in inherited, sheet.ThemeHash);
        var ruleExplicit = InheritedPropertyFlags.None;
        PendingLengthValues rulePending = default;
        TransitionSpec[]? ruleTransitions = null;
        var ruleAnimation = Optional<AnimationSpec>.None;
        var checkMotion = sheet.HasMotionRules;
        var hasInline = arenaState.GetInlineRaw(slot) is not null;
        List<StyleDeclaration>? importantAfterInline = null;
        Dictionary<string, string>? ruleCustomProps = null;
        List<(string Property, string RawValue)>? ruleVarBindings = null;

        var sortedRules = sheet.SortedRules;
        var ruleKeys = sheet.RuleKeys;
        for (var i = 0; i < sortedRules.Length; i++)
        {
            ref readonly var key = ref ruleKeys[i];
            if ((nodeState & key.RequiredState) != key.RequiredState ||
                (nodeClassMask & key.RequiredClassMask) != key.RequiredClassMask ||
                (nodeAttrMask & key.RequiredAttributeMask) != key.RequiredAttributeMask)
            {
                continue;
            }

            if (hasAncestorBloom &&
                ((ancestorClassMask & key.RequiredAncestorClassMask) != key.RequiredAncestorClassMask ||
                 (ancestorAttrMask & key.RequiredAncestorAttributeMask) != key.RequiredAncestorAttributeMask ||
                 (ancestorStateMask & key.RequiredAncestorStateMask) != key.RequiredAncestorStateMask))
            {
                continue;
            }

            var rule = sortedRules[i];
            if (rule.MediaQuery is not null)
            {
                var mediaEnv = arenaState.GetMediaEnvironment();
                if (!rule.MediaQuery.Matches(in mediaEnv)) continue;
            }
            if (!rule.Selector.Matches(
                    arena, arenaState, node, nodeClassMask, nodeAttrMask, nodeState,
                    requiredScopeId: sheet.ScopeId,
                    hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                    classesExact, packedClasses))
            {
                continue;
            }

            rule.Declarations.ApplyTo(ref ruleComputed, ref ruleExplicit, ref rulePending, inherited.FontSize, rootFontSize);
            if (hasInline && rule.IsImportant)
            {
                (importantAfterInline ??= new List<StyleDeclaration>(2)).Add(rule.Declarations);
            }
            if (rule.Declarations.HasCustomPropsOrVars)
            {
                CollectCustomPropsAndVars(rule.Declarations, ref ruleCustomProps, ref ruleVarBindings);
            }
            if (checkMotion && rule.Declarations.HasMotion)
            {
                rule.Declarations.ApplyMotionTo(ref ruleTransitions, ref ruleAnimation);
            }
        }

        wasApplied = true;
        return FinalizeAndCommit(
            arena, arenaState, node, slot, in previous, in ruleComputed, ruleExplicit, in rulePending,
            ruleTransitions, in ruleAnimation, checkMotion,
            inherited.FontSize, rootFontSize,
            nodeState, nodeClassMask, packedClasses, classesExact, classCount, nodeAttrMask, nodeScope,
            propagateToChildren, out finalComputed, out changedInherited,
            ruleCustomProps, ruleVarBindings, importantAfterInline);
    }

    private static StyleChangeImpact ApplyMultiSheetCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ReadOnlySpan<ResolvedStyleSheet> sheets,
        bool propagateToChildren,
        bool syncInheritedWhenSkipped,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        out ulong nodeClassMask,
        out ulong nodeAttrMask,
        out ElementStateFlags nodeState,
        out ComputedStyle finalComputed,
        out InheritedPropertyFlags changedInherited,
        out bool wasApplied)
    {
        var slot = arenaState.EnsureSlot(arena, node);
        nodeClassMask = arena.GetPackedClassInfo(node, out var packedClasses, out var classesExact, out var classCount);
        nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
        nodeState = arena.GetState(node);

        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);

        // Identify applicable sheets for this node's scope without heap allocation
        var applicableCount = 0;
        var singleApplicableIndex = -1;
        uint themeHash = 0;
        for (var s = 0; s < sheets.Length; s++)
        {
            var sh = sheets[s];
            if (sh.ScopeId == 0 || sh.ScopeId == nodeScope)
            {
                applicableCount++;
                singleApplicableIndex = s;
                if (sh.ThemeHash != 0) themeHash = sh.ThemeHash;
            }
        }

        if (applicableCount == 0)
        {
            var syncImpact = syncInheritedWhenSkipped
                ? SyncForeignNodeInherited(arena, arenaState, node)
                : StyleChangeImpact.None;
            finalComputed = arenaState.GetComputed(arena, node);
            changedInherited = InheritedPropertyFlags.None;
            wasApplied = false;
            return syncImpact;
        }

        if (applicableCount == 1)
        {
            return ApplySingleSheetCore(
                arena, arenaState, node, sheets[singleApplicableIndex],
                propagateToChildren, syncInheritedWhenSkipped,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState,
                out finalComputed, out changedInherited, out wasApplied);
        }

        var previous = arenaState.GetPreviousComputedOrArena(arena, node, slot);
        var inherited = arenaState.GetInheritedFromParent(arena, node);
        var rootFontSize = arenaState.RootFontSize;
        var ruleComputed = ComputedStyle.FromInherited(in inherited, themeHash);
        var ruleExplicit = InheritedPropertyFlags.None;
        PendingLengthValues rulePending = default;
        TransitionSpec[]? ruleTransitions = null;
        var ruleAnimation = Optional<AnimationSpec>.None;
        var checkMotion = false;
        var hasInline = arenaState.GetInlineRaw(slot) is not null;
        List<StyleDeclaration>? importantAfterInline = null;
        Dictionary<string, string>? ruleCustomProps = null;
        List<(string Property, string RawValue)>? ruleVarBindings = null;
        for (var s = 0; s < sheets.Length; s++)
        {
            if (sheets[s].HasMotionRules) { checkMotion = true; break; }
        }

        // Zero-allocation K-way merge over pre-sorted sheet rule spans ordered by (IsImportant, Specificity, SheetOrder, SourceOrder)
        Span<int> cursors = sheets.Length <= 16 ? stackalloc int[sheets.Length] : new int[sheets.Length];
        for (var s = 0; s < sheets.Length; s++)
        {
            var sh = sheets[s];
            if (sh.ScopeId != 0 && sh.ScopeId != nodeScope)
            {
                cursors[s] = -1;
                continue;
            }
            cursors[s] = FindNextMatchingRule(
                arena, arenaState, node, nodeClassMask, packedClasses, classesExact, nodeAttrMask, nodeState,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                sh, startIndex: 0);
        }

        while (true)
        {
            var bestSheet = -1;
            StyleRule? bestRule = null;

            for (var s = 0; s < sheets.Length; s++)
            {
                var idx = cursors[s];
                if (idx < 0) continue;
                var candidate = sheets[s].SortedRules[idx];
                if (bestRule is null || CompareForCascade(candidate, s, bestRule, bestSheet) < 0)
                {
                    bestRule = candidate;
                    bestSheet = s;
                }
            }

            if (bestRule is null) break;

            bestRule.Declarations.ApplyTo(ref ruleComputed, ref ruleExplicit, ref rulePending, inherited.FontSize, rootFontSize);
            if (hasInline && bestRule.IsImportant)
            {
                (importantAfterInline ??= new List<StyleDeclaration>(2)).Add(bestRule.Declarations);
            }
            if (bestRule.Declarations.HasCustomPropsOrVars)
            {
                CollectCustomPropsAndVars(bestRule.Declarations, ref ruleCustomProps, ref ruleVarBindings);
            }
            if (checkMotion && bestRule.Declarations.HasMotion)
            {
                bestRule.Declarations.ApplyMotionTo(ref ruleTransitions, ref ruleAnimation);
            }
            cursors[bestSheet] = FindNextMatchingRule(
                arena, arenaState, node, nodeClassMask, packedClasses, classesExact, nodeAttrMask, nodeState,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                sheets[bestSheet], startIndex: cursors[bestSheet] + 1);
        }

        wasApplied = true;
        return FinalizeAndCommit(
            arena, arenaState, node, slot, in previous, in ruleComputed, ruleExplicit, in rulePending,
            ruleTransitions, in ruleAnimation, checkMotion,
            inherited.FontSize, rootFontSize,
            nodeState, nodeClassMask, packedClasses, classesExact, classCount, nodeAttrMask, nodeScope,
            propagateToChildren, out finalComputed, out changedInherited,
            ruleCustomProps, ruleVarBindings, importantAfterInline);
    }

    private static int FindNextMatchingRule(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ulong nodeClassMask,
        ulong packedClasses,
        bool classesExact,
        ulong nodeAttrMask,
        ElementStateFlags nodeState,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        ResolvedStyleSheet sheet,
        int startIndex)
    {
        var rules = sheet.SortedRules;
        var ruleKeys = sheet.RuleKeys;
        for (var i = startIndex; i < rules.Length; i++)
        {
            ref readonly var key = ref ruleKeys[i];
            if ((nodeState & key.RequiredState) != key.RequiredState ||
                (nodeClassMask & key.RequiredClassMask) != key.RequiredClassMask ||
                (nodeAttrMask & key.RequiredAttributeMask) != key.RequiredAttributeMask)
            {
                continue;
            }

            if (hasAncestorBloom &&
                ((ancestorClassMask & key.RequiredAncestorClassMask) != key.RequiredAncestorClassMask ||
                 (ancestorAttrMask & key.RequiredAncestorAttributeMask) != key.RequiredAncestorAttributeMask ||
                 (ancestorStateMask & key.RequiredAncestorStateMask) != key.RequiredAncestorStateMask))
            {
                continue;
            }

            var rule = rules[i];
            if (rule.MediaQuery is not null)
            {
                var mediaEnv = arenaState.GetMediaEnvironment();
                if (!rule.MediaQuery.Matches(in mediaEnv)) continue;
            }
            if (rule.Selector.Matches(
                    arena, arenaState, node, nodeClassMask, nodeAttrMask, nodeState,
                    requiredScopeId: sheet.ScopeId,
                    hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                    classesExact, packedClasses))
            {
                return i;
            }
        }
        return -1;
    }

    private static int CompareForCascade(StyleRule a, int sheetA, StyleRule b, int sheetB)
    {
        var cmp = a.IsImportant.CompareTo(b.IsImportant);
        if (cmp != 0) return cmp;
        cmp = a.Specificity.CompareTo(b.Specificity);
        if (cmp != 0) return cmp;
        cmp = sheetA.CompareTo(sheetB);
        if (cmp != 0) return cmp;
        return a.SourceOrder.CompareTo(b.SourceOrder);
    }

    private static StyleChangeImpact SyncForeignNodeInherited(NodeArena arena, ArenaStyleState arenaState, NodeId node)
    {
        var parent = arena.GetTopology(node).Parent;
        if (parent.IsNone || !arena.IsAlive(parent)) return StyleChangeImpact.None;
        var parentInherited = arenaState.GetInheritedFromParent(arena, node);
        var syntheticParent = ComputedStyle.FromInherited(in parentInherited, 0u);
        return arenaState.SyncInheritedFromParent(arena, node, in syntheticParent, InheritedPropertyFlags.All);
    }

    private static StyleChangeImpact FinalizeAndCommit(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        int slot,
        in ComputedStyle previous,
        in ComputedStyle ruleComputed,
        InheritedPropertyFlags ruleExplicit,
        in PendingLengthValues rulePending,
        TransitionSpec[]? ruleTransitions,
        in Optional<AnimationSpec> ruleAnimation,
        bool sheetHasMotion,
        float parentFontSize,
        float rootFontSize,
        ElementStateFlags nodeState,
        ulong nodeClassMask,
        ulong packedClasses,
        bool classesExact,
        int classCount,
        ulong nodeAttrMask,
        ushort nodeScope,
        bool propagateToChildren,
        out ComputedStyle finalComputed,
        out InheritedPropertyFlags changedInherited,
        Dictionary<string, string>? ruleCustomProps = null,
        List<(string Property, string RawValue)>? ruleVarBindings = null,
        List<StyleDeclaration>? importantAfterInline = null)
    {
        var inlineDecl = arenaState.GetInlineRaw(slot);
        var animController = arenaState.AnimationController;
        var hasCustomOrVars = arenaState.HasAnyCustomProperties
            || ruleCustomProps is not null
            || ruleVarBindings is not null
            || (inlineDecl is not null && inlineDecl.HasCustomPropsOrVars);
        if (inlineDecl is null && !rulePending.HasAny && !sheetHasMotion && !arenaState.HasAnyMotion && animController is null && !hasCustomOrVars && importantAfterInline is null)
        {
            finalComputed = ruleComputed;
            if (finalComputed.CurrentColorMask != 0)
            {
                ResolveCurrentColors(ref finalComputed);
            }
            arenaState.SetRulePendingUnchecked(slot, in rulePending);
            arenaState.SetRelativeDepsUnchecked(slot, rulePending.Deps);
            if (arena.GetTopology(node).Parent.IsNone)
            {
                arenaState.UpdateImplicitRootFontSize(finalComputed.FontSize);
            }

            arenaState.SetRuleAndComputed(slot, in finalComputed, ruleExplicit, in finalComputed, ruleExplicit);
            arenaState.RecordMatchSnapshot(slot, nodeState, arena, node, nodeClassMask, packedClasses, classesExact, classCount, nodeAttrMask, nodeScope);

            var fastImpact = CommitComputedStyle(arena, arenaState, node, in previous, in finalComputed, updateThemeHash: true, skipProperties: AnimatableProperty.None);
            arena.ClearDirty(node, DirtyFlags.Style);

            changedInherited = ArenaStyleState.DiffInherited(in previous, in finalComputed);
            if (propagateToChildren && changedInherited != InheritedPropertyFlags.None)
            {
                arenaState.PropagateInheritedToChildren(arena, node, in finalComputed, changedInherited);
            }

            return fastImpact;
        }

        var hadPreviousComputed = arenaState.HasComputedUnchecked(slot);
        var prevAnimation = arenaState.GetNodeAnimationUnchecked(slot);

        var resolvedRuleComputed = ruleComputed;
        var resolvedRulePending = rulePending;
        var resolvedRuleAnimation = ruleAnimation;
        finalComputed = ruleComputed;
        var finalExplicit = ruleExplicit;
        var finalPending = rulePending;
        var finalTransitions = ruleTransitions;
        var finalAnimation = ruleAnimation;

        if (inlineDecl is not null)
        {
            inlineDecl.ApplyTo(ref finalComputed, ref finalExplicit, ref finalPending, parentFontSize, rootFontSize);
            if (inlineDecl.HasMotion)
            {
                inlineDecl.ApplyMotionTo(ref finalTransitions, ref finalAnimation);
            }
            if (importantAfterInline is not null)
            {
                for (var impIdx = 0; impIdx < importantAfterInline.Count; impIdx++)
                {
                    importantAfterInline[impIdx].ApplyTo(ref finalComputed, ref finalExplicit, ref finalPending, parentFontSize, rootFontSize);
                }
            }
        }

        if (hasCustomOrVars)
        {
            var effectiveCustomProps = arenaState.ResolveAndStoreCustomProperties(
                arena, node, slot, ruleCustomProps, inlineDecl?.CustomProperties);
            var vpW = arenaState.ViewportWidth;
            var vpH = arenaState.ViewportHeight;
            var applyVar = CssVariableResolver.s_applyExpandedHandler;
            if (ruleVarBindings is not null && applyVar is not null)
            {
                for (var vi = 0; vi < ruleVarBindings.Count; vi++)
                {
                    var vb = ruleVarBindings[vi];
                    if (CssVariableResolver.TryExpand(vb.RawValue, effectiveCustomProps, out var expanded))
                    {
                        applyVar(vb.Property, expanded, ref finalComputed, ref finalExplicit, ref finalPending, ref finalTransitions, ref finalAnimation, parentFontSize, rootFontSize, vpW, vpH);
                        applyVar(vb.Property, expanded, ref resolvedRuleComputed, ref ruleExplicit, ref resolvedRulePending, ref ruleTransitions, ref resolvedRuleAnimation, parentFontSize, rootFontSize, vpW, vpH);
                    }
                }
            }
            if (inlineDecl?.VarBindings is { Count: > 0 } inlineVars && applyVar is not null)
            {
                for (var vi = 0; vi < inlineVars.Count; vi++)
                {
                    var vb = inlineVars[vi];
                    if (CssVariableResolver.TryExpand(vb.RawValue, effectiveCustomProps, out var expanded))
                    {
                        applyVar(vb.Property, expanded, ref finalComputed, ref finalExplicit, ref finalPending, ref finalTransitions, ref finalAnimation, parentFontSize, rootFontSize, vpW, vpH);
                    }
                }
            }
        }

        // Update implicit root font-size BEFORE resolving rem units on the root node itself.
        if (arena.GetTopology(node).Parent.IsNone)
        {
            arenaState.UpdateImplicitRootFontSize(finalComputed.FontSize);
            rootFontSize = arenaState.RootFontSize;
        }

        if (resolvedRulePending.HasAny || finalPending.HasAny)
        {
            arenaState.GetContainingBlockSize(arena, node, out var cbWidth, out var cbHeight);
            var vpW = arenaState.ViewportWidth;
            var vpH = arenaState.ViewportHeight;
            if (resolvedRulePending.HasAny)
            {
                resolvedRulePending.ResolveInto(ref resolvedRuleComputed, cbWidth, cbHeight, parentFontSize, rootFontSize, vpW, vpH);
            }
            if (finalPending.HasAny)
            {
                finalPending.ResolveInto(ref finalComputed, cbWidth, cbHeight, parentFontSize, rootFontSize, vpW, vpH);
            }
        }

        if (resolvedRuleComputed.CurrentColorMask != 0)
        {
            ResolveCurrentColors(ref resolvedRuleComputed);
        }
        if (finalComputed.CurrentColorMask != 0)
        {
            ResolveCurrentColors(ref finalComputed);
        }

        arenaState.SetRulePendingUnchecked(slot, in resolvedRulePending);
        var finalPct = StylePercentDimensions.FromPending(in finalPending, finalComputed.FontSize, rootFontSize);
        var percentDimsChanged = arenaState.SetPercentDimensionsUnchecked(slot, in finalPct);
        arenaState.SetRelativeDepsUnchecked(slot, finalPending.Deps);

        arenaState.SetRuleAndComputed(slot, in resolvedRuleComputed, ruleExplicit, in finalComputed, finalExplicit);
        arenaState.SetRuleMotionUnchecked(slot, ruleTransitions, in resolvedRuleAnimation);
        arenaState.SetNodeTransitionsUnchecked(slot, finalTransitions);
        arenaState.SetNodeAnimationUnchecked(slot, in finalAnimation);
        arenaState.RecordMatchSnapshot(slot, nodeState, arena, node, nodeClassMask, packedClasses, classesExact, classCount, nodeAttrMask, nodeScope);

        var skipProperties = AnimatableProperty.None;
        if (animController is not null && !arenaState.SuppressAutoTransitions)
        {
            // 1. Cancel removed/changed declarative @keyframes BEFORE commit so CommitComputedStyle restores underlying values.
            animController.CancelRemovedStyleAnimation(node, in prevAnimation, in finalAnimation);

            if (finalTransitions is { Length: > 0 } || animController.HasActiveAnimations)
            {
                skipProperties = animController.SyncDeclaredStyleTransitions(
                    arena, node, in previous, in finalComputed, finalTransitions, hadPreviousComputed, arenaState.SuppressedTransitionProperties);
                var activeKfMask = animController.GetActiveKeyframePropertyMask(node);
                if (activeKfMask != AnimatableProperty.None)
                {
                    animController.RefreshActiveKeyframeBaseValues(node, in finalComputed);
                    skipProperties |= activeKfMask;
                }
            }
        }

        // 2. Commit all non-animated properties (reconciling Scale/Rotate cleanly when an animation was cancelled).
        var impact = CommitComputedStyle(arena, arenaState, node, in previous, in finalComputed, updateThemeHash: true, skipProperties);
        if (percentDimsChanged)
        {
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        arena.ClearDirty(node, DirtyFlags.Style);

        // 3. Start newly added/changed declarative @keyframes AFTER commit so BaseValues captures newly committed next values.
        if (animController is not null && !arenaState.SuppressAutoTransitions)
        {
            animController.StartAddedStyleAnimation(arena, node, in prevAnimation, in finalAnimation);
        }

        changedInherited = ArenaStyleState.DiffInherited(in previous, in finalComputed);
        if (propagateToChildren && changedInherited != InheritedPropertyFlags.None)
        {
            arenaState.PropagateInheritedToChildren(arena, node, in finalComputed, changedInherited);
        }

        return impact;
    }

    /// <summary>
    /// Sets or clears the CSS <c>id</c> attribute on <paramref name="node"/> (used by <c>#id</c> selectors)
    /// and marks the node style-dirty when the value changes.
    /// </summary>
    public static void SetElementId(NodeArena arena, NodeId node, string? id)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var trimmed = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        var atom = trimmed is not null ? CssAtomRegistry.Intern(trimmed) : (ushort)0;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        if (arenaState.SetElementIdAtom(arena, node, atom))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    /// <summary>Returns the CSS <c>id</c> attribute currently set on <paramref name="node"/>, or <see langword="null"/> if unset.</summary>
    public static string? GetElementId(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null) return null;
        var atom = arenaState.GetElementIdAtom(node);
        return atom != 0 ? CssAtomRegistry.GetName(atom) : null;
    }

    /// <summary>
    /// Sets or updates a <c>data-*</c> attribute on a node (pass <see langword="null"/> to remove it)
    /// and marks the node style-dirty when the value changes.
    /// </summary>
    public static void SetDataAttribute(NodeArena arena, NodeId node, string name, string? value)
    {
        var nameAtom = StyleSelector.InternAttributeName(name);
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        if (arenaState.SetDataAttribute(arena, node, nameAtom, value))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    /// <summary>Removes a <c>data-*</c> attribute from a node and marks the node style-dirty if it was present.</summary>
    public static void RemoveDataAttribute(NodeArena arena, NodeId node, string name)
    {
        _ = arena.GetDirty(node);
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return;
        }
        if (!StyleSelector.TryGetAttributeAtom(name, out var nameAtom))
        {
            return;
        }
        if (arenaState.RemoveDataAttribute(arena, node, nameAtom))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    /// <summary>Gets the value of a <c>data-*</c> attribute on a node, or <see langword="null"/> if absent.</summary>
    public static string? GetDataAttribute(NodeArena arena, NodeId node, string name)
    {
        _ = arena.GetDirty(node);
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return null;
        }
        if (!StyleSelector.TryGetAttributeAtom(name, out var nameAtom))
        {
            return null;
        }
        return arenaState.TryGetDataAttribute(node, nameAtom, out var value) ? value : null;
    }

    /// <summary>Returns whether the specified <c>data-*</c> attribute is present on the node.</summary>
    public static bool HasDataAttribute(NodeArena arena, NodeId node, string name)
        => GetDataAttribute(arena, node, name) is not null;

    /// <summary>
    /// Collects all <c>data-*</c> attributes currently set on <paramref name="node"/> into <paramref name="results"/>
    /// (sorted lexicographically by attribute name). Never invoked on the frame hot path.
    /// </summary>
    public static void CollectDataAttributes(NodeArena arena, NodeId node, List<KeyValuePair<string, string>> results)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();
        if (!arena.IsAlive(node)) return;
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null) return;
        arenaState.CollectDataAttributes(node, results);
    }

    /// <summary>
    /// Mutates a matched stylesheet rule inside <paramref name="arena"/> using per-arena copy-on-write cloning
    /// so shared cached stylesheets in <see cref="StyleSheetCache"/> are never corrupted. Used by live F12 DevTools editing.
    /// </summary>
    public static bool TryEditStyleRule(
        NodeArena arena,
        ushort scopeId,
        int sheetIndex,
        int ruleIndex,
        Action<StyleDeclaration> editAction)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(editAction);
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return false;
        }
        if (!arenaState.TryGetEditableStyleRule(scopeId, sheetIndex, ruleIndex, out var rule) || rule is null)
        {
            return false;
        }
        editAction(rule.Declarations);
        return true;
    }

    /// <summary>
    /// Clones the current <see cref="StyleDeclaration"/> of a matched stylesheet rule inside <paramref name="arena"/>
    /// (used by DevTools to snapshot rule declarations before live edits for toggle/undo/reset).
    /// </summary>
    public static StyleDeclaration? TryCloneStyleRuleDeclaration(
        NodeArena arena,
        ushort scopeId,
        int sheetIndex,
        int ruleIndex)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return null;
        }
        return arenaState.TryReadStyleRule(scopeId, sheetIndex, ruleIndex, out var rule) && rule is not null
            ? rule.Declarations.Clone()
            : null;
    }

    /// <summary>Returns the node's current computed style snapshot.</summary>
    public static ComputedStyle GetComputedStyle(NodeArena arena, NodeId node)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        return arenaState.GetComputed(arena, node);
    }

    /// <summary>
    /// Zero-allocation lookup returning the per-arena deferred percentage dimension table when at least one
    /// node in <paramref name="arena"/> uses CSS percentage <c>width</c>/<c>height</c>.
    /// </summary>
    public static bool TryGetPercentDimensionTable(NodeArena arena, out StylePercentDimensionTable? table)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            table = arenaState.TryGetPercentDimensionTable();
            return table is not null;
        }
        table = null;
        return false;
    }

    /// <summary>
    /// Zero-allocation lookup returning the node's computed <see cref="BoxShadowToken"/> when styled with at least one layer.
    /// </summary>
    public static bool TryGetComputedBoxShadow(NodeArena arena, NodeId node, out BoxShadowToken shadow)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.TryGetComputedBoxShadow(node, out shadow);
        }
        shadow = BoxShadowToken.None;
        return false;
    }

    /// <summary>Sets or removes a runtime CSS custom property (<c>--name</c>) on <paramref name="node"/> and marks style dirty.</summary>
    public static void SetCustomProperty(NodeArena arena, NodeId node, string name, string? value)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (string.IsNullOrWhiteSpace(name)) return;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.SetInlineCustomProperty(arena, node, name.Trim(), value?.Trim());
        arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
    }

    /// <summary>Gets the effective (declared or inherited) CSS custom property (<c>--name</c>) on <paramref name="node"/>.</summary>
    public static string? GetCustomProperty(NodeArena arena, NodeId node, string name)
        => ArenaStyleState.TryGet(arena, out var state) && state is not null
            ? state.GetEffectiveCustomProperty(node, name.Trim())
            : null;

    /// <summary>
    /// Expands all <c>var(--name, fallback)</c> references in <paramref name="rawValue"/> using
    /// <paramref name="node"/>'s effective (declared or inherited) custom properties.
    /// </summary>
    public static bool TryExpandCustomProperties(NodeArena arena, NodeId node, string rawValue, out string expanded)
    {
        ArgumentNullException.ThrowIfNull(arena);
        Dictionary<string, string>? props = null;
        if (ArenaStyleState.TryGet(arena, out var state) && state is not null)
        {
            props = state.GetEffectiveCustomPropertiesMap(node);
        }
        return CssVariableResolver.TryExpand(rawValue, props, out expanded);
    }

    /// <summary>
    /// Resolves any <see cref="CssLength"/> (<c>px</c>, <c>em</c>, <c>rem</c>, <c>vw</c>, <c>vh</c>, <c>vmin</c>,
    /// <c>vmax</c>, <c>calc()</c>, <c>min()</c>, <c>max()</c>, <c>clamp()</c>) against <paramref name="node"/>'s live
    /// font-size, root font-size, containing block, and viewport dimensions.
    /// </summary>
    public static float ResolveLengthPx(NodeArena arena, NodeId node, CssLength length, float containingSize = float.NaN)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (length.Unit == CssLengthUnit.Px) return length.PxValue;
        var fs = arena.IsAlive(node) ? arena.GetVisualStyle(node).FontSize : 0f;
        if (fs <= 0f) fs = NodeVisualStyle.Default.FontSize;
        var rootFs = 16f;
        var vpW = 0f;
        var vpH = 0f;
        if (ArenaStyleState.TryGet(arena, out var state) && state is not null)
        {
            rootFs = state.RootFontSize;
            vpW = state.ViewportWidth;
            vpH = state.ViewportHeight;
            if (!float.IsFinite(containingSize) && arena.IsAlive(node))
            {
                state.GetContainingBlockSize(arena, node, out containingSize, out _);
            }
        }
        var ctx = new CssLengthContext(float.IsFinite(containingSize) ? containingSize : vpW, fs, fs, rootFs, vpW, vpH);
        return length.TryResolve(in ctx, out var px) ? px : 0f;
    }

    /// <summary>
    /// Registers a per-arena callback invoked automatically whenever viewport size, media environment, root font-size,
    /// or style-dirty mutations (such as <c>--*</c> custom property changes) require extended layout rules to re-evaluate.
    /// Dispose the returned token on component unmount.
    /// </summary>
    public static IDisposable RegisterResponsiveLayoutCallback(NodeArena arena, Action callback)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(callback);
        return ArenaStyleState.GetOrCreate(arena).RegisterResponsiveLayoutCallback(callback);
    }

    /// <summary>Zero-allocation lookup returning per-corner <c>border-radius</c> overrides when set on <paramref name="node"/>.</summary>
    public static bool TryGetComputedCornerRadii(NodeArena arena, NodeId node, out CornerRadii radii)
    {
        if (ArenaStyleState.TryGet(arena, out var state) && state is not null)
            return state.TryGetComputedCornerRadii(node, out radii);
        radii = default;
        return false;
    }

    /// <summary>Zero-allocation lookup returning a visible CSS <c>outline</c> token when set on <paramref name="node"/>.</summary>
    public static bool TryGetComputedOutline(NodeArena arena, NodeId node, out OutlineStyleToken outline)
    {
        if (ArenaStyleState.TryGet(arena, out var state) && state is not null)
            return state.TryGetComputedOutline(node, out outline);
        outline = default;
        return false;
    }

    /// <summary>Zero-allocation check returning <see langword="true"/> when at least one node in <paramref name="arena"/> has <c>visibility: hidden</c>.</summary>
    public static bool HasAnyVisibilityHidden(NodeArena arena)
        => ArenaStyleState.TryGet(arena, out var state) && state is not null && state.HasAnyVisibilityHidden;

    /// <summary>Zero-allocation check returning <see langword="true"/> when <paramref name="node"/> has <c>visibility: hidden</c>.</summary>
    public static bool IsVisibilityHidden(NodeArena arena, NodeId node)
        => ArenaStyleState.TryGet(arena, out var state) && state is not null && state.IsVisibilityHidden(node);

    /// <summary>Zero-allocation lookup returning the inherited CSS <c>cursor</c> hint on <paramref name="node"/>.</summary>
    public static CssCursor GetComputedCursor(NodeArena arena, NodeId node)
        => ArenaStyleState.TryGet(arena, out var state) && state is not null ? state.GetComputedCursor(node) : CssCursor.Auto;

    /// <summary>Zero-allocation lookup returning non-default CSS-04 typography extras on <paramref name="node"/>.</summary>
    public static bool TryGetComputedTypographyExtras(
        NodeArena arena,
        NodeId node,
        out CssFontStyle fontStyle,
        out CssTextDecorationLine decorationLine,
        out uint decorationColorRgba,
        out CssTextTransform textTransform,
        out float letterSpacing,
        out CssWordBreak wordBreak,
        out CssOverflowWrap overflowWrap,
        out TextShadowToken textShadow)
    {
        if (ArenaStyleState.TryGet(arena, out var state) && state is not null)
            return state.TryGetComputedTypographyExtras(node, out fontStyle, out decorationLine, out decorationColorRgba, out textTransform, out letterSpacing, out wordBreak, out overflowWrap, out textShadow);
        fontStyle = CssFontStyle.Normal;
        decorationLine = CssTextDecorationLine.None;
        decorationColorRgba = 0u;
        textTransform = CssTextTransform.None;
        letterSpacing = 0f;
        wordBreak = CssWordBreak.Normal;
        overflowWrap = CssOverflowWrap.Normal;
        textShadow = TextShadowToken.None;
        return false;
    }

    /// <summary>Zero-allocation lookup returning per-side border color overrides when set on <paramref name="node"/>.</summary>
    public static bool TryGetSideBorderColors(NodeArena arena, NodeId node, out SideBorderColors colors)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.TryGetSideBorderColors(node, out colors);
        }
        colors = default;
        return false;
    }

    /// <summary>Zero-allocation lookup returning non-default CSS <c>border-style</c> and per-side overrides on <paramref name="node"/>.</summary>
    public static bool TryGetComputedBorderStyle(
        NodeArena arena,
        NodeId node,
        out CssBorderStyle uniformStyle,
        out SideBorderStyles sideStyles)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.TryGetComputedBorderStyle(node, out uniformStyle, out sideStyles);
        }
        uniformStyle = CssBorderStyle.Solid;
        sideStyles = default;
        return false;
    }

    private static void CollectCustomPropsAndVars(
        StyleDeclaration decl,
        ref Dictionary<string, string>? customProps,
        ref List<(string Property, string RawValue)>? varBindings)
    {
        if (decl.CustomProperties is { Count: > 0 } cp)
        {
            customProps ??= new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in cp) customProps[kv.Key] = kv.Value;
        }
        if (decl.VarBindings is { Count: > 0 } vb)
        {
            varBindings ??= new List<(string, string)>(vb.Count);
            for (var i = 0; i < vb.Count; i++) varBindings.Add(vb[i]);
        }
    }

    private static void ResolveCurrentColors(ref ComputedStyle target)
    {
        var cc = target.TextColorRgba;
        var mask = target.CurrentColorMask;
        if ((mask & (1 << 0)) != 0) target.BackgroundRgba = cc;
        if ((mask & (1 << 1)) != 0) target.BorderColorRgba = cc;
        if ((mask & (1 << 2)) != 0) target.SideBorderColors = target.SideBorderColors.WithTop(cc);
        if ((mask & (1 << 3)) != 0) target.SideBorderColors = target.SideBorderColors.WithRight(cc);
        if ((mask & (1 << 4)) != 0) target.SideBorderColors = target.SideBorderColors.WithBottom(cc);
        if ((mask & (1 << 5)) != 0) target.SideBorderColors = target.SideBorderColors.WithLeft(cc);
    }

    /// <summary>Zero-allocation lookup returning non-default CSS <c>text-align</c>, <c>white-space</c>, and <c>text-overflow</c> values on <paramref name="node"/>.</summary>
    public static bool TryGetComputedTextStyle(
        NodeArena arena,
        NodeId node,
        out CssTextAlign textAlign,
        out CssWhiteSpace whiteSpace,
        out CssTextOverflow textOverflow)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.TryGetComputedTextStyle(node, out textAlign, out whiteSpace, out textOverflow);
        }
        textAlign = CssTextAlign.Unset;
        whiteSpace = CssWhiteSpace.Normal;
        textOverflow = CssTextOverflow.Clip;
        return false;
    }

    /// <summary>Zero-allocation lookup returning the CSS gradient background string (<c>linear-gradient(...)</c> / <c>radial-gradient(...)</c>) on <paramref name="node"/>, if any.</summary>
    public static bool TryGetComputedBackgroundGradient(NodeArena arena, NodeId node, out string? cssGradient)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.TryGetComputedBackgroundGradient(node, out cssGradient);
        }
        cssGradient = null;
        return false;
    }

    /// <summary>
    /// Attaches (or detaches when <see langword="null"/>) an <see cref="AnimationController"/> to <paramref name="arena"/>
    /// so stylesheet rules declaring <c>transition</c> or <c>animation</c> drive automatically on style changes.
    /// </summary>
    public static void AttachAnimationController(NodeArena arena, AnimationController? controller)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.AnimationController = controller;
    }

    /// <summary>Returns the <see cref="AnimationController"/> attached to <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static AnimationController? GetAnimationController(NodeArena arena)
        => ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null
            ? arenaState.AnimationController
            : null;

    /// <summary>Returns the node's current 2D compositor scale/rotation transform (<see cref="NodeCompositorTransform.Identity"/> if unset).</summary>
    public static NodeCompositorTransform GetCompositorTransform(NodeArena arena, NodeId node)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.GetCompositorTransform(node);
        }
        return NodeCompositorTransform.Identity;
    }

    /// <summary>Zero-allocation check returning <see langword="true"/> when at least one node in <paramref name="arena"/> has a compositor transform.</summary>
    public static bool HasAnyCompositorTransforms(NodeArena arena)
        => ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null && arenaState.HasAnyCompositorTransforms;

    /// <summary>Zero-allocation lookup returning <see langword="true"/> when <paramref name="node"/> has a non-identity compositor transform.</summary>
    public static bool TryGetCompositorTransform(NodeArena arena, NodeId node, out NodeCompositorTransform transform)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.TryGetCompositorTransform(node, out transform);
        }
        transform = NodeCompositorTransform.Identity;
        return false;
    }

    /// <summary>Sets a node's 2D compositor scale/rotation transform and marks ONLY <see cref="DirtyFlags.Compositor"/>.</summary>
    public static void SetCompositorTransform(NodeArena arena, NodeId node, in NodeCompositorTransform transform)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.SetCompositorTransform(arena, node, in transform);
        arena.MarkDirty(node, DirtyFlags.Compositor);
    }

    internal static void SetCompositorTransformUnmarked(NodeArena arena, NodeId node, in NodeCompositorTransform transform)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.SetCompositorTransform(arena, node, in transform);
    }

    /// <summary>Returns the resolved CSS <c>transition</c> list on <paramref name="node"/>, or <see langword="null"/> if none.</summary>
    public static IReadOnlyList<TransitionSpec>? GetComputedTransitions(NodeArena arena, NodeId node)
    {
        _ = arena.GetDirty(node);
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            return arenaState.GetNodeTransitions(node);
        }
        return null;
    }

    /// <summary>Returns the resolved CSS <c>animation</c> specification on <paramref name="node"/>, or <see langword="null"/> if none.</summary>
    public static AnimationSpec? GetComputedAnimation(NodeArena arena, NodeId node)
    {
        _ = arena.GetDirty(node);
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            var anim = arenaState.GetNodeAnimation(node);
            return anim.HasValue ? anim.Value : null;
        }
        return null;
    }

    /// <summary>Returns a copy of the node's Layer-2 inline overrides, or <see langword="null"/> if none are set.</summary>
    public static StyleDeclaration? GetInlineStyle(NodeArena arena, NodeId node)
    {
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            _ = arena.GetDirty(node);
            return null;
        }
        return arenaState.CloneInline(arena, node);
    }

    /// <summary>
    /// Sets or replaces the node's Layer-2 inline overrides (pass <see langword="null"/> to clear) and commits the resulting style immediately.
    /// Inline overrides always take precedence over stylesheet rules and persist across subsequent <see cref="ApplyStyleSheet"/> calls.
    /// </summary>
    public static StyleChangeImpact SetInlineStyle(NodeArena arena, NodeId node, StyleDeclaration? inlineStyle)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        var slot = arenaState.EnsureSlot(arena, node);
        var hadPreviousComputed = arenaState.HasComputedUnchecked(slot);
        var prevAnimation = arenaState.GetNodeAnimationUnchecked(slot);
        var next = arenaState.SetInlineAndRecompute(arena, node, inlineStyle, out var previous, out var changedInherited, out var percentDimsChanged);

        // Always recompute effective motion from rule-level motion + active inline override so
        // clearing or replacing an inline style never leaks stale inline transitions or animations.
        var finalTransitions = arenaState.GetRuleTransitionsUnchecked(slot);
        var finalAnimation = arenaState.GetRuleAnimationUnchecked(slot);
        if (inlineStyle is not null && inlineStyle.HasMotion)
        {
            inlineStyle.ApplyMotionTo(ref finalTransitions, ref finalAnimation);
        }
        arenaState.SetNodeTransitionsUnchecked(slot, finalTransitions);
        arenaState.SetNodeAnimationUnchecked(slot, in finalAnimation);

        var skipProperties = AnimatableProperty.None;
        var animController = arenaState.AnimationController;
        if (animController is not null && !arenaState.SuppressAutoTransitions)
        {
            animController.CancelRemovedStyleAnimation(node, in prevAnimation, in finalAnimation);

            if (finalTransitions is { Length: > 0 } || animController.HasActiveAnimations)
            {
                skipProperties = animController.SyncDeclaredStyleTransitions(
                    arena, node, in previous, in next, finalTransitions, hadPreviousComputed, arenaState.SuppressedTransitionProperties);
                var activeKfMask = animController.GetActiveKeyframePropertyMask(node);
                if (activeKfMask != AnimatableProperty.None)
                {
                    animController.RefreshActiveKeyframeBaseValues(node, in next);
                    skipProperties |= activeKfMask;
                }
            }
        }

        var impact = CommitComputedStyle(arena, arenaState, node, in previous, in next, updateThemeHash: false, skipProperties);
        if (percentDimsChanged)
        {
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        if (animController is not null && !arenaState.SuppressAutoTransitions)
        {
            animController.StartAddedStyleAnimation(arena, node, in prevAnimation, in finalAnimation);
        }

        if (changedInherited != InheritedPropertyFlags.None)
        {
            arenaState.PropagateInheritedToChildren(arena, node, in next, changedInherited);
        }

        return impact;
    }

    /// <summary>Clears all Layer-2 inline overrides on the node and restores the underlying stylesheet or default values.</summary>
    public static StyleChangeImpact ClearInlineStyle(NodeArena arena, NodeId node)
        => SetInlineStyle(arena, node, inlineStyle: null);

    /// <summary>Layer-2 fast path: applies high-frequency dynamic transforms/opacity without touching StyleSheet cache.</summary>
    public static void SetInlineTransform(NodeArena arena, NodeId node, float translateX, float translateY, float opacity = 1f)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.RecordInlineTransform(arena, node, translateX, translateY, opacity);
        ref var visual = ref arena.GetVisualStyle(node);
        visual.TranslateX = translateX;
        visual.TranslateY = translateY;
        visual.Opacity = opacity;
        arena.MarkDirty(node, DirtyFlags.Compositor);
    }

    private static StyleChangeImpact CommitComputedStyle(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        in ComputedStyle previous,
        in ComputedStyle next,
        bool updateThemeHash,
        AnimatableProperty skipProperties)
    {
        ref var layout = ref arena.GetLayoutSpec(node);
        ref var visual = ref arena.GetVisualStyle(node);
        ref var box = ref arena.GetBoxModel(node);

        var impact = StyleChangeImpact.None;

        if (layout.IsFlexRow != next.IsFlexRow)
        {
            layout.IsFlexRow = next.IsFlexRow;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if ((skipProperties & AnimatableProperty.Width) == 0
            && (layout.HasExplicitWidth != next.HasExplicitWidth || (next.HasExplicitWidth && layout.Width != next.Width)))
        {
            layout.HasExplicitWidth = next.HasExplicitWidth;
            layout.Width = next.HasExplicitWidth ? next.Width : 0f;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if ((skipProperties & AnimatableProperty.Height) == 0
            && (layout.HasExplicitHeight != next.HasExplicitHeight || (next.HasExplicitHeight && layout.Height != next.Height)))
        {
            layout.HasExplicitHeight = next.HasExplicitHeight;
            layout.Height = next.HasExplicitHeight ? next.Height : 0f;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.Gap != next.Gap)
        {
            layout.Gap = next.Gap;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.FlexGrow != next.FlexGrow)
        {
            layout.FlexGrow = next.FlexGrow;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if ((skipProperties & AnimatableProperty.Padding) == 0
            && (layout.Padding != next.Padding || box.Padding != next.Padding))
        {
            layout.Padding = next.Padding;
            box.Padding = next.Padding;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if ((skipProperties & AnimatableProperty.Margin) == 0
            && (layout.Margin != next.Margin || box.Margin != next.Margin))
        {
            layout.Margin = next.Margin;
            box.Margin = next.Margin;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.Border != next.Border || box.Border != next.Border)
        {
            layout.Border = next.Border;
            box.Border = next.Border;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.JustifyContent != next.JustifyContent)
        {
            layout.JustifyContent = next.JustifyContent;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.AlignItems != next.AlignItems)
        {
            layout.AlignItems = next.AlignItems;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.Direction != next.Direction)
        {
            layout.Direction = next.Direction;
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }

        if ((skipProperties & AnimatableProperty.Background) == 0 && visual.BackgroundRgba != next.BackgroundRgba)
        {
            visual.BackgroundRgba = next.BackgroundRgba;
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (!string.Equals(previous.BackgroundGradientCss, next.BackgroundGradientCss, StringComparison.Ordinal))
        {
            impact |= StyleChangeImpact.PaintOnly;
        }
        if ((skipProperties & AnimatableProperty.BorderColor) == 0 && visual.BorderColorRgba != next.BorderColorRgba)
        {
            visual.BorderColorRgba = next.BorderColorRgba;
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (previous.SideBorderColors != next.SideBorderColors)
        {
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (previous.BorderStyle != next.BorderStyle || previous.SideBorderStyles != next.SideBorderStyles)
        {
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (previous.CornerRadii != next.CornerRadii || previous.Outline != next.Outline || previous.Visibility != next.Visibility || previous.TextShadow != next.TextShadow)
        {
            if (next.Visibility == CssVisibility.Hidden) arenaState.MarkVisibilityHiddenPresent();
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (previous.FontStyle != next.FontStyle
            || previous.TextDecorationLine != next.TextDecorationLine
            || previous.TextDecorationColorRgba != next.TextDecorationColorRgba
            || previous.TextTransform != next.TextTransform
            || previous.LetterSpacing != next.LetterSpacing
            || previous.WordBreak != next.WordBreak
            || previous.OverflowWrap != next.OverflowWrap)
        {
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }
        if (previous.PointerEvents != next.PointerEvents)
        {
            var boundaries = arena.GetBoundaries(node);
            if (next.PointerEvents == CssPointerEvents.None)
                arena.SetBoundaries(node, boundaries | NodeBoundaryFlags.IgnoreHitTest);
            else
                arena.SetBoundaries(node, boundaries & ~NodeBoundaryFlags.IgnoreHitTest);
        }
        if (previous.TextAlign != next.TextAlign || previous.TextOverflow != next.TextOverflow)
        {
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (previous.WhiteSpace != next.WhiteSpace)
        {
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }
        if ((skipProperties & AnimatableProperty.Color) == 0 && visual.TextColorRgba != next.TextColorRgba)
        {
            visual.TextColorRgba = next.TextColorRgba;
            impact |= StyleChangeImpact.PaintOnly;
        }
        if ((skipProperties & AnimatableProperty.BorderRadius) == 0 && visual.BorderRadius != next.BorderRadius)
        {
            visual.BorderRadius = next.BorderRadius;
            impact |= StyleChangeImpact.PaintOnly;
        }
        if ((previous.BoxShadow.LayerCount != 0 || next.BoxShadow.LayerCount != 0)
            && previous.BoxShadow != next.BoxShadow)
        {
            impact |= StyleChangeImpact.PaintOnly;
        }
        if ((skipProperties & AnimatableProperty.FontSize) == 0 && visual.FontSize != next.FontSize)
        {
            visual.FontSize = next.FontSize;
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }
        if (previous.FontWeight != next.FontWeight)
        {
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }
        if (previous.LineHeight != next.LineHeight)
        {
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }
        if (visual.FontFamilyAtom != next.FontFamilyAtom)
        {
            visual.FontFamilyAtom = next.FontFamilyAtom;
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }

        if ((skipProperties & AnimatableProperty.Opacity) == 0 && visual.Opacity != next.Opacity)
        {
            visual.Opacity = next.Opacity;
            impact |= StyleChangeImpact.CompositorOnly;
        }
        if ((skipProperties & AnimatableProperty.TranslateX) == 0 && visual.TranslateX != next.TranslateX)
        {
            visual.TranslateX = next.TranslateX;
            impact |= StyleChangeImpact.CompositorOnly;
        }
        if ((skipProperties & AnimatableProperty.TranslateY) == 0 && visual.TranslateY != next.TranslateY)
        {
            visual.TranslateY = next.TranslateY;
            impact |= StyleChangeImpact.CompositorOnly;
        }

        if (arenaState.HasAnyCompositorTransforms || next.HasTransformMatrix || next.ScaleX != 1f || next.ScaleY != 1f || next.RotationDeg != 0f || next.SkewXDeg != 0f || next.SkewYDeg != 0f || next.OriginXRatio != 0.5f || next.OriginYRatio != 0.5f)
        {
            var currTr = arenaState.GetCompositorTransform(node);
            var targetTr = new NodeCompositorTransform(
                (skipProperties & AnimatableProperty.ScaleX) == 0 ? next.ScaleX : currTr.ScaleX,
                (skipProperties & AnimatableProperty.ScaleY) == 0 ? next.ScaleY : currTr.ScaleY,
                (skipProperties & AnimatableProperty.RotationDeg) == 0 ? next.RotationDeg : currTr.RotationDeg,
                next.OriginXRatio,
                next.OriginYRatio,
                next.SkewXDeg,
                next.SkewYDeg,
                next.HasTransformMatrix ? next.TransformM11 : 1f,
                next.HasTransformMatrix ? next.TransformM12 : 0f,
                next.HasTransformMatrix ? next.TransformM21 : 0f,
                next.HasTransformMatrix ? next.TransformM22 : 1f,
                next.HasTransformMatrix && (skipProperties & (AnimatableProperty.ScaleX | AnimatableProperty.ScaleY | AnimatableProperty.RotationDeg)) == 0);
            if (targetTr != currTr)
            {
                arenaState.SetCompositorTransform(arena, node, in targetTr);
                arenaState.AnimationController?.TransformSink?.OnCompositorTransformChanged(node, in targetTr);
                impact |= StyleChangeImpact.CompositorOnly;
            }
        }

        if (updateThemeHash)
        {
            visual.ThemeHash = next.ThemeHash;
        }

        var dirty = DirtyFlags.None;
        if ((impact & StyleChangeImpact.LayoutAffecting) != 0) dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        if ((impact & StyleChangeImpact.PaintOnly) != 0) dirty |= DirtyFlags.Paint;
        if ((impact & StyleChangeImpact.CompositorOnly) != 0) dirty |= DirtyFlags.Compositor;

        if (dirty != DirtyFlags.None)
        {
            arena.MarkDirty(node, dirty);
        }

        return impact;
    }
}
