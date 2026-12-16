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
public sealed class ImpellerRenderBackend : IRenderBackend
{
    private readonly record struct ParagraphCacheKey(string Text, float FontSize, uint ColorRgba, int LayoutWidthPx);
    private readonly record struct MeasureCacheKey(string Text, float FontSize, int FontWeight, float LineHeight, string Family, int MaxWidthQuarterPx);
    private readonly record struct CachedNativeLayer(uint Version, ImpellerDisplayList DisplayList, int CommandCount);

    private const float UnconstrainedParagraphWidth = 100_000f;

    // Process-shared typography context: avoids re-loading ~20MB system fonts across windows AND works around
    // an upstream Avalonia.NImpeller 3.50.0.7 bug where ImpellerTypographyContext.Dispose() triggers an
    // UnmanagedCallersOnly invalid-call fault in FreeFontData after RegisterFont().
    // These objects are rooted by static fields for the whole process lifetime and are intentionally never
    // disposed; .NET does not run finalizers at process exit, so no explicit SuppressFinalize is needed.
    private static readonly Lock _sharedTypographyLock = new();
    private static ImpellerTypographyContext? _sharedTypography;
    private static readonly List<ImpellerUnmanagedMemory> _sharedFontBuffers = new();
    private static string _sharedPrimaryFontFamily = "Segoe UI";
    private static long _sharedFontBytesLoaded;

