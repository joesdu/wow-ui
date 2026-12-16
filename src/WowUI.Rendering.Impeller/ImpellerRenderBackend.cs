using System.Diagnostics;
using Avalonia.NImpeller;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;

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
public sealed class ImpellerRenderBackend : IRenderBackend, IRichTextMeasurer
{
    private readonly record struct ParagraphCacheKey(string Text, float FontSize, uint ColorRgba, int LayoutWidthPx);
    private readonly record struct MeasureCacheKey(string Text, float FontSize, int FontWeight, float LineHeight, string Family, int MaxWidthQuarterPx);
    private readonly record struct CachedNativeLayer(uint Version, ImpellerDisplayList DisplayList, int CommandCount);

    private sealed class RichParagraphCacheKey : IEquatable<RichParagraphCacheKey>
    {
        private readonly string _text;
        private readonly float _fontSize;
        private readonly uint _colorRgba;
        private readonly int _layoutWidthPx;
        private readonly int _fontWeight;
        private readonly TextFontStyle _fontStyle;
        private readonly float _lineHeight;
        private readonly uint _maxLines;
        private readonly string? _ellipsis;
        private readonly string? _fontFamily;
        private readonly TextAlignment _alignment;
        private readonly TextDecorations _decorations;
        private readonly uint _decorationColorRgba;
        private readonly string[]? _fallbackChain;
        private readonly TextSpanRun[]? _spans;
        private readonly int _hashCode;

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

            var hc = new HashCode();
            hc.Add(_text, StringComparer.Ordinal);
            hc.Add(_fontSize);
            hc.Add(_colorRgba);
            hc.Add(_layoutWidthPx);
            hc.Add(_fontWeight);
            hc.Add(_fontStyle);
            hc.Add(_lineHeight);
            hc.Add(_maxLines);
            hc.Add(_ellipsis, StringComparer.Ordinal);
            hc.Add(_fontFamily, StringComparer.OrdinalIgnoreCase);
            hc.Add(_alignment);
            hc.Add(_decorations);
            hc.Add(_decorationColorRgba);
            if (_fallbackChain is not null)
            {
                for (var i = 0; i < _fallbackChain.Length; i++) hc.Add(_fallbackChain[i], StringComparer.OrdinalIgnoreCase);
            }
            if (_spans is not null)
            {
                for (var i = 0; i < _spans.Length; i++) hc.Add(_spans[i]);
            }
            _hashCode = hc.ToHashCode();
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

    private const float UnconstrainedParagraphWidth = 100_000f;

    private readonly ImpellerGraphicsApi _graphicsApi;
    private readonly ImpellerFontRegistry _fontRegistry;
    private readonly Dictionary<ParagraphCacheKey, ImpellerParagraph> _nativeParagraphCache = new();
    private readonly Dictionary<RichParagraphCacheKey, ImpellerParagraph> _nativeRichParagraphCache = new();
    private readonly Dictionary<uint, CachedNativeLayer> _nativeLayerCache = new();
    private readonly Dictionary<uint, uint> _headlessLayerVersions = new();
    private readonly Dictionary<MeasureCacheKey, TextMetrics> _textMetricsCache = new();
    private readonly Dictionary<string, int> _headlessParagraphCache = new(StringComparer.Ordinal);
    private readonly List<ScriptFontRun> _scriptRunScratch = new(8);
    private readonly ImpellerTextMeasurer _textMeasurer;

    private long _displayListCacheHits;
    private long _displayListCacheMisses;

    private Win32VulkanLoader? _vulkanLoader;
    private ImpellerContext? _context;
    private nint _vkInstance;
    private nint _hInstance;
    private nint _hwnd;
    private ImpellerVulkanSwapchain? _swapchain;
    private ImpellerTypographyContext? _typography;
    private string _primaryFontFamily = FontRegistryOptions.DefaultSansFamily;

    private int _swapchainPhysicalWidth;
    private int _swapchainPhysicalHeight;
    private int _surfacePhysicalWidth;
    private int _surfacePhysicalHeight;
    private float _surfaceScaleFactor = 1f;
    private bool _isSurfaceMinimized;
    private bool _swapchainNeedsRecreate;
    private int _swapchainRecreateCount;
    private int _swapchainRecoveryRetries;

