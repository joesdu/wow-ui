using System.Globalization;
using System.Numerics;
using System.Text;

namespace WowUI.Style;

/// <summary>
/// Result returned by <see cref="SvgDocumentParser.Parse"/> containing the parsed GPU-ready vector geometry,
/// resolved <c>viewBox</c> coordinates, non-fatal warnings, and any fatal error message.
/// </summary>
public sealed record SvgParseResult(
    NodeVectorPathSpec? Spec,
    float ViewBoxX,
    float ViewBoxY,
    float ViewBoxWidth,
    float ViewBoxHeight,
    IReadOnlyList<string> Warnings,
    string? ErrorMessage)
{
    /// <summary>True when parsing succeeded without fatal XML or document structure errors.</summary>
    public bool Succeeded => Spec is not null && ErrorMessage is null;
}

/// <summary>
/// XXE-safe, zero-reflection, Native-AOT-compatible runtime parser for the UI SVG XML subset,
/// converting <c>&lt;svg&gt;</c> documents into immutable <see cref="NodeVectorPathSpec"/> layers.
/// </summary>
public static class SvgDocumentParser
{
    // 4/3 * (sqrt(2) - 1) cubic Bezier approximation constant for 90-degree elliptical arcs.
    private const float BezierKappa = 0.5522847498f;
    private const float DefaultViewBoxSize = 24f;
    private const uint DefaultBlackRgba = 0xFF000000u;
    private const int MaxDocumentCharacters = 4 * 1024 * 1024;
    private const int MaxNestingDepth = 256;
    private const int StackAttrTrackCapacity = 32;

    private enum ContentTokenKind : byte
    {
        StartElement = 0,
        EndElement = 1
    }

    private enum PaintKind : byte
    {
        Unset = 0,
        None = 1,
        CurrentColor = 2,
        Solid = 3
    }

    private struct SvgPaintState
    {
        public PaintKind FillKind;
        public uint FillRgba;
        public float FillOpacity;

        public PaintKind StrokeKind;
        public uint StrokeRgba;
        public float StrokeOpacity;
        public float StrokeWidth;

        public VectorFillRule FillRule;
        public VectorStrokeCap StrokeCap;
        public VectorStrokeJoin StrokeJoin;
        public float Opacity;
        public bool Hidden;
        public Matrix3x2 Transform;

        public static SvgPaintState Default => new()
        {
            FillKind = PaintKind.Unset,
            FillRgba = 0u,
            FillOpacity = 1f,
            StrokeKind = PaintKind.Unset,
            StrokeRgba = 0u,
            StrokeOpacity = 1f,
            StrokeWidth = 1f,
            FillRule = VectorFillRule.NonZero,
            StrokeCap = VectorStrokeCap.Butt,
            StrokeJoin = VectorStrokeJoin.Miter,
            Opacity = 1f,
            Hidden = false,
            Transform = Matrix3x2.Identity
        };
    }

    private struct ShapeAttributes
    {
        public string? D;
        public string? X;
        public string? Y;
        public string? Width;
        public string? Height;
        public string? Rx;
        public string? Ry;
        public string? Cx;
        public string? Cy;
        public string? R;
        public string? X1;
        public string? Y1;
        public string? X2;
        public string? Y2;
        public string? Points;
        public string? Style;
        public string? Transform;
        public string? ViewBox;
    }

    private readonly struct ViewBoxInfo(float x, float y, float width, float height)
    {
        public float X { get; } = x;
        public float Y { get; } = y;
        public float Width { get; } = width;
        public float Height { get; } = height;
    }

    /// <summary>
    /// Parses an SVG XML document string into a <see cref="SvgParseResult"/> with XXE/DTD protection and zero reflection.
    /// </summary>
    public static SvgParseResult Parse(string svgXml)
    {
        if (string.IsNullOrWhiteSpace(svgXml))
        {
            return new SvgParseResult(null, 0f, 0f, 0f, 0f, Array.Empty<string>(), "SVG XML content is null or empty.");
        }

        if (svgXml.Length > MaxDocumentCharacters)
        {
            return new SvgParseResult(
                null, 0f, 0f, 0f, 0f, Array.Empty<string>(),
                $"SVG XML document exceeds the maximum allowed length of {MaxDocumentCharacters} characters.");
        }

        var warnings = new List<string>();
        var layers = new List<VectorPathLayer>();
        var scanner = new SvgXmlScanner(svgXml.AsSpan());

        if (!scanner.TryAdvanceToRootElement(out var foundRoot))
        {
            return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, scanner.ErrorMessage);
        }