    private readonly ImpellerGraphicsApi _graphicsApi;
    private readonly Dictionary<ParagraphCacheKey, ImpellerParagraph> _nativeParagraphCache = new();
    private readonly Dictionary<uint, CachedNativeLayer> _nativeLayerCache = new();
    private readonly Dictionary<uint, uint> _headlessLayerVersions = new();
    private readonly Dictionary<MeasureCacheKey, TextMetrics> _textMetricsCache = new();
    private readonly Dictionary<string, int> _headlessParagraphCache = new(StringComparer.Ordinal);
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
    private string _primaryFontFamily = "Segoe UI";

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
        RenderExecutionMode executionMode = RenderExecutionMode.DualThreadPipelined)
    {
        _graphicsApi = graphicsApi == ImpellerGraphicsApi.Auto ? DetectDefaultApi() : graphicsApi;
        ExecutionMode = executionMode;
        _textMeasurer = new ImpellerTextMeasurer(this);
    }

    /// <summary>Text measurer backed by NImpeller <see cref="ImpellerParagraph"/> metrics when GPU typography is active, falling back cleanly to <see cref="EstimatedTextMeasurer"/> in headless mode.</summary>
    public ITextMeasurer TextMeasurer => _textMeasurer;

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
    public int RegisteredFontCount => _typography is null ? 0 : _sharedFontBuffers.Count;

    /// <summary>Measured startup phase timings captured during the most recent <see cref="AttachWin32VulkanWindow"/> call.</summary>
    public ImpellerStartupTimings StartupTimings => _startupTimings;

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

            (_typography, _primaryFontFamily, var fontReadMs, var fontRegMs, var fontBytes) = GetOrInitializeSharedTypography();

            _startupTimings = new ImpellerStartupTimings(
                VulkanLoaderMs: ElapsedMs(t0, tLoader),
                VulkanContextMs: ElapsedMs(tLoader, tContext),
                SwapchainCreateMs: ElapsedMs(tContext, tSwapchain),
                FontFileReadMs: fontReadMs,
                FontRegisterMs: fontRegMs,
                FontBytesLoaded: fontBytes,
                FontsLoaded: _sharedFontBuffers.Count);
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
                    if (!string.IsNullOrEmpty(cmd.Text))
                    {
                        var layoutWidth = cmd.Rect.Width > 0f ? MathF.Ceiling(cmd.Rect.Width) : UnconstrainedParagraphWidth;
                        var paragraph = GetOrCreateParagraph(cmd.Text, cmd.FontSize, cmd.ColorRgba, layoutWidth);
                        if (paragraph is not null)
                        {
                            var origin = new ImpellerPoint { X = cmd.Rect.X, Y = cmd.Rect.Y };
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

    private ImpellerParagraph? GetOrCreateParagraph(string text, float fontSize, uint colorRgba, float maxWidth)
    {
        if (_typography is null) return null;

        var layoutWidthPx = Math.Max(1, (int)MathF.Ceiling(maxWidth));
        var key = new ParagraphCacheKey(text, fontSize, colorRgba, layoutWidthPx);
        if (_nativeParagraphCache.TryGetValue(key, out var cached))
            return cached;

        // Bound cache size cleanly
        if (_nativeParagraphCache.Count > 512)
        {
            foreach (var p in _nativeParagraphCache.Values) p.Dispose();
            _nativeParagraphCache.Clear();
        }

        var paragraph = BuildNativeParagraph(text, fontSize, colorRgba, layoutWidthPx, fontWeight: 500, lineHeight: 0f, fontFamily: null);
        if (paragraph is not null)
        {
            _nativeParagraphCache[key] = paragraph;
        }
        return paragraph;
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

        var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
        var hasConstraint = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
        var layoutWidth = hasConstraint ? request.MaxWidth : UnconstrainedParagraphWidth;
        var isEmpty = string.IsNullOrEmpty(request.Text);
        var measureText = isEmpty ? " " : request.Text;

        using var paragraph = BuildNativeParagraph(
            measureText,
            fontSize,
            colorRgba: 0xFF000000u,
            layoutWidth,
            request.FontWeight,
            request.LineHeight,
            request.FontFamily);

        if (paragraph is null)
        {
            metrics = default;
            return false;
        }

        var rawHeight = SanitizeNonNegative(paragraph.GetHeight());
        var rawBaseline = SanitizeNonNegative(paragraph.GetAlphabeticBaseline());
        if (isEmpty)
        {
            metrics = new TextMetrics(
                Width: 0f,
                Height: rawHeight > 0f ? rawHeight : fontSize * 1.4f,
                AlphabeticBaseline: rawBaseline > 0f ? rawBaseline : fontSize * 0.8f,
                LineCount: 1,
                MinIntrinsicWidth: 0f,
                MaxIntrinsicWidth: 0f);
            return true;
        }

        var rawWidth = SanitizeNonNegative(paragraph.GetLongestLineWidth());
        var minIntrinsic = SanitizeNonNegative(paragraph.GetMinIntrinsicWidth());
        var maxIntrinsic = SanitizeNonNegative(paragraph.GetMaxIntrinsicWidth());
        var lineCount = Math.Max(1, (int)paragraph.GetLineCount());
        metrics = new TextMetrics(
            Width: hasConstraint ? MathF.Min(layoutWidth, rawWidth) : rawWidth,
            Height: rawHeight,
            AlphabeticBaseline: rawBaseline,
            LineCount: lineCount,
            MinIntrinsicWidth: minIntrinsic,
            MaxIntrinsicWidth: maxIntrinsic);
        return true;
    }

    internal TextMetrics MeasureTextCached(in TextMeasureRequest request)
    {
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

    private ImpellerParagraph? BuildNativeParagraph(
        string text,
        float fontSize,
        uint colorRgba,
        float layoutWidth,
        int fontWeight,
        float lineHeight,
        string? fontFamily)
    {
        if (_typography is null) return null;

        using var fgPaint = ImpellerPaint.New();
        using var style = ImpellerParagraphStyle.New();
        using var pb = _typography.ParagraphBuilderNew();
        if (fgPaint is null || style is null || pb is null) return null;

        fgPaint.SetColor(ToImpellerColor(colorRgba));
        fgPaint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);

        style.SetForeground(fgPaint);
        style.SetFontFamily(string.IsNullOrEmpty(fontFamily) ? _primaryFontFamily : fontFamily);
        style.SetFontSize(fontSize > 0f ? fontSize : 14f);
        style.SetFontWeight(ToImpellerFontWeight(fontWeight));
        if (lineHeight > 0f)
        {
            style.SetHeight(lineHeight);
        }
        style.SetTextAlignment(ImpellerTextAlignment.kImpellerTextAlignmentLeft);
        style.SetTextDirection(ImpellerTextDirection.kImpellerTextDirectionLTR);

        pb.PushStyle(style);
        pb.AddText(text);
        pb.PopStyle();

        return pb.BuildParagraphNew(layoutWidth);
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

    private static (ImpellerTypographyContext Typography, string PrimaryFamily, double FontReadMs, double FontRegisterMs, long FontBytes) GetOrInitializeSharedTypography()
    {
        lock (_sharedTypographyLock)
        {
            if (_sharedTypography is not null)
                return (_sharedTypography, _sharedPrimaryFontFamily, 0.0, 0.0, _sharedFontBytesLoaded);

            var tNew0 = Stopwatch.GetTimestamp();
            var typo = ImpellerTypographyContext.New()
                ?? throw new InvalidOperationException("ImpellerTypographyContext.New() returned null.");
            double fontReadMs = 0.0;
            double fontRegMs = ElapsedMs(tNew0, Stopwatch.GetTimestamp());
            long totalBytes = 0;

            var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (!string.IsNullOrEmpty(fontsDir) && Directory.Exists(fontsDir))
            {
                TryRegisterSharedFont(typo, Path.Combine(fontsDir, "msyh.ttc"), "WowUISans", setPrimary: true, ref fontReadMs, ref fontRegMs, ref totalBytes);
                TryRegisterSharedFont(typo, Path.Combine(fontsDir, "segoeui.ttf"), "WowUISans", setPrimary: _sharedFontBuffers.Count == 0, ref fontReadMs, ref fontRegMs, ref totalBytes);
                TryRegisterSharedFont(typo, Path.Combine(fontsDir, "arial.ttf"), "WowUISans", setPrimary: _sharedFontBuffers.Count == 0, ref fontReadMs, ref fontRegMs, ref totalBytes);
                TryRegisterSharedFont(typo, Path.Combine(fontsDir, "consola.ttf"), "WowUIMono", setPrimary: false, ref fontReadMs, ref fontRegMs, ref totalBytes);
            }

            _sharedFontBytesLoaded = totalBytes;
            _sharedTypography = typo;
            return (_sharedTypography, _sharedPrimaryFontFamily, fontReadMs, fontRegMs, totalBytes);
        }
    }

    private static void TryRegisterSharedFont(
        ImpellerTypographyContext typo,
        string fontPath,
        string familyAlias,
        bool setPrimary,
        ref double fontReadMs,
        ref double fontRegMs,
        ref long totalBytes)
    {
        if (!File.Exists(fontPath)) return;
        try
        {
            var tRead0 = Stopwatch.GetTimestamp();
            var bytes = File.ReadAllBytes(fontPath);
            var tRead1 = Stopwatch.GetTimestamp();
            fontReadMs += ElapsedMs(tRead0, tRead1);

            var mem = new ImpellerUnmanagedMemory(bytes);
            if (typo.RegisterFont(mem, familyAlias))
            {
                _sharedFontBuffers.Add(mem);
                totalBytes += bytes.Length;
                if (setPrimary) _sharedPrimaryFontFamily = familyAlias;
            }
            else
            {
                mem.Dispose();
            }
            fontRegMs += ElapsedMs(tRead1, Stopwatch.GetTimestamp());
        }
        catch
        {
            // Ignore unreadable optional system font
        }
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;

    private void TrackHeadlessStats(DisplayList rootFrameList, DisplayList currentList)
    {
        var commands = currentList.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawText && cmd.Text is not null)
            {
                _headlessParagraphCache.TryAdd($"{cmd.Text}|{cmd.FontSize:F1}", cmd.Text.Length);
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
        var cachedParagraphs = IsNativeGpuActive ? _nativeParagraphCache.Count : _headlessParagraphCache.Count;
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
        _textMetricsCache.Clear();

        // _typography is process-shared (do not dispose per-window).
        _typography = null;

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