    private int _submittedFrames;
    private int _gpuPresentedFrames;
    private int _lastCommandCount;
    private ImpellerStartupTimings _startupTimings;
    private bool _disposed;

    public ImpellerRenderBackend(
        ImpellerGraphicsApi graphicsApi = ImpellerGraphicsApi.Auto,
        RenderExecutionMode executionMode = RenderExecutionMode.DualThreadPipelined,
        FontRegistryOptions? fontOptions = null)
    {
        _graphicsApi = graphicsApi == ImpellerGraphicsApi.Auto ? DetectDefaultApi() : graphicsApi;
        ExecutionMode = executionMode;
        _fontRegistry = new ImpellerFontRegistry(fontOptions);
        _primaryFontFamily = _fontRegistry.PrimaryFamily;
        _textMeasurer = new ImpellerTextMeasurer(this);
    }

    /// <summary>Text measurer backed by NImpeller <see cref="ImpellerParagraph"/> metrics when GPU typography is active, falling back cleanly to <see cref="EstimatedTextMeasurer"/> in headless mode.</summary>
    public ITextMeasurer TextMeasurer => _textMeasurer;

    /// <summary>Rich text measurer supporting multi-style spans, ellipsis, maxLines, font fallback chains, and alphabetic/ideographic baselines.</summary>
    public IRichTextMeasurer RichTextMeasurer => this;

    /// <summary>Active font registration and fallback chain configuration.</summary>
    public FontRegistryOptions FontOptions => _fontRegistry.Options;

    public string BackendName => IsNativeGpuActive
        ? $"NImpeller ({_graphicsApi} Live GPU)"
        : $"NImpeller ({_graphicsApi} Headless)";

    public RenderExecutionMode ExecutionMode { get; }
    public bool IsNativeGpuActive => _context is not null && _hwnd != 0;
    public bool IsDisposed => _disposed;
    public bool IsSurfaceMinimized => _isSurfaceMinimized;
    public int SurfacePhysicalWidth => _surfacePhysicalWidth;
    public int SurfacePhysicalHeight => _surfacePhysicalHeight;
    public float SurfaceScaleFactor => _surfaceScaleFactor;
    public bool SwapchainNeedsRecreate => _swapchainNeedsRecreate;
    public int SwapchainRecreateCount => _swapchainRecreateCount;
    public int SwapchainRecoveryRetries => _swapchainRecoveryRetries;
    public int SubmittedFrames => _submittedFrames;
    public int GpuPresentedFrames => _gpuPresentedFrames;
    public int LastCommandCount => _lastCommandCount;
    public int RegisteredFontCount => _fontRegistry.RegisteredFontCount;
    public int DeferredFontCount => _fontRegistry.DeferredFontCount;
    public bool IsCjkFontLoaded => _fontRegistry.IsCjkLoaded;
    public double LazyFontLoadMs => _fontRegistry.LazyFontLoadMs;
    public long LazyFontBytesLoaded => _fontRegistry.LazyFontBytesLoaded;
    public IReadOnlyList<string> RegisteredFontFamilies => _fontRegistry.GetRegisteredFamilies();

    /// <summary>Measured startup phase timings captured during the most recent <see cref="AttachWin32VulkanWindow"/> call.</summary>
    public ImpellerStartupTimings StartupTimings => _startupTimings;

    /// <summary>Registers a custom font face (file path or in-memory bytes, eager or lazy) and invalidates cached paragraphs.</summary>
    public bool RegisterFont(FontRegistration registration)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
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
        ObjectDisposedException.ThrowIf(_disposed, this);
        var hadCjk = _fontRegistry.IsCjkLoaded;
        var loaded = _fontRegistry.EnsureCjkFontsLoaded();
        if (!hadCjk && loaded)
        {
            ClearTypographyCaches();
        }
        return loaded;
    }

    /// <summary>Returns a snapshot of startup and lazy on-demand font registration metrics (TD-15).</summary>
    public FontRegistryMetrics GetFontRegistryMetrics() => new(
        StartupReadMs: _startupTimings.FontFileReadMs,
        StartupRegisterMs: _startupTimings.FontRegisterMs,
        StartupBytesLoaded: _startupTimings.FontBytesLoaded,
        StartupFontsLoaded: _startupTimings.FontsLoaded,
        LazyLoadMs: _fontRegistry.LazyFontLoadMs,
        LazyBytesLoaded: _fontRegistry.LazyFontBytesLoaded,
        LazyFontsLoaded: _fontRegistry.LazyFontsLoadedCount,
        DeferredFontsPending: _fontRegistry.DeferredFontCount,
        IsCjkLoaded: _fontRegistry.IsCjkLoaded);