        if (!foundRoot)
        {
            return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, "SVG document does not contain a root <svg> element.");
        }

        if (!scanner.TryReadStartTagName(out var rootQName, out var rootLocalName))
        {
            return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, scanner.ErrorMessage);
        }

        if (!rootLocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
        {
            if (!scanner.TrySkipAttributesAndTagClose(rootQName, out _))
            {
                return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, scanner.ErrorMessage);
            }

            return new SvgParseResult(
                null, 0f, 0f, 0f, 0f, warnings,
                $"Expected root <svg> element, found <{rootLocalName.ToString()}>.");
        }

        var rootState = SvgPaintState.Default;
        if (!scanner.TryReadAttributesAndTagClose(rootQName, ref rootState, warnings, out var rootAttrs, out var isEmptyRoot))
        {
            return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, scanner.ErrorMessage);
        }

        var viewBox = ResolveRootViewBox(in rootAttrs);

        if (!isEmptyRoot)
        {
            while (true)
            {
                if (!scanner.TryMoveToNextElementOrEndTag(rootQName, out var tokenKind))
                {
                    return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, scanner.ErrorMessage);
                }

                if (tokenKind == ContentTokenKind.EndElement)
                {
                    if (!scanner.TryReadEndTag(rootQName))
                    {
                        return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, scanner.ErrorMessage);
                    }
                    break;
                }

                if (!ParseElement(ref scanner, in rootState, in viewBox, inDefs: false, depth: 1, layers, warnings))
                {
                    return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, scanner.ErrorMessage);
                }
            }
        }

        if (!scanner.TryConsumeEpilog())
        {
            return new SvgParseResult(null, 0f, 0f, 0f, 0f, warnings, scanner.ErrorMessage);
        }

        var spec = new NodeVectorPathSpec(layers.Count == 0 ? Array.Empty<VectorPathLayer>() : layers.ToArray());
        return new SvgParseResult(
            spec,
            viewBox.X,
            viewBox.Y,
            viewBox.Width,
            viewBox.Height,
            warnings.Count == 0 ? Array.Empty<string>() : warnings,
            ErrorMessage: null);
    }

    /// <summary>
    /// Attempts to parse an SVG XML document into a <see cref="NodeVectorPathSpec"/>, returning <see langword="false"/> on error.
    /// </summary>
    public static bool TryParse(string svgXml, out NodeVectorPathSpec? spec)
    {
        var result = Parse(svgXml);
        if (result.Succeeded)
        {
            spec = result.Spec;
            return true;
        }

        spec = null;
        return false;
    }

    private static bool ParseElement(
        ref SvgXmlScanner scanner,
        in SvgPaintState parentState,
        in ViewBoxInfo viewBox,
        bool inDefs,
        int depth,
        List<VectorPathLayer> layers,
        List<string> warnings)
    {
        if (depth > MaxNestingDepth)
        {
            return scanner.FailDepthLimit();
        }

        if (!scanner.TryReadStartTagName(out var qName, out var localName))
        {
            return false;
        }

        // Metadata elements are non-visual and silently skipped.
        if (IsSilentMetadataTag(localName))
        {
            if (!scanner.TrySkipAttributesAndTagClose(qName, out var isEmptyMeta))
            {
                return false;
            }

            return isEmptyMeta || SkipElementRemainder(ref scanner, qName, depth);
        }

        // Unsupported browser-only elements emit a clear warning and skip their subtree cleanly.
        if (IsUnsupportedWarningTag(localName))
        {
            if (!scanner.TrySkipAttributesAndTagClose(qName, out var isEmptyUnsupported))
            {
                return false;
            }

            warnings.Add($"Unsupported SVG element <{localName.ToString()}> was ignored.");
            return isEmptyUnsupported || SkipElementRemainder(ref scanner, qName, depth);
        }

        // Non-rendered definition containers (<defs>, <symbol>, <clipPath>, <mask>, gradients) are walked
        // in defs-mode so shapes inside them are not painted while unsupported tags inside them still warn.
        if (IsDefinitionContainerTag(localName))
        {
            if (!scanner.TrySkipAttributesAndTagClose(qName, out var isEmptyDefs))
            {
                return false;
            }

            if (!isEmptyDefs)
            {
                while (true)
                {
                    if (!scanner.TryMoveToNextElementOrEndTag(qName, out var tokenKind))
                    {
                        return false;
                    }

                    if (tokenKind == ContentTokenKind.EndElement)
                    {
                        return scanner.TryReadEndTag(qName);
                    }

                    if (!ParseElement(ref scanner, in parentState, in viewBox, inDefs: true, depth + 1, layers, warnings))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        var state = parentState;
        if (!scanner.TryReadAttributesAndTagClose(qName, ref state, warnings, out var attrs, out var isEmpty))
        {
            return false;
        }

        if (localName.Equals("g", StringComparison.OrdinalIgnoreCase)
            || localName.Equals("a", StringComparison.OrdinalIgnoreCase))
        {
            if (!isEmpty)
            {
                while (true)
                {
                    if (!scanner.TryMoveToNextElementOrEndTag(qName, out var tokenKind))
                    {
                        return false;
                    }

                    if (tokenKind == ContentTokenKind.EndElement)
                    {
                        return scanner.TryReadEndTag(qName);
                    }

                    if (!ParseElement(ref scanner, in state, in viewBox, inDefs, depth + 1, layers, warnings))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        if (localName.Equals("svg", StringComparison.OrdinalIgnoreCase))
        {
            var offsetX = TryParseSvgLength(attrs.X, out var sx) ? sx : 0f;
            var offsetY = TryParseSvgLength(attrs.Y, out var sy) ? sy : 0f;
            if (offsetX != 0f || offsetY != 0f)
            {
                state.Transform = Matrix3x2.CreateTranslation(offsetX, offsetY) * state.Transform;
            }

            if (!isEmpty)
            {
                while (true)
                {
                    if (!scanner.TryMoveToNextElementOrEndTag(qName, out var tokenKind))
                    {
                        return false;
                    }

                    if (tokenKind == ContentTokenKind.EndElement)
                    {
                        return scanner.TryReadEndTag(qName);
                    }

                    if (!ParseElement(ref scanner, in state, in viewBox, inDefs, depth + 1, layers, warnings))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        if (!inDefs && !state.Hidden && state.Opacity > 0f)
        {
            var path = BuildPrimitivePath(localName, in attrs);
            if (path is not null && path.VerbCount > 0)
            {
                EmitShapeLayer(path, in state, in viewBox, layers);
            }
        }

        return isEmpty || SkipElementRemainder(ref scanner, qName, depth);
    }

    private static bool SkipElementRemainder(ref SvgXmlScanner scanner, ReadOnlySpan<char> parentQName, int depth)
    {
        while (true)
        {
            if (!scanner.TryMoveToNextElementOrEndTag(parentQName, out var tokenKind))
            {
                return false;
            }

            if (tokenKind == ContentTokenKind.EndElement)
            {
                return scanner.TryReadEndTag(parentQName);
            }

            if (depth + 1 > MaxNestingDepth)
            {
                return scanner.FailDepthLimit();
            }

            if (!scanner.TryReadStartTagName(out var childQName, out _))
            {
                return false;
            }

            if (!scanner.TrySkipAttributesAndTagClose(childQName, out var isChildEmpty))
            {
                return false;
            }

            if (!isChildEmpty && !SkipElementRemainder(ref scanner, childQName, depth + 1))
            {
                return false;
            }
        }
    }

    private static bool IsSilentMetadataTag(ReadOnlySpan<char> name)
        => name.Equals("title", StringComparison.OrdinalIgnoreCase)
            || name.Equals("desc", StringComparison.OrdinalIgnoreCase)
            || name.Equals("metadata", StringComparison.OrdinalIgnoreCase);

    private static bool IsDefinitionContainerTag(ReadOnlySpan<char> name)
        => name.Equals("defs", StringComparison.OrdinalIgnoreCase)
            || name.Equals("symbol", StringComparison.OrdinalIgnoreCase)
            || name.Equals("clipPath", StringComparison.OrdinalIgnoreCase)
            || name.Equals("mask", StringComparison.OrdinalIgnoreCase)
            || name.Equals("linearGradient", StringComparison.OrdinalIgnoreCase)
            || name.Equals("radialGradient", StringComparison.OrdinalIgnoreCase)
            || name.Equals("pattern", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnsupportedWarningTag(ReadOnlySpan<char> name)
        => name.Equals("filter", StringComparison.OrdinalIgnoreCase)
            || name.Equals("foreignObject", StringComparison.OrdinalIgnoreCase)
            || name.Equals("script", StringComparison.OrdinalIgnoreCase)
            || name.Equals("image", StringComparison.OrdinalIgnoreCase)
            || name.Equals("animate", StringComparison.OrdinalIgnoreCase)
            || name.Equals("animateTransform", StringComparison.OrdinalIgnoreCase)
            || name.Equals("animateMotion", StringComparison.OrdinalIgnoreCase)
            || name.Equals("set", StringComparison.OrdinalIgnoreCase)
            || name.Equals("use", StringComparison.OrdinalIgnoreCase)
            || name.Equals("text", StringComparison.OrdinalIgnoreCase)
            || name.Equals("tspan", StringComparison.OrdinalIgnoreCase)
            || name.Equals("textPath", StringComparison.OrdinalIgnoreCase)
            || name.Equals("style", StringComparison.OrdinalIgnoreCase);

    private static void ApplyElementAttribute(
        ReadOnlySpan<char> name,
        ReadOnlySpan<char> value,
        string? materialized,
        ref ShapeAttributes attrs,
        ref SvgPaintState state,
        ref float localOpacity,
        ref bool hasLocalOpacity,
        List<string> warnings)
    {
        if (name.Equals("d", StringComparison.OrdinalIgnoreCase)) attrs.D = materialized ?? value.ToString();
        else if (name.Equals("x", StringComparison.OrdinalIgnoreCase)) attrs.X = materialized ?? value.ToString();
        else if (name.Equals("y", StringComparison.OrdinalIgnoreCase)) attrs.Y = materialized ?? value.ToString();
        else if (name.Equals("width", StringComparison.OrdinalIgnoreCase)) attrs.Width = materialized ?? value.ToString();
        else if (name.Equals("height", StringComparison.OrdinalIgnoreCase)) attrs.Height = materialized ?? value.ToString();
        else if (name.Equals("rx", StringComparison.OrdinalIgnoreCase)) attrs.Rx = materialized ?? value.ToString();
        else if (name.Equals("ry", StringComparison.OrdinalIgnoreCase)) attrs.Ry = materialized ?? value.ToString();
        else if (name.Equals("cx", StringComparison.OrdinalIgnoreCase)) attrs.Cx = materialized ?? value.ToString();
        else if (name.Equals("cy", StringComparison.OrdinalIgnoreCase)) attrs.Cy = materialized ?? value.ToString();
        else if (name.Equals("r", StringComparison.OrdinalIgnoreCase)) attrs.R = materialized ?? value.ToString();
        else if (name.Equals("x1", StringComparison.OrdinalIgnoreCase)) attrs.X1 = materialized ?? value.ToString();
        else if (name.Equals("y1", StringComparison.OrdinalIgnoreCase)) attrs.Y1 = materialized ?? value.ToString();
        else if (name.Equals("x2", StringComparison.OrdinalIgnoreCase)) attrs.X2 = materialized ?? value.ToString();
        else if (name.Equals("y2", StringComparison.OrdinalIgnoreCase)) attrs.Y2 = materialized ?? value.ToString();
        else if (name.Equals("points", StringComparison.OrdinalIgnoreCase)) attrs.Points = materialized ?? value.ToString();
        else if (name.Equals("style", StringComparison.OrdinalIgnoreCase)) attrs.Style = materialized ?? value.ToString();
        else if (name.Equals("transform", StringComparison.OrdinalIgnoreCase)) attrs.Transform = materialized ?? value.ToString();
        else if (name.Equals("viewBox", StringComparison.OrdinalIgnoreCase)) attrs.ViewBox = materialized ?? value.ToString();
        else
        {
            ApplyStyleProperty(name, value, ref state, ref localOpacity, ref hasLocalOpacity, warnings);
        }
    }

    /// <summary>
    /// Zero-dependency, strict, XXE-prohibiting streaming XML 1.0 scanner tailored for SVG documents.
    /// Avoids pulling <c>System.Private.Xml</c> into Native AOT builds while enforcing well-formedness.
    /// </summary>
    private ref struct SvgXmlScanner
    {
        private readonly ReadOnlySpan<char> _text;
        private int _pos;
        private StringBuilder? _decodeBuffer;

        public string? ErrorMessage { get; private set; }

        public SvgXmlScanner(ReadOnlySpan<char> text)
        {
            _text = text;
            _pos = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
            _decodeBuffer = null;
            ErrorMessage = null;
        }

        public bool FailDepthLimit()
            => Fail($"Malformed SVG XML: element nesting exceeds maximum depth of {MaxNestingDepth}.");

        public bool TryAdvanceToRootElement(out bool foundRoot)
        {
            foundRoot = false;
            while (_pos < _text.Length)
            {
                SkipXmlWhitespace();
                if (_pos >= _text.Length)
                {
                    return true;
                }

                if (_text[_pos] != '<')
                {
                    return Fail("Malformed SVG XML: unexpected text content before root element.");
                }

                if (_pos + 1 >= _text.Length)
                {
                    return Fail("Malformed SVG XML: unexpected end of document after '<'.");
                }

                var next = _text[_pos + 1];
                if (next == '?')
                {
                    if (!TrySkipProcessingInstruction())
                    {
                        return false;
                    }
                    continue;
                }

                if (next == '!')
                {
                    if (!TrySkipBangConstruct(allowCdata: false))
                    {
                        return false;
                    }
                    continue;
                }

                if (next == '/')
                {
                    return Fail("Malformed SVG XML: unexpected closing tag before root element.");
                }

                foundRoot = true;
                return true;
            }

            return true;
        }

        public bool TryConsumeEpilog()
        {
            while (_pos < _text.Length)
            {
                SkipXmlWhitespace();
                if (_pos >= _text.Length)
                {
                    return true;
                }

                if (_text[_pos] != '<')
                {
                    return Fail("Malformed SVG XML: unexpected content after root element.");
                }

                if (_pos + 1 >= _text.Length)
                {
                    return Fail("Malformed SVG XML: unexpected end of document after '<'.");
                }

                var next = _text[_pos + 1];
                if (next == '?')
                {
                    if (!TrySkipProcessingInstruction())
                    {
                        return false;
                    }
                    continue;
                }

                if (next == '!')
                {
                    if (!TrySkipBangConstruct(allowCdata: false))
                    {
                        return false;
                    }
                    continue;
                }

                if (next == '/')
                {
                    return Fail("Malformed SVG XML: unexpected closing tag after root element.");
                }

                return Fail("Malformed SVG XML: multiple root elements are not allowed.");
            }

            return true;
        }

        public bool TryMoveToNextElementOrEndTag(ReadOnlySpan<char> expectedParentQName, out ContentTokenKind tokenKind)
        {
            tokenKind = default;
            while (_pos < _text.Length)
            {
                if (_text[_pos] != '<')
                {
                    if (!TrySkipCharacterData())
                    {
                        return false;
                    }
                    continue;
                }

                if (_pos + 1 >= _text.Length)
                {
                    return Fail("Malformed SVG XML: unexpected end of document after '<'.");
                }

                var next = _text[_pos + 1];
                if (next == '?')
                {
                    if (!TrySkipProcessingInstruction())
                    {
                        return false;
                    }
                    continue;
                }

                if (next == '!')
                {
                    if (!TrySkipBangConstruct(allowCdata: true))
                    {
                        return false;
                    }
                    continue;
                }

                if (next == '/')
                {
                    tokenKind = ContentTokenKind.EndElement;
                    return true;
                }

                tokenKind = ContentTokenKind.StartElement;
                return true;
            }

            return Fail($"Malformed SVG XML: unclosed element '<{expectedParentQName.ToString()}>'.");
        }

        public bool TryReadStartTagName(out ReadOnlySpan<char> qName, out ReadOnlySpan<char> localName)
        {
            _pos++; // skip '<'
            if (!TryReadQName(out var qStart, out var qLen, out var localStart, out var localLen, out _))
            {
                qName = default;
                localName = default;
                return Fail("Malformed SVG XML: invalid start tag name.");
            }

            qName = _text.Slice(qStart, qLen);
            localName = _text.Slice(localStart, localLen);
            return true;
        }

        public bool TrySkipAttributesAndTagClose(ReadOnlySpan<char> tagQName, out bool isEmpty)
        {
            SvgPaintState ignoredState = default;
            return TryReadAttributesCore(tagQName, collectSvgAttributes: false, ref ignoredState, warnings: null, out _, out isEmpty);
        }

        public bool TryReadAttributesAndTagClose(
            ReadOnlySpan<char> tagQName,
            ref SvgPaintState state,
            List<string> warnings,
            out ShapeAttributes attrs,
            out bool isEmpty)
            => TryReadAttributesCore(tagQName, collectSvgAttributes: true, ref state, warnings, out attrs, out isEmpty);

        public bool TryReadEndTag(ReadOnlySpan<char> expectedQName)
        {
            _pos += 2; // skip "</"
            if (!TryReadQName(out var qStart, out var qLen, out _, out _, out _))
            {
                return Fail("Malformed SVG XML: invalid closing tag name.");
            }

            var closeQName = _text.Slice(qStart, qLen);
            SkipXmlWhitespace();

            if (_pos >= _text.Length || _text[_pos] != '>')
            {
                return Fail($"Malformed SVG XML: expected '>' in closing tag '</{closeQName.ToString()}>'.");
            }

            _pos++; // skip '>'

            if (!closeQName.SequenceEqual(expectedQName))
            {
                return Fail($"Malformed SVG XML: mismatched closing tag '</{closeQName.ToString()}>', expected '</{expectedQName.ToString()}>'.");
            }

            return true;
        }

        private bool TryReadAttributesCore(
            ReadOnlySpan<char> tagQName,
            bool collectSvgAttributes,
            ref SvgPaintState state,
            List<string>? warnings,
            out ShapeAttributes attrs,
            out bool isEmpty)
        {
            attrs = default;
            isEmpty = false;

            var localOpacity = 1f;
            var hasLocalOpacity = false;

            Span<int> seenStarts = stackalloc int[StackAttrTrackCapacity];
            Span<int> seenLengths = stackalloc int[StackAttrTrackCapacity];
            var seenCount = 0;
            HashSet<string>? overflowSeen = null;

            while (true)
            {
                var hadWhitespace = SkipXmlWhitespace();
                if (_pos >= _text.Length)
                {
                    return Fail($"Malformed SVG XML: unclosed start tag '<{tagQName.ToString()}>'.");
                }

                var c = _text[_pos];
                if (c == '>')
                {
                    _pos++;
                    isEmpty = false;
                    break;
                }

                if (c == '/')
                {
                    _pos++;
                    if (_pos >= _text.Length || _text[_pos] != '>')
                    {
                        return Fail($"Malformed SVG XML: expected '>' after '/' in self-closing tag '<{tagQName.ToString()}>'.");
                    }
                    _pos++;
                    isEmpty = true;
                    break;
                }

                if (!hadWhitespace)
                {
                    return Fail($"Malformed SVG XML: expected whitespace before attribute in '<{tagQName.ToString()}>'.");
                }

                if (!TryReadQName(out var attrQStart, out var attrQLen, out var attrLocalStart, out var attrLocalLen, out var isXmlns))
                {
                    return Fail($"Malformed SVG XML: invalid attribute name in '<{tagQName.ToString()}>'.");
                }

                var attrQName = _text.Slice(attrQStart, attrQLen);
                if (overflowSeen is not null)
                {
                    if (!overflowSeen.Add(attrQName.ToString()))
                    {
                        return Fail($"Malformed SVG XML: duplicate attribute '{attrQName.ToString()}' on '<{tagQName.ToString()}>'.");
                    }
                }
                else
                {
                    for (var i = 0; i < seenCount; i++)
                    {
                        if (seenLengths[i] == attrQLen && _text.Slice(seenStarts[i], attrQLen).SequenceEqual(attrQName))
                        {
                            return Fail($"Malformed SVG XML: duplicate attribute '{attrQName.ToString()}' on '<{tagQName.ToString()}>'.");
                        }
                    }

                    if (seenCount < StackAttrTrackCapacity)
                    {
                        seenStarts[seenCount] = attrQStart;
                        seenLengths[seenCount] = attrQLen;
                        seenCount++;
                    }
                    else
                    {
                        overflowSeen = new HashSet<string>(StackAttrTrackCapacity * 2, StringComparer.Ordinal);
                        for (var i = 0; i < seenCount; i++)
                        {
                            overflowSeen.Add(_text.Slice(seenStarts[i], seenLengths[i]).ToString());
                        }
                        overflowSeen.Add(attrQName.ToString());
                    }
                }

                SkipXmlWhitespace();
                if (_pos >= _text.Length || _text[_pos] != '=')
                {
                    return Fail($"Malformed SVG XML: expected '=' after attribute '{attrQName.ToString()}' on '<{tagQName.ToString()}>'.");
                }
                _pos++; // skip '='

                SkipXmlWhitespace();
                if (_pos >= _text.Length || (_text[_pos] != '"' && _text[_pos] != '\''))
                {
                    return Fail($"Malformed SVG XML: expected quoted value for attribute '{attrQName.ToString()}' on '<{tagQName.ToString()}>'.");
                }

                var quote = _text[_pos++];
                var needValue = collectSvgAttributes && !isXmlns;
                if (!TryReadAttributeValue(quote, needValue, out var valueSpan, out var materialized))
                {
                    return false;
                }

                if (needValue)
                {
                    var attrLocalName = _text.Slice(attrLocalStart, attrLocalLen);
                    ApplyElementAttribute(
                        attrLocalName,
                        valueSpan,
                        materialized,
                        ref attrs,
                        ref state,
                        ref localOpacity,
                        ref hasLocalOpacity,
                        warnings!);
                }
            }

            if (collectSvgAttributes)
            {
                // Inline style="..." overrides XML presentation attributes on the same element.
                if (!string.IsNullOrWhiteSpace(attrs.Style))
                {
                    ApplyInlineStyle(attrs.Style.AsSpan(), ref state, ref localOpacity, ref hasLocalOpacity, ref attrs.Transform, warnings!);
                }

                if (hasLocalOpacity)
                {
                    state.Opacity = Math.Clamp(state.Opacity * localOpacity, 0f, 1f);
                }

                if (!string.IsNullOrWhiteSpace(attrs.Transform))
                {
                    var localTransform = ParseTransform(attrs.Transform.AsSpan(), warnings!);
                    if (!localTransform.IsIdentity)
                    {
                        state.Transform = localTransform * state.Transform;
                    }
                }
            }

            return true;
        }

        private bool TryReadAttributeValue(
            char quote,
            bool needValue,
            out ReadOnlySpan<char> valueSpan,
            out string? materialized)
        {
            valueSpan = default;
            materialized = null;

            var valStart = _pos;
            while (_pos < _text.Length)
            {
                var c = _text[_pos];
                if (c == quote)
                {
                    if (needValue)
                    {
                        valueSpan = _text.Slice(valStart, _pos - valStart);
                    }
                    _pos++; // skip closing quote
                    return true;
                }

                if (c == '<')
                {
                    return Fail("Malformed SVG XML: '<' is not allowed inside attribute values.");
                }

                if (c is '&' or '\r' or '\n' or '\t')
                {
                    break;
                }

                if (!TryConsumeValidXmlChar())
                {
                    return false;
                }
            }

            if (_pos >= _text.Length)
            {
                return Fail("Malformed SVG XML: unclosed attribute value.");
            }

            StringBuilder? sb = null;
            if (needValue)
            {
                sb = _decodeBuffer ??= new StringBuilder();
                sb.Clear();
                sb.Append(_text.Slice(valStart, _pos - valStart));
            }

            while (_pos < _text.Length)
            {
                var c = _text[_pos];
                if (c == quote)
                {
                    _pos++; // skip closing quote
                    if (sb is not null)
                    {
                        materialized = sb.ToString();
                        valueSpan = materialized.AsSpan();
                    }
                    return true;
                }

                if (c == '<')
                {
                    return Fail("Malformed SVG XML: '<' is not allowed inside attribute values.");
                }

                if (c == '&')
                {
                    if (!TryDecodeEntity(sb))
                    {
                        return false;
                    }
                    continue;
                }

                if (c == '\r')
                {
                    _pos++;
                    if (_pos < _text.Length && _text[_pos] == '\n')
                    {
                        _pos++;
                    }
                    sb?.Append(' ');
                    continue;
                }

                if (c is '\n' or '\t')
                {
                    _pos++;
                    sb?.Append(' ');
                    continue;
                }

                if (IsValidXmlBmpChar(c))
                {
                    _pos++;
                    sb?.Append(c);
                    continue;
                }

                if (char.IsHighSurrogate(c) && _pos + 1 < _text.Length && char.IsLowSurrogate(_text[_pos + 1]))
                {
                    if (sb is not null)
                    {
                        sb.Append(c);
                        sb.Append(_text[_pos + 1]);
                    }
                    _pos += 2;
                    continue;
                }

                return Fail("Malformed SVG XML: invalid XML character in attribute value.");
            }

            return Fail("Malformed SVG XML: unclosed attribute value.");
        }

        private bool TrySkipProcessingInstruction()
        {
            _pos += 2; // skip "<?"
            if (!TryConsumeNcNameStartChar())
            {
                return Fail("Malformed SVG XML: invalid processing instruction target.");
            }

            while (TryConsumeNcNameChar())
            {
            }

            if (_pos + 1 < _text.Length && _text[_pos] == '?' && _text[_pos + 1] == '>')
            {
                _pos += 2;
                return true;
            }

            if (!SkipXmlWhitespace())
            {
                return Fail("Malformed SVG XML: expected whitespace or '?>' after processing instruction target.");
            }

            while (_pos < _text.Length)
            {
                if (_text[_pos] == '?' && _pos + 1 < _text.Length && _text[_pos + 1] == '>')
                {
                    _pos += 2;
                    return true;
                }

                if (!TryConsumeValidXmlChar())
                {
                    return false;
                }
            }

            return Fail("Malformed SVG XML: unclosed processing instruction '<?...?>'.");
        }

        private bool TrySkipBangConstruct(bool allowCdata)
        {
            var rest = _text[_pos..];
            if (rest.StartsWith("<!--", StringComparison.Ordinal))
            {
                _pos += 4;
                while (_pos < _text.Length)
                {
                    if (_text[_pos] == '-' && _pos + 1 < _text.Length && _text[_pos + 1] == '-')
                    {
                        if (_pos + 2 < _text.Length && _text[_pos + 2] == '>')
                        {
                            _pos += 3;
                            return true;
                        }

                        return Fail("Malformed SVG XML: '--' is not permitted within XML comments.");
                    }

                    if (!TryConsumeValidXmlChar())
                    {
                        return false;
                    }
                }

                return Fail("Malformed SVG XML: unclosed XML comment.");
            }

            if (rest.StartsWith("<![CDATA[", StringComparison.Ordinal))
            {
                if (!allowCdata)
                {
                    return Fail("Malformed SVG XML: CDATA section is not allowed outside the root element.");
                }

                _pos += 9;
                while (_pos < _text.Length)
                {
                    if (_text[_pos] == ']' && _pos + 2 < _text.Length && _text[_pos + 1] == ']' && _text[_pos + 2] == '>')
                    {
                        _pos += 3;
                        return true;
                    }

                    if (!TryConsumeValidXmlChar())
                    {
                        return false;
                    }
                }

                return Fail("Malformed SVG XML: unclosed CDATA section.");
            }

            if (rest.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase))
            {
                return Fail("Prohibited SVG XML: DTD/XXE (DOCTYPE) declarations are prohibited.");
            }

            if (rest.StartsWith("<!ENTITY", StringComparison.OrdinalIgnoreCase))
            {
                return Fail("Prohibited SVG XML: DTD/XXE (ENTITY) declarations are prohibited.");
            }

            if (rest.StartsWith("<!ELEMENT", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("<!ATTLIST", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("<!NOTATION", StringComparison.OrdinalIgnoreCase))
            {
                return Fail("Prohibited SVG XML: DTD/XXE markup declarations are prohibited.");
            }

            return Fail("Malformed SVG XML: unexpected markup declaration '<!'.");
        }

        private bool TrySkipCharacterData()
        {
            while (_pos < _text.Length)
            {
                var c = _text[_pos];
                if (c == '<')
                {
                    return true;
                }

                if (c == '&')
                {
                    if (!TryDecodeEntity(output: null))
                    {
                        return false;
                    }
                    continue;
                }

                if (c == ']' && _pos + 2 < _text.Length && _text[_pos + 1] == ']' && _text[_pos + 2] == '>')
                {
                    return Fail("Malformed SVG XML: ']]>' is not permitted in character data.");
                }

                if (!TryConsumeValidXmlChar())
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryDecodeEntity(StringBuilder? output)
        {
            _pos++; // skip '&'
            var start = _pos;

            while (_pos < _text.Length)
            {
                var c = _text[_pos];
                if (c == ';')
                {
                    break;
                }

                if (c is '<' or '&' or '"' or '\'' || IsXmlWhitespace(c))
                {
                    return Fail("Malformed SVG XML: unterminated entity or character reference.");
                }

                _pos++;
            }

            if (_pos >= _text.Length || _text[_pos] != ';')
            {
                return Fail("Malformed SVG XML: unterminated entity or character reference.");
            }

            var entity = _text.Slice(start, _pos - start);
            _pos++; // skip ';'

            if (entity.IsEmpty)
            {
                return Fail("Malformed SVG XML: empty entity reference '&;'.");
            }

            if (entity[0] == '#')
            {
                if (entity.Length < 2)
                {
                    return Fail("Malformed SVG XML: invalid numeric character reference.");
                }

                var codePoint = 0;
                if (entity[1] == 'x')
                {
                    if (entity.Length < 3)
                    {
                        return Fail("Malformed SVG XML: invalid hexadecimal character reference.");
                    }

                    for (var i = 2; i < entity.Length; i++)
                    {
                        var digit = HexValue(entity[i]);
                        if (digit < 0)
                        {
                            return Fail("Malformed SVG XML: invalid hexadecimal character reference.");
                        }

                        codePoint = (codePoint << 4) | digit;
                        if (codePoint > 0x10FFFF)
                        {
                            return Fail("Malformed SVG XML: numeric character reference exceeds Unicode range.");
                        }
                    }
                }
                else
                {
                    for (var i = 1; i < entity.Length; i++)
                    {
                        var ch = entity[i];
                        if (ch < '0' || ch > '9')
                        {
                            return Fail("Malformed SVG XML: invalid decimal character reference.");
                        }

                        codePoint = (codePoint * 10) + (ch - '0');
                        if (codePoint > 0x10FFFF)
                        {
                            return Fail("Malformed SVG XML: numeric character reference exceeds Unicode range.");
                        }
                    }
                }

                if (!IsValidXmlCodePoint(codePoint))
                {
                    return Fail("Malformed SVG XML: numeric character reference is not a valid XML 1.0 character.");
                }

                if (output is not null)
                {
                    if (codePoint <= 0xFFFF)
                    {
                        output.Append((char)codePoint);
                    }
                    else
                    {
                        var rune = new Rune(codePoint);
                        Span<char> utf16 = stackalloc char[2];
                        var written = rune.EncodeToUtf16(utf16);
                        output.Append(utf16[..written]);
                    }
                }

                return true;
            }

            char resolved;
            if (entity.Equals("lt", StringComparison.Ordinal)) resolved = '<';
            else if (entity.Equals("gt", StringComparison.Ordinal)) resolved = '>';
            else if (entity.Equals("amp", StringComparison.Ordinal)) resolved = '&';
            else if (entity.Equals("quot", StringComparison.Ordinal)) resolved = '"';
            else if (entity.Equals("apos", StringComparison.Ordinal)) resolved = '\'';
            else
            {
                return Fail($"Malformed or prohibited SVG XML: unknown or prohibited entity '&{entity.ToString()};'.");
            }

            output?.Append(resolved);
            return true;
        }

        private bool TryReadQName(out int qStart, out int qLen, out int localStart, out int localLen, out bool isXmlns)
        {
            qStart = _pos;
            qLen = 0;
            localStart = _pos;
            localLen = 0;
            isXmlns = false;

            if (!TryConsumeNcNameStartChar())
            {
                return false;
            }

            while (TryConsumeNcNameChar())
            {
            }

            if (_pos < _text.Length && _text[_pos] == ':')
            {
                var prefix = _text.Slice(qStart, _pos - qStart);
                isXmlns = prefix.Equals("xmlns", StringComparison.Ordinal);
                _pos++; // skip ':'
                localStart = _pos;
                if (!TryConsumeNcNameStartChar())
                {
                    return false;
                }

                while (TryConsumeNcNameChar())
                {
                }

                if (_pos < _text.Length && _text[_pos] == ':')
                {
                    return false;
                }

                qLen = _pos - qStart;
                localLen = _pos - localStart;
                return true;
            }

            qLen = _pos - qStart;
            localLen = qLen;
            isXmlns = _text.Slice(qStart, qLen).Equals("xmlns", StringComparison.Ordinal);
            return true;
        }

        private bool SkipXmlWhitespace()
        {
            var start = _pos;
            while (_pos < _text.Length && IsXmlWhitespace(_text[_pos]))
            {
                _pos++;
            }
            return _pos > start;
        }

        private bool TryConsumeValidXmlChar()
        {
            var c = _text[_pos];
            if (IsValidXmlBmpChar(c))
            {
                _pos++;
                return true;
            }

            if (char.IsHighSurrogate(c) && _pos + 1 < _text.Length && char.IsLowSurrogate(_text[_pos + 1]))
            {
                _pos += 2;
                return true;
            }

            return Fail("Malformed SVG XML: invalid XML character encountered.");
        }

        private bool TryConsumeNcNameStartChar()
        {
            if (_pos >= _text.Length)
            {
                return false;
            }

            var c = _text[_pos];
            if (IsNcNameStartChar(c))
            {
                _pos++;
                return true;
            }

            if (char.IsHighSurrogate(c) && _pos + 1 < _text.Length && char.IsLowSurrogate(_text[_pos + 1]))
            {
                var cp = char.ConvertToUtf32(c, _text[_pos + 1]);
                if (cp >= 0x10000 && cp <= 0xEFFFF)
                {
                    _pos += 2;
                    return true;
                }
            }

            return false;
        }

        private bool TryConsumeNcNameChar()
        {
            if (_pos >= _text.Length)
            {
                return false;
            }

            var c = _text[_pos];
            if (IsNcNameChar(c))
            {
                _pos++;
                return true;
            }

            if (char.IsHighSurrogate(c) && _pos + 1 < _text.Length && char.IsLowSurrogate(_text[_pos + 1]))
            {
                var cp = char.ConvertToUtf32(c, _text[_pos + 1]);
                if (cp >= 0x10000 && cp <= 0xEFFFF)
                {
                    _pos += 2;
                    return true;
                }
            }

            return false;
        }

        private bool Fail(string message)
        {
            ErrorMessage ??= message;
            return false;
        }

        private static bool IsXmlWhitespace(char c)
            => c is ' ' or '\t' or '\r' or '\n';

        private static bool IsValidXmlBmpChar(char c)
            => (c >= 0x20 && c <= 0xD7FF)
                || c is '\t' or '\n' or '\r'
                || (c >= 0xE000 && c <= 0xFFFD);

        private static bool IsValidXmlCodePoint(int codePoint)
            => codePoint is 0x9 or 0xA or 0xD
                || (codePoint >= 0x20 && codePoint <= 0xD7FF)
                || (codePoint >= 0xE000 && codePoint <= 0xFFFD)
                || (codePoint >= 0x10000 && codePoint <= 0x10FFFF);

        private static bool IsNcNameStartChar(char c)
            => (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || c == '_'
                || (c >= 0xC0 && c <= 0xD6)
                || (c >= 0xD8 && c <= 0xF6)
                || (c >= 0xF8 && c <= 0x2FF)
                || (c >= 0x370 && c <= 0x37D)
                || (c >= 0x37F && c <= 0x1FFF)
                || (c >= 0x200C && c <= 0x200D)
                || (c >= 0x2070 && c <= 0x218F)
                || (c >= 0x2C00 && c <= 0x2FEF)
                || (c >= 0x3001 && c <= 0xD7FF)
                || (c >= 0xF900 && c <= 0xFDCF)
                || (c >= 0xFDF0 && c <= 0xFFFD);

        private static bool IsNcNameChar(char c)
            => IsNcNameStartChar(c)
                || (c >= '0' && c <= '9')
                || c == '-'
                || c == '.'
                || c == 0xB7
                || (c >= 0x0300 && c <= 0x036F)
                || (c >= 0x203F && c <= 0x2040);

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }
    }

    private static ViewBoxInfo ResolveRootViewBox(in ShapeAttributes attrs)
    {
        if (!string.IsNullOrWhiteSpace(attrs.ViewBox))
        {
            var span = attrs.ViewBox.AsSpan();
            var pos = 0;
            if (TryReadSvgNumber(span, ref pos, out var minX)
                && TryReadSvgNumber(span, ref pos, out var minY)
                && TryReadSvgNumber(span, ref pos, out var vbW)
                && TryReadSvgNumber(span, ref pos, out var vbH)
                && vbW > 0f
                && vbH > 0f)
            {
                return new ViewBoxInfo(minX, minY, vbW, vbH);
            }
        }

        var hasW = TryParseSvgLength(attrs.Width, out var w) && w > 0f;
        var hasH = TryParseSvgLength(attrs.Height, out var h) && h > 0f;
        if (hasW && hasH) return new ViewBoxInfo(0f, 0f, w, h);
        if (hasW) return new ViewBoxInfo(0f, 0f, w, DefaultViewBoxSize);
        if (hasH) return new ViewBoxInfo(0f, 0f, DefaultViewBoxSize, h);

        return new ViewBoxInfo(0f, 0f, DefaultViewBoxSize, DefaultViewBoxSize);
    }

    private static void ApplyInlineStyle(
        ReadOnlySpan<char> styleSpan,
        ref SvgPaintState state,
        ref float localOpacity,
        ref bool hasLocalOpacity,
        ref string? transformAttr,
        List<string> warnings)
    {
        var start = 0;
        while (start < styleSpan.Length)
        {
            var semi = styleSpan[start..].IndexOf(';');
            ReadOnlySpan<char> decl;
            if (semi < 0)
            {
                decl = styleSpan[start..];
                start = styleSpan.Length;
            }
            else
            {
                decl = styleSpan.Slice(start, semi);
                start += semi + 1;
            }

            var colon = decl.IndexOf(':');
            if (colon <= 0) continue;

            var prop = decl[..colon].Trim();
            var val = decl[(colon + 1)..].Trim();
            if (prop.IsEmpty || val.IsEmpty) continue;

            // Strip trailing !important if present.
            if (val.EndsWith("!important", StringComparison.OrdinalIgnoreCase))
            {
                val = val[..^10].Trim();
            }

            if (prop.Equals("transform", StringComparison.OrdinalIgnoreCase))
            {
                transformAttr = val.ToString();
            }
            else
            {
                ApplyStyleProperty(prop, val, ref state, ref localOpacity, ref hasLocalOpacity, warnings);
            }
        }
    }

    private static void ApplyStyleProperty(
        ReadOnlySpan<char> name,
        ReadOnlySpan<char> rawValue,
        ref SvgPaintState state,
        ref float localOpacity,
        ref bool hasLocalOpacity,
        List<string> warnings)
    {
        var value = rawValue.Trim();
        if (value.IsEmpty || value.Equals("inherit", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (name.Equals("fill", StringComparison.OrdinalIgnoreCase))
        {
            ApplyPaint(value, isStroke: false, ref state.FillKind, ref state.FillRgba, warnings);
        }
        else if (name.Equals("stroke", StringComparison.OrdinalIgnoreCase))
        {
            ApplyPaint(value, isStroke: true, ref state.StrokeKind, ref state.StrokeRgba, warnings);
        }
        else if (name.Equals("stroke-width", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseSvgLength(value, out var sw) && sw >= 0f)
            {
                state.StrokeWidth = sw;
            }
        }
        else if (name.Equals("fill-rule", StringComparison.OrdinalIgnoreCase))
        {
            if (value.Equals("evenodd", StringComparison.OrdinalIgnoreCase))
            {
                state.FillRule = VectorFillRule.EvenOdd;
            }
            else if (value.Equals("nonzero", StringComparison.OrdinalIgnoreCase))
            {
                state.FillRule = VectorFillRule.NonZero;
            }
        }
        else if (name.Equals("stroke-linecap", StringComparison.OrdinalIgnoreCase))
        {
            if (value.Equals("round", StringComparison.OrdinalIgnoreCase))
            {
                state.StrokeCap = VectorStrokeCap.Round;
            }
            else if (value.Equals("square", StringComparison.OrdinalIgnoreCase))
            {
                state.StrokeCap = VectorStrokeCap.Square;
            }
            else if (value.Equals("butt", StringComparison.OrdinalIgnoreCase))
            {
                state.StrokeCap = VectorStrokeCap.Butt;
            }
        }
        else if (name.Equals("stroke-linejoin", StringComparison.OrdinalIgnoreCase))
        {
            if (value.Equals("round", StringComparison.OrdinalIgnoreCase))
            {
                state.StrokeJoin = VectorStrokeJoin.Round;
            }
            else if (value.Equals("bevel", StringComparison.OrdinalIgnoreCase))
            {
                state.StrokeJoin = VectorStrokeJoin.Bevel;
            }
            else if (value.Equals("miter", StringComparison.OrdinalIgnoreCase))
            {
                state.StrokeJoin = VectorStrokeJoin.Miter;
            }
        }
        else if (name.Equals("opacity", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseOpacity(value, out var op))
            {
                localOpacity = op;
                hasLocalOpacity = true;
            }
        }
        else if (name.Equals("fill-opacity", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseOpacity(value, out var op))
            {
                state.FillOpacity = Math.Clamp(op, 0f, 1f);
            }
        }
        else if (name.Equals("stroke-opacity", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseOpacity(value, out var op))
            {
                state.StrokeOpacity = Math.Clamp(op, 0f, 1f);
            }
        }
        else if (name.Equals("display", StringComparison.OrdinalIgnoreCase))
        {
            if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                state.Hidden = true;
            }
        }
        else if (name.Equals("visibility", StringComparison.OrdinalIgnoreCase))
        {
            if (value.Equals("hidden", StringComparison.OrdinalIgnoreCase)
                || value.Equals("collapse", StringComparison.OrdinalIgnoreCase))
            {
                state.Hidden = true;
            }
            else if (value.Equals("visible", StringComparison.OrdinalIgnoreCase))
            {
                state.Hidden = false;
            }
        }
    }

    private static void ApplyPaint(
        ReadOnlySpan<char> value,
        bool isStroke,
        ref PaintKind kind,
        ref uint rgba,
        List<string> warnings)
    {
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase)
            || value.Equals("transparent", StringComparison.OrdinalIgnoreCase))
        {
            kind = PaintKind.None;
            rgba = 0u;
            return;
        }

        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
        {
            kind = PaintKind.CurrentColor;
            rgba = 0u;
            return;
        }

        if (value.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Unsupported SVG paint server '{value.ToString()}' on {(isStroke ? "stroke" : "fill")} was ignored.");
            kind = PaintKind.None;
            rgba = 0u;
            return;
        }

        if (ColorRgba.TryParse(value, out var parsed))
        {
            kind = PaintKind.Solid;
            rgba = parsed.Packed;
        }
        else
        {
            warnings.Add($"Unrecognized SVG color '{value.ToString()}' on {(isStroke ? "stroke" : "fill")}.");
        }
    }

    private static VectorPath? BuildPrimitivePath(ReadOnlySpan<char> localName, in ShapeAttributes attrs)
    {
        if (localName.Equals("path", StringComparison.OrdinalIgnoreCase))
        {
            return VectorPath.ParseSvg(attrs.D);
        }

        if (localName.Equals("rect", StringComparison.OrdinalIgnoreCase))
        {
            return BuildRectPath(in attrs);
        }

        if (localName.Equals("circle", StringComparison.OrdinalIgnoreCase))
        {
            return BuildCirclePath(in attrs);
        }

        if (localName.Equals("ellipse", StringComparison.OrdinalIgnoreCase))
        {
            return BuildEllipsePath(in attrs);
        }

        if (localName.Equals("line", StringComparison.OrdinalIgnoreCase))
        {
            return BuildLinePath(in attrs);
        }

        if (localName.Equals("polyline", StringComparison.OrdinalIgnoreCase))
        {
            return BuildPolyPath(attrs.Points, close: false);
        }

        if (localName.Equals("polygon", StringComparison.OrdinalIgnoreCase))
        {
            return BuildPolyPath(attrs.Points, close: true);
        }

        return null;
    }

    private static VectorPath? BuildRectPath(in ShapeAttributes attrs)
    {
        if (!TryParseSvgLength(attrs.Width, out var w) || w <= 0f
            || !TryParseSvgLength(attrs.Height, out var h) || h <= 0f)
        {
            return null;
        }

        var x = TryParseSvgLength(attrs.X, out var parsedX) ? parsedX : 0f;
        var y = TryParseSvgLength(attrs.Y, out var parsedY) ? parsedY : 0f;

        var hasRx = TryParseSvgLength(attrs.Rx, out var rx) && rx >= 0f;
        var hasRy = TryParseSvgLength(attrs.Ry, out var ry) && ry >= 0f;
        if (!hasRx && hasRy) rx = ry;
        else if (hasRx && !hasRy) ry = rx;
        else if (!hasRx && !hasRy) { rx = 0f; ry = 0f; }

        rx = Math.Clamp(rx, 0f, w * 0.5f);
        ry = Math.Clamp(ry, 0f, h * 0.5f);

        if (rx <= 0f || ry <= 0f)
        {
            return VectorPath.CreateBuilder(6)
                .MoveTo(x, y)
                .LineTo(x + w, y)
                .LineTo(x + w, y + h)
                .LineTo(x, y + h)
                .Close()
                .Build();
        }

        var kx = rx * BezierKappa;
        var ky = ry * BezierKappa;

        return VectorPath.CreateBuilder(12)
            .MoveTo(x + rx, y)
            .LineTo(x + w - rx, y)
            .CubicTo(x + w - rx + kx, y, x + w, y + ry - ky, x + w, y + ry)
            .LineTo(x + w, y + h - ry)
            .CubicTo(x + w, y + h - ry + ky, x + w - rx + kx, y + h, x + w - rx, y + h)
            .LineTo(x + rx, y + h)
            .CubicTo(x + rx - kx, y + h, x, y + h - ry + ky, x, y + h - ry)
            .LineTo(x, y + ry)
            .CubicTo(x, y + ry - ky, x + rx - kx, y, x + rx, y)
            .Close()
            .Build();
    }

    private static VectorPath? BuildCirclePath(in ShapeAttributes attrs)
    {
        if (!TryParseSvgLength(attrs.R, out var r) || r <= 0f)
        {
            return null;
        }

        var cx = TryParseSvgLength(attrs.Cx, out var parsedCx) ? parsedCx : 0f;
        var cy = TryParseSvgLength(attrs.Cy, out var parsedCy) ? parsedCy : 0f;
        return BuildEllipseGeometry(cx, cy, r, r);
    }

    private static VectorPath? BuildEllipsePath(in ShapeAttributes attrs)
    {
        if (!TryParseSvgLength(attrs.Rx, out var rx) || rx <= 0f
            || !TryParseSvgLength(attrs.Ry, out var ry) || ry <= 0f)
        {
            return null;
        }

        var cx = TryParseSvgLength(attrs.Cx, out var parsedCx) ? parsedCx : 0f;
        var cy = TryParseSvgLength(attrs.Cy, out var parsedCy) ? parsedCy : 0f;
        return BuildEllipseGeometry(cx, cy, rx, ry);
    }

    private static VectorPath BuildEllipseGeometry(float cx, float cy, float rx, float ry)
    {
        var kx = rx * BezierKappa;
        var ky = ry * BezierKappa;

        return VectorPath.CreateBuilder(6)
            .MoveTo(cx + rx, cy)
            .CubicTo(cx + rx, cy + ky, cx + kx, cy + ry, cx, cy + ry)
            .CubicTo(cx - kx, cy + ry, cx - rx, cy + ky, cx - rx, cy)
            .CubicTo(cx - rx, cy - ky, cx - kx, cy - ry, cx, cy - ry)
            .CubicTo(cx + kx, cy - ry, cx + rx, cy - ky, cx + rx, cy)
            .Close()
            .Build();
    }

    private static VectorPath BuildLinePath(in ShapeAttributes attrs)
    {
        var x1 = TryParseSvgLength(attrs.X1, out var v1) ? v1 : 0f;
        var y1 = TryParseSvgLength(attrs.Y1, out var v2) ? v2 : 0f;
        var x2 = TryParseSvgLength(attrs.X2, out var v3) ? v3 : 0f;
        var y2 = TryParseSvgLength(attrs.Y2, out var v4) ? v4 : 0f;

        return VectorPath.CreateBuilder(4)
            .MoveTo(x1, y1)
            .LineTo(x2, y2)
            .Build();
    }

    private static VectorPath? BuildPolyPath(string? pointsAttr, bool close)
    {
        if (string.IsNullOrWhiteSpace(pointsAttr))
        {
            return null;
        }

        var span = pointsAttr.AsSpan();
        var pos = 0;
        if (!TryReadSvgNumber(span, ref pos, out var x0) || !TryReadSvgNumber(span, ref pos, out var y0))
        {
            return null;
        }

        var builder = VectorPath.CreateBuilder(16);
        builder.MoveTo(x0, y0);
        var pointCount = 1;

        while (TryReadSvgNumber(span, ref pos, out var x) && TryReadSvgNumber(span, ref pos, out var y))
        {
            builder.LineTo(x, y);
            pointCount++;
        }

        if (pointCount < 2)
        {
            return null;
        }

        if (close)
        {
            builder.Close();
        }

        return builder.Build();
    }

    private static void EmitShapeLayer(
        VectorPath path,
        in SvgPaintState state,
        in ViewBoxInfo viewBox,
        List<VectorPathLayer> layers)
    {
        var transformedPath = ApplyTransform(path, in state.Transform);

        var hasStroke = state.StrokeKind is PaintKind.CurrentColor or PaintKind.Solid;
        var strokeWidth = 0f;
        var strokeRgba = 0u;
        var useCurrentColorStroke = false;

        if (hasStroke && state.StrokeWidth > 0f)
        {
            strokeWidth = state.StrokeWidth;
            if (!state.Transform.IsIdentity)
            {
                var det = MathF.Abs(state.Transform.GetDeterminant());
                if (det > 1e-8f)
                {
                    strokeWidth *= MathF.Sqrt(det);
                }
            }

            if (state.StrokeKind == PaintKind.CurrentColor)
            {
                useCurrentColorStroke = true;
            }
            else
            {
                strokeRgba = ApplyAlpha(state.StrokeRgba, state.StrokeOpacity);
            }
        }
        else
        {
            hasStroke = false;
        }

        var hasFill = false;
        var fillRgba = 0u;
        var useCurrentColorFill = false;

        switch (state.FillKind)
        {
            case PaintKind.CurrentColor:
                hasFill = true;
                useCurrentColorFill = true;
                break;
            case PaintKind.Solid:
                hasFill = true;
                fillRgba = ApplyAlpha(state.FillRgba, state.FillOpacity);
                break;
            case PaintKind.Unset:
                // SVG default: black fill (#000000) when neither fill nor stroke was specified.
                if (!hasStroke)
                {
                    hasFill = true;
                    fillRgba = ApplyAlpha(DefaultBlackRgba, state.FillOpacity);
                }
                break;
        }

        if (!hasFill && !hasStroke)
        {
            return;
        }

        var layerOpacity = Math.Clamp(state.Opacity, 0f, 1f);
        if (useCurrentColorFill && !hasStroke && state.FillOpacity < 1f)
        {
            layerOpacity = Math.Clamp(layerOpacity * state.FillOpacity, 0f, 1f);
        }
        else if (useCurrentColorStroke && !hasFill && state.StrokeOpacity < 1f)
        {
            layerOpacity = Math.Clamp(layerOpacity * state.StrokeOpacity, 0f, 1f);
        }

        layers.Add(new VectorPathLayer(
            Path: transformedPath,
            ViewBoxWidth: viewBox.Width,
            ViewBoxHeight: viewBox.Height,
            FillRgba: fillRgba,
            UseCurrentColorForFill: useCurrentColorFill,
            StrokeRgba: strokeRgba,
            UseCurrentColorForStroke: useCurrentColorStroke,
            StrokeWidth: hasStroke ? strokeWidth : 0f,
            FillRule: state.FillRule,
            StrokeCap: state.StrokeCap,
            StrokeJoin: state.StrokeJoin,
            Opacity: layerOpacity,
            ViewBoxX: viewBox.X,
            ViewBoxY: viewBox.Y));
    }

    private static VectorPath ApplyTransform(VectorPath path, in Matrix3x2 transform)
    {
        if (transform.IsIdentity || path.VerbCount == 0)
        {
            return path;
        }

        var verbs = path.Verbs.ToArray();
        var srcPoints = path.Points;
        var dstPoints = new float[srcPoints.Length];

        for (var i = 0; i + 1 < srcPoints.Length; i += 2)
        {
            var pt = Vector2.Transform(new Vector2(srcPoints[i], srcPoints[i + 1]), transform);
            dstPoints[i] = pt.X;
            dstPoints[i + 1] = pt.Y;
        }

        return VectorPath.FromRaw(verbs, dstPoints);
    }

    private static Matrix3x2 ParseTransform(ReadOnlySpan<char> input, List<string> warnings)
    {
        var result = Matrix3x2.Identity;
        var pos = 0;
        var len = input.Length;
        Span<float> nums = stackalloc float[6];

        while (pos < len)
        {
            SkipWsAndCommas(input, ref pos);
            if (pos >= len) break;

            var nameStart = pos;
            while (pos < len && char.IsLetter(input[pos]))
            {
                pos++;
            }

            if (pos == nameStart) break;
            var fnName = input.Slice(nameStart, pos - nameStart);

            SkipWs(input, ref pos);
            if (pos >= len || input[pos] != '(') break;
            pos++; // skip '('

            var argsStart = pos;
            var closeIdx = input[pos..].IndexOf(')');
            if (closeIdx < 0) break;

            var args = input.Slice(argsStart, closeIdx);
            pos = argsStart + closeIdx + 1;

            var count = ReadNumbers(args, nums);

            Matrix3x2 fnMatrix;
            if (fnName.Equals("translate", StringComparison.OrdinalIgnoreCase))
            {
                if (count < 1) continue;
                fnMatrix = Matrix3x2.CreateTranslation(nums[0], count >= 2 ? nums[1] : 0f);
            }
            else if (fnName.Equals("scale", StringComparison.OrdinalIgnoreCase))
            {
                if (count < 1) continue;
                fnMatrix = Matrix3x2.CreateScale(nums[0], count >= 2 ? nums[1] : nums[0]);
            }
            else if (fnName.Equals("rotate", StringComparison.OrdinalIgnoreCase))
            {
                if (count < 1) continue;
                var rad = nums[0] * (MathF.PI / 180f);
                fnMatrix = count >= 3
                    ? Matrix3x2.CreateRotation(rad, new Vector2(nums[1], nums[2]))
                    : Matrix3x2.CreateRotation(rad);
            }
            else if (fnName.Equals("matrix", StringComparison.OrdinalIgnoreCase))
            {
                if (count < 6) continue;
                fnMatrix = new Matrix3x2(nums[0], nums[1], nums[2], nums[3], nums[4], nums[5]);
            }
            else if (fnName.Equals("skewX", StringComparison.OrdinalIgnoreCase))
            {
                if (count < 1) continue;
                fnMatrix = new Matrix3x2(1f, 0f, MathF.Tan(nums[0] * (MathF.PI / 180f)), 1f, 0f, 0f);
            }
            else if (fnName.Equals("skewY", StringComparison.OrdinalIgnoreCase))
            {
                if (count < 1) continue;
                fnMatrix = new Matrix3x2(1f, MathF.Tan(nums[0] * (MathF.PI / 180f)), 0f, 1f, 0f, 0f);
            }
            else
            {
                warnings.Add($"Unsupported SVG transform function '{fnName.ToString()}' was ignored.");
                continue;
            }

            // SVG applies chained transforms right-to-left to points: translate(10,0) scale(2) => (p * S) * T = p * (S * T).
            result = fnMatrix * result;
        }

        return result;
    }

    private static int ReadNumbers(ReadOnlySpan<char> span, Span<float> destination)
    {
        var pos = 0;
        var count = 0;
        while (count < destination.Length && TryReadSvgNumber(span, ref pos, out var value))
        {
            destination[count++] = value;
        }
        return count;
    }

    private static bool TryParseSvgLength(string? raw, out float value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = 0f;
            return false;
        }

        return TryParseSvgLength(raw.AsSpan(), out value);
    }

    private static bool TryParseSvgLength(ReadOnlySpan<char> raw, out float value)
    {
        value = 0f;
        var span = raw.Trim();
        if (span.IsEmpty) return false;

        var scale = 1f;
        if (span.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].Trim();
        }
        else if (span.EndsWith("pt", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].Trim();
            scale = 96f / 72f;
        }
        else if (span.EndsWith("%", StringComparison.Ordinal))
        {
            return false;
        }

        if (float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && float.IsFinite(parsed))
        {
            value = parsed * scale;
            return true;
        }

        return false;
    }

    private static bool TryParseOpacity(ReadOnlySpan<char> raw, out float value)
    {
        value = 1f;
        var span = raw.Trim();
        if (span.IsEmpty) return false;

        if (span[^1] == '%')
        {
            if (float.TryParse(span[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) && float.IsFinite(pct))
            {
                value = Math.Clamp(pct * 0.01f, 0f, 1f);
                return true;
            }
            return false;
        }

        if (float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && float.IsFinite(parsed))
        {
            value = Math.Clamp(parsed, 0f, 1f);
            return true;
        }

        return false;
    }

    private static uint ApplyAlpha(uint rgba, float factor)
    {
        if (factor >= 0.9999f) return rgba;
        if (factor <= 0f) return rgba & 0x00FFFFFFu;
        var a = (rgba >> 24) & 0xFFu;
        var scaled = (uint)Math.Clamp((int)MathF.Round(a * factor, MidpointRounding.AwayFromZero), 0, 255);
        return (rgba & 0x00FFFFFFu) | (scaled << 24);
    }

    private static void SkipWs(ReadOnlySpan<char> span, ref int pos)
    {
        while (pos < span.Length && char.IsWhiteSpace(span[pos]))
        {
            pos++;
        }
    }

    private static void SkipWsAndCommas(ReadOnlySpan<char> span, ref int pos)
    {
        while (pos < span.Length)
        {
            var c = span[pos];
            if (c == ',' || c == ' ' || c == '\t' || c == '\r' || c == '\n')
            {
                pos++;
            }
            else
            {
                break;
            }
        }
    }

    private static bool TryReadSvgNumber(ReadOnlySpan<char> span, ref int pos, out float value)
    {
        SkipWsAndCommas(span, ref pos);
        var start = pos;
        var len = span.Length;
        if (pos >= len)
        {
            value = 0f;
            return false;
        }

        if (span[pos] is '+' or '-') pos++;

        var hasDigits = false;
        while (pos < len && span[pos] >= '0' && span[pos] <= '9')
        {
            hasDigits = true;
            pos++;
        }

        if (pos < len && span[pos] == '.')
        {
            pos++;
            while (pos < len && span[pos] >= '0' && span[pos] <= '9')
            {
                hasDigits = true;
                pos++;
            }
        }

        if (!hasDigits)
        {
            pos = start;
            value = 0f;
            return false;
        }

        if (pos < len && span[pos] is 'e' or 'E')
        {
            var expPos = pos + 1;
            if (expPos < len && span[expPos] is '+' or '-') expPos++;
            var expDigits = expPos;
            while (expDigits < len && span[expDigits] >= '0' && span[expDigits] <= '9') expDigits++;
            if (expDigits > expPos)
            {
                pos = expDigits;
            }
        }

        return float.TryParse(span.Slice(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && float.IsFinite(value);
    }
}
