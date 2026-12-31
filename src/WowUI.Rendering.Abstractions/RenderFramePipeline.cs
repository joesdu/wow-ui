using System.Buffers;
using System.Diagnostics;
using System.Numerics;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Rendering.Abstractions;

/// <summary>Per-node clipping specification attached to a <see cref="RenderFramePipeline"/>.</summary>
public readonly record struct NodeClipSpec(
    bool Enabled,
    float Radius = -1f,
    ClipOperation Operation = ClipOperation.Intersect);

/// <summary>Per-node 2D affine transform specification with normalized pivot origin (<c>(0.5, 0.5)</c> = center).</summary>
public readonly record struct NodeTransformSpec(
    Matrix3x2 Matrix,
    float OriginXRatio = 0.5f,
    float OriginYRatio = 0.5f);

/// <summary>Per-node image presentation specification attached to a <see cref="RenderFramePipeline"/>.</summary>
public readonly record struct NodeImageSpec(
    ImageKey Key,
    ImageFit Fit = ImageFit.Contain,
    ImageSampling Sampling = ImageSampling.Linear);

/// <summary>
/// 6-stage 120fps on-demand frame pipeline: Input -> ReactiveFlush -> Style -> Layout -> Paint(DisplayList) -> GPU Submit.
/// When no node, overlay, viewport, or animation is dirty, recording and GPU submission are skipped completely.
/// </summary>
public sealed class RenderFramePipeline : IAnimationTransformSink, INodeTextMeasurer
{
    private const DirtyFlags ClearAfterRenderMask = DirtyFlags.Style | DirtyFlags.Paint | DirtyFlags.Compositor | DirtyFlags.SubtreeDirty;
    private const DirtyFlags BoundaryInvalidateMask = DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint | DirtyFlags.SubtreeDirty;

    /// <summary>Standard caret blink half-period in milliseconds (~530ms matching Windows/macOS/Chromium).</summary>
    public const double DefaultCaretBlinkIntervalMs = 530.0;

    private const float DefaultCaretWidthPx = 1.5f;
    private const uint DefaultSelectionColorRgba = 0x521677FFu;

    // Auto-fading overlay scrollbar indicator constants (mobile opt-in)
    private const float ScrollIndicatorHoldMs = 600f;
    private const float ScrollIndicatorFadeMs = 450f;
    private const float ScrollIndicatorTotalMs = ScrollIndicatorHoldMs + ScrollIndicatorFadeMs;
    private const float ScrollIndicatorWidthPx = 3f;
    private const float ScrollIndicatorRadiusPx = 1.5f;
    private const float ScrollIndicatorEdgeInsetPx = 3f;
    private const float ScrollIndicatorMinThumbHeightPx = 28f;
    private const float ScrollIndicatorMaxAlpha = 0.48f;

    private struct ScrollIndicatorState
    {
        public NodeId Node;
        public float RemainingMs;
        public float Opacity;
    }

    private sealed class BoundaryCacheEntry
    {
        public NodeId NodeId;
        public DisplayList DisplayList { get; } = new();
        public uint Version;
        public int RecordCount;
        public float LastWidth;
        public float LastHeight;
        public EdgeInsets LastPadding;
        public EdgeInsets LastBorder;
        public int LastSubtreeNodeCount;
        public OverflowMode LastOverflowX;
        public OverflowMode LastOverflowY;
        public float LastScrollOffsetX;
        public float LastScrollOffsetY;
        public bool LastInOverflowClip;
        public List<NodeId> DeferredFixedNodes { get; } = [];
        public bool IsDirty = true;
    }

    private static readonly TextParagraphStyle s_alignCenterTop =
        new TextParagraphStyle { Alignment = TextAlignment.Center, BaselineAlignment = TextBaselineAlignment.Top }.CreateImmutableSnapshot();
    private static readonly TextParagraphStyle s_alignRightTop =
        new TextParagraphStyle { Alignment = TextAlignment.Right, BaselineAlignment = TextBaselineAlignment.Top }.CreateImmutableSnapshot();
    private static readonly TextParagraphStyle s_alignLeftMiddle =
        new TextParagraphStyle { Alignment = TextAlignment.Left, BaselineAlignment = TextBaselineAlignment.Middle }.CreateImmutableSnapshot();
    private static readonly TextParagraphStyle s_alignCenterMiddle =
        new TextParagraphStyle { Alignment = TextAlignment.Center, BaselineAlignment = TextBaselineAlignment.Middle }.CreateImmutableSnapshot();
    private static readonly TextParagraphStyle s_alignRightMiddle =
        new TextParagraphStyle { Alignment = TextAlignment.Right, BaselineAlignment = TextBaselineAlignment.Middle }.CreateImmutableSnapshot();

    private readonly NodeArena _arena;
    private readonly ReactiveScheduler _reactive;
    private readonly FlexLayoutEngine _layout;
    private readonly IRenderBackend _backend;
    private readonly DisplayList _displayList = new();
    private readonly Dictionary<uint, BoundaryCacheEntry> _boundaryCache = [];
    private readonly Dictionary<uint, TextParagraphStyle> _nodeTextStyles = [];
    private readonly Dictionary<string, TextParagraphStyle> _fontFamilyStyleCache = [with(StringComparer.Ordinal)];
    private readonly Dictionary<(string FontFamily, TextParagraphStyle BaseStyle), TextParagraphStyle> _fontFamilyAlignedStyleCache = [];
    private Dictionary<CssFontMetricsStyleKey, TextParagraphStyle>? _cssFontMetricsStyleCache;
    private List<CssTextStyleCacheEntry>? _cssTextStyleCache;
    private List<CssGradientCacheEntry>? _cssGradientCache;

    private readonly struct CssFontMetricsStyleKey(TextParagraphStyle? baseStyle, int fontWeight, int lineHeightBits)
        : IEquatable<CssFontMetricsStyleKey>
    {
        public readonly TextParagraphStyle? BaseStyle = baseStyle;
        public readonly int FontWeight = fontWeight;
        public readonly int LineHeightBits = lineHeightBits;

        public bool Equals(CssFontMetricsStyleKey other)
            => ReferenceEquals(BaseStyle, other.BaseStyle)
               && FontWeight == other.FontWeight
               && LineHeightBits == other.LineHeightBits;

        public override bool Equals(object? obj) => obj is CssFontMetricsStyleKey other && Equals(other);

        public override int GetHashCode()
            => HashCode.Combine(
                BaseStyle is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(BaseStyle),
                FontWeight,
                LineHeightBits);
    }

    private readonly struct CssGradientCacheEntry(string css, GradientBrush? brush)
    {
        public readonly string Css = css;
        public readonly GradientBrush? Brush = brush;
    }

    private readonly struct CssTextStyleCacheEntry(
        TextParagraphStyle? baseStyle,
        TextAlignment alignment,
        uint maxLines,
        bool ellipsis,
        TextParagraphStyle resolved)
    {
        public readonly TextParagraphStyle? BaseStyle = baseStyle;
        public readonly TextAlignment Alignment = alignment;
        public readonly uint MaxLines = maxLines;
        public readonly bool Ellipsis = ellipsis;
        public readonly TextParagraphStyle Resolved = resolved;
    }
    private readonly Dictionary<uint, NodeClipSpec> _nodeClips = [];
    private readonly Dictionary<uint, NodeTransformSpec> _nodeTransforms = [];
    private bool _hasStyleCompositorTransforms;
    private bool _hasStyleVisibilityHidden;
    private bool _hasStyleCornerRadii;
    private bool _hasStyleBackdropBlur;
    private bool _hasStyleBoxShadows;
    private bool _hasStyleTypographyExtras;
    private readonly Dictionary<uint, BoxShadowEffect[]> _nodeBoxShadows = [];
    private readonly Dictionary<uint, GradientBrush> _nodeGradients = [];
    private readonly Dictionary<uint, NodeImageSpec> _nodeImages = [];
    private readonly HashSet<uint> _baselineAlignedRows = [];
    private readonly List<uint> _retiredBoundaryIds = [];
    private readonly List<uint> _pruneScratch = [];
    private readonly List<NodeId> _deferredFixedNodes = [];
    private readonly List<PromotedStackingEntry> _promotedZNodes = [];
    private readonly record struct PromotedStackingEntry(NodeId Node, int ZIndex, int DomSeq, float OriginOffsetX, float OriginOffsetY);

    private int _frameRequested;
    private bool _isInPrePaintTick;
    private bool _hasRenderedFrame;
    private NodeId _lastRoot = NodeId.None;
    private float _lastViewportWidth;
    private float _lastViewportHeight;
    private float _lastScaleFactor;
    private float _currentScaleFactor = 1f;
    private int _lastActiveNodes;
    private long _lastSeenReactiveNotifications;
    private long _lastSeenImageRegistryVersion;
    private bool _manualActiveAnimations;
    private bool _wasAnimatingLastTick;
    private long _lastAnimationTimestamp;

    // Text input caret blink & zero-allocation geometry cache
    private NodeId _lastCaretNode = NodeId.None;
    private NodeId _activeCaretNodeThisFrame = NodeId.None;
    private int _lastCaretActivityVersion;
    private string? _lastCaretTextRef;
    private double _caretBlinkElapsedMs;
    private long _lastCaretClockTimestamp;
    private bool _hasCaretClockTimestamp;

    private NodeId _caretCacheNode = NodeId.None;
    private string? _caretCacheText;
    private bool _caretCacheShowingPlaceholder;
    private int _caretCacheCaretIndex = -2;
    private int _caretCacheSelStart;
    private int _caretCacheSelEnd;
    private float _caretCacheFontSize;
    private float _caretCacheContentWidth;
    private bool _caretCacheNativeBacked;
    private bool _caretCacheSingleLineScroll;
    private TextParagraphStyle? _caretCacheStyle;
    private TextCaretGeometry _caretCacheGeom;
    private float _caretCacheAlphabeticBaseline;
    private float _caretCacheIdeographicBaseline;
    private float _caretCacheFullLineWidth;
    private int _caretCacheSelCount;
    private readonly LayoutRect[] _cachedSelectionRects = new LayoutRect[16];

    // Zero-allocation horizontal viewport scroll offset for the single active overflowing nowrap <input>
    private NodeId _scrolledInputNode = NodeId.None;
    private float _scrolledInputOffsetX;

    // Opt-in auto-fading overlay scrollbar state (zero heap allocation on frame hot path)
    private readonly List<ScrollIndicatorState> _scrollIndicators = [with(8)];
    private long _lastScrollIndicatorTimestamp;
    private bool _hasScrollIndicatorTimestamp;

    // Zero-allocation single active scroll container overscroll bounce visual offset (mobile rubber-band)
    private NodeId _overscrollNode = NodeId.None;
    private float _overscrollOffsetX;
    private float _overscrollOffsetY;

    public FrameMetricsRingBuffer MetricsHistory { get; } = new(240);

    /// <summary>Thread-safe decoded image source registry shared with frame <see cref="DisplayList"/> snapshots.</summary>
    public ImageSourceRegistry Images { get; }