    /// <summary>
    /// Attaches a real Win32 window (HWND + HINSTANCE) to Flutter Impeller's Vulkan Swapchain.
    /// </summary>
    public void AttachWin32VulkanWindow(nint hInstance, nint hwnd, bool enableValidation = false)
        => AttachWin32VulkanWindow(hInstance, hwnd, initialPhysicalWidth: 0, initialPhysicalHeight: 0, initialScaleFactor: 1f, enableValidation);

    /// <summary>
    /// Attaches a real Win32 window (HWND + HINSTANCE) with initial surface dimensions to Flutter Impeller's Vulkan Swapchain.
    /// </summary>
    public void AttachWin32VulkanWindow(
        nint hInstance,
        nint hwnd,
        int initialPhysicalWidth,
        int initialPhysicalHeight,
        float initialScaleFactor = 1f,
        bool enableValidation = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Win32 Vulkan swapchain attachment is only supported on Windows.");

        ReleaseGpuResources();

        try
        {
            _hInstance = hInstance;
            _hwnd = hwnd;
            _surfacePhysicalWidth = Math.Max(0, initialPhysicalWidth);
            _surfacePhysicalHeight = Math.Max(0, initialPhysicalHeight);
            _surfaceScaleFactor = MathF.Max(0.5f, initialScaleFactor);
            _isSurfaceMinimized = false;
            _swapchainNeedsRecreate = false;

            var t0 = Stopwatch.GetTimestamp();
            _vulkanLoader = new Win32VulkanLoader();
            var tLoader = Stopwatch.GetTimestamp();

            Func<nint, nint, nint> procResolver = _vulkanLoader.GetInstanceProcAddr;
            _context = ImpellerContext.CreateVulkanNew(procResolver, enableValidation);
            if (_context is null)
                throw new InvalidOperationException("ImpellerContext.CreateVulkanNew returned null. Verify Vulkan GPU support.");

            var vkInfo = _context.GetVulkanInfo()
                ?? throw new InvalidOperationException("ImpellerContext.GetVulkanInfo() failed after Vulkan context creation.");
            var tContext = Stopwatch.GetTimestamp();

            _vkInstance = vkInfo.Vk_instance;
            _swapchain = CreateWin32Swapchain(_surfacePhysicalWidth, _surfacePhysicalHeight);
            var tSwapchain = Stopwatch.GetTimestamp();

            (_typography, _primaryFontFamily, var fontReadMs, var fontRegMs, var fontBytes, var fontsLoaded) = _fontRegistry.AttachNative();

            _startupTimings = new ImpellerStartupTimings(
                VulkanLoaderMs: ElapsedMs(t0, tLoader),
                VulkanContextMs: ElapsedMs(tLoader, tContext),
                SwapchainCreateMs: ElapsedMs(tContext, tSwapchain),
                FontFileReadMs: fontReadMs,
                FontRegisterMs: fontRegMs,
                FontBytesLoaded: fontBytes,
                FontsLoaded: fontsLoaded);
        }
        catch
        {
            ReleaseGpuResources();
            throw;
        }
    }

