using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Controls;

/// <summary>
/// Declarative native GPU vector SVG icon component (<see cref="ElementTag.Path"/>) rendering either a
/// pre-built <see cref="NodeVectorPathSpec"/> or runtime <see cref="SvgXml"/> parsed via
/// <see cref="SvgDocumentParser.Parse"/> with a thread-safe bounded LRU cache and zero reflection.
/// Compatible with both <c>.wowui</c> templates and pure C# declarative trees.
/// </summary>
public sealed class SvgIcon : DeclarativeComponent
{
    private const float DefaultSize = 24f;
    private const int MaxCachedSvgEntries = 256;
    private const int MaxCacheableSvgLength = 64 * 1024;

    private readonly record struct CachedSvgEntry(string Key, SvgParseResult Result);

    private static readonly Lock s_svgCacheLock = new();
    private static readonly Dictionary<string, LinkedListNode<CachedSvgEntry>> s_svgCacheMap = new(StringComparer.Ordinal);
    private static readonly LinkedList<CachedSvgEntry> s_svgCacheLru = new();

    private NodeVectorPathSpec? _spec;
    private Signal<NodeVectorPathSpec?>? _specSig;

    private string? _svgXml;
    private Signal<string?>? _svgXmlSig;

    private float _size = DefaultSize;
    private Signal<float>? _sizeSig;

    private float? _width;
    private Signal<float?>? _widthSig;

    private float? _height;
    private Signal<float?>? _heightSig;

    private ColorRgba? _color;
    private Signal<ColorRgba?>? _colorSig;

    private float _rotate;
    private Signal<float>? _rotateSig;

    private string? _className;
    private Signal<string?>? _classNameSig;

    private Action? _onClick;
    private Signal<Action?>? _onClickSig;

    private string? _lastXml;
    private SvgParseResult? _lastXmlResult;

    /// <summary>
    /// Pre-built immutable vector geometry to render. Takes precedence over <see cref="SvgXml"/> when non-null.
    /// </summary>
    public NodeVectorPathSpec? Spec
    {
        get => _specSig is not null ? _specSig.Value : _spec;
        set
        {
            if (_specSig is not null)
            {
                _specSig.Value = value;
            }
            _spec = value;
        }
    }

    /// <summary>
    /// Runtime SVG XML markup parsed via <see cref="SvgDocumentParser.Parse"/> when <see cref="Spec"/> is <see langword="null"/>.
    /// Invalid or empty XML safely clears the icon without throwing.
    /// </summary>
    public string? SvgXml
    {
        get => _svgXmlSig is not null ? _svgXmlSig.Value : _svgXml;
        set
        {
            if (_svgXmlSig is not null)
            {
                _svgXmlSig.Value = value;
            }
            _svgXml = value;
        }
    }

    /// <summary>Target icon bounding size in logical pixels preserving viewBox aspect ratio (default <c>24</c>).</summary>
    public float Size
    {
        get => _sizeSig is not null ? _sizeSig.Value : _size;
        set
        {
            if (_sizeSig is not null)
            {
                _sizeSig.Value = value;
            }
            _size = value;
        }
    }

    /// <summary>Optional explicit width override in logical pixels (scales height proportionally when <see cref="Height"/> is <see langword="null"/>).</summary>
    public float? Width
    {
        get => _widthSig is not null ? _widthSig.Value : _width;
        set
        {
            if (_widthSig is not null)
            {
                _widthSig.Value = value;
            }
            _width = value;
        }
    }

    /// <summary>Optional explicit height override in logical pixels (scales width proportionally when <see cref="Width"/> is <see langword="null"/>).</summary>
    public float? Height
    {
        get => _heightSig is not null ? _heightSig.Value : _height;
        set
        {
            if (_heightSig is not null)
            {
                _heightSig.Value = value;
            }
            _height = value;
        }
    }

    /// <summary>
    /// Optional CSS <c>color</c> override used by <c>currentColor</c> SVG fills and strokes.
    /// When <see langword="null"/>, inherits CSS <c>color</c> from ancestor styles.
    /// </summary>
    public ColorRgba? Color
    {
        get => _colorSig is not null ? _colorSig.Value : _color;
        set
        {
            if (_colorSig is not null)
            {
                _colorSig.Value = value;
            }
            _color = value;
        }
    }

    /// <summary>Optional clockwise rotation angle in degrees (default <c>0</c>).</summary>
    public float Rotate
    {
        get => _rotateSig is not null ? _rotateSig.Value : _rotate;
        set
        {
            if (_rotateSig is not null)
            {
                _rotateSig.Value = value;
            }
            _rotate = value;
        }
    }

    /// <summary>Optional space-separated CSS class names applied to the rendered vector node.</summary>
    public string? ClassName
    {
        get => _classNameSig is not null ? _classNameSig.Value : _className;
        set
        {
            if (_classNameSig is not null)
            {
                _classNameSig.Value = value;
            }
            _className = value;
        }
    }

