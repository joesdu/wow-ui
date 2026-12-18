using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WowUI.Compiler.Core;

/// <summary>
/// Positioned compile-time diagnostic produced while parsing a <c>.svg</c> vector asset (code <c>WOW031</c>).
/// Value-equatable for Roslyn incremental generator caching and compatible with <c>netstandard2.0</c> and <c>net11.0</c>.
/// </summary>
public sealed class SvgAssetDiagnostic : IEquatable<SvgAssetDiagnostic>
{
    /// <summary>Diagnostic identifier (typically <c>WOW031</c>).</summary>
    public string Code { get; }

    /// <summary>Human-readable diagnostic description.</summary>
    public string Message { get; }

    /// <summary>Diagnostic severity level.</summary>
    public WowDiagnosticSeverity Severity { get; }

    /// <summary>1-based line number in the source <c>.svg</c> file.</summary>
    public int Line { get; }

    /// <summary>1-based column number in the source <c>.svg</c> file.</summary>
    public int Column { get; }

    /// <summary>Creates a new positioned SVG asset diagnostic.</summary>
    public SvgAssetDiagnostic(
        string code,
        string message,
        WowDiagnosticSeverity severity,
        int line = 1,
        int column = 1)
    {
        Code = code ?? SvgAssetParser.DiagnosticCode;
        Message = message ?? string.Empty;
        Severity = severity;
        Line = line > 0 ? line : 1;
        Column = column > 0 ? column : 1;
    }

    /// <inheritdoc />
    public bool Equals(SvgAssetDiagnostic? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return string.Equals(Code, other.Code, StringComparison.Ordinal)
            && string.Equals(Message, other.Message, StringComparison.Ordinal)
            && Severity == other.Severity
            && Line == other.Line
            && Column == other.Column;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SvgAssetDiagnostic other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            var hash = StringComparer.Ordinal.GetHashCode(Code);
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Message);
            hash = (hash * 397) ^ (int)Severity;
            hash = (hash * 397) ^ Line;
            hash = (hash * 397) ^ Column;
            return hash;
        }
    }

    /// <inheritdoc />
    public override string ToString() => $"{Code} ({Line},{Column}) [{Severity}]: {Message}";
}

/// <summary>
/// Single baked vector drawing layer extracted from a <c>.svg</c> file at compile time.
/// All ancestor <c>&lt;g&gt;</c> / element 2D affine transforms are pre-baked into <see cref="PathData"/>
/// so runtime execution only invokes <c>VectorPath.ParseSvg</c> with zero XML parser dependency.
/// </summary>
public sealed class SvgAssetLayer : IEquatable<SvgAssetLayer>
{
    /// <summary>Canonical absolute SVG path data (<c>M/L/Q/C/Z</c>) with all 2D transforms pre-baked.</summary>
    public string PathData { get; }

    /// <summary>Packed ARGB fill color (<c>0xAARRGGBB</c>, matching <c>ColorRgba.Packed</c>), or <c>0</c> if none/currentColor.</summary>
    public uint FillRgba { get; }

    /// <summary>True when fill inherits the owning node's CSS <c>color</c> (<c>currentColor</c>).</summary>
    public bool UseCurrentColorForFill { get; }

    /// <summary>Packed ARGB stroke color (<c>0xAARRGGBB</c>, matching <c>ColorRgba.Packed</c>), or <c>0</c> if none/currentColor.</summary>
    public uint StrokeRgba { get; }

    /// <summary>True when stroke inherits the owning node's CSS <c>color</c> (<c>currentColor</c>).</summary>
    public bool UseCurrentColorForStroke { get; }

    /// <summary>Stroke width in viewBox coordinates (<c>0</c> when unstroked).</summary>
    public float StrokeWidth { get; }

    /// <summary>Fill winding rule enum name (<c>"NonZero"</c> or <c>"EvenOdd"</c>).</summary>
    public string FillRule { get; }

    /// <summary>Stroke line-cap enum name (<c>"Butt"</c>, <c>"Round"</c>, or <c>"Square"</c>).</summary>
    public string StrokeCap { get; }

    /// <summary>Stroke line-join enum name (<c>"Miter"</c>, <c>"Round"</c>, or <c>"Bevel"</c>).</summary>
    public string StrokeJoin { get; }

    /// <summary>Effective composited opacity in <c>[0, 1]</c>.</summary>
    public float Opacity { get; }

    /// <summary>Creates a new baked SVG drawing layer.</summary>
    public SvgAssetLayer(
        string pathData,
        uint fillRgba = 0u,
        bool useCurrentColorForFill = false,
        uint strokeRgba = 0u,
        bool useCurrentColorForStroke = false,
        float strokeWidth = 0f,
        string fillRule = "NonZero",
        string strokeCap = "Butt",
        string strokeJoin = "Miter",
        float opacity = 1f)
    {
        PathData = pathData ?? string.Empty;
        FillRgba = fillRgba;
        UseCurrentColorForFill = useCurrentColorForFill;
        StrokeRgba = strokeRgba;
        UseCurrentColorForStroke = useCurrentColorForStroke;
        StrokeWidth = strokeWidth;
        FillRule = string.IsNullOrEmpty(fillRule) ? "NonZero" : fillRule;
        StrokeCap = string.IsNullOrEmpty(strokeCap) ? "Butt" : strokeCap;
        StrokeJoin = string.IsNullOrEmpty(strokeJoin) ? "Miter" : strokeJoin;
        Opacity = opacity;
    }

    /// <inheritdoc />
    public bool Equals(SvgAssetLayer? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return string.Equals(PathData, other.PathData, StringComparison.Ordinal)
            && FillRgba == other.FillRgba
            && UseCurrentColorForFill == other.UseCurrentColorForFill
            && StrokeRgba == other.StrokeRgba
            && UseCurrentColorForStroke == other.UseCurrentColorForStroke
            && StrokeWidth.Equals(other.StrokeWidth)
            && string.Equals(FillRule, other.FillRule, StringComparison.Ordinal)
            && string.Equals(StrokeCap, other.StrokeCap, StringComparison.Ordinal)
            && string.Equals(StrokeJoin, other.StrokeJoin, StringComparison.Ordinal)
            && Opacity.Equals(other.Opacity);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SvgAssetLayer other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            var hash = StringComparer.Ordinal.GetHashCode(PathData);
            hash = (hash * 397) ^ (int)FillRgba;
            hash = (hash * 397) ^ (UseCurrentColorForFill ? 1 : 0);
            hash = (hash * 397) ^ (int)StrokeRgba;
            hash = (hash * 397) ^ (UseCurrentColorForStroke ? 1 : 0);
            hash = (hash * 397) ^ StrokeWidth.GetHashCode();
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(FillRule);
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(StrokeCap);
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(StrokeJoin);
            hash = (hash * 397) ^ Opacity.GetHashCode();
            return hash;
        }
    }
}

/// <summary>
/// Parsed compile-time representation of a <c>.svg</c> vector asset ready for C# component code emission.
/// Value-equatable for incremental generator caching and compatible with <c>netstandard2.0</c> and <c>net11.0</c>.
/// </summary>
public sealed class SvgAssetDocument : IEquatable<SvgAssetDocument>
{
    /// <summary>Original source file path of the <c>.svg</c> asset.</summary>
    public string FilePath { get; }

    /// <summary>Minimum X coordinate of the resolved SVG viewBox.</summary>
    public float ViewBoxX { get; }

    /// <summary>Minimum Y coordinate of the resolved SVG viewBox.</summary>
    public float ViewBoxY { get; }

    /// <summary>Width of the resolved SVG viewBox.</summary>
    public float ViewBoxWidth { get; }

    /// <summary>Height of the resolved SVG viewBox.</summary>
    public float ViewBoxHeight { get; }

    /// <summary>Optional explicit numeric <c>width</c> declared on the root <c>&lt;svg&gt;</c> element.</summary>
    public float? ExplicitWidth { get; }

    /// <summary>Optional explicit numeric <c>height</c> declared on the root <c>&lt;svg&gt;</c> element.</summary>
    public float? ExplicitHeight { get; }

    /// <summary>Ordered baked vector drawing layers in painter's order.</summary>
    public List<SvgAssetLayer> Layers { get; }

    /// <summary>Compile-time diagnostics (code <c>WOW031</c>) emitted during parsing.</summary>
    public List<SvgAssetDiagnostic> Diagnostics { get; }