    public uint ClearColorRgba
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                RequestFrame();
            }
        }
    } = 0xFFF5F5F5u;

    /// <summary>
    /// Optional hook invoked right after layout completes and <c>DisplayList.Clear()</c> resets the frame buffer,
    /// before recording the root UI subtree (used e.g. by mobile hosts to paint edge-sampled SafeArea backdrops
    /// beneath modals, fixed overlays, and page content).
    /// </summary>
    public Action<DisplayList>? UnderlayPaintHook
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                RequestFrame();
            }
        }
    }

    public Action<DisplayList>? OverlayPaintHook
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                RequestFrame();
            }
        }
    }

    /// <summary>
    /// Optional callback invoked immediately after <see cref="ReactiveScheduler.FlushFrame"/> inside
    /// <see cref="TickFrame(NodeId, float, float, float)"/> and before animations, skip-check, style recalc,
    /// layout, and paint recording. Platform hosts use this to coalesce and apply theme invalidations raised
    /// before or during the reactive flush so the very first submitted <see cref="DisplayList"/> has consistent
    /// <see cref="ClearColorRgba"/>, root background, and component styles.
    /// </summary>
    public Action? AfterReactiveFlushHook { get; set; }

    public Action? StyleRecalcHook { get; set; }

    /// <summary>Optional frame-driven animation controller automatically advanced on every <see cref="TickFrame"/>.</summary>
    public AnimationController? Animations
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            if (field is not null && ReferenceEquals(field.TransformSink, this))
            {
                field.TransformSink = null;
            }
            field = value;
            _wasAnimatingLastTick = false;
            if (field is not null)
            {
                field.TransformSink ??= this;
                if (field.HasActiveAnimations)
                {
                    RequestFrame();
                }
            }
        }
    }

    /// <summary>
    /// Optional controllable <see cref="TimeProvider"/> used to compute animation deltas when
    /// <see cref="TickFrame(NodeId, float, float, float)"/> is called without an explicit <c>deltaMs</c>.
    /// </summary>
    public TimeProvider? AnimationClock
    {
        get;
        set
        {
            field = value;
            _wasAnimatingLastTick = false;
            if (value is not null)
            {
                _lastAnimationTimestamp = value.GetTimestamp();
            }
        }
    }

    /// <summary>Animation tick telemetry from the most recent <see cref="TickFrame"/>.</summary>
    public AnimationTickStats LastAnimationStats { get; private set; }

    /// <summary>Live text measurer bound to layout and rendering (Impeller native on GPU, estimated headless).</summary>
    public ITextMeasurer TextMeasurer => _layout.TextMeasurer;

    /// <summary>Optional backend caret/selection geometry measurer.</summary>
    public ITextCaretMeasurer? CaretMeasurer => _backend.CaretMeasurer;

    /// <summary>Enables or disables periodic caret blinking for focused text inputs (default <see langword="true"/>).</summary>
    public bool CaretBlinkEnabled { get; set
        {
            if (field == value) return;
            field = value;
            if (!value && !IsCaretVisible)
            {
                IsCaretVisible = true;
                var active = ResolveActiveCaretNode();
                if (!active.IsNone && _arena.IsAlive(active))
                {
                    _arena.MarkDirty(active, DirtyFlags.Paint);
                }
                RequestFrame();
            }
        } } = true;

    /// <summary>Caret blink half-period in milliseconds (default 530ms). Set to <c>&lt;= 0</c> to keep caret solid.</summary>
    public double CaretBlinkIntervalMs { get; set => field = double.IsFinite(value) && value >= 0.0 ? value : DefaultCaretBlinkIntervalMs; } = DefaultCaretBlinkIntervalMs;

    /// <summary>Current blink phase visibility of the text insertion caret.</summary>
    public bool IsCaretVisible { get; private set; } = true;

    /// <summary>Currently active caret-bearing node (focused <see cref="ElementTag.Input"/> or custom caret host), or <see cref="NodeId.None"/>.</summary>
    public NodeId ActiveCaretNode => ResolveActiveCaretNode();

    /// <summary>
    /// Returns the remaining delay in milliseconds until the active text insertion caret should toggle its blink phase,
    /// or <see langword="null"/> when no blinking caret is active (unfocused, blink disabled, hidden, or text selected).
    /// Enables battery-friendly event-driven hosts (Android/iOS) to schedule a single low-frequency wakeup instead of
    /// polling VSync continuously at 60-120 Hz.
    /// </summary>
    public double? GetNextCaretBlinkDelayMs()
    {
        var caretNode = ResolveActiveCaretNode();
        if (caretNode.IsNone)
        {
            return null;
        }

        var currentText = _arena.GetText(caretNode);
        var inputTable = TextInputStateTable.TryGetFor(_arena);
        NodeTextInputState state = default;
        var hasState = inputTable is not null && inputTable.TryGet(_arena, caretNode, out state);
        var hasSelection = hasState && !state.IsShowingPlaceholder && state.SelectionEnd > state.SelectionStart;

        if (!CaretBlinkEnabled || CaretBlinkIntervalMs <= 0.0 || hasSelection)
        {
            return null;
        }

        var activityVersion = hasState ? state.ActivityVersion : 0;
        if (caretNode != _lastCaretNode
            || activityVersion != _lastCaretActivityVersion
            || !ReferenceEquals(currentText, _lastCaretTextRef))
        {
            return 0.0;
        }

        var elapsed = _caretBlinkElapsedMs;
        if (_hasCaretClockTimestamp)
        {
            if (AnimationClock is { } clock)
            {
                var now = clock.GetTimestamp();
                elapsed += Math.Max(0.0, (now - _lastCaretClockTimestamp) * 1000.0 / clock.TimestampFrequency);
            }
            else
            {
                elapsed += ElapsedMs(_lastCaretClockTimestamp, Stopwatch.GetTimestamp());
            }
        }

        return Math.Max(0.0, CaretBlinkIntervalMs - elapsed);
    }

    /// <summary>
    /// Returns the current horizontal scroll offset (in logical pixels) applied to an overflowing single-line
    /// (<c>white-space: nowrap</c>) <see cref="ElementTag.Input"/> node to keep its active caret visible, or <c>0</c>.
    /// </summary>
    public float GetSingleLineInputScrollX(NodeId node)
        => !node.IsNone && _scrolledInputNode == node ? _scrolledInputOffsetX : 0f;

    /// <summary>
    /// Maps viewport coordinates <c>(viewportX, viewportY)</c> inside <paramref name="node"/> to the closest
    /// grapheme-aligned UTF-16 caret offset using the same live text measurer that renders the node.
    /// </summary>
    public int HitTestTextCaret(NodeId node, float viewportX, float viewportY)
    {
        if (node.IsNone || !_arena.IsAlive(node)) return 0;

        var inputTable = TextInputStateTable.TryGetFor(_arena);
        if (inputTable is not null && inputTable.TryGet(_arena, node, out var state) && state.IsShowingPlaceholder)
        {
            return 0;
        }

        var text = _arena.GetText(node);
        if (string.IsNullOrEmpty(text)) return 0;

        LayoutStyleTable.TryGetTable(_arena, out var layoutExtTable);
        ref var box = ref _arena.GetBoxModel(node);
        ref var visual = ref _arena.GetVisualStyle(node);
        var contentBox = box.ContentBox;

        var scrollOffsetX = 0f;
        var scrollOffsetY = 0f;
        if (layoutExtTable is not null)
        {
            var cur = node;
            while (!cur.IsNone && _arena.IsAlive(cur))
            {
                if (layoutExtTable.Get(_arena, cur).Position == PositionType.Fixed)
                {
                    break;
                }
                var anc = _arena.GetTopology(cur).Parent;
                if (anc.IsNone || !_arena.IsAlive(anc))
                {
                    break;
                }
                if (layoutExtTable.TryGetOverflowAndScroll(anc, out _, out _, out var sx, out var sy, out _))
                {
                    scrollOffsetX += sx;
                    scrollOffsetY += sy;
                }
                cur = anc;
            }
        }

        var viewportContentX = contentBox.X - scrollOffsetX;
        var viewportContentY = contentBox.Y - scrollOffsetY;
        var fontSize = visual.FontSize > 0f ? visual.FontSize : 14f;
        _nodeTextStyles.TryGetValue(node.RawValue, out var nodeTextStyle);
        var effectiveStyle = nodeTextStyle ?? ResolveDirectTextAlignmentStyle(node, layoutExtTable);
        if (visual.FontFamilyAtom != 0)
        {
            var nodeFontFamily = FontFamilyAtomRegistry.Resolve(visual.FontFamilyAtom);
            if (!string.IsNullOrEmpty(nodeFontFamily))
            {
                effectiveStyle = ApplyNodeFontFamily(effectiveStyle, nodeFontFamily);
            }
        }

        var hasCssTextStyle = StyleResolver.TryGetComputedTextStyle(_arena, node, out var cssTextAlign, out var cssWhiteSpace, out var cssTextOverflow);
        if (hasCssTextStyle)
        {
            effectiveStyle = ApplyCssTextStyle(node, effectiveStyle, nodeTextStyle, cssTextAlign, cssWhiteSpace, cssTextOverflow);
        }

        if (StyleResolver.TryGetComputedFontWeightAndLineHeight(
                _arena, node,
                out var cssFontWeight, out var cssLineHeight,
                out var hasCssFontWeight, out var hasCssLineHeight))
        {
            effectiveStyle = ApplyCssFontWeightAndLineHeight(
                effectiveStyle, nodeTextStyle,
                cssFontWeight, hasCssFontWeight,
                cssLineHeight, hasCssLineHeight);
        }

        var isSingleLineScroll = IsSingleLineScrollingInput(node, hasCssTextStyle, cssWhiteSpace, cssTextOverflow, nodeTextStyle);
        var inputScrollX = 0f;
        var maxWidth = contentBox.Width > 0f ? contentBox.Width : float.PositiveInfinity;
        if (isSingleLineScroll && contentBox.Width > 0f)
        {
            var fullLineWidth = MeasureUnwrappedSingleLineWidth(text, fontSize, effectiveStyle);
            var visibleSpan = MathF.Max(0f, contentBox.Width - DefaultCaretWidthPx - 1f);
            if (fullLineWidth > visibleSpan)
            {
                maxWidth = float.PositiveInfinity;
                inputScrollX = _scrolledInputNode == node ? _scrolledInputOffsetX : 0f;
            }
        }

        var drawOriginY = viewportContentY;
        if (effectiveStyle is { BaselineAlignment: not TextBaselineAlignment.Top } ts)
        {
            var probeCaret = _backend.CaretMeasurer is { } cm
                ? cm.MeasureCaret(text, 0, fontSize, maxWidth, effectiveStyle)
                : EstimatedTextCaretMeasurer.MeasureCaret(text, 0, fontSize, maxWidth, effectiveStyle, _layout.TextMeasurer);
            drawOriginY = TextBaselineAligner.ComputeParagraphDrawY(
                viewportContentY,
                contentBox.Height,
                ts.BaselineAlignment,
                ts.TargetBaselineOffset,
                probeCaret.ParagraphHeight,
                probeCaret.Height * 0.8f,
                probeCaret.Height * 0.95f);
        }

        var localX = viewportX - viewportContentX + inputScrollX;
        var localY = viewportY - drawOriginY;
        return _backend.CaretMeasurer is { } caretMeasurer
            ? caretMeasurer.HitTestCaretIndex(text, localX, localY, fontSize, maxWidth, effectiveStyle)
            : EstimatedTextCaretMeasurer.HitTestCaretIndex(text, localX, localY, fontSize, maxWidth, effectiveStyle, _layout.TextMeasurer);
    }

    /// <summary>
    /// Enables opt-in auto-fading overlay scrollbars rendered over vertically scrollable containers
    /// after <see cref="NotifyScrollActivity(NodeId)"/> is called (default <see langword="false"/>).
    /// </summary>
    public bool EnableAutoFadingScrollbars { get; set
        {
            if (field == value) return;
            field = value;
            if (_scrollIndicators.Count > 0)
            {
                for (var i = 0; i < _scrollIndicators.Count; i++)
                {
                    var node = _scrollIndicators[i].Node;
                    if (!node.IsNone && _arena.IsAlive(node))
                    {
                        _arena.MarkDirty(node, DirtyFlags.Paint);
                    }
                }
                RequestFrame();
            }
        } }

    /// <summary>True while any tracked scroll container has an active (visible or fading) overlay scrollbar indicator.</summary>
    public bool HasActiveScrollIndicator
    {
        get
        {
            for (var i = 0; i < _scrollIndicators.Count; i++)
            {
                if (_scrollIndicators[i].RemainingMs > 0f)
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// Records or refreshes scroll activity for <paramref name="scrollNode"/>, keeping its overlay scrollbar
    /// visible for 600ms before smoothly fading out over 450ms, and requests a frame render.
    /// </summary>
    public void NotifyScrollActivity(NodeId scrollNode)
    {
        if (scrollNode.IsNone || !_arena.IsAlive(scrollNode))
        {
            return;
        }

        if (_scrollIndicators.Count == 0)
        {
            _lastScrollIndicatorTimestamp = AnimationClock is { } clk ? clk.GetTimestamp() : Stopwatch.GetTimestamp();
            _hasScrollIndicatorTimestamp = true;
        }

        for (var i = 0; i < _scrollIndicators.Count; i++)
        {
            if (_scrollIndicators[i].Node == scrollNode)
            {
                _scrollIndicators[i] = new ScrollIndicatorState
                {
                    Node = scrollNode,
                    RemainingMs = ScrollIndicatorTotalMs,
                    Opacity = 1f
                };
                _arena.MarkDirty(scrollNode, DirtyFlags.Paint);
                RequestFrame();
                return;
            }
        }

        _scrollIndicators.Add(new ScrollIndicatorState
        {
            Node = scrollNode,
            RemainingMs = ScrollIndicatorTotalMs,
            Opacity = 1f
        });
        _arena.MarkDirty(scrollNode, DirtyFlags.Paint);
        RequestFrame();
    }

    /// <summary>True while an animation, transition, or active auto-fading scroll indicator requires continuous frame rendering.</summary>
    public bool HasActiveAnimations
    {
        get => _manualActiveAnimations
            || (Animations?.HasActiveAnimations ?? false)
            || (EnableAutoFadingScrollbars && HasActiveScrollIndicator);
        set => _manualActiveAnimations = value;
    }

    /// <summary>Optional dynamic predicate queried each tick to determine whether animations are running.</summary>
    public Func<bool>? AnimationActivePredicate { get; set; }

    /// <summary>
    /// Optional dynamic predicate queried by <see cref="NeedsFrame"/> to keep on-demand frame loops alive while
    /// non-visual frame drivers (for example <c>WowUI.Reactive.R3</c>'s <c>WowUiR3FrameProvider</c>) have pending work,
    /// without forcing GPU re-recording on frames where no nodes become dirty.
    /// </summary>
    public Func<bool>? FrameActivePredicate { get; set; }

    /// <summary>Total number of frames actually recorded and submitted to the render backend.</summary>
    public long RenderedFrames { get; private set; }

    /// <summary>Total number of ticks skipped because the scene was completely clean (or viewport was empty).</summary>
    public long SkippedFrames { get; private set; }

    /// <summary>Number of live <see cref="NodeBoundaryFlags.RepaintBoundary"/> subtrees currently cached.</summary>
    public int RepaintBoundaryCount => _boundaryCache.Count;

    /// <summary>Total number of cached RepaintBoundary subtree reuses (cache hits) across frames.</summary>
    public long RepaintBoundaryCacheHits { get; private set; }

    /// <summary>Total number of RepaintBoundary subtree recordings (initial builds + dirty re-recordings).</summary>
    public long RepaintBoundaryCacheMisses { get; private set; }

    /// <summary>Ratio of RepaintBoundary cache hits to total boundary lookups (0.0 when none recorded yet).</summary>
    public double RepaintBoundaryHitRate
    {
        get
        {
            var total = RepaintBoundaryCacheHits + RepaintBoundaryCacheMisses;
            return total == 0 ? 0.0 : (double)RepaintBoundaryCacheHits / total;
        }
    }

    /// <summary>Returns how many times the specified RepaintBoundary node's subtree has been recorded.</summary>
    public int GetBoundaryRecordCount(NodeId node)
        => _boundaryCache.TryGetValue(node.RawValue, out var entry) ? entry.RecordCount : 0;

    /// <summary>Attaches or clears rich paragraph typography options (spans, ellipsis, maxLines, weight/style, fallback chain, baseline alignment) for a node.</summary>
    public void SetNodeTextStyle(NodeId node, TextParagraphStyle? style)
    {
        if (node.IsNone) return;
        if (style is null)
        {
            if (!_nodeTextStyles.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            if (_nodeTextStyles.TryGetValue(node.RawValue, out var existing) && existing.ValueEquals(style))
            {
                return;
            }
            _nodeTextStyles[node.RawValue] = style;
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Gets the rich paragraph typography style attached to <paramref name="node"/>, if any.</summary>
    public TextParagraphStyle? GetNodeTextStyle(NodeId node)
        => !node.IsNone && _arena.IsAlive(node) && _nodeTextStyles.TryGetValue(node.RawValue, out var style) ? style : null;

    /// <summary>Enables or disables alphabetic baseline alignment across direct text-bearing children of a FlexRow container.</summary>
    public void SetRowBaselineAlign(NodeId container, bool enabled)
    {
        if (container.IsNone) return;
        var changed = enabled
            ? _baselineAlignedRows.Add(container.RawValue)
            : _baselineAlignedRows.Remove(container.RawValue);
        if (!changed) return;

        if (_arena.IsAlive(container))
        {
            _arena.MarkDirty(container, DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Returns true if alphabetic baseline alignment is enabled for <paramref name="container"/> (either explicitly or via <c>AlignItems == 4</c>).</summary>
    public bool IsRowBaselineAligned(NodeId container)
        => !container.IsNone
            && _arena.IsAlive(container)
            && (_arena.GetLayoutSpec(container).AlignItems == 4 || _baselineAlignedRows.Contains(container.RawValue));

    /// <summary>
    /// Enables or clears clipping for a node's subtree. When <paramref name="radius"/> is negative,
    /// the node's <c>BorderRadius</c> is used automatically (<c>0</c> emits <c>PushClipRect</c>; <c>&gt; 0</c> emits <c>PushClipRRect</c>).
    /// </summary>
    public void SetNodeClip(NodeId node, bool enabled, float radius = -1f, ClipOperation operation = ClipOperation.Intersect)
    {
        if (node.IsNone) return;
        if (!enabled)
        {
            if (!_nodeClips.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            var next = new NodeClipSpec(true, radius, operation);
            if (_nodeClips.TryGetValue(node.RawValue, out var prev) && prev == next)
            {
                return;
            }
            _nodeClips[node.RawValue] = next;
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Gets the clipping specification attached to <paramref name="node"/>, if any.</summary>
    public NodeClipSpec? GetNodeClip(NodeId node)
        => !node.IsNone && _arena.IsAlive(node) && _nodeClips.TryGetValue(node.RawValue, out var clip) ? clip : null;

    /// <summary>
    /// Attaches or clears an arbitrary 2D affine <see cref="Matrix3x2"/> transform around a normalized pivot origin
    /// (<paramref name="originXRatio"/>, <paramref name="originYRatio"/> in <c>[0, 1]</c>, default center <c>(0.5, 0.5)</c>).
    /// </summary>
    public void SetNodeTransform(NodeId node, Matrix3x2? matrix, float originXRatio = 0.5f, float originYRatio = 0.5f)
    {
        if (node.IsNone) return;
        if (matrix is null || matrix.Value == Matrix3x2.Identity)
        {
            if (!_nodeTransforms.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            var next = new NodeTransformSpec(matrix.Value, originXRatio, originYRatio);
            if (_nodeTransforms.TryGetValue(node.RawValue, out var prev) && prev == next)
            {
                return;
            }
            _nodeTransforms[node.RawValue] = next;
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Compositor);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Gets the 2D transform specification attached to <paramref name="node"/>, if any.</summary>
    public NodeTransformSpec? GetNodeTransform(NodeId node)
        => !node.IsNone && _arena.IsAlive(node) && _nodeTransforms.TryGetValue(node.RawValue, out var spec) ? spec : null;

    /// <summary>
    /// Attaches or clears multi-layer <c>box-shadow</c> effects for <paramref name="node"/>.
    /// Layers are defensively copied into an immutable array so steady-state frame recording allocates zero bytes.
    /// </summary>
    public void SetNodeBoxShadows(NodeId node, IReadOnlyList<BoxShadowEffect>? shadows)
    {
        if (node.IsNone) return;
        if (shadows is null || shadows.Count == 0)
        {
            if (!_nodeBoxShadows.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            var copy = new BoxShadowEffect[shadows.Count];
            for (var i = 0; i < shadows.Count; i++) copy[i] = shadows[i];
            _nodeBoxShadows[node.RawValue] = copy;
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Attaches or clears multi-layer <c>box-shadow</c> effects from a span.</summary>
    public void SetNodeBoxShadows(NodeId node, ReadOnlySpan<BoxShadowEffect> shadows)
    {
        if (node.IsNone) return;
        if (shadows.IsEmpty)
        {
            if (!_nodeBoxShadows.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            _nodeBoxShadows[node.RawValue] = shadows.ToArray();
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Attaches or clears a multi-layer <see cref="BoxShadowToken"/> (such as AntD <c>AliasToken.BoxShadow</c>) for <paramref name="node"/>.</summary>
    public void SetNodeBoxShadows(NodeId node, in BoxShadowToken token)
    {
        if (node.IsNone) return;
        if (token.LayerCount == 0)
        {
            if (!_nodeBoxShadows.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            _nodeBoxShadows[node.RawValue] = BoxShadowEffect.FromToken(in token);
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Attaches or clears a single <c>box-shadow</c> effect for <paramref name="node"/>.</summary>
    public void SetNodeBoxShadow(NodeId node, BoxShadowEffect? shadow)
    {
        if (node.IsNone) return;
        if (shadow is null || !shadow.Value.IsVisible)
        {
            if (!_nodeBoxShadows.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            _nodeBoxShadows[node.RawValue] = [shadow.Value];
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Gets the explicit <c>box-shadow</c> layers attached to <paramref name="node"/>, if any.</summary>
    public IReadOnlyList<BoxShadowEffect>? GetNodeBoxShadows(NodeId node)
        => !node.IsNone && _arena.IsAlive(node) && _nodeBoxShadows.TryGetValue(node.RawValue, out var shadows) ? shadows : null;

    /// <summary>Attaches or clears a linear or radial gradient background brush for <paramref name="node"/>.</summary>
    public void SetNodeBackgroundGradient(NodeId node, GradientBrush? gradient)
    {
        if (node.IsNone) return;
        if (gradient is null)
        {
            if (!_nodeGradients.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            _nodeGradients[node.RawValue] = gradient.CreateImmutableSnapshot();
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Gets the gradient background brush attached to <paramref name="node"/>, if any.</summary>
    public GradientBrush? GetNodeBackgroundGradient(NodeId node)
        => !node.IsNone && _arena.IsAlive(node) && _nodeGradients.TryGetValue(node.RawValue, out var grad) ? grad : null;

    /// <summary>Attaches or clears an image source reference for <paramref name="node"/> (resolved via <see cref="Images"/>).</summary>
    public void SetNodeImage(NodeId node, ImageKey key, ImageFit fit = ImageFit.Contain, ImageSampling sampling = ImageSampling.Linear)
    {
        if (node.IsNone) return;
        if (key.IsNone)
        {
            if (!_nodeImages.Remove(node.RawValue))
            {
                return;
            }
        }
        else
        {
            var next = new NodeImageSpec(key, fit, sampling);
            if (_nodeImages.TryGetValue(node.RawValue, out var prev) && prev == next)
            {
                return;
            }
            _nodeImages[node.RawValue] = next;
        }

        if (_arena.IsAlive(node))
        {
            _arena.MarkDirty(node, DirtyFlags.Paint);
        }
        RequestFrameIfOutsidePrePaint();
    }

    /// <summary>Registers <paramref name="image"/> in <see cref="Images"/> under <paramref name="key"/> and attaches it to <paramref name="node"/>.</summary>
    public void SetNodeImage(NodeId node, ImageKey key, DecodedImage image, ImageFit fit = ImageFit.Contain, ImageSampling sampling = ImageSampling.Linear)
    {
        Images.Register(key, image);
        SetNodeImage(node, key, fit, sampling);
    }

    /// <summary>Clears any image source attached to <paramref name="node"/>.</summary>
    public void ClearNodeImage(NodeId node) => SetNodeImage(node, ImageKey.None);

    /// <summary>Gets the image specification attached to <paramref name="node"/>, if any.</summary>
    public NodeImageSpec? GetNodeImage(NodeId node)
        => !node.IsNone && _arena.IsAlive(node) && _nodeImages.TryGetValue(node.RawValue, out var spec) ? spec : null;

    /// <summary>Default single-flight asynchronous image loader bound to <see cref="Images"/> and this pipeline's wake hook.</summary>
    public AsyncImageLoader ImageLoader { get => field ??= new AsyncImageLoader(Images, dispatcher: null, onImageReady: RequestFrame); private set; }

    /// <summary>Replaces the default <see cref="ImageLoader"/> used by declarative <c>&lt;img src=... /&gt;</c> bindings and <c>AntImage</c>.</summary>
    public void SetImageLoader(AsyncImageLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ImageLoader = loader;
    }

    /// <summary>Returns <see langword="true"/> when the calling thread owns this pipeline's <see cref="ReactiveScheduler"/>.</summary>
    public bool CheckUiAccess() => _reactive.CheckAccess();

    /// <summary>Executes <paramref name="action"/> immediately on the UI thread, or queues it for the next frame flush and wakes the loop.</summary>
    public void PostToUiThread(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_reactive.CheckAccess())
        {
            action();
        }
        else
        {
            _reactive.PostToFrame(action);
            RequestFrame();
        }
    }

    public RenderFramePipeline(
        NodeArena arena,
        ReactiveScheduler reactive,
        FlexLayoutEngine layout,
        IRenderBackend backend,
        ImageSourceRegistry? imageRegistry = null,
        AnimationController? animations = null)
    {
        _arena = arena;
        _reactive = reactive;
        _layout = layout;
        _backend = backend;
        Images = imageRegistry ?? new ImageSourceRegistry();
        _lastSeenReactiveNotifications = reactive.TotalNotifications;
        _lastSeenImageRegistryVersion = Images.MutationVersion;

        if (_layout.TextMeasurer is EstimatedTextMeasurer && _backend.TextMeasurer is { } backendMeasurer)
        {
            _layout.TextMeasurer = backendMeasurer;
        }
        _layout.NodeTextMeasurer = this;

        if (animations is not null)
        {
            Animations = animations;
        }

        NodeImageBinding.AttachPipeline(arena, this);
    }

    void IAnimationTransformSink.OnCompositorTransformChanged(NodeId node, in NodeCompositorTransform transform)
    {
        if (node.IsNone) return;
        if (transform.IsIdentity)
        {
            _nodeTransforms.Remove(node.RawValue);
        }
        else
        {
            _nodeTransforms[node.RawValue] = new NodeTransformSpec(
                transform.ToMatrix3x2(),
                transform.OriginXRatio,
                transform.OriginYRatio);
        }
    }

    /// <summary>
    /// Sets a compositor-only visual rubber-band overscroll offset for <paramref name="scrollNode"/>
    /// (applied inside the scroll container's overflow clip with physical-pixel snapping and zero layout cost).
    /// </summary>
    public void SetScrollOverscrollOffset(NodeId scrollNode, float offsetX, float offsetY)
    {
        var ox = float.IsFinite(offsetX) ? offsetX : 0f;
        var oy = float.IsFinite(offsetY) ? offsetY : 0f;
        if (scrollNode.IsNone || !_arena.IsAlive(scrollNode) || (MathF.Abs(ox) <= 0.001f && MathF.Abs(oy) <= 0.001f))
        {
            ClearScrollOverscrollOffset();
            return;
        }

        if (_overscrollNode == scrollNode
            && MathF.Abs(_overscrollOffsetX - ox) <= 0.001f
            && MathF.Abs(_overscrollOffsetY - oy) <= 0.001f)
        {
            return;
        }

        var prev = _overscrollNode;
        _overscrollNode = scrollNode;
        _overscrollOffsetX = ox;
        _overscrollOffsetY = oy;
        if (!prev.IsNone && prev != scrollNode && _arena.IsAlive(prev))
        {
            _arena.MarkDirty(prev, DirtyFlags.Paint);
        }

        _arena.MarkDirty(scrollNode, DirtyFlags.Paint);
        RequestFrame();
    }

    /// <summary>Clears any active visual rubber-band overscroll offset.</summary>
    public void ClearScrollOverscrollOffset()
    {
        if (_overscrollNode.IsNone && _overscrollOffsetX == 0f && _overscrollOffsetY == 0f)
        {
            return;
        }

        var prev = _overscrollNode;
        _overscrollNode = NodeId.None;
        _overscrollOffsetX = 0f;
        _overscrollOffsetY = 0f;
        if (!prev.IsNone && _arena.IsAlive(prev))
        {
            _arena.MarkDirty(prev, DirtyFlags.Paint);
        }

        RequestFrame();
    }

    /// <summary>Optional host wake callback invoked when <see cref="RequestFrame"/> transitions the pending frame flag from 0 to 1.</summary>
    public Action? FrameRequestedHook { get; set; }

    /// <summary>Requests a frame render on the next tick (thread-safe). Used for overlay changes, repaint events, or explicit invalidation.</summary>
    public void RequestFrame()
    {
        if (Interlocked.Exchange(ref _frameRequested, 1) == 0)
        {
            FrameRequestedHook?.Invoke();
        }
    }

    private void RequestFrameIfOutsidePrePaint()
    {
        if (!_isInPrePaintTick)
        {
            RequestFrame();
        }
    }

    /// <summary>Trims idle frame DisplayList scratch buffers and oversized CSS caches when minimized or backgrounded.</summary>
    public void TrimMemory()
    {
        _displayList.Clear();
        _displayList.TrimExcess();
        if (_cssGradientCache is { Count: > 64 })
        {
            _cssGradientCache.Clear();
        }
        if (_cssTextStyleCache is { Count: > 64 })
        {
            _cssTextStyleCache.Clear();
        }
        if (_cssFontMetricsStyleCache is { Count: > 64 })
        {
            _cssFontMetricsStyleCache.Clear();
        }
    }

    /// <summary>Waits for any in-flight pipelined frames on the render backend to finish presenting.</summary>
    public void Flush() => _backend.Flush();

    /// <summary>Returns true if a frame currently has pending reactive updates, dirty nodes, overlay/explicit requests, viewport changes, or active animations.</summary>
    public bool NeedsFrame(NodeId root, float viewportWidth, float viewportHeight, float scaleFactor = 1f)
    {
        if (viewportWidth <= 0f || viewportHeight <= 0f || !_arena.IsAlive(root))
        {
            return false;
        }

        if (Volatile.Read(ref _frameRequested) != 0) return true;
        if (HasActiveAnimations || (AnimationActivePredicate?.Invoke() ?? false)) return true;
        if (FrameActivePredicate?.Invoke() ?? false) return true;
        if (_reactive.HasPendingFrameActions) return true;
        if (_reactive.TotalNotifications != _lastSeenReactiveNotifications) return true;
        if (Images.MutationVersion != _lastSeenImageRegistryVersion) return true;
        if (!_hasRenderedFrame || root != _lastRoot) return true;
        if (viewportWidth != _lastViewportWidth || viewportHeight != _lastViewportHeight || scaleFactor != _lastScaleFactor) return true;
        if (_arena.ActiveCount != _lastActiveNodes) return true;
        if (IsCaretBlinkDue()) return true;

        return _arena.GetDirty(root) != DirtyFlags.None;
    }

    public FrameMetrics TickFrame(NodeId root, float viewportWidth, float viewportHeight, float scaleFactor = 1f)
        => TickFrameCore(root, viewportWidth, viewportHeight, scaleFactor, explicitDeltaMs: -1.0);

    /// <summary>
    /// Executes one pipeline tick while advancing attached <see cref="Animations"/> by an explicit
    /// deterministic <paramref name="deltaMs"/> (milliseconds), avoiding wall-clock dependency.
    /// </summary>
    public FrameMetrics TickFrame(NodeId root, float viewportWidth, float viewportHeight, float scaleFactor, double deltaMs)
    {
        if (!double.IsFinite(deltaMs) || deltaMs < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaMs), deltaMs, "Frame deltaMs must be finite and >= 0.");
        }
        return TickFrameCore(root, viewportWidth, viewportHeight, scaleFactor, explicitDeltaMs: deltaMs);
    }

    private FrameMetrics TickFrameCore(NodeId root, float viewportWidth, float viewportHeight, float scaleFactor, double explicitDeltaMs)
    {
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var t0 = Stopwatch.GetTimestamp();

        // 1. Input stage placeholder (processed by Platform host before TickFrame)
        var tInput = Stopwatch.GetTimestamp();

        // 2. Reactive Flush (always drains queued signal effects so newly dirtied nodes are visible immediately)
        _reactive.FlushFrame();
        _lastSeenReactiveNotifications = _reactive.TotalNotifications;

        var rootAlive = _arena.IsAlive(root);
        if (!rootAlive || viewportWidth <= 0f || viewportHeight <= 0f)
        {
            _wasAnimatingLastTick = false;
            SkippedFrames++;
            var tSkip = Stopwatch.GetTimestamp();
            var allocSkip = GC.GetAllocatedBytesForCurrentThread();
            return new FrameMetrics(
                FrameNumber: RenderedFrames,
                TotalFrameMs: ElapsedMs(t0, tSkip),
                InputMs: ElapsedMs(t0, tInput),
                ReactiveFlushMs: ElapsedMs(tInput, tSkip),
                StyleMs: 0,
                LayoutMs: 0,
                PaintRecordMs: 0,
                GpuSubmitMs: 0,
                ActiveNodes: _arena.ActiveCount,
                NodesLaidOut: 0,
                DrawCommands: 0,
                ManagedAllocatedBytesDelta: Math.Max(0, allocSkip - allocBefore),
                Skipped: true);
        }

        // 2a. Post-reactive hook (coalesces theme invalidations raised before or during FlushFrame before style/layout/paint)
        if (AfterReactiveFlushHook is { } postReactiveFlush)
        {
            postReactiveFlush();
            if (_reactive.HasPendingWork || _reactive.TotalNotifications != _lastSeenReactiveNotifications)
            {
                _reactive.FlushFrame();
                _lastSeenReactiveNotifications = _reactive.TotalNotifications;
            }
        }
        var tReactive = Stopwatch.GetTimestamp();

        // 2b. Advance frame-driven transitions and @keyframes animations using explicit delta or controllable clock
        var animations = Animations;
        var hadControllerAnimations = animations is not null && animations.HasActiveAnimations;
        if (hadControllerAnimations)
        {
            double animDeltaMs;
            if (explicitDeltaMs >= 0.0)
            {
                animDeltaMs = explicitDeltaMs;
                _wasAnimatingLastTick = false;
            }
            else if (AnimationClock is { } clock)
            {
                var nowTs = clock.GetTimestamp();
                animDeltaMs = Math.Max(0.0, (nowTs - _lastAnimationTimestamp) * 1000.0 / clock.TimestampFrequency);
                _lastAnimationTimestamp = nowTs;
                _wasAnimatingLastTick = true;
            }
            else
            {
                var nowTs = Stopwatch.GetTimestamp();
                if (!_wasAnimatingLastTick)
                {
                    animDeltaMs = 0.0;
                    _wasAnimatingLastTick = true;
                }
                else
                {
                    animDeltaMs = ElapsedMs(_lastAnimationTimestamp, nowTs);
                }
                _lastAnimationTimestamp = nowTs;
            }

            LastAnimationStats = animations!.Advance(_arena, animDeltaMs, this);
            if (!animations.HasActiveAnimations)
            {
                _wasAnimatingLastTick = false;
            }
        }
        else
        {
            _wasAnimatingLastTick = false;
            LastAnimationStats = default;
            if (AnimationClock is { } clock)
            {
                _lastAnimationTimestamp = clock.GetTimestamp();
            }
        }

        var viewportChanged = !_hasRenderedFrame
            || root != _lastRoot
            || viewportWidth != _lastViewportWidth
            || viewportHeight != _lastViewportHeight
            || scaleFactor != _lastScaleFactor;
        var treeCountChanged = !_hasRenderedFrame || _arena.ActiveCount != _lastActiveNodes;
        var currentImageVersion = Images.MutationVersion;
        var imageRegistryChanged = !_hasRenderedFrame || currentImageVersion != _lastSeenImageRegistryVersion;
        var scrollIndicatorChanged = AdvanceScrollIndicators(explicitDeltaMs);
        var animationActive = hadControllerAnimations
            || _manualActiveAnimations
            || (Animations?.HasActiveAnimations ?? false)
            || (AnimationActivePredicate?.Invoke() ?? false);
        var caretBlinkToggled = AdvanceCaretBlink(explicitDeltaMs);
        var frameRequested = Volatile.Read(ref _frameRequested) != 0;
        var rootDirty = _arena.GetDirty(root);

        if (!viewportChanged && !treeCountChanged && !imageRegistryChanged && !animationActive && !caretBlinkToggled && !scrollIndicatorChanged && !frameRequested && rootDirty == DirtyFlags.None)
        {
            SkippedFrames++;
            var tSkip = Stopwatch.GetTimestamp();
            var allocSkip = GC.GetAllocatedBytesForCurrentThread();
            return new FrameMetrics(
                FrameNumber: RenderedFrames,
                TotalFrameMs: ElapsedMs(t0, tSkip),
                InputMs: ElapsedMs(t0, tInput),
                ReactiveFlushMs: ElapsedMs(tInput, tReactive),
                StyleMs: 0,
                LayoutMs: 0,
                PaintRecordMs: 0,
                GpuSubmitMs: 0,
                ActiveNodes: _arena.ActiveCount,
                NodesLaidOut: 0,
                DrawCommands: 0,
                ManagedAllocatedBytesDelta: Math.Max(0, allocSkip - allocBefore),
                Skipped: true);
        }

        // Consume explicit request before recording so any invalidation triggered after layout/during paint schedules the next frame,
        // while node-level style/text/clip mutations performed inside pre-paint hooks are laid out and painted in this frame.
        Interlocked.Exchange(ref _frameRequested, 0);

        LayoutPassStats layoutStats;
        long tStyle;
        long tLayout;
        LayoutStyleTable? layoutExtTable;
        _isInPrePaintTick = true;
        try
        {
            if (viewportChanged || treeCountChanged)
            {
                _arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
            }

            if (viewportChanged)
            {
                StyleResolver.SetViewportSize(_arena, viewportWidth, viewportHeight);
                if (StyleRecalcHook is null && StyleResolver.HasViewportOrMediaDependencies(_arena))
                {
                    StyleResolver.ResolveDirtyTree(_arena, root);
                }
            }

            // 3. Incremental Style Recalc
            StyleRecalcHook?.Invoke();
            tStyle = Stopwatch.GetTimestamp();

            // Snapshot RepaintBoundary dirtiness BEFORE layout clears Layout/SubtreeDirty flags.
            PrepareRepaintBoundariesBeforeLayout(invalidateAllForImageMutation: imageRegistryChanged);
            if (treeCountChanged)
            {
                PruneDeadNodeMetadata();
            }

            // 4. Incremental Pure C# Flexbox Layout
            layoutStats = _layout.ComputeLayout(_arena, root, viewportWidth, viewportHeight);
            tLayout = Stopwatch.GetTimestamp();

            LayoutStyleTable.TryGetTable(_arena, out layoutExtTable);

            // Invalidate any RepaintBoundary whose size, box insets, scroll state, or subtree node count changed during layout/mutation.
            ValidateRepaintBoundariesAfterLayout(treeCountChanged, layoutExtTable);
        }
        finally
        {
            _isInPrePaintTick = false;
        }

        // 5. Paint -> Record platform-agnostic DisplayList IR (reusing clean RepaintBoundary subtrees)
        _displayList.Clear();
        _displayList.ClearColorRgba = ClearColorRgba;
        _displayList.ImageRegistry = Images;
        for (var i = 0; i < _retiredBoundaryIds.Count; i++)
        {
            _displayList.RetireLayer(_retiredBoundaryIds[i]);
        }
        _retiredBoundaryIds.Clear();
        _deferredFixedNodes.Clear();

        _promotedZNodes.Clear();
        _currentScaleFactor = scaleFactor > 0f && float.IsFinite(scaleFactor) ? scaleFactor : 1f;
        var paintFeatureMask = StyleResolver.GetPaintFeatureMask(_arena);
        _hasStyleCompositorTransforms = (paintFeatureMask & 1) != 0;
        _hasStyleVisibilityHidden = (paintFeatureMask & 2) != 0;
        _hasStyleCornerRadii = (paintFeatureMask & 4) != 0;
        _hasStyleBackdropBlur = (paintFeatureMask & 8) != 0;
        _hasStyleBoxShadows = (paintFeatureMask & 16) != 0;
        _hasStyleTypographyExtras = (paintFeatureMask & 32) != 0;
        UnderlayPaintHook?.Invoke(_displayList);
        RecordSubtree(
            root,
            _displayList,
            layoutExtTable,
            _deferredFixedNodes,
            originOffsetX: 0f,
            originOffsetY: 0f,
            allowBoundaryCache: true,
            inheritedBaselineTarget: float.NaN,
            overflowClipDepth: 0);

        // Flush any remaining positive z-index nodes promoted out of non-stacking-context containers in z-index order.
        if (_promotedZNodes.Count > 0)
        {
            FlushPromotedZNodes(0, int.MaxValue, _displayList, layoutExtTable, _deferredFixedNodes, overflowClipDepth: 0);
        }

        // Record any remaining position: fixed subtrees encountered inside overflow: hidden|scroll containers
        // sorted by ascending z-index so stacking order is deterministic.
        if (_deferredFixedNodes.Count > 0)
        {
            FlushDeferredFixedBelowZ(_deferredFixedNodes, int.MaxValue, layoutExtTable);
            _deferredFixedNodes.Clear();
        }

        OverlayPaintHook?.Invoke(_displayList);
        var tPaint = Stopwatch.GetTimestamp();

        // 6. Submit to NImpeller (Native) or WebGPU/WebGL2 (WASM)
        _backend.SubmitFrame(_displayList, viewportWidth, viewportHeight, scaleFactor);
        var tSubmit = Stopwatch.GetTimestamp();

        _hasRenderedFrame = true;
        _lastRoot = root;
        _lastViewportWidth = viewportWidth;
        _lastViewportHeight = viewportHeight;
        _lastScaleFactor = scaleFactor;
        _lastActiveNodes = _arena.ActiveCount;
        _lastSeenImageRegistryVersion = currentImageVersion;

        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        var metrics = new FrameMetrics(
            FrameNumber: ++RenderedFrames,
            TotalFrameMs: ElapsedMs(t0, tSubmit),
            InputMs: ElapsedMs(t0, tInput),
            ReactiveFlushMs: ElapsedMs(tInput, tReactive),
            StyleMs: ElapsedMs(tReactive, tStyle),
            LayoutMs: ElapsedMs(tStyle, tLayout),
            PaintRecordMs: ElapsedMs(tLayout, tPaint),
            GpuSubmitMs: ElapsedMs(tPaint, tSubmit),
            ActiveNodes: _arena.ActiveCount,
            NodesLaidOut: layoutStats.NodesLaidOut,
            DrawCommands: _displayList.CommandCount,
            ManagedAllocatedBytesDelta: Math.Max(0, allocAfter - allocBefore),
            Skipped: false);

        MetricsHistory.Push(in metrics);
        return metrics;
    }

    private void PrepareRepaintBoundariesBeforeLayout(bool invalidateAllForImageMutation)
    {
        if (_boundaryCache.Count == 0) return;

        _pruneScratch.Clear();
        foreach (var kv in _boundaryCache)
        {
            var entry = kv.Value;
            if (!_arena.IsAlive(entry.NodeId)
                || (_arena.GetBoundaries(entry.NodeId) & NodeBoundaryFlags.RepaintBoundary) == 0)
            {
                _pruneScratch.Add(kv.Key);
                continue;
            }

            if (invalidateAllForImageMutation
                || (_arena.GetDirty(entry.NodeId) & BoundaryInvalidateMask) != 0)
            {
                entry.IsDirty = true;
            }
        }

        for (var i = 0; i < _pruneScratch.Count; i++)
        {
            var deadId = _pruneScratch[i];
            _boundaryCache.Remove(deadId);
            _retiredBoundaryIds.Add(deadId);
        }
    }

    private void ValidateRepaintBoundariesAfterLayout(bool treeCountChanged, LayoutStyleTable? layoutExtTable)
    {
        if (_boundaryCache.Count == 0) return;

        foreach (var entry in _boundaryCache.Values)
        {
            if (entry.IsDirty) continue;

            ref var box = ref _arena.GetBoxModel(entry.NodeId);
            if (box.BorderBox.Width != entry.LastWidth
                || box.BorderBox.Height != entry.LastHeight
                || box.Padding != entry.LastPadding
                || box.Border != entry.LastBorder)
            {
                entry.IsDirty = true;
                continue;
            }

            if (layoutExtTable is not null)
            {
                layoutExtTable.TryGetOverflowAndScroll(entry.NodeId, out var ovX, out var ovY, out var sx, out var sy, out _);
                if (ovX != entry.LastOverflowX
                    || ovY != entry.LastOverflowY
                    || sx != entry.LastScrollOffsetX
                    || sy != entry.LastScrollOffsetY)
                {
                    entry.IsDirty = true;
                    continue;
                }
            }

            if (treeCountChanged && CountSubtreeNodes(entry.NodeId) != entry.LastSubtreeNodeCount)
            {
                entry.IsDirty = true;
            }
        }
    }

    private int CountSubtreeNodes(NodeId node)
    {
        if (!_arena.IsAlive(node)) return 0;
        var count = 1;
        var child = _arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            count += CountSubtreeNodes(child);
            child = _arena.GetTopology(child).NextSibling;
        }
        return count;
    }

    private void PruneDeadNodeMetadata()
    {
        if (_nodeTextStyles.Count > 0)
        {
            _pruneScratch.Clear();
            foreach (var rawId in _nodeTextStyles.Keys)
            {
                if (!_arena.IsAlive(new NodeId(rawId)))
                {
                    _pruneScratch.Add(rawId);
                }
            }
            for (var i = 0; i < _pruneScratch.Count; i++)
            {
                _nodeTextStyles.Remove(_pruneScratch[i]);
            }
        }

        if (_baselineAlignedRows.Count > 0)
        {
            _pruneScratch.Clear();
            foreach (var rawId in _baselineAlignedRows)
            {
                if (!_arena.IsAlive(new NodeId(rawId)))
                {
                    _pruneScratch.Add(rawId);
                }
            }
            for (var i = 0; i < _pruneScratch.Count; i++)
            {
                _baselineAlignedRows.Remove(_pruneScratch[i]);
            }
        }

        if (_nodeClips.Count > 0)
        {
            _pruneScratch.Clear();
            foreach (var rawId in _nodeClips.Keys)
            {
                if (!_arena.IsAlive(new NodeId(rawId)))
                {
                    _pruneScratch.Add(rawId);
                }
            }
            for (var i = 0; i < _pruneScratch.Count; i++)
            {
                _nodeClips.Remove(_pruneScratch[i]);
            }
        }

        if (_nodeTransforms.Count > 0)
        {
            _pruneScratch.Clear();
            foreach (var rawId in _nodeTransforms.Keys)
            {
                if (!_arena.IsAlive(new NodeId(rawId)))
                {
                    _pruneScratch.Add(rawId);
                }
            }
            for (var i = 0; i < _pruneScratch.Count; i++)
            {
                _nodeTransforms.Remove(_pruneScratch[i]);
            }
        }

        if (_nodeBoxShadows.Count > 0)
        {
            _pruneScratch.Clear();
            foreach (var rawId in _nodeBoxShadows.Keys)
            {
                if (!_arena.IsAlive(new NodeId(rawId)))
                {
                    _pruneScratch.Add(rawId);
                }
            }
            for (var i = 0; i < _pruneScratch.Count; i++)
            {
                _nodeBoxShadows.Remove(_pruneScratch[i]);
            }
        }

        if (_nodeGradients.Count > 0)
        {
            _pruneScratch.Clear();
            foreach (var rawId in _nodeGradients.Keys)
            {
                if (!_arena.IsAlive(new NodeId(rawId)))
                {
                    _pruneScratch.Add(rawId);
                }
            }
            for (var i = 0; i < _pruneScratch.Count; i++)
            {
                _nodeGradients.Remove(_pruneScratch[i]);
            }
        }

        if (_nodeImages.Count > 0)
        {
            _pruneScratch.Clear();
            foreach (var rawId in _nodeImages.Keys)
            {
                if (!_arena.IsAlive(new NodeId(rawId)))
                {
                    _pruneScratch.Add(rawId);
                }
            }
            for (var i = 0; i < _pruneScratch.Count; i++)
            {
                _nodeImages.Remove(_pruneScratch[i]);
            }
        }

        if (_scrollIndicators.Count > 0)
        {
            for (var i = _scrollIndicators.Count - 1; i >= 0; i--)
            {
                if (!_arena.IsAlive(_scrollIndicators[i].Node))
                {
                    _scrollIndicators.RemoveAt(i);
                }
            }
            if (_scrollIndicators.Count == 0)
            {
                _hasScrollIndicatorTimestamp = false;
            }
        }

        NodeImageBinding.PruneDeadEntries(_arena);
    }

    private LayoutRect ComputeSaveLayerBounds(
        NodeId node,
        in LayoutRect borderBox,
        LayoutStyleTable? layoutExtTable,
        float originOffsetX,
        float originOffsetY,
        BoxShadowEffect[]? explicitShadows,
        bool hasStyledShadows,
        in BoxShadowToken styledShadowToken)
    {
        var minX = borderBox.X;
        var minY = borderBox.Y;
        var maxX = borderBox.X + borderBox.Width;
        var maxY = borderBox.Y + borderBox.Height;

        ExpandBoundsForShadows(in borderBox, explicitShadows, hasStyledShadows, in styledShadowToken, ref minX, ref minY, ref maxX, ref maxY);

        var clipsChildren = false;
        if (_nodeClips.Count > 0
            && _nodeClips.TryGetValue(node.RawValue, out var clipSpec)
            && clipSpec.Enabled
            && clipSpec.Operation == ClipOperation.Intersect)
        {
            clipsChildren = true;
        }
        else if (layoutExtTable is not null
            && layoutExtTable.TryGetOverflowAndScroll(node, out var ovX, out var ovY, out _, out _, out _)
            && (ovX != OverflowMode.Visible || ovY != OverflowMode.Visible))
        {
            clipsChildren = true;
        }

        if (!clipsChildren)
        {
            var identity = Matrix3x2.Identity;
            var child = _arena.GetTopology(node).FirstChild;
            while (!child.IsNone)
            {
                ExpandBoundsForSubtree(child, layoutExtTable, originOffsetX, originOffsetY, in identity, ref minX, ref minY, ref maxX, ref maxY);
                child = _arena.GetTopology(child).NextSibling;
            }
        }

        return new LayoutRect(minX, minY, MathF.Max(0f, maxX - minX), MathF.Max(0f, maxY - minY));
    }

    private void ExpandBoundsForSubtree(
        NodeId node,
        LayoutStyleTable? layoutExtTable,
        float originOffsetX,
        float originOffsetY,
        in Matrix3x2 parentTransform,
        ref float minX,
        ref float minY,
        ref float maxX,
        ref float maxY)
    {
        if (!_arena.IsAlive(node)) return;
        if (layoutExtTable is not null && layoutExtTable.IsDisplayNone(node)) return;

        ref var box = ref _arena.GetBoxModel(node);
        ref var visual = ref _arena.GetVisualStyle(node);
        var localBox = new LayoutRect(
            box.BorderBox.X - originOffsetX,
            box.BorderBox.Y - originOffsetY,
            box.BorderBox.Width,
            box.BorderBox.Height);

        var cMinX = localBox.X;
        var cMinY = localBox.Y;
        var cMaxX = localBox.X + localBox.Width;
        var cMaxY = localBox.Y + localBox.Height;

        BoxShadowEffect[]? childExplicit = null;
        var hasChildExplicit = _nodeBoxShadows.Count > 0
            && _nodeBoxShadows.TryGetValue(node.RawValue, out childExplicit)
            && childExplicit is { Length: > 0 };
        var childStyled = BoxShadowToken.None;
        var hasChildStyled = !hasChildExplicit && StyleResolver.TryGetComputedBoxShadow(_arena, node, out childStyled);
        ExpandBoundsForShadows(in localBox, childExplicit, hasChildStyled, in childStyled, ref cMinX, ref cMinY, ref cMaxX, ref cMaxY);

        NodeTransformSpec matrixSpec = default;
        var hasMatrix = _nodeTransforms.Count > 0 && _nodeTransforms.TryGetValue(node.RawValue, out matrixSpec);
        if (!hasMatrix && _hasStyleCompositorTransforms && StyleResolver.TryGetCompositorTransform(_arena, node, out var styleTransform))
        {
            matrixSpec = new NodeTransformSpec(styleTransform.ToMatrix3x2(), styleTransform.OriginXRatio, styleTransform.OriginYRatio);
            hasMatrix = true;
        }

        Matrix3x2 nodeTransform;
        if (hasMatrix)
        {
            var localMatrix = ComposeNodeTransformMatrix(in localBox, visual.TranslateX, visual.TranslateY, in matrixSpec);
            nodeTransform = localMatrix * parentTransform;
        }
        else if (visual.TranslateX != 0f || visual.TranslateY != 0f)
        {
            nodeTransform = Matrix3x2.CreateTranslation(visual.TranslateX, visual.TranslateY) * parentTransform;
        }
        else
        {
            nodeTransform = parentTransform;
        }

        if (nodeTransform.IsIdentity)
        {
            minX = MathF.Min(minX, cMinX);
            minY = MathF.Min(minY, cMinY);
            maxX = MathF.Max(maxX, cMaxX);
            maxY = MathF.Max(maxY, cMaxY);
        }
        else
        {
            var p0 = Vector2.Transform(new Vector2(cMinX, cMinY), nodeTransform);
            var p1 = Vector2.Transform(new Vector2(cMaxX, cMinY), nodeTransform);
            var p2 = Vector2.Transform(new Vector2(cMaxX, cMaxY), nodeTransform);
            var p3 = Vector2.Transform(new Vector2(cMinX, cMaxY), nodeTransform);
            minX = MathF.Min(minX, MathF.Min(MathF.Min(p0.X, p1.X), MathF.Min(p2.X, p3.X)));
            minY = MathF.Min(minY, MathF.Min(MathF.Min(p0.Y, p1.Y), MathF.Min(p2.Y, p3.Y)));
            maxX = MathF.Max(maxX, MathF.Max(MathF.Max(p0.X, p1.X), MathF.Max(p2.X, p3.X)));
            maxY = MathF.Max(maxY, MathF.Max(MathF.Max(p0.Y, p1.Y), MathF.Max(p2.Y, p3.Y)));
        }

        var clipsChildren = (_nodeClips.Count > 0
                && _nodeClips.TryGetValue(node.RawValue, out var clipSpec)
                && clipSpec.Enabled
                && clipSpec.Operation == ClipOperation.Intersect)
            || (layoutExtTable is not null
                && layoutExtTable.TryGetOverflowAndScroll(node, out var ovX, out var ovY, out _, out _, out _)
                && (ovX != OverflowMode.Visible || ovY != OverflowMode.Visible));

        if (!clipsChildren)
        {
            var child = _arena.GetTopology(node).FirstChild;
            while (!child.IsNone)
            {
                ExpandBoundsForSubtree(child, layoutExtTable, originOffsetX, originOffsetY, in nodeTransform, ref minX, ref minY, ref maxX, ref maxY);
                child = _arena.GetTopology(child).NextSibling;
            }
        }
    }

    private static void ExpandBoundsForShadows(
        in LayoutRect localBox,
        BoxShadowEffect[]? explicitShadows,
        bool hasStyledShadows,
        in BoxShadowToken styledShadowToken,
        ref float minX,
        ref float minY,
        ref float maxX,
        ref float maxY)
    {
        if (explicitShadows is { Length: > 0 })
        {
            for (var i = 0; i < explicitShadows.Length; i++)
            {
                ref readonly var s = ref explicitShadows[i];
                if (s.Inset) continue;
                var pad = (s.BlurRadius * 1.5f) + MathF.Max(0f, s.SpreadRadius) + 2f;
                minX = MathF.Min(minX, localBox.X + s.OffsetX - pad);
                minY = MathF.Min(minY, localBox.Y + s.OffsetY - pad);
                maxX = MathF.Max(maxX, localBox.X + localBox.Width + s.OffsetX + pad);
                maxY = MathF.Max(maxY, localBox.Y + localBox.Height + s.OffsetY + pad);
            }
        }
        else if (hasStyledShadows)
        {
            Span<BoxShadowEffect> styledLayers = stackalloc BoxShadowEffect[3];
            var layerCount = BoxShadowEffect.CopyFromToken(in styledShadowToken, styledLayers);
            for (var i = 0; i < layerCount; i++)
            {
                ref readonly var s = ref styledLayers[i];
                if (s.Inset) continue;
                var pad = (s.BlurRadius * 1.5f) + MathF.Max(0f, s.SpreadRadius) + 2f;
                minX = MathF.Min(minX, localBox.X + s.OffsetX - pad);
                minY = MathF.Min(minY, localBox.Y + s.OffsetY - pad);
                maxX = MathF.Max(maxX, localBox.X + localBox.Width + s.OffsetX + pad);
                maxY = MathF.Max(maxY, localBox.Y + localBox.Height + s.OffsetY + pad);
            }
        }
    }

    private static Matrix3x2 ComposeNodeTransformMatrix(
        in LayoutRect localBounds,
        float translateX,
        float translateY,
        in NodeTransformSpec spec)
    {
        var pivotX = localBounds.X + (localBounds.Width * spec.OriginXRatio);
        var pivotY = localBounds.Y + (localBounds.Height * spec.OriginYRatio);
        var centered = Matrix3x2.CreateTranslation(-pivotX, -pivotY)
            * spec.Matrix
            * Matrix3x2.CreateTranslation(pivotX, pivotY);
        if (translateX != 0f || translateY != 0f)
        {
            centered *= Matrix3x2.CreateTranslation(translateX, translateY);
        }
        return centered;
    }

    private void RecordSubtree(
        NodeId node,
        DisplayList target,
        LayoutStyleTable? layoutExtTable,
        List<NodeId> deferredFixedSink,
        float originOffsetX,
        float originOffsetY,
        bool allowBoundaryCache,
        float inheritedBaselineTarget,
        int overflowClipDepth)
    {
        if (!_arena.IsAlive(node)) return;
        if (layoutExtTable is not null && layoutExtTable.IsDisplayNone(node)) return;

        if (overflowClipDepth > 0
            && layoutExtTable is not null
            && layoutExtTable.TryGetOverflowAndScroll(node, out _, out _, out _, out _, out var nodePosition)
            && nodePosition == PositionType.Fixed)
        {
            deferredFixedSink.Add(node);
            return;
        }

        ref var box = ref _arena.GetBoxModel(node);
        ref var visual = ref _arena.GetVisualStyle(node);
        var hasTranslate = visual.TranslateX != 0f || visual.TranslateY != 0f;
        NodeTransformSpec matrixSpec = default;
        var hasMatrixTransform = _nodeTransforms.Count > 0 && _nodeTransforms.TryGetValue(node.RawValue, out matrixSpec);
        if (!hasMatrixTransform && _hasStyleCompositorTransforms && StyleResolver.TryGetCompositorTransform(_arena, node, out var styleTransform))
        {
            matrixSpec = new NodeTransformSpec(styleTransform.ToMatrix3x2(), styleTransform.OriginXRatio, styleTransform.OriginYRatio);
            hasMatrixTransform = true;
        }

        if (allowBoundaryCache && (_arena.GetBoundaries(node) & NodeBoundaryFlags.RepaintBoundary) != 0)
        {
            var layerId = node.RawValue;
            if (!_boundaryCache.TryGetValue(layerId, out var entry))
            {
                entry = new BoundaryCacheEntry { NodeId = node, IsDirty = true };
                _boundaryCache[layerId] = entry;
            }

            var inOverflowClip = overflowClipDepth > 0;
            if (entry.LastInOverflowClip != inOverflowClip)
            {
                entry.IsDirty = true;
            }

            if (entry.IsDirty)
            {
                RepaintBoundaryCacheMisses++;
                entry.Version++;
                entry.RecordCount++;
                entry.DisplayList.Clear();
                entry.DeferredFixedNodes.Clear();
                RecordNodeContent(
                    node,
                    entry.DisplayList,
                    layoutExtTable,
                    entry.DeferredFixedNodes,
                    originOffsetX: box.BorderBox.X,
                    originOffsetY: box.BorderBox.Y,
                    includeSelfCompositorState: false,
                    inheritedBaselineTarget: float.NaN,
                    overflowClipDepth: overflowClipDepth);
                entry.LastWidth = box.BorderBox.Width;
                entry.LastHeight = box.BorderBox.Height;
                entry.LastPadding = box.Padding;
                entry.LastBorder = box.Border;
                entry.LastSubtreeNodeCount = CountSubtreeNodes(node);
                entry.LastInOverflowClip = inOverflowClip;
                if (layoutExtTable is not null)
                {
                    layoutExtTable.TryGetOverflowAndScroll(
                        node,
                        out entry.LastOverflowX,
                        out entry.LastOverflowY,
                        out entry.LastScrollOffsetX,
                        out entry.LastScrollOffsetY,
                        out _);
                }
                else
                {
                    entry.LastOverflowX = OverflowMode.Visible;
                    entry.LastOverflowY = OverflowMode.Visible;
                    entry.LastScrollOffsetX = 0f;
                    entry.LastScrollOffsetY = 0f;
                }
                entry.IsDirty = false;
            }
            else
            {
                RepaintBoundaryCacheHits++;
                _arena.ClearDirty(node, ClearAfterRenderMask);
            }

            // Forward any deferred position: fixed descendants captured inside this RepaintBoundary
            // on both cache misses and cache hits so they remain unclipped and viewport-anchored.
            for (var i = 0; i < entry.DeferredFixedNodes.Count; i++)
            {
                var fixedNode = entry.DeferredFixedNodes[i];
                if (_arena.IsAlive(fixedNode))
                {
                    deferredFixedSink.Add(fixedNode);
                }
            }

            // Always register the cached layer IR (and any nested RepaintBoundary layers referenced inside it)
            // on the root frame DisplayList so backends can build/composite nested boundaries even on cache hits.
            _displayList.RegisterLayer(layerId, entry.DisplayList);
            if (!entry.IsDirty)
            {
                RegisterNestedBoundaryLayers(entry.DisplayList);
            }

            var localRect = new LayoutRect(
                box.BorderBox.X - originOffsetX,
                box.BorderBox.Y - originOffsetY,
                box.BorderBox.Width,
                box.BorderBox.Height);
            var pushedTransform = false;
            if (hasMatrixTransform)
            {
                target.PushTransform(ComposeNodeTransformMatrix(in localRect, visual.TranslateX, visual.TranslateY, in matrixSpec));
                pushedTransform = true;
            }
            else if (hasTranslate)
            {
                target.PushTransform(visual.TranslateX, visual.TranslateY);
                pushedTransform = true;
            }

            target.DrawLayer(localRect, layerId, entry.Version, visual.Opacity);
            if (pushedTransform) target.PopTransform();
            return;
        }

        RecordNodeContent(
            node,
            target,
            layoutExtTable,
            deferredFixedSink,
            originOffsetX,
            originOffsetY,
            includeSelfCompositorState: true,
            inheritedBaselineTarget,
            overflowClipDepth);
    }

    private void RecordNodeContent(
        NodeId node,
        DisplayList target,
        LayoutStyleTable? layoutExtTable,
        List<NodeId> deferredFixedSink,
        float originOffsetX,
        float originOffsetY,
        bool includeSelfCompositorState,
        float inheritedBaselineTarget,
        int overflowClipDepth)
    {
        ref var box = ref _arena.GetBoxModel(node);
        ref var visual = ref _arena.GetVisualStyle(node);

        var borderBox = new LayoutRect(
            box.BorderBox.X - originOffsetX,
            box.BorderBox.Y - originOffsetY,
            box.BorderBox.Width,
            box.BorderBox.Height);

        var stickyDx = 0f;
        var stickyDy = 0f;
        if (layoutExtTable is not null)
        {
            var selfExt = LayoutStyleTable.GetStyle(_arena, node);
            if (selfExt.Position == PositionType.Sticky)
            {
                ComputeStickyOffset(node, in box.BorderBox, in selfExt, out stickyDx, out stickyDy);
            }
        }

        var pushedTransform = false;
        if (includeSelfCompositorState || stickyDx != 0f || stickyDy != 0f)
        {
            var effTx = (includeSelfCompositorState ? visual.TranslateX : 0f) + stickyDx;
            var effTy = (includeSelfCompositorState ? visual.TranslateY : 0f) + stickyDy;
            NodeTransformSpec matrixSpec = default;
            var hasMatrix = includeSelfCompositorState && _nodeTransforms.Count > 0 && _nodeTransforms.TryGetValue(node.RawValue, out matrixSpec);
            if (includeSelfCompositorState && !hasMatrix && _hasStyleCompositorTransforms && StyleResolver.TryGetCompositorTransform(_arena, node, out var styleTransform))
            {
                matrixSpec = new NodeTransformSpec(styleTransform.ToMatrix3x2(), styleTransform.OriginXRatio, styleTransform.OriginYRatio);
                hasMatrix = true;
            }
            if (hasMatrix)
            {
                target.PushTransform(ComposeNodeTransformMatrix(in borderBox, effTx, effTy, in matrixSpec));
                pushedTransform = true;
            }
            else if (effTx != 0f || effTy != 0f)
            {
                target.PushTransform(effTx, effTy);
                pushedTransform = true;
            }
        }

        var hasPaintStyleEffects = _hasStyleVisibilityHidden
            || _hasStyleCornerRadii
            || _hasStyleBackdropBlur
            || _hasStyleBoxShadows;
        ComputedStyle computedPaintStyle = default;
        var hasComputedPaintStyle = hasPaintStyleEffects
            && StyleResolver.TryGetComputedStyle(_arena, node, out computedPaintStyle);
        var isSelfHidden = hasComputedPaintStyle && computedPaintStyle.Visibility == CssVisibility.Hidden;
        CornerRadii cornerRadii = default;
        var hasCornerRadii = !isSelfHidden
            && hasComputedPaintStyle
            && _hasStyleCornerRadii
            && (computedPaintStyle.BorderRadius > 0f || computedPaintStyle.CornerRadii.HasAnyOverride);
        if (hasCornerRadii)
        {
            cornerRadii = computedPaintStyle.CornerRadii;
        }
        var backdropBlurRadius = hasComputedPaintStyle ? computedPaintStyle.BackdropBlurRadius : 0f;
        var hasBackdropBlur = !isSelfHidden
            && _hasStyleBackdropBlur
            && borderBox.Width > 0f
            && borderBox.Height > 0f
            && backdropBlurRadius > 0.05f;
        CornerRadii backdropBlurRadii = default;
        if (hasBackdropBlur)
        {
            var baseRadius = MathF.Max(0f, visual.BorderRadius);
            backdropBlurRadii = hasCornerRadii
                ? CornerRadii.AllFour(
                    MathF.Max(0f, cornerRadii.ResolveTopLeft(baseRadius)),
                    MathF.Max(0f, cornerRadii.ResolveTopRight(baseRadius)),
                    MathF.Max(0f, cornerRadii.ResolveBottomRight(baseRadius)),
                    MathF.Max(0f, cornerRadii.ResolveBottomLeft(baseRadius)))
                : (baseRadius > 0f ? CornerRadii.AllFour(baseRadius, baseRadius, baseRadius, baseRadius) : default);
        }

        BoxShadowEffect[]? explicitShadows = null;
        var hasExplicitShadows = _nodeBoxShadows.Count > 0
            && _nodeBoxShadows.TryGetValue(node.RawValue, out explicitShadows)
            && explicitShadows is { Length: > 0 };
        var styledShadowToken = hasComputedPaintStyle ? computedPaintStyle.BoxShadow : BoxShadowToken.None;
        var hasStyledShadows = !hasExplicitShadows
            && _hasStyleBoxShadows
            && hasComputedPaintStyle
            && styledShadowToken.LayerCount > 0;

        var pushedSaveLayer = includeSelfCompositorState && visual.Opacity < 0.999f;
        if (pushedSaveLayer && hasBackdropBlur)
        {
            // Sample and blur the live parent backdrop BEFORE entering the isolated transparent SaveLayer.
            target.DrawBackdropBlurRRect(borderBox, backdropBlurRadii, backdropBlurRadius, Math.Clamp(visual.Opacity, 0f, 1f));
        }
        if (pushedSaveLayer)
        {
            var saveLayerBounds = ComputeSaveLayerBounds(
                node,
                in borderBox,
                layoutExtTable,
                originOffsetX,
                originOffsetY,
                explicitShadows,
                hasStyledShadows,
                in styledShadowToken);
            target.PushSaveLayer(saveLayerBounds, Math.Clamp(visual.Opacity, 0f, 1f));
        }

        // 1. Outer box-shadows (painted behind element background in CSS back-to-front order)
        if (!isSelfHidden && hasExplicitShadows)
        {
            for (var i = explicitShadows!.Length - 1; i >= 0; i--)
            {
                if (!explicitShadows[i].Inset)
                {
                    target.DrawBoxShadow(borderBox, visual.BorderRadius, in explicitShadows[i]);
                }
            }
        }
        else if (!isSelfHidden && hasStyledShadows)
        {
            Span<BoxShadowEffect> styledLayers = stackalloc BoxShadowEffect[3];
            var layerCount = BoxShadowEffect.CopyFromToken(in styledShadowToken, styledLayers);
            for (var i = layerCount - 1; i >= 0; i--)
            {
                if (!styledLayers[i].Inset)
                {
                    target.DrawBoxShadow(borderBox, visual.BorderRadius, in styledLayers[i]);
                }
            }
        }

        // 1b. Real-time backdrop blur (CSS backdrop-filter: blur(<px>), painted behind element's own translucent background)
        if (hasBackdropBlur && !pushedSaveLayer)
        {
            target.DrawBackdropBlurRRect(borderBox, backdropBlurRadii, backdropBlurRadius);
        }

        // 2. Solid background color (paints underneath gradient if gradient has translucent stops)
        if (!isSelfHidden && (visual.BackgroundRgba >> 24) != 0)
        {
            if (hasCornerRadii)
                target.DrawRRect(borderBox, visual.BorderRadius, visual.BackgroundRgba, cornerRadii);
            else if (visual.BorderRadius > 0f)
                target.DrawRRect(borderBox, visual.BorderRadius, visual.BackgroundRgba);
            else
                target.DrawRect(borderBox, visual.BackgroundRgba);
        }

        // 3. Linear or radial gradient background (explicit API override or CSS linear-gradient/radial-gradient)
        GradientBrush? nodeGradient = null;
        if (!isSelfHidden && _nodeGradients.Count > 0 && _nodeGradients.TryGetValue(node.RawValue, out var explicitGrad))
        {
            nodeGradient = explicitGrad;
        }
        else if (!isSelfHidden && StyleResolver.TryGetComputedBackgroundGradient(_arena, node, out var cssGrad) && !string.IsNullOrEmpty(cssGrad))
        {
            nodeGradient = ResolveCachedCssGradient(cssGrad);
        }
        if (nodeGradient is not null)
        {
            target.DrawGradientRRect(borderBox, visual.BorderRadius, nodeGradient);
        }

        // 3b. Image texture content (drawn inside padding-box / border-box with optional rounded clip)
        if (_nodeImages.Count > 0 && _nodeImages.TryGetValue(node.RawValue, out var nodeImageSpec) && !nodeImageSpec.Key.IsNone)
        {
            var imgRect = box.Border.Horizontal > 0f || box.Border.Vertical > 0f
                ? new LayoutRect(
                    borderBox.X + box.Border.Left,
                    borderBox.Y + box.Border.Top,
                    MathF.Max(0f, borderBox.Width - box.Border.Horizontal),
                    MathF.Max(0f, borderBox.Height - box.Border.Vertical))
                : borderBox;
            var imgRadius = box.Border.Horizontal > 0f || box.Border.Vertical > 0f
                ? LayoutStyleTable.ComputeInnerClipRadius(visual.BorderRadius, in box.Border)
                : visual.BorderRadius;

            if (Images.TryGet(nodeImageSpec.Key, out var decodedImg, out var imgVersion) && decodedImg is not null)
            {
                target.DrawImage(imgRect, nodeImageSpec.Key, decodedImg, nodeImageSpec.Fit, nodeImageSpec.Sampling, imgRadius, opacity: 1f, imageVersion: imgVersion);
            }
            else
            {
                target.DrawImage(imgRect, nodeImageSpec.Key, nodeImageSpec.Fit, nodeImageSpec.Sampling, imgRadius, opacity: 1f);
            }
        }

        // 3c. Native GPU vector path content (SVG icons, progress rings, illustrations)
        var pathTable = VectorPathTable.TryGetFor(_arena);
        if (pathTable is not null && pathTable.Count > 0 && pathTable.TryGet(_arena, node, out var vectorSpec) && vectorSpec is not null)
        {
            var pathRect = box.Border.Horizontal > 0f || box.Border.Vertical > 0f || box.Padding.Horizontal > 0f || box.Padding.Vertical > 0f
                ? new LayoutRect(
                    borderBox.X + box.Border.Left + box.Padding.Left,
                    borderBox.Y + box.Border.Top + box.Padding.Top,
                    MathF.Max(0f, borderBox.Width - box.Border.Horizontal - box.Padding.Horizontal),
                    MathF.Max(0f, borderBox.Height - box.Border.Vertical - box.Padding.Vertical))
                : borderBox;
            var layers = vectorSpec.Layers;
            for (var i = 0; i < layers.Length; i++)
            {
                var resolvedLayer = layers[i].ResolveColors(visual.TextColorRgba);
                target.DrawPath(pathRect, in resolvedLayer);
            }
        }

        // 4. Inset box-shadows (painted over background inside padding-box, beneath border and children)
        if (hasExplicitShadows || hasStyledShadows)
        {
            var insetRect = box.Border.Horizontal > 0f || box.Border.Vertical > 0f
                ? new LayoutRect(
                    borderBox.X + box.Border.Left,
                    borderBox.Y + box.Border.Top,
                    MathF.Max(0f, borderBox.Width - box.Border.Horizontal),
                    MathF.Max(0f, borderBox.Height - box.Border.Vertical))
                : borderBox;
            var insetRadius = box.Border.Horizontal > 0f || box.Border.Vertical > 0f
                ? LayoutStyleTable.ComputeInnerClipRadius(visual.BorderRadius, in box.Border)
                : visual.BorderRadius;

            if (hasExplicitShadows)
            {
                for (var i = explicitShadows!.Length - 1; i >= 0; i--)
                {
                    if (explicitShadows[i].Inset)
                    {
                        target.DrawBoxShadow(insetRect, insetRadius, in explicitShadows[i]);
                    }
                }
            }
            else
            {
                Span<BoxShadowEffect> styledLayers = stackalloc BoxShadowEffect[3];
                var layerCount = BoxShadowEffect.CopyFromToken(in styledShadowToken, styledLayers);
                for (var i = layerCount - 1; i >= 0; i--)
                {
                    if (styledLayers[i].Inset)
                    {
                        target.DrawBoxShadow(insetRect, insetRadius, in styledLayers[i]);
                    }
                }
            }
        }

        if (!isSelfHidden && (box.Border.Top > 0f || box.Border.Right > 0f || box.Border.Bottom > 0f || box.Border.Left > 0f))
        {
            RecordNodeBorder(node, target, in borderBox, in box.Border, visual.BorderRadius, visual.BorderColorRgba, cornerRadii);
        }

        if (!isSelfHidden && StyleResolver.TryGetComputedOutline(_arena, node, out var outline))
        {
            var expand = outline.Offset + (outline.Width * 0.5f);
            var outlineRect = new LayoutRect(
                borderBox.X - expand,
                borderBox.Y - expand,
                MathF.Max(0f, borderBox.Width + (expand * 2f)),
                MathF.Max(0f, borderBox.Height + (expand * 2f)));
            var outlineRadius = visual.BorderRadius > 0f ? MathF.Max(0f, visual.BorderRadius + expand) : 0f;
            target.DrawBorderRRect(outlineRect, outlineRadius, outline.Width, outline.ColorRgba, outline.Style);
        }

        var pushedClip = false;
        if (_nodeClips.Count > 0 && _nodeClips.TryGetValue(node.RawValue, out var clipSpec) && clipSpec.Enabled)
        {
            var clipRadius = clipSpec.Radius >= 0f ? clipSpec.Radius : visual.BorderRadius;
            if (clipRadius > 0f)
            {
                target.PushClipRRect(borderBox, clipRadius, clipSpec.Operation);
            }
            else
            {
                target.PushClipRect(borderBox, clipSpec.Operation);
            }
            pushedClip = true;
        }

        var pushedOverflowClip = false;
        var pushedScrollTransform = false;
        var isScrollableY = false;
        LayoutRect scrollPaddingBox = default;
        var childOverflowClipDepth = overflowClipDepth;
        if (layoutExtTable is not null
            && layoutExtTable.TryGetOverflowAndScroll(node, out var overflowX, out var overflowY, out var scrollX, out var scrollY, out _)
            && (overflowX != OverflowMode.Visible || overflowY != OverflowMode.Visible))
        {
            scrollPaddingBox = new LayoutRect(
                borderBox.X + box.Border.Left,
                borderBox.Y + box.Border.Top,
                MathF.Max(0f, borderBox.Width - box.Border.Horizontal),
                MathF.Max(0f, borderBox.Height - box.Border.Vertical));
            var innerRadius = LayoutStyleTable.ComputeInnerClipRadius(visual.BorderRadius, in box.Border);
            if (innerRadius > 0f)
            {
                target.PushClipRRect(scrollPaddingBox, innerRadius, ClipOperation.Intersect);
            }
            else
            {
                target.PushClipRect(scrollPaddingBox, ClipOperation.Intersect);
            }
            pushedOverflowClip = true;
            isScrollableY = overflowY == OverflowMode.Scroll;
            childOverflowClipDepth++;

            var overscrollX = node == _overscrollNode ? _overscrollOffsetX : 0f;
            var overscrollY = node == _overscrollNode ? _overscrollOffsetY : 0f;
            var netTranslateX = -scrollX + overscrollX;
            var netTranslateY = -scrollY + overscrollY;
            if (netTranslateX != 0f || netTranslateY != 0f)
            {
                var snappedTx = SnapScrollOffsetToPhysicalPixel(netTranslateX, _currentScaleFactor);
                var snappedTy = SnapScrollOffsetToPhysicalPixel(netTranslateY, _currentScaleFactor);
                if (snappedTx != 0f || snappedTy != 0f)
                {
                    target.PushTransform(snappedTx, snappedTy);
                    pushedScrollTransform = true;
                }
            }
        }

        var text = isSelfHidden ? null : _arena.GetText(node);
        TextParagraphStyle? nodeTextStyle = null;
        if (!isSelfHidden && _nodeTextStyles.Count > 0)
        {
            _nodeTextStyles.TryGetValue(node.RawValue, out nodeTextStyle);
        }
        var hasSpans = !isSelfHidden && nodeTextStyle?.Spans is { Count: > 0 };
        var isCaretNode = !isSelfHidden && !_activeCaretNodeThisFrame.IsNone && node == _activeCaretNodeThisFrame;
        if (hasSpans || !string.IsNullOrEmpty(text) || isCaretNode)
        {
            var content = box.ContentBox;
            var contentBox = new LayoutRect(
                content.X - originOffsetX,
                content.Y - originOffsetY,
                content.Width,
                content.Height);

            var cssTextAlign = CssTextAlign.Unset;
            var cssWhiteSpace = CssWhiteSpace.Normal;
            var cssTextOverflow = CssTextOverflow.Clip;
            var hasCssTextStyle = _hasStyleTypographyExtras
                && StyleResolver.TryGetComputedTextStyle(_arena, node, out cssTextAlign, out cssWhiteSpace, out cssTextOverflow);
            var isSingleLineScrollInput = IsSingleLineScrollingInput(node, hasCssTextStyle, cssWhiteSpace, cssTextOverflow, nodeTextStyle);

            var effectiveStyle = nodeTextStyle;
            if (float.IsFinite(inheritedBaselineTarget)
                && (effectiveStyle is null || effectiveStyle.BaselineAlignment == TextBaselineAlignment.Top))
            {
                effectiveStyle = effectiveStyle is null
                    ? new TextParagraphStyle
                    {
                        BaselineAlignment = TextBaselineAlignment.Alphabetic,
                        TargetBaselineOffset = inheritedBaselineTarget
                    }
                    : effectiveStyle.WithBaselineAlignment(TextBaselineAlignment.Alphabetic, inheritedBaselineTarget);
            }
            else effectiveStyle ??= ResolveDirectTextAlignmentStyle(node, layoutExtTable, defaultSingleLineInputMiddle: isSingleLineScrollInput);

            if (visual.FontFamilyAtom != 0)
            {
                var nodeFontFamily = FontFamilyAtomRegistry.Resolve(visual.FontFamilyAtom);
                if (!string.IsNullOrEmpty(nodeFontFamily))
                {
                    effectiveStyle = ApplyNodeFontFamily(effectiveStyle, nodeFontFamily);
                }
            }

            if (hasCssTextStyle)
            {
                effectiveStyle = ApplyCssTextStyle(node, effectiveStyle, nodeTextStyle, cssTextAlign, cssWhiteSpace, cssTextOverflow);
            }

            if (_hasStyleTypographyExtras && StyleResolver.TryGetComputedFontWeightAndLineHeight(
                    _arena, node,
                    out var cssFontWeight, out var cssLineHeight,
                    out var hasCssFontWeight, out var hasCssLineHeight))
            {
                effectiveStyle = ApplyCssFontWeightAndLineHeight(
                    effectiveStyle, nodeTextStyle,
                    cssFontWeight, hasCssFontWeight,
                    cssLineHeight, hasCssLineHeight);
            }

            if (_hasStyleTypographyExtras && StyleResolver.TryGetComputedTypographyExtras(
                    _arena, node,
                    out var cssFontStyle, out var cssDecoLine, out var cssDecoColor,
                    out var cssTextTransform, out var cssLetterSpacing,
                    out var cssWordBreak, out var cssOverflowWrap, out var cssTextShadow))
            {
                if (!string.IsNullOrEmpty(text) && cssTextTransform != CssTextTransform.None)
                {
                    text = ApplyTextTransform(text, cssTextTransform);
                }

                var targetFontStyle = cssFontStyle == CssFontStyle.Italic ? TextFontStyle.Italic : (effectiveStyle?.FontStyle ?? TextFontStyle.Normal);
                var targetDecos = effectiveStyle?.Decorations ?? TextDecorations.None;
                if ((cssDecoLine & CssTextDecorationLine.Underline) != 0) targetDecos |= TextDecorations.Underline;
                if ((cssDecoLine & CssTextDecorationLine.Overline) != 0) targetDecos |= TextDecorations.Overline;
                if ((cssDecoLine & CssTextDecorationLine.LineThrough) != 0) targetDecos |= TextDecorations.LineThrough;
                var targetDecoColor = cssDecoColor != 0u ? cssDecoColor : (effectiveStyle?.DecorationColorRgba ?? 0u);
                var targetLetterSpacing = cssLetterSpacing != 0f ? cssLetterSpacing : (effectiveStyle?.LetterSpacing ?? 0f);
                var targetWordBreak = cssWordBreak != CssWordBreak.Normal ? cssWordBreak : (effectiveStyle?.WordBreak ?? CssWordBreak.Normal);
                var targetOverflowWrap = cssOverflowWrap != CssOverflowWrap.Normal ? cssOverflowWrap : (effectiveStyle?.OverflowWrap ?? CssOverflowWrap.Normal);
                var targetTextShadow = cssTextShadow.HasShadow ? cssTextShadow : (effectiveStyle?.TextShadow ?? TextShadowToken.None);

                if (targetFontStyle != (effectiveStyle?.FontStyle ?? TextFontStyle.Normal)
                    || targetDecos != (effectiveStyle?.Decorations ?? TextDecorations.None)
                    || targetDecoColor != (effectiveStyle?.DecorationColorRgba ?? 0u)
                    || targetLetterSpacing != (effectiveStyle?.LetterSpacing ?? 0f)
                    || targetWordBreak != (effectiveStyle?.WordBreak ?? CssWordBreak.Normal)
                    || targetOverflowWrap != (effectiveStyle?.OverflowWrap ?? CssOverflowWrap.Normal)
                    || targetTextShadow != (effectiveStyle?.TextShadow ?? TextShadowToken.None))
                {
                    effectiveStyle = new TextParagraphStyle
                    {
                        FontWeight = effectiveStyle?.FontWeight ?? 400,
                        HasExplicitFontWeight = effectiveStyle?.HasExplicitFontWeight ?? false,
                        FontStyle = targetFontStyle,
                        LineHeight = effectiveStyle?.LineHeight ?? 0f,
                        HasExplicitLineHeight = effectiveStyle?.HasExplicitLineHeight ?? false,
                        MaxLines = effectiveStyle?.MaxLines ?? 0,
                        Ellipsis = effectiveStyle?.Ellipsis,
                        FontFamily = effectiveStyle?.FontFamily,
                        FontFallbackChain = effectiveStyle?.FontFallbackChain,
                        Alignment = effectiveStyle?.Alignment ?? TextAlignment.Left,
                        BaselineAlignment = effectiveStyle?.BaselineAlignment ?? TextBaselineAlignment.Top,
                        TargetBaselineOffset = effectiveStyle?.TargetBaselineOffset ?? float.NaN,
                        Decorations = targetDecos,
                        DecorationColorRgba = targetDecoColor,
                        LetterSpacing = targetLetterSpacing,
                        TextShadow = targetTextShadow,
                        WordBreak = targetWordBreak,
                        OverflowWrap = targetOverflowWrap,
                        Spans = effectiveStyle?.Spans
                    }.CreateImmutableSnapshot();
                }
            }

            var hasInputState = false;
            NodeTextInputState inputState = default;
            var showingPlaceholder = false;
            var hideCaret = false;
            var hasSelection = false;
            var drawOriginY = contentBox.Y;
            var inputScrollX = 0f;
            var fullLineWidth = 0f;
            var fontSize = visual.FontSize > 0f ? visual.FontSize : 14f;

            if (isCaretNode)
            {
                var inputTable = TextInputStateTable.TryGetFor(_arena);
                hasInputState = inputTable is not null && inputTable.TryGet(_arena, node, out inputState);
                showingPlaceholder = hasInputState && inputState.IsShowingPlaceholder;
                hideCaret = hasInputState && inputState.HideCaret;

                var actualText = showingPlaceholder ? string.Empty : (text ?? string.Empty);
                var caretIndex = showingPlaceholder
                    ? 0
                    : (hasInputState && inputState.CaretIndex >= 0
                        ? Math.Clamp(inputState.CaretIndex, 0, actualText.Length)
                        : actualText.Length);
                var selStart = !showingPlaceholder && hasInputState && inputState.SelectionEnd > inputState.SelectionStart
                    ? Math.Clamp(inputState.SelectionStart, 0, actualText.Length)
                    : caretIndex;
                var selEnd = !showingPlaceholder && hasInputState && inputState.SelectionEnd > inputState.SelectionStart
                    ? Math.Clamp(inputState.SelectionEnd, selStart, actualText.Length)
                    : caretIndex;
                hasSelection = selEnd > selStart;

                EnsureCaretMetricsCached(node, actualText, showingPlaceholder, caretIndex, selStart, selEnd, fontSize, contentBox.Width, isSingleLineScrollInput, effectiveStyle);

                if (isSingleLineScrollInput)
                {
                    fullLineWidth = _caretCacheFullLineWidth;
                    inputScrollX = !showingPlaceholder && fullLineWidth > 0f && contentBox.Width > 0f
                        ? UpdateSingleLineInputScrollX(node, _caretCacheGeom.X, fullLineWidth, contentBox.Width)
                        : ClearSingleLineInputScrollIfOwned(node);
                }

                if (effectiveStyle is { BaselineAlignment: not TextBaselineAlignment.Top } ts)
                {
                    drawOriginY = TextBaselineAligner.ComputeParagraphDrawY(
                        contentBox.Y,
                        contentBox.Height,
                        ts.BaselineAlignment,
                        ts.TargetBaselineOffset,
                        _caretCacheGeom.ParagraphHeight,
                        _caretCacheAlphabeticBaseline,
                        _caretCacheIdeographicBaseline);
                }
            }
            else if (isSingleLineScrollInput)
            {
                ClearSingleLineInputScrollIfOwned(node);
                if (!string.IsNullOrEmpty(text) && contentBox.Width > 0f)
                {
                    fullLineWidth = MeasureUnwrappedSingleLineWidth(text, fontSize, effectiveStyle);
                }
            }

            var pushedInputContentClip = false;
            if (isSingleLineScrollInput
                && contentBox.Width > 0f
                && contentBox.Height > 0f
                && (!pushedOverflowClip || box.Padding.Horizontal > 0f || box.Padding.Vertical > 0f))
            {
                target.PushClipRect(contentBox, ClipOperation.Intersect);
                pushedInputContentClip = true;
            }

            if (isCaretNode && hasSelection && _caretCacheSelCount > 0)
            {
                var selColor = hasInputState && inputState.SelectionColorRgba != 0u
                    ? inputState.SelectionColorRgba
                    : DefaultSelectionColorRgba;
                for (var s = 0; s < _caretCacheSelCount; s++)
                {
                    var sr = _cachedSelectionRects[s];
                    var rx = contentBox.X + sr.X - inputScrollX;
                    var rw = sr.Width;
                    if (contentBox.Width > 0f)
                    {
                        var right = contentBox.X + contentBox.Width;
                        if (rx < contentBox.X)
                        {
                            rw -= contentBox.X - rx;
                            rx = contentBox.X;
                        }
                        if (rx + rw > right)
                        {
                            rw = right - rx;
                        }
                    }
                    if (rw > 0.5f)
                    {
                        target.DrawRect(new LayoutRect(rx, drawOriginY + sr.Y, rw, sr.Height), selColor);
                    }
                }
            }

            var textDrawRect = contentBox;
            var textDrawStyle = effectiveStyle;
            if (isSingleLineScrollInput && !string.IsNullOrEmpty(text) && contentBox.Width > 0f)
            {
                var visibleSpan = MathF.Max(0f, contentBox.Width - DefaultCaretWidthPx - 1f);
                var singleLineOverflows = fullLineWidth > visibleSpan;
                var isLeftAligned = effectiveStyle is null
                    || effectiveStyle.Alignment == TextAlignment.Left
                    || effectiveStyle.Alignment == TextAlignment.Start;

                if (singleLineOverflows)
                {
                    // Lay out the entire single-line run without wrapping or MaxLines truncation,
                    // then shift inside the clipped contentBox so the active caret remains visible.
                    textDrawRect = new LayoutRect(
                        contentBox.X - inputScrollX,
                        contentBox.Y,
                        MathF.Max(contentBox.Width, MathF.Ceiling(fullLineWidth) + 32f),
                        contentBox.Height);
                    if (!isLeftAligned && textDrawStyle is not null)
                    {
                        textDrawStyle = ApplyCssTextStyle(node, textDrawStyle, explicitNodeTextStyle: null, CssTextAlign.Left, CssWhiteSpace.NoWrap, CssTextOverflow.Clip);
                    }
                }
                else if (isLeftAligned && fullLineWidth > contentBox.Width - 4f)
                {
                    // Provide subpixel shaping headroom near the right edge so native paragraph shaping never clips the final glyph.
                    textDrawRect = new LayoutRect(
                        contentBox.X,
                        contentBox.Y,
                        MathF.Max(contentBox.Width, MathF.Ceiling(fullLineWidth) + 32f),
                        contentBox.Height);
                }
            }

            if (hasSpans && textDrawStyle is not null)
            {
                var plain = !string.IsNullOrEmpty(text) ? text : TextParagraphStyle.ConcatenateSpans(textDrawStyle.Spans!);
                target.DrawText(textDrawRect, plain, visual.FontSize, visual.TextColorRgba, textDrawStyle);
            }
            else if (textDrawStyle is not null && !string.IsNullOrEmpty(text))
            {
                target.DrawText(textDrawRect, text, visual.FontSize, visual.TextColorRgba, textDrawStyle);
            }
            else if (!string.IsNullOrEmpty(text))
            {
                target.DrawText(textDrawRect, text, visual.FontSize, visual.TextColorRgba);
            }

            if (isCaretNode && !hasSelection && !hideCaret && IsCaretVisible)
            {
                var lineH = _caretCacheGeom.Height > 0f ? _caretCacheGeom.Height : fontSize * 1.4f;
                var insetY = MathF.Min(1.5f, lineH * 0.08f);
                var caretH = MathF.Max(fontSize, lineH - (insetY * 2f));
                if (contentBox.Height > 0f && caretH > contentBox.Height)
                {
                    caretH = contentBox.Height;
                    insetY = 0f;
                }

                var rawX = contentBox.X + _caretCacheGeom.X - inputScrollX;
                if (hasInputState && inputState.CenterWhenEmpty && (showingPlaceholder || string.IsNullOrEmpty(text)) && contentBox.Width > DefaultCaretWidthPx)
                {
                    rawX = contentBox.X + ((contentBox.Width - DefaultCaretWidthPx) * 0.5f);
                }

                var caretX = contentBox.Width > DefaultCaretWidthPx
                    ? Math.Clamp(rawX, contentBox.X, contentBox.X + contentBox.Width - DefaultCaretWidthPx)
                    : rawX;
                var caretY = drawOriginY + _caretCacheGeom.Y + insetY;
                if (contentBox.Height > 0f)
                {
                    caretY = Math.Clamp(caretY, contentBox.Y, MathF.Max(contentBox.Y, contentBox.Bottom - caretH));
                }

                var caretColor = ResolveCaretColor(in visual, hasInputState, in inputState, showingPlaceholder);
                target.DrawRect(new LayoutRect(caretX, caretY, DefaultCaretWidthPx, caretH), caretColor);
            }

            if (pushedInputContentClip)
            {
                target.PopClip();
            }
        }

        ref var spec = ref _arena.GetLayoutSpec(node);
        var isRowDirection = spec.IsFlexRow;
        if (layoutExtTable is not null)
        {
            var dir = layoutExtTable.Get(_arena, node).FlexDirection;
            if (dir is FlexDirection.Row or FlexDirection.RowReverse) isRowDirection = true;
            else if (dir is FlexDirection.Column or FlexDirection.ColumnReverse) isRowDirection = false;
        }
        var alignChildrenByBaseline = isRowDirection
            && (spec.AlignItems == 4 || (_baselineAlignedRows.Count > 0 && _baselineAlignedRows.Contains(node.RawValue)));

        var parentEstablishesContext = EstablishesStackingContext(node, layoutExtTable, pushedTransform, pushedSaveLayer, pushedClip, pushedOverflowClip, !ReferenceEquals(target, _displayList));
        var promotedBase = parentEstablishesContext ? _promotedZNodes.Count : -1;

        if (alignChildrenByBaseline)
        {
            RecordBaselineAlignedRowChildren(node, box.ContentBox.Y, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, childOverflowClipDepth);
        }
        else
        {
            RecordChildrenInStackingOrder(node, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, childOverflowClipDepth, parentEstablishesContext, promotedBase);
        }

        if (parentEstablishesContext && _promotedZNodes.Count > promotedBase)
        {
            FlushPromotedZNodes(promotedBase, int.MaxValue, target, layoutExtTable, deferredFixedSink, childOverflowClipDepth);
        }

        if (pushedScrollTransform) target.PopTransform();
        if (pushedOverflowClip
            && EnableAutoFadingScrollbars
            && isScrollableY
            && _scrollIndicators.Count > 0
            && TryGetScrollIndicatorOpacity(node, out var scrollIndicatorAlpha))
        {
            RecordAutoFadingVerticalScrollbar(node, target, in scrollPaddingBox, scrollIndicatorAlpha);
        }
        if (pushedOverflowClip) target.PopClip();
        if (pushedClip) target.PopClip();
        if (pushedSaveLayer) target.PopSaveLayer();
        if (pushedTransform) target.PopTransform();
        _arena.ClearDirty(node, ClearAfterRenderMask);
    }

    private readonly record struct ChildPaintOrderEntry(byte Bucket, int ZIndex, int FlexOrder, int DomIndex, NodeId Node);

    private void RegisterNestedBoundaryLayers(DisplayList layerIr)
    {
        var cmds = layerIr.Commands;
        for (var i = 0; i < cmds.Count; i++)
        {
            if (cmds[i].Kind == DisplayListCommandKind.DrawLayer)
            {
                var nestedId = cmds[i].LayerId;
                if (_boundaryCache.TryGetValue(nestedId, out var nestedEntry))
                {
                    _displayList.RegisterLayer(nestedId, nestedEntry.DisplayList);
                    RegisterNestedBoundaryLayers(nestedEntry.DisplayList);
                }
            }
        }
    }

    private bool EstablishesStackingContext(
        NodeId node,
        LayoutStyleTable? layoutExtTable,
        bool pushedTransform,
        bool pushedSaveLayer,
        bool pushedClip,
        bool pushedOverflowClip,
        bool isInsideBoundaryLayer)
    {
        if (isInsideBoundaryLayer || pushedTransform || pushedSaveLayer || pushedClip || pushedOverflowClip)
        {
            return true;
        }
        if (_arena.GetTopology(node).Parent.IsNone)
        {
            return true;
        }
        return layoutExtTable is not null && layoutExtTable.Get(_arena, node).HasZIndex;
    }

    private void RecordChildrenInStackingOrder(
        NodeId parent,
        DisplayList target,
        LayoutStyleTable? layoutExtTable,
        List<NodeId> deferredFixedSink,
        float originOffsetX,
        float originOffsetY,
        int childOverflowClipDepth,
        bool parentEstablishesContext,
        int promotedBase)
    {
        var top = _arena.GetTopology(parent);
        var childCount = top.ChildCount;
        if (childCount == 0) return;

        // Zero-overhead fast path when no extended layout/stacking styles exist, or single static child with no positive z-index promotion needed.
        if (layoutExtTable is null)
        {
            var only = top.FirstChild;
            while (!only.IsNone)
            {
                RecordSubtree(only, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, allowBoundaryCache: true, inheritedBaselineTarget: float.NaN, childOverflowClipDepth);
                only = _arena.GetTopology(only).NextSibling;
            }
            return;
        }

        if (childCount == 1)
        {
            var only = top.FirstChild;
            var onlyExt = layoutExtTable.Get(_arena, only);
            if (!parentEstablishesContext
                && onlyExt.HasZIndex
                && onlyExt.ZIndex > 0
                && ReferenceEquals(target, _displayList)
                && !(childOverflowClipDepth > 0 && onlyExt.Position == PositionType.Fixed))
            {
                _promotedZNodes.Add(new PromotedStackingEntry(only, onlyExt.ZIndex, _promotedZNodes.Count, originOffsetX, originOffsetY));
                return;
            }
            RecordSubtree(only, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, allowBoundaryCache: true, inheritedBaselineTarget: float.NaN, childOverflowClipDepth);
            return;
        }

        // Quick scan: if every direct child is in-flow static with z-index:auto and flex order:0, walk DOM order directly.
        var needsSort = false;
        var scan = top.FirstChild;
        while (!scan.IsNone)
        {
            var ext = layoutExtTable.Get(_arena, scan);
            if (ext.HasZIndex || ext.Position != PositionType.Static || ext.Order != 0)
            {
                needsSort = true;
                break;
            }
            scan = _arena.GetTopology(scan).NextSibling;
        }

        if (!needsSort)
        {
            var cur = top.FirstChild;
            while (!cur.IsNone)
            {
                RecordSubtree(cur, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, allowBoundaryCache: true, inheritedBaselineTarget: float.NaN, childOverflowClipDepth);
                cur = _arena.GetTopology(cur).NextSibling;
            }
            return;
        }

        // Allocation-free CSS stacking sort for direct children:
        // Bucket 0: negative explicit z-index (ascending by z-index, flex order, DOM order)
        // Bucket 1: normal flow static children (ascending by flex order, then DOM order)
        // Bucket 2: positioned z-index:auto or explicit z-index:0 (flex order, then DOM order)
        // Bucket 3: positive explicit z-index (ascending by z-index, flex order, DOM order)
        Span<ChildPaintOrderEntry> stackBuf = stackalloc ChildPaintOrderEntry[32];
        ChildPaintOrderEntry[]? rented = null;
        try
        {
            var entries = childCount <= stackBuf.Length
                ? stackBuf[..childCount]
                : (rented = ArrayPool<ChildPaintOrderEntry>.Shared.Rent(childCount)).AsSpan(0, childCount);

            var idx = 0;
            var cur = top.FirstChild;
            while (!cur.IsNone && idx < entries.Length)
            {
                var ext = layoutExtTable.Get(_arena, cur);
                byte bucket;
                int z;
                if (ext.HasZIndex)
                {
                    z = ext.ZIndex;
                    bucket = z < 0 ? (byte)0 : (z > 0 ? (byte)3 : (byte)2);
                }
                else if (ext.Position != PositionType.Static)
                {
                    z = 0;
                    bucket = 2;
                }
                else
                {
                    z = 0;
                    bucket = 1;
                }

                entries[idx] = new ChildPaintOrderEntry(bucket, z, ext.Order, idx, cur);
                idx++;
                cur = _arena.GetTopology(cur).NextSibling;
            }

            // Stable insertion sort (zero allocation, optimal for small sibling lists).
            for (var i = 1; i < idx; i++)
            {
                var key = entries[i];
                var j = i - 1;
                while (j >= 0 && CompareChildPaintOrder(entries[j], key) > 0)
                {
                    entries[j + 1] = entries[j];
                    j--;
                }
                entries[j + 1] = key;
            }

            var isRootPass = ReferenceEquals(target, _displayList) && childOverflowClipDepth == 0 && originOffsetX == 0f && originOffsetY == 0f && _arena.GetTopology(parent).Parent.IsNone;

            for (var i = 0; i < idx; i++)
            {
                // Non-stacking-context containers promote positive-z explicit stacking contexts to the nearest enclosing stacking context
                // so a z-index:999 popup inside a static container A is never occluded by a subsequent sibling container B.
                // Never trap position:fixed descendants inside an overflow-clip/scroll container's local promoted queue;
                // let RecordSubtree defer them to deferredFixedSink so they render unclipped in viewport coordinates.
                if (!parentEstablishesContext
                    && entries[i].Bucket == 3
                    && ReferenceEquals(target, _displayList)
                    && !(childOverflowClipDepth > 0 && layoutExtTable.Get(_arena, entries[i].Node).Position == PositionType.Fixed))
                {
                    _promotedZNodes.Add(new PromotedStackingEntry(entries[i].Node, entries[i].ZIndex, _promotedZNodes.Count, originOffsetX, originOffsetY));
                    continue;
                }

                // When entering positive z-index children of a stacking context, flush any promoted positive-z descendants
                // and deferred position:fixed nodes whose z-index sits below the upcoming sibling's z-index.
                if (parentEstablishesContext && entries[i].Bucket == 3)
                {
                    if (promotedBase >= 0 && _promotedZNodes.Count > promotedBase)
                    {
                        FlushPromotedZNodes(promotedBase, entries[i].ZIndex, target, layoutExtTable, deferredFixedSink, childOverflowClipDepth);
                    }
                    if (isRootPass && deferredFixedSink.Count > 0)
                    {
                        FlushDeferredFixedBelowZ(deferredFixedSink, entries[i].ZIndex, layoutExtTable);
                    }
                }

                RecordSubtree(entries[i].Node, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, allowBoundaryCache: true, inheritedBaselineTarget: float.NaN, childOverflowClipDepth);
            }
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<ChildPaintOrderEntry>.Shared.Return(rented, clearArray: false);
            }
        }
    }

    private void FlushPromotedZNodes(
        int baseIndex,
        int upperZIndex,
        DisplayList target,
        LayoutStyleTable? layoutExtTable,
        List<NodeId> deferredFixedSink,
        int overflowClipDepth)
    {
        // Stable insertion sort slice [baseIndex..Count) by (ZIndex, DomSeq) so promoted nodes render in strict CSS stacking order.
        for (var i = baseIndex + 1; i < _promotedZNodes.Count; i++)
        {
            var key = _promotedZNodes[i];
            var j = i - 1;
            while (j >= baseIndex && (_promotedZNodes[j].ZIndex > key.ZIndex
                || (_promotedZNodes[j].ZIndex == key.ZIndex && _promotedZNodes[j].DomSeq > key.DomSeq)))
            {
                _promotedZNodes[j + 1] = _promotedZNodes[j];
                j--;
            }
            _promotedZNodes[j + 1] = key;
        }

        for (var i = baseIndex; i < _promotedZNodes.Count; )
        {
            var entry = _promotedZNodes[i];
            if (!_arena.IsAlive(entry.Node))
            {
                _promotedZNodes.RemoveAt(i);
                continue;
            }

            if (entry.ZIndex < upperZIndex)
            {
                _promotedZNodes.RemoveAt(i);
                RecordSubtree(
                    entry.Node,
                    target,
                    layoutExtTable,
                    deferredFixedSink,
                    originOffsetX: entry.OriginOffsetX,
                    originOffsetY: entry.OriginOffsetY,
                    allowBoundaryCache: true,
                    inheritedBaselineTarget: float.NaN,
                    overflowClipDepth: overflowClipDepth);
            }
            else
            {
                i++;
            }
        }
    }

    private void FlushDeferredFixedBelowZ(List<NodeId> deferredFixedSink, int upperZIndex, LayoutStyleTable? layoutExtTable)
    {
        // Sort deferred fixed nodes by ascending z-index (stable insertion sort) before flushing those below upperZIndex.
        if (layoutExtTable is not null && deferredFixedSink.Count > 1)
        {
            for (var s = 1; s < deferredFixedSink.Count; s++)
            {
                var keyNode = deferredFixedSink[s];
                var keyZ = _arena.IsAlive(keyNode) && layoutExtTable.Get(_arena, keyNode) is { HasZIndex: true } ke ? ke.ZIndex : 0;
                var j = s - 1;
                while (j >= 0)
                {
                    var prevNode = deferredFixedSink[j];
                    var prevZ = _arena.IsAlive(prevNode) && layoutExtTable.Get(_arena, prevNode) is { HasZIndex: true } pe ? pe.ZIndex : 0;
                    if (prevZ <= keyZ) break;
                    deferredFixedSink[j + 1] = prevNode;
                    j--;
                }
                deferredFixedSink[j + 1] = keyNode;
            }
        }

        for (var i = 0; i < deferredFixedSink.Count; )
        {
            var fixedNode = deferredFixedSink[i];
            if (!_arena.IsAlive(fixedNode))
            {
                deferredFixedSink.RemoveAt(i);
                continue;
            }

            var fixedZ = 0;
            if (layoutExtTable is not null)
            {
                var ext = layoutExtTable.Get(_arena, fixedNode);
                if (ext.HasZIndex) fixedZ = ext.ZIndex;
            }

            if (fixedZ < upperZIndex)
            {
                deferredFixedSink.RemoveAt(i);
                RecordSubtree(
                    fixedNode,
                    _displayList,
                    layoutExtTable,
                    deferredFixedSink,
                    originOffsetX: 0f,
                    originOffsetY: 0f,
                    allowBoundaryCache: true,
                    inheritedBaselineTarget: float.NaN,
                    overflowClipDepth: 0);
            }
            else
            {
                i++;
            }
        }
    }

    private static int CompareChildPaintOrder(in ChildPaintOrderEntry a, in ChildPaintOrderEntry b)
    {
        var cmp = a.Bucket.CompareTo(b.Bucket);
        if (cmp != 0) return cmp;
        if (a.Bucket is 0 or 3)
        {
            cmp = a.ZIndex.CompareTo(b.ZIndex);
            if (cmp != 0) return cmp;
        }
        cmp = a.FlexOrder.CompareTo(b.FlexOrder);
        if (cmp != 0) return cmp;
        return a.DomIndex.CompareTo(b.DomIndex);
    }

    private void RecordBaselineAlignedRowChildren(
        NodeId rowNode,
        float rowContentY,
        DisplayList target,
        LayoutStyleTable? layoutExtTable,
        List<NodeId> deferredFixedSink,
        float originOffsetX,
        float originOffsetY,
        int overflowClipDepth)
    {
        var sharedBaseline = 0f;
        var hasTextChild = false;
        var child = _arena.GetTopology(rowNode).FirstChild;
        while (!child.IsNone)
        {
            if (layoutExtTable is null || !layoutExtTable.IsDisplayNone(child))
            {
                if (TryMeasureNodeAlphabeticBaseline(child, out var childBaseline))
                {
                    var childTopInset = _arena.GetBoxModel(child).ContentBox.Y - rowContentY;
                    var total = childTopInset + childBaseline;
                    if (total > sharedBaseline) sharedBaseline = total;
                    hasTextChild = true;
                }
            }
            child = _arena.GetTopology(child).NextSibling;
        }

        child = _arena.GetTopology(rowNode).FirstChild;
        while (!child.IsNone)
        {
            if (layoutExtTable is not null && layoutExtTable.IsDisplayNone(child))
            {
                child = _arena.GetTopology(child).NextSibling;
                continue;
            }
            if (hasTextChild && TryMeasureNodeAlphabeticBaseline(child, out var itemBaseline))
            {
                var childTopInset = _arena.GetBoxModel(child).ContentBox.Y - rowContentY;
                var shiftY = MathF.Max(0f, sharedBaseline - (childTopInset + itemBaseline));
                if (shiftY > 0.001f)
                {
                    target.PushTransform(0f, shiftY);
                    RecordSubtree(child, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, allowBoundaryCache: true, inheritedBaselineTarget: itemBaseline, overflowClipDepth);
                    target.PopTransform();
                }
                else
                {
                    RecordSubtree(child, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, allowBoundaryCache: true, inheritedBaselineTarget: itemBaseline, overflowClipDepth);
                }
            }
            else
            {
                RecordSubtree(child, target, layoutExtTable, deferredFixedSink, originOffsetX, originOffsetY, allowBoundaryCache: true, inheritedBaselineTarget: float.NaN, overflowClipDepth);
            }
            child = _arena.GetTopology(child).NextSibling;
        }
    }

    private TextParagraphStyle? ResolveDirectTextAlignmentStyle(
        NodeId node,
        LayoutStyleTable? layoutExtTable,
        bool defaultSingleLineInputMiddle = false)
    {
        if (!_arena.GetTopology(node).FirstChild.IsNone)
        {
            return null;
        }

        ref var spec = ref _arena.GetLayoutSpec(node);
        var hasExt = layoutExtTable is not null && layoutExtTable.HasStyle(_arena, node);
        var ext = hasExt ? layoutExtTable!.Get(_arena, node) : default;

        var isRtl = spec.Direction == LayoutDirection.Rtl;
        var isRow = hasExt && ext.HasFlexDirection
            ? ext.FlexDirection is FlexDirection.Row or FlexDirection.RowReverse
            : spec.IsFlexRow;
        var isRowReverse = hasExt && ext.HasFlexDirection && ext.FlexDirection == FlexDirection.RowReverse;
        var justify = hasExt && ext.HasJustifyContent
            ? ext.JustifyContent
            : (JustifyContent)spec.JustifyContent;
        var align = hasExt && ext.HasAlignItems
            ? ext.AlignItems
            : (AlignItems)spec.AlignItems;

        var startAlign = isRtl ? TextAlignment.Right : TextAlignment.Left;
        var endAlign = isRtl ? TextAlignment.Left : TextAlignment.Right;

        TextAlignment horiz;
        bool vertMiddle;
        if (isRow)
        {
            var isMainReverse = isRowReverse ^ isRtl;
            var rowStart = isMainReverse ? TextAlignment.Right : TextAlignment.Left;
            var rowEnd = isMainReverse ? TextAlignment.Left : TextAlignment.Right;
            horiz = justify switch
            {
                JustifyContent.Center => TextAlignment.Center,
                JustifyContent.End => rowEnd,
                _ => rowStart
            };
            vertMiddle = align == AlignItems.Center
                || (defaultSingleLineInputMiddle && align == AlignItems.Stretch);
        }
        else
        {
            horiz = align switch
            {
                AlignItems.Center => TextAlignment.Center,
                AlignItems.End => endAlign,
                _ => startAlign
            };
            vertMiddle = justify == JustifyContent.Center
                || (defaultSingleLineInputMiddle && !(hasExt && ext.HasJustifyContent) && spec.JustifyContent == 0);
        }

        return (horiz, vertMiddle) switch
        {
            (TextAlignment.Left, true) => s_alignLeftMiddle,
            (TextAlignment.Center, false) => s_alignCenterTop,
            (TextAlignment.Center, true) => s_alignCenterMiddle,
            (TextAlignment.Right, false) => s_alignRightTop,
            (TextAlignment.Right, true) => s_alignRightMiddle,
            _ => null
        };
    }

    bool INodeTextMeasurer.TryMeasureNodeText(
        NodeArena arena,
        NodeId node,
        string text,
        float fontSize,
        float maxWidth,
        string? fontFamily,
        float letterSpacing,
        CssWordBreak wordBreak,
        CssOverflowWrap overflowWrap,
        out TextMetrics metrics)
    {
        if (_nodeTextStyles.Count == 0
            || !ReferenceEquals(arena, _arena)
            || !_nodeTextStyles.TryGetValue(node.RawValue, out var style))
        {
            metrics = default;
            return false;
        }

        var explicitStyle = style;
        if (StyleResolver.TryGetComputedFontWeightAndLineHeight(
                _arena, node,
                out var cssFontWeight, out var cssLineHeight,
                out var hasCssFontWeight, out var hasCssLineHeight))
        {
            style = ApplyCssFontWeightAndLineHeight(
                style, explicitStyle,
                cssFontWeight, hasCssFontWeight,
                cssLineHeight, hasCssLineHeight) ?? style;
        }

        var affectsMetrics = (style.Spans is { Count: > 0 })
            || style.LineHeight > 0f
            || style.FontWeight > 0
            || style.MaxLines > 0u
            || !string.IsNullOrEmpty(style.FontFamily)
            || style.FontFallbackChain is { Count: > 0 }
            || style.LetterSpacing != 0f
            || style.WordBreak != CssWordBreak.Normal
            || style.OverflowWrap != CssOverflowWrap.Normal;
        if (!affectsMetrics)
        {
            metrics = default;
            return false;
        }

        if (string.IsNullOrEmpty(style.FontFamily) && !string.IsNullOrEmpty(fontFamily))
        {
            style = ApplyNodeFontFamily(style, fontFamily);
        }

        if ((letterSpacing != 0f && style.LetterSpacing == 0f)
            || (wordBreak != CssWordBreak.Normal && style.WordBreak == CssWordBreak.Normal)
            || (overflowWrap != CssOverflowWrap.Normal && style.OverflowWrap == CssOverflowWrap.Normal))
        {
            style = new TextParagraphStyle
            {
                FontWeight = style.FontWeight,
                HasExplicitFontWeight = style.HasExplicitFontWeight,
                FontStyle = style.FontStyle,
                LineHeight = style.LineHeight,
                HasExplicitLineHeight = style.HasExplicitLineHeight,
                MaxLines = style.MaxLines,
                Ellipsis = style.Ellipsis,
                FontFamily = style.FontFamily,
                FontFallbackChain = style.FontFallbackChain,
                Alignment = style.Alignment,
                BaselineAlignment = style.BaselineAlignment,
                TargetBaselineOffset = style.TargetBaselineOffset,
                Decorations = style.Decorations,
                DecorationColorRgba = style.DecorationColorRgba,
                LetterSpacing = style.LetterSpacing != 0f ? style.LetterSpacing : letterSpacing,
                TextShadow = style.TextShadow,
                WordBreak = style.WordBreak != CssWordBreak.Normal ? style.WordBreak : wordBreak,
                OverflowWrap = style.OverflowWrap != CssOverflowWrap.Normal ? style.OverflowWrap : overflowWrap,
                Spans = style.Spans
            }.CreateImmutableSnapshot();
        }
        var effectiveMaxW = float.IsFinite(maxWidth) && maxWidth > 0f ? MathF.Ceiling(maxWidth) : float.PositiveInfinity;
        var rich = _backend.RichTextMeasurer is { } richMeasurer
            ? richMeasurer.MeasureRichText(text, fontSize, effectiveMaxW, style)
            : TextBaselineAligner.EstimateRichText(text, fontSize, effectiveMaxW, style, _layout.TextMeasurer);

        metrics = new TextMetrics(
            Width: rich.Width,
            Height: rich.Height,
            AlphabeticBaseline: rich.AlphabeticBaseline,
            LineCount: Math.Max(1, rich.LineCount),
            MinIntrinsicWidth: rich.MinIntrinsicWidth,
            MaxIntrinsicWidth: rich.MaxIntrinsicWidth);
        return true;
    }

    private bool TryMeasureNodeAlphabeticBaseline(NodeId node, out float alphabeticBaseline)
    {
        var text = _arena.GetText(node);
        _nodeTextStyles.TryGetValue(node.RawValue, out var explicitStyle);
        var style = explicitStyle;
        var hasSpans = style?.Spans is { Count: > 0 };
        if (!hasSpans && string.IsNullOrEmpty(text))
        {
            alphabeticBaseline = 0f;
            return false;
        }

        ref var box = ref _arena.GetBoxModel(node);
        ref var visual = ref _arena.GetVisualStyle(node);
        if (visual.FontFamilyAtom != 0)
        {
            var nodeFontFamily = FontFamilyAtomRegistry.Resolve(visual.FontFamilyAtom);
            if (!string.IsNullOrEmpty(nodeFontFamily))
            {
                style = ApplyNodeFontFamily(style, nodeFontFamily);
            }
        }
        if (StyleResolver.TryGetComputedFontWeightAndLineHeight(
                _arena, node,
                out var cssFontWeight, out var cssLineHeight,
                out var hasCssFontWeight, out var hasCssLineHeight))
        {
            style = ApplyCssFontWeightAndLineHeight(
                style, explicitStyle,
                cssFontWeight, hasCssFontWeight,
                cssLineHeight, hasCssLineHeight);
        }
        var maxWidth = box.ContentBox.Width > 0f ? MathF.Ceiling(box.ContentBox.Width) : float.PositiveInfinity;
        var metrics = _backend.RichTextMeasurer is { } richMeasurer
            ? richMeasurer.MeasureRichText(text, visual.FontSize, maxWidth, style)
            : TextBaselineAligner.EstimateRichText(text, visual.FontSize, maxWidth, style, _layout.TextMeasurer);
        alphabeticBaseline = metrics.AlphabeticBaseline;
        return alphabeticBaseline > 0f;
    }

    private NodeId ResolveActiveCaretNode()
    {
        var focusedInput = _arena.FocusedInputNode;
        var inputTable = TextInputStateTable.TryGetFor(_arena);
        if (!focusedInput.IsNone)
        {
            if (inputTable is not null && inputTable.TryGet(_arena, focusedInput, out var st) && st.HideCaret)
            {
                return NodeId.None;
            }
            return focusedInput;
        }

        return inputTable is not null ? inputTable.GetActiveCustomCaretHost(_arena) : NodeId.None;
    }

    private bool IsCaretBlinkDue()
    {
        var caretNode = ResolveActiveCaretNode();
        if (caretNode.IsNone)
        {
            return !_lastCaretNode.IsNone;
        }

        if (caretNode != _lastCaretNode)
        {
            return true;
        }

        var currentText = _arena.GetText(caretNode);
        var inputTable = TextInputStateTable.TryGetFor(_arena);
        NodeTextInputState state = default;
        var hasState = inputTable is not null && inputTable.TryGet(_arena, caretNode, out state);
        var activityVersion = hasState ? state.ActivityVersion : 0;
        if (activityVersion != _lastCaretActivityVersion || !ReferenceEquals(currentText, _lastCaretTextRef))
        {
            return true;
        }

        var hasSelection = hasState && !state.IsShowingPlaceholder && state.SelectionEnd > state.SelectionStart;
        if (!CaretBlinkEnabled || CaretBlinkIntervalMs <= 0.0 || hasSelection)
        {
            return !IsCaretVisible && !hasSelection;
        }

        var pending = _caretBlinkElapsedMs;
        if (_hasCaretClockTimestamp)
        {
            if (AnimationClock is { } clock)
            {
                var now = clock.GetTimestamp();
                pending += Math.Max(0.0, (now - _lastCaretClockTimestamp) * 1000.0 / clock.TimestampFrequency);
            }
            else
            {
                pending += ElapsedMs(_lastCaretClockTimestamp, Stopwatch.GetTimestamp());
            }
        }
        return pending >= CaretBlinkIntervalMs;
    }

    private bool AdvanceCaretBlink(double explicitDeltaMs)
    {
        var caretNode = ResolveActiveCaretNode();
        _activeCaretNodeThisFrame = caretNode;

        if (caretNode.IsNone)
        {
            var hadPrevious = !_lastCaretNode.IsNone;
            if (hadPrevious && _arena.IsAlive(_lastCaretNode))
            {
                _arena.MarkDirty(_lastCaretNode, DirtyFlags.Paint);
            }
            _lastCaretNode = NodeId.None;
            _scrolledInputNode = NodeId.None;
            _scrolledInputOffsetX = 0f;
            _lastCaretActivityVersion = 0;
            _lastCaretTextRef = null;
            IsCaretVisible = true;
            _caretBlinkElapsedMs = 0.0;
            _hasCaretClockTimestamp = false;
            return hadPrevious;
        }

        var currentText = _arena.GetText(caretNode);
        var inputTable = TextInputStateTable.TryGetFor(_arena);
        NodeTextInputState state = default;
        var hasState = inputTable is not null && inputTable.TryGet(_arena, caretNode, out state);
        var activityVersion = hasState ? state.ActivityVersion : 0;
        var hasSelection = hasState && !state.IsShowingPlaceholder && state.SelectionEnd > state.SelectionStart;

        if (caretNode != _lastCaretNode
            || activityVersion != _lastCaretActivityVersion
            || !ReferenceEquals(currentText, _lastCaretTextRef))
        {
            var prevNode = _lastCaretNode;
            if (!prevNode.IsNone && prevNode != caretNode && _arena.IsAlive(prevNode))
            {
                _arena.MarkDirty(prevNode, DirtyFlags.Paint);
            }
            if (prevNode != caretNode && _scrolledInputNode == prevNode)
            {
                _scrolledInputNode = NodeId.None;
                _scrolledInputOffsetX = 0f;
            }

            var wasHidden = !IsCaretVisible;
            _lastCaretNode = caretNode;
            _lastCaretActivityVersion = activityVersion;
            _lastCaretTextRef = currentText;
            IsCaretVisible = true;
            _caretBlinkElapsedMs = 0.0;
            _lastCaretClockTimestamp = AnimationClock is { } clk ? clk.GetTimestamp() : Stopwatch.GetTimestamp();
            _hasCaretClockTimestamp = true;
            if (wasHidden || prevNode != caretNode)
            {
                _arena.MarkDirty(caretNode, DirtyFlags.Paint);
                return true;
            }
            return false;
        }

        if (!CaretBlinkEnabled || CaretBlinkIntervalMs <= 0.0 || hasSelection)
        {
            _caretBlinkElapsedMs = 0.0;
            _lastCaretClockTimestamp = AnimationClock is { } clk ? clk.GetTimestamp() : Stopwatch.GetTimestamp();
            _hasCaretClockTimestamp = true;
            if (!IsCaretVisible && !hasSelection)
            {
                IsCaretVisible = true;
                _arena.MarkDirty(caretNode, DirtyFlags.Paint);
                return true;
            }
            return false;
        }

        double deltaMs;
        if (explicitDeltaMs >= 0.0)
        {
            deltaMs = explicitDeltaMs;
            _lastCaretClockTimestamp = AnimationClock is { } clk ? clk.GetTimestamp() : Stopwatch.GetTimestamp();
            _hasCaretClockTimestamp = true;
        }
        else if (AnimationClock is { } clock)
        {
            var now = clock.GetTimestamp();
            deltaMs = _hasCaretClockTimestamp
                ? Math.Max(0.0, (now - _lastCaretClockTimestamp) * 1000.0 / clock.TimestampFrequency)
                : 0.0;
            _lastCaretClockTimestamp = now;
            _hasCaretClockTimestamp = true;
        }
        else
        {
            var now = Stopwatch.GetTimestamp();
            deltaMs = _hasCaretClockTimestamp ? ElapsedMs(_lastCaretClockTimestamp, now) : 0.0;
            _lastCaretClockTimestamp = now;
            _hasCaretClockTimestamp = true;
        }

        _caretBlinkElapsedMs += deltaMs;
        if (_caretBlinkElapsedMs < CaretBlinkIntervalMs)
        {
            return false;
        }

        var flips = (int)(_caretBlinkElapsedMs / CaretBlinkIntervalMs);
        _caretBlinkElapsedMs -= flips * CaretBlinkIntervalMs;
        if ((flips & 1) != 0)
        {
            IsCaretVisible = !IsCaretVisible;
            _arena.MarkDirty(caretNode, DirtyFlags.Paint);
            return true;
        }
        return false;
    }

    private bool IsSingleLineScrollingInput(
        NodeId node,
        bool hasCssTextStyle,
        CssWhiteSpace cssWhiteSpace,
        CssTextOverflow cssTextOverflow,
        TextParagraphStyle? explicitNodeTextStyle)
        => hasCssTextStyle
            && cssWhiteSpace == CssWhiteSpace.NoWrap
            && cssTextOverflow != CssTextOverflow.Ellipsis
            && string.IsNullOrEmpty(explicitNodeTextStyle?.Ellipsis)
            && _arena.GetTag(node) == ElementTag.Input;

    private float MeasureUnwrappedSingleLineWidth(string text, float fontSize, TextParagraphStyle? style)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var family = style?.FontFamily;
        return EstimatedTextCaretMeasurer.MeasureUnwrappedWidth(_layout.TextMeasurer, text, baseSize, baseWeight, baseLineHeight, family);
    }

    private float ClearSingleLineInputScrollIfOwned(NodeId node)
    {
        if (_scrolledInputNode == node)
        {
            _scrolledInputNode = NodeId.None;
            _scrolledInputOffsetX = 0f;
        }
        return 0f;
    }

    private float UpdateSingleLineInputScrollX(NodeId node, float caretX, float fullLineWidth, float viewportWidth)
    {
        var visibleSpan = MathF.Max(0f, viewportWidth - DefaultCaretWidthPx - 1f);
        if (visibleSpan <= 0f || fullLineWidth <= visibleSpan)
        {
            return ClearSingleLineInputScrollIfOwned(node);
        }

        var maxScroll = MathF.Max(0f, fullLineWidth - visibleSpan);
        var scrollX = _scrolledInputNode == node ? _scrolledInputOffsetX : 0f;
        if (caretX - scrollX > visibleSpan)
        {
            scrollX = caretX - visibleSpan;
        }
        else if (caretX - scrollX < 0f)
        {
            scrollX = caretX;
        }

        scrollX = Math.Clamp(scrollX, 0f, maxScroll);
        scrollX = SnapScrollOffsetToPhysicalPixel(scrollX, _currentScaleFactor);
        if (scrollX <= 0.001f)
        {
            return ClearSingleLineInputScrollIfOwned(node);
        }

        _scrolledInputNode = node;
        _scrolledInputOffsetX = scrollX;
        return scrollX;
    }

    private void EnsureCaretMetricsCached(
        NodeId node,
        string actualText,
        bool showingPlaceholder,
        int caretIndex,
        int selStart,
        int selEnd,
        float fontSize,
        float contentWidth,
        bool isSingleLineScroll,
        TextParagraphStyle? style)
    {
        var isNativeBacked = _layout.TextMeasurer.IsNativeBacked;
        if (_caretCacheNode == node
            && ReferenceEquals(_caretCacheText, actualText)
            && _caretCacheShowingPlaceholder == showingPlaceholder
            && _caretCacheCaretIndex == caretIndex
            && _caretCacheSelStart == selStart
            && _caretCacheSelEnd == selEnd
            && _caretCacheFontSize == fontSize
            && _caretCacheContentWidth == contentWidth
            && _caretCacheNativeBacked == isNativeBacked
            && _caretCacheSingleLineScroll == isSingleLineScroll
            && ReferenceEquals(_caretCacheStyle, style))
        {
            return;
        }

        var fullLineWidth = isSingleLineScroll && !string.IsNullOrEmpty(actualText)
            ? MeasureUnwrappedSingleLineWidth(actualText, fontSize, style)
            : 0f;
        var visibleSpan = MathF.Max(0f, contentWidth - DefaultCaretWidthPx - 1f);
        var singleLineOverflows = isSingleLineScroll && contentWidth > 0f && fullLineWidth > visibleSpan;
        var maxWidth = singleLineOverflows
            ? float.PositiveInfinity
            : (contentWidth > 0f ? contentWidth : float.PositiveInfinity);

        var caretMeasurer = _backend.CaretMeasurer;
        _caretCacheGeom = caretMeasurer is not null
            ? caretMeasurer.MeasureCaret(actualText, caretIndex, fontSize, maxWidth, style)
            : EstimatedTextCaretMeasurer.MeasureCaret(actualText, caretIndex, fontSize, maxWidth, style, _layout.TextMeasurer);

        var lineProbeReq = new TextMeasureRequest(
            string.Empty,
            fontSize > 0f ? fontSize : 14f,
            float.PositiveInfinity,
            style is { FontWeight: > 0 } ? style.FontWeight : 400,
            style?.LineHeight ?? 0f,
            style?.FontFamily);
        var lineProbeMetrics = _layout.TextMeasurer.Measure(in lineProbeReq);
        var lineH = _caretCacheGeom.Height > 0f ? _caretCacheGeom.Height : lineProbeMetrics.Height;
        _caretCacheAlphabeticBaseline = lineProbeMetrics.AlphabeticBaseline > 0f
            ? lineProbeMetrics.AlphabeticBaseline
            : lineH * 0.8f;
        _caretCacheIdeographicBaseline = MathF.Min(
            MathF.Max(lineH, _caretCacheAlphabeticBaseline),
            _caretCacheAlphabeticBaseline + ((fontSize > 0f ? fontSize : 14f) * 0.12f));

        _caretCacheSelCount = selEnd > selStart
            ? (caretMeasurer is not null
                ? caretMeasurer.MeasureSelectionRects(actualText, selStart, selEnd, fontSize, maxWidth, style, _cachedSelectionRects)
                : EstimatedTextCaretMeasurer.MeasureSelectionRects(actualText, selStart, selEnd, fontSize, maxWidth, style, _cachedSelectionRects, _layout.TextMeasurer))
            : 0;

        _caretCacheNode = node;
        _caretCacheText = actualText;
        _caretCacheShowingPlaceholder = showingPlaceholder;
        _caretCacheCaretIndex = caretIndex;
        _caretCacheSelStart = selStart;
        _caretCacheSelEnd = selEnd;
        _caretCacheFontSize = fontSize;
        _caretCacheContentWidth = contentWidth;
        _caretCacheNativeBacked = isNativeBacked;
        _caretCacheSingleLineScroll = isSingleLineScroll;
        _caretCacheFullLineWidth = fullLineWidth;
        _caretCacheStyle = style;
    }

    private static uint ResolveCaretColor(in NodeVisualStyle visual, bool hasInputState, in NodeTextInputState state, bool showingPlaceholder)
    {
        if (hasInputState && state.CaretColorRgba != 0u)
        {
            return state.CaretColorRgba;
        }

        var baseColor = visual.TextColorRgba;
        if ((baseColor >> 24) == 0u)
        {
            return 0xFF1F1F1Fu;
        }

        if (showingPlaceholder)
        {
            // Placeholder uses the same RGB hue as ColorText with reduced alpha (~25%); restore full caret legibility in Light & Dark themes.
            var alpha = baseColor >> 24;
            if (alpha < 0xD9u)
            {
                return (baseColor & 0x00FFFFFFu) | (0xD9u << 24);
            }
        }

        return baseColor;
    }

    private TextParagraphStyle ApplyNodeFontFamily(TextParagraphStyle? effectiveStyle, string nodeFontFamily)
    {
        if (effectiveStyle is null)
        {
            if (!_fontFamilyStyleCache.TryGetValue(nodeFontFamily, out var cached))
            {
                cached = new TextParagraphStyle { FontFamily = nodeFontFamily }.CreateImmutableSnapshot();
                _fontFamilyStyleCache[nodeFontFamily] = cached;
            }
            return cached;
        }

        if (!string.IsNullOrWhiteSpace(effectiveStyle.FontFamily))
        {
            return effectiveStyle;
        }

        if (ReferenceEquals(effectiveStyle, s_alignCenterTop)
            || ReferenceEquals(effectiveStyle, s_alignRightTop)
            || ReferenceEquals(effectiveStyle, s_alignLeftMiddle)
            || ReferenceEquals(effectiveStyle, s_alignCenterMiddle)
            || ReferenceEquals(effectiveStyle, s_alignRightMiddle))
        {
            var key = (nodeFontFamily, effectiveStyle);
            if (!_fontFamilyAlignedStyleCache.TryGetValue(key, out var cachedAligned))
            {
                cachedAligned = CloneWithFontFamily(effectiveStyle, nodeFontFamily);
                _fontFamilyAlignedStyleCache[key] = cachedAligned;
            }
            return cachedAligned;
        }

        return CloneWithFontFamily(effectiveStyle, nodeFontFamily);
    }

    private static TextParagraphStyle CloneWithFontFamily(TextParagraphStyle source, string fontFamily)
        => new TextParagraphStyle
        {
            FontWeight = source.FontWeight,
            HasExplicitFontWeight = source.HasExplicitFontWeight,
            FontStyle = source.FontStyle,
            LineHeight = source.LineHeight,
            HasExplicitLineHeight = source.HasExplicitLineHeight,
            MaxLines = source.MaxLines,
            Ellipsis = source.Ellipsis,
            FontFamily = fontFamily,
            FontFallbackChain = source.FontFallbackChain,
            Alignment = source.Alignment,
            BaselineAlignment = source.BaselineAlignment,
            TargetBaselineOffset = source.TargetBaselineOffset,
            Decorations = source.Decorations,
            DecorationColorRgba = source.DecorationColorRgba,
            LetterSpacing = source.LetterSpacing,
            TextShadow = source.TextShadow,
            WordBreak = source.WordBreak,
            OverflowWrap = source.OverflowWrap,
            Spans = source.Spans
        }.CreateImmutableSnapshot();

    private TextParagraphStyle? ApplyCssFontWeightAndLineHeight(
        TextParagraphStyle? effectiveStyle,
        TextParagraphStyle? explicitNodeTextStyle,
        int cssFontWeight,
        bool hasCssFontWeight,
        float cssLineHeight,
        bool hasCssLineHeight)
    {
        var useCssWeight = hasCssFontWeight && (explicitNodeTextStyle is null || !explicitNodeTextStyle.HasExplicitFontWeight);
        var useCssLineHeight = hasCssLineHeight && (explicitNodeTextStyle is null || !explicitNodeTextStyle.HasExplicitLineHeight);
        if (!useCssWeight && !useCssLineHeight)
        {
            return effectiveStyle;
        }

        var targetWeight = useCssWeight
            ? (cssFontWeight > 0 ? cssFontWeight : 400)
            : (effectiveStyle?.FontWeight ?? 400);
        var targetLineHeight = useCssLineHeight
            ? (cssLineHeight > 0f ? cssLineHeight : 0f)
            : (effectiveStyle?.LineHeight ?? 0f);

        if (effectiveStyle is null && targetWeight == 400 && targetLineHeight == 0f)
        {
            return null;
        }

        var targetLineHeightBits = BitConverter.SingleToInt32Bits(targetLineHeight);
        if (effectiveStyle is not null
            && effectiveStyle.FontWeight == targetWeight
            && BitConverter.SingleToInt32Bits(effectiveStyle.LineHeight) == targetLineHeightBits)
        {
            return effectiveStyle;
        }

        var key = new CssFontMetricsStyleKey(effectiveStyle, targetWeight, targetLineHeightBits);
        var cache = _cssFontMetricsStyleCache;
        if (cache is not null && cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        TextParagraphStyle created;
        if (effectiveStyle is null)
        {
            created = new TextParagraphStyle
            {
                FontWeight = targetWeight,
                HasExplicitFontWeight = useCssWeight,
                LineHeight = targetLineHeight,
                HasExplicitLineHeight = useCssLineHeight
            }.CreateImmutableSnapshot();
        }
        else
        {
            created = new TextParagraphStyle
            {
                FontWeight = targetWeight,
                HasExplicitFontWeight = useCssWeight || effectiveStyle.HasExplicitFontWeight,
                FontStyle = effectiveStyle.FontStyle,
                LineHeight = targetLineHeight,
                HasExplicitLineHeight = useCssLineHeight || effectiveStyle.HasExplicitLineHeight,
                MaxLines = effectiveStyle.MaxLines,
                Ellipsis = effectiveStyle.Ellipsis,
                FontFamily = effectiveStyle.FontFamily,
                FontFallbackChain = effectiveStyle.FontFallbackChain,
                Alignment = effectiveStyle.Alignment,
                BaselineAlignment = effectiveStyle.BaselineAlignment,
                TargetBaselineOffset = effectiveStyle.TargetBaselineOffset,
                Decorations = effectiveStyle.Decorations,
                DecorationColorRgba = effectiveStyle.DecorationColorRgba,
                LetterSpacing = effectiveStyle.LetterSpacing,
                TextShadow = effectiveStyle.TextShadow,
                WordBreak = effectiveStyle.WordBreak,
                OverflowWrap = effectiveStyle.OverflowWrap,
                Spans = effectiveStyle.Spans
            }.CreateImmutableSnapshot();
        }

        cache ??= new Dictionary<CssFontMetricsStyleKey, TextParagraphStyle>(16);
        _cssFontMetricsStyleCache = cache;
        if (cache.Count >= 256)
        {
            cache.Clear();
        }
        cache[key] = created;
        return created;
    }

    private GradientBrush? ResolveCachedCssGradient(string cssGradient)
    {
        var cache = _cssGradientCache;
        if (cache is not null)
        {
            for (var i = 0; i < cache.Count; i++)
            {
                if (string.Equals(cache[i].Css, cssGradient, StringComparison.Ordinal))
                {
                    return cache[i].Brush;
                }
            }
        }

        GradientBrush? parsed = null;
        if (CssGradientParser.TryParse(cssGradient, out var brush) && brush is not null)
        {
            parsed = brush.CreateImmutableSnapshot();
        }

        if (cache is null)
        {
            cache = [with(4)];
            _cssGradientCache = cache;
        }
        if (cache.Count < 64)
        {
            cache.Add(new CssGradientCacheEntry(cssGradient, parsed));
        }
        return parsed;
    }

    private void ComputeStickyOffset(
        NodeId node,
        in LayoutRect nodeBorderBox,
        in ExtendedLayoutStyle ext,
        out float dx,
        out float dy)
    {
        dx = 0f;
        dy = 0f;
        var parent = _arena.GetTopology(node).Parent;
        if (parent.IsNone || !_arena.IsAlive(parent)) return;

        // Locate nearest scrolling ancestor
        var scrollAnc = parent;
        while (!scrollAnc.IsNone && _arena.IsAlive(scrollAnc))
        {
            var ancExt = LayoutStyleTable.GetStyle(_arena, scrollAnc);
            if (ancExt.IsScrollContainer)
            {
                var scroll = LayoutStyleTable.GetScrollState(_arena, scrollAnc);
                var ancContent = _arena.GetBoxModel(scrollAnc).ContentBox;
                var containing = _arena.GetBoxModel(parent).ContentBox;

                if (!ext.InsetTop.IsAuto && ext.InsetTop.TryResolve(ancContent.Height, out var topPx))
                {
                    var minY = ancContent.Y + scroll.ScrollOffsetY + topPx;
                    var maxY = containing.Bottom - nodeBorderBox.Height;
                    var clampedY = MathF.Min(MathF.Max(nodeBorderBox.Y, minY), MathF.Max(nodeBorderBox.Y, maxY));
                    dy = clampedY - nodeBorderBox.Y;
                }
                if (!ext.InsetLeft.IsAuto && ext.InsetLeft.TryResolve(ancContent.Width, out var leftPx))
                {
                    var minX = ancContent.X + scroll.ScrollOffsetX + leftPx;
                    var maxX = containing.Right - nodeBorderBox.Width;
                    var clampedX = MathF.Min(MathF.Max(nodeBorderBox.X, minX), MathF.Max(nodeBorderBox.X, maxX));
                    dx = clampedX - nodeBorderBox.X;
                }
                return;
            }
            scrollAnc = _arena.GetTopology(scrollAnc).Parent;
        }
    }

    private static string ApplyTextTransform(string text, CssTextTransform transform) => transform switch
    {
        CssTextTransform.Uppercase => text.ToUpperInvariant(),
        CssTextTransform.Lowercase => text.ToLowerInvariant(),
        CssTextTransform.Capitalize => CapitalizeWords(text),
        _ => text
    };

    private static string CapitalizeWords(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var chars = text.ToCharArray();
        var atWordStart = true;
        for (var i = 0; i < chars.Length; i++)
        {
            if (char.IsWhiteSpace(chars[i]))
            {
                atWordStart = true;
            }
            else if (atWordStart)
            {
                chars[i] = char.ToUpperInvariant(chars[i]);
                atWordStart = false;
            }
        }
        return new string(chars);
    }

    private void RecordNodeBorder(
        NodeId node,
        DisplayList target,
        in LayoutRect borderBox,
        in EdgeInsets border,
        float borderRadius,
        uint fallbackBorderColorRgba,
        CornerRadii cornerRadii = default)
    {
        uint topColor;
        uint rightColor;
        uint bottomColor;
        uint leftColor;
        if (StyleResolver.TryGetSideBorderColors(_arena, node, out var sideColors))
        {
            topColor = sideColors.ResolveTop(fallbackBorderColorRgba);
            rightColor = sideColors.ResolveRight(fallbackBorderColorRgba);
            bottomColor = sideColors.ResolveBottom(fallbackBorderColorRgba);
            leftColor = sideColors.ResolveLeft(fallbackBorderColorRgba);
        }
        else
        {
            topColor = fallbackBorderColorRgba;
            rightColor = fallbackBorderColorRgba;
            bottomColor = fallbackBorderColorRgba;
            leftColor = fallbackBorderColorRgba;
        }

        CssBorderStyle topStyle;
        CssBorderStyle rightStyle;
        CssBorderStyle bottomStyle;
        CssBorderStyle leftStyle;
        if (StyleResolver.TryGetComputedBorderStyle(_arena, node, out var uniformStyle, out var sideStyles))
        {
            topStyle = sideStyles.ResolveTop(uniformStyle);
            rightStyle = sideStyles.ResolveRight(uniformStyle);
            bottomStyle = sideStyles.ResolveBottom(uniformStyle);
            leftStyle = sideStyles.ResolveLeft(uniformStyle);
        }
        else
        {
            topStyle = CssBorderStyle.Solid;
            rightStyle = CssBorderStyle.Solid;
            bottomStyle = CssBorderStyle.Solid;
            leftStyle = CssBorderStyle.Solid;
        }

        // Fast path: uniform 4-sided border with identical visible color & style uses single rounded-rect stroke command.
        if (border.Top > 0f
            && border.Top == border.Right
            && border.Top == border.Bottom
            && border.Top == border.Left
            && topColor == rightColor
            && topColor == bottomColor
            && topColor == leftColor
            && topStyle == rightStyle
            && topStyle == bottomStyle
            && topStyle == leftStyle)
        {
            if ((topColor >> 24) != 0 && topStyle != CssBorderStyle.None)
            {
                target.DrawBorderRRect(borderBox, borderRadius, border.Top, topColor, topStyle, cornerRadii);
            }
            return;
        }

        var drawTop = border.Top > 0f && (topColor >> 24) != 0 && topStyle != CssBorderStyle.None;
        var drawRight = border.Right > 0f && (rightColor >> 24) != 0 && rightStyle != CssBorderStyle.None;
        var drawBottom = border.Bottom > 0f && (bottomColor >> 24) != 0 && bottomStyle != CssBorderStyle.None;
        var drawLeft = border.Left > 0f && (leftColor >> 24) != 0 && leftStyle != CssBorderStyle.None;
        if (!drawTop && !drawRight && !drawBottom && !drawLeft)
        {
            return;
        }

        var clipRounded = borderRadius > 0f;
        if (clipRounded)
        {
            target.PushClipRRect(borderBox, borderRadius, ClipOperation.Intersect);
        }

        if (drawTop)
        {
            if (topStyle == CssBorderStyle.Solid)
            {
                target.DrawRect(new LayoutRect(borderBox.X, borderBox.Y, borderBox.Width, border.Top), topColor);
            }
            else
            {
                var y = borderBox.Y + (border.Top * 0.5f);
                target.DrawLine(borderBox.X, y, borderBox.Right, y, border.Top, topColor, topStyle);
            }
        }
        if (drawBottom)
        {
            if (bottomStyle == CssBorderStyle.Solid)
            {
                target.DrawRect(
                    new LayoutRect(borderBox.X, borderBox.Bottom - border.Bottom, borderBox.Width, border.Bottom),
                    bottomColor);
            }
            else
            {
                var y = borderBox.Bottom - (border.Bottom * 0.5f);
                target.DrawLine(borderBox.X, y, borderBox.Right, y, border.Bottom, bottomColor, bottomStyle);
            }
        }

        var sideTop = borderBox.Y + border.Top;
        var sideHeight = MathF.Max(0f, borderBox.Height - border.Top - border.Bottom);
        if (sideHeight > 0f)
        {
            if (drawLeft)
            {
                if (leftStyle == CssBorderStyle.Solid)
                {
                    target.DrawRect(new LayoutRect(borderBox.X, sideTop, border.Left, sideHeight), leftColor);
                }
                else
                {
                    var x = borderBox.X + (border.Left * 0.5f);
                    target.DrawLine(x, sideTop, x, sideTop + sideHeight, border.Left, leftColor, leftStyle);
                }
            }
            if (drawRight)
            {
                if (rightStyle == CssBorderStyle.Solid)
                {
                    target.DrawRect(new LayoutRect(borderBox.Right - border.Right, sideTop, border.Right, sideHeight), rightColor);
                }
                else
                {
                    var x = borderBox.Right - (border.Right * 0.5f);
                    target.DrawLine(x, sideTop, x, sideTop + sideHeight, border.Right, rightColor, rightStyle);
                }
            }
        }

        if (clipRounded)
        {
            target.PopClip();
        }
    }

    private TextParagraphStyle ApplyCssTextStyle(
        NodeId node,
        TextParagraphStyle? effectiveStyle,
        TextParagraphStyle? explicitNodeTextStyle,
        CssTextAlign cssTextAlign,
        CssWhiteSpace cssWhiteSpace,
        CssTextOverflow cssTextOverflow)
    {
        var alignment = effectiveStyle?.Alignment ?? TextAlignment.Left;
        if (explicitNodeTextStyle is null && cssTextAlign != CssTextAlign.Unset)
        {
            var isRtl = _arena.GetLayoutSpec(node).Direction == LayoutDirection.Rtl;
            alignment = cssTextAlign switch
            {
                CssTextAlign.Left => TextAlignment.Left,
                CssTextAlign.Center => TextAlignment.Center,
                CssTextAlign.Right => TextAlignment.Right,
                CssTextAlign.Justify => TextAlignment.Justify,
                CssTextAlign.Start => isRtl ? TextAlignment.Right : TextAlignment.Left,
                CssTextAlign.End => isRtl ? TextAlignment.Left : TextAlignment.Right,
                _ => alignment
            };
        }

        var maxLines = effectiveStyle?.MaxLines ?? 0;
        if (maxLines == 0 && (cssWhiteSpace == CssWhiteSpace.NoWrap || cssTextOverflow == CssTextOverflow.Ellipsis))
        {
            maxLines = 1;
        }

        var wantsEllipsis = cssTextOverflow == CssTextOverflow.Ellipsis && string.IsNullOrEmpty(effectiveStyle?.Ellipsis);
        var hasEffectiveEllipsis = wantsEllipsis || !string.IsNullOrEmpty(effectiveStyle?.Ellipsis);

        if (effectiveStyle is not null
            && effectiveStyle.Alignment == alignment
            && effectiveStyle.MaxLines == maxLines
            && !wantsEllipsis)
        {
            return effectiveStyle;
        }

        var cache = _cssTextStyleCache;
        if (cache is not null)
        {
            for (var i = 0; i < cache.Count; i++)
            {
                var entry = cache[i];
                if (ReferenceEquals(entry.BaseStyle, effectiveStyle)
                    && entry.Alignment == alignment
                    && entry.MaxLines == maxLines
                    && entry.Ellipsis == hasEffectiveEllipsis)
                {
                    return entry.Resolved;
                }
            }
        }

        TextParagraphStyle created;
        if (effectiveStyle is null)
        {
            created = new TextParagraphStyle
            {
                Alignment = alignment,
                MaxLines = maxLines,
                Ellipsis = wantsEllipsis ? "…" : null
            }.CreateImmutableSnapshot();
        }
        else
        {
            created = new TextParagraphStyle
            {
                FontWeight = effectiveStyle.FontWeight,
                HasExplicitFontWeight = effectiveStyle.HasExplicitFontWeight,
                FontStyle = effectiveStyle.FontStyle,
                LineHeight = effectiveStyle.LineHeight,
                HasExplicitLineHeight = effectiveStyle.HasExplicitLineHeight,
                MaxLines = maxLines,
                Ellipsis = wantsEllipsis ? "…" : effectiveStyle.Ellipsis,
                FontFamily = effectiveStyle.FontFamily,
                FontFallbackChain = effectiveStyle.FontFallbackChain,
                Alignment = alignment,
                BaselineAlignment = effectiveStyle.BaselineAlignment,
                TargetBaselineOffset = effectiveStyle.TargetBaselineOffset,
                Decorations = effectiveStyle.Decorations,
                DecorationColorRgba = effectiveStyle.DecorationColorRgba,
                LetterSpacing = effectiveStyle.LetterSpacing,
                TextShadow = effectiveStyle.TextShadow,
                WordBreak = effectiveStyle.WordBreak,
                OverflowWrap = effectiveStyle.OverflowWrap,
                Spans = effectiveStyle.Spans
            }.CreateImmutableSnapshot();
        }

        // Keep cache compact and allocation-free on steady-state frames.
        if (cache is null)
        {
            cache = [with(8)];
            _cssTextStyleCache = cache;
        }
        if (cache.Count < 64)
        {
            cache.Add(new CssTextStyleCacheEntry(effectiveStyle, alignment, maxLines, hasEffectiveEllipsis, created));
        }
        return created;
    }

    private bool AdvanceScrollIndicators(double explicitDeltaMs)
    {
        if (_scrollIndicators.Count == 0)
        {
            _hasScrollIndicatorTimestamp = false;
            return false;
        }

        double deltaMs;
        if (explicitDeltaMs >= 0.0)
        {
            deltaMs = explicitDeltaMs;
            _lastScrollIndicatorTimestamp = AnimationClock is { } clk ? clk.GetTimestamp() : Stopwatch.GetTimestamp();
            _hasScrollIndicatorTimestamp = true;
        }
        else if (AnimationClock is { } clock)
        {
            var now = clock.GetTimestamp();
            deltaMs = _hasScrollIndicatorTimestamp
                ? Math.Max(0.0, (now - _lastScrollIndicatorTimestamp) * 1000.0 / clock.TimestampFrequency)
                : 0.0;
            _lastScrollIndicatorTimestamp = now;
            _hasScrollIndicatorTimestamp = true;
        }
        else
        {
            var now = Stopwatch.GetTimestamp();
            deltaMs = _hasScrollIndicatorTimestamp ? ElapsedMs(_lastScrollIndicatorTimestamp, now) : 0.0;
            _lastScrollIndicatorTimestamp = now;
            _hasScrollIndicatorTimestamp = true;
        }

        var changed = false;
        var dt = (float)deltaMs;
        for (var i = _scrollIndicators.Count - 1; i >= 0; i--)
        {
            var state = _scrollIndicators[i];
            if (state.Node.IsNone || !_arena.IsAlive(state.Node))
            {
                _scrollIndicators.RemoveAt(i);
                changed = true;
                continue;
            }

            var nextRemaining = state.RemainingMs - dt;
            if (nextRemaining <= 0f)
            {
                _scrollIndicators.RemoveAt(i);
                _arena.MarkDirty(state.Node, DirtyFlags.Paint);
                changed = true;
                continue;
            }

            var nextOpacity = nextRemaining <= ScrollIndicatorFadeMs
                ? Math.Clamp(nextRemaining / ScrollIndicatorFadeMs, 0f, 1f)
                : 1f;

            if (MathF.Abs(nextOpacity - state.Opacity) > 0.0005f)
            {
                _arena.MarkDirty(state.Node, DirtyFlags.Paint);
                changed = true;
            }

            state.RemainingMs = nextRemaining;
            state.Opacity = nextOpacity;
            _scrollIndicators[i] = state;
        }

        if (_scrollIndicators.Count == 0)
        {
            _hasScrollIndicatorTimestamp = false;
        }

        return changed;
    }

    private bool TryGetScrollIndicatorOpacity(NodeId node, out float opacity)
    {
        for (var i = 0; i < _scrollIndicators.Count; i++)
        {
            if (_scrollIndicators[i].Node == node)
            {
                opacity = _scrollIndicators[i].Opacity;
                return opacity > 0.01f;
            }
        }
        opacity = 0f;
        return false;
    }

    private void RecordAutoFadingVerticalScrollbar(NodeId node, DisplayList target, in LayoutRect viewportBox, float alpha)
    {
        var scroll = LayoutStyleTable.GetScrollState(_arena, node);
        if (scroll.MaxScrollY <= 1f)
        {
            return;
        }

        var viewportH = scroll.ViewportHeight > 0f ? scroll.ViewportHeight : viewportBox.Height;
        var contentH = scroll.ScrollContentHeight > viewportH ? scroll.ScrollContentHeight : (viewportH + scroll.MaxScrollY);
        if (viewportH <= 0f || contentH <= viewportH)
        {
            return;
        }

        var trackInsetY = ScrollIndicatorEdgeInsetPx;
        var trackHeight = viewportBox.Height - (trackInsetY * 2f);
        if (trackHeight <= 4f || viewportBox.Width <= ScrollIndicatorWidthPx + ScrollIndicatorEdgeInsetPx)
        {
            return;
        }

        var proportionalThumbH = trackHeight * (viewportH / contentH);
        var minThumbH = MathF.Min(ScrollIndicatorMinThumbHeightPx, trackHeight);
        var thumbH = Math.Clamp(proportionalThumbH, minThumbH, trackHeight);
        var maxThumbTravel = MathF.Max(0f, trackHeight - thumbH);
        var scrollProgress = Math.Clamp(scroll.ScrollOffsetY / scroll.MaxScrollY, 0f, 1f);
        var thumbY = viewportBox.Y + trackInsetY + (maxThumbTravel * scrollProgress);
        var thumbX = viewportBox.Right - ScrollIndicatorEdgeInsetPx - ScrollIndicatorWidthPx;

        var alphaByte = (byte)Math.Clamp((int)MathF.Round(ScrollIndicatorMaxAlpha * alpha * 255f, MidpointRounding.AwayFromZero), 0, 255);
        if (alphaByte == 0)
        {
            return;
        }

        // Packed 0xAARRGGBB neutral gray rgba(128, 128, 128, 0.48 * alpha).
        var colorRgba = ((uint)alphaByte << 24) | 0x00808080u;
        target.DrawRRect(
            new LayoutRect(thumbX, thumbY, ScrollIndicatorWidthPx, thumbH),
            ScrollIndicatorRadiusPx,
            colorRgba);
    }

    internal static float SnapScrollOffsetToPhysicalPixel(float scrollOffset, float scaleFactor)
    {
        if (scrollOffset == 0f || scaleFactor <= 0f || !float.IsFinite(scaleFactor))
        {
            return scrollOffset;
        }

        return MathF.Round(scrollOffset * scaleFactor) / scaleFactor;
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;
}
