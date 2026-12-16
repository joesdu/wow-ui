using Avalonia.NImpeller;
using WowUI.Core;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Impeller;

public enum ImpellerGraphicsApi : byte
{
    Auto = 0,
    Metal = 1,
    Vulkan = 2,
    OpenGLES = 3
}

/// <summary>
/// Native GPU rendering backend powered by Flutter Impeller via Avalonia.NImpeller (impeller.h).
/// Supports both real hardware Vulkan Swapchain rendering on Win32 and headless mode for unit tests.
/// </summary>
public sealed class ImpellerRenderBackend : IRenderBackend
{
    private readonly record struct ParagraphCacheKey(string Text, float FontSize, uint ColorRgba, int BucketWidth);

    // Process-shared typography context: avoids re-loading ~20MB system fonts across windows AND works around
    // an upstream Avalonia.NImpeller 3.50.0.7 bug where ImpellerTypographyContext.Dispose() triggers an
    // UnmanagedCallersOnly invalid-call fault in FreeFontData after RegisterFont().
    // These objects are rooted by static fields for the whole process lifetime and are intentionally never
    // disposed; .NET does not run finalizers at process exit, so no explicit SuppressFinalize is needed.
    private static readonly Lock _sharedTypographyLock = new();
    private static ImpellerTypographyContext? _sharedTypography;
    private static readonly List<ImpellerUnmanagedMemory> _sharedFontBuffers = new();
    private static string _sharedPrimaryFontFamily = "Segoe UI";

    private readonly ImpellerGraphicsApi _graphicsApi;
    private readonly Dictionary<ParagraphCacheKey, ImpellerParagraph> _nativeParagraphCache = new();
    private readonly Dictionary<string, int> _headlessParagraphCache = new(StringComparer.Ordinal);

    private Win32VulkanLoader? _vulkanLoader;
    private ImpellerContext? _context;
    private nint _vkInstance;
    private ImpellerVulkanSwapchain? _swapchain;
    private ImpellerTypographyContext? _typography;
    private string _primaryFontFamily = "Segoe UI";

    private int _submittedFrames;
    private int _gpuPresentedFrames;
    private int _lastCommandCount;
    private bool _disposed;

    public ImpellerRenderBackend(
        ImpellerGraphicsApi graphicsApi = ImpellerGraphicsApi.Auto,
        RenderExecutionMode executionMode = RenderExecutionMode.DualThreadPipelined)
    {
        _graphicsApi = graphicsApi == ImpellerGraphicsApi.Auto ? DetectDefaultApi() : graphicsApi;
        ExecutionMode = executionMode;
    }

    public string BackendName => IsNativeGpuActive
        ? $"NImpeller ({_graphicsApi} Live GPU)"
        : $"NImpeller ({_graphicsApi} Headless)";

    public RenderExecutionMode ExecutionMode { get; }
    public bool IsNativeGpuActive => _context is not null && _swapchain is not null;
    public int SubmittedFrames => _submittedFrames;
    public int GpuPresentedFrames => _gpuPresentedFrames;
    public int LastCommandCount => _lastCommandCount;
    public int RegisteredFontCount => _typography is null ? 0 : _sharedFontBuffers.Count;