    /// <summary>
    /// Notifies the backend of a window resize, minimize (0x0), restore, or DPI scale change.
    /// Minimized windows release the active swapchain immediately; resize/restore defers recreation to the next submitted frame.
    /// </summary>
    public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor = 1f)
    {
        if (_disposed) return;

        var clampedScale = MathF.Max(0.5f, scaleFactor);
        var scaleChanged = MathF.Abs(clampedScale - _surfaceScaleFactor) > 0.0001f;
        _surfaceScaleFactor = clampedScale;

        if (physicalWidth <= 0 || physicalHeight <= 0)
        {
            _isSurfaceMinimized = true;
            _surfacePhysicalWidth = 0;
            _surfacePhysicalHeight = 0;
            if (_swapchain is not null)
            {
                // Release swapchain images while minimized; Impeller owns and destroys the underlying VkSurfaceKHR.
                _swapchain.Dispose();
                _swapchain = null;
                _swapchainPhysicalWidth = 0;
                _swapchainPhysicalHeight = 0;
            }
            _swapchainNeedsRecreate = true;
            return;
        }

        var wasMinimized = _isSurfaceMinimized;
        var sizeChanged = wasMinimized
            || physicalWidth != _surfacePhysicalWidth
            || physicalHeight != _surfacePhysicalHeight
            || (_swapchainPhysicalWidth > 0 && (physicalWidth != _swapchainPhysicalWidth || physicalHeight != _swapchainPhysicalHeight));

        _isSurfaceMinimized = false;
        _surfacePhysicalWidth = physicalWidth;
        _surfacePhysicalHeight = physicalHeight;

        if (sizeChanged || scaleChanged)
        {
            _swapchainNeedsRecreate = true;
        }
    }

    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_isSurfaceMinimized || viewportWidth <= 0f || viewportHeight <= 0f)
            return;

        _submittedFrames++;
        _lastCommandCount = displayList.CommandCount;

        var clampedScale = MathF.Max(0.5f, scaleFactor);
        var targetPhysWidth = _surfacePhysicalWidth > 0
            ? _surfacePhysicalWidth
            : Math.Max(1, (int)MathF.Ceiling(viewportWidth * clampedScale));
        var targetPhysHeight = _surfacePhysicalHeight > 0
            ? _surfacePhysicalHeight
            : Math.Max(1, (int)MathF.Ceiling(viewportHeight * clampedScale));

        if (!IsNativeGpuActive || _context is null)
        {
            if (_swapchainNeedsRecreate)
            {
                _swapchainPhysicalWidth = targetPhysWidth;
                _swapchainPhysicalHeight = targetPhysHeight;
                _swapchainNeedsRecreate = false;
            }
            RetireHeadlessLayers(displayList);
            TrackHeadlessStats(displayList, displayList);
            return;
        }

        RetireNativeLayers(displayList);

        if (_swapchain is null
            || _swapchainNeedsRecreate
            || (_swapchainPhysicalWidth > 0 && (_swapchainPhysicalWidth != targetPhysWidth || _swapchainPhysicalHeight != targetPhysHeight)))
        {
            if (!TryRecreateSwapchain(targetPhysWidth, targetPhysHeight))
                return;
        }

        var cullRect = new ImpellerRect(0, 0, targetPhysWidth, targetPhysHeight);

        using var builder = ImpellerDisplayListBuilder.New(cullRect);
        if (builder is null) return;

        // 1. Clear framebuffer to active AntD theme layout background
        using (var clearPaint = ImpellerPaint.New())
        {
            if (clearPaint is not null)
            {
                clearPaint.SetColor(ToImpellerColor(displayList.ClearColorRgba));
                clearPaint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);
                builder.DrawPaint(clearPaint);
            }
        }

        // 2. Apply High-DPI logical-to-physical scale
        builder.Save();
        builder.Scale(clampedScale, clampedScale);

        using var fillPaint = ImpellerPaint.New();
        using var strokePaint = ImpellerPaint.New();
        if (fillPaint is null || strokePaint is null) return;

        fillPaint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);
        strokePaint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleStroke);

        // 3. Replay platform-agnostic WowUI DisplayList IR onto Impeller GPU commands (with cached RepaintBoundary layers)
        ReplayCommands(displayList, displayList, builder, fillPaint, strokePaint);

        builder.Restore();

        // 4. Finalize immutable ImpellerDisplayList, draw to Vulkan Swapchain surface, and Present (with 1-shot swapchain recovery).
        using var nativeDisplayList = builder.CreateDisplayListNew();
        if (nativeDisplayList is null) return;

        if (TryDrawAndPresent(nativeDisplayList))
        {
            _gpuPresentedFrames++;
            return;
        }

        // Recover once from transient VK_ERROR_OUT_OF_DATE_KHR / surface resize race.
        _swapchainRecoveryRetries++;
        if (TryRecreateSwapchain(targetPhysWidth, targetPhysHeight) && TryDrawAndPresent(nativeDisplayList))
        {
            _gpuPresentedFrames++;
        }
    }

    private void ReplayCommands(
        DisplayList rootFrameList,
        DisplayList currentList,
        ImpellerDisplayListBuilder builder,
        ImpellerPaint fillPaint,
        ImpellerPaint strokePaint)
    {
        var commands = currentList.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            switch (cmd.Kind)
            {
                case DisplayListCommandKind.PushTransform:
                    builder.Save();
                    builder.Translate(cmd.Rect.X, cmd.Rect.Y);
                    break;

                case DisplayListCommandKind.PopTransform:
                    builder.Restore();
                    break;

                case DisplayListCommandKind.DrawRect:
                    fillPaint.SetColor(ToImpellerColor(cmd.ColorRgba));
                    builder.DrawRect(ToImpellerRect(cmd.Rect), fillPaint);
                    break;

                case DisplayListCommandKind.DrawRRect:
                    fillPaint.SetColor(ToImpellerColor(cmd.ColorRgba));
                    builder.DrawRoundedRect(ToImpellerRect(cmd.Rect), ToUniformRadii(cmd.Radius), fillPaint);
                    break;

                case DisplayListCommandKind.DrawBorderRRect:
                    strokePaint.SetColor(ToImpellerColor(cmd.ColorRgba));
                    strokePaint.SetStrokeWidth(MathF.Max(1f, cmd.StrokeWidth));
                    builder.DrawRoundedRect(ToImpellerRect(cmd.Rect), ToUniformRadii(cmd.Radius), strokePaint);
                    break;

                case DisplayListCommandKind.DrawText:
                    var hasSpans = cmd.TextStyle?.Spans is { Count: > 0 };
                    if (hasSpans || !string.IsNullOrEmpty(cmd.Text))
                    {
                        var layoutWidth = cmd.Rect.Width > 0f ? MathF.Ceiling(cmd.Rect.Width) : UnconstrainedParagraphWidth;
                        var paragraph = GetOrCreateParagraph(cmd.Text ?? string.Empty, cmd.FontSize, cmd.ColorRgba, layoutWidth, cmd.TextStyle);
                        if (paragraph is not null)
                        {
                            var drawY = cmd.TextStyle is { BaselineAlignment: not TextBaselineAlignment.Top } ts
                                ? TextBaselineAligner.ComputeParagraphDrawY(
                                    cmd.Rect.Y,
                                    cmd.Rect.Height,
                                    ts.BaselineAlignment,
                                    ts.TargetBaselineOffset,
                                    SanitizeNonNegative(paragraph.GetHeight()),
                                    SanitizeNonNegative(paragraph.GetAlphabeticBaseline()),
                                    SanitizeNonNegative(paragraph.GetIdeographicBaseline()))
                                : cmd.Rect.Y;
                            var origin = new ImpellerPoint { X = cmd.Rect.X, Y = drawY };
                            builder.DrawParagraph(paragraph, origin);
                        }
                    }
                    break;

                case DisplayListCommandKind.DrawLayer:
                    var cachedNative = GetOrBuildNativeLayer(rootFrameList, cmd.LayerId, cmd.LayerVersion, fillPaint, strokePaint);
                    if (cachedNative is not null)
                    {
                        builder.Save();
                        builder.Translate(cmd.Rect.X, cmd.Rect.Y);
                        builder.DrawDisplayList(cachedNative, Math.Clamp(cmd.Opacity, 0f, 1f));
                        builder.Restore();
                    }
                    break;
            }
        }
    }

    private ImpellerDisplayList? GetOrBuildNativeLayer(
        DisplayList rootFrameList,
        uint layerId,
        uint layerVersion,
        ImpellerPaint fillPaint,
        ImpellerPaint strokePaint)
    {
        if (_nativeLayerCache.TryGetValue(layerId, out var cached) && cached.Version == layerVersion)
        {
            _displayListCacheHits++;
            return cached.DisplayList;
        }

        if (!rootFrameList.TryGetLayer(layerId, out var layerIr) || layerIr is null)
        {
            return cached.DisplayList;
        }

        _displayListCacheMisses++;
        using var layerBuilder = ImpellerDisplayListBuilder.New(null);
        if (layerBuilder is null) return null;

        ReplayCommands(rootFrameList, layerIr, layerBuilder, fillPaint, strokePaint);
        var built = layerBuilder.CreateDisplayListNew();
        if (built is null) return null;

        if (_nativeLayerCache.TryGetValue(layerId, out var stale))
        {
            stale.DisplayList.Dispose();
        }
        _nativeLayerCache[layerId] = new CachedNativeLayer(layerVersion, built, layerIr.CommandCount);
        return built;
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
        using var surface = _swapchain.AcquireNextSurfaceNew();
        if (surface is null) return false;

        var drawn = surface.DrawDisplayList(nativeDisplayList);
        if (drawn == 0) return false;

        return surface.Present() != 0;
    }

    private ImpellerVulkanSwapchain CreateWin32Swapchain(int physWidth, int physHeight)
    {
        if (_vulkanLoader is null || _context is null || _vkInstance == 0 || _hwnd == 0)
            throw new InvalidOperationException("Vulkan context is not attached to a Win32 window.");

        var rawSurface = _vulkanLoader.CreateWin32Surface(_vkInstance, _hInstance, _hwnd);
        var swapchain = _context.VulkanSwapchainCreateNew(rawSurface);
        if (swapchain is null)
        {
            // Only destroy VkSurfaceKHR manually if swapchain creation failed; on success, Impeller takes ownership.
            _vulkanLoader.DestroySurface(_vkInstance, rawSurface);
            throw new InvalidOperationException("ImpellerContext.VulkanSwapchainCreateNew returned null.");
        }

        _swapchainPhysicalWidth = physWidth;
        _swapchainPhysicalHeight = physHeight;
        _swapchainNeedsRecreate = false;
        return swapchain;
    }

    private bool TryRecreateSwapchain(int physWidth, int physHeight)
    {
        if (_disposed || _context is null || _vulkanLoader is null || _vkInstance == 0 || _hwnd == 0 || physWidth <= 0 || physHeight <= 0)
            return false;

        // Dispose existing swapchain first (Impeller releases the old VkSwapchainKHR and its owned VkSurfaceKHR).
        _swapchain?.Dispose();
        _swapchain = null;
        _swapchainPhysicalWidth = 0;
        _swapchainPhysicalHeight = 0;

        nint rawSurface = 0;
        try
        {
            rawSurface = _vulkanLoader.CreateWin32Surface(_vkInstance, _hInstance, _hwnd);
            var next = _context.VulkanSwapchainCreateNew(rawSurface);
            if (next is null)
            {
                _vulkanLoader.DestroySurface(_vkInstance, rawSurface);
                return false;
            }

            _swapchain = next;
            _swapchainPhysicalWidth = physWidth;
            _swapchainPhysicalHeight = physHeight;
            _swapchainNeedsRecreate = false;
            _swapchainRecreateCount++;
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
        if (style is null)
        {
            var key = new ParagraphCacheKey(text, fontSize, colorRgba, layoutWidthPx);
            if (_nativeParagraphCache.TryGetValue(key, out var cached))
                return cached;

            if (_nativeParagraphCache.Count > 512)
            {
                foreach (var p in _nativeParagraphCache.Values) p.Dispose();
                _nativeParagraphCache.Clear();
            }

            var paragraph = BuildNativeParagraph(text, fontSize, colorRgba, layoutWidthPx, style: null);
            if (paragraph is not null)
            {
                _nativeParagraphCache[key] = paragraph;
            }
            return paragraph;
        }

        var richKey = new RichParagraphCacheKey(text, fontSize, colorRgba, layoutWidthPx, style);
        if (_nativeRichParagraphCache.TryGetValue(richKey, out var cachedRich))
            return cachedRich;

        if (_nativeRichParagraphCache.Count > 256)
        {
            foreach (var p in _nativeRichParagraphCache.Values) p.Dispose();
            _nativeRichParagraphCache.Clear();
        }

        var richParagraph = BuildNativeParagraph(text, fontSize, colorRgba, layoutWidthPx, style);
        if (richParagraph is not null)
        {
            _nativeRichParagraphCache[richKey] = richParagraph;
        }
        return richParagraph;
    }

    /// <summary>
    /// Measures a text request directly against a freshly built native <see cref="ImpellerParagraph"/> (bypassing the metrics cache).
    /// Returns false when native GPU typography is unavailable (headless mode).
    /// </summary>
    public bool TryMeasureParagraphDirect(in TextMeasureRequest request, out TextMetrics metrics)
    {
        if (_disposed || _typography is null)
        {
            metrics = default;
            return false;
        }

        var style = request.FontWeight != 500 || request.LineHeight > 0f || !string.IsNullOrEmpty(request.FontFamily)
            ? new TextParagraphStyle
            {
                FontWeight = request.FontWeight,
                LineHeight = request.LineHeight,
                FontFamily = request.FontFamily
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
        if (_disposed || _typography is null)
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
                var trimmedLen = effectivePlain.AsSpan().TrimEnd().Length;
                var lastEnd = lineMetrics.GetCodeUnitEndIndex((ulong)(lineCount - 1));
                didExceed = lastEnd < (ulong)trimmedLen;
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
        EnsureFontsLoadedForParagraph(plainText, style);

        if (!_disposed && _typography is not null
            && TryMeasureRichParagraphDirect(plainText, defaultFontSize, maxWidth, style, out var nativeMetrics))
        {
            return nativeMetrics;
        }

        return TextBaselineAligner.EstimateRichText(plainText, defaultFontSize, maxWidth, style, EstimatedTextMeasurer.Instance);
    }

    internal TextMetrics MeasureTextCached(in TextMeasureRequest request)
    {
        var fallbackChain = FontFallbackResolver.BuildFallbackChain(
            request.FontFamily,
            explicitFallbackChain: null,
            _fontRegistry.Options.DefaultFallbackChain,
            _primaryFontFamily);
        if (_fontRegistry.EnsureFontsLoadedFor(request.Text.AsSpan(), fallbackChain))
        {
            ClearTypographyCaches();
        }

        if (_disposed || _typography is null)
        {
            return EstimatedTextMeasurer.Instance.Measure(in request);
        }

        var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
        var hasConstraint = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
        var widthBucket = hasConstraint ? Math.Max(1, (int)MathF.Ceiling(request.MaxWidth * 4f)) : -1;
        var family = string.IsNullOrEmpty(request.FontFamily) ? _primaryFontFamily : request.FontFamily;
        var key = new MeasureCacheKey(request.Text ?? string.Empty, fontSize, request.FontWeight, request.LineHeight, family, widthBucket);

        if (_textMetricsCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_textMetricsCache.Count > 1024)
        {
            _textMetricsCache.Clear();
        }

        if (TryMeasureParagraphDirect(in request, out var measured))
        {
            _textMetricsCache[key] = measured;
            return measured;
        }

        return EstimatedTextMeasurer.Instance.Measure(in request);
    }

    private void EnsureFontsLoadedForParagraph(string? plainText, TextParagraphStyle? style)
    {
        var baseChain = FontFallbackResolver.BuildFallbackChain(
            style?.FontFamily,
            style?.FontFallbackChain,
            _fontRegistry.Options.DefaultFallbackChain,
            _primaryFontFamily);

        var loadedAny = false;
        if (style?.Spans is { Count: > 0 } spans)
        {
            for (var i = 0; i < spans.Count; i++)
            {
                var span = spans[i];
                var spanChain = !string.IsNullOrWhiteSpace(span.FontFamily)
                    ? FontFallbackResolver.BuildFallbackChain(span.FontFamily, style.FontFallbackChain, _fontRegistry.Options.DefaultFallbackChain, _primaryFontFamily)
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
        if (_typography is null) return null;

        EnsureFontsLoadedForParagraph(text, style);

        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 500;
        var baseFontStyle = style?.FontStyle ?? TextFontStyle.Normal;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var maxLines = style?.MaxLines ?? 0u;
        var ellipsis = style?.Ellipsis;
        var alignment = style?.Alignment ?? TextAlignment.Left;
        var baseDecorations = style?.Decorations ?? TextDecorations.None;
        var baseDecorationColor = style is { DecorationColorRgba: not 0 } ? style.DecorationColorRgba : colorRgba;

        var defaultChain = FontFallbackResolver.BuildFallbackChain(
            style?.FontFamily,
            style?.FontFallbackChain,
            _fontRegistry.Options.DefaultFallbackChain,
            _primaryFontFamily);
        var rootFamily = FontFallbackResolver.ResolveFamilyForScript(
            defaultChain,
            FontScriptCoverage.Latin,
            _fontRegistry.GetFamilyCoverage,
            _primaryFontFamily);

        using var fgPaint = ImpellerPaint.New();
        using var rootStyle = ImpellerParagraphStyle.New();
        using var pb = _typography.ParagraphBuilderNew();
        if (fgPaint is null || rootStyle is null || pb is null) return null;

        fgPaint.SetColor(ToImpellerColor(colorRgba));
        fgPaint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);

        rootStyle.SetForeground(fgPaint);
        rootStyle.SetFontFamily(rootFamily);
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
                    ? FontFallbackResolver.BuildFallbackChain(span.FontFamily, style.FontFallbackChain, _fontRegistry.Options.DefaultFallbackChain, _primaryFontFamily)
                    : defaultChain;

                AppendScriptSegmentedRun(
                    pb,
                    span.Text,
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
                text,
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

            using var runFg = ImpellerPaint.New();
            using var runStyle = ImpellerParagraphStyle.New();
            if (runFg is null || runStyle is null)
            {
                pb.AddText(slice);
                continue;
            }

            runFg.SetColor(ToImpellerColor(colorRgba));
            runFg.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);
            runStyle.SetForeground(runFg);

            ImpellerPaint? runBg = null;
            try
            {
                if ((backgroundRgba >> 24) != 0)
                {
                    runBg = ImpellerPaint.New();
                    if (runBg is not null)
                    {
                        runBg.SetColor(ToImpellerColor(backgroundRgba));
                        runBg.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);
                        runStyle.SetBackground(runBg);
                    }
                }

                runStyle.SetFontFamily(seg.FontFamily);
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
            finally
            {
                runBg?.Dispose();
            }
        }
    }

    private void ClearTypographyCaches()
    {
        foreach (var p in _nativeParagraphCache.Values) p.Dispose();
        _nativeParagraphCache.Clear();
        foreach (var p in _nativeRichParagraphCache.Values) p.Dispose();
        _nativeRichParagraphCache.Clear();
        _textMetricsCache.Clear();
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

    private sealed class ImpellerTextMeasurer : ITextMeasurer
    {
        private readonly ImpellerRenderBackend _backend;

        public ImpellerTextMeasurer(ImpellerRenderBackend backend)
        {
            _backend = backend;
        }

        public bool IsNativeBacked => !_backend._disposed && _backend._typography is not null;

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

    public GpuCacheStats GetCacheStats()
    {
        var cachedParagraphs = IsNativeGpuActive
            ? (_nativeParagraphCache.Count + _nativeRichParagraphCache.Count)
            : _headlessParagraphCache.Count;
        var cachedLayers = IsNativeGpuActive ? _nativeLayerCache.Count : _headlessLayerVersions.Count;
        var cachedDisplayLists = cachedLayers > 0 ? cachedLayers : (_submittedFrames > 0 ? 1 : 0);
        return new GpuCacheStats(
            BackendName: BackendName,
            CachedDisplayLists: cachedDisplayLists,
            CachedParagraphs: cachedParagraphs,
            CachedTextures: 0,
            EstimatedGpuMemoryBytes: cachedParagraphs * 4096L + cachedLayers * 2048L + _lastCommandCount * 64L,
            DisplayListCacheHits: _displayListCacheHits,
            DisplayListCacheMisses: _displayListCacheMisses);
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

    private static ImpellerGraphicsApi DetectDefaultApi()
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            return ImpellerGraphicsApi.Metal;
        return ImpellerGraphicsApi.Vulkan;
    }

    private void ReleaseGpuResources()
    {
        foreach (var layer in _nativeLayerCache.Values) layer.DisplayList.Dispose();
        _nativeLayerCache.Clear();

        foreach (var p in _nativeParagraphCache.Values) p.Dispose();
        _nativeParagraphCache.Clear();
        foreach (var p in _nativeRichParagraphCache.Values) p.Dispose();
        _nativeRichParagraphCache.Clear();
        _textMetricsCache.Clear();

        // _typography is process-shared (do not dispose per-window).
        _typography = null;
        _fontRegistry.DetachNative();

        // ImpellerVulkanSwapchain owns VkSurfaceKHR and calls vkDestroySurfaceKHR internally during Dispose().
        _swapchain?.Dispose();
        _swapchain = null;

        _context?.Dispose();
        _context = null;
        _vkInstance = 0;
        _hInstance = 0;
        _hwnd = 0;
        _swapchainPhysicalWidth = 0;
        _swapchainPhysicalHeight = 0;
        _isSurfaceMinimized = false;
        _swapchainNeedsRecreate = false;

        _vulkanLoader?.Dispose();
        _vulkanLoader = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseGpuResources();
        _headlessParagraphCache.Clear();
        _headlessLayerVersions.Clear();
    }
}