    /// <summary>True when <see cref="Diagnostics"/> contains at least one error.</summary>
    public bool HasErrors
    {
        get
        {
            for (var i = 0; i < Diagnostics.Count; i++)
            {
                if (Diagnostics[i].Severity == WowDiagnosticSeverity.Error)
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>Creates a new parsed SVG asset document.</summary>
    public SvgAssetDocument(
        string filePath,
        float viewBoxX,
        float viewBoxY,
        float viewBoxWidth,
        float viewBoxHeight,
        List<SvgAssetLayer>? layers = null,
        List<SvgAssetDiagnostic>? diagnostics = null,
        float? explicitWidth = null,
        float? explicitHeight = null)
    {
        FilePath = filePath ?? string.Empty;
        ViewBoxX = viewBoxX;
        ViewBoxY = viewBoxY;
        ViewBoxWidth = viewBoxWidth;
        ViewBoxHeight = viewBoxHeight;
        ExplicitWidth = explicitWidth;
        ExplicitHeight = explicitHeight;
        Layers = layers ?? new List<SvgAssetLayer>();
        Diagnostics = diagnostics ?? new List<SvgAssetDiagnostic>();
    }

    /// <inheritdoc />
    public bool Equals(SvgAssetDocument? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (!string.Equals(FilePath, other.FilePath, StringComparison.Ordinal)
            || !ViewBoxX.Equals(other.ViewBoxX)
            || !ViewBoxY.Equals(other.ViewBoxY)
            || !ViewBoxWidth.Equals(other.ViewBoxWidth)
            || !ViewBoxHeight.Equals(other.ViewBoxHeight)
            || !Nullable.Equals(ExplicitWidth, other.ExplicitWidth)
            || !Nullable.Equals(ExplicitHeight, other.ExplicitHeight)
            || Layers.Count != other.Layers.Count
            || Diagnostics.Count != other.Diagnostics.Count)
        {
            return false;
        }

        for (var i = 0; i < Layers.Count; i++)
        {
            if (!Layers[i].Equals(other.Layers[i])) return false;
        }

        for (var i = 0; i < Diagnostics.Count; i++)
        {
            if (!Diagnostics[i].Equals(other.Diagnostics[i])) return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SvgAssetDocument other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            var hash = StringComparer.Ordinal.GetHashCode(FilePath);
            hash = (hash * 397) ^ ViewBoxX.GetHashCode();
            hash = (hash * 397) ^ ViewBoxY.GetHashCode();
            hash = (hash * 397) ^ ViewBoxWidth.GetHashCode();
            hash = (hash * 397) ^ ViewBoxHeight.GetHashCode();
            hash = (hash * 397) ^ (ExplicitWidth.HasValue ? ExplicitWidth.Value.GetHashCode() : 0);
            hash = (hash * 397) ^ (ExplicitHeight.HasValue ? ExplicitHeight.Value.GetHashCode() : 0);
            hash = (hash * 397) ^ Layers.Count;
            for (var i = 0; i < Layers.Count; i++)
            {
                hash = (hash * 397) ^ Layers[i].GetHashCode();
            }
            hash = (hash * 397) ^ Diagnostics.Count;
            for (var i = 0; i < Diagnostics.Count; i++)
            {
                hash = (hash * 397) ^ Diagnostics[i].GetHashCode();
            }
            return hash;
        }
    }
}

/// <summary>
/// Zero-reflection, <c>netstandard2.0</c>-compatible compile-time SVG XML subset parser that converts
/// <c>&lt;path&gt;</c>, <c>&lt;rect&gt;</c>, <c>&lt;circle&gt;</c>, <c>&lt;ellipse&gt;</c>, <c>&lt;line&gt;</c>,
/// <c>&lt;polyline&gt;</c>, <c>&lt;polygon&gt;</c>, nested <c>&lt;g&gt;</c> presentation inheritance, inline
/// <c>style="..."</c>, and 2D affine <c>transform</c> matrices into pre-baked <see cref="SvgAssetLayer"/> entries.
/// </summary>
public static class SvgAssetParser
{
    /// <summary>Diagnostic code emitted for SVG asset parsing errors and unsupported element warnings.</summary>
    public const string DiagnosticCode = "WOW031";

    private const double QuarterCircleKappa = 0.5522847498307936;
    private const uint OpaqueBlackArgb = 0xFF000000u;

    /// <summary>
    /// Derives a valid PascalCase C# component class name from a <c>.svg</c> file path
    /// (e.g. <c>"./assets/save-icon.svg"</c> -&gt; <c>"SaveIcon"</c>, <c>"logo_mark.svg"</c> -&gt; <c>"LogoMark"</c>,
    /// <c>"arrow.svg"</c> -&gt; <c>"Arrow"</c>, <c>"24-badge.svg"</c> -&gt; <c>"Svg24Badge"</c>).
    /// </summary>
    public static string DeriveComponentNameFromFilePath(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return "SvgAsset";
        }

        var normalized = filePath.Trim().Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        var fileName = slash >= 0 ? normalized.Substring(slash + 1) : normalized;
        if (fileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            fileName = fileName.Substring(0, fileName.Length - 4);
        }

        var sb = new StringBuilder(fileName.Length + 3);
        var startNewWord = true;
        for (var i = 0; i < fileName.Length; i++)
        {
            var ch = fileName[i];
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(startNewWord ? char.ToUpperInvariant(ch) : ch);
                startNewWord = false;
            }
            else
            {
                startNewWord = true;
            }
        }

        if (sb.Length == 0)
        {
            return "SvgAsset";
        }

        if (char.IsDigit(sb[0]))
        {
            sb.Insert(0, "Svg");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Parses a <c>.svg</c> XML document into an <see cref="SvgAssetDocument"/> with pre-baked path layers
    /// and positioned <c>WOW031</c> diagnostics.
    /// </summary>
    public static SvgAssetDocument Parse(string filePath, string svgXml)
    {
        filePath ??= string.Empty;
        var layers = new List<SvgAssetLayer>();
        var diagnostics = new List<SvgAssetDiagnostic>();

        var source = svgXml ?? string.Empty;
        if (source.Length > 0 && source[0] == '\uFEFF')
        {
            source = source.Substring(1);
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            diagnostics.Add(new SvgAssetDiagnostic(
                DiagnosticCode,
                "SVG asset is empty.",
                WowDiagnosticSeverity.Error,
                line: 1,
                column: 1));
            return new SvgAssetDocument(filePath, 0f, 0f, 24f, 24f, layers, diagnostics);
        }

        var viewBoxX = 0f;
        var viewBoxY = 0f;
        var viewBoxWidth = 24f;
        var viewBoxHeight = 24f;
        float? explicitWidth = null;
        float? explicitHeight = null;
        var foundSvgRoot = false;
        var svgRootLine = 1;
        var svgRootCol = 1;

        var stack = new Stack<ElementFrame>();
        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var scanner = new SvgXmlScanner(source);

        while (scanner.ReadNext(attrs))
        {
            if (scanner.NodeKind == SvgXmlNodeKind.StartElement)
            {
                var localName = scanner.LocalName;
                var isEmpty = scanner.IsEmptyElement;
                var elemLine = scanner.NodeLine;
                var elemCol = scanner.NodeColumn;

                if (!foundSvgRoot)
                {
                    if (!string.Equals(localName, "svg", StringComparison.OrdinalIgnoreCase))
                    {
                        diagnostics.Add(new SvgAssetDiagnostic(
                            DiagnosticCode,
                            $"Root element of SVG asset must be '<svg>', found '<{localName}>'.",
                            WowDiagnosticSeverity.Error,
                            elemLine,
                            elemCol));
                        return new SvgAssetDocument(filePath, 0f, 0f, 24f, 24f, layers, diagnostics);
                    }

                    foundSvgRoot = true;
                    svgRootLine = elemLine;
                    svgRootCol = elemCol;

                    ResolveRootViewBox(
                        attrs,
                        elemLine,
                        elemCol,
                        diagnostics,
                        out viewBoxX,
                        out viewBoxY,
                        out viewBoxWidth,
                        out viewBoxHeight,
                        out explicitWidth,
                        out explicitHeight);

                    var rootStyle = ApplyElementStyle(SvgStyleState.RootDefault, attrs, elemLine, elemCol, diagnostics);
                    if (!isEmpty)
                    {
                        stack.Push(new ElementFrame(rootStyle, skipSubtree: rootStyle.DisplayNone, inDefs: false));
                    }
                    continue;
                }

                var parentFrame = stack.Count > 0
                    ? stack.Peek()
                    : new ElementFrame(SvgStyleState.RootDefault, skipSubtree: false, inDefs: false);

                if (parentFrame.SkipSubtree)
                {
                    if (!isEmpty)
                    {
                        stack.Push(new ElementFrame(parentFrame.Style, skipSubtree: true, inDefs: parentFrame.InDefs));
                    }
                    continue;
                }

                if (IsUnsupportedElement(localName))
                {
                    diagnostics.Add(new SvgAssetDiagnostic(
                        DiagnosticCode,
                        $"Unsupported SVG element '<{localName}>' is ignored by WowUI compile-time SVG renderer.",
                        WowDiagnosticSeverity.Warning,
                        elemLine,
                        elemCol));
                    if (!isEmpty)
                    {
                        stack.Push(new ElementFrame(parentFrame.Style, skipSubtree: true, inDefs: parentFrame.InDefs));
                    }
                    continue;
                }

                if (IsMetadataIgnoredElement(localName))
                {
                    if (!isEmpty)
                    {
                        stack.Push(new ElementFrame(parentFrame.Style, skipSubtree: true, inDefs: parentFrame.InDefs));
                    }
                    continue;
                }

                var elemStyle = ApplyElementStyle(parentFrame.Style, attrs, elemLine, elemCol, diagnostics);
                var skipChildren = elemStyle.DisplayNone;

                if (string.Equals(localName, "defs", StringComparison.OrdinalIgnoreCase))
                {
                    if (!isEmpty)
                    {
                        stack.Push(new ElementFrame(elemStyle, skipSubtree: skipChildren, inDefs: true));
                    }
                    continue;
                }

                if (string.Equals(localName, "g", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(localName, "svg", StringComparison.OrdinalIgnoreCase))
                {
                    if (!isEmpty)
                    {
                        stack.Push(new ElementFrame(elemStyle, skipSubtree: skipChildren, inDefs: parentFrame.InDefs));
                    }
                    continue;
                }

                if (!parentFrame.InDefs && !elemStyle.DisplayNone && elemStyle.Visible)
                {
                    ProcessShapeElement(localName, attrs, in elemStyle, elemLine, elemCol, layers, diagnostics);
                }

                if (!isEmpty)
                {
                    stack.Push(new ElementFrame(elemStyle, skipSubtree: skipChildren, inDefs: parentFrame.InDefs));
                }
            }
            else if (scanner.NodeKind == SvgXmlNodeKind.EndElement)
            {
                if (stack.Count > 0)
                {
                    stack.Pop();
                }
            }
        }

        if (scanner.HasError)
        {
            layers.Clear();
            diagnostics.Add(new SvgAssetDiagnostic(
                DiagnosticCode,
                scanner.ErrorMessage,
                WowDiagnosticSeverity.Error,
                scanner.ErrorLine,
                scanner.ErrorColumn));
            return new SvgAssetDocument(filePath, viewBoxX, viewBoxY, viewBoxWidth, viewBoxHeight, layers, diagnostics, explicitWidth, explicitHeight);
        }

        if (!foundSvgRoot)
        {
            diagnostics.Add(new SvgAssetDiagnostic(
                DiagnosticCode,
                "Missing '<svg>' root element.",
                WowDiagnosticSeverity.Error,
                line: 1,
                column: 1));
        }
        else if (layers.Count == 0 && !HasErrorDiagnostic(diagnostics))
        {
            diagnostics.Add(new SvgAssetDiagnostic(
                DiagnosticCode,
                "SVG asset contains no drawable vector geometry.",
                WowDiagnosticSeverity.Error,
                svgRootLine,
                svgRootCol));
        }

        return new SvgAssetDocument(filePath, viewBoxX, viewBoxY, viewBoxWidth, viewBoxHeight, layers, diagnostics, explicitWidth, explicitHeight);
    }

    private static bool HasErrorDiagnostic(List<SvgAssetDiagnostic> diagnostics)
    {
        for (var i = 0; i < diagnostics.Count; i++)
        {
            if (diagnostics[i].Severity == WowDiagnosticSeverity.Error) return true;
        }
        return false;
    }

    private static bool IsUnsupportedElement(string localName)
    {
        if (string.Equals(localName, "filter", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "foreignObject", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "script", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "image", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "animate", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "animateTransform", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "animateMotion", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "set", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "use", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "text", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }

    private static bool IsMetadataIgnoredElement(string localName)
        => string.Equals(localName, "title", StringComparison.OrdinalIgnoreCase)
        || string.Equals(localName, "desc", StringComparison.OrdinalIgnoreCase)
        || string.Equals(localName, "metadata", StringComparison.OrdinalIgnoreCase);

    // =========================================================================
    // ViewBox & Dimension Resolution
    // =========================================================================

    private static void ResolveRootViewBox(
        Dictionary<string, string> attrs,
        int line,
        int column,
        List<SvgAssetDiagnostic> diagnostics,
        out float vbX,
        out float vbY,
        out float vbW,
        out float vbH,
        out float? explicitWidth,
        out float? explicitHeight)
    {
        explicitWidth = null;
        explicitHeight = null;

        if (attrs.TryGetValue("width", out var rawW) && TryParseSvgLength(rawW, out var w) && w > 0.0)
        {
            explicitWidth = (float)w;
        }

        if (attrs.TryGetValue("height", out var rawH) && TryParseSvgLength(rawH, out var h) && h > 0.0)
        {
            explicitHeight = (float)h;
        }

        if (attrs.TryGetValue("viewBox", out var rawViewBox) && !string.IsNullOrWhiteSpace(rawViewBox))
        {
            var nums = new List<double>(4);
            if (TryParseNumberList(rawViewBox, nums) && nums.Count == 4 && nums[2] > 0.0 && nums[3] > 0.0)
            {
                vbX = (float)nums[0];
                vbY = (float)nums[1];
                vbW = (float)nums[2];
                vbH = (float)nums[3];
                return;
            }

            diagnostics.Add(new SvgAssetDiagnostic(
                DiagnosticCode,
                $"Invalid SVG viewBox '{rawViewBox.Trim()}'. Expected four numbers '<min-x> <min-y> <width> <height>' with positive width and height.",
                WowDiagnosticSeverity.Error,
                line,
                column));
        }

        vbX = 0f;
        vbY = 0f;
        if (explicitWidth.HasValue && explicitHeight.HasValue)
        {
            vbW = explicitWidth.Value;
            vbH = explicitHeight.Value;
        }
        else if (explicitWidth.HasValue)
        {
            vbW = explicitWidth.Value;
            vbH = explicitWidth.Value;
        }
        else if (explicitHeight.HasValue)
        {
            vbW = explicitHeight.Value;
            vbH = explicitHeight.Value;
        }
        else
        {
            vbW = 24f;
            vbH = 24f;
        }
    }

    // =========================================================================
    // Presentation State Inheritance & Inline style="..." Parsing
    // =========================================================================

    private readonly struct ElementFrame
    {
        public SvgStyleState Style { get; }
        public bool SkipSubtree { get; }
        public bool InDefs { get; }

        public ElementFrame(SvgStyleState style, bool skipSubtree, bool inDefs)
        {
            Style = style;
            SkipSubtree = skipSubtree;
            InDefs = inDefs;
        }
    }

    private struct SvgStyleState
    {
        public bool HasFill;
        public uint FillRgba;
        public bool UseCurrentColorForFill;
        public float FillOpacity;

        public bool HasStroke;
        public uint StrokeRgba;
        public bool UseCurrentColorForStroke;
        public float StrokeOpacity;
        public float StrokeWidth;

        public string FillRule;
        public string StrokeCap;
        public string StrokeJoin;

        public float Opacity;
        public bool Visible;
        public bool DisplayNone;
        public Affine2D Transform;

        public static SvgStyleState RootDefault => new SvgStyleState
        {
            HasFill = true,
            FillRgba = OpaqueBlackArgb,
            UseCurrentColorForFill = false,
            FillOpacity = 1f,
            HasStroke = false,
            StrokeRgba = 0u,
            UseCurrentColorForStroke = false,
            StrokeOpacity = 1f,
            StrokeWidth = 1f,
            FillRule = "NonZero",
            StrokeCap = "Butt",
            StrokeJoin = "Miter",
            Opacity = 1f,
            Visible = true,
            DisplayNone = false,
            Transform = Affine2D.Identity
        };
    }

    private static SvgStyleState ApplyElementStyle(
        SvgStyleState parent,
        Dictionary<string, string> attrs,
        int line,
        int column,
        List<SvgAssetDiagnostic> diagnostics)
    {
        var state = parent;
        float? localOpacity = null;
        string? localTransform = null;

        // 1. Presentation XML attributes
        foreach (var kv in attrs)
        {
            if (string.Equals(kv.Key, "style", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            ApplyPresentationProperty(ref state, kv.Key, kv.Value, ref localOpacity, ref localTransform, line, column, diagnostics);
        }

        // 2. Inline CSS style="..." overrides XML presentation attributes on the same element
        if (attrs.TryGetValue("style", out var inlineStyle) && !string.IsNullOrWhiteSpace(inlineStyle))
        {
            ApplyInlineStyleDeclarations(ref state, inlineStyle, ref localOpacity, ref localTransform, line, column, diagnostics);
        }

        if (localOpacity.HasValue)
        {
            state.Opacity = Clamp01(parent.Opacity * localOpacity.Value);
        }

        if (!string.IsNullOrWhiteSpace(localTransform))
        {
            if (TryParseTransform(localTransform!, out var localMatrix))
            {
                state.Transform = Affine2D.Multiply(parent.Transform, localMatrix);
            }
            else
            {
                diagnostics.Add(new SvgAssetDiagnostic(
                    DiagnosticCode,
                    $"Unsupported or invalid SVG transform '{localTransform!.Trim()}'.",
                    WowDiagnosticSeverity.Warning,
                    line,
                    column));
            }
        }

        return state;
    }

    private static void ApplyInlineStyleDeclarations(
        ref SvgStyleState state,
        string inlineStyle,
        ref float? localOpacity,
        ref string? localTransform,
        int line,
        int column,
        List<SvgAssetDiagnostic> diagnostics)
    {
        var pos = 0;
        var len = inlineStyle.Length;
        while (pos < len)
        {
            var declStart = pos;
            var paren = 0;
            var quote = '\0';
            while (pos < len)
            {
                var c = inlineStyle[pos];
                if (quote != '\0')
                {
                    if (c == '\\' && pos + 1 < len) { pos += 2; continue; }
                    if (c == quote) quote = '\0';
                    pos++;
                    continue;
                }
                if (c == '"' || c == '\'') quote = c;
                else if (c == '(') paren++;
                else if (c == ')' && paren > 0) paren--;
                else if (c == ';' && paren == 0) break;
                pos++;
            }

            var decl = inlineStyle.Substring(declStart, pos - declStart).Trim();
            if (pos < len && inlineStyle[pos] == ';') pos++;
            if (decl.Length == 0) continue;

            var colon = decl.IndexOf(':');
            if (colon <= 0 || colon >= decl.Length - 1) continue;

            var prop = decl.Substring(0, colon).Trim();
            var val = decl.Substring(colon + 1).Trim();
            if (val.EndsWith("!important", StringComparison.OrdinalIgnoreCase))
            {
                val = val.Substring(0, val.Length - "!important".Length).Trim();
            }

            ApplyPresentationProperty(ref state, prop, val, ref localOpacity, ref localTransform, line, column, diagnostics);
        }
    }

    private static void ApplyPresentationProperty(
        ref SvgStyleState state,
        string name,
        string rawValue,
        ref float? localOpacity,
        ref string? localTransform,
        int line,
        int column,
        List<SvgAssetDiagnostic> diagnostics)
    {
        var value = rawValue.Trim();
        if (value.Length == 0) return;

        switch (name.ToLowerInvariant())
        {
            case "fill":
                if (string.Equals(value, "inherit", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (TryParsePaint(value, out var hasFill, out var fillRgba, out var fillCurrent, out var isPaintServer))
                {
                    state.HasFill = hasFill;
                    state.FillRgba = fillRgba;
                    state.UseCurrentColorForFill = fillCurrent;
                }
                else if (isPaintServer)
                {
                    diagnostics.Add(new SvgAssetDiagnostic(
                        DiagnosticCode,
                        $"Unsupported SVG paint server '{value}' in 'fill'; gradients and patterns are not supported in compile-time SVG assets.",
                        WowDiagnosticSeverity.Warning,
                        line,
                        column));
                }
                break;

            case "fill-opacity":
                if (TryParseAlphaNumber(value, out var fo))
                {
                    state.FillOpacity = fo;
                }
                break;

            case "fill-rule":
                if (string.Equals(value, "evenodd", StringComparison.OrdinalIgnoreCase))
                {
                    state.FillRule = "EvenOdd";
                }
                else if (string.Equals(value, "nonzero", StringComparison.OrdinalIgnoreCase))
                {
                    state.FillRule = "NonZero";
                }
                break;

            case "stroke":
                if (string.Equals(value, "inherit", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (TryParsePaint(value, out var hasStroke, out var strokeRgba, out var strokeCurrent, out var isStrokeServer))
                {
                    state.HasStroke = hasStroke;
                    state.StrokeRgba = strokeRgba;
                    state.UseCurrentColorForStroke = strokeCurrent;
                }
                else if (isStrokeServer)
                {
                    diagnostics.Add(new SvgAssetDiagnostic(
                        DiagnosticCode,
                        $"Unsupported SVG paint server '{value}' in 'stroke'; gradients and patterns are not supported in compile-time SVG assets.",
                        WowDiagnosticSeverity.Warning,
                        line,
                        column));
                }
                break;

            case "stroke-opacity":
                if (TryParseAlphaNumber(value, out var so))
                {
                    state.StrokeOpacity = so;
                }
                break;

            case "stroke-width":
                if (TryParseSvgLength(value, out var sw) && sw >= 0.0)
                {
                    state.StrokeWidth = (float)sw;
                }
                break;

            case "stroke-linecap":
                if (string.Equals(value, "round", StringComparison.OrdinalIgnoreCase))
                {
                    state.StrokeCap = "Round";
                }
                else if (string.Equals(value, "square", StringComparison.OrdinalIgnoreCase))
                {
                    state.StrokeCap = "Square";
                }
                else if (string.Equals(value, "butt", StringComparison.OrdinalIgnoreCase))
                {
                    state.StrokeCap = "Butt";
                }
                break;

            case "stroke-linejoin":
                if (string.Equals(value, "round", StringComparison.OrdinalIgnoreCase))
                {
                    state.StrokeJoin = "Round";
                }
                else if (string.Equals(value, "bevel", StringComparison.OrdinalIgnoreCase))
                {
                    state.StrokeJoin = "Bevel";
                }
                else if (string.Equals(value, "miter", StringComparison.OrdinalIgnoreCase))
                {
                    state.StrokeJoin = "Miter";
                }
                break;

            case "opacity":
                if (TryParseAlphaNumber(value, out var op))
                {
                    localOpacity = op;
                }
                break;

            case "display":
                if (string.Equals(value, "none", StringComparison.OrdinalIgnoreCase))
                {
                    state.DisplayNone = true;
                }
                else
                {
                    state.DisplayNone = false;
                }
                break;

            case "visibility":
                if (string.Equals(value, "hidden", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "collapse", StringComparison.OrdinalIgnoreCase))
                {
                    state.Visible = false;
                }
                else if (string.Equals(value, "visible", StringComparison.OrdinalIgnoreCase))
                {
                    state.Visible = true;
                }
                break;

            case "transform":
                localTransform = value;
                break;
        }
    }

    // =========================================================================
    // Shape Elements -> Canonical Baked SVG Path Data
    // =========================================================================

    private static void ProcessShapeElement(
        string localName,
        Dictionary<string, string> attrs,
        in SvgStyleState style,
        int line,
        int column,
        List<SvgAssetLayer> layers,
        List<SvgAssetDiagnostic> diagnostics)
    {
        var sb = new StringBuilder(64);
        var disallowFill = false;

        switch (localName.ToLowerInvariant())
        {
            case "path":
            {
                if (!attrs.TryGetValue("d", out var rawD) || string.IsNullOrWhiteSpace(rawD))
                {
                    return;
                }
                if (!TryBakeSvgPathData(rawD, in style.Transform, sb, out var hadSyntaxError))
                {
                    if (hadSyntaxError)
                    {
                        diagnostics.Add(new SvgAssetDiagnostic(
                            DiagnosticCode,
                            $"Invalid SVG path data in '<path d=\"...\">'.",
                            WowDiagnosticSeverity.Error,
                            line,
                            column));
                    }
                    return;
                }
                break;
            }

            case "rect":
            {
                var x = GetLengthAttr(attrs, "x", 0.0);
                var y = GetLengthAttr(attrs, "y", 0.0);
                var w = GetLengthAttr(attrs, "width", 0.0);
                var h = GetLengthAttr(attrs, "height", 0.0);
                if (w <= 0.0 || h <= 0.0) return;

                double rxVal = 0.0;
                double ryVal = 0.0;
                var hasRx = attrs.TryGetValue("rx", out var rawRx) && TryParseSvgLength(rawRx, out rxVal) && rxVal > 0.0;
                var hasRy = attrs.TryGetValue("ry", out var rawRy) && TryParseSvgLength(rawRy, out ryVal) && ryVal > 0.0;
                var rx = hasRx ? rxVal : (hasRy ? ryVal : 0.0);
                var ry = hasRy ? ryVal : (hasRx ? rxVal : 0.0);
                if (rx > w * 0.5) rx = w * 0.5;
                if (ry > h * 0.5) ry = h * 0.5;

                BakeRectPath(x, y, w, h, rx, ry, in style.Transform, sb);
                break;
            }

            case "circle":
            {
                var cx = GetLengthAttr(attrs, "cx", 0.0);
                var cy = GetLengthAttr(attrs, "cy", 0.0);
                var r = GetLengthAttr(attrs, "r", 0.0);
                if (r <= 0.0) return;

                BakeEllipsePath(cx, cy, r, r, in style.Transform, sb);
                break;
            }

            case "ellipse":
            {
                var cx = GetLengthAttr(attrs, "cx", 0.0);
                var cy = GetLengthAttr(attrs, "cy", 0.0);
                var rx = GetLengthAttr(attrs, "rx", 0.0);
                var ry = GetLengthAttr(attrs, "ry", 0.0);
                if (rx <= 0.0 || ry <= 0.0) return;

                BakeEllipsePath(cx, cy, rx, ry, in style.Transform, sb);
                break;
            }

            case "line":
            {
                var x1 = GetLengthAttr(attrs, "x1", 0.0);
                var y1 = GetLengthAttr(attrs, "y1", 0.0);
                var x2 = GetLengthAttr(attrs, "x2", 0.0);
                var y2 = GetLengthAttr(attrs, "y2", 0.0);

                disallowFill = true;
                AppendMoveTo(sb, in style.Transform, x1, y1);
                AppendLineTo(sb, in style.Transform, x2, y2);
                break;
            }

            case "polyline":
            case "polygon":
            {
                if (!attrs.TryGetValue("points", out var rawPoints) || string.IsNullOrWhiteSpace(rawPoints))
                {
                    return;
                }

                var nums = new List<double>(8);
                if (!TryParseNumberList(rawPoints, nums))
                {
                    diagnostics.Add(new SvgAssetDiagnostic(
                        DiagnosticCode,
                        $"Invalid SVG points attribute on '<{localName}>'.",
                        WowDiagnosticSeverity.Error,
                        line,
                        column));
                    return;
                }
                var pairCount = nums.Count / 2;
                if (pairCount < 2) return;

                AppendMoveTo(sb, in style.Transform, nums[0], nums[1]);
                for (var i = 1; i < pairCount; i++)
                {
                    AppendLineTo(sb, in style.Transform, nums[i * 2], nums[i * 2 + 1]);
                }

                if (string.Equals(localName, "polygon", StringComparison.OrdinalIgnoreCase))
                {
                    AppendClose(sb);
                }
                break;
            }

            default:
                return;
        }

        if (sb.Length == 0) return;

        var hasFill = !disallowFill && style.HasFill && style.FillOpacity > 0f;
        var hasStroke = style.HasStroke && style.StrokeWidth > 0f && style.StrokeOpacity > 0f;
        if (!hasFill && !hasStroke) return;

        var useCurrentFill = hasFill && style.UseCurrentColorForFill;
        var fillRgba = hasFill && !useCurrentFill ? ApplyAlphaMultiplier(style.FillRgba, style.FillOpacity) : 0u;
        if (hasFill && !useCurrentFill && (fillRgba >> 24) == 0u)
        {
            hasFill = false;
            fillRgba = 0u;
        }

        var useCurrentStroke = hasStroke && style.UseCurrentColorForStroke;
        var strokeRgba = hasStroke && !useCurrentStroke ? ApplyAlphaMultiplier(style.StrokeRgba, style.StrokeOpacity) : 0u;
        if (hasStroke && !useCurrentStroke && (strokeRgba >> 24) == 0u)
        {
            hasStroke = false;
            strokeRgba = 0u;
        }

        if (!hasFill && !hasStroke) return;

        var effectiveStrokeWidth = 0f;
        if (hasStroke)
        {
            var scale = style.Transform.GetUniformStrokeScale();
            effectiveStrokeWidth = (float)(style.StrokeWidth * scale);
        }

        var effectiveOpacity = Clamp01(style.Opacity);
        if (useCurrentFill && !hasStroke && style.FillOpacity < 1f)
        {
            effectiveOpacity = Clamp01(effectiveOpacity * style.FillOpacity);
        }
        else if (useCurrentStroke && !hasFill && style.StrokeOpacity < 1f)
        {
            effectiveOpacity = Clamp01(effectiveOpacity * style.StrokeOpacity);
        }

        layers.Add(new SvgAssetLayer(
            pathData: sb.ToString(),
            fillRgba: fillRgba,
            useCurrentColorForFill: useCurrentFill,
            strokeRgba: strokeRgba,
            useCurrentColorForStroke: useCurrentStroke,
            strokeWidth: effectiveStrokeWidth,
            fillRule: style.FillRule,
            strokeCap: style.StrokeCap,
            strokeJoin: style.StrokeJoin,
            opacity: effectiveOpacity));
    }

    private static double GetLengthAttr(Dictionary<string, string> attrs, string key, double fallback)
    {
        if (attrs.TryGetValue(key, out var raw) && TryParseSvgLength(raw, out var value))
        {
            return value;
        }
        return fallback;
    }

    private static void BakeRectPath(
        double x,
        double y,
        double w,
        double h,
        double rx,
        double ry,
        in Affine2D transform,
        StringBuilder sb)
    {
        if (rx <= 0.0 || ry <= 0.0)
        {
            AppendMoveTo(sb, in transform, x, y);
            AppendLineTo(sb, in transform, x + w, y);
            AppendLineTo(sb, in transform, x + w, y + h);
            AppendLineTo(sb, in transform, x, y + h);
            AppendClose(sb);
            return;
        }

        var kx = rx * QuarterCircleKappa;
        var ky = ry * QuarterCircleKappa;
        var right = x + w;
        var bottom = y + h;

        AppendMoveTo(sb, in transform, x + rx, y);
        AppendLineTo(sb, in transform, right - rx, y);
        AppendCubicTo(sb, in transform, right - rx + kx, y, right, y + ry - ky, right, y + ry);
        AppendLineTo(sb, in transform, right, bottom - ry);
        AppendCubicTo(sb, in transform, right, bottom - ry + ky, right - rx + kx, bottom, right - rx, bottom);
        AppendLineTo(sb, in transform, x + rx, bottom);
        AppendCubicTo(sb, in transform, x + rx - kx, bottom, x, bottom - ry + ky, x, bottom - ry);
        AppendLineTo(sb, in transform, x, y + ry);
        AppendCubicTo(sb, in transform, x, y + ry - ky, x + rx - kx, y, x + rx, y);
        AppendClose(sb);
    }

    private static void BakeEllipsePath(
        double cx,
        double cy,
        double rx,
        double ry,
        in Affine2D transform,
        StringBuilder sb)
    {
        var kx = rx * QuarterCircleKappa;
        var ky = ry * QuarterCircleKappa;

        AppendMoveTo(sb, in transform, cx + rx, cy);
        AppendCubicTo(sb, in transform, cx + rx, cy + ky, cx + kx, cy + ry, cx, cy + ry);
        AppendCubicTo(sb, in transform, cx - kx, cy + ry, cx - rx, cy + ky, cx - rx, cy);
        AppendCubicTo(sb, in transform, cx - rx, cy - ky, cx - kx, cy - ry, cx, cy - ry);
        AppendCubicTo(sb, in transform, cx + kx, cy - ry, cx + rx, cy - ky, cx + rx, cy);
        AppendClose(sb);
    }

    // =========================================================================
    // Compile-Time W3C SVG Path Data Baker (All 20 Commands + Affine2D Baking)
    // =========================================================================

    private static bool TryBakeSvgPathData(
        string data,
        in Affine2D transform,
        StringBuilder sb,
        out bool hadSyntaxError)
    {
        hadSyntaxError = false;
        var pos = 0;
        var len = data.Length;

        var curX = 0.0;
        var curY = 0.0;
        var startX = 0.0;
        var startY = 0.0;
        var lastCtrlX = 0.0;
        var lastCtrlY = 0.0;
        var lastCmd = '\0';
        var cmd = '\0';
        var verbCount = 0;

        while (true)
        {
            SkipWsAndCommas(data, ref pos);
            if (pos >= len) break;

            var ch = data[pos];
            if (IsPathCommandChar(ch))
            {
                cmd = ch;
                pos++;
            }
            else if (cmd == '\0')
            {
                hadSyntaxError = true;
                return false;
            }
            else if (cmd == 'M')
            {
                cmd = 'L';
            }
            else if (cmd == 'm')
            {
                cmd = 'l';
            }

            switch (cmd)
            {
                case 'M':
                case 'm':
                {
                    if (!TryReadPathNumber(data, ref pos, out var x) || !TryReadPathNumber(data, ref pos, out var y))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    if (cmd == 'm') { x += curX; y += curY; }
                    AppendMoveTo(sb, in transform, x, y);
                    verbCount++;
                    curX = startX = x;
                    curY = startY = y;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'L':
                case 'l':
                {
                    if (!TryReadPathNumber(data, ref pos, out var x) || !TryReadPathNumber(data, ref pos, out var y))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    if (cmd == 'l') { x += curX; y += curY; }
                    AppendLineTo(sb, in transform, x, y);
                    verbCount++;
                    curX = x;
                    curY = y;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'H':
                case 'h':
                {
                    if (!TryReadPathNumber(data, ref pos, out var x))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    if (cmd == 'h') x += curX;
                    AppendLineTo(sb, in transform, x, curY);
                    verbCount++;
                    curX = x;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'V':
                case 'v':
                {
                    if (!TryReadPathNumber(data, ref pos, out var y))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    if (cmd == 'v') y += curY;
                    AppendLineTo(sb, in transform, curX, y);
                    verbCount++;
                    curY = y;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'C':
                case 'c':
                {
                    if (!TryReadPathNumber(data, ref pos, out var x1) || !TryReadPathNumber(data, ref pos, out var y1) ||
                        !TryReadPathNumber(data, ref pos, out var x2) || !TryReadPathNumber(data, ref pos, out var y2) ||
                        !TryReadPathNumber(data, ref pos, out var x) || !TryReadPathNumber(data, ref pos, out var y))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    if (cmd == 'c')
                    {
                        x1 += curX; y1 += curY;
                        x2 += curX; y2 += curY;
                        x += curX; y += curY;
                    }
                    AppendCubicTo(sb, in transform, x1, y1, x2, y2, x, y);
                    verbCount++;
                    lastCtrlX = x2;
                    lastCtrlY = y2;
                    curX = x;
                    curY = y;
                    lastCmd = cmd;
                    break;
                }

                case 'S':
                case 's':
                {
                    if (!TryReadPathNumber(data, ref pos, out var x2) || !TryReadPathNumber(data, ref pos, out var y2) ||
                        !TryReadPathNumber(data, ref pos, out var x) || !TryReadPathNumber(data, ref pos, out var y))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    var isPrevCubic = lastCmd == 'C' || lastCmd == 'c' || lastCmd == 'S' || lastCmd == 's';
                    var x1 = isPrevCubic ? 2.0 * curX - lastCtrlX : curX;
                    var y1 = isPrevCubic ? 2.0 * curY - lastCtrlY : curY;
                    if (cmd == 's')
                    {
                        x2 += curX; y2 += curY;
                        x += curX; y += curY;
                    }
                    AppendCubicTo(sb, in transform, x1, y1, x2, y2, x, y);
                    verbCount++;
                    lastCtrlX = x2;
                    lastCtrlY = y2;
                    curX = x;
                    curY = y;
                    lastCmd = cmd;
                    break;
                }

                case 'Q':
                case 'q':
                {
                    if (!TryReadPathNumber(data, ref pos, out var x1) || !TryReadPathNumber(data, ref pos, out var y1) ||
                        !TryReadPathNumber(data, ref pos, out var x) || !TryReadPathNumber(data, ref pos, out var y))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    if (cmd == 'q')
                    {
                        x1 += curX; y1 += curY;
                        x += curX; y += curY;
                    }
                    AppendQuadTo(sb, in transform, x1, y1, x, y);
                    verbCount++;
                    lastCtrlX = x1;
                    lastCtrlY = y1;
                    curX = x;
                    curY = y;
                    lastCmd = cmd;
                    break;
                }

                case 'T':
                case 't':
                {
                    if (!TryReadPathNumber(data, ref pos, out var x) || !TryReadPathNumber(data, ref pos, out var y))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    var isPrevQuad = lastCmd == 'Q' || lastCmd == 'q' || lastCmd == 'T' || lastCmd == 't';
                    var x1 = isPrevQuad ? 2.0 * curX - lastCtrlX : curX;
                    var y1 = isPrevQuad ? 2.0 * curY - lastCtrlY : curY;
                    if (cmd == 't')
                    {
                        x += curX; y += curY;
                    }
                    AppendQuadTo(sb, in transform, x1, y1, x, y);
                    verbCount++;
                    lastCtrlX = x1;
                    lastCtrlY = y1;
                    curX = x;
                    curY = y;
                    lastCmd = cmd;
                    break;
                }

                case 'A':
                case 'a':
                {
                    if (!TryReadPathNumber(data, ref pos, out var rx) || !TryReadPathNumber(data, ref pos, out var ry) ||
                        !TryReadPathNumber(data, ref pos, out var rot) ||
                        !TryReadArcFlag(data, ref pos, out var largeArc) || !TryReadArcFlag(data, ref pos, out var sweep) ||
                        !TryReadPathNumber(data, ref pos, out var x) || !TryReadPathNumber(data, ref pos, out var y))
                    {
                        hadSyntaxError = true;
                        return false;
                    }
                    if (cmd == 'a')
                    {
                        x += curX;
                        y += curY;
                    }
                    verbCount += AppendArcAsCubics(sb, in transform, curX, curY, rx, ry, rot, largeArc, sweep, x, y);
                    curX = x;
                    curY = y;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'Z':
                case 'z':
                {
                    AppendClose(sb);
                    verbCount++;
                    curX = startX;
                    curY = startY;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    cmd = '\0';
                    break;
                }

                default:
                    hadSyntaxError = true;
                    return false;
            }
        }

        return verbCount > 0;
    }

    private static int AppendArcAsCubics(
        StringBuilder sb,
        in Affine2D transform,
        double x1,
        double y1,
        double rxIn,
        double ryIn,
        double xAxisRotationDeg,
        bool largeArcFlag,
        bool sweepFlag,
        double x2,
        double y2)
    {
        // W3C SVG 1.1 Appendix F.6.2 & F.6.5 endpoint-to-center elliptical arc conversion
        if (Math.Abs(x1 - x2) < 1e-9 && Math.Abs(y1 - y2) < 1e-9)
        {
            return 0;
        }

        var rx = Math.Abs(rxIn);
        var ry = Math.Abs(ryIn);
        if (rx < 1e-9 || ry < 1e-9)
        {
            AppendLineTo(sb, in transform, x2, y2);
            return 1;
        }

        var phi = xAxisRotationDeg * (Math.PI / 180.0);
        var cosPhi = Math.Cos(phi);
        var sinPhi = Math.Sin(phi);

        var dx2 = (x1 - x2) * 0.5;
        var dy2 = (y1 - y2) * 0.5;
        var x1p = cosPhi * dx2 + sinPhi * dy2;
        var y1p = -sinPhi * dx2 + cosPhi * dy2;

        var rxSq = rx * rx;
        var rySq = ry * ry;
        var x1pSq = x1p * x1p;
        var y1pSq = y1p * y1p;

        var radiiCheck = x1pSq / rxSq + y1pSq / rySq;
        if (radiiCheck > 1.0)
        {
            var scale = Math.Sqrt(radiiCheck);
            rx *= scale;
            ry *= scale;
            rxSq = rx * rx;
            rySq = ry * ry;
        }

        var num = rxSq * rySq - rxSq * y1pSq - rySq * x1pSq;
        var den = rxSq * y1pSq + rySq * x1pSq;
        var factor = den > 1e-18 && num > 0.0 ? Math.Sqrt(num / den) : 0.0;
        if (largeArcFlag == sweepFlag)
        {
            factor = -factor;
        }

        var cxp = factor * ((rx * y1p) / ry);
        var cyp = factor * (-(ry * x1p) / rx);

        var cx = cosPhi * cxp - sinPhi * cyp + (x1 + x2) * 0.5;
        var cy = sinPhi * cxp + cosPhi * cyp + (y1 + y2) * 0.5;

        var ux = (x1p - cxp) / rx;
        var uy = (y1p - cyp) / ry;
        var vx = (-x1p - cxp) / rx;
        var vy = (-y1p - cyp) / ry;

        var theta1 = VectorAngle(1.0, 0.0, ux, uy);
        var deltaTheta = VectorAngle(ux, uy, vx, vy);
        if (!sweepFlag && deltaTheta > 0.0) deltaTheta -= 2.0 * Math.PI;
        else if (sweepFlag && deltaTheta < 0.0) deltaTheta += 2.0 * Math.PI;

        var segments = Math.Max(1, (int)Math.Ceiling(Math.Abs(deltaTheta) / (Math.PI * 0.5)));
        var delta = deltaTheta / segments;
        var alpha = (4.0 / 3.0) * Math.Tan(delta * 0.25);

        for (var i = 0; i < segments; i++)
        {
            var t1 = theta1 + i * delta;
            var t2 = t1 + delta;
            var cos1 = Math.Cos(t1);
            var sin1 = Math.Sin(t1);
            var cos2 = Math.Cos(t2);
            var sin2 = Math.Sin(t2);

            var e1x = cos1;
            var e1y = sin1;
            var e2x = cos2;
            var e2y = sin2;

            var c1x = e1x - alpha * sin1;
            var c1y = e1y + alpha * cos1;
            var c2x = e2x + alpha * sin2;
            var c2y = e2y - alpha * cos2;

            var ac1x = cosPhi * (rx * c1x) - sinPhi * (ry * c1y) + cx;
            var ac1y = sinPhi * (rx * c1x) + cosPhi * (ry * c1y) + cy;
            var ac2x = cosPhi * (rx * c2x) - sinPhi * (ry * c2y) + cx;
            var ac2y = sinPhi * (rx * c2x) + cosPhi * (ry * c2y) + cy;
            var ax = cosPhi * (rx * e2x) - sinPhi * (ry * e2y) + cx;
            var ay = sinPhi * (rx * e2x) + cosPhi * (ry * e2y) + cy;

            AppendCubicTo(sb, in transform, ac1x, ac1y, ac2x, ac2y, ax, ay);
        }

        return segments;
    }

    private static double VectorAngle(double ux, double uy, double vx, double vy)
    {
        var dot = ux * vx + uy * vy;
        var mag = Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
        if (mag < 1e-18) return 0.0;
        var cosVal = dot / mag;
        if (cosVal < -1.0) cosVal = -1.0;
        else if (cosVal > 1.0) cosVal = 1.0;
        var angle = Math.Acos(cosVal);
        if (ux * vy - uy * vx < 0.0) angle = -angle;
        return angle;
    }

    private static void AppendMoveTo(StringBuilder sb, in Affine2D transform, double x, double y)
    {
        transform.TransformPoint(x, y, out var tx, out var ty);
        if (sb.Length > 0) sb.Append(' ');
        sb.Append('M').Append(' ');
        AppendNumber(sb, tx);
        sb.Append(' ');
        AppendNumber(sb, ty);
    }

    private static void AppendLineTo(StringBuilder sb, in Affine2D transform, double x, double y)
    {
        transform.TransformPoint(x, y, out var tx, out var ty);
        if (sb.Length > 0) sb.Append(' ');
        sb.Append('L').Append(' ');
        AppendNumber(sb, tx);
        sb.Append(' ');
        AppendNumber(sb, ty);
    }

    private static void AppendQuadTo(StringBuilder sb, in Affine2D transform, double cx, double cy, double x, double y)
    {
        transform.TransformPoint(cx, cy, out var tcx, out var tcy);
        transform.TransformPoint(x, y, out var tx, out var ty);
        if (sb.Length > 0) sb.Append(' ');
        sb.Append('Q').Append(' ');
        AppendNumber(sb, tcx);
        sb.Append(' ');
        AppendNumber(sb, tcy);
        sb.Append(' ');
        AppendNumber(sb, tx);
        sb.Append(' ');
        AppendNumber(sb, ty);
    }

    private static void AppendCubicTo(
        StringBuilder sb,
        in Affine2D transform,
        double c1x,
        double c1y,
        double c2x,
        double c2y,
        double x,
        double y)
    {
        transform.TransformPoint(c1x, c1y, out var tc1x, out var tc1y);
        transform.TransformPoint(c2x, c2y, out var tc2x, out var tc2y);
        transform.TransformPoint(x, y, out var tx, out var ty);
        if (sb.Length > 0) sb.Append(' ');
        sb.Append('C').Append(' ');
        AppendNumber(sb, tc1x);
        sb.Append(' ');
        AppendNumber(sb, tc1y);
        sb.Append(' ');
        AppendNumber(sb, tc2x);
        sb.Append(' ');
        AppendNumber(sb, tc2y);
        sb.Append(' ');
        AppendNumber(sb, tx);
        sb.Append(' ');
        AppendNumber(sb, ty);
    }

    private static void AppendClose(StringBuilder sb)
    {
        if (sb.Length > 0) sb.Append(' ');
        sb.Append('Z');
    }

    private static void AppendNumber(StringBuilder sb, double value)
    {
        if (!IsFinite(value) || Math.Abs(value) < 1e-6)
        {
            sb.Append('0');
            return;
        }
        var rounded = Math.Round(value, 5, MidpointRounding.AwayFromZero);
        if (Math.Abs(rounded) < 1e-6)
        {
            sb.Append('0');
            return;
        }
        sb.Append(rounded.ToString("0.#####", CultureInfo.InvariantCulture));
    }

    // =========================================================================
    // 2D Affine Transform Parser & Matrix Math
    // =========================================================================

    private readonly struct Affine2D
    {
        public readonly double A;
        public readonly double B;
        public readonly double C;
        public readonly double D;
        public readonly double E;
        public readonly double F;

        public static readonly Affine2D Identity = new Affine2D(1.0, 0.0, 0.0, 1.0, 0.0, 0.0);

        public Affine2D(double a, double b, double c, double d, double e, double f)
        {
            A = a;
            B = b;
            C = c;
            D = d;
            E = e;
            F = f;
        }

        public static Affine2D Translate(double tx, double ty)
            => new Affine2D(1.0, 0.0, 0.0, 1.0, tx, ty);

        public static Affine2D Scale(double sx, double sy)
            => new Affine2D(sx, 0.0, 0.0, sy, 0.0, 0.0);

        public static Affine2D Rotate(double angleDeg)
        {
            var rad = angleDeg * (Math.PI / 180.0);
            var cos = Math.Cos(rad);
            var sin = Math.Sin(rad);
            return new Affine2D(cos, sin, -sin, cos, 0.0, 0.0);
        }

        public static Affine2D SkewX(double angleDeg)
            => new Affine2D(1.0, 0.0, Math.Tan(angleDeg * (Math.PI / 180.0)), 1.0, 0.0, 0.0);

        public static Affine2D SkewY(double angleDeg)
            => new Affine2D(1.0, Math.Tan(angleDeg * (Math.PI / 180.0)), 0.0, 1.0, 0.0, 0.0);

        public static Affine2D Multiply(in Affine2D left, in Affine2D right)
            => new Affine2D(
                left.A * right.A + left.C * right.B,
                left.B * right.A + left.D * right.B,
                left.A * right.C + left.C * right.D,
                left.B * right.C + left.D * right.D,
                left.A * right.E + left.C * right.F + left.E,
                left.B * right.E + left.D * right.F + left.F);

        public void TransformPoint(double x, double y, out double tx, out double ty)
        {
            tx = A * x + C * y + E;
            ty = B * x + D * y + F;
        }

        public double GetUniformStrokeScale()
        {
            var det = Math.Abs(A * D - B * C);
            return det > 1e-12 ? Math.Sqrt(det) : 1.0;
        }
    }

    private static bool TryParseTransform(string raw, out Affine2D matrix)
    {
        matrix = Affine2D.Identity;
        var pos = 0;
        var len = raw.Length;
        var parsedAny = false;

        while (pos < len)
        {
            SkipWsAndCommas(raw, ref pos);
            if (pos >= len) break;

            var nameStart = pos;
            while (pos < len && char.IsLetter(raw[pos])) pos++;
            if (pos == nameStart) return false;
            var fn = raw.Substring(nameStart, pos - nameStart);

            while (pos < len && char.IsWhiteSpace(raw[pos])) pos++;
            if (pos >= len || raw[pos] != '(') return false;
            pos++; // consume '('

            var closeParen = raw.IndexOf(')', pos);
            if (closeParen < 0) return false;

            var argsStr = raw.Substring(pos, closeParen - pos);
            pos = closeParen + 1;

            var args = new List<double>(6);
            if (!TryParseNumberList(argsStr, args)) return false;
            Affine2D step;

            if (string.Equals(fn, "translate", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count < 1 || args.Count > 2) return false;
                step = Affine2D.Translate(args[0], args.Count == 2 ? args[1] : 0.0);
            }
            else if (string.Equals(fn, "scale", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count < 1 || args.Count > 2) return false;
                step = Affine2D.Scale(args[0], args.Count == 2 ? args[1] : args[0]);
            }
            else if (string.Equals(fn, "rotate", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count == 1)
                {
                    step = Affine2D.Rotate(args[0]);
                }
                else if (args.Count == 3)
                {
                    var t1 = Affine2D.Translate(args[1], args[2]);
                    var r = Affine2D.Rotate(args[0]);
                    var t2 = Affine2D.Translate(-args[1], -args[2]);
                    step = Affine2D.Multiply(Affine2D.Multiply(t1, r), t2);
                }
                else
                {
                    return false;
                }
            }
            else if (string.Equals(fn, "matrix", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count != 6) return false;
                step = new Affine2D(args[0], args[1], args[2], args[3], args[4], args[5]);
            }
            else if (string.Equals(fn, "skewX", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count != 1) return false;
                step = Affine2D.SkewX(args[0]);
            }
            else if (string.Equals(fn, "skewY", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count != 1) return false;
                step = Affine2D.SkewY(args[0]);
            }
            else
            {
                return false;
            }

            matrix = Affine2D.Multiply(matrix, step);
            parsedAny = true;
        }

        return parsedAny;
    }

    // =========================================================================
    // Color & Scalar Helpers (ColorRgba.Packed = 0xAARRGGBB)
    // =========================================================================

    private static bool TryParsePaint(
        string raw,
        out bool hasPaint,
        out uint packedArgb,
        out bool useCurrentColor,
        out bool isPaintServer)
    {
        hasPaint = false;
        packedArgb = 0u;
        useCurrentColor = false;
        isPaintServer = false;

        var s = raw.Trim();
        if (s.Length == 0) return false;

        if (string.Equals(s, "none", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "transparent", StringComparison.OrdinalIgnoreCase))
        {
            hasPaint = false;
            return true;
        }

        if (string.Equals(s, "currentColor", StringComparison.OrdinalIgnoreCase))
        {
            hasPaint = true;
            useCurrentColor = true;
            return true;
        }

        if (s.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            isPaintServer = true;
            return false;
        }

        if (CssValueParser.TryParseColor(s, out var r, out var g, out var b, out var a)
            || TryParseExtendedSvgNamedColor(s, out r, out g, out b, out a))
        {
            if (a == 0)
            {
                hasPaint = false;
                return true;
            }
            hasPaint = true;
            packedArgb = PackArgb(r, g, b, a);
            return true;
        }

        return false;
    }

    private static uint PackArgb(byte r, byte g, byte b, byte a)
        => ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;

    private static uint ApplyAlphaMultiplier(uint argb, float multiplier)
    {
        if (multiplier >= 1f) return argb;
        var origA = (argb >> 24) & 0xFFu;
        var scaled = (int)Math.Round(origA * Clamp01(multiplier), MidpointRounding.AwayFromZero);
        if (scaled < 0) scaled = 0;
        else if (scaled > 255) scaled = 255;
        return ((uint)scaled << 24) | (argb & 0x00FFFFFFu);
    }

    private static bool TryParseExtendedSvgNamedColor(string name, out byte r, out byte g, out byte b, out byte a)
    {
        a = 255;
        switch (name.ToLowerInvariant())
        {
            case "aliceblue": r = 240; g = 248; b = 255; return true;
            case "antiquewhite": r = 250; g = 235; b = 215; return true;
            case "aquamarine": r = 127; g = 255; b = 212; return true;
            case "azure": r = 240; g = 255; b = 255; return true;
            case "beige": r = 245; g = 245; b = 220; return true;
            case "bisque": r = 255; g = 228; b = 196; return true;
            case "blanchedalmond": r = 255; g = 235; b = 205; return true;
            case "blueviolet": r = 138; g = 43; b = 226; return true;
            case "brown": r = 165; g = 42; b = 42; return true;
            case "burlywood": r = 222; g = 184; b = 135; return true;
            case "cadetblue": r = 95; g = 158; b = 160; return true;
            case "chartreuse": r = 127; g = 255; b = 0; return true;
            case "chocolate": r = 210; g = 105; b = 30; return true;
            case "coral": r = 255; g = 127; b = 80; return true;
            case "cornflowerblue": r = 100; g = 149; b = 237; return true;
            case "cornsilk": r = 255; g = 248; b = 220; return true;
            case "crimson": r = 220; g = 20; b = 60; return true;
            case "darkblue": r = 0; g = 0; b = 139; return true;
            case "darkcyan": r = 0; g = 139; b = 139; return true;
            case "darkgoldenrod": r = 184; g = 134; b = 11; return true;
            case "darkgray":
            case "darkgrey": r = 169; g = 169; b = 169; return true;
            case "darkgreen": r = 0; g = 100; b = 0; return true;
            case "darkkhaki": r = 189; g = 183; b = 107; return true;
            case "darkmagenta": r = 139; g = 0; b = 139; return true;
            case "darkolivegreen": r = 85; g = 107; b = 47; return true;
            case "darkorange": r = 255; g = 140; b = 0; return true;
            case "darkorchid": r = 153; g = 50; b = 204; return true;
            case "darkred": r = 139; g = 0; b = 0; return true;
            case "darksalmon": r = 233; g = 150; b = 122; return true;
            case "darkseagreen": r = 143; g = 188; b = 143; return true;
            case "darkslateblue": r = 72; g = 61; b = 139; return true;
            case "darkslategray":
            case "darkslategrey": r = 47; g = 79; b = 79; return true;
            case "darkturquoise": r = 0; g = 206; b = 209; return true;
            case "darkviolet": r = 148; g = 0; b = 211; return true;
            case "deeppink": r = 255; g = 20; b = 147; return true;
            case "deepskyblue": r = 0; g = 191; b = 255; return true;
            case "dimgray":
            case "dimgrey": r = 105; g = 105; b = 105; return true;
            case "dodgerblue": r = 30; g = 144; b = 255; return true;
            case "firebrick": r = 178; g = 34; b = 34; return true;
            case "floralwhite": r = 255; g = 250; b = 240; return true;
            case "forestgreen": r = 34; g = 139; b = 34; return true;
            case "gainsboro": r = 220; g = 220; b = 220; return true;
            case "ghostwhite": r = 248; g = 248; b = 255; return true;
            case "gold": r = 255; g = 215; b = 0; return true;
            case "goldenrod": r = 218; g = 165; b = 32; return true;
            case "greenyellow": r = 173; g = 255; b = 47; return true;
            case "honeydew": r = 240; g = 255; b = 240; return true;
            case "hotpink": r = 255; g = 105; b = 180; return true;
            case "indianred": r = 205; g = 92; b = 92; return true;
            case "indigo": r = 75; g = 0; b = 130; return true;
            case "ivory": r = 255; g = 255; b = 240; return true;
            case "khaki": r = 240; g = 230; b = 140; return true;
            case "lavender": r = 230; g = 230; b = 250; return true;
            case "lavenderblush": r = 255; g = 240; b = 245; return true;
            case "lawngreen": r = 124; g = 252; b = 0; return true;
            case "lemonchiffon": r = 255; g = 250; b = 205; return true;
            case "lightblue": r = 173; g = 216; b = 230; return true;
            case "lightcoral": r = 240; g = 128; b = 128; return true;
            case "lightcyan": r = 224; g = 255; b = 255; return true;
            case "lightgoldenrodyellow": r = 250; g = 250; b = 210; return true;
            case "lightgray":
            case "lightgrey": r = 211; g = 211; b = 211; return true;
            case "lightgreen": r = 144; g = 238; b = 144; return true;
            case "lightpink": r = 255; g = 182; b = 193; return true;
            case "lightsalmon": r = 255; g = 160; b = 122; return true;
            case "lightseagreen": r = 32; g = 178; b = 170; return true;
            case "lightskyblue": r = 135; g = 206; b = 250; return true;
            case "lightslategray":
            case "lightslategrey": r = 119; g = 136; b = 153; return true;
            case "lightsteelblue": r = 176; g = 196; b = 222; return true;
            case "lightyellow": r = 255; g = 255; b = 224; return true;
            case "limegreen": r = 50; g = 205; b = 50; return true;
            case "linen": r = 250; g = 240; b = 230; return true;
            case "mediumaquamarine": r = 102; g = 205; b = 170; return true;
            case "mediumblue": r = 0; g = 0; b = 205; return true;
            case "mediumorchid": r = 186; g = 85; b = 211; return true;
            case "mediumpurple": r = 147; g = 112; b = 219; return true;
            case "mediumseagreen": r = 60; g = 179; b = 113; return true;
            case "mediumslateblue": r = 123; g = 104; b = 238; return true;
            case "mediumspringgreen": r = 0; g = 250; b = 154; return true;
            case "mediumturquoise": r = 72; g = 209; b = 204; return true;
            case "mediumvioletred": r = 199; g = 21; b = 133; return true;
            case "midnightblue": r = 25; g = 25; b = 112; return true;
            case "mintcream": r = 245; g = 255; b = 250; return true;
            case "mistyrose": r = 255; g = 228; b = 225; return true;
            case "moccasin": r = 255; g = 228; b = 181; return true;
            case "navajowhite": r = 255; g = 222; b = 173; return true;
            case "oldlace": r = 253; g = 245; b = 230; return true;
            case "olivedrab": r = 107; g = 142; b = 35; return true;
            case "orangered": r = 255; g = 69; b = 0; return true;
            case "orchid": r = 218; g = 112; b = 214; return true;
            case "palegoldenrod": r = 238; g = 232; b = 170; return true;
            case "palegreen": r = 152; g = 251; b = 152; return true;
            case "paleturquoise": r = 175; g = 238; b = 238; return true;
            case "palevioletred": r = 219; g = 112; b = 147; return true;
            case "papayawhip": r = 255; g = 239; b = 213; return true;
            case "peachpuff": r = 255; g = 218; b = 185; return true;
            case "peru": r = 205; g = 133; b = 63; return true;
            case "pink": r = 255; g = 192; b = 203; return true;
            case "plum": r = 221; g = 160; b = 221; return true;
            case "powderblue": r = 176; g = 224; b = 230; return true;
            case "rebeccapurple": r = 102; g = 51; b = 153; return true;
            case "rosybrown": r = 188; g = 143; b = 143; return true;
            case "royalblue": r = 65; g = 105; b = 225; return true;
            case "saddlebrown": r = 139; g = 69; b = 19; return true;
            case "salmon": r = 250; g = 128; b = 114; return true;
            case "sandybrown": r = 244; g = 164; b = 96; return true;
            case "seagreen": r = 46; g = 139; b = 87; return true;
            case "seashell": r = 255; g = 245; b = 238; return true;
            case "sienna": r = 160; g = 82; b = 45; return true;
            case "skyblue": r = 135; g = 206; b = 235; return true;
            case "slateblue": r = 106; g = 90; b = 205; return true;
            case "slategray":
            case "slategrey": r = 112; g = 128; b = 144; return true;
            case "snow": r = 255; g = 250; b = 250; return true;
            case "springgreen": r = 0; g = 255; b = 127; return true;
            case "steelblue": r = 70; g = 130; b = 180; return true;
            case "tan": r = 210; g = 180; b = 140; return true;
            case "thistle": r = 216; g = 191; b = 216; return true;
            case "tomato": r = 255; g = 99; b = 71; return true;
            case "turquoise": r = 64; g = 224; b = 208; return true;
            case "violet": r = 238; g = 130; b = 238; return true;
            case "wheat": r = 245; g = 222; b = 179; return true;
            case "whitesmoke": r = 245; g = 245; b = 245; return true;
            case "yellowgreen": r = 154; g = 205; b = 50; return true;
            default:
                r = g = b = a = 0;
                return false;
        }
    }

    private static bool TryParseAlphaNumber(string raw, out float value)
    {
        value = 1f;
        var s = raw.Trim();
        if (s.Length == 0) return false;

        if (s.EndsWith('%'))
        {
            if (float.TryParse(s.Substring(0, s.Length - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct)
                && IsFinite(pct))
            {
                value = Clamp01(pct * 0.01f);
                return true;
            }
            return false;
        }

        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && IsFinite(f))
        {
            value = Clamp01(f);
            return true;
        }

        return false;
    }

    private static bool TryParseSvgLength(string raw, out double value)
    {
        value = 0.0;
        var s = raw.Trim();
        if (s.Length == 0) return false;

        var multiplier = 1.0;
        if (s.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(0, s.Length - 2).Trim();
        }
        else if (s.EndsWith("pt", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(0, s.Length - 2).Trim();
            multiplier = 96.0 / 72.0;
        }
        else if (s.EndsWith("pc", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(0, s.Length - 2).Trim();
            multiplier = 16.0;
        }
        else if (s.EndsWith("in", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(0, s.Length - 2).Trim();
            multiplier = 96.0;
        }
        else if (s.EndsWith("cm", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(0, s.Length - 2).Trim();
            multiplier = 96.0 / 2.54;
        }
        else if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(0, s.Length - 2).Trim();
            multiplier = 96.0 / 25.4;
        }
        else if (s.EndsWith('%'))
        {
            return false;
        }

        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && IsFinite(parsed))
        {
            value = parsed * multiplier;
            return true;
        }

        return false;
    }

    private static bool TryParseNumberList(string text, List<double> list)
    {
        list.Clear();
        var pos = 0;
        while (pos < text.Length)
        {
            SkipWsAndCommas(text, ref pos);
            if (pos >= text.Length) break;
            if (!TryReadPathNumber(text, ref pos, out var num))
            {
                return false;
            }
            list.Add(num);
        }
        return true;
    }

    private static void SkipWsAndCommas(string s, ref int pos)
    {
        while (pos < s.Length)
        {
            var c = s[pos];
            if (c == ',' || char.IsWhiteSpace(c)) pos++;
            else break;
        }
    }

    private static bool IsPathCommandChar(char c)
        => c == 'M' || c == 'm' || c == 'L' || c == 'l' || c == 'H' || c == 'h' ||
           c == 'V' || c == 'v' || c == 'C' || c == 'c' || c == 'S' || c == 's' ||
           c == 'Q' || c == 'q' || c == 'T' || c == 't' || c == 'A' || c == 'a' ||
           c == 'Z' || c == 'z';

    private static bool TryReadArcFlag(string s, ref int pos, out bool flag)
    {
        flag = false;
        SkipWsAndCommas(s, ref pos);
        if (pos >= s.Length) return false;
        var c = s[pos];
        if (c == '0')
        {
            pos++;
            flag = false;
            return true;
        }
        if (c == '1')
        {
            pos++;
            flag = true;
            return true;
        }
        return false;
    }

    private static bool TryReadPathNumber(string s, ref int pos, out double value)
    {
        value = 0.0;
        SkipWsAndCommas(s, ref pos);
        if (pos >= s.Length) return false;

        var start = pos;
        if (s[pos] == '+' || s[pos] == '-') pos++;

        var hasInt = false;
        while (pos < s.Length && IsAsciiDigit(s[pos]))
        {
            hasInt = true;
            pos++;
        }

        var hasFrac = false;
        if (pos < s.Length && s[pos] == '.')
        {
            pos++;
            while (pos < s.Length && IsAsciiDigit(s[pos]))
            {
                hasFrac = true;
                pos++;
            }
        }

        if (!hasInt && !hasFrac)
        {
            pos = start;
            return false;
        }

        if (pos < s.Length && (s[pos] == 'e' || s[pos] == 'E'))
        {
            var expSave = pos;
            pos++;
            if (pos < s.Length && (s[pos] == '+' || s[pos] == '-')) pos++;
            var hasExp = false;
            while (pos < s.Length && IsAsciiDigit(s[pos]))
            {
                hasExp = true;
                pos++;
            }
            if (!hasExp) pos = expSave;
        }

        var token = s.Substring(start, pos - start);
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && IsFinite(value))
        {
            return true;
        }

        pos = start;
        return false;
    }

    private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

    private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

    private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    private static float Clamp01(float v)
    {
        if (float.IsNaN(v) || v <= 0f) return 0f;
        if (v >= 1f) return 1f;
        return v;
    }

    // =========================================================================
    // Pure-C# Streaming XML Element & Attribute Scanner (Zero External Dependencies)
    // =========================================================================

    private enum SvgXmlNodeKind : byte
    {
        None = 0,
        StartElement = 1,
        EndElement = 2,
        Error = 3
    }

    private readonly struct OpenTagInfo
    {
        public string FullName { get; }
        public int Line { get; }
        public int Column { get; }

        public OpenTagInfo(string fullName, int line, int column)
        {
            FullName = fullName;
            Line = line;
            Column = column;
        }
    }

    private struct SvgXmlScanner
    {
        private const int MaxElementDepth = 512;
        private const int MaxEntityReferenceLength = 64;

        private readonly string _source;
        private readonly int _length;
        private readonly Stack<OpenTagInfo> _openTags;
        private readonly HashSet<string> _seenAttributes;
        private readonly StringBuilder _valueBuffer;
        private int _pos;
        private int _line;
        private int _column;
        private bool _rootClosed;

        public SvgXmlNodeKind NodeKind { get; private set; }
        public string LocalName { get; private set; }
        public bool IsEmptyElement { get; private set; }
        public int NodeLine { get; private set; }
        public int NodeColumn { get; private set; }

        public bool HasError { get; private set; }
        public string ErrorMessage { get; private set; }
        public int ErrorLine { get; private set; }
        public int ErrorColumn { get; private set; }

        public SvgXmlScanner(string source)
        {
            _source = source;
            _length = source.Length;
            _openTags = new Stack<OpenTagInfo>(16);
            _seenAttributes = new HashSet<string>(StringComparer.Ordinal);
            _valueBuffer = new StringBuilder(64);
            _pos = 0;
            _line = 1;
            _column = 1;
            _rootClosed = false;

            NodeKind = SvgXmlNodeKind.None;
            LocalName = string.Empty;
            IsEmptyElement = false;
            NodeLine = 1;
            NodeColumn = 1;

            HasError = false;
            ErrorMessage = string.Empty;
            ErrorLine = 1;
            ErrorColumn = 1;
        }

        public bool ReadNext(Dictionary<string, string> attrs)
        {
            if (HasError)
            {
                return false;
            }

            while (_pos < _length)
            {
                if (_source[_pos] != '<')
                {
                    if (!SkipTextUntilTag())
                    {
                        return false;
                    }

                    if (_pos >= _length)
                    {
                        break;
                    }
                }

                var tagStartPos = _pos;
                var tagStartLine = _line;
                var tagStartCol = _column;
                _pos++;
                _column++;

                if (_pos >= _length)
                {
                    return Fail(tagStartLine, tagStartCol, "Malformed SVG XML: unexpected end of file after '<'.");
                }

                var next = _source[_pos];
                if (next == '/')
                {
                    _pos++;
                    _column++;
                    return ReadEndTag();
                }

                if (next == '!')
                {
                    _pos++;
                    _column++;
                    if (!SkipBangConstruct(tagStartLine, tagStartCol))
                    {
                        return false;
                    }
                    continue;
                }

                if (next == '?')
                {
                    _pos++;
                    _column++;
                    if (!SkipProcessingInstruction(tagStartPos, tagStartLine, tagStartCol))
                    {
                        return false;
                    }
                    continue;
                }

                return ReadStartTag(tagStartLine, tagStartCol, attrs);
            }

            if (_openTags.Count > 0)
            {
                var unclosed = _openTags.Peek();
                return Fail(
                    _line,
                    _column,
                    $"Malformed SVG XML: unclosed element '<{unclosed.FullName}>' opened at line {unclosed.Line}, column {unclosed.Column}.");
            }

            NodeKind = SvgXmlNodeKind.None;
            LocalName = string.Empty;
            IsEmptyElement = false;
            return false;
        }

        private bool ReadStartTag(int tagStartLine, int tagStartCol, Dictionary<string, string> attrs)
        {
            if (_rootClosed)
            {
                return Fail(tagStartLine, tagStartCol, "Malformed SVG XML: multiple root elements are not allowed.");
            }

            var nameLine = _line;
            var nameCol = _column;
            if (!TryReadQName(out var fullName, out _, out var localName))
            {
                return false;
            }

            attrs.Clear();
            _seenAttributes.Clear();

            var isEmpty = false;
            while (true)
            {
                var hadWhitespace = SkipXmlWhitespace();
                if (_pos >= _length)
                {
                    return Fail(_line, _column, $"Malformed SVG XML: unexpected end of file inside start tag '<{fullName}>'.");
                }

                var ch = _source[_pos];
                if (ch == '>')
                {
                    _pos++;
                    _column++;
                    break;
                }

                if (ch == '/')
                {
                    _pos++;
                    _column++;
                    if (_pos >= _length || _source[_pos] != '>')
                    {
                        return Fail(_line, _column, $"Malformed SVG XML: expected '>' after '/' in self-closing tag '<{fullName}>'.");
                    }
                    _pos++;
                    _column++;
                    isEmpty = true;
                    break;
                }

                if (ch == '<')
                {
                    return Fail(_line, _column, $"Malformed SVG XML: unexpected '<' inside start tag '<{fullName}>' (missing '>').");
                }

                if (!hadWhitespace)
                {
                    return Fail(_line, _column, $"Malformed SVG XML: expected whitespace before attribute in tag '<{fullName}>'.");
                }

                var attrLine = _line;
                var attrCol = _column;
                if (!TryReadQName(out var attrFullName, out var attrPrefix, out var attrLocalName))
                {
                    return false;
                }

                if (!_seenAttributes.Add(attrFullName))
                {
                    return Fail(attrLine, attrCol, $"Malformed SVG XML: duplicate attribute '{attrFullName}' on element '<{fullName}>'.");
                }

                SkipXmlWhitespace();
                if (_pos >= _length || _source[_pos] != '=')
                {
                    return Fail(_line, _column, $"Malformed SVG XML: expected '=' after attribute '{attrFullName}' on element '<{fullName}>'.");
                }
                _pos++;
                _column++;

                SkipXmlWhitespace();
                if (_pos >= _length || (_source[_pos] != '"' && _source[_pos] != '\''))
                {
                    return Fail(_line, _column, $"Malformed SVG XML: expected quoted attribute value for '{attrFullName}' on element '<{fullName}>'.");
                }

                var quoteChar = _source[_pos];
                var valLine = _line;
                var valCol = _column;
                _pos++;
                _column++;

                if (!TryReadAttributeValue(attrFullName, quoteChar, valLine, valCol, out var attrValue))
                {
                    return false;
                }

                // Skip XML namespace declarations (xmlns / xmlns:*)
                if (string.Equals(attrPrefix, "xmlns", StringComparison.Ordinal)
                    || string.Equals(attrFullName, "xmlns", StringComparison.Ordinal))
                {
                    continue;
                }

                attrs[attrLocalName] = attrValue;
            }

            if (!isEmpty)
            {
                if (_openTags.Count >= MaxElementDepth)
                {
                    return Fail(nameLine, nameCol, $"Malformed SVG XML: maximum element nesting depth ({MaxElementDepth}) exceeded.");
                }
                _openTags.Push(new OpenTagInfo(fullName, nameLine, nameCol));
            }
            else if (_openTags.Count == 0)
            {
                _rootClosed = true;
            }

            NodeKind = SvgXmlNodeKind.StartElement;
            LocalName = localName;
            IsEmptyElement = isEmpty;
            NodeLine = nameLine;
            NodeColumn = nameCol;
            return true;
        }

        private bool ReadEndTag()
        {
            var nameLine = _line;
            var nameCol = _column;
            if (!TryReadQName(out var endFullName, out _, out var endLocalName))
            {
                return false;
            }

            SkipXmlWhitespace();
            if (_pos >= _length || _source[_pos] != '>')
            {
                return Fail(_line, _column, $"Malformed SVG XML: expected '>' to close tag '</{endFullName}>'.");
            }
            _pos++;
            _column++;

            if (_openTags.Count == 0)
            {
                return Fail(nameLine, nameCol, $"Malformed SVG XML: unexpected closing tag '</{endFullName}>'.");
            }

            var openTag = _openTags.Pop();
            if (!string.Equals(openTag.FullName, endFullName, StringComparison.Ordinal))
            {
                return Fail(
                    nameLine,
                    nameCol,
                    $"Malformed SVG XML: mismatched closing tag '</{endFullName}>', expected '</{openTag.FullName}>'.");
            }

            if (_openTags.Count == 0)
            {
                _rootClosed = true;
            }

            NodeKind = SvgXmlNodeKind.EndElement;
            LocalName = endLocalName;
            IsEmptyElement = false;
            NodeLine = nameLine;
            NodeColumn = nameCol;
            return true;
        }

        private bool SkipBangConstruct(int startLine, int startCol)
        {
            if (StartsWithOrdinal("--"))
            {
                _pos += 2;
                _column += 2;
                return SkipComment(startLine, startCol);
            }

            if (StartsWithOrdinal("[CDATA["))
            {
                _pos += 7;
                _column += 7;
                return SkipCData(startLine, startCol);
            }

            if (StartsWithAsciiIgnoreCase("DOCTYPE") || StartsWithAsciiIgnoreCase("ENTITY"))
            {
                return Fail(
                    startLine,
                    startCol,
                    "Malformed SVG XML: DTD and XXE declarations ('<!DOCTYPE' / '<!ENTITY') are prohibited.");
            }

            return Fail(
                startLine,
                startCol,
                "Malformed SVG XML: DTD and declaration constructs ('<!...') are prohibited.");
        }

        private bool SkipComment(int startLine, int startCol)
        {
            while (_pos < _length)
            {
                if (_source[_pos] == '-' && _pos + 1 < _length && _source[_pos + 1] == '-')
                {
                    if (_pos + 2 >= _length)
                    {
                        return Fail(startLine, startCol, "Malformed SVG XML: unclosed XML comment.");
                    }

                    if (_source[_pos + 2] == '>')
                    {
                        _pos += 3;
                        _column += 3;
                        return true;
                    }

                    return Fail(_line, _column, "Malformed SVG XML: '--' is not allowed inside an XML comment.");
                }

                var charLine = _line;
                var charCol = _column;
                var consumed = ConsumeChar();
                if (IsIllegalXmlChar(consumed))
                {
                    return Fail(charLine, charCol, "Malformed SVG XML: illegal XML control character in comment.");
                }
            }

            return Fail(startLine, startCol, "Malformed SVG XML: unclosed XML comment.");
        }

        private bool SkipCData(int startLine, int startCol)
        {
            if (_openTags.Count == 0)
            {
                return Fail(startLine, startCol, "Malformed SVG XML: CDATA section is not allowed outside the root element.");
            }

            while (_pos < _length)
            {
                if (_source[_pos] == ']'
                    && _pos + 2 < _length
                    && _source[_pos + 1] == ']'
                    && _source[_pos + 2] == '>')
                {
                    _pos += 3;
                    _column += 3;
                    return true;
                }

                var charLine = _line;
                var charCol = _column;
                var consumed = ConsumeChar();
                if (IsIllegalXmlChar(consumed))
                {
                    return Fail(charLine, charCol, "Malformed SVG XML: illegal XML control character in CDATA section.");
                }
            }

            return Fail(startLine, startCol, "Malformed SVG XML: unclosed CDATA section.");
        }

        private bool SkipProcessingInstruction(int piStartPos, int piLine, int piCol)
        {
            var targetLine = _line;
            var targetCol = _column;
            if (!TryReadQName(out var target, out var prefix, out _))
            {
                return false;
            }

            if (prefix.Length > 0)
            {
                return Fail(targetLine, targetCol, $"Malformed SVG XML: processing instruction target '{target}' cannot contain ':'.");
            }

            if (string.Equals(target, "xml", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(target, "xml", StringComparison.Ordinal) && piStartPos == 0)
                {
                    return SkipXmlDeclarationBody(piLine, piCol);
                }

                if (piStartPos != 0)
                {
                    return Fail(piLine, piCol, "Malformed SVG XML: XML declaration '<?xml ...?>' is only allowed at the start of the document.");
                }

                return Fail(piLine, piCol, $"Malformed SVG XML: invalid processing instruction target '{target}'; 'xml' declaration must be lowercase.");
            }

            if (_pos + 1 < _length && _source[_pos] == '?' && _source[_pos + 1] == '>')
            {
                _pos += 2;
                _column += 2;
                return true;
            }

            if (!SkipXmlWhitespace())
            {
                return Fail(_line, _column, $"Malformed SVG XML: expected whitespace or '?>' after processing instruction target '{target}'.");
            }

            while (_pos < _length)
            {
                if (_source[_pos] == '?' && _pos + 1 < _length && _source[_pos + 1] == '>')
                {
                    _pos += 2;
                    _column += 2;
                    return true;
                }

                var charLine = _line;
                var charCol = _column;
                var consumed = ConsumeChar();
                if (IsIllegalXmlChar(consumed))
                {
                    return Fail(charLine, charCol, "Malformed SVG XML: illegal XML control character in processing instruction.");
                }
            }

            return Fail(piLine, piCol, "Malformed SVG XML: unclosed processing instruction.");
        }

        private bool SkipXmlDeclarationBody(int declLine, int declCol)
        {
            var hasVersion = false;
            var hasEncoding = false;
            var hasStandalone = false;

            while (true)
            {
                var hadWhitespace = SkipXmlWhitespace();
                if (_pos >= _length)
                {
                    return Fail(declLine, declCol, "Malformed SVG XML: unclosed XML declaration.");
                }

                if (_source[_pos] == '?' && _pos + 1 < _length && _source[_pos + 1] == '>')
                {
                    _pos += 2;
                    _column += 2;
                    if (!hasVersion)
                    {
                        return Fail(declLine, declCol, "Malformed SVG XML: XML declaration is missing required 'version' attribute.");
                    }
                    return true;
                }

                if (!hadWhitespace)
                {
                    return Fail(_line, _column, "Malformed SVG XML: expected whitespace inside XML declaration.");
                }

                var attrLine = _line;
                var attrCol = _column;
                if (!TryReadQName(out var attrName, out _, out _))
                {
                    return false;
                }

                if (string.Equals(attrName, "version", StringComparison.Ordinal))
                {
                    if (hasVersion)
                    {
                        return Fail(attrLine, attrCol, "Malformed SVG XML: duplicate 'version' attribute in XML declaration.");
                    }
                    hasVersion = true;
                }
                else if (string.Equals(attrName, "encoding", StringComparison.Ordinal))
                {
                    if (hasEncoding)
                    {
                        return Fail(attrLine, attrCol, "Malformed SVG XML: duplicate 'encoding' attribute in XML declaration.");
                    }
                    hasEncoding = true;
                }
                else if (string.Equals(attrName, "standalone", StringComparison.Ordinal))
                {
                    if (hasStandalone)
                    {
                        return Fail(attrLine, attrCol, "Malformed SVG XML: duplicate 'standalone' attribute in XML declaration.");
                    }
                    hasStandalone = true;
                }
                else
                {
                    return Fail(attrLine, attrCol, $"Malformed SVG XML: unexpected attribute '{attrName}' in XML declaration.");
                }

                SkipXmlWhitespace();
                if (_pos >= _length || _source[_pos] != '=')
                {
                    return Fail(_line, _column, $"Malformed SVG XML: expected '=' after '{attrName}' in XML declaration.");
                }
                _pos++;
                _column++;

                SkipXmlWhitespace();
                if (_pos >= _length || (_source[_pos] != '"' && _source[_pos] != '\''))
                {
                    return Fail(_line, _column, $"Malformed SVG XML: expected quoted value for '{attrName}' in XML declaration.");
                }

                var quote = _source[_pos];
                var valLine = _line;
                var valCol = _column;
                _pos++;
                _column++;

                var valStart = _pos;
                var closed = false;
                while (_pos < _length)
                {
                    var ch = _source[_pos];
                    if (ch == quote)
                    {
                        var valLen = _pos - valStart;
                        _pos++;
                        _column++;
                        if (valLen == 0)
                        {
                            return Fail(valLine, valCol, $"Malformed SVG XML: empty value for '{attrName}' in XML declaration.");
                        }
                        closed = true;
                        break;
                    }

                    if (ch == '<')
                    {
                        return Fail(_line, _column, $"Malformed SVG XML: unexpected '<' in XML declaration '{attrName}' value.");
                    }

                    var charLine = _line;
                    var charCol = _column;
                    var consumed = ConsumeChar();
                    if (IsIllegalXmlChar(consumed))
                    {
                        return Fail(charLine, charCol, "Malformed SVG XML: illegal XML control character in XML declaration.");
                    }
                }

                if (!closed)
                {
                    return Fail(valLine, valCol, $"Malformed SVG XML: unclosed value for '{attrName}' in XML declaration.");
                }
            }
        }

        private bool SkipTextUntilTag()
        {
            if (_openTags.Count == 0)
            {
                while (_pos < _length && _source[_pos] != '<')
                {
                    if (!IsXmlWhitespace(_source[_pos]))
                    {
                        return Fail(
                            _line,
                            _column,
                            _rootClosed
                                ? "Malformed SVG XML: unexpected content after root element."
                                : "Malformed SVG XML: unexpected character data before root element.");
                    }
                    ConsumeChar();
                }
                return true;
            }

            while (_pos < _length && _source[_pos] != '<')
            {
                var ch = _source[_pos];
                if (ch == '&')
                {
                    if (!TryReadEntityReference(appendToBuffer: false))
                    {
                        return false;
                    }
                    continue;
                }

                if (ch == ']' && StartsWithOrdinal("]]>"))
                {
                    return Fail(_line, _column, "Malformed SVG XML: ']]>' is not allowed in character data.");
                }

                var charLine = _line;
                var charCol = _column;
                var consumed = ConsumeChar();
                if (IsIllegalXmlChar(consumed))
                {
                    return Fail(charLine, charCol, "Malformed SVG XML: illegal XML control character in text content.");
                }
            }

            return true;
        }

        private bool TryReadAttributeValue(
            string attrFullName,
            char quoteChar,
            int valLine,
            int valCol,
            out string value)
        {
            _valueBuffer.Length = 0;

            while (_pos < _length)
            {
                var ch = _source[_pos];
                if (ch == quoteChar)
                {
                    _pos++;
                    _column++;
                    value = _valueBuffer.ToString();
                    return true;
                }

                if (ch == '<')
                {
                    value = string.Empty;
                    return Fail(_line, _column, $"Malformed SVG XML: '<' is not allowed inside attribute '{attrFullName}'.");
                }

                if (ch == '&')
                {
                    if (!TryReadEntityReference(appendToBuffer: true))
                    {
                        value = string.Empty;
                        return false;
                    }
                    continue;
                }

                var charLine = _line;
                var charCol = _column;
                var consumed = ConsumeChar();
                if (IsIllegalXmlChar(consumed))
                {
                    value = string.Empty;
                    return Fail(charLine, charCol, $"Malformed SVG XML: illegal XML control character in attribute '{attrFullName}'.");
                }

                // XML 1.0 §3.3.3: normalize literal whitespace (#x9, #xA, #xD) in attribute values to #x20.
                _valueBuffer.Append(consumed == '\n' || consumed == '\t' ? ' ' : consumed);
            }

            value = string.Empty;
            return Fail(valLine, valCol, $"Malformed SVG XML: unclosed attribute value for '{attrFullName}'.");
        }

        private bool TryReadEntityReference(bool appendToBuffer)
        {
            var ampLine = _line;
            var ampCol = _column;
            _pos++;
            _column++;

            var contentStart = _pos;
            var scanned = 0;
            while (_pos < _length)
            {
                var ch = _source[_pos];
                if (ch == ';')
                {
                    var contentLen = _pos - contentStart;
                    _pos++;
                    _column++;
                    return DecodeEntityReference(contentStart, contentLen, ampLine, ampCol, appendToBuffer);
                }

                if (IsXmlWhitespace(ch) || ch == '<' || ch == '&' || ch == '"' || ch == '\'' || scanned >= MaxEntityReferenceLength)
                {
                    return Fail(ampLine, ampCol, "Malformed SVG XML: unterminated or invalid entity reference.");
                }

                _pos++;
                _column++;
                scanned++;
            }

            return Fail(ampLine, ampCol, "Malformed SVG XML: unterminated entity reference.");
        }

        private bool DecodeEntityReference(
            int contentStart,
            int contentLen,
            int ampLine,
            int ampCol,
            bool appendToBuffer)
        {
            if (contentLen == 0)
            {
                return Fail(ampLine, ampCol, "Malformed SVG XML: empty entity reference '&;'.");
            }

            if (_source[contentStart] == '#')
            {
                var codePoint = 0;
                if (contentLen >= 2 && _source[contentStart + 1] == 'x')
                {
                    if (contentLen < 3)
                    {
                        return Fail(ampLine, ampCol, "Malformed SVG XML: incomplete hexadecimal character reference.");
                    }

                    for (var i = contentStart + 2; i < contentStart + contentLen; i++)
                    {
                        var nibble = HexDigitValue(_source[i]);
                        if (nibble < 0)
                        {
                            return Fail(ampLine, ampCol, $"Malformed SVG XML: invalid hexadecimal character reference '&{_source.Substring(contentStart, contentLen)};'.");
                        }
                        codePoint = (codePoint << 4) | nibble;
                        if (codePoint > 0x10FFFF)
                        {
                            return Fail(ampLine, ampCol, $"Malformed SVG XML: character reference out of range '&{_source.Substring(contentStart, contentLen)};'.");
                        }
                    }
                }
                else
                {
                    if (contentLen < 2)
                    {
                        return Fail(ampLine, ampCol, "Malformed SVG XML: incomplete decimal character reference.");
                    }

                    for (var i = contentStart + 1; i < contentStart + contentLen; i++)
                    {
                        var ch = _source[i];
                        if (ch < '0' || ch > '9')
                        {
                            return Fail(ampLine, ampCol, $"Malformed SVG XML: invalid decimal character reference '&{_source.Substring(contentStart, contentLen)};'.");
                        }
                        codePoint = (codePoint * 10) + (ch - '0');
                        if (codePoint > 0x10FFFF)
                        {
                            return Fail(ampLine, ampCol, $"Malformed SVG XML: character reference out of range '&{_source.Substring(contentStart, contentLen)};'.");
                        }
                    }
                }

                var isValidCodePoint = codePoint == 0x09
                    || codePoint == 0x0A
                    || codePoint == 0x0D
                    || (codePoint >= 0x20 && codePoint <= 0xD7FF)
                    || (codePoint >= 0xE000 && codePoint <= 0xFFFD)
                    || (codePoint >= 0x10000 && codePoint <= 0x10FFFF);

                if (!isValidCodePoint)
                {
                    return Fail(ampLine, ampCol, $"Malformed SVG XML: illegal XML character reference '&{_source.Substring(contentStart, contentLen)};'.");
                }

                if (appendToBuffer)
                {
                    if (codePoint <= 0xFFFF)
                    {
                        _valueBuffer.Append((char)codePoint);
                    }
                    else
                    {
                        var u = codePoint - 0x10000;
                        _valueBuffer.Append((char)(0xD800 + (u >> 10)));
                        _valueBuffer.Append((char)(0xDC00 + (u & 0x3FF)));
                    }
                }

                return true;
            }

            char decoded;
            if (MatchesSlice(contentStart, contentLen, "lt"))
            {
                decoded = '<';
            }
            else if (MatchesSlice(contentStart, contentLen, "gt"))
            {
                decoded = '>';
            }
            else if (MatchesSlice(contentStart, contentLen, "amp"))
            {
                decoded = '&';
            }
            else if (MatchesSlice(contentStart, contentLen, "quot"))
            {
                decoded = '"';
            }
            else if (MatchesSlice(contentStart, contentLen, "apos"))
            {
                decoded = '\'';
            }
            else
            {
                return Fail(ampLine, ampCol, $"Malformed SVG XML: unknown or unsupported entity reference '&{_source.Substring(contentStart, contentLen)};'.");
            }

            if (appendToBuffer)
            {
                _valueBuffer.Append(decoded);
            }

            return true;
        }

        private bool TryReadQName(out string fullName, out string prefix, out string localName)
        {
            fullName = string.Empty;
            prefix = string.Empty;
            localName = string.Empty;

            if (_pos >= _length)
            {
                return Fail(_line, _column, "Malformed SVG XML: unexpected end of file while reading XML name.");
            }

            var startPos = _pos;
            var startLine = _line;
            var startCol = _column;
            var first = _source[_pos];

            if (first != ':' && IsXmlNameStartChar(first))
            {
                _pos++;
                _column++;
            }
            else if (IsXmlNameSurrogatePair(first, _pos + 1 < _length ? _source[_pos + 1] : '\0'))
            {
                _pos += 2;
                _column += 2;
            }
            else
            {
                return Fail(startLine, startCol, $"Malformed SVG XML: invalid start character '{first}' in XML name.");
            }

            var colonOffset = -1;
            while (_pos < _length)
            {
                var ch = _source[_pos];
                if (ch == ':')
                {
                    if (colonOffset >= 0)
                    {
                        return Fail(_line, _column, "Malformed SVG XML: multiple ':' characters are not allowed in a qualified name.");
                    }
                    colonOffset = _pos - startPos;
                    _pos++;
                    _column++;
                    continue;
                }

                if (IsXmlNameChar(ch))
                {
                    _pos++;
                    _column++;
                    continue;
                }

                if (IsXmlNameSurrogatePair(ch, _pos + 1 < _length ? _source[_pos + 1] : '\0'))
                {
                    _pos += 2;
                    _column += 2;
                    continue;
                }

                break;
            }

            var len = _pos - startPos;
            if (colonOffset == len - 1)
            {
                return Fail(startLine, startCol, $"Malformed SVG XML: qualified name '{_source.Substring(startPos, len)}' cannot end with ':'.");
            }

            if (colonOffset >= 0)
            {
                var localFirstPos = startPos + colonOffset + 1;
                var localFirst = _source[localFirstPos];
                if (!IsXmlNameStartChar(localFirst)
                    && !IsXmlNameSurrogatePair(localFirst, localFirstPos + 1 < _length ? _source[localFirstPos + 1] : '\0'))
                {
                    return Fail(startLine, startCol + colonOffset + 1, $"Malformed SVG XML: invalid local name start character '{localFirst}' after ':'.");
                }
            }

            fullName = _source.Substring(startPos, len);
            if (colonOffset >= 0)
            {
                prefix = _source.Substring(startPos, colonOffset);
                localName = _source.Substring(startPos + colonOffset + 1, len - colonOffset - 1);
            }
            else
            {
                prefix = string.Empty;
                localName = fullName;
            }

            return true;
        }

        private bool SkipXmlWhitespace()
        {
            var start = _pos;
            while (_pos < _length && IsXmlWhitespace(_source[_pos]))
            {
                ConsumeChar();
            }
            return _pos > start;
        }

        private char ConsumeChar()
        {
            var ch = _source[_pos++];
            if (ch == '\r')
            {
                if (_pos < _length && _source[_pos] == '\n')
                {
                    _pos++;
                }
                _line++;
                _column = 1;
                return '\n';
            }

            if (ch == '\n')
            {
                _line++;
                _column = 1;
                return '\n';
            }

            _column++;
            return ch;
        }

        private readonly bool StartsWithOrdinal(string literal)
        {
            if (_pos + literal.Length > _length)
            {
                return false;
            }

            for (var i = 0; i < literal.Length; i++)
            {
                if (_source[_pos + i] != literal[i])
                {
                    return false;
                }
            }

            return true;
        }

        private readonly bool StartsWithAsciiIgnoreCase(string asciiUpperLiteral)
        {
            if (_pos + asciiUpperLiteral.Length > _length)
            {
                return false;
            }

            for (var i = 0; i < asciiUpperLiteral.Length; i++)
            {
                var c = _source[_pos + i];
                if (c >= 'a' && c <= 'z')
                {
                    c = (char)(c - ('a' - 'A'));
                }
                if (c != asciiUpperLiteral[i])
                {
                    return false;
                }
            }

            return true;
        }

        private readonly bool MatchesSlice(int start, int length, string literal)
        {
            if (length != literal.Length)
            {
                return false;
            }

            for (var i = 0; i < length; i++)
            {
                if (_source[start + i] != literal[i])
                {
                    return false;
                }
            }

            return true;
        }

        private bool Fail(int line, int column, string message)
        {
            HasError = true;
            ErrorMessage = message;
            ErrorLine = line > 0 ? line : 1;
            ErrorColumn = column > 0 ? column : 1;
            NodeKind = SvgXmlNodeKind.Error;
            LocalName = string.Empty;
            IsEmptyElement = false;
            return false;
        }

        private static bool IsXmlWhitespace(char ch)
            => ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n';

        private static bool IsIllegalXmlChar(char ch)
        {
            if (ch < 0x20)
            {
                return ch != '\t' && ch != '\n' && ch != '\r';
            }
            return ch == '\uFFFE' || ch == '\uFFFF';
        }

        private static bool IsXmlNameSurrogatePair(char high, char low)
            => high >= 0xD800 && high <= 0xDB7F && char.IsLowSurrogate(low);

        private static bool IsXmlNameStartChar(char ch)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || ch == '_' || ch == ':')
            {
                return true;
            }
            if (ch < 0x80)
            {
                return false;
            }
            return (ch >= 0xC0 && ch <= 0xD6)
                || (ch >= 0xD8 && ch <= 0xF6)
                || (ch >= 0xF8 && ch <= 0x2FF)
                || (ch >= 0x370 && ch <= 0x37D)
                || (ch >= 0x37F && ch <= 0x1FFF)
                || (ch >= 0x200C && ch <= 0x200D)
                || (ch >= 0x2070 && ch <= 0x218F)
                || (ch >= 0x2C00 && ch <= 0x2FEF)
                || (ch >= 0x3001 && ch <= 0xD7FF)
                || (ch >= 0xF900 && ch <= 0xFDCF)
                || (ch >= 0xFDF0 && ch <= 0xFFFD);
        }

        private static bool IsXmlNameChar(char ch)
        {
            if ((ch >= 'a' && ch <= 'z')
                || (ch >= 'A' && ch <= 'Z')
                || (ch >= '0' && ch <= '9')
                || ch == '_'
                || ch == '-'
                || ch == '.'
                || ch == ':')
            {
                return true;
            }
            if (ch < 0x80)
            {
                return false;
            }
            return IsXmlNameStartChar(ch)
                || ch == 0xB7
                || (ch >= 0x0300 && ch <= 0x036F)
                || (ch >= 0x203F && ch <= 0x2040);
        }

        private static int HexDigitValue(char ch)
        {
            if (ch >= '0' && ch <= '9') return ch - '0';
            if (ch >= 'a' && ch <= 'f') return ch - 'a' + 10;
            if (ch >= 'A' && ch <= 'F') return ch - 'A' + 10;
            return -1;
        }
    }
}