    /// <summary>
    /// Attaches a real Win32 window (HWND + HINSTANCE) to Flutter Impeller's Vulkan Swapchain.
    /// </summary>
    public void AttachWin32VulkanWindow(nint hInstance, nint hwnd, bool enableValidation = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Win32 Vulkan swapchain attachment is only supported on Windows.");

        ReleaseGpuResources();

        _vulkanLoader = new Win32VulkanLoader();
        Func<nint, nint, nint> procResolver = _vulkanLoader.GetInstanceProcAddr;
        _context = ImpellerContext.CreateVulkanNew(procResolver, enableValidation);
        if (_context is null)
            throw new InvalidOperationException("ImpellerContext.CreateVulkanNew returned null. Verify Vulkan GPU support.");

        var vkInfo = _context.GetVulkanInfo()
            ?? throw new InvalidOperationException("ImpellerContext.GetVulkanInfo() failed after Vulkan context creation.");

        _vkInstance = vkInfo.Vk_instance;
        var rawSurface = _vulkanLoader.CreateWin32Surface(_vkInstance, hInstance, hwnd);
        _swapchain = _context.VulkanSwapchainCreateNew(rawSurface);
        if (_swapchain is null)
        {
            // Only destroy VkSurfaceKHR manually if swapchain creation failed; on success, Impeller takes ownership.
            _vulkanLoader.DestroySurface(_vkInstance, rawSurface);
            throw new InvalidOperationException("ImpellerContext.VulkanSwapchainCreateNew returned null.");
        }

        (_typography, _primaryFontFamily) = GetOrInitializeSharedTypography();
    }

    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _submittedFrames++;
        _lastCommandCount = displayList.CommandCount;

        if (!IsNativeGpuActive || _swapchain is null)
        {
            TrackHeadlessStats(displayList);
            return;
        }

        if (viewportWidth <= 0f || viewportHeight <= 0f)
            return;

        var physWidth = MathF.Max(1f, viewportWidth * scaleFactor);
        var physHeight = MathF.Max(1f, viewportHeight * scaleFactor);
        var cullRect = new ImpellerRect(0, 0, (int)MathF.Ceiling(physWidth), (int)MathF.Ceiling(physHeight));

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
        builder.Scale(scaleFactor, scaleFactor);

        using var fillPaint = ImpellerPaint.New();
        using var strokePaint = ImpellerPaint.New();
        if (fillPaint is null || strokePaint is null) return;

