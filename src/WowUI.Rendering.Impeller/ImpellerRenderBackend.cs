using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using NImpeller;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Rendering.Impeller;

public enum ImpellerGraphicsApi : byte
{
    Auto = 0,
    Metal = 1,
    Vulkan = 2,
    OpenGLES = 3
}

/// <summary>Measured GPU backend initialization breakdown (all values in milliseconds; zero in headless mode).</summary>
public readonly record struct ImpellerStartupTimings(
    double VulkanLoaderMs,
    double VulkanContextMs,
    double SwapchainCreateMs,
    double FontFileReadMs,
    double FontRegisterMs,
    long FontBytesLoaded,
    int FontsLoaded)
{
    /// <summary>Total font loading time (disk read + Impeller RegisterFont).</summary>
    public double TotalFontLoadMs => FontFileReadMs + FontRegisterMs;

    /// <summary>Total backend attach duration across loader, Vulkan context, swapchain, and typography.</summary>
    public double TotalAttachMs => VulkanLoaderMs + VulkanContextMs + SwapchainCreateMs + TotalFontLoadMs;
}

/// <summary>
/// Native GPU rendering backend powered by Flutter Impeller via Avalonia.NImpeller (impeller.h).
/// Supports both real hardware Vulkan Swapchain rendering on Win32 and headless mode for unit tests.
/// </summary>
public sealed partial class ImpellerRenderBackend : IRenderBackend, IRichTextMeasurer, ITextCaretMeasurer
{
    /// <summary>
    /// Native Objective-C autorelease pool bindings for Apple platforms (iOS / macOS).
    /// Zero reflection and Native AOT compatible; every call site is guarded by
    /// <see cref="OperatingSystem.IsIOS"/> or <see cref="OperatingSystem.IsMacOS"/>.
    /// </summary>
    private static partial class AppleObjcInterop
    {
        private const string ObjCLib = "/usr/lib/libobjc.A.dylib";

        [LibraryImport(ObjCLib, EntryPoint = "objc_autoreleasePoolPush")]
        internal static partial nint AutoreleasePoolPush();

        [LibraryImport(ObjCLib, EntryPoint = "objc_autoreleasePoolPop")]
        internal static partial void AutoreleasePoolPop(nint pool);
    }

    /// <summary>
    /// Zero-allocation stack-only Objective-C <c>@autoreleasepool</c> scope for Metal operations executing on
    /// <c>WowUI.RasterThread</c> (a plain .NET thread without an <c>NSRunLoop</c>). No-op on non-Apple OSes.
    /// </summary>
    private readonly ref struct AppleAutoreleasePoolScope
    {
        private readonly nint _pool;

        private AppleAutoreleasePoolScope(nint pool) => _pool = pool;

        public static AppleAutoreleasePoolScope Enter()
        {
            if (OperatingSystem.IsIOS() || OperatingSystem.IsMacOS())
            {
                return new AppleAutoreleasePoolScope(AppleObjcInterop.AutoreleasePoolPush());
            }

            return default;
        }

        public void Dispose()
        {
            if (_pool != 0 && (OperatingSystem.IsIOS() || OperatingSystem.IsMacOS()))
            {
                AppleObjcInterop.AutoreleasePoolPop(_pool);
            }
        }
    }
    private readonly record struct ParagraphCacheKey(string Text, float FontSize, uint ColorRgba, int LayoutWidthPx);
    private readonly record struct MeasureCacheKey(
        string Text,
        float FontSize,
        int FontWeight,
        float LineHeight,
        string Family,
        int MaxWidthQuarterPx,
        float LetterSpacing,
        CssWordBreak WordBreak,
        CssOverflowWrap OverflowWrap,
        CssFontStyle FontStyle);
    private readonly record struct SingleLineParagraphKey(string Text, float FontSize, uint ColorRgba);
    private readonly record struct CachedNativeLayer(
        uint Version,
        ImpellerDisplayList DisplayList,
        int CommandCount,
        bool HasBlurredShadow,
        LayoutRect LocalBounds,
        float ScaleX = 1f,
        float ScaleY = 1f);
    private readonly record struct CachedNativeParagraph(ImpellerParagraph Paragraph, long LastUsedFrame, float IntrinsicWidth = 0f);

    private readonly struct RichParagraphLookupKey(
        string text,
        float fontSize,
        uint colorRgba,
        int layoutWidthPx,
        TextParagraphStyle style)
    {
        public readonly string Text = text;
        public readonly float FontSize = fontSize;
        public readonly uint ColorRgba = colorRgba;
        public readonly int LayoutWidthPx = layoutWidthPx;
        public readonly TextParagraphStyle Style = style;
    }

    private sealed class RichParagraphCacheKey : IEquatable<RichParagraphCacheKey>
    {
        internal readonly string _text;
        internal readonly float _fontSize;
        internal readonly uint _colorRgba;
        internal readonly int _layoutWidthPx;
        internal readonly int _fontWeight;
        internal readonly TextFontStyle _fontStyle;
        internal readonly float _lineHeight;
        internal readonly uint _maxLines;
        internal readonly string? _ellipsis;
        internal readonly string? _fontFamily;
        internal readonly TextAlignment _alignment;
        internal readonly TextDecorations _decorations;
        internal readonly uint _decorationColorRgba;
        internal readonly float _letterSpacing;
        internal readonly CssWordBreak _wordBreak;
        internal readonly CssOverflowWrap _overflowWrap;
        internal readonly string[]? _fallbackChain;
        internal readonly TextSpanRun[]? _spans;
        internal readonly int _hashCode;

        public RichParagraphCacheKey(string text, float fontSize, uint colorRgba, int layoutWidthPx, TextParagraphStyle style)
        {
            _text = text;
            _fontSize = fontSize;
            _colorRgba = colorRgba;
            _layoutWidthPx = layoutWidthPx;
            _fontWeight = style.FontWeight;
            _fontStyle = style.FontStyle;
            _lineHeight = style.LineHeight;
            _maxLines = style.MaxLines;
            _ellipsis = style.Ellipsis;
            _fontFamily = style.FontFamily;
            _alignment = style.Alignment;
            _decorations = style.Decorations;
            _decorationColorRgba = style.DecorationColorRgba;
            _letterSpacing = style.LetterSpacing;
            _wordBreak = style.WordBreak;
            _overflowWrap = style.OverflowWrap;

            if (style.FontFallbackChain is { Count: > 0 } fc)
            {
                _fallbackChain = new string[fc.Count];
                for (var i = 0; i < fc.Count; i++) _fallbackChain[i] = fc[i];
            }

            if (style.Spans is { Count: > 0 } sp)
            {
                _spans = new TextSpanRun[sp.Count];
                for (var i = 0; i < sp.Count; i++) _spans[i] = sp[i];
            }

            _hashCode = ComputeHashCode(
                _text, _fontSize, _colorRgba, _layoutWidthPx,
                _fontWeight, _fontStyle, _lineHeight, _maxLines,
                _ellipsis, _fontFamily, _alignment, _decorations, _decorationColorRgba,
                _letterSpacing, _wordBreak, _overflowWrap,
                _fallbackChain, _spans);
        }

        internal static int ComputeHashCode(
            string text,
            float fontSize,
            uint colorRgba,
            int layoutWidthPx,
            int fontWeight,
            TextFontStyle fontStyle,
            float lineHeight,
            uint maxLines,
            string? ellipsis,
            string? fontFamily,
            TextAlignment alignment,
            TextDecorations decorations,
            uint decorationColorRgba,
            float letterSpacing,
            CssWordBreak wordBreak,
            CssOverflowWrap overflowWrap,
            IReadOnlyList<string>? fallbackChain,
            IReadOnlyList<TextSpanRun>? spans)
        {
            var hc = new HashCode();
            hc.Add(text, StringComparer.Ordinal);
            hc.Add(fontSize);
            hc.Add(colorRgba);
            hc.Add(layoutWidthPx);
            hc.Add(fontWeight);
            hc.Add(fontStyle);
            hc.Add(lineHeight);
            hc.Add(maxLines);
            hc.Add(ellipsis, StringComparer.Ordinal);
            hc.Add(fontFamily, StringComparer.OrdinalIgnoreCase);
            hc.Add(alignment);
            hc.Add(decorations);
            hc.Add(decorationColorRgba);
            hc.Add(letterSpacing);
            hc.Add(wordBreak);
            hc.Add(overflowWrap);
            if (fallbackChain is { Count: > 0 })
            {
                for (var i = 0; i < fallbackChain.Count; i++) hc.Add(fallbackChain[i], StringComparer.OrdinalIgnoreCase);
            }
            if (spans is { Count: > 0 })
            {
                for (var i = 0; i < spans.Count; i++) hc.Add(spans[i]);
            }
            return hc.ToHashCode();
        }

        internal bool MatchesLookup(in RichParagraphLookupKey lookup)
        {
            var s = lookup.Style;
            if (_layoutWidthPx != lookup.LayoutWidthPx
                || _colorRgba != lookup.ColorRgba
                || _fontWeight != s.FontWeight
                || _fontStyle != s.FontStyle
                || _maxLines != s.MaxLines
                || _alignment != s.Alignment
                || _decorations != s.Decorations
                || _decorationColorRgba != s.DecorationColorRgba
                || _fontSize != lookup.FontSize
                || _lineHeight != s.LineHeight
                || _letterSpacing != s.LetterSpacing
                || _wordBreak != s.WordBreak
                || _overflowWrap != s.OverflowWrap
                || !string.Equals(_text, lookup.Text, StringComparison.Ordinal)
                || !string.Equals(_ellipsis, s.Ellipsis, StringComparison.Ordinal)
                || !string.Equals(_fontFamily, s.FontFamily, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var fc = s.FontFallbackChain;
            var fcCount = fc?.Count ?? 0;
            if ((_fallbackChain?.Length ?? 0) != fcCount) return false;
            if (_fallbackChain is not null && fc is not null)
            {
                for (var i = 0; i < _fallbackChain.Length; i++)
                {
                    if (!string.Equals(_fallbackChain[i], fc[i], StringComparison.OrdinalIgnoreCase)) return false;
                }
            }

            var sp = s.Spans;
            var spCount = sp?.Count ?? 0;
            if ((_spans?.Length ?? 0) != spCount) return false;
            if (_spans is not null && sp is not null)
            {
                for (var i = 0; i < _spans.Length; i++)
                {
                    if (_spans[i] != sp[i]) return false;
                }
            }

            return true;
        }

        public bool Equals(RichParagraphCacheKey? other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;
            if (_hashCode != other._hashCode
                || _layoutWidthPx != other._layoutWidthPx
                || _colorRgba != other._colorRgba
                || _fontWeight != other._fontWeight
                || _fontStyle != other._fontStyle
                || _maxLines != other._maxLines
                || _alignment != other._alignment
                || _decorations != other._decorations
                || _decorationColorRgba != other._decorationColorRgba
                || _fontSize != other._fontSize
                || _lineHeight != other._lineHeight
                || _letterSpacing != other._letterSpacing
                || _wordBreak != other._wordBreak
                || _overflowWrap != other._overflowWrap
                || !string.Equals(_text, other._text, StringComparison.Ordinal)
                || !string.Equals(_ellipsis, other._ellipsis, StringComparison.Ordinal)
                || !string.Equals(_fontFamily, other._fontFamily, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if ((_fallbackChain?.Length ?? 0) != (other._fallbackChain?.Length ?? 0)) return false;
            if (_fallbackChain is not null && other._fallbackChain is not null)
            {
                for (var i = 0; i < _fallbackChain.Length; i++)
                {
                    if (!string.Equals(_fallbackChain[i], other._fallbackChain[i], StringComparison.OrdinalIgnoreCase)) return false;
                }
            }

            if ((_spans?.Length ?? 0) != (other._spans?.Length ?? 0)) return false;
            if (_spans is not null && other._spans is not null)
            {
                for (var i = 0; i < _spans.Length; i++)
                {
                    if (_spans[i] != other._spans[i]) return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is RichParagraphCacheKey other && Equals(other);
        public override int GetHashCode() => _hashCode;
    }

    private sealed class RichParagraphKeyComparer
        : IEqualityComparer<RichParagraphCacheKey>,
          IAlternateEqualityComparer<RichParagraphLookupKey, RichParagraphCacheKey>
    {
        public static RichParagraphKeyComparer Instance { get; } = new();

        public bool Equals(RichParagraphCacheKey? x, RichParagraphCacheKey? y)
            => ReferenceEquals(x, y) || (x is not null && x.Equals(y));

        public int GetHashCode(RichParagraphCacheKey obj) => obj._hashCode;

        public bool Equals(RichParagraphLookupKey alternate, RichParagraphCacheKey other)
            => other.MatchesLookup(in alternate);

        public int GetHashCode(RichParagraphLookupKey alternate)
        {
            var s = alternate.Style;
            return RichParagraphCacheKey.ComputeHashCode(
                alternate.Text, alternate.FontSize, alternate.ColorRgba, alternate.LayoutWidthPx,
                s.FontWeight, s.FontStyle, s.LineHeight, s.MaxLines,
                s.Ellipsis, s.FontFamily, s.Alignment, s.Decorations, s.DecorationColorRgba,
                s.LetterSpacing, s.WordBreak, s.OverflowWrap,
                s.FontFallbackChain, s.Spans);
        }

        public RichParagraphCacheKey Create(RichParagraphLookupKey alternate)
            => new(alternate.Text, alternate.FontSize, alternate.ColorRgba, alternate.LayoutWidthPx, alternate.Style);
    }

    private const float UnconstrainedParagraphWidth = 100_000f;
    private const int MaxPlainParagraphCacheEntries = 512;
    private const int MaxRichParagraphCacheEntries = 512;
    private const int ParagraphSweepThreshold = 64;
    private const int MaxTextMetricsCacheEntries = 2048;
    private const int MaxBlurMaskFilterCacheEntries = 64;
    internal const int MaxBlurImageFilterCacheEntries = 32;
    private const long StaleParagraphFrameAge = 24L;
    private readonly ImpellerFontRegistry _fontRegistry;
    private readonly IImpellerSurfaceTestRuntime? _testRuntime;
    private readonly Lock _lifecycleLock = new();
    private readonly Lock _metricsCacheLock = new();
    private readonly Lock _statsLock = new();
    private readonly Dictionary<ParagraphCacheKey, CachedNativeParagraph> _nativeParagraphCache = [];
    private readonly Dictionary<SingleLineParagraphKey, CachedNativeParagraph> _nativeSingleLineParagraphCache = [];
    private readonly Dictionary<RichParagraphCacheKey, CachedNativeParagraph> _nativeRichParagraphCache = [with(RichParagraphKeyComparer.Instance)];
    private readonly List<ParagraphCacheKey> _stalePlainParagraphKeys = [with(32)];
    private readonly List<SingleLineParagraphKey> _staleSingleLineParagraphKeys = [with(32)];
    private readonly List<RichParagraphCacheKey> _staleRichParagraphKeys = [with(16)];
    private readonly Dictionary<int, ImpellerMaskFilter> _blurMaskFilterCache = [];
    private readonly Dictionary<int, ImpellerImageFilter> _blurImageFilterCache = [];
    private readonly Dictionary<uint, CachedNativeLayer> _nativeLayerCache = [];
    private readonly Dictionary<uint, uint> _headlessLayerVersions = [];
    private readonly Dictionary<MeasureCacheKey, TextMetrics> _textMetricsCache = [];
    private readonly Dictionary<RichParagraphCacheKey, RichTextMetrics> _richTextMetricsCache = [with(RichParagraphKeyComparer.Instance)];
    private readonly Dictionary<string, int> _headlessParagraphCache = [with(StringComparer.Ordinal)];
    private readonly List<ScriptFontRun> _scriptRunScratch = [with(8)];
    private readonly List<string> _measureFallbackScratch = [with(6)];
    private readonly List<string> _typoFallbackScratch = [with(6)];
    private readonly List<string> _typoSpanFallbackScratch = [with(6)];
    private readonly ImpellerTextureCache _textureCache;
    private readonly ImpellerTextMeasurer _textMeasurer;

    // Reusable typography paints (used exclusively under ImpellerFontRegistry.NativeTypographyLock)
    private ImpellerPaint? _typoFgPaint;
    private ImpellerPaint? _typoRunFgPaint;
    private ImpellerPaint? _typoRunBgPaint;

    // Reusable raster-thread native paints (eliminates 40-60 native ImpellerPaint alloc/free calls per frame)
    private ImpellerPaint? _rasterClearPaint;
    private ImpellerPaint? _rasterFillPaint;
    private ImpellerPaint? _rasterStrokePaint;
    private ImpellerPaint? _rasterLayerPaint;
    private ImpellerPaint? _rasterLayerNoPeepholePaint;
    private ImpellerColorFilter? _rasterNoPeepholeColorFilter;
    private ImpellerPaint? _rasterShadowSolidPaint;
    private ImpellerPaint? _rasterShadowBlurPaint;
    private ImpellerPaint? _rasterTextShadowLayerPaint;
    private ImpellerPaint? _rasterGradPaint;
    private ImpellerPaint? _rasterImgPaint;
    private ImpellerPaint? _rasterPathFillPaint;
    private ImpellerPaint? _rasterPathStrokePaint;
    private readonly Dictionary<(uint PathId, VectorFillRule FillRule), ImpellerPath> _nativePathCache = [];
    private readonly Dictionary<(int W, int H, int R, int StrokeQ, byte Style), ImpellerPath> _dashedBorderPathCache = [];
    private long _rasterFrameIndex;
    private ImpellerRasterThread? _rasterThread;
    private int _modeSwitchCount;
    private int _maxObservedQueueDepthHistory;
    private long _backpressureWaitCountHistory;
    private int _nativeParagraphCachesDirty;
    private GpuCacheStats _publishedStats;

    private long _displayListCacheHits;
    private long _displayListCacheMisses;

    // Process-shared Win32 Vulkan loader & ImpellerContext so secondary/modal windows reuse the already-compiled
    // VkDevice and Impeller shader pipeline library instead of paying 250-500ms Vulkan context init per window.
    private sealed class Win32SurfaceBackendEntry(nint presentationHwnd, ImpellerRenderBackend backend)
    {
        public readonly nint PresentationHwnd = presentationHwnd;
        public ImpellerRenderBackend Backend = backend;
    }

    private static readonly Lock s_sharedWin32VulkanLock = new();
    private static Win32VulkanLoader? s_sharedWin32Loader;
    private static ImpellerContext? s_sharedWin32Context;
    private static nint s_sharedWin32VkInstance;
    private static readonly Lock s_win32SurfaceBackendsLock = new();
    private static Win32SurfaceBackendEntry[] s_win32SurfaceBackends = [];
    private static int s_win32SurfaceBackendCount;

    private readonly Lock _captureLock = new();
    private Win32VulkanLoader? _vulkanLoader;
    private bool _borrowsSharedWin32Context;
    private ulong _activeWin32VkSurface;
    private ulong _activeProviderVkSurface;
    private nint _registeredWin32CaptureHwnd;
    private int _captureNextFramePending;
    private bool _hasCapturedFrameResult;
    private FrameCaptureResult _capturedFrameResult;
    private ImpellerDisplayList? _lastPresentedDisplayList;
    private int _lastPresentedViewportWidth;
    private int _lastPresentedViewportHeight;
    private int _lastPresentedSwapWidth;
    private int _lastPresentedSwapHeight;
    private ImageSourceRegistry? _activeImageRegistry;
    private IVulkanSurfaceProvider? _contextVulkanProvider;
    private IVulkanSurfaceProvider? _activeVulkanProvider;
    private IMetalDrawableSource? _metalDrawableSource;
    private IOpenGlesFramebufferProvider? _glesProvider;
    private ImpellerContext? _context;
    private nint _testContextHandle;
    private nint _testSwapchainHandle;
    private nint _vkInstance;
    private nint _hInstance;
    private nint _hwnd;
    private ImpellerVulkanSwapchain? _swapchain;
    private ImpellerTypographyContext? _typography;
    private string _primaryFontFamily = FontRegistryOptions.DefaultSansFamily;
    private int _activeSurfaceKind;
    private int _hasLiveContext;
    private int _hasAttachedSurface;
    private string _activePlatformLabel = "Headless";
    private int _surfaceDetachCount;
    private int _surfaceReattachCount;
    private int _drawableAcquireFailureCount;

    private readonly Lock _surfaceStateLock = new();
    private int _swapchainPhysicalWidth;
    private int _swapchainPhysicalHeight;
    private int _surfacePhysicalWidth;
    private int _surfacePhysicalHeight;
    private int _backingPhysicalWidth;
    private int _backingPhysicalHeight;
    private float _surfaceScaleFactor = 1f;
    private bool _isSurfaceMinimized;
    private bool _swapchainNeedsRecreate;
    private int _surfaceConfigVersion;
    private int _swapchainRecreateCount;
    private int _swapchainRecoveryRetries;
    private bool _preferUncappedPresentMode;
    private int _isLiveResizing;

    private int _submittedFrames;
    private int _completedFrames;
    private int _gpuPresentedFrames;
    private int _lastCommandCount;
    private int _lastSubmitThreadId;
    private int _lastRasterThreadId;
    private long _lastRasterMsBits;
    private int _disposedFlag;

    public ImpellerRenderBackend(
        ImpellerGraphicsApi graphicsApi = ImpellerGraphicsApi.Auto,
        RenderExecutionMode executionMode = RenderExecutionMode.DualThreadPipelined,
        FontRegistryOptions? fontOptions = null,
        long maxTextureCacheBytes = ImpellerTextureCache.DefaultMaxBytes)
        : this(testRuntime: null, graphicsApi, executionMode, fontOptions, maxTextureCacheBytes)
    {
    }

    internal ImpellerRenderBackend(
        IImpellerSurfaceTestRuntime? testRuntime,
        ImpellerGraphicsApi graphicsApi = ImpellerGraphicsApi.Auto,
        RenderExecutionMode executionMode = RenderExecutionMode.DualThreadPipelined,
        FontRegistryOptions? fontOptions = null,
        long maxTextureCacheBytes = ImpellerTextureCache.DefaultMaxBytes)
    {
        _testRuntime = testRuntime;
        ActiveGraphicsApi = graphicsApi == ImpellerGraphicsApi.Auto ? DetectDefaultApi() : graphicsApi;
        ExecutionMode = executionMode;
        _fontRegistry = new ImpellerFontRegistry(fontOptions);
        _primaryFontFamily = _fontRegistry.PrimaryFamily;
        _textureCache = new ImpellerTextureCache(maxTextureCacheBytes);
        _textMeasurer = new ImpellerTextMeasurer(this);

        if (ExecutionMode == RenderExecutionMode.DualThreadPipelined)
        {
            _rasterThread = new ImpellerRasterThread(ExecuteFrameCore);
        }

        PublishCacheStats();
    }

    /// <summary>Text measurer backed by NImpeller <see cref="ImpellerParagraph"/> metrics when GPU typography is active, falling back cleanly to <see cref="EstimatedTextMeasurer"/> in headless mode.</summary>
    public ITextMeasurer TextMeasurer => _textMeasurer;

    /// <summary>Rich text measurer supporting multi-style spans, ellipsis, maxLines, font fallback chains, and alphabetic/ideographic baselines.</summary>
    public IRichTextMeasurer RichTextMeasurer => this;

    /// <summary>Caret and selection geometry measurer backed by native NImpeller <see cref="ImpellerLineMetrics"/> when GPU typography is active.</summary>
    public ITextCaretMeasurer CaretMeasurer => this;

    /// <summary>Active font registration and fallback chain configuration.</summary>
    public FontRegistryOptions FontOptions => _fontRegistry.Options;

    public string BackendName => IsNativeGpuActive
        ? $"NImpeller ({ActiveGraphicsApi} Live GPU, {(ExecutionMode == RenderExecutionMode.DualThreadPipelined ? "DualThread" : "SingleThread")})"
        : $"NImpeller ({ActiveGraphicsApi} Headless, {(ExecutionMode == RenderExecutionMode.DualThreadPipelined ? "DualThread" : "SingleThread")})";

    public RenderExecutionMode ExecutionMode { get; private set; }
    public bool IsDualThreadActive => Volatile.Read(ref _rasterThread) is { IsAlive: true };
    public int RasterThreadId => Volatile.Read(ref _rasterThread)?.ThreadId ?? 0;
    public int LastSubmitThreadId => Volatile.Read(ref _lastSubmitThreadId);
    public int LastRasterThreadId => Volatile.Read(ref _lastRasterThreadId);
    public int CompletedFrames => Volatile.Read(ref _completedFrames);
    public double LastRasterMs => BitConverter.Int64BitsToDouble(Volatile.Read(ref _lastRasterMsBits));
    public int ModeSwitchCount => Volatile.Read(ref _modeSwitchCount);
    public int MaxObservedQueueDepth => Math.Max(_maxObservedQueueDepthHistory, Volatile.Read(ref _rasterThread)?.MaxObservedQueueDepth ?? 0);
    public long BackpressureWaitCount => _backpressureWaitCountHistory + (Volatile.Read(ref _rasterThread)?.BackpressureWaitCount ?? 0);

    /// <summary>Optional diagnostic callback raised on the frame-executing thread (UI thread in SingleThreaded, Raster thread in DualThreadPipelined).</summary>
    public event Action<DisplayList>? RasterFrameExecuting;

    /// <summary>Active graphics API selected or bound by the most recent surface attachment.</summary>
    public ImpellerGraphicsApi ActiveGraphicsApi { get; private set; }

    /// <summary>Active native surface binding category (<see cref="ImpellerSurfaceKind.None"/> in headless mode).</summary>
    public ImpellerSurfaceKind ActiveSurfaceKind => (ImpellerSurfaceKind)Volatile.Read(ref _activeSurfaceKind);

    /// <summary>Platform label of the active GPU surface binding (e.g. <c>"Win32"</c>, <c>"Linux-Wayland"</c>, <c>"Metal"</c>, <c>"OpenGLES"</c>).</summary>
    public string ActivePlatformLabel => Volatile.Read(ref _activePlatformLabel);

    /// <summary>True while an <see cref="ImpellerContext"/> is alive (remains true across <see cref="DetachSurfaceKeepContext"/>).</summary>
    public bool IsContextAlive => Volatile.Read(ref _hasLiveContext) != 0;

    /// <summary>True while a native window/layer/framebuffer surface is attached and eligible for presentation.</summary>
    public bool HasAttachedSurface => Volatile.Read(ref _hasAttachedSurface) != 0;

    public bool IsNativeGpuActive => IsContextAlive && HasAttachedSurface;
    public bool IsDisposed => Volatile.Read(ref _disposedFlag) != 0;
    public bool IsSurfaceMinimized => Volatile.Read(ref _isSurfaceMinimized);
    public int SurfacePhysicalWidth => Volatile.Read(ref _surfacePhysicalWidth);
    public int SurfacePhysicalHeight => Volatile.Read(ref _surfacePhysicalHeight);
    public int BackingPhysicalWidth => Volatile.Read(ref _backingPhysicalWidth);
    public int BackingPhysicalHeight => Volatile.Read(ref _backingPhysicalHeight);
    public float SurfaceScaleFactor => Volatile.Read(ref _surfaceScaleFactor);
    public bool SwapchainNeedsRecreate => Volatile.Read(ref _swapchainNeedsRecreate);
    public int SwapchainRecreateCount => Volatile.Read(ref _swapchainRecreateCount);
    public int SwapchainRecoveryRetries => Volatile.Read(ref _swapchainRecoveryRetries);
    public int SurfaceDetachCount => Volatile.Read(ref _surfaceDetachCount);
    public int SurfaceReattachCount => Volatile.Read(ref _surfaceReattachCount);
    public int DrawableAcquireFailureCount => Volatile.Read(ref _drawableAcquireFailureCount);
    public int SubmittedFrames => Volatile.Read(ref _submittedFrames);
    public int GpuPresentedFrames => Volatile.Read(ref _gpuPresentedFrames);
    public int LastCommandCount => Volatile.Read(ref _lastCommandCount);
    public int RegisteredFontCount => _fontRegistry.RegisteredFontCount;
    public int DeferredFontCount => _fontRegistry.DeferredFontCount;
    public bool IsCjkFontLoaded => _fontRegistry.IsCjkLoaded;
    public bool IsEmojiFontLoaded => _fontRegistry.IsEmojiLoaded;
    public double LazyFontLoadMs => _fontRegistry.LazyFontLoadMs;
    public long LazyFontBytesLoaded => _fontRegistry.LazyFontBytesLoaded;
    public IReadOnlyList<string> RegisteredFontFamilies => _fontRegistry.GetRegisteredFamilies();

    /// <summary>Measured startup phase timings captured during the most recent <see cref="AttachWin32VulkanWindow"/> call.</summary>
    public ImpellerStartupTimings StartupTimings { get; private set; }

    /// <inheritdoc />
    public bool SupportsSurfaceCapture
    {
        get
        {
            if (IsDisposed || !IsNativeGpuActive) return false;
            var kind = ActiveSurfaceKind;
            if (OperatingSystem.IsWindows() && _testRuntime is null && kind == ImpellerSurfaceKind.Win32Vulkan)
            {
                return _vulkanLoader is not null
                    && Volatile.Read(ref _activeWin32VkSurface) is var surface
                    && surface != 0
                    && _vulkanLoader.IsSurfaceCaptureSupported(surface);
            }
            if ((!OperatingSystem.IsWindows() || _testRuntime is not null) && kind == ImpellerSurfaceKind.Vulkan)
            {
                return _activeVulkanProvider is INativeVulkanSwapchainCaptureHost host
                    && Volatile.Read(ref _activeProviderVkSurface) is var providerSurface
                    && providerSurface != 0
                    && host.IsSurfaceCaptureSupported(providerSurface);
            }
            if ((OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) && kind == ImpellerSurfaceKind.Metal)
            {
                return _metalDrawableSource is { SupportsFrameCapture: true };
            }
            return false;
        }
    }

    /// <inheritdoc />
    public void RequestNextFrameCapture()
    {
        if (IsDisposed) return;

        lock (_captureLock)
        {
            _hasCapturedFrameResult = false;
            _capturedFrameResult = default;
        }

        if ((OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            && ActiveSurfaceKind == ImpellerSurfaceKind.Metal
            && _metalDrawableSource is { SupportsFrameCapture: true } metal)
        {
            metal.RequestNextFrameCapture();
            return;
        }

        Volatile.Write(ref _captureNextFramePending, 1);
    }

    /// <inheritdoc />
    public bool TryConsumeCapturedFrame(out FrameCaptureResult result)
    {
        if ((OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            && ActiveSurfaceKind == ImpellerSurfaceKind.Metal
            && _metalDrawableSource is { } metal)
        {
            if (metal.TryConsumeCapturedFrame(out var bgra, out var w, out var h))
            {
                result = FrameCaptureResult.Success(new CapturedFrame(w, h, CapturedPixelFormat.Bgra8888, bgra));
                return result.Succeeded;
            }

            if (!string.IsNullOrWhiteSpace(metal.LastCaptureFailureReason))
            {
                result = FrameCaptureResult.Failure(metal.LastCaptureFailureReason);
                return false;
            }
        }

        lock (_captureLock)
        {
            if (_hasCapturedFrameResult)
            {
                var captured = _capturedFrameResult;
                _hasCapturedFrameResult = false;
                _capturedFrameResult = default;
                result = captured;
                return captured.Succeeded;
            }
        }

        result = FrameCaptureResult.Failure("No GPU surface capture has completed yet.");
        return false;
    }

    /// <inheritdoc />
    public bool TryCapturePresentedFrame(out FrameCaptureResult result)
    {
        ThrowIfOnRasterThread(nameof(TryCapturePresentedFrame));
        if (IsDisposed)
        {
            result = FrameCaptureResult.Failure("Render backend has been disposed.");
            return false;
        }

        lock (_lifecycleLock)
        {
            if (IsDisposed)
            {
                result = FrameCaptureResult.Failure("Render backend has been disposed.");
                return false;
            }

            if (_rasterThread is { } raster)
            {
                FrameCaptureResult captured = default;
                raster.InvokeBarrier(() => captured = CapturePresentedFrameCore());
                result = captured;
                return captured.Succeeded;
            }

            result = CapturePresentedFrameCore();
            return result.Succeeded;
        }
    }

    /// <summary>
    /// Attempts to read back the most recently presented Impeller GPU frame directly from the Vulkan swapchain
    /// currently attached to <paramref name="presentationHwnd"/> (immune to window occlusion or off-screen clipping).
    /// </summary>
    public static bool TryCaptureAttachedWin32Surface(nint presentationHwnd, out FrameCaptureResult result)
    {
        ImpellerRenderBackend? backend = null;
        if (presentationHwnd != 0)
        {
            lock (s_win32SurfaceBackendsLock)
            {
                for (var i = 0; i < s_win32SurfaceBackendCount; i++)
                {
                    if (s_win32SurfaceBackends[i].PresentationHwnd == presentationHwnd)
                    {
                        backend = s_win32SurfaceBackends[i].Backend;
                        break;
                    }
                }
            }
        }

        if (backend is null)
        {
            result = FrameCaptureResult.Failure("No live Impeller Win32 Vulkan backend is attached to this window.");
            return false;
        }

        return backend.TryCapturePresentedFrame(out result);
    }

    private FrameCaptureResult CapturePresentedFrameCore()
    {
        if (!IsNativeGpuActive)
        {
            return FrameCaptureResult.Failure("Direct GPU surface capture requires a live native GPU surface.");
        }

        if (Volatile.Read(ref _isSurfaceMinimized))
        {
            return FrameCaptureResult.Failure("Cannot capture render surface while the window is minimized.");
        }

        var kind = ActiveSurfaceKind;
        if ((OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) && kind == ImpellerSurfaceKind.Metal)
        {
            return CapturePresentedMetalFrameCore();
        }

        if (_testRuntime is not null)
        {
            if (kind == ImpellerSurfaceKind.Vulkan && _activeVulkanProvider is INativeVulkanSwapchainCaptureHost testHost)
            {
                var testSurface = Volatile.Read(ref _activeProviderVkSurface);
                if (testSurface == 0 || !testHost.IsSurfaceCaptureSupported(testSurface))
                {
                    return FrameCaptureResult.Failure("Active Vulkan swapchain does not support VK_IMAGE_USAGE_TRANSFER_SRC_BIT readback.");
                }
                if (_testSwapchainHandle == 0 || _lastPresentedViewportWidth <= 0 || _lastPresentedViewportHeight <= 0)
                {
                    return FrameCaptureResult.Failure("No frame has been presented to this Vulkan surface yet.");
                }
                testHost.ArmSurfaceCapture(testSurface, _lastPresentedViewportWidth, _lastPresentedViewportHeight);
                if (!_testRuntime.TryDrawAndPresentVulkanSwapchain(_testSwapchainHandle, LastCommandCount, _lastPresentedViewportWidth, _lastPresentedViewportHeight))
                {
                    testHost.CancelSurfaceCapture(testSurface);
                    return FrameCaptureResult.Failure("Failed to re-present Vulkan swapchain for GPU readback.");
                }
                _ = testHost.TryConsumeSurfaceCapture(testSurface, out var testCaptured);
                return testCaptured;
            }
            return FrameCaptureResult.Failure("Synchronous presented-frame readback is not supported for this test surface.");
        }

        if (!OperatingSystem.IsWindows() && kind == ImpellerSurfaceKind.Vulkan && _activeVulkanProvider is INativeVulkanSwapchainCaptureHost providerHost)
        {
            var providerSurface = Volatile.Read(ref _activeProviderVkSurface);
            if (providerSurface == 0 || !providerHost.IsSurfaceCaptureSupported(providerSurface))
            {
                return FrameCaptureResult.Failure("Active Vulkan swapchain does not support VK_IMAGE_USAGE_TRANSFER_SRC_BIT readback.");
            }
            if (_swapchain is null || _lastPresentedDisplayList is null)
            {
                return FrameCaptureResult.Failure("No frame has been presented to this Vulkan surface yet.");
            }
            if (!CheckPresentedSurfaceDimensionsMatch(out var dimErr))
            {
                return FrameCaptureResult.Failure(dimErr!);
            }
            providerHost.ArmSurfaceCapture(providerSurface, _lastPresentedViewportWidth, _lastPresentedViewportHeight);
            if (!TryDrawAndPresent(_lastPresentedDisplayList))
            {
                providerHost.CancelSurfaceCapture(providerSurface);
                return FrameCaptureResult.Failure("Failed to re-present the last Impeller display list for GPU readback.");
            }
            _ = providerHost.TryConsumeSurfaceCapture(providerSurface, out var providerCaptured);
            return providerCaptured;
        }

        if (!OperatingSystem.IsWindows() || kind != ImpellerSurfaceKind.Win32Vulkan)
        {
            return FrameCaptureResult.Failure("Synchronous presented-frame readback is not supported for this surface.");
        }

        var surface = Volatile.Read(ref _activeWin32VkSurface);
        if (_vulkanLoader is null || _swapchain is null || surface == 0)
        {
            return FrameCaptureResult.Failure("Vulkan swapchain is not currently active.");
        }

        if (!_vulkanLoader.IsSurfaceCaptureSupported(surface))
        {
            return FrameCaptureResult.Failure("Active Vulkan swapchain does not support VK_IMAGE_USAGE_TRANSFER_SRC_BIT readback.");
        }

        var lastDl = _lastPresentedDisplayList;
        if (lastDl is null)
        {
            return FrameCaptureResult.Failure("No frame has been presented to this Vulkan surface yet.");
        }

        if (!CheckPresentedSurfaceDimensionsMatch(out var win32DimErr))
        {
            return FrameCaptureResult.Failure(win32DimErr!);
        }

        _vulkanLoader.ArmSurfaceCapture(surface, _lastPresentedViewportWidth, _lastPresentedViewportHeight);
        if (!TryDrawAndPresent(lastDl))
        {
            _vulkanLoader.CancelSurfaceCapture(surface);
            return FrameCaptureResult.Failure("Failed to re-present the last Impeller display list for GPU readback.");
        }

        _ = _vulkanLoader.TryConsumeSurfaceCapture(surface, out var captured);
        return captured;
    }

    private FrameCaptureResult CapturePresentedMetalFrameCore()
    {
        using var poolScope = AppleAutoreleasePoolScope.Enter();

        var source = _metalDrawableSource;
        var lastDl = _lastPresentedDisplayList;
        if (_context is null || source is null || !source.SupportsFrameCapture)
        {
            return FrameCaptureResult.Failure("Metal drawable surface capture is not available.");
        }

        if (lastDl is null)
        {
            return FrameCaptureResult.Failure("No frame has been presented to this Metal surface yet.");
        }

        source.RequestNextFrameCapture();
        if (!source.TryAcquireNextDrawable(out var drawable, out _, out _) || drawable == 0)
        {
            return FrameCaptureResult.Failure("Failed to acquire a Metal drawable (window may be minimized or completely occluded).");
        }

        var presented = false;
        try
        {
            using var surface = _context.SurfaceCreateWrappedMetalDrawableNew(drawable);
            presented = surface is not null
                && surface.DrawDisplayList(lastDl) != 0
                && surface.Present() != 0;
        }
        finally
        {
            source.ReleaseDrawable(drawable);
        }

        if (!presented)
        {
            return FrameCaptureResult.Failure("Failed to re-present the last Impeller display list on Metal.");
        }

        if (source.TryConsumeCapturedFrame(out var bgra, out var w, out var h))
        {
            return FrameCaptureResult.Success(new CapturedFrame(w, h, CapturedPixelFormat.Bgra8888, bgra));
        }

        return FrameCaptureResult.Failure(source.LastCaptureFailureReason ?? "Metal framebuffer readback failed.");
    }

    private bool CheckPresentedSurfaceDimensionsMatch(out string? failureReason)
    {
        int curSurfW, curSurfH, curBackingW, curBackingH;
        bool needsRecreate;
        lock (_surfaceStateLock)
        {
            curSurfW = _surfacePhysicalWidth;
            curSurfH = _surfacePhysicalHeight;
            curBackingW = _backingPhysicalWidth;
            curBackingH = _backingPhysicalHeight;
            needsRecreate = _swapchainNeedsRecreate;
        }

        var expectedSwapW = curBackingW > 0 && curBackingH > 0 ? curBackingW : curSurfW;
        var expectedSwapH = curBackingW > 0 && curBackingH > 0 ? curBackingH : curSurfH;
        if (needsRecreate
            || (curSurfW > 0 && curSurfW != _lastPresentedViewportWidth)
            || (curSurfH > 0 && curSurfH != _lastPresentedViewportHeight)
            || (expectedSwapW > 0 && expectedSwapW != _lastPresentedSwapWidth)
            || (expectedSwapH > 0 && expectedSwapH != _lastPresentedSwapHeight))
        {
            failureReason = "Window surface dimensions changed since the last presented frame; render a new frame before capturing.";
            return false;
        }

        failureReason = null;
        return true;
    }

    private void SetLastPresentedDisplayListCore(
        ImpellerDisplayList displayList,
        int viewportWidth,
        int viewportHeight,
        int swapWidth,
        int swapHeight)
    {
        _lastPresentedDisplayList?.Dispose();
        _lastPresentedDisplayList = displayList;
        _lastPresentedViewportWidth = viewportWidth;
        _lastPresentedViewportHeight = viewportHeight;
        _lastPresentedSwapWidth = swapWidth;
        _lastPresentedSwapHeight = swapHeight;
    }

    private void ClearLastPresentedDisplayListCore()
    {
        _lastPresentedDisplayList?.Dispose();
        _lastPresentedDisplayList = null;
        _lastPresentedViewportWidth = 0;
        _lastPresentedViewportHeight = 0;
        _lastPresentedSwapWidth = 0;
        _lastPresentedSwapHeight = 0;
    }

    private void ForgetActiveWin32SurfaceCore()
    {
        var surf = Interlocked.Exchange(ref _activeWin32VkSurface, 0);
        if (surf != 0)
        {
            _vulkanLoader?.ForgetSurface(surf);
        }
    }

    private void ForgetActiveProviderSurfaceCore()
    {
        var surf = Interlocked.Exchange(ref _activeProviderVkSurface, 0);
        if (surf != 0 && (!OperatingSystem.IsWindows() || _testRuntime is not null) && _activeVulkanProvider is INativeVulkanSwapchainCaptureHost host)
        {
            host.ForgetSurface(surf);
        }
    }

    private void RegisterWin32SurfaceBackendCore(nint hwnd)
    {
        if (hwnd == 0) return;
        lock (s_win32SurfaceBackendsLock)
        {
            var updated = false;
            for (var i = 0; i < s_win32SurfaceBackendCount; i++)
            {
                if (s_win32SurfaceBackends[i].PresentationHwnd == hwnd)
                {
                    s_win32SurfaceBackends[i].Backend = this;
                    updated = true;
                    break;
                }
            }
            if (!updated)
            {
                if (s_win32SurfaceBackendCount == s_win32SurfaceBackends.Length)
                {
                    Array.Resize(ref s_win32SurfaceBackends, s_win32SurfaceBackends.Length == 0 ? 4 : s_win32SurfaceBackends.Length * 2);
                }
                s_win32SurfaceBackends[s_win32SurfaceBackendCount++] = new Win32SurfaceBackendEntry(hwnd, this);
            }
        }
        Volatile.Write(ref _registeredWin32CaptureHwnd, hwnd);
        Win32SurfaceCaptureRegistry.Register(hwnd, this);
    }

    private void UnregisterWin32SurfaceBackendCore()
    {
        var registered = Interlocked.Exchange(ref _registeredWin32CaptureHwnd, 0);
        if (registered == 0) return;
        Win32SurfaceCaptureRegistry.Unregister(registered, this);
        lock (s_win32SurfaceBackendsLock)
        {
            for (var i = s_win32SurfaceBackendCount - 1; i >= 0; i--)
            {
                if (s_win32SurfaceBackends[i].PresentationHwnd == registered
                    && ReferenceEquals(s_win32SurfaceBackends[i].Backend, this))
                {
                    s_win32SurfaceBackends[i] = s_win32SurfaceBackends[--s_win32SurfaceBackendCount];
                    s_win32SurfaceBackends[s_win32SurfaceBackendCount] = null!;
                }
            }
        }
    }

    /// <summary>Configured maximum byte budget for the Raster-thread-owned LRU GPU texture cache.</summary>
    public long MaxTextureCacheBytes => GetCacheStats().TextureCacheMaxBytes;

    /// <summary>Updates the GPU texture LRU cache byte budget and immediately evicts excess entries on the owning Raster thread.</summary>
    public void SetMaxTextureCacheBytes(long maxBytes)
    {
        ThrowIfOnRasterThread(nameof(SetMaxTextureCacheBytes));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() =>
                {
                    _textureCache.SetMaxBytes(maxBytes);
                    PublishCacheStats();
                });
            }
            else
            {
                _textureCache.SetMaxBytes(maxBytes);
                PublishCacheStats();
            }
        }
    }

    /// <summary>Explicitly removes and disposes a cached GPU texture by <paramref name="key"/> on the owning Raster thread.</summary>
    public void EvictTexture(ImageKey key)
    {
        ThrowIfOnRasterThread(nameof(EvictTexture));
        if (IsDisposed || key.IsNone) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() =>
                {
                    _textureCache.Remove(key);
                    PublishCacheStats();
                });
            }
            else
            {
                _textureCache.Remove(key);
                PublishCacheStats();
            }
        }
    }

    /// <summary>Disposes all cached GPU textures on the owning Raster thread.</summary>
    public void ClearTextureCache()
    {
        ThrowIfOnRasterThread(nameof(ClearTextureCache));
        if (IsDisposed) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() =>
                {
                    ClearLastPresentedDisplayListCore();
                    _textureCache.Clear();
                    PublishCacheStats();
                });
            }
            else
            {
                ClearLastPresentedDisplayListCore();
                _textureCache.Clear();
                PublishCacheStats();
            }
        }
    }