    /// <summary>Optional click callback invoked when the icon receives an <see cref="EventKind.Click"/> event.</summary>
    public Action? OnClick
    {
        get => _onClickSig is not null ? _onClickSig.Value : _onClick;
        set
        {
            if (_onClickSig is not null)
            {
                _onClickSig.Value = value;
            }
            _onClick = value;
        }
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        InitializeSignals(scheduler);

        return Ui.Element(ElementTag.Path, "SvgIcon")
            .StyleWhen(s =>
            {
                ResolveSpecAndViewBox(out _, out var vbW, out var vbH);
                ResolveDimensions(Size, Width, Height, vbW, vbH, out var resolvedW, out var resolvedH);
                s.Width(resolvedW).Height(resolvedH);

                var color = Color;
                if (color.HasValue)
                {
                    s.Color(color.Value);
                }

                var rotate = Rotate;
                if (float.IsFinite(rotate) && rotate != 0f)
                {
                    s.Declaration.RotationDeg = rotate;
                }
            })
            .OnMount((NodeArena arena, NodeId node, ref DisposableBag disposables, ReactiveScheduler mountScheduler) =>
            {
                // Register signal teardown first so LIFO disposal tears down effects before detaching signals.
                disposables.Add(new ActionDisposable(ClearSignals));

                // Register VectorPathTable cleanup before the sync effect so LIFO disposal stops the effect first.
                disposables.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(node))
                    {
                        VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
                    }
                }));

                disposables.Add(new ReactiveEffect(() =>
                {
                    if (!arena.IsAlive(node))
                    {
                        return;
                    }

                    ResolveSpecAndViewBox(out var resolvedSpec, out _, out _);
                    if (resolvedSpec is not null && resolvedSpec.Layers.Length > 0)
                    {
                        VectorPathTable.For(arena).Set(arena, node, resolvedSpec);
                    }
                    else
                    {
                        VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
                    }
                }, mountScheduler));

                FontIcon.BindDynamicClassName(arena, node, ref disposables, mountScheduler, () => ClassName);
                FontIcon.BindDynamicClick(arena, node, ref disposables, mountScheduler, () => OnClick, InvokeOnClick);
            });
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                ClearSignals();
            }
        }
    }

    internal static SvgParseResult? GetOrParseCachedResult(string? svgXml)
    {
        if (string.IsNullOrWhiteSpace(svgXml))
        {
            return null;
        }

        if (svgXml.Length > MaxCacheableSvgLength)
        {
            return SvgDocumentParser.Parse(svgXml);
        }

        lock (s_svgCacheLock)
        {
            if (s_svgCacheMap.TryGetValue(svgXml, out var existing))
            {
                if (!ReferenceEquals(s_svgCacheLru.First, existing))
                {
                    s_svgCacheLru.Remove(existing);
                    s_svgCacheLru.AddFirst(existing);
                }
                return existing.Value.Result;
            }
        }

        // Parse outside the lock so concurrent callers do not contend during XML/path parsing.
        var parsed = SvgDocumentParser.Parse(svgXml);

        lock (s_svgCacheLock)
        {
            if (s_svgCacheMap.TryGetValue(svgXml, out var raced))
            {
                if (!ReferenceEquals(s_svgCacheLru.First, raced))
                {
                    s_svgCacheLru.Remove(raced);
                    s_svgCacheLru.AddFirst(raced);
                }
                return raced.Value.Result;
            }

            if (s_svgCacheMap.Count >= MaxCachedSvgEntries && s_svgCacheLru.Last is { } oldest)
            {
                s_svgCacheLru.RemoveLast();
                s_svgCacheMap.Remove(oldest.Value.Key);
            }

            var node = new LinkedListNode<CachedSvgEntry>(new CachedSvgEntry(svgXml, parsed));
            s_svgCacheLru.AddFirst(node);
            s_svgCacheMap[svgXml] = node;
        }

        return parsed;
    }

    internal static bool TryGetOrParseCached(string? svgXml, out NodeVectorPathSpec? spec)
    {
        var result = GetOrParseCachedResult(svgXml);
        if (result is not null && result.Succeeded)
        {
            spec = result.Spec;
            return true;
        }

        spec = null;
        return false;
    }

    internal static void ResolveIntrinsicViewBox(NodeVectorPathSpec? spec, out float viewBoxWidth, out float viewBoxHeight)
    {
        if (spec is not null && spec.Layers.Length > 0)
        {
            var layer = spec.Layers[0];
            if (float.IsFinite(layer.ViewBoxWidth) && layer.ViewBoxWidth > 0f
                && float.IsFinite(layer.ViewBoxHeight) && layer.ViewBoxHeight > 0f)
            {
                viewBoxWidth = layer.ViewBoxWidth;
                viewBoxHeight = layer.ViewBoxHeight;
                return;
            }
        }

        viewBoxWidth = DefaultSize;
        viewBoxHeight = DefaultSize;
    }

    internal static void ResolveDimensions(
        float size,
        float? explicitWidth,
        float? explicitHeight,
        NodeVectorPathSpec? spec,
        out float width,
        out float height)
    {
        ResolveIntrinsicViewBox(spec, out var vbW, out var vbH);
        ResolveDimensions(size, explicitWidth, explicitHeight, vbW, vbH, out width, out height);
    }

    internal static void ResolveDimensions(
        float size,
        float? explicitWidth,
        float? explicitHeight,
        float viewBoxWidth,
        float viewBoxHeight,
        out float width,
        out float height)
    {
        var vbW = float.IsFinite(viewBoxWidth) && viewBoxWidth > 0f ? viewBoxWidth : DefaultSize;
        var vbH = float.IsFinite(viewBoxHeight) && viewBoxHeight > 0f ? viewBoxHeight : DefaultSize;
        var safeSize = float.IsFinite(size) && size >= 0f ? size : DefaultSize;
        var hasW = explicitWidth.HasValue && float.IsFinite(explicitWidth.Value) && explicitWidth.Value >= 0f;
        var hasH = explicitHeight.HasValue && float.IsFinite(explicitHeight.Value) && explicitHeight.Value >= 0f;

        if (hasW && hasH)
        {
            width = explicitWidth!.Value;
            height = explicitHeight!.Value;
        }
        else if (hasW)
        {
            width = explicitWidth!.Value;
            height = vbW == vbH ? width : width * (vbH / vbW);
        }
        else if (hasH)
        {
            height = explicitHeight!.Value;
            width = vbW == vbH ? height : height * (vbW / vbH);
        }
        else if (vbW == vbH)
        {
            width = safeSize;
            height = safeSize;
        }
        else if (vbW > vbH)
        {
            width = safeSize;
            height = safeSize * (vbH / vbW);
        }
        else
        {
            height = safeSize;
            width = safeSize * (vbW / vbH);
        }
    }

    private void ResolveSpecAndViewBox(
        out NodeVectorPathSpec? spec,
        out float viewBoxWidth,
        out float viewBoxHeight)
    {
        var explicitSpec = Spec;
        if (explicitSpec is not null)
        {
            spec = explicitSpec;
            ResolveIntrinsicViewBox(explicitSpec, out viewBoxWidth, out viewBoxHeight);
            return;
        }

        var xml = SvgXml;
        if (string.IsNullOrWhiteSpace(xml))
        {
            spec = null;
            viewBoxWidth = DefaultSize;
            viewBoxHeight = DefaultSize;
            return;
        }

        SvgParseResult? result;
        if (ReferenceEquals(xml, _lastXml) || string.Equals(xml, _lastXml, StringComparison.Ordinal))
        {
            result = _lastXmlResult;
        }
        else
        {
            result = GetOrParseCachedResult(xml);
            _lastXml = xml;
            _lastXmlResult = result;
        }

        if (result is not null && result.Succeeded && result.Spec is not null)
        {
            spec = result.Spec;
            if (spec.Layers.Length > 0)
            {
                ResolveIntrinsicViewBox(spec, out viewBoxWidth, out viewBoxHeight);
            }
            else if (float.IsFinite(result.ViewBoxWidth) && result.ViewBoxWidth > 0f
                && float.IsFinite(result.ViewBoxHeight) && result.ViewBoxHeight > 0f)
            {
                viewBoxWidth = result.ViewBoxWidth;
                viewBoxHeight = result.ViewBoxHeight;
            }
            else
            {
                viewBoxWidth = DefaultSize;
                viewBoxHeight = DefaultSize;
            }
            return;
        }

        spec = null;
        viewBoxWidth = DefaultSize;
        viewBoxHeight = DefaultSize;
    }

    private void InitializeSignals(ReactiveScheduler scheduler)
    {
        _specSig = new Signal<NodeVectorPathSpec?>(_spec, scheduler);
        _svgXmlSig = new Signal<string?>(_svgXml, scheduler);
        _sizeSig = new Signal<float>(_size, scheduler);
        _widthSig = new Signal<float?>(_width, scheduler);
        _heightSig = new Signal<float?>(_height, scheduler);
        _colorSig = new Signal<ColorRgba?>(_color, scheduler);
        _rotateSig = new Signal<float>(_rotate, scheduler);
        _classNameSig = new Signal<string?>(_className, scheduler);
        _onClickSig = new Signal<Action?>(_onClick, scheduler);
    }

    private void ClearSignals()
    {
        _specSig = null;
        _svgXmlSig = null;
        _sizeSig = null;
        _widthSig = null;
        _heightSig = null;
        _colorSig = null;
        _rotateSig = null;
        _classNameSig = null;
        _onClickSig = null;
        _lastXml = null;
        _lastXmlResult = null;
    }

    private void InvokeOnClick() => _onClick?.Invoke();
}