        fillPaint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);
        strokePaint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleStroke);

        // 3. Replay platform-agnostic WowUI DisplayList IR onto Impeller GPU commands
        var commands = displayList.Commands;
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
                        var paragraph = GetOrCreateParagraph(cmd.Text, cmd.FontSize, cmd.ColorRgba, MathF.Max(40f, cmd.Rect.Width));
                        if (paragraph is not null)
                        {
                            var origin = new ImpellerPoint { X = cmd.Rect.X, Y = cmd.Rect.Y };
                            builder.DrawParagraph(paragraph, origin);
                        }
                    }
                    break;
            }
        }

        builder.Restore();

        // 4. Finalize immutable ImpellerDisplayList, draw to Vulkan Swapchain surface, and Present!
        using var nativeDisplayList = builder.CreateDisplayListNew();
        if (nativeDisplayList is null) return;

        using var surface = _swapchain.AcquireNextSurfaceNew();
        if (surface is null)
            return;

        var drawn = surface.DrawDisplayList(nativeDisplayList);
        if (drawn != 0)
        {
            var presented = surface.Present();
            if (presented != 0)
            {
                _gpuPresentedFrames++;
            }
        }
    }

    private ImpellerParagraph? GetOrCreateParagraph(string text, float fontSize, uint colorRgba, float maxWidth)
    {
        if (_typography is null) return null;

        var bucketWidth = Math.Max(64, ((int)MathF.Ceiling(maxWidth) + 15) & ~15);
        var key = new ParagraphCacheKey(text, fontSize, colorRgba, bucketWidth);
        if (_nativeParagraphCache.TryGetValue(key, out var cached))
            return cached;

        // Bound cache size cleanly
        if (_nativeParagraphCache.Count > 512)
        {
            foreach (var p in _nativeParagraphCache.Values) p.Dispose();
            _nativeParagraphCache.Clear();
        }

        using var fgPaint = ImpellerPaint.New();
        using var style = ImpellerParagraphStyle.New();
        using var pb = _typography.ParagraphBuilderNew();
        if (fgPaint is null || style is null || pb is null) return null;

        fgPaint.SetColor(ToImpellerColor(colorRgba));
        fgPaint.SetDrawStyle(ImpellerDrawStyle.kImpellerDrawStyleFill);

        style.SetForeground(fgPaint);
        style.SetFontFamily(_primaryFontFamily);
        style.SetFontSize(fontSize);
        style.SetFontWeight(ImpellerFontWeight.kImpellerFontWeight500);
        style.SetTextAlignment(ImpellerTextAlignment.kImpellerTextAlignmentLeft);
        style.SetTextDirection(ImpellerTextDirection.kImpellerTextDirectionLTR);

        pb.PushStyle(style);
        pb.AddText(text);
        pb.PopStyle();

        var paragraph = pb.BuildParagraphNew(bucketWidth);
        if (paragraph is not null)
        {
            _nativeParagraphCache[key] = paragraph;
        }
        return paragraph;
    }

    private static (ImpellerTypographyContext Typography, string PrimaryFamily) GetOrInitializeSharedTypography()
    {
        lock (_sharedTypographyLock)
        {
            if (_sharedTypography is not null)
                return (_sharedTypography, _sharedPrimaryFontFamily);

            var typo = ImpellerTypographyContext.New()
                ?? throw new InvalidOperationException("ImpellerTypographyContext.New() returned null.");

            var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (!string.IsNullOrEmpty(fontsDir) && Directory.Exists(fontsDir))
            {
                TryRegisterSharedFont(typo, Path.Combine(fontsDir, "msyh.ttc"), "WowUISans", setPrimary: true);
                TryRegisterSharedFont(typo, Path.Combine(fontsDir, "segoeui.ttf"), "WowUISans", setPrimary: _sharedFontBuffers.Count == 0);
                TryRegisterSharedFont(typo, Path.Combine(fontsDir, "arial.ttf"), "WowUISans", setPrimary: _sharedFontBuffers.Count == 0);
                TryRegisterSharedFont(typo, Path.Combine(fontsDir, "consola.ttf"), "WowUIMono", setPrimary: false);
            }

            _sharedTypography = typo;
            return (_sharedTypography, _sharedPrimaryFontFamily);
        }
    }

    private static void TryRegisterSharedFont(ImpellerTypographyContext typo, string fontPath, string familyAlias, bool setPrimary)
    {
        if (!File.Exists(fontPath)) return;
        try
        {
            var bytes = File.ReadAllBytes(fontPath);
            var mem = new ImpellerUnmanagedMemory(bytes);
            if (typo.RegisterFont(mem, familyAlias))
            {
                _sharedFontBuffers.Add(mem);
                if (setPrimary) _sharedPrimaryFontFamily = familyAlias;
            }
            else
            {
                mem.Dispose();
            }
        }
        catch
        {
            // Ignore unreadable optional system font
        }
    }

    private void TrackHeadlessStats(DisplayList displayList)
    {
        var commands = displayList.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawText && cmd.Text is not null)
            {
                _headlessParagraphCache.TryAdd($"{cmd.Text}|{cmd.FontSize:F1}", cmd.Text.Length);
            }
        }
    }

    public GpuCacheStats GetCacheStats()
    {
        var cachedParagraphs = IsNativeGpuActive ? _nativeParagraphCache.Count : _headlessParagraphCache.Count;
        return new GpuCacheStats(
            BackendName: BackendName,
            CachedDisplayLists: _submittedFrames > 0 ? 1 : 0,
            CachedParagraphs: cachedParagraphs,
            CachedTextures: 0,
            EstimatedGpuMemoryBytes: cachedParagraphs * 4096L + _lastCommandCount * 64L);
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
        foreach (var p in _nativeParagraphCache.Values) p.Dispose();
        _nativeParagraphCache.Clear();

        // _typography is process-shared (do not dispose per-window).
        _typography = null;

        // ImpellerVulkanSwapchain owns VkSurfaceKHR and calls vkDestroySurfaceKHR internally during Dispose().
        _swapchain?.Dispose();
        _swapchain = null;

        _context?.Dispose();
        _context = null;
        _vkInstance = 0;

        _vulkanLoader?.Dispose();
        _vulkanLoader = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseGpuResources();
        _headlessParagraphCache.Clear();
    }
}