    /// <summary>
    /// Dynamically switches between <see cref="RenderExecutionMode.SingleThreaded"/> and
    /// <see cref="RenderExecutionMode.DualThreadPipelined"/> with a clean synchronous drain barrier.
    /// </summary>
    public void SetExecutionMode(RenderExecutionMode mode)
    {
        ThrowIfOnRasterThread(nameof(SetExecutionMode));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (ExecutionMode == mode) return;

            if (mode == RenderExecutionMode.SingleThreaded)
            {
                if (_rasterThread is { } existing)
                {
                    existing.Flush();
                    // Unbind any OpenGL ES context from the dedicated Raster thread before handing execution back to the UI thread
                    // so subsequent eglMakeCurrent on the UI thread never fails with EGL_BAD_ACCESS.
                    existing.InvokeBarrier(ReleaseOpenGlesCurrentCore);
                    _maxObservedQueueDepthHistory = Math.Max(_maxObservedQueueDepthHistory, existing.MaxObservedQueueDepth);
                    _backpressureWaitCountHistory += existing.BackpressureWaitCount;
                    existing.Dispose();
                    Volatile.Write(ref _rasterThread, null);
                }
                ExecutionMode = RenderExecutionMode.SingleThreaded;
            }
            else
            {
                // Unbind any OpenGL ES context from the current UI thread before the new Raster thread claims it.
                ReleaseOpenGlesCurrentCore();
                var next = new ImpellerRasterThread(ExecuteFrameCore);
                Volatile.Write(ref _rasterThread, next);
                ExecutionMode = RenderExecutionMode.DualThreadPipelined;
            }

            Interlocked.Increment(ref _modeSwitchCount);
            PublishCacheStats();
        }
    }

    /// <summary>Blocks until all previously submitted frames have completed rasterization and presentation.</summary>
    public void Flush()
    {
        if (IsDisposed) return;
        Volatile.Read(ref _rasterThread)?.Flush();
    }

    /// <summary>
    /// When <see langword="true"/> (default), minimizing the host surface (<c>0x0</c>) automatically clears cached
    /// native paragraphs, RepaintBoundary display lists, vector paths, blur mask filters, and idle frame snapshots
    /// alongside releasing the Vulkan swapchain, minimizing background/tray residency.
    /// </summary>
    public bool TrimCachesOnMinimize { get; set; } = true;

    /// <summary>
    /// Reclaims idle/stale native Impeller caches (paragraphs, blur mask filters, text metrics, and optionally
    /// cached RepaintBoundary display lists, vector paths, GPU textures, and pooled frame snapshots) to minimize memory residency.
    /// </summary>
    public void TrimMemory(bool clearDisplayListCaches = false, bool clearTextures = false)
    {
        ThrowIfOnRasterThread(nameof(TrimMemory));
        if (IsDisposed) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => TrimMemoryCore(clearDisplayListCaches, clearTextures));
                if (clearDisplayListCaches)
                {
                    raster.TrimSnapshotPool();
                }
            }
            else
            {
                TrimMemoryCore(clearDisplayListCaches, clearTextures);
            }
        }
    }

    private void TrimMemoryCore(bool clearDisplayListCaches, bool clearTextures)
    {
        using var _ = AppleAutoreleasePoolScope.Enter();

        if (clearDisplayListCaches)
        {
            ClearLastPresentedDisplayListCore();
            ClearNativeParagraphCachesCore();
            lock (_metricsCacheLock)
            {
                _textMetricsCache.Clear();
                _richTextMetricsCache.Clear();
            }
            foreach (var layer in _nativeLayerCache.Values) layer.DisplayList.Dispose();
            _nativeLayerCache.Clear();
            foreach (var path in _nativePathCache.Values) path.Dispose();
            _nativePathCache.Clear();
            foreach (var path in _dashedBorderPathCache.Values) path.Dispose();
            _dashedBorderPathCache.Clear();
            _headlessParagraphCache.Clear();
            _headlessLayerVersions.Clear();
        }
        else
        {
            SweepStaleSingleLineParagraphs(evictIfStillFull: false, maxFrameAge: 0L);
            SweepStalePlainParagraphs(evictIfStillFull: false, maxFrameAge: 0L);
            SweepStaleRichParagraphs(evictIfStillFull: false, maxFrameAge: 0L);
        }

        if (clearTextures)
        {
            if (_borrowsSharedWin32Context)
            {
                lock (s_sharedWin32VulkanLock)
                {
                    _textureCache.Clear();
                }
            }
            else
            {
                _textureCache.Clear();
            }
        }

        foreach (var mf in _blurMaskFilterCache.Values) mf.Dispose();
        _blurMaskFilterCache.Clear();
        _rasterTextShadowLayerPaint?.Dispose();
        _rasterTextShadowLayerPaint = null;
        foreach (var imgFilter in _blurImageFilterCache.Values) imgFilter.Dispose();
        _blurImageFilterCache.Clear();

        lock (_metricsCacheLock)
        {
            if (clearDisplayListCaches || _textMetricsCache.Count > 512)
            {
                _textMetricsCache.Clear();
            }
        }

        PublishCacheStats();
    }

    private void ThrowIfOnRasterThread(string operationName)
    {
        var raster = Volatile.Read(ref _rasterThread);
        if (raster is not null && Environment.CurrentManagedThreadId == raster.ThreadId)
        {
            throw new InvalidOperationException($"Cannot invoke {operationName} re-entrantly from the dedicated Raster thread.");
        }
    }

    /// <summary>Registers a custom font face (file path or in-memory bytes, eager or lazy) and invalidates cached paragraphs.</summary>
    public bool RegisterFont(FontRegistration registration)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var ok = _fontRegistry.RegisterFont(registration);
        if (ok && !registration.LazyLoad)
        {
            ClearTypographyCaches();
        }
        return ok;
    }

    /// <summary>Triggers on-demand registration of deferred CJK fonts immediately (returns true when CJK fonts are loaded).</summary>
    public bool EnsureCjkFontsLoaded()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var hadCjk = _fontRegistry.IsCjkLoaded;
        var loaded = _fontRegistry.EnsureCjkFontsLoaded();
        if (!hadCjk && loaded)
        {
            ClearTypographyCaches();
        }
        return loaded;
    }

    /// <summary>Triggers on-demand registration of deferred color emoji fonts immediately (returns true when emoji fonts are loaded).</summary>
    public bool EnsureEmojiFontsLoaded()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var hadEmoji = _fontRegistry.IsEmojiLoaded;
        var loaded = _fontRegistry.EnsureEmojiFontsLoaded();
        if (!hadEmoji && loaded)
        {
            ClearTypographyCaches();
        }
        return loaded;
    }

    /// <summary>Returns a snapshot of startup and lazy on-demand font registration metrics (TD-15).</summary>
    public FontRegistryMetrics GetFontRegistryMetrics() => new(
        StartupReadMs: StartupTimings.FontFileReadMs,
        StartupRegisterMs: StartupTimings.FontRegisterMs,
        StartupBytesLoaded: StartupTimings.FontBytesLoaded,
        StartupFontsLoaded: StartupTimings.FontsLoaded,
        LazyLoadMs: _fontRegistry.LazyFontLoadMs,
        LazyBytesLoaded: _fontRegistry.LazyFontBytesLoaded,
        LazyFontsLoaded: _fontRegistry.LazyFontsLoadedCount,
        DeferredFontsPending: _fontRegistry.DeferredFontCount,
        IsCjkLoaded: _fontRegistry.IsCjkLoaded,
        IsEmojiLoaded: _fontRegistry.IsEmojiLoaded);

    /// <summary>
    /// Attaches a real Win32 window (HWND + HINSTANCE) to Flutter Impeller's Vulkan Swapchain.
    /// </summary>
    public void AttachWin32VulkanWindow(nint hInstance, nint hwnd, bool enableValidation = false)
        => AttachWin32VulkanWindow(hInstance, hwnd, initialPhysicalWidth: 0, initialPhysicalHeight: 0, initialScaleFactor: 1f, enableValidation);

    /// <summary>
    /// Attaches a real Win32 window (HWND + HINSTANCE) with initial surface dimensions to Flutter Impeller's Vulkan Swapchain.
    /// Optional <paramref name="backingPhysicalWidth"/> and <paramref name="backingPhysicalHeight"/> specify an oversized
    /// DirectComposition bucket surface so live resizes inside the bucket require zero swapchain rebuilds.
    /// </summary>
    public void AttachWin32VulkanWindow(
        nint hInstance,
        nint hwnd,
        int initialPhysicalWidth,
        int initialPhysicalHeight,
        float initialScaleFactor = 1f,
        bool enableValidation = false,
        int backingPhysicalWidth = 0,
        int backingPhysicalHeight = 0)
    {
        ThrowIfOnRasterThread(nameof(AttachWin32VulkanWindow));
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Win32 Vulkan swapchain attachment is only supported on Windows.");

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => AttachWin32VulkanWindowCore(hInstance, hwnd, initialPhysicalWidth, initialPhysicalHeight, initialScaleFactor, enableValidation, backingPhysicalWidth, backingPhysicalHeight));
            }
            else
            {
                AttachWin32VulkanWindowCore(hInstance, hwnd, initialPhysicalWidth, initialPhysicalHeight, initialScaleFactor, enableValidation, backingPhysicalWidth, backingPhysicalHeight);
            }
        }
    }

    private void AttachWin32VulkanWindowCore(
        nint hInstance,
        nint hwnd,
        int initialPhysicalWidth,
        int initialPhysicalHeight,
        float initialScaleFactor,
        bool enableValidation,
        int backingPhysicalWidth,
        int backingPhysicalHeight)
    {
        ReleaseGpuResourcesCore();

        try
        {
            var clampedW = Math.Max(0, initialPhysicalWidth);
            var clampedH = Math.Max(0, initialPhysicalHeight);
            var hasExplicitBacking = backingPhysicalWidth > 0 && backingPhysicalHeight > 0;
            var swapW = hasExplicitBacking ? backingPhysicalWidth : clampedW;
            var swapH = hasExplicitBacking ? backingPhysicalHeight : clampedH;

            _hInstance = hInstance;
            Volatile.Write(ref _hwnd, hwnd);
            Volatile.Write(ref _surfacePhysicalWidth, clampedW);
            Volatile.Write(ref _surfacePhysicalHeight, clampedH);
            Volatile.Write(ref _backingPhysicalWidth, hasExplicitBacking ? backingPhysicalWidth : 0);
            Volatile.Write(ref _backingPhysicalHeight, hasExplicitBacking ? backingPhysicalHeight : 0);
            Volatile.Write(ref _surfaceScaleFactor, MathF.Max(0.5f, initialScaleFactor));
            Volatile.Write(ref _isSurfaceMinimized, false);
            Volatile.Write(ref _swapchainNeedsRecreate, false);

            double loaderMs;
            double contextMs;
            if (!enableValidation)
            {
                Win32VulkanLoader sharedLoader;
                ImpellerContext sharedCtx;
                nint sharedVkInstance;
                lock (s_sharedWin32VulkanLock)
                {
                    if (s_sharedWin32Context is not null && s_sharedWin32Loader is not null && s_sharedWin32VkInstance != 0)
                    {
                        sharedLoader = s_sharedWin32Loader;
                        sharedLoader.PreferUncappedPresentMode = _preferUncappedPresentMode;
                        sharedCtx = s_sharedWin32Context;
                        sharedVkInstance = s_sharedWin32VkInstance;
                        loaderMs = 0.0;
                        contextMs = 0.0;
                    }
                    else
                    {
                        var t0 = Stopwatch.GetTimestamp();
                        sharedLoader = new Win32VulkanLoader { PreferUncappedPresentMode = _preferUncappedPresentMode };
                        var tLoader = Stopwatch.GetTimestamp();

                        Func<nint, nint, nint> procResolver = sharedLoader.GetInstanceProcAddr;
                        sharedCtx = ImpellerContext.CreateVulkanNew(procResolver, false)
                            ?? throw new InvalidOperationException("ImpellerContext.CreateVulkanNew returned null. Verify Vulkan GPU support.");

                        var vkInfo = sharedCtx.GetVulkanInfo()
                            ?? throw new InvalidOperationException("ImpellerContext.GetVulkanInfo() failed after Vulkan context creation.");
                        var tContext = Stopwatch.GetTimestamp();

                        sharedLoader.RegisterDeviceInfo(
                            vkInfo.Vk_instance,
                            vkInfo.Vk_physical_device,
                            vkInfo.Vk_logical_device,
                            vkInfo.Graphics_queue_family_index);
                        sharedVkInstance = vkInfo.Vk_instance;
                        s_sharedWin32Loader = sharedLoader;
                        s_sharedWin32Context = sharedCtx;
                        s_sharedWin32VkInstance = sharedVkInstance;
                        loaderMs = ElapsedMs(t0, tLoader);
                        contextMs = ElapsedMs(tLoader, tContext);
                    }
                }
                _borrowsSharedWin32Context = true;
                _vulkanLoader = sharedLoader;
                Volatile.Write(ref _context, sharedCtx);
                _vkInstance = sharedVkInstance;
            }
            else
            {
                var t0 = Stopwatch.GetTimestamp();
                _vulkanLoader = new Win32VulkanLoader { PreferUncappedPresentMode = _preferUncappedPresentMode };
                var tLoader = Stopwatch.GetTimestamp();

                Func<nint, nint, nint> procResolver = _vulkanLoader.GetInstanceProcAddr;
                var ctx = ImpellerContext.CreateVulkanNew(procResolver, enableValidation);
                if (ctx is null)
                    throw new InvalidOperationException("ImpellerContext.CreateVulkanNew returned null. Verify Vulkan GPU support.");
                Volatile.Write(ref _context, ctx);

                var vkInfo = ctx.GetVulkanInfo()
                    ?? throw new InvalidOperationException("ImpellerContext.GetVulkanInfo() failed after Vulkan context creation.");
                var tContext = Stopwatch.GetTimestamp();

                _vulkanLoader.RegisterDeviceInfo(
                    vkInfo.Vk_instance,
                    vkInfo.Vk_physical_device,
                    vkInfo.Vk_logical_device,
                    vkInfo.Graphics_queue_family_index);
                _vkInstance = vkInfo.Vk_instance;
                loaderMs = ElapsedMs(t0, tLoader);
                contextMs = ElapsedMs(tLoader, tContext);
            }

            var tSwapStart = Stopwatch.GetTimestamp();
            ActiveGraphicsApi = ImpellerGraphicsApi.Vulkan;
            Volatile.Write(ref _activeSurfaceKind, (int)ImpellerSurfaceKind.Win32Vulkan);
            Volatile.Write(ref _activePlatformLabel, "Win32");
            Volatile.Write(ref _hasLiveContext, 1);

            _swapchain = CreateWin32Swapchain(swapW, swapH);
            var tSwapchain = Stopwatch.GetTimestamp();

            RegisterWin32SurfaceBackendCore(hwnd);

            (var typo, _primaryFontFamily, var fontReadMs, var fontRegMs, var fontBytes, var fontsLoaded) = _fontRegistry.AttachNative();
            Volatile.Write(ref _typography, typo);
            Volatile.Write(ref _hasAttachedSurface, 1);

            StartupTimings = new ImpellerStartupTimings(
                VulkanLoaderMs: loaderMs,
                VulkanContextMs: contextMs,
                SwapchainCreateMs: ElapsedMs(tSwapStart, tSwapchain),
                FontFileReadMs: fontReadMs,
                FontRegisterMs: fontRegMs,
                FontBytesLoaded: fontBytes,
                FontsLoaded: fontsLoaded);
            PublishCacheStats();
        }
        catch
        {
            ReleaseGpuResourcesCore();
            throw;
        }
    }

    /// <summary>
    /// Attaches a backend-agnostic <see cref="INativeVulkanSurfaceProvider"/> (Win32, Linux Wayland/X11, or Android <c>ANativeWindow</c>)
    /// to Flutter Impeller's Vulkan Swapchain.
    /// </summary>
    internal void AttachVulkanSurface(
        INativeVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f,
        bool enableValidation = false)
    {
        ArgumentNullException.ThrowIfNull(provider);
        AttachVulkanSurface(WrapVulkanProvider(provider), physicalWidth, physicalHeight, scaleFactor, enableValidation);
    }

    /// <summary>
    /// Attaches a platform-agnostic Vulkan surface provider (Win32, Linux Wayland/X11, or Android <c>ANativeWindow</c>)
    /// to Flutter Impeller's Vulkan Swapchain.
    /// </summary>
    public void AttachVulkanSurface(
        IVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f,
        bool enableValidation = false)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ThrowIfOnRasterThread(nameof(AttachVulkanSurface));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => AttachVulkanSurfaceCore(provider, physicalWidth, physicalHeight, scaleFactor, enableValidation));
            }
            else
            {
                AttachVulkanSurfaceCore(provider, physicalWidth, physicalHeight, scaleFactor, enableValidation);
            }
        }
    }

    private void AttachVulkanSurfaceCore(
        IVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        bool enableValidation)
    {
        ReleaseGpuResourcesCore();

        try
        {
            var clampedW = Math.Max(0, physicalWidth);
            var clampedH = Math.Max(0, physicalHeight);
            var clampedScale = MathF.Max(0.5f, scaleFactor);
            var minimized = clampedW <= 0 || clampedH <= 0;

            Volatile.Write(ref _surfacePhysicalWidth, clampedW);
            Volatile.Write(ref _surfacePhysicalHeight, clampedH);
            Volatile.Write(ref _surfaceScaleFactor, clampedScale);
            Volatile.Write(ref _isSurfaceMinimized, minimized);
            Volatile.Write(ref _swapchainNeedsRecreate, minimized);

            var t0 = Stopwatch.GetTimestamp();
            Func<nint, nint, nint> procResolver = provider.GetInstanceProcAddr;

            if (_testRuntime is not null)
            {
                if (!_testRuntime.TryCreateVulkanContext(procResolver, enableValidation, out var ctxHandle, out var vkInst)
                    || ctxHandle == 0
                    || vkInst == 0)
                {
                    throw new InvalidOperationException($"ImpellerContext.CreateVulkanNew returned null for {provider.PlatformLabel}.");
                }
                _testContextHandle = ctxHandle;
                _vkInstance = vkInst;
            }
            else
            {
                var ctx = ImpellerContext.CreateVulkanNew(procResolver, enableValidation)
                    ?? throw new InvalidOperationException($"ImpellerContext.CreateVulkanNew returned null for {provider.PlatformLabel}. Verify Vulkan GPU support.");
                Volatile.Write(ref _context, ctx);
                var vkInfo = ctx.GetVulkanInfo()
                    ?? throw new InvalidOperationException($"ImpellerContext.GetVulkanInfo() failed for {provider.PlatformLabel}.");
                _vkInstance = vkInfo.Vk_instance;
                if (!OperatingSystem.IsWindows() && provider is INativeVulkanSwapchainCaptureHost captureHost)
                {
                    captureHost.RegisterDeviceInfo(
                        vkInfo.Vk_instance,
                        vkInfo.Vk_physical_device,
                        vkInfo.Vk_logical_device,
                        vkInfo.Graphics_queue_family_index);
                }
            }
            var tContext = Stopwatch.GetTimestamp();

            _contextVulkanProvider = provider;
            _activeVulkanProvider = provider;
            ActiveGraphicsApi = ImpellerGraphicsApi.Vulkan;
            Volatile.Write(ref _activeSurfaceKind, (int)ImpellerSurfaceKind.Vulkan);
            Volatile.Write(ref _activePlatformLabel, string.IsNullOrWhiteSpace(provider.PlatformLabel) ? "Vulkan" : provider.PlatformLabel);
            Volatile.Write(ref _hasLiveContext, 1);

            if (!minimized)
            {
                CreateProviderSwapchain(provider, clampedW, clampedH);
            }
            var tSwapchain = Stopwatch.GetTimestamp();

            double fontReadMs = 0.0;
            double fontRegMs = 0.0;
            long fontBytes = 0;
            int fontsLoaded = _fontRegistry.RegisteredFontCount;
            if (_testRuntime is null)
            {
                (var typo, _primaryFontFamily, fontReadMs, fontRegMs, fontBytes, fontsLoaded) = _fontRegistry.AttachNative();
                Volatile.Write(ref _typography, typo);
            }

            Volatile.Write(ref _hasAttachedSurface, 1);
            StartupTimings = new ImpellerStartupTimings(
                VulkanLoaderMs: 0.0,
                VulkanContextMs: ElapsedMs(t0, tContext),
                SwapchainCreateMs: ElapsedMs(tContext, tSwapchain),
                FontFileReadMs: fontReadMs,
                FontRegisterMs: fontRegMs,
                FontBytesLoaded: fontBytes,
                FontsLoaded: fontsLoaded);
            PublishCacheStats();
        }
        catch
        {
            ReleaseGpuResourcesCore();
            throw;
        }
    }

    /// <summary>
    /// Detaches the active native surface/swapchain while preserving the live <see cref="ImpellerContext"/>,
    /// GPU texture cache, cached RepaintBoundary display lists, and registered fonts.
    /// Designed for mobile surface loss (<c>SurfaceDestroyed</c> -&gt; <c>SurfaceRecreated</c>) and seamless reattachment.
    /// </summary>
    public void DetachSurfaceKeepContext()
    {
        ThrowIfOnRasterThread(nameof(DetachSurfaceKeepContext));
        if (IsDisposed) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(DetachSurfaceKeepContextCore);
            }
            else
            {
                DetachSurfaceKeepContextCore();
            }
        }
    }

    private void DetachSurfaceKeepContextCore()
    {
        using var _ = AppleAutoreleasePoolScope.Enter();

        if (IsDisposed || !IsContextAlive || !HasAttachedSurface)
        {
            return;
        }

        if (_testRuntime is not null)
        {
            ForgetActiveProviderSurfaceCore();
            if (_testSwapchainHandle != 0)
            {
                _testRuntime.DisposeVulkanSwapchain(_testSwapchainHandle);
                _testSwapchainHandle = 0;
            }
        }
        else
        {
            ClearLastPresentedDisplayListCore();
            ForgetActiveWin32SurfaceCore();
            ForgetActiveProviderSurfaceCore();
            UnregisterWin32SurfaceBackendCore();
            // ImpellerVulkanSwapchain owns VkSurfaceKHR and releases it internally on Dispose().
            if (_borrowsSharedWin32Context)
            {
                lock (s_sharedWin32VulkanLock)
                {
                    _swapchain?.Dispose();
                    _swapchain = null;
                }
            }
            else
            {
                _swapchain?.Dispose();
                _swapchain = null;
            }
        }

        _swapchainPhysicalWidth = 0;
        _swapchainPhysicalHeight = 0;
        Volatile.Write(ref _swapchainNeedsRecreate, false);
        ReleaseOpenGlesCurrentCore();
        _activeVulkanProvider = null;
        _metalDrawableSource = null;
        _glesProvider = null;
        Volatile.Write(ref _hwnd, 0);
        Volatile.Write(ref _hasAttachedSurface, 0);
        Interlocked.Increment(ref _surfaceDetachCount);
        PublishCacheStats();
    }

    /// <summary>
    /// Reattaches a backend-agnostic <see cref="INativeVulkanSurfaceProvider"/> to an already-live Vulkan <see cref="ImpellerContext"/>
    /// (typically after <see cref="DetachSurfaceKeepContext"/>) without tearing down GPU textures, display lists, or fonts.
    /// </summary>
    internal void ReattachVulkanSurface(
        INativeVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ReattachVulkanSurface(WrapVulkanProvider(provider), physicalWidth, physicalHeight, scaleFactor);
    }

    /// <summary>
    /// Reattaches a new Vulkan surface provider to an already-live Vulkan <see cref="ImpellerContext"/>
    /// (typically after <see cref="DetachSurfaceKeepContext"/>) without tearing down GPU textures, display lists, or fonts.
    /// </summary>
    public void ReattachVulkanSurface(
        IVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ThrowIfOnRasterThread(nameof(ReattachVulkanSurface));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => ReattachVulkanSurfaceCore(provider, physicalWidth, physicalHeight, scaleFactor));
            }
            else
            {
                ReattachVulkanSurfaceCore(provider, physicalWidth, physicalHeight, scaleFactor);
            }
        }
    }

    private void ReattachVulkanSurfaceCore(
        IVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor)
    {
        var currentKind = ActiveSurfaceKind;
        if (!IsContextAlive
            || _vkInstance == 0
            || (currentKind != ImpellerSurfaceKind.Vulkan && currentKind != ImpellerSurfaceKind.Win32Vulkan))
        {
            throw new InvalidOperationException("No live Vulkan ImpellerContext is available to reattach. Call AttachVulkanSurface first.");
        }

        if (_testRuntime is not null)
        {
            if (_testSwapchainHandle != 0)
            {
                _testRuntime.DisposeVulkanSwapchain(_testSwapchainHandle);
                _testSwapchainHandle = 0;
            }
        }
        else
        {
            _swapchain?.Dispose();
            _swapchain = null;
        }

        _swapchainPhysicalWidth = 0;
        _swapchainPhysicalHeight = 0;

        var clampedW = Math.Max(0, physicalWidth);
        var clampedH = Math.Max(0, physicalHeight);
        var clampedScale = MathF.Max(0.5f, scaleFactor);
        var minimized = clampedW <= 0 || clampedH <= 0;

        Volatile.Write(ref _surfacePhysicalWidth, clampedW);
        Volatile.Write(ref _surfacePhysicalHeight, clampedH);
        Volatile.Write(ref _surfaceScaleFactor, clampedScale);
        Volatile.Write(ref _isSurfaceMinimized, minimized);
        Volatile.Write(ref _swapchainNeedsRecreate, minimized);

        _activeVulkanProvider = provider;
        Volatile.Write(ref _activeSurfaceKind, (int)ImpellerSurfaceKind.Vulkan);
        Volatile.Write(ref _activePlatformLabel, string.IsNullOrWhiteSpace(provider.PlatformLabel) ? "Vulkan" : provider.PlatformLabel);

        if (!minimized)
        {
            CreateProviderSwapchain(provider, clampedW, clampedH);
        }

        Volatile.Write(ref _hasAttachedSurface, 1);
        Interlocked.Increment(ref _surfaceReattachCount);
        PublishCacheStats();
    }

    /// <summary>
    /// Attaches a backend-agnostic Metal <c>CAMetalLayer</c> drawable source (macOS / iOS) to Flutter Impeller via
    /// <see cref="ImpellerContext.CreateMetalNew"/> and per-frame <see cref="ImpellerContext.SurfaceCreateWrappedMetalDrawableNew"/>.
    /// </summary>
    internal void AttachMetalDrawableSource(
        INativeMetalDrawableSource source,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(source);
        AttachMetalDrawableSource(WrapMetalDrawableSource(source), physicalWidth, physicalHeight, scaleFactor);
    }

    /// <summary>
    /// Attaches a Metal <c>CAMetalLayer</c> drawable source (macOS / iOS) to Flutter Impeller via
    /// <see cref="ImpellerContext.CreateMetalNew"/> and per-frame <see cref="ImpellerContext.SurfaceCreateWrappedMetalDrawableNew"/>.
    /// </summary>
    public void AttachMetalDrawableSource(
        IMetalDrawableSource source,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(source);
        ThrowIfOnRasterThread(nameof(AttachMetalDrawableSource));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => AttachMetalDrawableSourceCore(source, physicalWidth, physicalHeight, scaleFactor));
            }
            else
            {
                AttachMetalDrawableSourceCore(source, physicalWidth, physicalHeight, scaleFactor);
            }
        }
    }

    private void AttachMetalDrawableSourceCore(
        IMetalDrawableSource source,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor)
    {
        using var _ = AppleAutoreleasePoolScope.Enter();

        ReleaseGpuResourcesCore();

        try
        {
            var clampedW = Math.Max(0, physicalWidth);
            var clampedH = Math.Max(0, physicalHeight);
            var clampedScale = MathF.Max(0.5f, scaleFactor);
            var minimized = clampedW <= 0 || clampedH <= 0;

            var t0 = Stopwatch.GetTimestamp();
            if (_testRuntime is not null)
            {
                if (!_testRuntime.TryCreateMetalContext(out var ctxHandle) || ctxHandle == 0)
                {
                    throw new InvalidOperationException("ImpellerContext.CreateMetalNew returned null.");
                }
                _testContextHandle = ctxHandle;
            }
            else
            {
                var ctx = ImpellerContext.CreateMetalNew()
                    ?? throw new InvalidOperationException("ImpellerContext.CreateMetalNew returned null. Verify Metal GPU support.");
                Volatile.Write(ref _context, ctx);
            }
            var tContext = Stopwatch.GetTimestamp();

            Volatile.Write(ref _surfacePhysicalWidth, clampedW);
            Volatile.Write(ref _surfacePhysicalHeight, clampedH);
            Volatile.Write(ref _surfaceScaleFactor, clampedScale);
            Volatile.Write(ref _isSurfaceMinimized, minimized);
            Volatile.Write(ref _swapchainNeedsRecreate, false);

            _metalDrawableSource = source;
            ActiveGraphicsApi = ImpellerGraphicsApi.Metal;
            Volatile.Write(ref _activeSurfaceKind, (int)ImpellerSurfaceKind.Metal);
            Volatile.Write(ref _activePlatformLabel, "Metal");
            Volatile.Write(ref _hasLiveContext, 1);
            source.OnDrawableResize(clampedW, clampedH, clampedScale);

            double fontReadMs = 0.0;
            double fontRegMs = 0.0;
            long fontBytes = 0;
            int fontsLoaded = _fontRegistry.RegisteredFontCount;
            if (_testRuntime is null)
            {
                (var typo, _primaryFontFamily, fontReadMs, fontRegMs, fontBytes, fontsLoaded) = _fontRegistry.AttachNative();
                Volatile.Write(ref _typography, typo);
            }

            Volatile.Write(ref _hasAttachedSurface, 1);
            StartupTimings = new ImpellerStartupTimings(
                VulkanLoaderMs: 0.0,
                VulkanContextMs: ElapsedMs(t0, tContext),
                SwapchainCreateMs: 0.0,
                FontFileReadMs: fontReadMs,
                FontRegisterMs: fontRegMs,
                FontBytesLoaded: fontBytes,
                FontsLoaded: fontsLoaded);
            PublishCacheStats();
        }
        catch
        {
            ReleaseGpuResourcesCore();
            throw;
        }
    }

    /// <summary>Reattaches a backend-agnostic Metal drawable source to a live Metal <see cref="ImpellerContext"/> after <see cref="DetachSurfaceKeepContext"/>.</summary>
    internal void ReattachMetalDrawableSource(
        INativeMetalDrawableSource source,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(source);
        ReattachMetalDrawableSource(WrapMetalDrawableSource(source), physicalWidth, physicalHeight, scaleFactor);
    }

    /// <summary>Reattaches a Metal drawable source to a live Metal <see cref="ImpellerContext"/> after <see cref="DetachSurfaceKeepContext"/>.</summary>
    public void ReattachMetalDrawableSource(
        IMetalDrawableSource source,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(source);
        ThrowIfOnRasterThread(nameof(ReattachMetalDrawableSource));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => ReattachMetalDrawableSourceCore(source, physicalWidth, physicalHeight, scaleFactor));
            }
            else
            {
                ReattachMetalDrawableSourceCore(source, physicalWidth, physicalHeight, scaleFactor);
            }
        }
    }

    private void ReattachMetalDrawableSourceCore(
        IMetalDrawableSource source,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor)
    {
        using var _ = AppleAutoreleasePoolScope.Enter();

        if (!IsContextAlive || ActiveSurfaceKind != ImpellerSurfaceKind.Metal)
        {
            throw new InvalidOperationException("No live Metal ImpellerContext is available to reattach. Call AttachMetalDrawableSource first.");
        }

        var clampedW = Math.Max(0, physicalWidth);
        var clampedH = Math.Max(0, physicalHeight);
        var clampedScale = MathF.Max(0.5f, scaleFactor);

        Volatile.Write(ref _surfacePhysicalWidth, clampedW);
        Volatile.Write(ref _surfacePhysicalHeight, clampedH);
        Volatile.Write(ref _surfaceScaleFactor, clampedScale);
        Volatile.Write(ref _isSurfaceMinimized, clampedW <= 0 || clampedH <= 0);
        Volatile.Write(ref _swapchainNeedsRecreate, false);

        _metalDrawableSource = source;
        source.OnDrawableResize(clampedW, clampedH, clampedScale);
        Volatile.Write(ref _hasAttachedSurface, 1);
        Interlocked.Increment(ref _surfaceReattachCount);
        PublishCacheStats();
    }

    /// <summary>
    /// Attaches a backend-agnostic OpenGL ES framebuffer provider (Android / Linux GLES fallback) to Flutter Impeller via
    /// <see cref="ImpellerContext.CreateOpenGLESNew(Func{string, nint})"/> and per-frame
    /// <see cref="ImpellerContext.SurfaceCreateWrappedFBONew"/>.
    /// </summary>
    internal void AttachOpenGlesFramebuffer(
        INativeOpenGlesFramebufferProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(provider);
        AttachOpenGlesFramebuffer(WrapOpenGlesProvider(provider), physicalWidth, physicalHeight, scaleFactor);
    }

    /// <summary>
    /// Attaches an OpenGL ES framebuffer provider (Android / Linux GLES fallback) to Flutter Impeller via
    /// <see cref="ImpellerContext.CreateOpenGLESNew(Func{string, nint})"/> and per-frame
    /// <see cref="ImpellerContext.SurfaceCreateWrappedFBONew"/>.
    /// </summary>
    public void AttachOpenGlesFramebuffer(
        IOpenGlesFramebufferProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ThrowIfOnRasterThread(nameof(AttachOpenGlesFramebuffer));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => AttachOpenGlesFramebufferCore(provider, physicalWidth, physicalHeight, scaleFactor));
            }
            else
            {
                AttachOpenGlesFramebufferCore(provider, physicalWidth, physicalHeight, scaleFactor);
            }
        }
    }

    private void AttachOpenGlesFramebufferCore(
        IOpenGlesFramebufferProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor)
    {
        ReleaseGpuResourcesCore();

        try
        {
            if (!provider.MakeCurrent())
            {
                throw new InvalidOperationException("IOpenGlesFramebufferProvider.MakeCurrent() returned false before OpenGL ES context creation.");
            }

            var clampedW = Math.Max(0, physicalWidth);
            var clampedH = Math.Max(0, physicalHeight);
            var clampedScale = MathF.Max(0.5f, scaleFactor);
            var minimized = clampedW <= 0 || clampedH <= 0;

            var t0 = Stopwatch.GetTimestamp();
            Func<string, nint> glProcResolver = provider.GetProcAddress;
            if (_testRuntime is not null)
            {
                if (!_testRuntime.TryCreateOpenGlesContext(glProcResolver, out var ctxHandle) || ctxHandle == 0)
                {
                    throw new InvalidOperationException("ImpellerContext.CreateOpenGLESNew returned null.");
                }
                _testContextHandle = ctxHandle;
            }
            else
            {
                var ctx = ImpellerContext.CreateOpenGLESNew(glProcResolver)
                    ?? throw new InvalidOperationException("ImpellerContext.CreateOpenGLESNew returned null. Verify an OpenGL ES context is current.");
                Volatile.Write(ref _context, ctx);
            }
            var tContext = Stopwatch.GetTimestamp();

            Volatile.Write(ref _surfacePhysicalWidth, clampedW);
            Volatile.Write(ref _surfacePhysicalHeight, clampedH);
            Volatile.Write(ref _surfaceScaleFactor, clampedScale);
            Volatile.Write(ref _isSurfaceMinimized, minimized);
            Volatile.Write(ref _swapchainNeedsRecreate, false);

            _glesProvider = provider;
            ActiveGraphicsApi = ImpellerGraphicsApi.OpenGLES;
            Volatile.Write(ref _activeSurfaceKind, (int)ImpellerSurfaceKind.OpenGLES);
            Volatile.Write(ref _activePlatformLabel, "OpenGLES");
            Volatile.Write(ref _hasLiveContext, 1);

            double fontReadMs = 0.0;
            double fontRegMs = 0.0;
            long fontBytes = 0;
            int fontsLoaded = _fontRegistry.RegisteredFontCount;
            if (_testRuntime is null)
            {
                (var typo, _primaryFontFamily, fontReadMs, fontRegMs, fontBytes, fontsLoaded) = _fontRegistry.AttachNative();
                Volatile.Write(ref _typography, typo);
            }

            Volatile.Write(ref _hasAttachedSurface, 1);
            StartupTimings = new ImpellerStartupTimings(
                VulkanLoaderMs: 0.0,
                VulkanContextMs: ElapsedMs(t0, tContext),
                SwapchainCreateMs: 0.0,
                FontFileReadMs: fontReadMs,
                FontRegisterMs: fontRegMs,
                FontBytesLoaded: fontBytes,
                FontsLoaded: fontsLoaded);
            PublishCacheStats();
        }
        catch
        {
            ReleaseGpuResourcesCore();
            throw;
        }
    }

    /// <summary>Reattaches a backend-agnostic OpenGL ES framebuffer provider to a live OpenGL ES <see cref="ImpellerContext"/> after <see cref="DetachSurfaceKeepContext"/>.</summary>
    internal void ReattachOpenGlesFramebuffer(
        INativeOpenGlesFramebufferProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ReattachOpenGlesFramebuffer(WrapOpenGlesProvider(provider), physicalWidth, physicalHeight, scaleFactor);
    }

    /// <summary>Reattaches an OpenGL ES framebuffer provider to a live OpenGL ES <see cref="ImpellerContext"/> after <see cref="DetachSurfaceKeepContext"/>.</summary>
    public void ReattachOpenGlesFramebuffer(
        IOpenGlesFramebufferProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ThrowIfOnRasterThread(nameof(ReattachOpenGlesFramebuffer));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => ReattachOpenGlesFramebufferCore(provider, physicalWidth, physicalHeight, scaleFactor));
            }
            else
            {
                ReattachOpenGlesFramebufferCore(provider, physicalWidth, physicalHeight, scaleFactor);
            }
        }
    }

    private void ReattachOpenGlesFramebufferCore(
        IOpenGlesFramebufferProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor)
    {
        if (!IsContextAlive || ActiveSurfaceKind != ImpellerSurfaceKind.OpenGLES)
        {
            throw new InvalidOperationException("No live OpenGL ES ImpellerContext is available to reattach. Call AttachOpenGlesFramebuffer first.");
        }

        if (!provider.MakeCurrent())
        {
            throw new InvalidOperationException("IOpenGlesFramebufferProvider.MakeCurrent() returned false during OpenGL ES reattach.");
        }

        var clampedW = Math.Max(0, physicalWidth);
        var clampedH = Math.Max(0, physicalHeight);
        var clampedScale = MathF.Max(0.5f, scaleFactor);

        Volatile.Write(ref _surfacePhysicalWidth, clampedW);
        Volatile.Write(ref _surfacePhysicalHeight, clampedH);
        Volatile.Write(ref _surfaceScaleFactor, clampedScale);
        Volatile.Write(ref _isSurfaceMinimized, clampedW <= 0 || clampedH <= 0);
        Volatile.Write(ref _swapchainNeedsRecreate, false);

        _glesProvider = provider;
        Volatile.Write(ref _hasAttachedSurface, 1);
        Interlocked.Increment(ref _surfaceReattachCount);
        PublishCacheStats();
    }

    /// <summary>
    /// Notifies the backend of a window resize, minimize (0x0), restore, or DPI scale change.
    /// In <see cref="RenderExecutionMode.DualThreadPipelined"/> mode, runs through a clean synchronous Raster barrier
    /// so swapchain disposal/recreation never races with in-flight Vulkan acquire/draw/present calls.
    /// </summary>
    /// <summary>Human-readable active Vulkan swapchain present mode (<c>MAILBOX</c>, <c>IMMEDIATE</c>, or <c>FIFO</c>).</summary>
    public string ActiveVulkanPresentMode => _vulkanLoader?.LastPresentModeName ?? "FIFO";

    /// <summary>
    /// True while the host window is actively inside a Win32 live border-drag resize loop (<c>WM_ENTERSIZEMOVE</c>..
    /// <c>WM_EXITSIZEMOVE</c>). Enables non-blocking DualThread swapchain coalescing so intermediate pixel sizes
    /// never stall the UI thread; setting back to false restores synchronous settle on the final frame.
    /// </summary>
    public bool IsLiveResizing
    {
        get => Volatile.Read(ref _isLiveResizing) != 0;
        set => Volatile.Write(ref _isLiveResizing, value ? 1 : 0);
    }

    /// <summary>True when the backend prefers uncapped/high-refresh Vulkan swapchain presentation modes (<c>MAILBOX</c>/<c>IMMEDIATE</c>) over <c>FIFO</c> VSync.</summary>
    public bool PreferUncappedPresentMode => Volatile.Read(ref _preferUncappedPresentMode);

    /// <summary>
    /// Configures whether the Win32 Vulkan swapchain prefers uncapped/high-refresh present modes
    /// (<c>MAILBOX</c> / <c>IMMEDIATE</c>) over hardware <c>FIFO</c> VSync, recreating the swapchain cleanly on change.
    /// </summary>
    public void SetPreferUncappedPresentMode(bool preferUncapped)
    {
        ThrowIfOnRasterThread(nameof(SetPreferUncappedPresentMode));
        if (IsDisposed) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            var changed = _preferUncappedPresentMode != preferUncapped;
            _preferUncappedPresentMode = preferUncapped;
            if (_vulkanLoader is not null)
            {
                _vulkanLoader.PreferUncappedPresentMode = preferUncapped;
            }
            if (changed && ActiveSurfaceKind == ImpellerSurfaceKind.Win32Vulkan && _swapchain is not null)
            {
                Volatile.Write(ref _swapchainNeedsRecreate, true);
            }
        }
    }

    public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor = 1f)
        => OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth: 0, backingPhysicalHeight: 0);

    /// <summary>
    /// Updates visible viewport dimensions and optional oversized DirectComposition backing surface dimensions.
    /// When <paramref name="backingPhysicalWidth"/> and <paramref name="backingPhysicalHeight"/> match the active
    /// swapchain bucket, viewport resizing completes lock-free with zero swapchain rebuilds.
    /// </summary>
    public void OnSurfaceChanged(
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        int backingPhysicalWidth,
        int backingPhysicalHeight)
    {
        ThrowIfOnRasterThread(nameof(OnSurfaceChanged));
        if (IsDisposed) return;

        // Fast non-blocking path for Win32 Vulkan non-zero live resize (never when restoring from minimized):
        // atomically publish surface dimensions under _surfaceStateLock so Raster never reads torn (newW, oldH).
        if (physicalWidth > 0 && physicalHeight > 0 && _testRuntime is null && ActiveSurfaceKind == ImpellerSurfaceKind.Win32Vulkan)
        {
            var hasExplicitBacking = backingPhysicalWidth > 0 && backingPhysicalHeight > 0;
            bool canUseFastPath;
            lock (_surfaceStateLock)
            {
                var notMinimized = !_isSurfaceMinimized;
                var sameBucket = hasExplicitBacking
                    && notMinimized
                    && backingPhysicalWidth == _backingPhysicalWidth
                    && backingPhysicalHeight == _backingPhysicalHeight
                    && backingPhysicalWidth == Volatile.Read(ref _swapchainPhysicalWidth)
                    && backingPhysicalHeight == Volatile.Read(ref _swapchainPhysicalHeight);
                canUseFastPath = notMinimized && (sameBucket || !hasExplicitBacking);
            }
            if (canUseFastPath)
            {
                OnSurfaceChangedCore(physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth, backingPhysicalHeight);
                return;
            }
        }

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => OnSurfaceChangedCore(physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth, backingPhysicalHeight));
            }
            else
            {
                OnSurfaceChangedCore(physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth, backingPhysicalHeight);
            }
        }
    }

    private void OnSurfaceChangedCore(
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        int backingPhysicalWidth,
        int backingPhysicalHeight)
    {
        var clampedScale = MathF.Max(0.5f, scaleFactor);
        bool scaleChanged;
        if (physicalWidth <= 0 || physicalHeight <= 0)
        {
            lock (_surfaceStateLock)
            {
                _surfaceScaleFactor = clampedScale;
                _isSurfaceMinimized = true;
                _surfacePhysicalWidth = 0;
                _surfacePhysicalHeight = 0;
                _backingPhysicalWidth = 0;
                _backingPhysicalHeight = 0;
                _surfaceConfigVersion++;
            }

            if (ActiveSurfaceKind == ImpellerSurfaceKind.Metal)
            {
                _metalDrawableSource?.OnDrawableResize(0, 0, clampedScale);
            }
            else if (ActiveSurfaceKind is ImpellerSurfaceKind.Win32Vulkan or ImpellerSurfaceKind.Vulkan or ImpellerSurfaceKind.None)
            {
                if (_testRuntime is not null)
                {
                    ForgetActiveProviderSurfaceCore();
                    if (_testSwapchainHandle != 0)
                    {
                        _testRuntime.DisposeVulkanSwapchain(_testSwapchainHandle);
                        _testSwapchainHandle = 0;
                    }
                    Volatile.Write(ref _swapchainPhysicalWidth, 0);
                    Volatile.Write(ref _swapchainPhysicalHeight, 0);
                }
                else if (_swapchain is not null)
                {
                    ClearLastPresentedDisplayListCore();
                    ForgetActiveWin32SurfaceCore();
                    ForgetActiveProviderSurfaceCore();
                    // Release swapchain images while minimized; Impeller owns and destroys the underlying VkSurfaceKHR.
                    if (_borrowsSharedWin32Context)
                    {
                        lock (s_sharedWin32VulkanLock)
                        {
                            _swapchain?.Dispose();
                            _swapchain = null;
                        }
                    }
                    else
                    {
                        _swapchain.Dispose();
                        _swapchain = null;
                    }
                    Volatile.Write(ref _swapchainPhysicalWidth, 0);
                    Volatile.Write(ref _swapchainPhysicalHeight, 0);
                }
                lock (_surfaceStateLock)
                {
                    Volatile.Write(ref _swapchainNeedsRecreate, true);
                    _surfaceConfigVersion++;
                }
            }

            if (TrimCachesOnMinimize)
            {
                TrimMemoryCore(clearDisplayListCaches: true, clearTextures: false);
                Volatile.Read(ref _rasterThread)?.TrimSnapshotPool();
            }
            return;
        }

        var hasExplicitBacking = backingPhysicalWidth > 0 && backingPhysicalHeight > 0;
        bool backingSizeChanged;
        lock (_surfaceStateLock)
        {
            scaleChanged = MathF.Abs(clampedScale - _surfaceScaleFactor) > 0.0001f;
            var wasMinimized = _isSurfaceMinimized;
            var effBackingW = hasExplicitBacking ? backingPhysicalWidth : physicalWidth;
            var effBackingH = hasExplicitBacking ? backingPhysicalHeight : physicalHeight;
            var prevBackingW = hasExplicitBacking ? _backingPhysicalWidth : _surfacePhysicalWidth;
            var prevBackingH = hasExplicitBacking ? _backingPhysicalHeight : _surfacePhysicalHeight;
            var curSwapW = Volatile.Read(ref _swapchainPhysicalWidth);
            var curSwapH = Volatile.Read(ref _swapchainPhysicalHeight);
            backingSizeChanged = wasMinimized
                || effBackingW != prevBackingW
                || effBackingH != prevBackingH
                || (curSwapW > 0 && (effBackingW != curSwapW || effBackingH != curSwapH));

            _surfaceScaleFactor = clampedScale;
            _isSurfaceMinimized = false;
            _surfacePhysicalWidth = physicalWidth;
            _surfacePhysicalHeight = physicalHeight;
            _backingPhysicalWidth = hasExplicitBacking ? backingPhysicalWidth : 0;
            _backingPhysicalHeight = hasExplicitBacking ? backingPhysicalHeight : 0;

            if (ActiveSurfaceKind is not (ImpellerSurfaceKind.Metal or ImpellerSurfaceKind.OpenGLES))
            {
                if ((hasExplicitBacking && backingSizeChanged) || (!hasExplicitBacking && (backingSizeChanged || scaleChanged)))
                {
                    Volatile.Write(ref _swapchainNeedsRecreate, true);
                    _surfaceConfigVersion++;
                }
            }
        }

        if (ActiveSurfaceKind == ImpellerSurfaceKind.Metal)
        {
            if (backingSizeChanged || scaleChanged)
            {
                _metalDrawableSource?.OnDrawableResize(physicalWidth, physicalHeight, clampedScale);
            }
            return;
        }

        if (ActiveSurfaceKind == ImpellerSurfaceKind.OpenGLES)
        {
            return;
        }
    }

    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        ThrowIfOnRasterThread(nameof(SubmitFrame));

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (IsSurfaceMinimized || viewportWidth <= 0f || viewportHeight <= 0f)
                return;

            // Surface temporarily detached (e.g. Android SurfaceDestroyed) while keeping GPU context alive: skip frame cleanly.
            if (IsContextAlive && !HasAttachedSurface)
                return;

            Volatile.Write(ref _lastSubmitThreadId, Environment.CurrentManagedThreadId);
            Interlocked.Increment(ref _submittedFrames);
            Volatile.Write(ref _lastCommandCount, displayList.CommandCount);
            if (displayList.ImageRegistry is not null)
            {
                Volatile.Write(ref _activeImageRegistry, displayList.ImageRegistry);
            }

            var raster = _rasterThread;
            if (raster is not null)
            {
                // Synchronize only when surface size actually changed so HWND extents never race mid-vkAcquireNextImageKHR;
                // title-bar dragging & stationary modal holds stay 100% async DualThreadPipelined at 120-240 FPS!
                var waitForSurfaceBarrier = Volatile.Read(ref _swapchainNeedsRecreate);
                raster.EnqueueFrame(displayList, viewportWidth, viewportHeight, scaleFactor, waitForCompletion: waitForSurfaceBarrier, replacePending: false);
                return;
            }

            ExecuteFrameCore(displayList, viewportWidth, viewportHeight, scaleFactor);
        }
    }

    private void ExecuteFrameCore(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        if (IsDisposed || Volatile.Read(ref _isSurfaceMinimized) || viewportWidth <= 0f || viewportHeight <= 0f)
            return;

        if (IsContextAlive && !HasAttachedSurface)
            return;

        var t0 = Stopwatch.GetTimestamp();
        Volatile.Write(ref _lastRasterThreadId, Environment.CurrentManagedThreadId);
        _rasterFrameIndex++;

        if (Interlocked.Exchange(ref _nativeParagraphCachesDirty, 0) != 0)
        {
            ClearNativeParagraphCachesCore();
        }
        else if ((_rasterFrameIndex & 15L) == 0L)
        {
            SweepStaleNativeParagraphs();
        }

        RasterFrameExecuting?.Invoke(displayList);

        var clampedScale = MathF.Max(0.5f, scaleFactor);
        int surfW, surfH, backingW, backingH, capturedConfigVersion;
        bool isMinimizedSnapshot, swapchainNeedsRecreateSnapshot;
        lock (_surfaceStateLock)
        {
            isMinimizedSnapshot = _isSurfaceMinimized;
            surfW = _surfacePhysicalWidth;
            surfH = _surfacePhysicalHeight;
            backingW = _backingPhysicalWidth;
            backingH = _backingPhysicalHeight;
            swapchainNeedsRecreateSnapshot = _swapchainNeedsRecreate;
            capturedConfigVersion = _surfaceConfigVersion;
        }
        if (isMinimizedSnapshot)
        {
            return;
        }
        var targetPhysWidth = surfW > 0
            ? surfW
            : Math.Max(1, (int)MathF.Ceiling(viewportWidth * clampedScale));
        var targetPhysHeight = surfH > 0
            ? surfH
            : Math.Max(1, (int)MathF.Ceiling(viewportHeight * clampedScale));

        if (!IsNativeGpuActive)
        {
            if (swapchainNeedsRecreateSnapshot)
            {
                Volatile.Write(ref _swapchainPhysicalWidth, targetPhysWidth);
                Volatile.Write(ref _swapchainPhysicalHeight, targetPhysHeight);
                ClearSwapchainNeedsRecreateIfVersionMatches(capturedConfigVersion);
            }
            RetireHeadlessLayers(displayList);
            TrackHeadlessStats(displayList, displayList);
            PublishCacheStats();
            Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(t0, Stopwatch.GetTimestamp())));
            Interlocked.Increment(ref _completedFrames);
            return;
        }

        if (_testRuntime is not null)
        {
            ExecuteTestRuntimeFrameCore(displayList, targetPhysWidth, targetPhysHeight, t0);
            return;
        }

        if (_context is null)
        {
            Interlocked.Increment(ref _completedFrames);
            return;
        }

        var surfaceKind = ActiveSurfaceKind;
        if ((OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) && surfaceKind == ImpellerSurfaceKind.Metal)
        {
            ExecuteMetalFrameCore(displayList, targetPhysWidth, targetPhysHeight, clampedScale, t0);
            return;
        }

        if (surfaceKind == ImpellerSurfaceKind.OpenGLES)
        {
            ExecuteOpenGlesFrameCore(displayList, targetPhysWidth, targetPhysHeight, clampedScale, t0);
            return;
        }

        RetireNativeLayers(displayList);

        var hasExplicitBacking = backingW > 0 && backingH > 0;
        var swapTargetW = hasExplicitBacking ? backingW : targetPhysWidth;
        var swapTargetH = hasExplicitBacking ? backingH : targetPhysHeight;

        var allowRecreateNow = hasExplicitBacking || !IsLiveResizing;
        var needsRecreate = _swapchain is null
            || (allowRecreateNow && (swapchainNeedsRecreateSnapshot
                || (_swapchainPhysicalWidth > 0 && (_swapchainPhysicalWidth != swapTargetW || _swapchainPhysicalHeight != swapTargetH))));

        if (needsRecreate)
        {
            if (!TryRecreateSwapchain(swapTargetW, swapTargetH, capturedConfigVersion))
            {
                Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(t0, Stopwatch.GetTimestamp())));
                Interlocked.Increment(ref _completedFrames);
                return;
            }
        }

        var nativeDisplayList = BuildNativeDisplayList(
            displayList,
            swapTargetW,
            swapTargetH,
            clampedScale,
            clampedScale,
            viewportClipWidth: targetPhysWidth,
            viewportClipHeight: targetPhysHeight);
        if (nativeDisplayList is null)
        {
            Interlocked.Increment(ref _completedFrames);
            return;
        }

        ImpellerDisplayList? recoveredDl = null;
        var isWin32Vk = OperatingSystem.IsWindows() && ActiveSurfaceKind == ImpellerSurfaceKind.Win32Vulkan;
        var providerCaptureHost = !OperatingSystem.IsWindows() && ActiveSurfaceKind == ImpellerSurfaceKind.Vulkan
            ? _activeVulkanProvider as INativeVulkanSwapchainCaptureHost
            : null;
        var captureArmed = ((isWin32Vk && _vulkanLoader is not null && Volatile.Read(ref _activeWin32VkSurface) != 0)
                || (providerCaptureHost is not null && Volatile.Read(ref _activeProviderVkSurface) != 0))
            && Interlocked.Exchange(ref _captureNextFramePending, 0) != 0;

        try
        {
            var activeSurface = !captureArmed ? 0UL : (isWin32Vk ? Volatile.Read(ref _activeWin32VkSurface) : Volatile.Read(ref _activeProviderVkSurface));
            if (captureArmed && activeSurface != 0)
            {
                if (isWin32Vk) _vulkanLoader!.ArmSurfaceCapture(activeSurface, targetPhysWidth, targetPhysHeight);
                else providerCaptureHost!.ArmSurfaceCapture(activeSurface, targetPhysWidth, targetPhysHeight);
            }

            if (TryDrawAndPresent(nativeDisplayList))
            {
                if (IsLiveResizing && !hasExplicitBacking)
                {
                    Volatile.Write(ref _swapchainPhysicalWidth, swapTargetW);
                    Volatile.Write(ref _swapchainPhysicalHeight, swapTargetH);
                    ClearSwapchainNeedsRecreateIfVersionMatches(capturedConfigVersion);
                }

                if (isWin32Vk || providerCaptureHost is not null)
                {
                    SetLastPresentedDisplayListCore(nativeDisplayList, targetPhysWidth, targetPhysHeight, swapTargetW, swapTargetH);
                    nativeDisplayList = null;
                }

                if (captureArmed && activeSurface != 0)
                {
                    FrameCaptureResult captured;
                    if (isWin32Vk) _ = _vulkanLoader!.TryConsumeSurfaceCapture(activeSurface, out captured);
                    else _ = providerCaptureHost!.TryConsumeSurfaceCapture(activeSurface, out captured);
                    lock (_captureLock)
                    {
                        _capturedFrameResult = captured;
                        _hasCapturedFrameResult = true;
                    }
                }

                Interlocked.Increment(ref _gpuPresentedFrames);
            }
            else
            {
                if (captureArmed && activeSurface != 0)
                {
                    if (isWin32Vk) _vulkanLoader!.CancelSurfaceCapture(activeSurface);
                    else providerCaptureHost!.CancelSurfaceCapture(activeSurface);
                }

                // Recover once from transient VK_ERROR_OUT_OF_DATE_KHR / surface resize race.
                Interlocked.Increment(ref _swapchainRecoveryRetries);
                int latestBackingW, latestBackingH, latestW, latestH, retryConfigVersion;
                lock (_surfaceStateLock)
                {
                    latestBackingW = _backingPhysicalWidth;
                    latestBackingH = _backingPhysicalHeight;
                    latestW = _surfacePhysicalWidth;
                    latestH = _surfacePhysicalHeight;
                    retryConfigVersion = _surfaceConfigVersion;
                }
                var retryViewportW = latestW > 0 ? latestW : targetPhysWidth;
                var retryViewportH = latestH > 0 ? latestH : targetPhysHeight;
                var retrySwapW = latestBackingW > 0 && latestBackingH > 0 ? latestBackingW : retryViewportW;
                var retrySwapH = latestBackingW > 0 && latestBackingH > 0 ? latestBackingH : retryViewportH;
                if (TryRecreateSwapchain(retrySwapW, retrySwapH, retryConfigVersion))
                {
                    recoveredDl = BuildNativeDisplayList(
                        displayList,
                        retrySwapW,
                        retrySwapH,
                        clampedScale,
                        clampedScale,
                        viewportClipWidth: retryViewportW,
                        viewportClipHeight: retryViewportH);
                    var retrySurface = !captureArmed ? 0UL : (isWin32Vk ? Volatile.Read(ref _activeWin32VkSurface) : Volatile.Read(ref _activeProviderVkSurface));
                    if (captureArmed && retrySurface != 0)
                    {
                        if (isWin32Vk) _vulkanLoader!.ArmSurfaceCapture(retrySurface, retryViewportW, retryViewportH);
                        else providerCaptureHost!.ArmSurfaceCapture(retrySurface, retryViewportW, retryViewportH);
                    }

                    if (recoveredDl is not null && TryDrawAndPresent(recoveredDl))
                    {
                        if (isWin32Vk || providerCaptureHost is not null)
                        {
                            SetLastPresentedDisplayListCore(recoveredDl, retryViewportW, retryViewportH, retrySwapW, retrySwapH);
                            recoveredDl = null;
                        }

                        if (captureArmed && retrySurface != 0)
                        {
                            FrameCaptureResult captured;
                            if (isWin32Vk) _ = _vulkanLoader!.TryConsumeSurfaceCapture(retrySurface, out captured);
                            else _ = providerCaptureHost!.TryConsumeSurfaceCapture(retrySurface, out captured);
                            lock (_captureLock)
                            {
                                _capturedFrameResult = captured;
                                _hasCapturedFrameResult = true;
                            }
                        }

                        Interlocked.Increment(ref _gpuPresentedFrames);
                    }
                    else if (captureArmed)
                    {
                        if (retrySurface != 0)
                        {
                            if (isWin32Vk) _vulkanLoader!.CancelSurfaceCapture(retrySurface);
                            else providerCaptureHost!.CancelSurfaceCapture(retrySurface);
                        }
                        lock (_captureLock)
                        {
                            _capturedFrameResult = FrameCaptureResult.Failure("Failed to present frame during swapchain recovery for GPU capture.");
                            _hasCapturedFrameResult = true;
                        }
                    }
                }
                else if (captureArmed)
                {
                    lock (_captureLock)
                    {
                        _capturedFrameResult = FrameCaptureResult.Failure("Failed to recreate Vulkan swapchain during GPU capture.");
                        _hasCapturedFrameResult = true;
                    }
                }
            }
        }
        finally
        {
            nativeDisplayList?.Dispose();
            recoveredDl?.Dispose();
        }

        PublishCacheStats();
        Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(t0, Stopwatch.GetTimestamp())));
        Interlocked.Increment(ref _completedFrames);
    }

    private ImpellerDisplayList? BuildNativeDisplayList(
        DisplayList displayList,
        int targetPhysWidth,
        int targetPhysHeight,
        float clampedScale)
        => BuildNativeDisplayList(displayList, targetPhysWidth, targetPhysHeight, clampedScale, clampedScale);

    private ImpellerDisplayList? BuildNativeDisplayList(
        DisplayList displayList,
        int targetPhysWidth,
        int targetPhysHeight,
        float scaleX,
        float scaleY,
        int viewportClipWidth = 0,
        int viewportClipHeight = 0)
    {
        var cullRect = new ImpellerRect(0, 0, targetPhysWidth, targetPhysHeight);
        using var builder = ImpellerDisplayListBuilder.New(cullRect);
        if (builder is null)
        {
            return null;
        }

        // 1. Clear full framebuffer (including oversized DirectComposition headroom) to active AntD theme background
        var clearPaint = EnsureRasterPaint(ref _rasterClearPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
        if (clearPaint is not null)
        {
            clearPaint.SetColor(ToImpellerColor(displayList.ClearColorRgba));
            builder.DrawPaint(clearPaint);
        }

        // 2. Apply viewport clip (when drawing onto an oversized backing bucket) and High-DPI logical-to-physical scale
        builder.Save();
        if (viewportClipWidth > 0 && viewportClipHeight > 0
            && (viewportClipWidth < targetPhysWidth || viewportClipHeight < targetPhysHeight))
        {
            builder.ClipRect(
                new ImpellerRect(0, 0, viewportClipWidth, viewportClipHeight),
                ImpellerClipOperation.kImpellerClipOperationIntersect);
        }
        builder.Scale(scaleX, scaleY);

        var fillPaint = EnsureRasterPaint(ref _rasterFillPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
        var strokePaint = EnsureRasterPaint(ref _rasterStrokePaint, ImpellerDrawStyle.kImpellerDrawStyleStroke);
        if (fillPaint is null || strokePaint is null)
        {
            builder.Restore();
            return null;
        }

        // 3. Replay platform-agnostic WowUI DisplayList IR onto Impeller GPU commands (with cached RepaintBoundary layers)
        ReplayCommands(displayList, displayList, builder, fillPaint, strokePaint, scaleX, scaleY);
        builder.Restore();

        return builder.CreateDisplayListNew();
    }

    private void ExecuteMetalFrameCore(
        DisplayList displayList,
        int targetPhysWidth,
        int targetPhysHeight,
        float clampedScale,
        long startTimestamp)
    {
        using var _ = AppleAutoreleasePoolScope.Enter();

        var source = _metalDrawableSource;
        if (_context is null || source is null)
        {
            Interlocked.Increment(ref _completedFrames);
            return;
        }

        RetireNativeLayers(displayList);

        if (!source.TryAcquireNextDrawable(out var drawable, out var drawW, out var drawH) || drawable == 0)
        {
            Interlocked.Increment(ref _drawableAcquireFailureCount);
            PublishCacheStats();
            Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(startTimestamp, Stopwatch.GetTimestamp())));
            Interlocked.Increment(ref _completedFrames);
            return;
        }

        ImpellerDisplayList? nativeDisplayList = null;
        try
        {
            var effectiveW = drawW > 0 ? drawW : targetPhysWidth;
            var effectiveH = drawH > 0 ? drawH : targetPhysHeight;
            nativeDisplayList = BuildNativeDisplayList(displayList, effectiveW, effectiveH, clampedScale);
            if (nativeDisplayList is not null)
            {
                using var surface = _context.SurfaceCreateWrappedMetalDrawableNew(drawable);
                if (surface is not null
                    && surface.DrawDisplayList(nativeDisplayList) != 0
                    && surface.Present() != 0)
                {
                    if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
                    {
                        SetLastPresentedDisplayListCore(nativeDisplayList, effectiveW, effectiveH, effectiveW, effectiveH);
                        nativeDisplayList = null;
                    }
                    Interlocked.Increment(ref _gpuPresentedFrames);
                }
            }
        }
        finally
        {
            nativeDisplayList?.Dispose();
            source.ReleaseDrawable(drawable);
        }

        PublishCacheStats();
        Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(startTimestamp, Stopwatch.GetTimestamp())));
        Interlocked.Increment(ref _completedFrames);
    }

    private void ExecuteOpenGlesFrameCore(
        DisplayList displayList,
        int targetPhysWidth,
        int targetPhysHeight,
        float clampedScale,
        long startTimestamp)
    {
        var provider = _glesProvider;
        if (_context is null || provider is null)
        {
            Interlocked.Increment(ref _completedFrames);
            return;
        }

        RetireNativeLayers(displayList);

        if (!provider.MakeCurrent())
        {
            Interlocked.Increment(ref _drawableAcquireFailureCount);
            PublishCacheStats();
            Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(startTimestamp, Stopwatch.GetTimestamp())));
            Interlocked.Increment(ref _completedFrames);
            return;
        }

        using var nativeDisplayList = BuildNativeDisplayList(displayList, targetPhysWidth, targetPhysHeight, clampedScale);
        if (nativeDisplayList is not null)
        {
            using var surface = _context.SurfaceCreateWrappedFBONew(
                provider.FramebufferHandle,
                provider.PixelFormat,
                new ImpellerISize(targetPhysWidth, targetPhysHeight));
            if (surface is not null
                && surface.DrawDisplayList(nativeDisplayList) != 0
                && surface.Present() != 0)
            {
                provider.SwapBuffers();
                Interlocked.Increment(ref _gpuPresentedFrames);
            }
        }

        PublishCacheStats();
        Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(startTimestamp, Stopwatch.GetTimestamp())));
        Interlocked.Increment(ref _completedFrames);
    }

    private void ExecuteTestRuntimeFrameCore(
        DisplayList displayList,
        int targetPhysWidth,
        int targetPhysHeight,
        long startTimestamp)
    {
        var runtime = _testRuntime!;
        RetireHeadlessLayers(displayList);
        TrackHeadlessStats(displayList, displayList);

        var kind = ActiveSurfaceKind;
        if (kind == ImpellerSurfaceKind.Vulkan)
        {
            if (_testSwapchainHandle == 0
                || _swapchainNeedsRecreate
                || (_swapchainPhysicalWidth > 0 && (_swapchainPhysicalWidth != targetPhysWidth || _swapchainPhysicalHeight != targetPhysHeight)))
            {
                if (!TryRecreateSwapchain(targetPhysWidth, targetPhysHeight))
                {
                    PublishCacheStats();
                    Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(startTimestamp, Stopwatch.GetTimestamp())));
                    Interlocked.Increment(ref _completedFrames);
                    return;
                }
            }

            var captureHost = _activeVulkanProvider as INativeVulkanSwapchainCaptureHost;
            var providerSurface = captureHost is not null ? Volatile.Read(ref _activeProviderVkSurface) : 0UL;
            var captureArmed = captureHost is not null
                && providerSurface != 0
                && Interlocked.Exchange(ref _captureNextFramePending, 0) != 0;
            if (captureArmed)
            {
                captureHost!.ArmSurfaceCapture(providerSurface, targetPhysWidth, targetPhysHeight);
            }

            if (runtime.TryDrawAndPresentVulkanSwapchain(_testSwapchainHandle, displayList.CommandCount, targetPhysWidth, targetPhysHeight))
            {
                _lastPresentedViewportWidth = targetPhysWidth;
                _lastPresentedViewportHeight = targetPhysHeight;
                _lastPresentedSwapWidth = targetPhysWidth;
                _lastPresentedSwapHeight = targetPhysHeight;
                if (captureArmed)
                {
                    _ = captureHost!.TryConsumeSurfaceCapture(providerSurface, out var captured);
                    lock (_captureLock)
                    {
                        _capturedFrameResult = captured;
                        _hasCapturedFrameResult = true;
                    }
                }
                Interlocked.Increment(ref _gpuPresentedFrames);
            }
            else
            {
                if (captureArmed) captureHost!.CancelSurfaceCapture(providerSurface);
                Interlocked.Increment(ref _swapchainRecoveryRetries);
                if (TryRecreateSwapchain(targetPhysWidth, targetPhysHeight))
                {
                    var retrySurface = captureHost is not null ? Volatile.Read(ref _activeProviderVkSurface) : 0UL;
                    if (captureArmed && retrySurface != 0) captureHost!.ArmSurfaceCapture(retrySurface, targetPhysWidth, targetPhysHeight);
                    if (runtime.TryDrawAndPresentVulkanSwapchain(_testSwapchainHandle, displayList.CommandCount, targetPhysWidth, targetPhysHeight))
                    {
                        _lastPresentedViewportWidth = targetPhysWidth;
                        _lastPresentedViewportHeight = targetPhysHeight;
                        _lastPresentedSwapWidth = targetPhysWidth;
                        _lastPresentedSwapHeight = targetPhysHeight;
                        if (captureArmed && retrySurface != 0)
                        {
                            _ = captureHost!.TryConsumeSurfaceCapture(retrySurface, out var captured);
                            lock (_captureLock)
                            {
                                _capturedFrameResult = captured;
                                _hasCapturedFrameResult = true;
                            }
                        }
                        Interlocked.Increment(ref _gpuPresentedFrames);
                    }
                }
            }
        }
        else if (kind == ImpellerSurfaceKind.Metal)
        {
            var source = _metalDrawableSource;
            if (source is null || !source.TryAcquireNextDrawable(out var drawable, out var drawW, out var drawH) || drawable == 0)
            {
                Interlocked.Increment(ref _drawableAcquireFailureCount);
            }
            else
            {
                try
                {
                    var effectiveW = drawW > 0 ? drawW : targetPhysWidth;
                    var effectiveH = drawH > 0 ? drawH : targetPhysHeight;
                    if (runtime.TryWrapDrawAndPresentMetalDrawable(_testContextHandle, drawable, displayList.CommandCount, effectiveW, effectiveH))
                    {
                        Interlocked.Increment(ref _gpuPresentedFrames);
                    }
                }
                finally
                {
                    source.ReleaseDrawable(drawable);
                }
            }
        }
        else if (kind == ImpellerSurfaceKind.OpenGLES)
        {
            var provider = _glesProvider;
            if (provider is null || !provider.MakeCurrent())
            {
                Interlocked.Increment(ref _drawableAcquireFailureCount);
            }
            else if (runtime.TryWrapDrawAndPresentOpenGlesFbo(
                _testContextHandle,
                provider.FramebufferHandle,
                provider.PixelFormat,
                targetPhysWidth,
                targetPhysHeight,
                displayList.CommandCount))
            {
                provider.SwapBuffers();
                Interlocked.Increment(ref _gpuPresentedFrames);
            }
        }

        PublishCacheStats();
        Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(startTimestamp, Stopwatch.GetTimestamp())));
        Interlocked.Increment(ref _completedFrames);
    }

    /// <summary>
    /// Snaps a logical coordinate under an axis-aligned translation to the nearest physical pixel grid
    /// so rasterized glyph bitmaps align 1:1 with screen pixels without half-pixel bilinear blur.
    /// </summary>
    internal static float SnapLogicalToPhysicalPixel(float logicalCoord, float translationOffset, float scale)
    {
        if (scale <= 0f || !float.IsFinite(scale)) return logicalCoord;
        return (MathF.Round((translationOffset + logicalCoord) * scale) / scale) - translationOffset;
    }

    private void ReplayCommands(
        DisplayList rootFrameList,
        DisplayList currentList,
        ImpellerDisplayListBuilder builder,
        ImpellerPaint fillPaint,
        ImpellerPaint strokePaint,
        float scaleX,
        float scaleY)
    {
        Span<float> txStack = stackalloc float[32];
        Span<float> tyStack = stackalloc float[32];
        Span<byte> nonAxisStack = stackalloc byte[32];
        var transformDepth = 0;
        var accumTx = 0f;
        var accumTy = 0f;
        var nonAxisTransformDepth = 0;

        var commands = currentList.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            switch (cmd.Kind)
            {
                case DisplayListCommandKind.PushTransform:
                    if (transformDepth < txStack.Length)
                    {
                        txStack[transformDepth] = accumTx;
                        tyStack[transformDepth] = accumTy;
                        nonAxisStack[transformDepth] = 0;
                    }
                    transformDepth++;
                    accumTx += cmd.Rect.X;
                    accumTy += cmd.Rect.Y;
                    builder.Save();
                    builder.Translate(cmd.Rect.X, cmd.Rect.Y);
                    break;

                case DisplayListCommandKind.PushTransformMatrix:
                    var isPureTranslation = cmd.Transform.M11 == 1f
                        && cmd.Transform.M12 == 0f
                        && cmd.Transform.M21 == 0f
                        && cmd.Transform.M22 == 1f;
                    if (transformDepth < txStack.Length)
                    {
                        txStack[transformDepth] = accumTx;
                        tyStack[transformDepth] = accumTy;
                        nonAxisStack[transformDepth] = isPureTranslation ? (byte)0 : (byte)1;
                    }
                    transformDepth++;
                    if (isPureTranslation)
                    {
                        accumTx += cmd.Transform.M31;
                        accumTy += cmd.Transform.M32;
                    }
                    else
                    {
                        nonAxisTransformDepth++;
                    }
                    builder.Save();
                    builder.Transform(ToImpellerMatrix(cmd.Transform));
                    break;

                case DisplayListCommandKind.PopTransform:
                    if (transformDepth > 0)
                    {
                        transformDepth--;
                        if (transformDepth < txStack.Length)
                        {
                            accumTx = txStack[transformDepth];
                            accumTy = tyStack[transformDepth];
                            if (nonAxisStack[transformDepth] != 0 && nonAxisTransformDepth > 0)
                            {
                                nonAxisTransformDepth--;
                            }
                        }
                        else if (nonAxisTransformDepth > 0)
                        {
                            nonAxisTransformDepth--;
                        }
                    }
                    builder.Restore();
                    break;

                case DisplayListCommandKind.PushClipRect:
                    builder.Save();
                    builder.ClipRect(ToImpellerRect(cmd.Rect), ToImpellerClipOperation(cmd.ClipOp));
                    break;

                case DisplayListCommandKind.PushClipRRect:
                    builder.Save();
                    builder.ClipRoundedRect(ToImpellerRect(cmd.Rect), ToUniformRadii(cmd.Radius), ToImpellerClipOperation(cmd.ClipOp));
                    break;

                case DisplayListCommandKind.PopClip:
                    builder.Restore();
                    break;

                case DisplayListCommandKind.PushSaveLayer:
                    var alpha = (int)MathF.Round(Math.Clamp(cmd.Opacity, 0f, 1f) * 255f);
                    // Impeller's OpacityPeephole optimization erroneously calls SetInheritedOpacity on
                    // GaussianBlurFilterContents (blurred outer/inset box-shadows) where CanAcceptOpacity() is false.
                    // Attach an identity Modulate(White) color filter ONLY when this SaveLayer contains a blurred shadow
                    // so Impeller executes a true offscreen SaveLayer (bit-exact output, zero validation errors),
                    // while non-shadow translucent nodes keep the zero-offscreen fast path.
                    var avoidOpacityPeephole = alpha < 255
                        && SaveLayerContainsBlurredShadow(rootFrameList, currentList, i);
                    var layerPaint = avoidOpacityPeephole
                        ? EnsureRasterLayerNoPeepholePaint()
                        : EnsureRasterPaint(ref _rasterLayerPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
                    if (layerPaint is not null)
                    {
                        layerPaint.SetColor(ImpellerColor.FromArgb(alpha, 255, 255, 255));
                        var bounds = cmd.Rect.Width > 0f && cmd.Rect.Height > 0f
                            ? ToImpellerRect(cmd.Rect)
                            : new ImpellerRect(0, 0, 16384, 16384);
                        builder.SaveLayer(bounds, layerPaint, null!);
                    }
                    else
                    {
                        builder.Save();
                    }
                    break;

                case DisplayListCommandKind.PopSaveLayer:
                    builder.Restore();
                    break;

                case DisplayListCommandKind.DrawRect:
                    fillPaint.SetColor(ToImpellerColor(cmd.ColorRgba));
                    builder.DrawRect(ToImpellerRect(cmd.Rect), fillPaint);
                    break;

                case DisplayListCommandKind.DrawRRect:
                    fillPaint.SetColor(ToImpellerColor(cmd.ColorRgba));
                    builder.DrawRoundedRect(ToImpellerRect(cmd.Rect), ToEffectiveRadii(cmd.Radius, cmd.CornerRadii), fillPaint);
                    break;

                case DisplayListCommandKind.DrawBorderRRect:
                    DrawBorderRRectCommand(builder, strokePaint, in cmd);
                    break;

                case DisplayListCommandKind.DrawLine:
                    DrawLineCommand(builder, strokePaint, in cmd);
                    break;

                case DisplayListCommandKind.DrawBoxShadow:
                    DrawBoxShadowCommand(builder, in cmd);
                    break;

                case DisplayListCommandKind.DrawBackdropBlurRRect:
                    DrawBackdropBlurRRectCommand(builder, in cmd);
                    break;

                case DisplayListCommandKind.DrawLinearGradientRRect:
                    if (cmd.Gradient is LinearGradientBrush linearGrad)
                    {
                        DrawLinearGradientCommand(builder, in cmd, linearGrad);
                    }
                    break;

                case DisplayListCommandKind.DrawRadialGradientRRect:
                    if (cmd.Gradient is RadialGradientBrush radialGrad)
                    {
                        DrawRadialGradientCommand(builder, in cmd, radialGrad);
                    }
                    break;

                case DisplayListCommandKind.DrawImage:
                    DrawImageCommand(rootFrameList, builder, in cmd);
                    break;

                case DisplayListCommandKind.DrawPath:
                    DrawPathCommand(builder, in cmd);
                    break;

                case DisplayListCommandKind.DrawText:
                    DrawTextCommand(builder, in cmd, nonAxisTransformDepth, accumTx, accumTy, scaleX, scaleY);
                    break;

                case DisplayListCommandKind.DrawLayer:
                    if (TryGetOrBuildNativeLayer(rootFrameList, cmd.LayerId, cmd.LayerVersion, fillPaint, strokePaint, scaleX, scaleY, out var cachedLayer))
                    {
                        var layerOpacity = Math.Clamp(cmd.Opacity, 0f, 1f);
                        var layerAlpha = (int)MathF.Round(layerOpacity * 255f);
                        var layerTx = nonAxisTransformDepth == 0
                            ? SnapLogicalToPhysicalPixel(cmd.Rect.X, accumTx, scaleX)
                            : cmd.Rect.X;
                        var layerTy = nonAxisTransformDepth == 0
                            ? SnapLogicalToPhysicalPixel(cmd.Rect.Y, accumTy, scaleY)
                            : cmd.Rect.Y;
                        builder.Save();
                        builder.Translate(layerTx, layerTy);
                        if (layerAlpha < 255
                            && cachedLayer.HasBlurredShadow
                            && EnsureRasterLayerNoPeepholePaint() is { } layerNoPeepholePaint)
                        {
                            layerNoPeepholePaint.SetColor(ImpellerColor.FromArgb(layerAlpha, 255, 255, 255));
                            var lb = UnionLayerBounds(cachedLayer.LocalBounds, new LayoutRect(0f, 0f, cmd.Rect.Width, cmd.Rect.Height));
                            var saveBounds = lb.Width > 0f && lb.Height > 0f
                                ? ToImpellerRect(lb)
                                : new ImpellerRect(0, 0, 16384, 16384);
                            builder.SaveLayer(saveBounds, layerNoPeepholePaint, null!);
                            builder.DrawDisplayList(cachedLayer.DisplayList, 1f);
                            builder.Restore();
                        }
                        else
                        {
                            builder.DrawDisplayList(cachedLayer.DisplayList, layerOpacity);
                        }
                        builder.Restore();
                    }
                    break;
            }
        }
    }

    private bool SaveLayerContainsBlurredShadow(DisplayList rootFrameList, DisplayList currentList, int pushSaveLayerIndex)
    {
        var commands = currentList.Commands;
        var depth = 1;
        for (var j = pushSaveLayerIndex + 1; j < commands.Count; j++)
        {
            var c = commands[j];
            switch (c.Kind)
            {
                case DisplayListCommandKind.PushSaveLayer:
                    depth++;
                    break;
                case DisplayListCommandKind.PopSaveLayer:
                    depth--;
                    if (depth <= 0) return false;
                    break;
                case DisplayListCommandKind.DrawBoxShadow:
                    if (c.BoxShadow.IsVisible && c.BoxShadow.BlurRadius > 0.002f)
                    {
                        return true;
                    }
                    break;
                case DisplayListCommandKind.DrawBackdropBlurRRect:
                    if (c.BlurRadius > 0.05f)
                    {
                        return true;
                    }
                    break;
                case DisplayListCommandKind.DrawText:
                    if (c.TextStyle is { TextShadow: { HasShadow: true, BlurRadius: > 0.002f } })
                    {
                        return true;
                    }
                    break;
                case DisplayListCommandKind.DrawLayer:
                    if (_nativeLayerCache.TryGetValue(c.LayerId, out var cached) && cached.Version == c.LayerVersion)
                    {
                        if (cached.HasBlurredShadow) return true;
                    }
                    else if (rootFrameList.TryGetLayer(c.LayerId, out var subIr)
                        && subIr is not null
                        && DisplayListContainsBlurredShadow(rootFrameList, subIr, maxDepth: 16))
                    {
                        return true;
                    }
                    break;
            }
        }
        return false;
    }

    private bool DisplayListContainsBlurredShadow(DisplayList rootFrameList, DisplayList list, int maxDepth)
    {
        var commands = list.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var c = commands[i];
            if (c.Kind == DisplayListCommandKind.DrawBoxShadow
                && c.BoxShadow.IsVisible
                && c.BoxShadow.BlurRadius > 0.002f)
            {
                return true;
            }
            if (c.Kind == DisplayListCommandKind.DrawBackdropBlurRRect
                && c.BlurRadius > 0.05f)
            {
                return true;
            }
            if (c.Kind == DisplayListCommandKind.DrawText
                && c.TextStyle is { TextShadow: { HasShadow: true, BlurRadius: > 0.002f } })
            {
                return true;
            }
            if (maxDepth > 0 && c.Kind == DisplayListCommandKind.DrawLayer)
            {
                if (_nativeLayerCache.TryGetValue(c.LayerId, out var cached) && cached.Version == c.LayerVersion)
                {
                    if (cached.HasBlurredShadow) return true;
                }
                else if (rootFrameList.TryGetLayer(c.LayerId, out var subIr)
                    && subIr is not null
                    && DisplayListContainsBlurredShadow(rootFrameList, subIr, maxDepth - 1))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static LayoutRect ComputeLayerLocalBounds(DisplayList layerIr)
    {
        var commands = layerIr.Commands;
        var hasAny = false;
        var minX = 0f;
        var minY = 0f;
        var maxX = 0f;
        var maxY = 0f;

        Span<Matrix3x2> transformStack = stackalloc Matrix3x2[16];
        var stackDepth = 0;
        var currentTransform = Matrix3x2.Identity;

        for (var i = 0; i < commands.Count; i++)
        {
            var c = commands[i];
            float x0, y0, x1, y1;
            switch (c.Kind)
            {
                case DisplayListCommandKind.PushTransform:
                case DisplayListCommandKind.PushTransformMatrix:
                    if (stackDepth < transformStack.Length)
                    {
                        transformStack[stackDepth] = currentTransform;
                    }
                    stackDepth++;
                    var pushed = c.Kind == DisplayListCommandKind.PushTransform
                        ? Matrix3x2.CreateTranslation(c.Rect.X, c.Rect.Y)
                        : c.Transform;
                    currentTransform = pushed * currentTransform;
                    continue;
                case DisplayListCommandKind.PopTransform:
                    if (stackDepth > 0)
                    {
                        stackDepth--;
                        currentTransform = stackDepth < transformStack.Length ? transformStack[stackDepth] : Matrix3x2.Identity;
                    }
                    continue;
                case DisplayListCommandKind.DrawBoxShadow:
                    if (!c.BoxShadow.IsVisible) continue;
                    var pad = c.BoxShadow.Inset
                        ? 2f
                        : (c.BoxShadow.BlurRadius * 1.5f) + MathF.Max(0f, c.BoxShadow.SpreadRadius) + 2f;
                    x0 = c.Rect.X + (c.BoxShadow.Inset ? 0f : c.BoxShadow.OffsetX) - pad;
                    y0 = c.Rect.Y + (c.BoxShadow.Inset ? 0f : c.BoxShadow.OffsetY) - pad;
                    x1 = c.Rect.X + c.Rect.Width + (c.BoxShadow.Inset ? 0f : c.BoxShadow.OffsetX) + pad;
                    y1 = c.Rect.Y + c.Rect.Height + (c.BoxShadow.Inset ? 0f : c.BoxShadow.OffsetY) + pad;
                    break;
                case DisplayListCommandKind.DrawRect:
                case DisplayListCommandKind.DrawRRect:
                case DisplayListCommandKind.DrawBorderRRect:
                case DisplayListCommandKind.DrawBackdropBlurRRect:
                case DisplayListCommandKind.DrawLinearGradientRRect:
                case DisplayListCommandKind.DrawRadialGradientRRect:
                case DisplayListCommandKind.DrawImage:
                case DisplayListCommandKind.DrawPath:
                case DisplayListCommandKind.DrawText:
                case DisplayListCommandKind.DrawLayer:
                    var strokePad = c.Kind == DisplayListCommandKind.DrawBorderRRect ? MathF.Max(1f, c.StrokeWidth) : 0f;
                    x0 = c.Rect.X - strokePad;
                    y0 = c.Rect.Y - strokePad;
                    x1 = c.Rect.X + c.Rect.Width + strokePad;
                    y1 = c.Rect.Y + c.Rect.Height + strokePad;
                    break;
                default:
                    continue;
            }

            if (!currentTransform.IsIdentity)
            {
                var p0 = Vector2.Transform(new Vector2(x0, y0), currentTransform);
                var p1 = Vector2.Transform(new Vector2(x1, y0), currentTransform);
                var p2 = Vector2.Transform(new Vector2(x1, y1), currentTransform);
                var p3 = Vector2.Transform(new Vector2(x0, y1), currentTransform);
                x0 = MathF.Min(MathF.Min(p0.X, p1.X), MathF.Min(p2.X, p3.X));
                y0 = MathF.Min(MathF.Min(p0.Y, p1.Y), MathF.Min(p2.Y, p3.Y));
                x1 = MathF.Max(MathF.Max(p0.X, p1.X), MathF.Max(p2.X, p3.X));
                y1 = MathF.Max(MathF.Max(p0.Y, p1.Y), MathF.Max(p2.Y, p3.Y));
            }

            if (!hasAny)
            {
                minX = x0; minY = y0; maxX = x1; maxY = y1;
                hasAny = true;
            }
            else
            {
                if (x0 < minX) minX = x0;
                if (y0 < minY) minY = y0;
                if (x1 > maxX) maxX = x1;
                if (y1 > maxY) maxY = y1;
            }
        }

        return hasAny ? new LayoutRect(minX, minY, MathF.Max(0f, maxX - minX), MathF.Max(0f, maxY - minY)) : default;
    }

    private static LayoutRect UnionLayerBounds(in LayoutRect a, in LayoutRect b)
    {
        if (a.Width <= 0f || a.Height <= 0f) return b;
        if (b.Width <= 0f || b.Height <= 0f) return a;
        var minX = MathF.Min(a.X, b.X);
        var minY = MathF.Min(a.Y, b.Y);
        var maxX = MathF.Max(a.X + a.Width, b.X + b.Width);
        var maxY = MathF.Max(a.Y + a.Height, b.Y + b.Height);
        return new LayoutRect(minX, minY, MathF.Max(0f, maxX - minX), MathF.Max(0f, maxY - minY));
    }

    private bool TryGetOrBuildNativeLayer(
        DisplayList rootFrameList,
        uint layerId,
        uint layerVersion,
        ImpellerPaint fillPaint,
        ImpellerPaint strokePaint,
        float scaleX,
        float scaleY,
        out CachedNativeLayer result)
    {
        if (_nativeLayerCache.TryGetValue(layerId, out var cached)
            && cached.Version == layerVersion
            && cached.ScaleX == scaleX
            && cached.ScaleY == scaleY)
        {
            _displayListCacheHits++;
            result = cached;
            return true;
        }

        if (!rootFrameList.TryGetLayer(layerId, out var layerIr) || layerIr is null)
        {
            if (cached.DisplayList is not null)
            {
                result = cached;
                return true;
            }
            result = default;
            return false;
        }

        _displayListCacheMisses++;
        using var layerBuilder = ImpellerDisplayListBuilder.New(null);
        if (layerBuilder is null)
        {
            result = default;
            return false;
        }

        ReplayCommands(rootFrameList, layerIr, layerBuilder, fillPaint, strokePaint, scaleX, scaleY);
        var built = layerBuilder.CreateDisplayListNew();
        if (built is null)
        {
            result = default;
            return false;
        }

        var hasBlurredShadow = DisplayListContainsBlurredShadow(rootFrameList, layerIr, maxDepth: 4);
        var localBounds = ComputeLayerLocalBounds(layerIr);
        if (_nativeLayerCache.TryGetValue(layerId, out var stale))
        {
            stale.DisplayList.Dispose();
        }
        result = new CachedNativeLayer(layerVersion, built, layerIr.CommandCount, hasBlurredShadow, localBounds, scaleX, scaleY);
        _nativeLayerCache[layerId] = result;
        return true;
    }

    private void RetireNativeLayers(DisplayList frameDisplayList)
    {
        var retired = frameDisplayList.RetiredLayerIds;
        for (var i = 0; i < retired.Count; i++)
        {
            if (_nativeLayerCache.Remove(retired[i], out var removed))
            {
                removed.DisplayList.Dispose();
            }
        }
    }

    private void RetireHeadlessLayers(DisplayList frameDisplayList)
    {
        var retired = frameDisplayList.RetiredLayerIds;
        for (var i = 0; i < retired.Count; i++)
        {
            _headlessLayerVersions.Remove(retired[i]);
        }
    }

    private bool TryDrawAndPresent(ImpellerDisplayList nativeDisplayList)
    {
        if (_swapchain is null) return false;
        if (_borrowsSharedWin32Context)
        {
            lock (s_sharedWin32VulkanLock)
            {
                if (_swapchain is null) return false;
                using var surface = _swapchain.AcquireNextSurfaceNew();
                if (surface is null) return false;

                var drawn = surface.DrawDisplayList(nativeDisplayList);
                if (drawn == 0) return false;

                return surface.Present() != 0;
            }
        }

        using var ownSurface = _swapchain.AcquireNextSurfaceNew();
        if (ownSurface is null) return false;

        var ownDrawn = ownSurface.DrawDisplayList(nativeDisplayList);
        if (ownDrawn == 0) return false;

        return ownSurface.Present() != 0;
    }

    private ImpellerVulkanSwapchain CreateWin32Swapchain(int physWidth, int physHeight)
    {
        if (_vulkanLoader is null || _context is null || _vkInstance == 0 || _hwnd == 0)
            throw new InvalidOperationException("Vulkan context is not attached to a Win32 window.");

        var rawSurface = _vulkanLoader.CreateWin32Surface(_vkInstance, _hInstance, _hwnd);
        var ownershipTransferred = false;
        try
        {
            ImpellerVulkanSwapchain? swapchain;
            if (_borrowsSharedWin32Context)
            {
                lock (s_sharedWin32VulkanLock)
                {
                    swapchain = _context.VulkanSwapchainCreateNew(rawSurface);
                }
            }
            else
            {
                swapchain = _context.VulkanSwapchainCreateNew(rawSurface);
            }
            if (swapchain is null)
            {
                throw new InvalidOperationException("ImpellerContext.VulkanSwapchainCreateNew returned null.");
            }

            ownershipTransferred = true;
            Volatile.Write(ref _activeWin32VkSurface, unchecked((ulong)(nuint)rawSurface));
            Volatile.Write(ref _swapchainPhysicalWidth, physWidth);
            Volatile.Write(ref _swapchainPhysicalHeight, physHeight);
            lock (_surfaceStateLock)
            {
                Volatile.Write(ref _swapchainNeedsRecreate, false);
            }
            return swapchain;
        }
        finally
        {
            // Only destroy VkSurfaceKHR manually if swapchain creation failed or threw; on success, Impeller takes ownership.
            if (!ownershipTransferred && rawSurface != 0)
            {
                _vulkanLoader.DestroySurface(_vkInstance, rawSurface);
            }
        }
    }

    private void CreateProviderSwapchain(IVulkanSurfaceProvider provider, int physWidth, int physHeight)
    {
        if (_vkInstance == 0 || !IsContextAlive)
        {
            throw new InvalidOperationException("Vulkan context is not active.");
        }

        var rawSurface = provider.CreateVulkanSurface(_vkInstance);
        if (rawSurface == 0)
        {
            throw new InvalidOperationException($"IVulkanSurfaceProvider ({provider.PlatformLabel}) returned a null VkSurfaceKHR.");
        }

        var ownershipTransferred = false;
        try
        {
            if (_testRuntime is not null)
            {
                if (!_testRuntime.TryCreateVulkanSwapchain(_testContextHandle, rawSurface, out var swapHandle) || swapHandle == 0)
                {
                    throw new InvalidOperationException("ImpellerContext.VulkanSwapchainCreateNew returned null.");
                }

                ownershipTransferred = true;
                Volatile.Write(ref _activeProviderVkSurface, unchecked((ulong)(nuint)rawSurface));
                _testSwapchainHandle = swapHandle;
                _swapchainPhysicalWidth = physWidth;
                _swapchainPhysicalHeight = physHeight;
                Volatile.Write(ref _swapchainNeedsRecreate, false);
                return;
            }

            if (_context is null)
            {
                throw new InvalidOperationException("Vulkan ImpellerContext is null.");
            }

            var swapchain = _context.VulkanSwapchainCreateNew(rawSurface);
            if (swapchain is null)
            {
                throw new InvalidOperationException("ImpellerContext.VulkanSwapchainCreateNew returned null.");
            }

            ownershipTransferred = true;
            Volatile.Write(ref _activeProviderVkSurface, unchecked((ulong)(nuint)rawSurface));
            _swapchain = swapchain;
            _swapchainPhysicalWidth = physWidth;
            _swapchainPhysicalHeight = physHeight;
            Volatile.Write(ref _swapchainNeedsRecreate, false);
        }
        finally
        {
            // Only destroy VkSurfaceKHR manually if swapchain creation failed or threw; on success, Impeller takes ownership.
            if (!ownershipTransferred && rawSurface != 0)
            {
                if (_testRuntime is not null)
                {
                    _testRuntime.DestroyVulkanSurfaceOnFailure(provider, _vkInstance, rawSurface);
                }
                else
                {
                    DestroyVulkanSurfaceWithProvider(provider, _vkInstance, rawSurface);
                }
            }
        }
    }

    private void ReleaseOpenGlesCurrentCore()
    {
        _glesProvider?.ReleaseCurrent();
    }

    private static unsafe void DestroyVulkanSurfaceWithProvider(IVulkanSurfaceProvider provider, nint vkInstance, nint vkSurface)
    {
        if (vkInstance == 0 || vkSurface == 0) return;

        ReadOnlySpan<byte> fnName = "vkDestroySurfaceKHR\0"u8;
        nint destroyFnPtr;
        fixed (byte* pName = fnName)
        {
            destroyFnPtr = provider.GetInstanceProcAddr(vkInstance, (nint)pName);
        }

        if (destroyFnPtr == 0) return;

        // VkSurfaceKHR is always a 64-bit Vulkan non-dispatchable handle (uint64_t), even on 32-bit platforms.
        var surfaceHandle = unchecked((ulong)(nuint)vkSurface);
        if (OperatingSystem.IsWindows())
        {
            var destroyFn = (delegate* unmanaged[Stdcall]<nint, ulong, nint, void>)destroyFnPtr;
            destroyFn(vkInstance, surfaceHandle, 0);
        }
        else
        {
            var destroyFn = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)destroyFnPtr;
            destroyFn(vkInstance, surfaceHandle, 0);
        }
    }

    private void ClearSwapchainNeedsRecreateIfVersionMatches(int capturedConfigVersion)
    {
        lock (_surfaceStateLock)
        {
            if (capturedConfigVersion < 0 || _surfaceConfigVersion == capturedConfigVersion)
            {
                Volatile.Write(ref _swapchainNeedsRecreate, false);
            }
        }
    }

    private bool TryRecreateSwapchain(int physWidth, int physHeight, int capturedConfigVersion = -1)
    {
        if (IsDisposed || !IsContextAlive || _vkInstance == 0 || physWidth <= 0 || physHeight <= 0)
            return false;

        var surfaceKind = ActiveSurfaceKind;
        if (surfaceKind == ImpellerSurfaceKind.Vulkan)
        {
            var provider = _activeVulkanProvider;
            if (provider is null) return false;

            ClearLastPresentedDisplayListCore();
            ForgetActiveProviderSurfaceCore();

            if (_testRuntime is not null)
            {
                if (_testSwapchainHandle != 0)
                {
                    _testRuntime.DisposeVulkanSwapchain(_testSwapchainHandle);
                    _testSwapchainHandle = 0;
                }
            }
            else
            {
                _swapchain?.Dispose();
                _swapchain = null;
            }

            _swapchainPhysicalWidth = 0;
            _swapchainPhysicalHeight = 0;

            nint rawProviderSurface = 0;
            try
            {
                rawProviderSurface = provider.CreateVulkanSurface(_vkInstance);
                if (rawProviderSurface == 0) return false;

                if (_testRuntime is not null)
                {
                    if (!_testRuntime.TryCreateVulkanSwapchain(_testContextHandle, rawProviderSurface, out var nextSwap) || nextSwap == 0)
                    {
                        _testRuntime.DestroyVulkanSurfaceOnFailure(provider, _vkInstance, rawProviderSurface);
                        return false;
                    }

                    Volatile.Write(ref _activeProviderVkSurface, unchecked((ulong)(nuint)rawProviderSurface));
                    _testSwapchainHandle = nextSwap;
                    Volatile.Write(ref _swapchainPhysicalWidth, physWidth);
                    Volatile.Write(ref _swapchainPhysicalHeight, physHeight);
                    ClearSwapchainNeedsRecreateIfVersionMatches(capturedConfigVersion);
                    Interlocked.Increment(ref _swapchainRecreateCount);
                    return true;
                }

                if (_context is null)
                {
                    DestroyVulkanSurfaceWithProvider(provider, _vkInstance, rawProviderSurface);
                    return false;
                }

                var nextProviderSwapchain = _context.VulkanSwapchainCreateNew(rawProviderSurface);
                if (nextProviderSwapchain is null)
                {
                    DestroyVulkanSurfaceWithProvider(provider, _vkInstance, rawProviderSurface);
                    return false;
                }

                Volatile.Write(ref _activeProviderVkSurface, unchecked((ulong)(nuint)rawProviderSurface));
                _swapchain = nextProviderSwapchain;
                Volatile.Write(ref _swapchainPhysicalWidth, physWidth);
                Volatile.Write(ref _swapchainPhysicalHeight, physHeight);
                ClearSwapchainNeedsRecreateIfVersionMatches(capturedConfigVersion);
                Interlocked.Increment(ref _swapchainRecreateCount);
                return true;
            }
            catch
            {
                if (rawProviderSurface != 0 && _swapchain is null && _testSwapchainHandle == 0)
                {
                    if (_testRuntime is not null)
                    {
                        _testRuntime.DestroyVulkanSurfaceOnFailure(provider, _vkInstance, rawProviderSurface);
                    }
                    else
                    {
                        DestroyVulkanSurfaceWithProvider(provider, _vkInstance, rawProviderSurface);
                    }
                }
                return false;
            }
        }

        if (_context is null || _vulkanLoader is null || _hwnd == 0)
            return false;

        ClearLastPresentedDisplayListCore();
        ForgetActiveWin32SurfaceCore();

        // Dispose existing swapchain first (Impeller releases the old VkSwapchainKHR and its owned VkSurfaceKHR).
        if (_borrowsSharedWin32Context)
        {
            lock (s_sharedWin32VulkanLock)
            {
                _swapchain?.Dispose();
                _swapchain = null;
            }
        }
        else
        {
            _swapchain?.Dispose();
            _swapchain = null;
        }
        Volatile.Write(ref _swapchainPhysicalWidth, 0);
        Volatile.Write(ref _swapchainPhysicalHeight, 0);

        nint rawSurface = 0;
        try
        {
            rawSurface = _vulkanLoader.CreateWin32Surface(_vkInstance, _hInstance, _hwnd);
            ImpellerVulkanSwapchain? next;
            if (_borrowsSharedWin32Context)
            {
                lock (s_sharedWin32VulkanLock)
                {
                    next = _context.VulkanSwapchainCreateNew(rawSurface);
                }
            }
            else
            {
                next = _context.VulkanSwapchainCreateNew(rawSurface);
            }
            if (next is null)
            {
                _vulkanLoader.DestroySurface(_vkInstance, rawSurface);
                return false;
            }

            _swapchain = next;
            Volatile.Write(ref _activeWin32VkSurface, unchecked((ulong)(nuint)rawSurface));
            Volatile.Write(ref _swapchainPhysicalWidth, physWidth);
            Volatile.Write(ref _swapchainPhysicalHeight, physHeight);
            ClearSwapchainNeedsRecreateIfVersionMatches(capturedConfigVersion);
            Interlocked.Increment(ref _swapchainRecreateCount);
            return true;
        }
        catch
        {
            if (rawSurface != 0 && _swapchain is null)
            {
                _vulkanLoader.DestroySurface(_vkInstance, rawSurface);
            }
            return false;
        }
    }

    private ImpellerParagraph? GetOrCreateParagraph(string text, float fontSize, uint colorRgba, float maxWidth, TextParagraphStyle? style)
    {
        if (_typography is null) return null;

        var layoutWidthPx = Math.Max(1, (int)MathF.Ceiling(maxWidth));
        var hasNewline = text.Contains('\n', StringComparison.Ordinal);

        if (style is null)
        {
            // Fast path: width-independent single-line cache avoids re-shaping every label on every 1px window resize!
            if (!hasNewline)
            {
                var slKey = new SingleLineParagraphKey(text, fontSize, colorRgba);
                if (_nativeSingleLineParagraphCache.TryGetValue(slKey, out var slCached)
                    && layoutWidthPx >= slCached.IntrinsicWidth + 1f)
                {
                    if (slCached.LastUsedFrame != _rasterFrameIndex)
                    {
                        _nativeSingleLineParagraphCache[slKey] = slCached with { LastUsedFrame = _rasterFrameIndex };
                    }
                    return slCached.Paragraph;
                }
            }

            var key = new ParagraphCacheKey(text, fontSize, colorRgba, layoutWidthPx);
            if (_nativeParagraphCache.TryGetValue(key, out var cached))
            {
                if (cached.LastUsedFrame != _rasterFrameIndex)
                {
                    _nativeParagraphCache[key] = cached with { LastUsedFrame = _rasterFrameIndex };
                }
                return cached.Paragraph;
            }

            if (_nativeParagraphCache.Count >= MaxPlainParagraphCacheEntries)
            {
                SweepStalePlainParagraphs(evictIfStillFull: true);
            }

            var paragraph = BuildNativeParagraph(text, fontSize, colorRgba, layoutWidthPx, style: null);
            if (paragraph is not null)
            {
                if (!hasNewline && paragraph.GetLineCount() <= 1u)
                {
                    var intrinsicW = SanitizeNonNegative(paragraph.GetMaxIntrinsicWidth());
                    if (intrinsicW <= layoutWidthPx - 1f)
                    {
                        if (_nativeSingleLineParagraphCache.Count >= MaxPlainParagraphCacheEntries)
                        {
                            SweepStaleSingleLineParagraphs(evictIfStillFull: true);
                        }
                        var slKey = new SingleLineParagraphKey(text, fontSize, colorRgba);
                        if (_nativeSingleLineParagraphCache.TryGetValue(slKey, out var prevSl))
                        {
                            prevSl.Paragraph.Dispose();
                        }
                        _nativeSingleLineParagraphCache[slKey] = new CachedNativeParagraph(paragraph, _rasterFrameIndex, intrinsicW);
                        return paragraph;
                    }
                }
                _nativeParagraphCache[key] = new CachedNativeParagraph(paragraph, _rasterFrameIndex);
            }
            return paragraph;
        }

        // Width-independent single-line fast path for left-aligned styled labels (zero-alloc AlternateLookup on cache hit)
        var richLookup = _nativeRichParagraphCache.GetAlternateLookup<RichParagraphLookupKey>();
        var canUseWidthFreeRich = !hasNewline
            && style.Alignment == TextAlignment.Left
            && style.Spans is not { Count: > 0 };
        if (canUseWidthFreeRich)
        {
            var widthFreeLookup = new RichParagraphLookupKey(text, fontSize, colorRgba, layoutWidthPx: 0, style);
            if (richLookup.TryGetValue(widthFreeLookup, out var cachedWidthFree)
                && layoutWidthPx >= cachedWidthFree.IntrinsicWidth + 1f)
            {
                if (cachedWidthFree.LastUsedFrame != _rasterFrameIndex)
                {
                    richLookup[widthFreeLookup] = cachedWidthFree with { LastUsedFrame = _rasterFrameIndex };
                }
                return cachedWidthFree.Paragraph;
            }
        }

        var exactLookup = new RichParagraphLookupKey(text, fontSize, colorRgba, layoutWidthPx, style);
        if (richLookup.TryGetValue(exactLookup, out var cachedRich))
        {
            if (cachedRich.LastUsedFrame != _rasterFrameIndex)
            {
                richLookup[exactLookup] = cachedRich with { LastUsedFrame = _rasterFrameIndex };
            }
            return cachedRich.Paragraph;
        }

        if (_nativeRichParagraphCache.Count >= MaxRichParagraphCacheEntries)
        {
            SweepStaleRichParagraphs(evictIfStillFull: true);
        }

        var richParagraph = BuildNativeParagraph(text, fontSize, colorRgba, layoutWidthPx, style);
        if (richParagraph is not null)
        {
            if (canUseWidthFreeRich && richParagraph.GetLineCount() <= 1u)
            {
                var intrinsicW = SanitizeNonNegative(richParagraph.GetMaxIntrinsicWidth());
                if (intrinsicW <= layoutWidthPx - 1f)
                {
                    var widthFreeLookup = new RichParagraphLookupKey(text, fontSize, colorRgba, layoutWidthPx: 0, style);
                    if (richLookup.TryGetValue(widthFreeLookup, out var prevRich))
                    {
                        prevRich.Paragraph.Dispose();
                    }
                    richLookup[widthFreeLookup] = new CachedNativeParagraph(richParagraph, _rasterFrameIndex, intrinsicW);
                    return richParagraph;
                }
            }
            richLookup[exactLookup] = new CachedNativeParagraph(richParagraph, _rasterFrameIndex);
        }
        return richParagraph;
    }

    private void SweepStaleNativeParagraphs()
    {
        if (_nativeSingleLineParagraphCache.Count > ParagraphSweepThreshold)
        {
            SweepStaleSingleLineParagraphs(evictIfStillFull: false);
        }
        if (_nativeParagraphCache.Count > ParagraphSweepThreshold)
        {
            SweepStalePlainParagraphs(evictIfStillFull: false);
        }
        if (_nativeRichParagraphCache.Count > ParagraphSweepThreshold)
        {
            SweepStaleRichParagraphs(evictIfStillFull: false);
        }
    }

    private void SweepStaleSingleLineParagraphs(bool evictIfStillFull, long maxFrameAge = StaleParagraphFrameAge)
    {
        _staleSingleLineParagraphKeys.Clear();
        var cutoff = _rasterFrameIndex - maxFrameAge;
        foreach (var pair in _nativeSingleLineParagraphCache)
        {
            if (pair.Value.LastUsedFrame <= cutoff)
            {
                _staleSingleLineParagraphKeys.Add(pair.Key);
            }
        }

        for (var i = 0; i < _staleSingleLineParagraphKeys.Count; i++)
        {
            if (_nativeSingleLineParagraphCache.Remove(_staleSingleLineParagraphKeys[i], out var evicted))
            {
                evicted.Paragraph.Dispose();
            }
        }
        _staleSingleLineParagraphKeys.Clear();

        if (evictIfStillFull && _nativeSingleLineParagraphCache.Count >= MaxPlainParagraphCacheEntries)
        {
            foreach (var pair in _nativeSingleLineParagraphCache)
            {
                if (pair.Value.LastUsedFrame < _rasterFrameIndex)
                {
                    _staleSingleLineParagraphKeys.Add(pair.Key);
                }
            }
            if (_staleSingleLineParagraphKeys.Count > 0)
            {
                for (var i = 0; i < _staleSingleLineParagraphKeys.Count; i++)
                {
                    if (_nativeSingleLineParagraphCache.Remove(_staleSingleLineParagraphKeys[i], out var evicted))
                    {
                        evicted.Paragraph.Dispose();
                    }
                }
                _staleSingleLineParagraphKeys.Clear();
            }
            else if (_nativeSingleLineParagraphCache.Count >= MaxPlainParagraphCacheEntries * 2)
            {
                var evictTarget = _nativeSingleLineParagraphCache.Count / 4;
                foreach (var pair in _nativeSingleLineParagraphCache)
                {
                    _staleSingleLineParagraphKeys.Add(pair.Key);
                    if (_staleSingleLineParagraphKeys.Count >= evictTarget) break;
                }
                for (var i = 0; i < _staleSingleLineParagraphKeys.Count; i++)
                {
                    if (_nativeSingleLineParagraphCache.Remove(_staleSingleLineParagraphKeys[i], out var evicted))
                    {
                        evicted.Paragraph.Dispose();
                    }
                }
                _staleSingleLineParagraphKeys.Clear();
            }
        }
    }

    private void SweepStalePlainParagraphs(bool evictIfStillFull, long maxFrameAge = StaleParagraphFrameAge)
    {
        _stalePlainParagraphKeys.Clear();
        var cutoff = _rasterFrameIndex - maxFrameAge;
        foreach (var pair in _nativeParagraphCache)
        {
            if (pair.Value.LastUsedFrame <= cutoff)
            {
                _stalePlainParagraphKeys.Add(pair.Key);
            }
        }

        for (var i = 0; i < _stalePlainParagraphKeys.Count; i++)
        {
            var k = _stalePlainParagraphKeys[i];
            if (_nativeParagraphCache.Remove(k, out var evicted))
            {
                evicted.Paragraph.Dispose();
            }
        }
        _stalePlainParagraphKeys.Clear();

        if (evictIfStillFull && _nativeParagraphCache.Count >= MaxPlainParagraphCacheEntries)
        {
            foreach (var pair in _nativeParagraphCache)
            {
                if (pair.Value.LastUsedFrame < _rasterFrameIndex)
                {
                    _stalePlainParagraphKeys.Add(pair.Key);
                }
            }
            if (_stalePlainParagraphKeys.Count > 0)
            {
                for (var i = 0; i < _stalePlainParagraphKeys.Count; i++)
                {
                    if (_nativeParagraphCache.Remove(_stalePlainParagraphKeys[i], out var evicted))
                    {
                        evicted.Paragraph.Dispose();
                    }
                }
                _stalePlainParagraphKeys.Clear();
            }
            else if (_nativeParagraphCache.Count >= MaxPlainParagraphCacheEntries * 2)
            {
                var evictTarget = _nativeParagraphCache.Count / 4;
                foreach (var pair in _nativeParagraphCache)
                {
                    _stalePlainParagraphKeys.Add(pair.Key);
                    if (_stalePlainParagraphKeys.Count >= evictTarget) break;
                }
                for (var i = 0; i < _stalePlainParagraphKeys.Count; i++)
                {
                    if (_nativeParagraphCache.Remove(_stalePlainParagraphKeys[i], out var evicted))
                    {
                        evicted.Paragraph.Dispose();
                    }
                }
                _stalePlainParagraphKeys.Clear();
            }
        }
    }

    private void SweepStaleRichParagraphs(bool evictIfStillFull, long maxFrameAge = StaleParagraphFrameAge)
    {
        _staleRichParagraphKeys.Clear();
        var cutoff = _rasterFrameIndex - maxFrameAge;
        foreach (var pair in _nativeRichParagraphCache)
        {
            if (pair.Value.LastUsedFrame <= cutoff)
            {
                _staleRichParagraphKeys.Add(pair.Key);
            }
        }

        for (var i = 0; i < _staleRichParagraphKeys.Count; i++)
        {
            var k = _staleRichParagraphKeys[i];
            if (_nativeRichParagraphCache.Remove(k, out var evicted))
            {
                evicted.Paragraph.Dispose();
            }
        }
        _staleRichParagraphKeys.Clear();

        if (evictIfStillFull && _nativeRichParagraphCache.Count >= MaxRichParagraphCacheEntries)
        {
            foreach (var pair in _nativeRichParagraphCache)
            {
                if (pair.Value.LastUsedFrame < _rasterFrameIndex)
                {
                    _staleRichParagraphKeys.Add(pair.Key);
                }
            }
            if (_staleRichParagraphKeys.Count > 0)
            {
                for (var i = 0; i < _staleRichParagraphKeys.Count; i++)
                {
                    if (_nativeRichParagraphCache.Remove(_staleRichParagraphKeys[i], out var evicted))
                    {
                        evicted.Paragraph.Dispose();
                    }
                }
                _staleRichParagraphKeys.Clear();
            }
            else if (_nativeRichParagraphCache.Count >= MaxRichParagraphCacheEntries * 2)
            {
                var evictTarget = _nativeRichParagraphCache.Count / 4;
                foreach (var pair in _nativeRichParagraphCache)
                {
                    _staleRichParagraphKeys.Add(pair.Key);
                    if (_staleRichParagraphKeys.Count >= evictTarget) break;
                }
                for (var i = 0; i < _staleRichParagraphKeys.Count; i++)
                {
                    if (_nativeRichParagraphCache.Remove(_staleRichParagraphKeys[i], out var evicted))
                    {
                        evicted.Paragraph.Dispose();
                    }
                }
                _staleRichParagraphKeys.Clear();
            }
        }
    }

    /// <summary>
    /// Measures a text request directly against a freshly built native <see cref="ImpellerParagraph"/> (bypassing the metrics cache).
    /// Returns false when native GPU typography is unavailable (headless mode).
    /// </summary>
    public bool TryMeasureParagraphDirect(in TextMeasureRequest request, out TextMetrics metrics)
    {
        if (IsDisposed || Volatile.Read(ref _typography) is null)
        {
            metrics = default;
            return false;
        }

        var style = request.FontWeight != 400
            || request.FontStyle != CssFontStyle.Normal
            || request.LineHeight > 0f
            || !string.IsNullOrEmpty(request.FontFamily)
            || request.LetterSpacing != 0f
            || request.WordBreak != CssWordBreak.Normal
            || request.OverflowWrap != CssOverflowWrap.Normal
            ? new TextParagraphStyle
            {
                FontWeight = request.FontWeight,
                FontStyle = request.FontStyle == CssFontStyle.Italic ? TextFontStyle.Italic : TextFontStyle.Normal,
                LineHeight = request.LineHeight,
                FontFamily = request.FontFamily,
                LetterSpacing = request.LetterSpacing,
                WordBreak = request.WordBreak,
                OverflowWrap = request.OverflowWrap
            }
            : null;

        if (!TryMeasureRichParagraphDirect(request.Text, request.FontSize, request.MaxWidth, style, out var rich))
        {
            metrics = default;
            return false;
        }

        metrics = new TextMetrics(
            Width: rich.Width,
            Height: rich.Height,
            AlphabeticBaseline: rich.AlphabeticBaseline,
            LineCount: rich.LineCount,
            MinIntrinsicWidth: rich.MinIntrinsicWidth,
            MaxIntrinsicWidth: rich.MaxIntrinsicWidth);
        return true;
    }

    /// <summary>
    /// Measures a styled or multi-span paragraph directly against a native <see cref="ImpellerParagraph"/>.
    /// Returns false when native GPU typography is unavailable (headless mode).
    /// </summary>
    public bool TryMeasureRichParagraphDirect(
        string? plainText,
        float defaultFontSize,
        float maxWidth,
        TextParagraphStyle? style,
        out RichTextMetrics metrics)
    {
        if (IsDisposed || Volatile.Read(ref _typography) is null)
        {
            metrics = default;
            return false;
        }

        var fontSize = defaultFontSize > 0f ? defaultFontSize : 14f;
        var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
        var layoutWidth = hasConstraint ? maxWidth : UnconstrainedParagraphWidth;
        var hasSpans = style?.Spans is { Count: > 0 };
        var effectivePlain = hasSpans ? TextParagraphStyle.ConcatenateSpans(style!.Spans!) : (plainText ?? string.Empty);
        var isEmpty = effectivePlain.Length == 0;
        if (!isEmpty && !hasSpans && style is { LetterSpacing: not 0f })
        {
            return TryMeasureLetterSpacedParagraphDirect(effectivePlain, fontSize, layoutWidth, hasConstraint, style, out metrics);
        }

        var measureText = isEmpty ? " " : effectivePlain;
        var measureStyle = isEmpty ? style?.WithSpans([]) : style;

        using var paragraph = BuildNativeParagraph(
            measureText,
            fontSize,
            colorRgba: 0xFF000000u,
            layoutWidth,
            measureStyle);

        if (paragraph is null)
        {
            metrics = default;
            return false;
        }

        var rawHeight = SanitizeNonNegative(paragraph.GetHeight());
        var rawAlphaBaseline = SanitizeNonNegative(paragraph.GetAlphabeticBaseline());
        var rawIdeoBaseline = SanitizeNonNegative(paragraph.GetIdeographicBaseline());

        if (isEmpty)
        {
            metrics = new RichTextMetrics(
                Width: 0f,
                Height: rawHeight > 0f ? rawHeight : fontSize * 1.4f,
                AlphabeticBaseline: rawAlphaBaseline > 0f ? rawAlphaBaseline : fontSize * 0.8f,
                IdeographicBaseline: rawIdeoBaseline > 0f ? rawIdeoBaseline : fontSize * 0.95f,
                LineCount: 1,
                MinIntrinsicWidth: 0f,
                MaxIntrinsicWidth: 0f,
                DidExceedMaxLines: false);
            return true;
        }

        var rawWidth = SanitizeNonNegative(paragraph.GetLongestLineWidth());
        var minIntrinsic = SanitizeNonNegative(paragraph.GetMinIntrinsicWidth());
        var maxIntrinsic = SanitizeNonNegative(paragraph.GetMaxIntrinsicWidth());
        var lineCount = Math.Max(1, (int)paragraph.GetLineCount());
        var didExceed = false;
        if (style is { MaxLines: > 0 } && lineCount > 0)
        {
            using var lineMetrics = paragraph.GetLineMetrics();
            if (lineMetrics is not null)
            {
                // ImpellerLineMetrics.GetCodeUnitEndIndex returns UTF-8 byte offsets; compare against UTF-8 byte length.
                var trimmedUtf8Bytes = Encoding.UTF8.GetByteCount(effectivePlain.AsSpan().TrimEnd());
                var lastEnd = lineMetrics.GetCodeUnitEndIndex((ulong)(lineCount - 1));
                didExceed = lastEnd < (ulong)trimmedUtf8Bytes;
            }
        }

        metrics = new RichTextMetrics(
            Width: hasConstraint ? MathF.Min(layoutWidth, rawWidth) : rawWidth,
            Height: rawHeight,
            AlphabeticBaseline: rawAlphaBaseline,
            IdeographicBaseline: rawIdeoBaseline > 0f ? rawIdeoBaseline : rawAlphaBaseline,
            LineCount: lineCount,
            MinIntrinsicWidth: minIntrinsic,
            MaxIntrinsicWidth: maxIntrinsic,
            DidExceedMaxLines: didExceed);
        return true;
    }

    /// <summary>Measures a styled or multi-span paragraph via native NImpeller when active, falling back cleanly to headless estimation.</summary>
    public RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (!IsDisposed && Volatile.Read(ref _typography) is not null)
        {
            var fontSize = defaultFontSize > 0f ? defaultFontSize : 14f;
            var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
            var widthBucket = hasConstraint ? Math.Max(1, (int)MathF.Ceiling(maxWidth * 4f)) : -1;
            var lookupStyle = style ?? TextParagraphStyle.Default;
            var lookup = new RichParagraphLookupKey(plainText ?? string.Empty, fontSize, 0u, widthBucket, lookupStyle);

            lock (_metricsCacheLock)
            {
                if (_richTextMetricsCache.GetAlternateLookup<RichParagraphLookupKey>().TryGetValue(lookup, out var cached))
                {
                    return cached;
                }
            }

            EnsureFontsLoadedForParagraph(plainText, style);

            if (TryMeasureRichParagraphDirect(plainText, defaultFontSize, maxWidth, style, out var nativeMetrics))
            {
                lock (_metricsCacheLock)
                {
                    if (_richTextMetricsCache.Count >= MaxTextMetricsCacheEntries)
                    {
                        _richTextMetricsCache.Clear();
                    }
                    _richTextMetricsCache.GetAlternateLookup<RichParagraphLookupKey>()[lookup] = nativeMetrics;
                }
                return nativeMetrics;
            }
        }
        else
        {
            EnsureFontsLoadedForParagraph(plainText, style);
        }

        return TextBaselineAligner.EstimateRichText(plainText, defaultFontSize, maxWidth, style, EstimatedTextMeasurer.Instance);
    }

    /// <summary>Computes exact caret coordinates relative to the rendered paragraph origin using native NImpeller line metrics when active.</summary>
    public TextCaretGeometry MeasureCaret(string text, int utf16CaretIndex, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (IsDisposed || Volatile.Read(ref _typography) is null)
        {
            return EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style, _textMeasurer);
        }

        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var family = style?.FontFamily;
        var align = style?.Alignment ?? TextAlignment.Left;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
        var overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;
        var cssFontStyle = style?.FontStyle == TextFontStyle.Italic ? CssFontStyle.Italic : CssFontStyle.Normal;
        var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
        var layoutWidth = hasConstraint ? MathF.Ceiling(maxWidth) : UnconstrainedParagraphWidth;

        if (string.IsNullOrEmpty(text))
        {
            var emptyReq = new TextMeasureRequest(string.Empty, baseSize, float.PositiveInfinity, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
            var emptyMetrics = MeasureTextCached(in emptyReq);
            var lineH = emptyMetrics.Height > 0f ? emptyMetrics.Height : baseSize * 1.4f;
            var emptyX = EstimatedTextCaretMeasurer.ComputeAlignedLineLeft(0f, maxWidth, align);
            return new TextCaretGeometry(emptyX, 0f, lineH, lineH);
        }

        var clamped = Math.Clamp(utf16CaretIndex, 0, text.Length);

        // Single-line unconstrained fast path when there are no newlines and text fits inside maxWidth.
        if (text.IndexOf('\n') < 0)
        {
            var fullW = EstimatedTextCaretMeasurer.MeasureUnwrappedWidth(_textMeasurer, text, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
            if (!hasConstraint || fullW <= layoutWidth)
            {
                var lineReq = new TextMeasureRequest(text, baseSize, layoutWidth, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
                var lineMetricsSingle = MeasureTextCached(in lineReq);
                var lineH = lineMetricsSingle.Height > 0f ? lineMetricsSingle.Height : baseSize * 1.4f;
                var left = EstimatedTextCaretMeasurer.ComputeAlignedLineLeft(fullW, maxWidth, align);
                var offsetX = clamped == 0
                    ? 0f
                    : (clamped == text.Length
                        ? fullW
                        : EstimatedTextCaretMeasurer.MeasureCaretAdvanceInLine(_textMeasurer, text, 0, text.Length, clamped, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle));
                return new TextCaretGeometry(left + offsetX, 0f, lineH, lineH);
            }
        }

        using var paragraph = BuildNativeParagraph(text, baseSize, 0xFF000000u, layoutWidth, style);
        if (paragraph is null)
        {
            return EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style, _textMeasurer);
        }

        var paraHeight = SanitizeNonNegative(paragraph.GetHeight());
        var lineCount = Math.Max(1, (int)paragraph.GetLineCount());
        using var lineMetrics = paragraph.GetLineMetrics();
        if (lineMetrics is null)
        {
            return EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style, _textMeasurer);
        }

        var targetUtf8 = Utf16ToUtf8Offset(text, clamped);
        var totalUtf8 = Encoding.UTF8.GetByteCount(text);

        var accTop = 0f;
        var chosenLine = lineCount - 1;
        var chosenTop = 0f;
        var chosenHeight = baseSize * 1.4f;
        var chosenLeft = 0f;
        var chosenWidth = 0f;
        var chosenStartUtf8 = 0;
        var chosenEndUtf8 = totalUtf8;

        for (var i = 0; i < lineCount; i++)
        {
            var idx = (ulong)i;
            var s = (int)lineMetrics.GetCodeUnitStartIndex(idx);
            var e = (int)lineMetrics.GetCodeUnitEndIndex(idx);
            var eNl = (int)lineMetrics.GetCodeUnitEndIndexIncludingNewline(idx);
            var h = SanitizeNonNegative((float)lineMetrics.GetHeight(idx));
            if (h <= 0f) h = baseSize * 1.4f;
            var left = SanitizeNonNegative((float)lineMetrics.GetLeft(idx));
            var w = SanitizeNonNegative((float)lineMetrics.GetWidth(idx));

            if (targetUtf8 < eNl || (targetUtf8 == e && e < eNl) || i == lineCount - 1)
            {
                chosenLine = i;
                chosenTop = accTop;
                chosenHeight = h;
                chosenLeft = left;
                chosenWidth = w;
                chosenStartUtf8 = s;
                chosenEndUtf8 = e;
                break;
            }
            accTop += h;
        }

        // Trailing newline: if the caret sits right after a trailing '\n' and Impeller did not emit a blank final line.
        if (clamped == text.Length && text[^1] == '\n' && chosenStartUtf8 < totalUtf8)
        {
            var emptyX = EstimatedTextCaretMeasurer.ComputeAlignedLineLeft(0f, maxWidth, align);
            return new TextCaretGeometry(emptyX, chosenTop + chosenHeight, chosenHeight, paraHeight > 0f ? paraHeight : chosenTop + chosenHeight);
        }

        var lineStartUtf16 = Utf8ToUtf16Offset(text, chosenStartUtf8);
        var lineEndUtf16 = Utf8ToUtf16Offset(text, chosenEndUtf8);
        float caretX;
        if (clamped <= lineStartUtf16)
        {
            caretX = chosenLeft;
        }
        else if (clamped >= lineEndUtf16 && (clamped == 0 || !char.IsWhiteSpace(text[clamped - 1])))
        {
            caretX = chosenLeft + chosenWidth;
        }
        else
        {
            var prefixX = EstimatedTextCaretMeasurer.MeasureCaretAdvanceInLine(
                _textMeasurer,
                text,
                lineStartUtf16,
                lineEndUtf16,
                clamped,
                baseSize,
                baseWeight,
                baseLineHeight,
                family,
                letterSpacing,
                wordBreak,
                overflowWrap,
                cssFontStyle);
            caretX = chosenLeft + prefixX;
        }

        _ = chosenLine;
        return new TextCaretGeometry(caretX, chosenTop, chosenHeight, paraHeight > 0f ? paraHeight : chosenTop + chosenHeight);
    }

    /// <summary>Computes multi-line selection highlight rectangles relative to the rendered paragraph origin.</summary>
    public int MeasureSelectionRects(string text, int utf16Start, int utf16End, float fontSize, float maxWidth, TextParagraphStyle? style, Span<LayoutRect> destination)
    {
        if (destination.IsEmpty || string.IsNullOrEmpty(text)) return 0;

        if (IsDisposed || Volatile.Read(ref _typography) is null)
        {
            return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, _textMeasurer);
        }

        var start = Math.Clamp(Math.Min(utf16Start, utf16End), 0, text.Length);
        var end = Math.Clamp(Math.Max(utf16Start, utf16End), start, text.Length);
        if (end <= start) return 0;

        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var family = style?.FontFamily;
        var align = style?.Alignment ?? TextAlignment.Left;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
        var overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;
        var cssFontStyle = style?.FontStyle == TextFontStyle.Italic ? CssFontStyle.Italic : CssFontStyle.Normal;
        var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
        var layoutWidth = hasConstraint ? MathF.Ceiling(maxWidth) : UnconstrainedParagraphWidth;

        if (text.IndexOf('\n') < 0)
        {
            var fullW = EstimatedTextCaretMeasurer.MeasureUnwrappedWidth(_textMeasurer, text, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
            if (!hasConstraint || fullW <= layoutWidth)
            {
                var lineReq = new TextMeasureRequest(text, baseSize, layoutWidth, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
                var lineM = MeasureTextCached(in lineReq);
                var lineH = lineM.Height > 0f ? lineM.Height : baseSize * 1.4f;
                var left = EstimatedTextCaretMeasurer.ComputeAlignedLineLeft(fullW, maxWidth, align);
                var x0 = start == 0 ? 0f : EstimatedTextCaretMeasurer.MeasureCaretAdvanceInLine(_textMeasurer, text, 0, text.Length, start, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
                var x1 = end == text.Length ? fullW : EstimatedTextCaretMeasurer.MeasureCaretAdvanceInLine(_textMeasurer, text, 0, text.Length, end, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
                destination[0] = new LayoutRect(left + x0, 0f, MathF.Max(1f, x1 - x0), lineH);
                return 1;
            }
        }

        using var paragraph = BuildNativeParagraph(text, baseSize, 0xFF000000u, layoutWidth, style);
        if (paragraph is null)
        {
            return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, _textMeasurer);
        }

        var lineCount = Math.Max(1, (int)paragraph.GetLineCount());
        using var lineMetrics = paragraph.GetLineMetrics();
        if (lineMetrics is null)
        {
            return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, _textMeasurer);
        }

        var written = 0;
        var accTop = 0f;
        for (var i = 0; i < lineCount && written < destination.Length; i++)
        {
            var idx = (ulong)i;
            var s16 = Utf8ToUtf16Offset(text, (int)lineMetrics.GetCodeUnitStartIndex(idx));
            var e16 = Utf8ToUtf16Offset(text, (int)lineMetrics.GetCodeUnitEndIndex(idx));
            var eNl16 = Utf8ToUtf16Offset(text, (int)lineMetrics.GetCodeUnitEndIndexIncludingNewline(idx));
            var h = SanitizeNonNegative((float)lineMetrics.GetHeight(idx));
            if (h <= 0f) h = baseSize * 1.4f;
            var left = SanitizeNonNegative((float)lineMetrics.GetLeft(idx));
            var w = SanitizeNonNegative((float)lineMetrics.GetWidth(idx));

            if (end <= s16) break;
            if (start < eNl16 || (i == lineCount - 1 && start < e16))
            {
                var segStart = Math.Max(start, s16);
                var segEnd = Math.Min(end, e16);
                var x0 = segStart <= s16
                    ? 0f
                    : EstimatedTextCaretMeasurer.MeasureCaretAdvanceInLine(_textMeasurer, text, s16, e16, segStart, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
                var x1 = segEnd >= e16 && (segEnd == 0 || !char.IsWhiteSpace(text[segEnd - 1]))
                    ? w
                    : EstimatedTextCaretMeasurer.MeasureCaretAdvanceInLine(_textMeasurer, text, s16, e16, segEnd, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, cssFontStyle);
                var rectW = MathF.Max(end > e16 ? baseSize * 0.35f : 1f, x1 - x0);
                destination[written++] = new LayoutRect(left + x0, accTop, rectW, h);
            }

            accTop += h;
        }

        return written;
    }

    /// <summary>Maps paragraph-local pointer coordinates to the closest grapheme-aligned UTF-16 caret offset.</summary>
    public int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        if (IsDisposed || Volatile.Read(ref _typography) is null)
        {
            return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style, _textMeasurer);
        }

        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var family = style?.FontFamily;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
        var overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;
        var cssFontStyle = style?.FontStyle == TextFontStyle.Italic ? CssFontStyle.Italic : CssFontStyle.Normal;
        var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
        var layoutWidth = hasConstraint ? MathF.Ceiling(maxWidth) : UnconstrainedParagraphWidth;

        using var paragraph = BuildNativeParagraph(text, baseSize, 0xFF000000u, layoutWidth, style);
        if (paragraph is null)
        {
            return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style, _textMeasurer);
        }

        var lineCount = Math.Max(1, (int)paragraph.GetLineCount());
        using var lineMetrics = paragraph.GetLineMetrics();
        if (lineMetrics is null)
        {
            return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style, _textMeasurer);
        }

        var accTop = 0f;
        var chosenStart16 = 0;
        var chosenEnd16 = text.Length;
        var chosenLeft = 0f;
        var chosenWidth = 0f;
        for (var i = 0; i < lineCount; i++)
        {
            var idx = (ulong)i;
            var h = SanitizeNonNegative((float)lineMetrics.GetHeight(idx));
            if (h <= 0f) h = baseSize * 1.4f;
            if (y < accTop + h || i == lineCount - 1)
            {
                chosenStart16 = Utf8ToUtf16Offset(text, (int)lineMetrics.GetCodeUnitStartIndex(idx));
                chosenEnd16 = Utf8ToUtf16Offset(text, (int)lineMetrics.GetCodeUnitEndIndex(idx));
                chosenLeft = SanitizeNonNegative((float)lineMetrics.GetLeft(idx));
                chosenWidth = SanitizeNonNegative((float)lineMetrics.GetWidth(idx));
                break;
            }
            accTop += h;
        }

        return EstimatedTextCaretMeasurer.HitTestLineCaretIndex(
            _textMeasurer,
            text,
            chosenStart16,
            chosenEnd16,
            chosenWidth,
            x - chosenLeft,
            baseSize,
            baseWeight,
            baseLineHeight,
            family,
            letterSpacing,
            wordBreak,
            overflowWrap,
            cssFontStyle);
    }

    private static int Utf16ToUtf8Offset(string text, int utf16Index)
    {
        var clamped = Math.Clamp(utf16Index, 0, text.Length);
        return clamped == 0 ? 0 : Encoding.UTF8.GetByteCount(text.AsSpan(0, clamped));
    }

    private static int Utf8ToUtf16Offset(string text, int utf8ByteOffset)
    {
        if (utf8ByteOffset <= 0 || text.Length == 0) return 0;

        var bytes = 0;
        var i = 0;
        while (i < text.Length)
        {
            if (bytes >= utf8ByteOffset) return i;
            var c = text[i];
            if (c <= 0x7F)
            {
                bytes += 1;
                i += 1;
            }
            else if (c <= 0x7FF)
            {
                bytes += 2;
                i += 1;
            }
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                bytes += 4;
                i += 2;
            }
            else
            {
                bytes += 3;
                i += 1;
            }
        }
        return text.Length;
    }

    private IReadOnlyList<string> ResolveFallbackChain(
        string? requestedFamily,
        IReadOnlyList<string>? explicitFallbackChain,
        List<string> scratch)
    {
        var defaultChain = _fontRegistry.Options.DefaultFallbackChain;
        if (string.IsNullOrWhiteSpace(requestedFamily)
            && (explicitFallbackChain is null || explicitFallbackChain.Count == 0)
            && defaultChain.Count > 0)
        {
            return defaultChain;
        }

        FontFallbackResolver.BuildFallbackChain(
            requestedFamily,
            explicitFallbackChain,
            defaultChain,
            scratch,
            _primaryFontFamily);
        return scratch;
    }

    internal TextMetrics MeasureTextCached(in TextMeasureRequest request)
    {
        var liveTypography = !IsDisposed && Volatile.Read(ref _typography) is not null;
        MeasureCacheKey key = default;
        if (liveTypography)
        {
            var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
            var hasConstraint = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
            var widthBucket = hasConstraint ? Math.Max(1, (int)MathF.Ceiling(request.MaxWidth * 4f)) : -1;
            var family = string.IsNullOrEmpty(request.FontFamily) ? _primaryFontFamily : request.FontFamily;
            key = new MeasureCacheKey(
                request.Text ?? string.Empty,
                fontSize,
                request.FontWeight,
                request.LineHeight,
                family,
                widthBucket,
                request.LetterSpacing,
                request.WordBreak,
                request.OverflowWrap,
                request.FontStyle);

            lock (_metricsCacheLock)
            {
                if (_textMetricsCache.TryGetValue(key, out var cached))
                {
                    return cached;
                }
            }
        }

        if (_fontRegistry.DeferredFontCount > 0)
        {
            bool loaded;
            var defaultChain = _fontRegistry.Options.DefaultFallbackChain;
            if (string.IsNullOrWhiteSpace(request.FontFamily) && defaultChain.Count > 0)
            {
                loaded = _fontRegistry.EnsureFontsLoadedFor(request.Text.AsSpan(), defaultChain);
            }
            else
            {
                lock (_metricsCacheLock)
                {
                    var chain = ResolveFallbackChain(request.FontFamily, explicitFallbackChain: null, _measureFallbackScratch);
                    loaded = _fontRegistry.EnsureFontsLoadedFor(request.Text.AsSpan(), chain);
                }
            }
            if (loaded)
            {
                ClearTypographyCaches();
            }
        }

        if (!liveTypography || IsDisposed || Volatile.Read(ref _typography) is null)
        {
            return EstimatedTextMeasurer.Instance.Measure(in request);
        }

        if (TryMeasureParagraphDirect(in request, out var measured))
        {
            lock (_metricsCacheLock)
            {
                if (_textMetricsCache.Count >= MaxTextMetricsCacheEntries)
                {
                    _textMetricsCache.Clear();
                }
                _textMetricsCache[key] = measured;
            }
            return measured;
        }

        return EstimatedTextMeasurer.Instance.Measure(in request);
    }

    private void EnsureFontsLoadedForParagraph(string? plainText, TextParagraphStyle? style)
    {
        if (_fontRegistry.DeferredFontCount == 0) return;

        lock (ImpellerFontRegistry.NativeTypographyLock)
        {
            var baseChain = ResolveFallbackChain(style?.FontFamily, style?.FontFallbackChain, _typoFallbackScratch);
            EnsureFontsLoadedForParagraphLocked(plainText, style, baseChain);
        }
    }

    private void EnsureFontsLoadedForParagraphLocked(string? plainText, TextParagraphStyle? style, IReadOnlyList<string> baseChain)
    {
        if (_fontRegistry.DeferredFontCount == 0) return;

        var loadedAny = false;
        if (style?.Spans is { Count: > 0 } spans)
        {
            for (var i = 0; i < spans.Count; i++)
            {
                var span = spans[i];
                var spanChain = !string.IsNullOrWhiteSpace(span.FontFamily)
                    ? ResolveFallbackChain(span.FontFamily, style.FontFallbackChain, _typoSpanFallbackScratch)
                    : baseChain;
                if (_fontRegistry.EnsureFontsLoadedFor(span.Text.AsSpan(), spanChain))
                {
                    loadedAny = true;
                }
            }
        }
        else if (!string.IsNullOrEmpty(plainText))
        {
            loadedAny = _fontRegistry.EnsureFontsLoadedFor(plainText.AsSpan(), baseChain);
        }

        if (loadedAny)
        {
            ClearTypographyCaches();
        }
    }

    private ImpellerParagraph? BuildNativeParagraph(
        string text,
        float fontSize,
        uint colorRgba,
        float layoutWidth,
        TextParagraphStyle? style)
    {
        var typo = Volatile.Read(ref _typography);
        if (typo is null) return null;

        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseFontStyle = style?.FontStyle ?? TextFontStyle.Normal;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var maxLines = style?.MaxLines ?? 0u;
        var ellipsis = style?.Ellipsis;
        var alignment = style?.Alignment ?? TextAlignment.Left;
        var baseDecorations = style?.Decorations ?? TextDecorations.None;
        var baseDecorationColor = style is { DecorationColorRgba: not 0 } ? style.DecorationColorRgba : colorRgba;

        // Synchronize process-shared ImpellerTypographyContext and reusable scratch objects across UI thread (layout
        // measurement) and Raster thread (drawing).
        lock (ImpellerFontRegistry.NativeTypographyLock)
        {
            var defaultChain = ResolveFallbackChain(style?.FontFamily, style?.FontFallbackChain, _typoFallbackScratch);
            EnsureFontsLoadedForParagraphLocked(text, style, defaultChain);

            var rootFamily = FontFallbackResolver.ResolveFamilyForScript(
                defaultChain,
                FontScriptCoverage.Latin,
                _fontRegistry.GetFamilyCoverage,
                _primaryFontFamily);

            var fgPaint = EnsureRasterPaint(ref _typoFgPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
            using var rootStyle = ImpellerParagraphStyle.New();
            using var pb = typo.ParagraphBuilderNew();
            if (fgPaint is null || rootStyle is null || pb is null) return null;

            fgPaint.SetColor(ToImpellerColor(colorRgba));

            rootStyle.SetForeground(fgPaint);
            rootStyle.SetFontFamily(_fontRegistry.ResolveNativeFontFamilyLocked(rootFamily));
            rootStyle.SetFontSize(baseSize);
            rootStyle.SetFontWeight(ToImpellerFontWeight(baseWeight));
            rootStyle.SetFontStyle(ToImpellerFontStyle(baseFontStyle));
            if (baseLineHeight > 0f)
            {
                rootStyle.SetHeight(baseLineHeight);
            }
            if (maxLines > 0)
            {
                rootStyle.SetMaxLines(maxLines);
            }
            if (!string.IsNullOrEmpty(ellipsis))
            {
                rootStyle.SetEllipsis(ellipsis);
            }
            if (baseDecorations != TextDecorations.None)
            {
                rootStyle.SetTextDecoration(ToImpellerDecoration(baseDecorations, baseDecorationColor));
            }
            rootStyle.SetTextAlignment(ToImpellerTextAlignment(alignment));
            rootStyle.SetTextDirection(ImpellerTextDirection.kImpellerTextDirectionLTR);

            pb.PushStyle(rootStyle);

            var wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
            var overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;

            if (style?.Spans is { Count: > 0 } spans)
            {
                for (var i = 0; i < spans.Count; i++)
                {
                    var span = spans[i];
                    if (string.IsNullOrEmpty(span.Text)) continue;

                    var runColor = span.ColorRgba != 0u ? span.ColorRgba : colorRgba;
                    var runSize = span.FontSize > 0f ? span.FontSize : baseSize;
                    var runWeight = span.FontWeight > 0 ? span.FontWeight : baseWeight;
                    var runFontStyle = span.FontStyle != TextFontStyle.Normal ? span.FontStyle : baseFontStyle;
                    var runLineHeight = span.LineHeight > 0f ? span.LineHeight : baseLineHeight;
                    var runDeco = span.Decorations != TextDecorations.None ? span.Decorations : baseDecorations;
                    var runDecoColor = span.DecorationColorRgba != 0u
                        ? span.DecorationColorRgba
                        : (span.Decorations != TextDecorations.None ? runColor : baseDecorationColor);
                    var runChain = !string.IsNullOrWhiteSpace(span.FontFamily)
                        ? ResolveFallbackChain(span.FontFamily, style.FontFallbackChain, _typoSpanFallbackScratch)
                        : defaultChain;

                    AppendScriptSegmentedRun(
                        pb,
                        ShapeTextForWordBreak(span.Text, wordBreak, overflowWrap),
                        runChain,
                        rootFamily,
                        runColor,
                        span.BackgroundRgba,
                        runSize,
                        runWeight,
                        runFontStyle,
                        runLineHeight,
                        runDeco,
                        runDecoColor,
                        alignment,
                        forcePushStyle: true);
                }
            }
            else if (!string.IsNullOrEmpty(text))
            {
                AppendScriptSegmentedRun(
                    pb,
                    ShapeTextForWordBreak(text, wordBreak, overflowWrap),
                    defaultChain,
                    rootFamily,
                    colorRgba,
                    backgroundRgba: 0u,
                    baseSize,
                    baseWeight,
                    baseFontStyle,
                    baseLineHeight,
                    baseDecorations,
                    baseDecorationColor,
                    alignment,
                    forcePushStyle: false);
            }

            pb.PopStyle();
            return pb.BuildParagraphNew(layoutWidth);
        }
    }

    private void AppendScriptSegmentedRun(
        ImpellerParagraphBuilder pb,
        string text,
        IReadOnlyList<string> fallbackChain,
        string rootFamily,
        uint colorRgba,
        uint backgroundRgba,
        float fontSize,
        int fontWeight,
        TextFontStyle fontStyle,
        float lineHeight,
        TextDecorations decorations,
        uint decorationColorRgba,
        TextAlignment alignment,
        bool forcePushStyle)
    {
        _scriptRunScratch.Clear();
        FontFallbackResolver.SegmentTextByScript(
            text.AsSpan(),
            fallbackChain,
            _fontRegistry.GetFamilyCoverage,
            _scriptRunScratch,
            rootFamily);

        for (var i = 0; i < _scriptRunScratch.Count; i++)
        {
            var seg = _scriptRunScratch[i];
            var slice = seg.Start == 0 && seg.Length == text.Length
                ? text
                : text.Substring(seg.Start, seg.Length);

            if (!forcePushStyle && string.Equals(seg.FontFamily, rootFamily, StringComparison.OrdinalIgnoreCase))
            {
                pb.AddText(slice);
                continue;
            }

            var runFg = EnsureRasterPaint(ref _typoRunFgPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
            using var runStyle = ImpellerParagraphStyle.New();
            if (runFg is null || runStyle is null)
            {
                pb.AddText(slice);
                continue;
            }

            runFg.SetColor(ToImpellerColor(colorRgba));
            runStyle.SetForeground(runFg);

            if ((backgroundRgba >> 24) != 0)
            {
                var runBg = EnsureRasterPaint(ref _typoRunBgPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
                if (runBg is not null)
                {
                    runBg.SetColor(ToImpellerColor(backgroundRgba));
                    runStyle.SetBackground(runBg);
                }
            }

            runStyle.SetFontFamily(_fontRegistry.ResolveNativeFontFamilyLocked(seg.FontFamily));
            runStyle.SetFontSize(fontSize);
            runStyle.SetFontWeight(ToImpellerFontWeight(fontWeight));
            runStyle.SetFontStyle(ToImpellerFontStyle(fontStyle));
            if (lineHeight > 0f)
            {
                runStyle.SetHeight(lineHeight);
            }
            if (decorations != TextDecorations.None)
            {
                runStyle.SetTextDecoration(ToImpellerDecoration(decorations, decorationColorRgba));
            }
            runStyle.SetTextAlignment(ToImpellerTextAlignment(alignment));
            runStyle.SetTextDirection(ImpellerTextDirection.kImpellerTextDirectionLTR);

            pb.PushStyle(runStyle);
            pb.AddText(slice);
            pb.PopStyle();
        }
    }

    private void ClearTypographyCaches()
    {
        lock (_metricsCacheLock)
        {
            _textMetricsCache.Clear();
            _richTextMetricsCache.Clear();
        }

        var raster = Volatile.Read(ref _rasterThread);
        if (raster is null || Environment.CurrentManagedThreadId == raster.ThreadId)
        {
            ClearNativeParagraphCachesCore();
        }
        else
        {
            Volatile.Write(ref _nativeParagraphCachesDirty, 1);
        }
    }

    private void ClearNativeParagraphCachesCore()
    {
        foreach (var entry in _nativeSingleLineParagraphCache.Values) entry.Paragraph.Dispose();
        _nativeSingleLineParagraphCache.Clear();
        foreach (var entry in _nativeParagraphCache.Values) entry.Paragraph.Dispose();
        _nativeParagraphCache.Clear();
        foreach (var entry in _nativeRichParagraphCache.Values) entry.Paragraph.Dispose();
        _nativeRichParagraphCache.Clear();
    }

    private static ImpellerFontWeight ToImpellerFontWeight(int weight) => weight switch
    {
        <= 150 => ImpellerFontWeight.kImpellerFontWeight100,
        <= 250 => ImpellerFontWeight.kImpellerFontWeight200,
        <= 350 => ImpellerFontWeight.kImpellerFontWeight300,
        <= 450 => ImpellerFontWeight.kImpellerFontWeight400,
        <= 550 => ImpellerFontWeight.kImpellerFontWeight500,
        <= 650 => ImpellerFontWeight.kImpellerFontWeight600,
        <= 750 => ImpellerFontWeight.kImpellerFontWeight700,
        <= 850 => ImpellerFontWeight.kImpellerFontWeight800,
        _ => ImpellerFontWeight.kImpellerFontWeight900
    };

    private static ImpellerFontStyle ToImpellerFontStyle(TextFontStyle style)
        => style == TextFontStyle.Italic
            ? ImpellerFontStyle.kImpellerFontStyleItalic
            : ImpellerFontStyle.kImpellerFontStyleNormal;

    private static ImpellerTextAlignment ToImpellerTextAlignment(TextAlignment align) => align switch
    {
        TextAlignment.Center => ImpellerTextAlignment.kImpellerTextAlignmentCenter,
        TextAlignment.Right => ImpellerTextAlignment.kImpellerTextAlignmentRight,
        TextAlignment.Justify => ImpellerTextAlignment.kImpellerTextAlignmentJustify,
        TextAlignment.Start => ImpellerTextAlignment.kImpellerTextAlignmentStart,
        TextAlignment.End => ImpellerTextAlignment.kImpellerTextAlignmentEnd,
        _ => ImpellerTextAlignment.kImpellerTextAlignmentLeft
    };

    private static ImpellerTextDecoration ToImpellerDecoration(TextDecorations decorations, uint colorRgba)
    {
        var typeMask = 0;
        if ((decorations & TextDecorations.Underline) != 0)
            typeMask |= (int)ImpellerTextDecorationType.kImpellerTextDecorationTypeUnderline;
        if ((decorations & TextDecorations.Overline) != 0)
            typeMask |= (int)ImpellerTextDecorationType.kImpellerTextDecorationTypeOverline;
        if ((decorations & TextDecorations.LineThrough) != 0)
            typeMask |= (int)ImpellerTextDecorationType.kImpellerTextDecorationTypeLineThrough;

        return new ImpellerTextDecoration(
            (ImpellerTextDecorationType)typeMask,
            ImpellerTextDecorationStyle.kImpellerTextDecorationStyleSolid,
            ToImpellerColor(colorRgba),
            1.0f);
    }

    private static float SanitizeNonNegative(float value)
        => float.IsFinite(value) && value > 0f ? value : 0f;

    private sealed class ImpellerTextMeasurer(ImpellerRenderBackend backend) : ITextMeasurer
    {
        private readonly ImpellerRenderBackend _backend = backend;

        public bool IsNativeBacked => !_backend.IsDisposed && Volatile.Read(ref _backend._typography) is not null;

        public TextMetrics Measure(in TextMeasureRequest request)
            => _backend.MeasureTextCached(in request);
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;

    private void TrackHeadlessStats(DisplayList rootFrameList, DisplayList currentList)
    {
        var commands = currentList.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawText)
            {
                EnsureFontsLoadedForParagraph(cmd.Text, cmd.TextStyle);
                if (cmd.Text is not null)
                {
                    _headlessParagraphCache.TryAdd($"{cmd.Text}|{cmd.FontSize:F1}", cmd.Text.Length);
                }
            }
            else if (cmd.Kind == DisplayListCommandKind.DrawImage)
            {
                var img = ResolveCommandImage(rootFrameList, in cmd, out var ver);
                if (img is not null)
                {
                    _ = _textureCache.GetOrUpload(context: null, cmd.ImageKey, ver, img, out _);
                }
            }
            else if (cmd.Kind == DisplayListCommandKind.DrawLayer)
            {
                if (_headlessLayerVersions.TryGetValue(cmd.LayerId, out var cachedVersion) && cachedVersion == cmd.LayerVersion)
                {
                    _displayListCacheHits++;
                }
                else
                {
                    _displayListCacheMisses++;
                    _headlessLayerVersions[cmd.LayerId] = cmd.LayerVersion;
                    if (rootFrameList.TryGetLayer(cmd.LayerId, out var layerIr) && layerIr is not null)
                    {
                        TrackHeadlessStats(rootFrameList, layerIr);
                    }
                }
            }
        }
    }

    private void PublishCacheStats()
    {
        var useNativeCaches = IsNativeGpuActive && _testRuntime is null;
        var cachedParagraphs = useNativeCaches
            ? (_nativeSingleLineParagraphCache.Count + _nativeParagraphCache.Count + _nativeRichParagraphCache.Count)
            : _headlessParagraphCache.Count;
        var cachedLayers = useNativeCaches ? _nativeLayerCache.Count : _headlessLayerVersions.Count;
        var cachedDisplayLists = cachedLayers > 0 ? cachedLayers : (SubmittedFrames > 0 ? 1 : 0);
        var cachedTextures = _textureCache.Count;
        var textureBytes = _textureCache.CurrentBytes;
        var snapshot = new GpuCacheStats(
            BackendName: BackendName,
            CachedDisplayLists: cachedDisplayLists,
            CachedParagraphs: cachedParagraphs,
            CachedTextures: cachedTextures,
            EstimatedGpuMemoryBytes: textureBytes + (cachedParagraphs * 4096L) + (cachedLayers * 2048L) + (LastCommandCount * 64L),
            DisplayListCacheHits: Volatile.Read(ref _displayListCacheHits),
            DisplayListCacheMisses: Volatile.Read(ref _displayListCacheMisses),
            TextureCacheBytes: textureBytes,
            TextureCacheMaxBytes: _textureCache.MaxBytes,
            TextureCacheHits: _textureCache.Hits,
            TextureCacheMisses: _textureCache.Misses,
            TextureCacheEvictions: _textureCache.Evictions);

        lock (_statsLock)
        {
            _publishedStats = snapshot;
        }
    }

    public GpuCacheStats GetCacheStats()
    {
        if (!IsDisposed)
        {
            // Drain quietly without consuming any pending raster exception so DevTools HTTP polling never hides faults.
            Volatile.Read(ref _rasterThread)?.WaitForIdleQuiet();
        }

        lock (_statsLock)
        {
            return _publishedStats;
        }
    }

    private static ImpellerColor ToImpellerColor(uint argb)
    {
        var a = (int)((argb >> 24) & 0xFF);
        var r = (int)((argb >> 16) & 0xFF);
        var g = (int)((argb >> 8) & 0xFF);
        var b = (int)(argb & 0xFF);
        return ImpellerColor.FromArgb(a, r, g, b);
    }

    private static ImpellerRect ToImpellerRect(LayoutRect rect)
        => new() { X = rect.X, Y = rect.Y, Width = rect.Width, Height = rect.Height };

    private static ImpellerRoundingRadii ToUniformRadii(float r)
    {
        var pt = new ImpellerPoint { X = r, Y = r };
        return new ImpellerRoundingRadii
        {
            Top_left = pt,
            Top_right = pt,
            Bottom_left = pt,
            Bottom_right = pt
        };
    }

    private static ImpellerRoundingRadii ToEffectiveRadii(float fallbackRadius, CornerRadii corners)
    {
        if (!corners.HasAnyOverride) return ToUniformRadii(fallbackRadius);
        var tl = MathF.Max(0f, corners.ResolveTopLeft(fallbackRadius));
        var tr = MathF.Max(0f, corners.ResolveTopRight(fallbackRadius));
        var br = MathF.Max(0f, corners.ResolveBottomRight(fallbackRadius));
        var bl = MathF.Max(0f, corners.ResolveBottomLeft(fallbackRadius));
        return new ImpellerRoundingRadii
        {
            Top_left = new ImpellerPoint { X = tl, Y = tl },
            Top_right = new ImpellerPoint { X = tr, Y = tr },
            Bottom_right = new ImpellerPoint { X = br, Y = br },
            Bottom_left = new ImpellerPoint { X = bl, Y = bl }
        };
    }

    private void DrawBoxShadowCommand(ImpellerDisplayListBuilder builder, in DisplayListCommand cmd)
    {
        var shadow = cmd.BoxShadow;
        if (!shadow.IsVisible || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        var elemRect = ToImpellerRect(cmd.Rect);
        var elemRadius = MathF.Max(0f, cmd.Radius);
        var elemRadii = ToUniformRadii(elemRadius);
        var blurRadius = MathF.Max(0f, shadow.BlurRadius);
        // W3C CSS Backgrounds & Borders L3 §7.1: Gaussian blur standard deviation sigma = blur-radius / 2.
        var sigma = blurRadius * 0.5f;
        var hasBlur = sigma > 0.001f;

        var shadowPaint = hasBlur
            ? EnsureRasterPaint(ref _rasterShadowBlurPaint, ImpellerDrawStyle.kImpellerDrawStyleFill)
            : EnsureRasterPaint(ref _rasterShadowSolidPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
        if (shadowPaint is null) return;

        shadowPaint.SetColor(ToImpellerColor(shadow.ColorRgba));
        if (hasBlur)
        {
            var maskFilter = GetOrCreateBlurMaskFilter(sigma);
            if (maskFilter is not null)
            {
                shadowPaint.SetMaskFilter(maskFilter);
            }
        }

        if (!shadow.Inset)
        {
            var spread = shadow.SpreadRadius;
            var sw = cmd.Rect.Width + (spread * 2f);
            var sh = cmd.Rect.Height + (spread * 2f);
            if (sw <= 0f || sh <= 0f) return;

            var shadowRect = new ImpellerRect
            {
                X = cmd.Rect.X + shadow.OffsetX - spread,
                Y = cmd.Rect.Y + shadow.OffsetY - spread,
                Width = sw,
                Height = sh
            };
            var shadowRadius = BoxShadowEffect.ComputeSpreadCornerRadius(elemRadius, spread);

            builder.Save();
            if (elemRadius > 0f)
            {
                builder.ClipRoundedRect(elemRect, elemRadii, ImpellerClipOperation.kImpellerClipOperationDifference);
            }
            else
            {
                builder.ClipRect(elemRect, ImpellerClipOperation.kImpellerClipOperationDifference);
            }

            if (shadowRadius > 0f)
            {
                builder.DrawRoundedRect(shadowRect, ToUniformRadii(shadowRadius), shadowPaint);
            }
            else
            {
                builder.DrawRect(shadowRect, shadowPaint);
            }

            builder.Restore();
            return;
        }

        // Inset box-shadow: clip to element interior, then draw blurred inverse ring around the inner cutout hole.
        var insetSpread = shadow.SpreadRadius;
        var holeW = cmd.Rect.Width - (insetSpread * 2f);
        var holeH = cmd.Rect.Height - (insetSpread * 2f);

        builder.Save();
        if (elemRadius > 0f)
        {
            builder.ClipRoundedRect(elemRect, elemRadii, ImpellerClipOperation.kImpellerClipOperationIntersect);
        }
        else
        {
            builder.ClipRect(elemRect, ImpellerClipOperation.kImpellerClipOperationIntersect);
        }

        if (holeW <= 0f || holeH <= 0f)
        {
            // Fully covered inset shadow fills the clipped element solidly without edge blur fade (matching Skia).
            var solidPaint = EnsureRasterPaint(ref _rasterShadowSolidPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
            if (solidPaint is not null)
            {
                solidPaint.SetColor(ToImpellerColor(shadow.ColorRgba));
                builder.DrawRect(elemRect, solidPaint);
            }
            builder.Restore();
            return;
        }

        var holeRect = new ImpellerRect
        {
            X = cmd.Rect.X + shadow.OffsetX + insetSpread,
            Y = cmd.Rect.Y + shadow.OffsetY + insetSpread,
            Width = holeW,
            Height = holeH
        };
        var holeRadius = insetSpread >= 0f
            ? (elemRadius > 0f ? MathF.Max(0f, elemRadius - insetSpread) : 0f)
            : BoxShadowEffect.ComputeSpreadCornerRadius(elemRadius, -insetSpread);

        var pad = MathF.Max(32f, (blurRadius * 3f) + MathF.Abs(shadow.OffsetX) + MathF.Abs(shadow.OffsetY) + MathF.Abs(insetSpread) + 16f);
        var outerLeft = MathF.Min(elemRect.X, holeRect.X) - pad;
        var outerTop = MathF.Min(elemRect.Y, holeRect.Y) - pad;
        var outerRight = MathF.Max(elemRect.X + elemRect.Width, holeRect.X + holeRect.Width) + pad;
        var outerBottom = MathF.Max(elemRect.Y + elemRect.Height, holeRect.Y + holeRect.Height) + pad;
        var outerRect = new ImpellerRect
        {
            X = outerLeft,
            Y = outerTop,
            Width = outerRight - outerLeft,
            Height = outerBottom - outerTop
        };

        builder.DrawRoundedRectDifference(outerRect, ToUniformRadii(0f), holeRect, ToUniformRadii(holeRadius), shadowPaint);
        builder.Restore();
    }

    // Impeller's LinearGradientContents::CanApplyFastGradient() checks ScalarNearlyEqual(start.y, end.y)
    // using kEhCloseEnough (1e-3f), whereas FastLinearGradient() branches on exact (start.y == end.y).
    // Any horizontal gradient with 0 < |ey - sy| <= 1e-3f enters FastLinearGradient() with horizontal_axis=false
    // and generates a sub-pixel-tall vertical strip (0 rasterized pixels). Snapping near-cardinal endpoints to exact
    // equality (with a small margin above 1e-3f) avoids that upstream mismatch with < 1/600 px geometric impact.
    internal const float ImpellerFastGradientAxisSnapEpsilon = 1.5e-3f;

    internal static void NormalizeLinearGradientEndpointsForImpeller(
        ref float sx,
        ref float sy,
        ref float ex,
        ref float ey)
    {
        var absDx = MathF.Abs(ex - sx);
        var absDy = MathF.Abs(ey - sy);

        if (absDx < 0.0005f && absDy < 0.0005f)
        {
            ex = sx;
            ey = sy + 0.002f;
            return;
        }

        if (absDy <= ImpellerFastGradientAxisSnapEpsilon && absDx > ImpellerFastGradientAxisSnapEpsilon)
        {
            var midY = sy + ((ey - sy) * 0.5f);
            sy = midY;
            ey = midY;
            return;
        }

        if (absDx <= ImpellerFastGradientAxisSnapEpsilon && absDy > ImpellerFastGradientAxisSnapEpsilon)
        {
            var midX = sx + ((ex - sx) * 0.5f);
            sx = midX;
            ex = midX;
            return;
        }

        if (absDx <= ImpellerFastGradientAxisSnapEpsilon && absDy <= ImpellerFastGradientAxisSnapEpsilon)
        {
            if (absDx >= absDy)
            {
                var midY = sy + ((ey - sy) * 0.5f);
                sy = midY;
                ey = midY;
            }
            else
            {
                var midX = sx + ((ex - sx) * 0.5f);
                sx = midX;
                ex = midX;
            }
        }
    }

    private void DrawLinearGradientCommand(
        ImpellerDisplayListBuilder builder,
        in DisplayListCommand cmd,
        LinearGradientBrush gradient)
    {
        var stops = gradient.StopsSpan;
        if (stops.Length < 2 || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        gradient.ResolvePoints(cmd.Rect, out var sx, out var sy, out var ex, out var ey);
        NormalizeLinearGradientEndpointsForImpeller(ref sx, ref sy, ref ex, ref ey);

        var count = stops.Length;
        ImpellerColor[]? pooledColors = null;
        float[]? pooledOffsets = null;
        Span<ImpellerColor> colors = count <= 16
            ? stackalloc ImpellerColor[count]
            : (pooledColors = ArrayPool<ImpellerColor>.Shared.Rent(count)).AsSpan(0, count);
        Span<float> offsets = count <= 16
            ? stackalloc float[count]
            : (pooledOffsets = ArrayPool<float>.Shared.Rent(count)).AsSpan(0, count);

        try
        {
            for (var i = 0; i < count; i++)
            {
                colors[i] = ToImpellerColor(stops[i].ColorRgba);
                offsets[i] = stops[i].Offset;
            }

            using var colorSource = ImpellerColorSource.CreateLinearGradientNew(
                new ImpellerPoint { X = sx, Y = sy },
                new ImpellerPoint { X = ex, Y = ey },
                colors,
                offsets,
                ToImpellerTileMode(gradient.TileMode),
                transformation: null);
            var gradPaint = EnsureRasterPaint(ref _rasterGradPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
            if (colorSource is null || gradPaint is null) return;

            gradPaint.SetColor(ImpellerColor.FromArgb(255, 255, 255, 255));
            gradPaint.SetColorSource(colorSource);

            var rect = ToImpellerRect(cmd.Rect);
            if (cmd.Radius > 0f)
            {
                builder.DrawRoundedRect(rect, ToUniformRadii(cmd.Radius), gradPaint);
            }
            else
            {
                builder.DrawRect(rect, gradPaint);
            }
        }
        finally
        {
            if (pooledColors is not null) ArrayPool<ImpellerColor>.Shared.Return(pooledColors);
            if (pooledOffsets is not null) ArrayPool<float>.Shared.Return(pooledOffsets);
        }
    }

    private void DrawRadialGradientCommand(
        ImpellerDisplayListBuilder builder,
        in DisplayListCommand cmd,
        RadialGradientBrush gradient)
    {
        var stops = gradient.StopsSpan;
        if (stops.Length < 2 || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        gradient.ResolveGeometry(cmd.Rect, out var cx, out var cy, out var radius);

        var count = stops.Length;
        ImpellerColor[]? pooledColors = null;
        float[]? pooledOffsets = null;
        Span<ImpellerColor> colors = count <= 16
            ? stackalloc ImpellerColor[count]
            : (pooledColors = ArrayPool<ImpellerColor>.Shared.Rent(count)).AsSpan(0, count);
        Span<float> offsets = count <= 16
            ? stackalloc float[count]
            : (pooledOffsets = ArrayPool<float>.Shared.Rent(count)).AsSpan(0, count);

        try
        {
            for (var i = 0; i < count; i++)
            {
                colors[i] = ToImpellerColor(stops[i].ColorRgba);
                offsets[i] = stops[i].Offset;
            }

            using var colorSource = ImpellerColorSource.CreateRadialGradientNew(
                new ImpellerPoint { X = cx, Y = cy },
                radius,
                colors,
                offsets,
                ToImpellerTileMode(gradient.TileMode),
                transformation: null);
            var gradPaint = EnsureRasterPaint(ref _rasterGradPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
            if (colorSource is null || gradPaint is null) return;

            gradPaint.SetColor(ImpellerColor.FromArgb(255, 255, 255, 255));
            gradPaint.SetColorSource(colorSource);

            var rect = ToImpellerRect(cmd.Rect);
            if (cmd.Radius > 0f)
            {
                builder.DrawRoundedRect(rect, ToUniformRadii(cmd.Radius), gradPaint);
            }
            else
            {
                builder.DrawRect(rect, gradPaint);
            }
        }
        finally
        {
            if (pooledColors is not null) ArrayPool<ImpellerColor>.Shared.Return(pooledColors);
            if (pooledOffsets is not null) ArrayPool<float>.Shared.Return(pooledOffsets);
        }
    }

    private void DrawImageCommand(DisplayList rootFrameList, ImpellerDisplayListBuilder builder, in DisplayListCommand cmd)
    {
        if (_context is null || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        var image = ResolveCommandImage(rootFrameList, in cmd, out var version);
        ImpellerTexture? texture;
        bool isTransient;
        int imgWidth;
        int imgHeight;

        if (image is not null && image.Width > 0 && image.Height > 0)
        {
            imgWidth = image.Width;
            imgHeight = image.Height;
            var cpuRegistry = rootFrameList.ImageRegistry ?? Volatile.Read(ref _activeImageRegistry);
            if (_borrowsSharedWin32Context)
            {
                lock (s_sharedWin32VulkanLock)
                {
                    texture = _textureCache.GetOrUpload(_context, cmd.ImageKey, version, image, out isTransient, cpuRegistry);
                }
            }
            else
            {
                texture = _textureCache.GetOrUpload(_context, cmd.ImageKey, version, image, out isTransient, cpuRegistry);
            }
        }
        else if (!cmd.ImageKey.IsNone)
        {
            // Fallback to a still-resident GPU texture if CPU ImageSourceRegistry LRU evicted the decoded bytes.
            bool foundResident;
            if (_borrowsSharedWin32Context)
            {
                lock (s_sharedWin32VulkanLock)
                {
                    foundResident = _textureCache.TryGetResident(cmd.ImageKey, out texture, out imgWidth, out imgHeight);
                }
            }
            else
            {
                foundResident = _textureCache.TryGetResident(cmd.ImageKey, out texture, out imgWidth, out imgHeight);
            }
            if (!foundResident) return;
            isTransient = false;
        }
        else
        {
            return;
        }

        if (texture is null || imgWidth <= 0 || imgHeight <= 0) return;

        ImageFitCalculator.ComputeSourceAndDestRects(
            imgWidth,
            imgHeight,
            cmd.Rect,
            cmd.ImageFit,
            out var srcRect,
            out var dstRect);
        if (srcRect.Width <= 0f || srcRect.Height <= 0f || dstRect.Width <= 0f || dstRect.Height <= 0f)
        {
            if (isTransient) texture.Dispose();
            return;
        }

        try
        {
            var imgPaint = EnsureRasterPaint(ref _rasterImgPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
            if (imgPaint is null) return;

            var alpha = (int)MathF.Round(Math.Clamp(cmd.Opacity, 0f, 1f) * 255f);
            imgPaint.SetColor(ImpellerColor.FromArgb(alpha, 255, 255, 255));
            imgPaint.SetBlendMode(ImpellerBlendMode.kImpellerBlendModeSourceOver);

            var sampling = cmd.ImageSampling == ImageSampling.Nearest
                ? ImpellerTextureSampling.kImpellerTextureSamplingNearestNeighbor
                : ImpellerTextureSampling.kImpellerTextureSamplingLinear;

            var clipRadius = MathF.Max(0f, cmd.Radius);
            if (clipRadius > 0f)
            {
                builder.Save();
                builder.ClipRoundedRect(
                    ToImpellerRect(cmd.Rect),
                    ToUniformRadii(clipRadius),
                    ImpellerClipOperation.kImpellerClipOperationIntersect);
            }

            builder.DrawTextureRect(
                texture,
                ToImpellerRect(srcRect),
                ToImpellerRect(dstRect),
                sampling,
                imgPaint);

            if (clipRadius > 0f)
            {
                builder.Restore();
            }
        }
        finally
        {
            if (isTransient)
            {
                texture.Dispose();
            }
        }
    }

    private void DrawPathCommand(ImpellerDisplayListBuilder builder, in DisplayListCommand cmd)
    {
        var layer = cmd.VectorPath;
        var path = layer.Path;
        if (path is null || path.VerbCount == 0) return;
        if (cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f) return;

        var vw = layer.ViewBoxWidth > 0f ? layer.ViewBoxWidth : cmd.Rect.Width;
        var vh = layer.ViewBoxHeight > 0f ? layer.ViewBoxHeight : cmd.Rect.Height;
        if (vw <= 0f || vh <= 0f) return;

        var opacity = Math.Clamp(layer.Opacity * Math.Clamp(cmd.Opacity, 0f, 1f), 0f, 1f);
        if (opacity <= 0.001f) return;

        var fillRgba = ScaleColorAlpha(layer.FillRgba, opacity);
        var strokeRgba = ScaleColorAlpha(layer.StrokeRgba, opacity);
        var hasFill = (fillRgba >> 24) != 0;
        var hasStroke = (strokeRgba >> 24) != 0 && layer.StrokeWidth > 0f;
        if (!hasFill && !hasStroke) return;

        var nativePath = GetOrCreateNativePath(path, layer.FillRule);
        if (nativePath is null) return;

        var sx = cmd.Rect.Width / vw;
        var sy = cmd.Rect.Height / vh;

        builder.Save();
        builder.Translate(cmd.Rect.X, cmd.Rect.Y);
        builder.Scale(sx, sy);
        if (layer.ViewBoxX != 0f || layer.ViewBoxY != 0f)
        {
            builder.Translate(-layer.ViewBoxX, -layer.ViewBoxY);
        }

        if (hasFill)
        {
            var paint = EnsureRasterPaint(ref _rasterPathFillPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
            if (paint is not null)
            {
                paint.SetColor(ToImpellerColor(fillRgba));
                builder.DrawPath(nativePath, paint);
            }
        }

        if (hasStroke)
        {
            var paint = EnsureRasterPaint(ref _rasterPathStrokePaint, ImpellerDrawStyle.kImpellerDrawStyleStroke);
            if (paint is not null)
            {
                paint.SetColor(ToImpellerColor(strokeRgba));
                paint.SetStrokeWidth(layer.StrokeWidth);
                paint.SetStrokeCap(layer.StrokeCap switch
                {
                    VectorStrokeCap.Round => ImpellerStrokeCap.kImpellerStrokeCapRound,
                    VectorStrokeCap.Square => ImpellerStrokeCap.kImpellerStrokeCapSquare,
                    _ => ImpellerStrokeCap.kImpellerStrokeCapButt
                });
                paint.SetStrokeJoin(layer.StrokeJoin switch
                {
                    VectorStrokeJoin.Round => ImpellerStrokeJoin.kImpellerStrokeJoinRound,
                    VectorStrokeJoin.Bevel => ImpellerStrokeJoin.kImpellerStrokeJoinBevel,
                    _ => ImpellerStrokeJoin.kImpellerStrokeJoinMiter
                });
                builder.DrawPath(nativePath, paint);
            }
        }

        builder.Restore();
    }

    private ImpellerPath? GetOrCreateNativePath(VectorPath path, VectorFillRule fillRule)
    {
        var key = (path.PathId, fillRule);
        if (_nativePathCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_nativePathCache.Count >= 1024)
        {
            foreach (var existing in _nativePathCache.Values) existing.Dispose();
            _nativePathCache.Clear();
        }

        using var pb = ImpellerPathBuilder.New();
        if (pb is null) return null;

        var verbs = path.Verbs;
        var pts = path.Points;
        var pi = 0;
        for (var i = 0; i < verbs.Length; i++)
        {
            switch (verbs[i])
            {
                case VectorPathVerb.MoveTo:
                    pb.MoveTo(new ImpellerPoint { X = pts[pi], Y = pts[pi + 1] });
                    pi += 2;
                    break;
                case VectorPathVerb.LineTo:
                    pb.LineTo(new ImpellerPoint { X = pts[pi], Y = pts[pi + 1] });
                    pi += 2;
                    break;
                case VectorPathVerb.QuadTo:
                    pb.QuadraticCurveTo(
                        new ImpellerPoint { X = pts[pi], Y = pts[pi + 1] },
                        new ImpellerPoint { X = pts[pi + 2], Y = pts[pi + 3] });
                    pi += 4;
                    break;
                case VectorPathVerb.CubicTo:
                    pb.CubicCurveTo(
                        new ImpellerPoint { X = pts[pi], Y = pts[pi + 1] },
                        new ImpellerPoint { X = pts[pi + 2], Y = pts[pi + 3] },
                        new ImpellerPoint { X = pts[pi + 4], Y = pts[pi + 5] });
                    pi += 6;
                    break;
                case VectorPathVerb.Close:
                    pb.Close();
                    break;
            }
        }

        var fillType = fillRule == VectorFillRule.EvenOdd
            ? ImpellerFillType.kImpellerFillTypeOdd
            : ImpellerFillType.kImpellerFillTypeNonZero;
        var built = pb.TakePathNew(fillType);
        if (built is not null)
        {
            _nativePathCache[key] = built;
        }
        return built;
    }

    private void DrawBorderRRectCommand(ImpellerDisplayListBuilder builder, ImpellerPaint strokePaint, in DisplayListCommand cmd)
    {
        if (cmd.BorderStyle == CssBorderStyle.None || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        var w = MathF.Max(1f, cmd.StrokeWidth);
        strokePaint.SetColor(ToImpellerColor(cmd.ColorRgba));

        if (cmd.BorderStyle == CssBorderStyle.Solid)
        {
            strokePaint.SetStrokeWidth(w);
            strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapButt);
            builder.DrawRoundedRect(ToImpellerRect(cmd.Rect), ToEffectiveRadii(cmd.Radius, cmd.CornerRadii), strokePaint);
            return;
        }

        if (cmd.BorderStyle == CssBorderStyle.Double)
        {
            var lineW = MathF.Max(1f, w / 3f);
            var outerInset = lineW * 0.5f;
            var innerInset = MathF.Max(outerInset + (lineW * 2f), w - (lineW * 0.5f));
            strokePaint.SetStrokeWidth(lineW);
            strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapButt);
            var outerW = cmd.Rect.Width - (outerInset * 2f);
            var outerH = cmd.Rect.Height - (outerInset * 2f);
            if (outerW > 0.5f && outerH > 0.5f)
            {
                var outerRect = new LayoutRect(cmd.Rect.X + outerInset, cmd.Rect.Y + outerInset, outerW, outerH);
                builder.DrawRoundedRect(ToImpellerRect(outerRect), ToUniformRadii(MathF.Max(0f, cmd.Radius - outerInset)), strokePaint);
            }
            var innerW = cmd.Rect.Width - (innerInset * 2f);
            var innerH = cmd.Rect.Height - (innerInset * 2f);
            if (innerW > 0.5f && innerH > 0.5f)
            {
                var innerRect = new LayoutRect(cmd.Rect.X + innerInset, cmd.Rect.Y + innerInset, innerW, innerH);
                builder.DrawRoundedRect(ToImpellerRect(innerRect), ToUniformRadii(MathF.Max(0f, cmd.Radius - innerInset)), strokePaint);
            }
            return;
        }

        // Dashed or Dotted border
        var isDotted = cmd.BorderStyle == CssBorderStyle.Dotted;
        var onLen = isDotted ? 0.01f : MathF.Max(3f, w * 3f);
        var offLen = isDotted ? MathF.Max(2f, w * 2f) : MathF.Max(2f, w * 2f);
        strokePaint.SetStrokeWidth(w);
        strokePaint.SetStrokeCap(isDotted ? ImpellerStrokeCap.kImpellerStrokeCapRound : ImpellerStrokeCap.kImpellerStrokeCapButt);

        if (cmd.Radius <= 0.5f)
        {
            var r = cmd.Rect;
            builder.DrawDashedLine(new ImpellerPoint { X = r.X, Y = r.Y }, new ImpellerPoint { X = r.Right, Y = r.Y }, onLen, offLen, strokePaint);
            builder.DrawDashedLine(new ImpellerPoint { X = r.Right, Y = r.Y }, new ImpellerPoint { X = r.Right, Y = r.Bottom }, onLen, offLen, strokePaint);
            builder.DrawDashedLine(new ImpellerPoint { X = r.Right, Y = r.Bottom }, new ImpellerPoint { X = r.X, Y = r.Bottom }, onLen, offLen, strokePaint);
            builder.DrawDashedLine(new ImpellerPoint { X = r.X, Y = r.Bottom }, new ImpellerPoint { X = r.X, Y = r.Y }, onLen, offLen, strokePaint);
            strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapButt);
            return;
        }

        var dashedPath = GetOrCreateDashedRRectPath(cmd.Rect.Width, cmd.Rect.Height, cmd.Radius, w, cmd.BorderStyle);
        if (dashedPath is not null)
        {
            builder.Save();
            builder.Translate(cmd.Rect.X, cmd.Rect.Y);
            builder.DrawPath(dashedPath, strokePaint);
            builder.Restore();
        }
        else
        {
            builder.DrawRoundedRect(ToImpellerRect(cmd.Rect), ToUniformRadii(cmd.Radius), strokePaint);
        }
        strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapButt);
    }

    private static void DrawLineCommand(ImpellerDisplayListBuilder builder, ImpellerPaint strokePaint, in DisplayListCommand cmd)
    {
        if (cmd.BorderStyle == CssBorderStyle.None || (cmd.ColorRgba >> 24) == 0)
        {
            return;
        }

        var x1 = cmd.Rect.X;
        var y1 = cmd.Rect.Y;
        var x2 = x1 + cmd.Rect.Width;
        var y2 = y1 + cmd.Rect.Height;
        var w = MathF.Max(1f, cmd.StrokeWidth);
        strokePaint.SetColor(ToImpellerColor(cmd.ColorRgba));

        switch (cmd.BorderStyle)
        {
            case CssBorderStyle.Dashed:
                strokePaint.SetStrokeWidth(w);
                strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapButt);
                builder.DrawDashedLine(
                    new ImpellerPoint { X = x1, Y = y1 },
                    new ImpellerPoint { X = x2, Y = y2 },
                    MathF.Max(3f, w * 3f),
                    MathF.Max(2f, w * 2f),
                    strokePaint);
                break;

            case CssBorderStyle.Dotted:
                strokePaint.SetStrokeWidth(w);
                strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapRound);
                builder.DrawDashedLine(
                    new ImpellerPoint { X = x1, Y = y1 },
                    new ImpellerPoint { X = x2, Y = y2 },
                    0.01f,
                    MathF.Max(2f, w * 2f),
                    strokePaint);
                strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapButt);
                break;

            case CssBorderStyle.Double:
            {
                var lineW = MathF.Max(1f, w / 3f);
                var offset = MathF.Max(lineW, (w - lineW) * 0.5f);
                strokePaint.SetStrokeWidth(lineW);
                strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapButt);
                var dx = x2 - x1;
                var dy = y2 - y1;
                var len = MathF.Sqrt((dx * dx) + (dy * dy));
                if (len > 0.001f)
                {
                    var nx = -dy / len * offset;
                    var ny = dx / len * offset;
                    builder.DrawLine(new ImpellerPoint { X = x1 + nx, Y = y1 + ny }, new ImpellerPoint { X = x2 + nx, Y = y2 + ny }, strokePaint);
                    builder.DrawLine(new ImpellerPoint { X = x1 - nx, Y = y1 - ny }, new ImpellerPoint { X = x2 - nx, Y = y2 - ny }, strokePaint);
                }
                break;
            }

            default:
                strokePaint.SetStrokeWidth(w);
                strokePaint.SetStrokeCap(ImpellerStrokeCap.kImpellerStrokeCapButt);
                builder.DrawLine(new ImpellerPoint { X = x1, Y = y1 }, new ImpellerPoint { X = x2, Y = y2 }, strokePaint);
                break;
        }
    }

    private ImpellerPath? GetOrCreateDashedRRectPath(float width, float height, float radius, float strokeWidth, CssBorderStyle style)
    {
        var wq = Math.Max(1, (int)MathF.Round(width * 2f));
        var hq = Math.Max(1, (int)MathF.Round(height * 2f));
        var rq = Math.Max(0, (int)MathF.Round(radius * 2f));
        var sq = Math.Max(1, (int)MathF.Round(strokeWidth * 4f));
        var key = (wq, hq, rq, sq, (byte)style);
        if (_dashedBorderPathCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_dashedBorderPathCache.Count >= 512)
        {
            foreach (var existing in _dashedBorderPathCache.Values) existing.Dispose();
            _dashedBorderPathCache.Clear();
        }

        using var pb = ImpellerPathBuilder.New();
        if (pb is null) return null;

        var r = MathF.Min(radius, MathF.Min(width, height) * 0.5f);
        var isDotted = style == CssBorderStyle.Dotted;
        var onLen = isDotted ? 0.25f : MathF.Max(3f, strokeWidth * 3f);
        var offLen = MathF.Max(2f, strokeWidth * 2f);
        var period = onLen + offLen;

        // Sample the rounded-rectangle perimeter into 8 segments (4 straights + 4 quarter-circle arcs)
        // and emit dash/dot subpaths along arc length.
        const int arcSteps = 8;
        const int maxPts = 4 + (4 * arcSteps) + 1;
        Span<float> px = stackalloc float[maxPts];
        Span<float> py = stackalloc float[maxPts];
        var count = 0;

        static void AddPoint(Span<float> pxs, Span<float> pys, ref int cnt, float x, float y)
        {
            if (cnt > 0 && MathF.Abs(pxs[cnt - 1] - x) < 0.01f && MathF.Abs(pys[cnt - 1] - y) < 0.01f) return;
            pxs[cnt] = x;
            pys[cnt] = y;
            cnt++;
        }

        static void AddArc(Span<float> pxs, Span<float> pys, ref int cnt, float cx, float cy, float radiusVal, float startAngle, float endAngle)
        {
            for (var s = 0; s <= arcSteps; s++)
            {
                var a = startAngle + ((endAngle - startAngle) * (s / (float)arcSteps));
                AddPoint(pxs, pys, ref cnt, cx + (MathF.Cos(a) * radiusVal), cy + (MathF.Sin(a) * radiusVal));
            }
        }

        AddArc(px, py, ref count, width - r, r, r, -MathF.PI * 0.5f, 0f);
        AddArc(px, py, ref count, width - r, height - r, r, 0f, MathF.PI * 0.5f);
        AddArc(px, py, ref count, r, height - r, r, MathF.PI * 0.5f, MathF.PI);
        AddArc(px, py, ref count, r, r, r, MathF.PI, MathF.PI * 1.5f);
        AddPoint(px, py, ref count, px[0], py[0]);

        var dist = 0f;
        var drawing = false;
        for (var i = 1; i < count; i++)
        {
            var x0 = px[i - 1];
            var y0 = py[i - 1];
            var x1 = px[i];
            var y1 = py[i];
            var dx = x1 - x0;
            var dy = y1 - y0;
            var segLen = MathF.Sqrt((dx * dx) + (dy * dy));
            if (segLen < 0.001f) continue;

            var pos = 0f;
            while (pos < segLen)
            {
                var phase = dist % period;
                var inOn = phase < onLen;
                var rem = inOn ? (onLen - phase) : (period - phase);
                var step = MathF.Min(rem, segLen - pos);
                var t0 = pos / segLen;
                var t1 = (pos + step) / segLen;
                if (inOn)
                {
                    var sx = x0 + (dx * t0);
                    var sy = y0 + (dy * t0);
                    var ex = x0 + (dx * t1);
                    var ey = y0 + (dy * t1);
                    if (!drawing)
                    {
                        pb.MoveTo(new ImpellerPoint { X = sx, Y = sy });
                        drawing = true;
                    }
                    pb.LineTo(new ImpellerPoint { X = ex, Y = ey });
                }
                else
                {
                    drawing = false;
                }
                pos += step;
                dist += step;
            }
        }

        var built = pb.TakePathNew(ImpellerFillType.kImpellerFillTypeNonZero);
        if (built is not null)
        {
            _dashedBorderPathCache[key] = built;
        }
        return built;
    }

    private static uint ScaleColorAlpha(uint argb, float opacity)
    {
        if (opacity >= 0.999f) return argb;
        var a = (uint)MathF.Round(((argb >> 24) & 0xFFu) * Math.Clamp(opacity, 0f, 1f));
        return (a << 24) | (argb & 0x00FF_FFFFu);
    }

    private DecodedImage? ResolveCommandImage(DisplayList rootFrameList, in DisplayListCommand cmd, out uint version)
    {
        if (cmd.Image is not null)
        {
            version = cmd.ImageVersion == 0u ? 1u : cmd.ImageVersion;
            return cmd.Image;
        }

        // Never consult a live ImageSourceRegistry from the dedicated Raster thread:
        // DualThreadPipelined snapshots resolve all key-only DrawImage commands on the submission thread in DisplayList.CopyFrom.
        var raster = Volatile.Read(ref _rasterThread);
        if (raster is not null && Environment.CurrentManagedThreadId == raster.ThreadId)
        {
            version = cmd.ImageVersion;
            return null;
        }

        if (rootFrameList.ImageRegistry is not null
            && rootFrameList.ImageRegistry.TryGet(cmd.ImageKey, out var registered, out var regVersion)
            && registered is not null)
        {
            version = cmd.ImageVersion != 0u ? cmd.ImageVersion : regVersion;
            return registered;
        }

        version = cmd.ImageVersion;
        return null;
    }

    private static ImpellerTileMode ToImpellerTileMode(GradientTileMode tileMode) => tileMode switch
    {
        GradientTileMode.Repeat => ImpellerTileMode.kImpellerTileModeRepeat,
        GradientTileMode.Mirror => ImpellerTileMode.kImpellerTileModeMirror,
        GradientTileMode.Decal => ImpellerTileMode.kImpellerTileModeDecal,
        _ => ImpellerTileMode.kImpellerTileModeClamp
    };

    private static ImpellerClipOperation ToImpellerClipOperation(ClipOperation op)
        => op == ClipOperation.Difference
            ? ImpellerClipOperation.kImpellerClipOperationDifference
            : ImpellerClipOperation.kImpellerClipOperationIntersect;

    private static ImpellerMatrix ToImpellerMatrix(Matrix3x2 m) => new()
    {
        Matrix = new Matrix4x4(
            m.M11, m.M12, 0f, 0f,
            m.M21, m.M22, 0f, 0f,
            0f, 0f, 1f, 0f,
            m.M31, m.M32, 0f, 1f)
    };

    private static ImpellerGraphicsApi DetectDefaultApi()
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            return ImpellerGraphicsApi.Metal;
        return ImpellerGraphicsApi.Vulkan;
    }

    private static ImpellerPaint? EnsureRasterPaint(ref ImpellerPaint? slot, ImpellerDrawStyle drawStyle)
    {
        if (slot is not null) return slot;
        var created = ImpellerPaint.New();
        if (created is not null)
        {
            created.SetDrawStyle(drawStyle);
            slot = created;
        }
        return slot;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DrawTextCommand(
        ImpellerDisplayListBuilder builder,
        in DisplayListCommand cmd,
        int nonAxisTransformDepth,
        float accumTx,
        float accumTy,
        float scaleX,
        float scaleY)
    {
        var hasSpans = cmd.TextStyle?.Spans is { Count: > 0 };
        if (!hasSpans && string.IsNullOrEmpty(cmd.Text))
        {
            return;
        }

        var textStr = cmd.Text ?? string.Empty;
        var layoutWidth = cmd.Rect.Width > 0f ? MathF.Ceiling(cmd.Rect.Width) : UnconstrainedParagraphWidth;
        if (cmd.Rect.Width <= 0f
            && cmd.TextStyle is { Alignment: TextAlignment.Center or TextAlignment.Right }
            && TryMeasureRichParagraphDirect(textStr, cmd.FontSize, float.PositiveInfinity, cmd.TextStyle, out var intrinsic))
        {
            // Avoid positioning text at +50,000/+100,000 off-screen when drawing unconstrained centered/right text.
            layoutWidth = MathF.Max(1f, MathF.Ceiling(intrinsic.Width));
        }

        if (!hasSpans && cmd.TextStyle is { LetterSpacing: not 0f } lsStyle)
        {
            DrawLetterSpacedTextCommand(builder, textStr, cmd.FontSize, cmd.ColorRgba, layoutWidth, cmd.Rect, lsStyle, nonAxisTransformDepth, accumTx, accumTy, scaleX, scaleY);
            return;
        }

        var paragraph = GetOrCreateParagraph(textStr, cmd.FontSize, cmd.ColorRgba, layoutWidth, cmd.TextStyle);
        if (paragraph is null) return;

        var paraHeight = SanitizeNonNegative(paragraph.GetHeight());
        var drawY = cmd.TextStyle is { BaselineAlignment: not TextBaselineAlignment.Top } ts
            ? TextBaselineAligner.ComputeParagraphDrawY(
                cmd.Rect.Y,
                cmd.Rect.Height,
                ts.BaselineAlignment,
                ts.TargetBaselineOffset,
                paraHeight,
                SanitizeNonNegative(paragraph.GetAlphabeticBaseline()),
                SanitizeNonNegative(paragraph.GetIdeographicBaseline()))
            : cmd.Rect.Y;
        var drawX = nonAxisTransformDepth == 0
            ? SnapLogicalToPhysicalPixel(cmd.Rect.X, accumTx, scaleX)
            : cmd.Rect.X;
        var snappedDrawY = nonAxisTransformDepth == 0
            ? SnapLogicalToPhysicalPixel(drawY, accumTy, scaleY)
            : drawY;

        var textShadow = cmd.TextStyle?.TextShadow ?? TextShadowToken.None;
        if (textShadow.HasShadow && (textShadow.Color.Packed >> 24) != 0)
        {
            var shadowStyle = BuildShadowParagraphStyle(cmd.TextStyle, textShadow.Color.Packed);
            var shadowPara = GetOrCreateParagraph(textStr, cmd.FontSize, textShadow.Color.Packed, layoutWidth, shadowStyle);
            if (shadowPara is not null)
            {
                var sx = drawX + textShadow.OffsetX;
                var sy = snappedDrawY + textShadow.OffsetY;
                var sigma = MathF.Max(0f, textShadow.BlurRadius) * 0.5f;
                if (sigma > 0.001f && GetOrCreateBlurImageFilter(sigma) is { } blurImgFilter)
                {
                    var shadowLayerPaint = EnsureRasterPaint(ref _rasterTextShadowLayerPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
                    if (shadowLayerPaint is not null)
                    {
                        var pad = (textShadow.BlurRadius * 2.5f) + 4f;
                        var pw = MathF.Max(cmd.Rect.Width, SanitizeNonNegative(shadowPara.GetLongestLineWidth()));
                        var ph = MathF.Max(paraHeight, SanitizeNonNegative(shadowPara.GetHeight()));
                        var bounds = new ImpellerRect
                        {
                            X = sx - pad,
                            Y = sy - pad,
                            Width = pw + (pad * 2f),
                            Height = ph + (pad * 2f)
                        };
                        shadowLayerPaint.SetColor(ImpellerColor.FromArgb(255, 255, 255, 255));
                        shadowLayerPaint.SetImageFilter(blurImgFilter);
                        builder.SaveLayer(bounds, shadowLayerPaint, null!);
                        builder.DrawParagraph(shadowPara, new ImpellerPoint { X = sx, Y = sy });
                        builder.Restore();
                    }
                    else
                    {
                        builder.DrawParagraph(shadowPara, new ImpellerPoint { X = sx, Y = sy });
                    }
                }
                else
                {
                    builder.DrawParagraph(shadowPara, new ImpellerPoint { X = sx, Y = sy });
                }
            }
        }

        builder.DrawParagraph(paragraph, new ImpellerPoint { X = drawX, Y = snappedDrawY });
    }

    private static TextParagraphStyle? BuildShadowParagraphStyle(TextParagraphStyle? source, uint shadowColorRgba)
    {
        if (source is null) return null;
        if (source.Spans is not { Count: > 0 } spans)
        {
            return source;
        }
        var shadowSpans = new TextSpanRun[spans.Count];
        for (var i = 0; i < spans.Count; i++)
        {
            shadowSpans[i] = spans[i] with { ColorRgba = shadowColorRgba, BackgroundRgba = 0u, DecorationColorRgba = shadowColorRgba };
        }
        return source.WithSpans(shadowSpans);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DrawLetterSpacedTextCommand(
        ImpellerDisplayListBuilder builder,
        string text,
        float fontSize,
        uint colorRgba,
        float layoutWidth,
        LayoutRect rect,
        TextParagraphStyle style,
        int nonAxisTransformDepth,
        float accumTx,
        float accumTy,
        float scaleX,
        float scaleY)
    {
        var glyphStyle = CreateLetterSpaceGlyphStyle(style);
        var letterSpacing = style.LetterSpacing;
        var hasConstraint = rect.Width > 0f && layoutWidth < UnconstrainedParagraphWidth * 0.5f;
        var boxWidth = rect.Width > 0f ? rect.Width : layoutWidth;

        // Compute base line height and baseline from a space/first cluster
        var probePara = GetOrCreateParagraph(" ", fontSize, colorRgba, UnconstrainedParagraphWidth, glyphStyle);
        var defaultLineH = probePara is not null ? MathF.Max(fontSize, SanitizeNonNegative(probePara.GetHeight())) : fontSize * 1.4f;
        var firstAlpha = probePara is not null ? SanitizeNonNegative(probePara.GetAlphabeticBaseline()) : fontSize * 0.8f;
        var firstIdeo = probePara is not null ? SanitizeNonNegative(probePara.GetIdeographicBaseline()) : fontSize * 0.95f;

        var drawY = style.BaselineAlignment != TextBaselineAlignment.Top
            ? TextBaselineAligner.ComputeParagraphDrawY(rect.Y, rect.Height, style.BaselineAlignment, style.TargetBaselineOffset, defaultLineH, firstAlpha, firstIdeo)
            : rect.Y;
        var baseDrawX = nonAxisTransformDepth == 0 ? SnapLogicalToPhysicalPixel(rect.X, accumTx, scaleX) : rect.X;
        var baseDrawY = nonAxisTransformDepth == 0 ? SnapLogicalToPhysicalPixel(drawY, accumTy, scaleY) : drawY;

        var textShadow = style.TextShadow;
        var hasShadow = textShadow.HasShadow && (textShadow.Color.Packed >> 24) != 0;

        void DrawPass(uint passColor, float offsetX, float offsetY)
        {
            var curX = 0f;
            var curY = 0f;
            var pos = 0;
            while (pos < text.Length)
            {
                var c = text[pos];
                if (c == '\r')
                {
                    pos++;
                    if (pos < text.Length && text[pos] == '\n') pos++;
                    curX = 0f;
                    curY += defaultLineH;
                    continue;
                }
                if (c == '\n')
                {
                    pos++;
                    curX = 0f;
                    curY += defaultLineH;
                    continue;
                }

                var step = NextTextClusterLength(text.AsSpan(), pos);
                var cluster = text.Substring(pos, step);
                var p = GetOrCreateParagraph(cluster, fontSize, passColor, UnconstrainedParagraphWidth, glyphStyle);
                var w = p is not null ? SanitizeNonNegative(p.GetMaxIntrinsicWidth()) : fontSize * 0.5f;
                if (hasConstraint && curX > 0f && curX + w > boxWidth + 0.01f)
                {
                    curX = 0f;
                    curY += defaultLineH;
                }
                if (p is not null)
                {
                    builder.DrawParagraph(p, new ImpellerPoint { X = baseDrawX + curX + offsetX, Y = baseDrawY + curY + offsetY });
                }
                curX += w + letterSpacing;
                pos += step;
            }
        }

        if (hasShadow)
        {
            var sigma = MathF.Max(0f, textShadow.BlurRadius) * 0.5f;
            if (sigma > 0.001f && GetOrCreateBlurImageFilter(sigma) is { } blurImgFilter
                && EnsureRasterPaint(ref _rasterTextShadowLayerPaint, ImpellerDrawStyle.kImpellerDrawStyleFill) is { } shadowLayerPaint)
            {
                var pad = (textShadow.BlurRadius * 2.5f) + 4f;
                var bounds = new ImpellerRect
                {
                    X = baseDrawX + textShadow.OffsetX - pad,
                    Y = baseDrawY + textShadow.OffsetY - pad,
                    Width = MathF.Max(boxWidth, fontSize * text.Length) + (pad * 2f),
                    Height = MathF.Max(rect.Height, defaultLineH * 2f) + (pad * 2f)
                };
                shadowLayerPaint.SetColor(ImpellerColor.FromArgb(255, 255, 255, 255));
                shadowLayerPaint.SetImageFilter(blurImgFilter);
                builder.SaveLayer(bounds, shadowLayerPaint, null!);
                DrawPass(textShadow.Color.Packed, textShadow.OffsetX, textShadow.OffsetY);
                builder.Restore();
            }
            else
            {
                DrawPass(textShadow.Color.Packed, textShadow.OffsetX, textShadow.OffsetY);
            }
        }

        DrawPass(colorRgba, 0f, 0f);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryMeasureLetterSpacedParagraphDirect(
        string text,
        float fontSize,
        float layoutWidth,
        bool hasConstraint,
        TextParagraphStyle style,
        out RichTextMetrics metrics)
    {
        var glyphStyle = CreateLetterSpaceGlyphStyle(style);
        var letterSpacing = style.LetterSpacing;
        using var probe = BuildNativeParagraph(" ", fontSize, 0xFF000000u, UnconstrainedParagraphWidth, glyphStyle);
        if (probe is null)
        {
            metrics = default;
            return false;
        }
        var lineH = MathF.Max(fontSize, SanitizeNonNegative(probe.GetHeight()));
        var alpha = SanitizeNonNegative(probe.GetAlphabeticBaseline());
        var ideo = SanitizeNonNegative(probe.GetIdeographicBaseline());

        var curLineW = 0f;
        var unwrappedW = 0f;
        var maxLineW = 0f;
        var maxIntrinsicW = 0f;
        var minIntrinsicW = 0f;
        var lineCount = 1;
        var pos = 0;

        while (pos < text.Length)
        {
            var c = text[pos];
            if (c == '\r')
            {
                pos++;
                if (pos < text.Length && text[pos] == '\n') pos++;
                if (curLineW > maxLineW) maxLineW = curLineW;
                if (unwrappedW > maxIntrinsicW) maxIntrinsicW = unwrappedW;
                curLineW = 0f;
                unwrappedW = 0f;
                lineCount++;
                continue;
            }
            if (c == '\n')
            {
                pos++;
                if (curLineW > maxLineW) maxLineW = curLineW;
                if (unwrappedW > maxIntrinsicW) maxIntrinsicW = unwrappedW;
                curLineW = 0f;
                unwrappedW = 0f;
                lineCount++;
                continue;
            }

            var step = NextTextClusterLength(text.AsSpan(), pos);
            var cluster = text.Substring(pos, step);
            using var cp = BuildNativeParagraph(cluster, fontSize, 0xFF000000u, UnconstrainedParagraphWidth, glyphStyle);
            var cw = cp is not null ? SanitizeNonNegative(cp.GetMaxIntrinsicWidth()) : fontSize * 0.5f;
            if (cw > minIntrinsicW) minIntrinsicW = cw;

            var addUnwrapped = unwrappedW > 0f ? (letterSpacing + cw) : cw;
            unwrappedW += addUnwrapped;

            var addWrapped = curLineW > 0f ? (letterSpacing + cw) : cw;
            if (hasConstraint && curLineW > 0f && curLineW + addWrapped > layoutWidth + 0.01f)
            {
                if (curLineW > maxLineW) maxLineW = curLineW;
                curLineW = cw;
                lineCount++;
            }
            else
            {
                curLineW += addWrapped;
            }
            pos += step;
        }

        if (curLineW > maxLineW) maxLineW = curLineW;
        if (unwrappedW > maxIntrinsicW) maxIntrinsicW = unwrappedW;

        var didExceed = false;
        if (style.MaxLines > 0 && lineCount > (int)style.MaxLines)
        {
            lineCount = (int)style.MaxLines;
            didExceed = true;
        }

        metrics = new RichTextMetrics(
            Width: hasConstraint ? MathF.Min(layoutWidth, maxLineW) : maxLineW,
            Height: lineCount * lineH,
            AlphabeticBaseline: alpha > 0f ? alpha : fontSize * 0.8f,
            IdeographicBaseline: ideo > 0f ? ideo : (alpha > 0f ? alpha : fontSize * 0.95f),
            LineCount: lineCount,
            MinIntrinsicWidth: minIntrinsicW,
            MaxIntrinsicWidth: maxIntrinsicW,
            DidExceedMaxLines: didExceed);
        return true;
    }

    private static TextParagraphStyle CreateLetterSpaceGlyphStyle(TextParagraphStyle source) => new()
    {
        FontWeight = source.FontWeight,
        FontStyle = source.FontStyle,
        LineHeight = source.LineHeight,
        FontFamily = source.FontFamily,
        FontFallbackChain = source.FontFallbackChain,
        Alignment = TextAlignment.Left,
        Decorations = source.Decorations,
        DecorationColorRgba = source.DecorationColorRgba
    };

    private static int NextTextClusterLength(ReadOnlySpan<char> span, int pos)
    {
        var emojiLen = FontFallbackResolver.TryReadEmojiClusterLength(span, pos);
        if (emojiLen > 0) return emojiLen;
        return pos + 1 < span.Length && char.IsHighSurrogate(span[pos]) && char.IsLowSurrogate(span[pos + 1]) ? 2 : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string ShapeTextForWordBreak(string text, CssWordBreak wordBreak, CssOverflowWrap overflowWrap)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= 1) return text;
        if (wordBreak == CssWordBreak.Normal && overflowWrap == CssOverflowWrap.Normal) return text;

        if (wordBreak == CssWordBreak.BreakAll)
        {
            // Insert U+200B (ZERO WIDTH SPACE) between breakable character clusters so HarfBuzz/Impeller allows mid-word breaks.
            var sb = new StringBuilder(text.Length * 2);
            var span = text.AsSpan();
            var pos = 0;
            while (pos < span.Length)
            {
                var step = NextTextClusterLength(span, pos);
                sb.Append(span.Slice(pos, step));
                var nextPos = pos + step;
                if (nextPos < span.Length)
                {
                    var curCh = span[pos];
                    var nextCh = span[nextPos];
                    if (!char.IsWhiteSpace(curCh) && !char.IsWhiteSpace(nextCh) && curCh != '\r' && curCh != '\n' && nextCh != '\r' && nextCh != '\n')
                    {
                        sb.Append('\u200B');
                    }
                }
                pos = nextPos;
            }
            return sb.ToString();
        }

        if (wordBreak == CssWordBreak.KeepAll)
        {
            // Insert U+2060 (WORD JOINER) between adjacent CJK characters so Impeller suppresses mid-word ideographic breaks.
            StringBuilder? sb = null;
            var pos = 0;
            while (pos < text.Length)
            {
                var currentLength = char.IsHighSurrogate(text[pos])
                    && pos + 1 < text.Length
                    && char.IsLowSurrogate(text[pos + 1])
                    ? 2
                    : 1;
                var currentCodePoint = currentLength == 2
                    ? char.ConvertToUtf32(text[pos], text[pos + 1])
                    : text[pos];
                var nextPos = pos + currentLength;
                var nextLength = nextPos < text.Length
                    && char.IsHighSurrogate(text[nextPos])
                    && nextPos + 1 < text.Length
                    && char.IsLowSurrogate(text[nextPos + 1])
                    ? 2
                    : 1;
                var nextCodePoint = nextPos < text.Length
                    ? nextLength == 2 ? char.ConvertToUtf32(text[nextPos], text[nextPos + 1]) : text[nextPos]
                    : 0;
                sb?.Append(text.AsSpan(pos, currentLength));
                if (nextPos < text.Length
                    && FontFallbackResolver.IsCjkOrWideCodePoint(currentCodePoint)
                    && FontFallbackResolver.IsCjkOrWideCodePoint(nextCodePoint))
                {
                    if (sb is null)
                    {
                        sb = new StringBuilder(text.Length + 16);
                        sb.Append(text.AsSpan(0, nextPos));
                    }
                    sb.Append('\u2060');
                }
                pos = nextPos;
            }
            return sb is not null ? sb.ToString() : text;
        }

        return text;
    }

    internal int CachedBlurImageFilterCount => _blurImageFilterCache.Count;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DrawBackdropBlurRRectCommand(ImpellerDisplayListBuilder builder, in DisplayListCommand cmd)
    {
        if (cmd.BlurRadius <= 0.05f || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        var alpha = (int)MathF.Round(Math.Clamp(cmd.Opacity, 0f, 1f) * 255f);
        if (alpha <= 0)
        {
            return;
        }

        var blurFilter = GetOrCreateBackdropBlurImageFilter(cmd.BlurRadius);
        var layerPaint = EnsureRasterPaint(ref _rasterLayerPaint, ImpellerDrawStyle.kImpellerDrawStyleFill);
        if (blurFilter is null || layerPaint is null)
        {
            return;
        }

        var rect = ToImpellerRect(cmd.Rect);
        builder.Save();
        if (cmd.CornerRadii.HasAnyOverride || cmd.Radius > 0f)
        {
            builder.ClipRoundedRect(rect, ToEffectiveRadii(cmd.Radius, cmd.CornerRadii), ImpellerClipOperation.kImpellerClipOperationIntersect);
        }
        else
        {
            builder.ClipRect(rect, ImpellerClipOperation.kImpellerClipOperationIntersect);
        }

        layerPaint.SetColor(ImpellerColor.FromArgb(alpha, 255, 255, 255));
        builder.SaveLayer(rect, layerPaint, blurFilter);
        builder.Restore();
        builder.Restore();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ImpellerImageFilter? GetOrCreateBackdropBlurImageFilter(float sigma)
    {
        var key = -Math.Max(1, (int)MathF.Round(sigma * 100f));
        if (_blurImageFilterCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_blurImageFilterCache.Count >= MaxBlurImageFilterCacheEntries)
        {
            foreach (var existing in _blurImageFilterCache.Values) existing.Dispose();
            _blurImageFilterCache.Clear();
        }

        var created = ImpellerImageFilter.CreateBlurNew(sigma, sigma, ImpellerTileMode.kImpellerTileModeClamp);
        if (created is not null)
        {
            _blurImageFilterCache[key] = created;
        }
        return created;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ImpellerImageFilter? GetOrCreateBlurImageFilter(float sigma)
    {
        var key = Math.Max(1, (int)MathF.Round(sigma * 100f));
        if (_blurImageFilterCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_blurImageFilterCache.Count >= MaxBlurImageFilterCacheEntries)
        {
            foreach (var existing in _blurImageFilterCache.Values) existing.Dispose();
            _blurImageFilterCache.Clear();
        }

        var created = ImpellerImageFilter.CreateBlurNew(sigma, sigma, ImpellerTileMode.kImpellerTileModeDecal);
        if (created is not null)
        {
            _blurImageFilterCache[key] = created;
        }
        return created;
    }

    private ImpellerMaskFilter? GetOrCreateBlurMaskFilter(float sigma)
    {
        var key = (int)MathF.Round(sigma * 100f);
        if (_blurMaskFilterCache.TryGetValue(key, out var cached)) return cached;

        if (_blurMaskFilterCache.Count >= MaxBlurMaskFilterCacheEntries)
        {
            foreach (var mf in _blurMaskFilterCache.Values) mf.Dispose();
            _blurMaskFilterCache.Clear();
        }

        var created = ImpellerMaskFilter.CreateBlurNew(ImpellerBlurStyle.kImpellerBlurStyleNormal, sigma);
        if (created is not null)
        {
            _blurMaskFilterCache[key] = created;
        }
        return created;
    }

    private ImpellerPaint? EnsureRasterLayerNoPeepholePaint()
    {
        if (_rasterLayerNoPeepholePaint is not null) return _rasterLayerNoPeepholePaint;
        var paint = ImpellerPaint.New();
        if (paint is null) return null;
        paint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);
        _rasterNoPeepholeColorFilter ??= ImpellerColorFilter.CreateBlendNew(
            ImpellerColor.FromArgb(255, 255, 255, 255),
            ImpellerBlendMode.kImpellerBlendModeModulate);
        if (_rasterNoPeepholeColorFilter is not null)
        {
            paint.SetColorFilter(_rasterNoPeepholeColorFilter);
        }
        _rasterLayerNoPeepholePaint = paint;
        return paint;
    }

    private void DisposeRasterScratchObjectsCore()
    {
        _rasterClearPaint?.Dispose(); _rasterClearPaint = null;
        _rasterFillPaint?.Dispose(); _rasterFillPaint = null;
        _rasterStrokePaint?.Dispose(); _rasterStrokePaint = null;
        _rasterLayerPaint?.Dispose(); _rasterLayerPaint = null;
        _rasterLayerNoPeepholePaint?.Dispose(); _rasterLayerNoPeepholePaint = null;
        _rasterNoPeepholeColorFilter?.Dispose(); _rasterNoPeepholeColorFilter = null;
        _rasterShadowSolidPaint?.Dispose(); _rasterShadowSolidPaint = null;
        _rasterShadowBlurPaint?.Dispose(); _rasterShadowBlurPaint = null;
        _rasterTextShadowLayerPaint?.Dispose(); _rasterTextShadowLayerPaint = null;
        _rasterGradPaint?.Dispose(); _rasterGradPaint = null;
        _rasterImgPaint?.Dispose(); _rasterImgPaint = null;
        _rasterPathFillPaint?.Dispose(); _rasterPathFillPaint = null;
        _rasterPathStrokePaint?.Dispose(); _rasterPathStrokePaint = null;
        lock (ImpellerFontRegistry.NativeTypographyLock)
        {
            _typoFgPaint?.Dispose(); _typoFgPaint = null;
            _typoRunFgPaint?.Dispose(); _typoRunFgPaint = null;
            _typoRunBgPaint?.Dispose(); _typoRunBgPaint = null;
        }
        foreach (var p in _nativePathCache.Values) p.Dispose();
        _nativePathCache.Clear();
        foreach (var p in _dashedBorderPathCache.Values) p.Dispose();
        _dashedBorderPathCache.Clear();
        foreach (var mf in _blurMaskFilterCache.Values) mf.Dispose();
        _blurMaskFilterCache.Clear();
        foreach (var imgFilter in _blurImageFilterCache.Values) imgFilter.Dispose();
        _blurImageFilterCache.Clear();
    }

    private void ReleaseGpuResourcesCore()
    {
        using var _ = AppleAutoreleasePoolScope.Enter();

        ClearLastPresentedDisplayListCore();
        ForgetActiveWin32SurfaceCore();
        ForgetActiveProviderSurfaceCore();
        UnregisterWin32SurfaceBackendCore();
        Volatile.Write(ref _captureNextFramePending, 0);
        lock (_captureLock)
        {
            _hasCapturedFrameResult = false;
            _capturedFrameResult = default;
        }

        foreach (var layer in _nativeLayerCache.Values) layer.DisplayList.Dispose();
        _nativeLayerCache.Clear();

        // Dispose all ImpellerTexture handles before tearing down their owning ImpellerContext.
        if (_borrowsSharedWin32Context)
        {
            lock (s_sharedWin32VulkanLock)
            {
                _textureCache.Clear();
            }
        }
        else
        {
            _textureCache.Clear();
        }

        ClearNativeParagraphCachesCore();
        DisposeRasterScratchObjectsCore();
        lock (_metricsCacheLock)
        {
            _textMetricsCache.Clear();
            _richTextMetricsCache.Clear();
        }

        // _typography is process-shared (do not dispose per-window).
        Volatile.Write(ref _typography, null);
        _fontRegistry.DetachNative();

        // ImpellerVulkanSwapchain owns VkSurfaceKHR and calls vkDestroySurfaceKHR internally during Dispose().
        if (_testRuntime is not null)
        {
            if (_testSwapchainHandle != 0)
            {
                _testRuntime.DisposeVulkanSwapchain(_testSwapchainHandle);
                _testSwapchainHandle = 0;
            }
            if (_testContextHandle != 0)
            {
                _testRuntime.DisposeContext(_testContextHandle);
                _testContextHandle = 0;
            }
        }
        else
        {
            if (_borrowsSharedWin32Context)
            {
                lock (s_sharedWin32VulkanLock)
                {
                    _swapchain?.Dispose();
                    _swapchain = null;
                }
                Interlocked.Exchange(ref _context, null);
            }
            else
            {
                _swapchain?.Dispose();
                _swapchain = null;

                var ctx = Interlocked.Exchange(ref _context, null);
                ctx?.Dispose();
            }
        }

        _vkInstance = 0;
        _hInstance = 0;
        Volatile.Write(ref _hwnd, 0);
        ReleaseOpenGlesCurrentCore();
        _activeVulkanProvider = null;
        _contextVulkanProvider = null;
        _metalDrawableSource = null;
        _glesProvider = null;
        Volatile.Write(ref _activeImageRegistry, null);
        Volatile.Write(ref _activeSurfaceKind, (int)ImpellerSurfaceKind.None);
        Volatile.Write(ref _hasLiveContext, 0);
        Volatile.Write(ref _hasAttachedSurface, 0);
        Volatile.Write(ref _activePlatformLabel, "Headless");
        _swapchainPhysicalWidth = 0;
        _swapchainPhysicalHeight = 0;
        Volatile.Write(ref _backingPhysicalWidth, 0);
        Volatile.Write(ref _backingPhysicalHeight, 0);
        Volatile.Write(ref _isSurfaceMinimized, false);
        Volatile.Write(ref _swapchainNeedsRecreate, false);

        if (!_borrowsSharedWin32Context)
        {
            _vulkanLoader?.Dispose();
        }
        _vulkanLoader = null;
        _borrowsSharedWin32Context = false;
        PublishCacheStats();
    }

    public void Dispose()
    {
        ThrowIfOnRasterThread(nameof(Dispose));

        lock (_lifecycleLock)
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0) return;

            var raster = _rasterThread;
            if (raster is not null)
            {
                // Keep _rasterThread published until after the shutdown barrier and thread join complete so any
                // re-entrant call from RasterFrameExecuting still trips ThrowIfOnRasterThread instead of deadlocking on _lifecycleLock.
                try
                {
                    raster.InvokeBarrier(ReleaseGpuResourcesCore);
                    _maxObservedQueueDepthHistory = Math.Max(_maxObservedQueueDepthHistory, raster.MaxObservedQueueDepth);
                    _backpressureWaitCountHistory += raster.BackpressureWaitCount;
                }
                finally
                {
                    raster.Dispose();
                    Volatile.Write(ref _rasterThread, null);
                }
            }
            else
            {
                ReleaseGpuResourcesCore();
            }

            _headlessParagraphCache.Clear();
            _headlessLayerVersions.Clear();
            PublishCacheStats();
        }
    }

    private static IVulkanSurfaceProvider WrapVulkanProvider(INativeVulkanSurfaceProvider provider)
    {
        if (provider is IVulkanSurfaceProvider impellerProvider)
        {
            return impellerProvider;
        }

        if (provider is INativeVulkanSwapchainCaptureHost captureHost)
        {
            return new NativeVulkanCaptureSurfaceProviderAdapter(provider, captureHost);
        }

        return new NativeVulkanSurfaceProviderAdapter(provider);
    }

    private static IMetalDrawableSource WrapMetalDrawableSource(INativeMetalDrawableSource source)
        => source as IMetalDrawableSource ?? new NativeMetalDrawableSourceAdapter(source);

    private static IOpenGlesFramebufferProvider WrapOpenGlesProvider(INativeOpenGlesFramebufferProvider provider)
        => provider as IOpenGlesFramebufferProvider ?? new NativeOpenGlesFramebufferProviderAdapter(provider);

    private sealed class NativeVulkanSurfaceProviderAdapter(INativeVulkanSurfaceProvider inner) : IVulkanSurfaceProvider
    {
        public string PlatformLabel => inner.PlatformLabel;
        public nint GetInstanceProcAddr(nint instance, nint namePtr) => inner.GetInstanceProcAddr(instance, namePtr);
        public nint CreateVulkanSurface(nint vkInstance) => inner.CreateVulkanSurface(vkInstance);
        public void Dispose() => inner.Dispose();
    }

    private sealed class NativeVulkanCaptureSurfaceProviderAdapter(
        INativeVulkanSurfaceProvider inner,
        INativeVulkanSwapchainCaptureHost captureHost)
        : IVulkanSurfaceProvider, IVulkanSwapchainCaptureHost
    {
        public string PlatformLabel => inner.PlatformLabel;
        public nint GetInstanceProcAddr(nint instance, nint namePtr) => inner.GetInstanceProcAddr(instance, namePtr);
        public nint CreateVulkanSurface(nint vkInstance) => inner.CreateVulkanSurface(vkInstance);
        public void RegisterDeviceInfo(nint vkInstance, nint physicalDevice, nint logicalDevice, uint graphicsQueueFamilyIndex)
            => captureHost.RegisterDeviceInfo(vkInstance, physicalDevice, logicalDevice, graphicsQueueFamilyIndex);
        public bool IsSurfaceCaptureSupported(ulong vkSurface) => captureHost.IsSurfaceCaptureSupported(vkSurface);
        public void ArmSurfaceCapture(ulong vkSurface, int visibleWidth, int visibleHeight)
            => captureHost.ArmSurfaceCapture(vkSurface, visibleWidth, visibleHeight);
        public void CancelSurfaceCapture(ulong vkSurface) => captureHost.CancelSurfaceCapture(vkSurface);
        public bool TryConsumeSurfaceCapture(ulong vkSurface, out FrameCaptureResult result)
            => captureHost.TryConsumeSurfaceCapture(vkSurface, out result);
        public void ForgetSurface(ulong vkSurface) => captureHost.ForgetSurface(vkSurface);
        public void Dispose() => inner.Dispose();
    }

    private sealed class NativeMetalDrawableSourceAdapter(INativeMetalDrawableSource inner) : IMetalDrawableSource
    {
        public nint MetalLayerHandle => inner.MetalLayerHandle;
        public bool TryAcquireNextDrawable(out nint metalDrawable, out int physicalWidth, out int physicalHeight)
            => inner.TryAcquireNextDrawable(out metalDrawable, out physicalWidth, out physicalHeight);
        public void ReleaseDrawable(nint metalDrawable) => inner.ReleaseDrawable(metalDrawable);
        public void OnDrawableResize(int physicalWidth, int physicalHeight, float scaleFactor)
            => inner.OnDrawableResize(physicalWidth, physicalHeight, scaleFactor);
        public bool SupportsFrameCapture => inner.SupportsFrameCapture;
        public void RequestNextFrameCapture() => inner.RequestNextFrameCapture();
        public bool TryConsumeCapturedFrame(out byte[] bgraPixels, out int width, out int height)
            => inner.TryConsumeCapturedFrame(out bgraPixels, out width, out height);
        public string? LastCaptureFailureReason => inner.LastCaptureFailureReason;
        public void Dispose() => inner.Dispose();
    }

    private sealed class NativeOpenGlesFramebufferProviderAdapter(INativeOpenGlesFramebufferProvider inner) : IOpenGlesFramebufferProvider
    {
        public nint GetProcAddress(string procName) => inner.GetProcAddress(procName);
        public ulong FramebufferHandle => inner.FramebufferHandle;
        public ImpellerPixelFormat PixelFormat => (ImpellerPixelFormat)(int)inner.SurfacePixelFormat;
        public NativeSurfacePixelFormat SurfacePixelFormat => inner.SurfacePixelFormat;
        public bool MakeCurrent() => inner.MakeCurrent();
        public void ReleaseCurrent() => inner.ReleaseCurrent();
        public void SwapBuffers() => inner.SwapBuffers();
        public void Dispose() => inner.Dispose();
    }
}
