using WowUI.Core;

namespace WowUI.Rendering.Abstractions;

/// <summary>Pixel format of a native surface or wrapped OpenGL ES framebuffer.</summary>
public enum NativeSurfacePixelFormat : int
{
    /// <summary>8-bit per channel RGBA (<c>R8G8B8A8</c>).</summary>
    Rgba8888 = 0,

    /// <summary>8-bit per channel BGRA (<c>B8G8R8A8</c>).</summary>
    Bgra8888 = 1
}

/// <summary>
/// Platform-neutral, Native-AOT-safe Vulkan surface provider implemented by native window hosts
/// across Win32, Linux (Wayland/X11), and Android (<c>ANativeWindow</c>).
/// </summary>
public interface INativeVulkanSurfaceProvider : IDisposable
{
    /// <summary>Human-readable platform surface label (e.g. <c>"Win32"</c>, <c>"Linux-Wayland"</c>, <c>"Linux-X11"</c>, <c>"Android"</c>).</summary>
    string PlatformLabel { get; }

    /// <summary>Resolves a Vulkan entry point from an ASCII null-terminated function name pointer (<c>vkGetInstanceProcAddr</c>).</summary>
    nint GetInstanceProcAddr(nint instance, nint namePtr);

    /// <summary>Creates a native <c>VkSurfaceKHR</c> handle for <paramref name="vkInstance"/>.</summary>
    nint CreateVulkanSurface(nint vkInstance);
}

/// <summary>
/// Optional capability implemented by Vulkan surface providers supporting direct GPU swapchain readback
/// via <c>VK_IMAGE_USAGE_TRANSFER_SRC_BIT</c> and <c>vkQueuePresentKHR</c>.
/// </summary>
public interface INativeVulkanSwapchainCaptureHost
{
    /// <summary>Registers the active Vulkan device handles for swapchain capture.</summary>
    void RegisterDeviceInfo(nint vkInstance, nint physicalDevice, nint logicalDevice, uint graphicsQueueFamilyIndex);

    /// <summary>True when the active swapchain bound to <paramref name="vkSurface"/> supports direct GPU framebuffer readback.</summary>
    bool IsSurfaceCaptureSupported(ulong vkSurface);

    /// <summary>Arms a one-shot direct GPU swapchain readback on the next <c>vkQueuePresentKHR</c> for <paramref name="vkSurface"/>.</summary>
    void ArmSurfaceCapture(ulong vkSurface, int visibleWidth, int visibleHeight);

    /// <summary>Cancels any pending one-shot capture for <paramref name="vkSurface"/>.</summary>
    void CancelSurfaceCapture(ulong vkSurface);

    /// <summary>Retrieves and clears the most recently completed capture for <paramref name="vkSurface"/>.</summary>
    bool TryConsumeSurfaceCapture(ulong vkSurface, out FrameCaptureResult result);

    /// <summary>Drops cached swapchain metadata for <paramref name="vkSurface"/> before swapchain teardown.</summary>
    void ForgetSurface(ulong vkSurface);
}

/// <summary>
/// Platform-neutral, Native-AOT-safe Metal drawable provider backed by a <c>CAMetalLayer</c> on macOS and iOS.
/// </summary>
public interface INativeMetalDrawableSource : IDisposable
{
    /// <summary>Optional underlying Objective-C <c>CAMetalLayer*</c> handle when directly accessible.</summary>
    nint MetalLayerHandle => 0;

    /// <summary>
    /// Acquires the next <c>id&lt;CAMetalDrawable&gt;</c> pointer and its physical pixel dimensions for the current frame.
    /// Returns <see langword="false"/> when no drawable is currently available.
    /// </summary>
    bool TryAcquireNextDrawable(out nint metalDrawable, out int physicalWidth, out int physicalHeight);

    /// <summary>Releases a previously acquired <c>CAMetalDrawable</c> handle after presentation finishes.</summary>
    void ReleaseDrawable(nint metalDrawable);

    /// <summary>Releases a drawable, skipping redundant provider readback if the renderer already copied this frame.</summary>
    void ReleaseDrawable(nint metalDrawable, bool capturedByRenderer) => ReleaseDrawable(metalDrawable);

    /// <summary>Updates the underlying <c>CAMetalLayer</c> drawable size and Retina <c>contentsScale</c>.</summary>
    void OnDrawableResize(int physicalWidth, int physicalHeight, float scaleFactor);

    /// <summary>True when this drawable source supports GPU texture readback via <see cref="RequestNextFrameCapture"/>.</summary>
    bool SupportsFrameCapture => false;

    /// <summary>Arms a one-shot GPU framebuffer readback on the next presented Metal drawable.</summary>
    void RequestNextFrameCapture() { }

    /// <summary>Consumes the most recently captured BGRA8888 Metal framebuffer, if available.</summary>
    bool TryConsumeCapturedFrame(out byte[] bgraPixels, out int width, out int height)
    {
        bgraPixels = [];
        width = 0;
        height = 0;
        return false;
    }

    /// <summary>Diagnostic reason from the most recent failed GPU capture attempt, if any.</summary>
    string? LastCaptureFailureReason => null;
}

/// <summary>
/// Platform-neutral, Native-AOT-safe OpenGL ES framebuffer provider (e.g. Android EGL or Linux GLES fallback).
/// </summary>
public interface INativeOpenGlesFramebufferProvider : IDisposable
{
    /// <summary>Resolves an OpenGL ES entry point by ASCII procedure name (<c>eglGetProcAddress</c>).</summary>
    nint GetProcAddress(string procName);

    /// <summary>Target OpenGL ES framebuffer object handle (<c>0</c> for the default window-system backbuffer).</summary>
    ulong FramebufferHandle { get; }

    /// <summary>Pixel format of the wrapped OpenGL ES framebuffer.</summary>
    NativeSurfacePixelFormat SurfacePixelFormat => NativeSurfacePixelFormat.Rgba8888;

    /// <summary>Makes the backing EGL/OpenGL ES context current on the calling thread.</summary>
    bool MakeCurrent();

    /// <summary>Releases the backing EGL/OpenGL ES context from the calling thread before migrating threads.</summary>
    void ReleaseCurrent() { }

    /// <summary>Swaps the backing EGL/OpenGL ES window surface buffers after drawing completes.</summary>
    void SwapBuffers();
}

/// <summary>Physical-pixel metrics returned when rasterizing a single grapheme cluster via the host OS native font stack.</summary>
public readonly record struct WebGl2SystemGlyphMetrics(
    int PixelWidth,
    int PixelHeight,
    float BearingXPhys,
    float BearingYPhys,
    float AdvanceXPhys,
    bool IsColorRgba);

/// <summary>
/// Platform-neutral, Native-AOT-safe host system typography bridge enabling <c>WowUI.Rendering.Gpu</c>
/// to measure and rasterize monochrome (<c>R8</c>) and color emoji (<c>RGBA8</c>) glyphs using the
/// operating system's native font shaping and fallback cascade (e.g., Android Minikin/HarfBuzz/Skia or Browser Canvas2D).
/// </summary>
public interface INativeSystemTypographyBridge
{
    /// <summary>True when native OS font shaping and glyph rasterization are currently available.</summary>
    bool SupportsSystemTypography { get; }

    /// <summary>Measures single-line text advance width in pixels using the host OS font stack.</summary>
    float MeasureSystemTextAdvance(string text, string fontFamily, float fontSizePx, int fontWeight, bool italic);

    /// <summary>
    /// Queries typographic vertical metrics (<paramref name="ascentPx"/> above the alphabetic baseline,
    /// <paramref name="descentPx"/> below the alphabetic baseline, and inter-line <paramref name="lineGapPx"/>)
    /// in pixels for <paramref name="fontSizePx"/> using the host OS native font stack.
    /// </summary>
    bool TryGetSystemFontVerticalMetrics(
        string fontFamily,
        float fontSizePx,
        int fontWeight,
        bool italic,
        out float ascentPx,
        out float descentPx,
        out float lineGapPx)
    {
        ascentPx = 0f;
        descentPx = 0f;
        lineGapPx = 0f;
        return false;
    }

    /// <summary>
    /// Rasterizes a single grapheme cluster (<c>R8</c> coverage mask for monochrome text or premultiplied <c>RGBA8</c> for color emoji)
    /// at physical pixel resolution using the host OS font engine into <paramref name="destinationBuffer"/>.
    /// </summary>
    bool TryRasterizeSystemGlyph(
        string clusterText,
        string fontFamily,
        float fontSizePhysPx,
        int fontWeight,
        bool italic,
        Span<byte> destinationBuffer,
        out WebGl2SystemGlyphMetrics metrics);
}

/// <summary>Process-wide ambient registry for optional platform-native system typography bridges (such as Android NDK/Skia typography).</summary>
public static class NativeSystemTypographyRegistry
{
    /// <summary>Gets or sets the process-wide default <see cref="INativeSystemTypographyBridge"/> for live non-headless GPU backends.</summary>
    public static INativeSystemTypographyBridge? DefaultBridge
    {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value);
    }
}

/// <summary>
/// Platform-neutral, Native-AOT / WASM-safe browser WebGL 2.0 &amp; Canvas2D system typography bridge
/// enabling <c>WowUI.Rendering.Gpu</c> to drive browser WebGL2 hardware SDF batches and native OS font
/// rasterization (<c>0 KB</c> font download) without referencing <c>SkiaSharp</c> or <c>WowUI.Platform.Browser</c>.
/// </summary>
public interface INativeWebGl2GpuBridge : INativeSystemTypographyBridge
{
    /// <summary>True when a live browser WebGL 2.0 context (or deterministic WebGL2 mock) is available for GPU batch execution.</summary>
    bool IsLiveWebGl2Available { get; }

    /// <summary>True when native browser <c>OffscreenCanvas</c> / <c>Canvas2D</c> system font shaping and glyph rasterization are available.</summary>
    bool SupportsCanvasTypography => false;

    bool INativeSystemTypographyBridge.SupportsSystemTypography => SupportsCanvasTypography;

    /// <summary>True when the active WebGL2 framebuffer supports pixel readback capture.</summary>
    bool SupportsWebGl2Readback => false;

    /// <summary>Compiles and links the WebGL 2.0 (<c>#version 300 es</c>) analytical SDF shader program.</summary>
    bool InitializeWebGl2Pipeline(string vertexShaderGlslEs300, string fragmentShaderGlslEs300);

    /// <summary>Updates the WebGL 2.0 canvas viewport and DPR metadata.</summary>
    void ResizeWebGl2Viewport(int physicalWidth, int physicalHeight, float devicePixelRatio);

    /// <summary>Uploads or sub-updates the shared <c>R8</c> (<paramref name="isColorRgba"/> = false) or premultiplied <c>RGBA8</c> (<paramref name="isColorRgba"/> = true) atlas texture.</summary>
    void UploadWebGl2Atlas(
        bool isColorRgba,
        int fullWidth,
        int fullHeight,
        ReadOnlySpan<byte> fullPixels,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        uint version);

    /// <summary>Creates or updates an external premultiplied <c>RGBA8</c> GPU texture and returns its non-zero handle.</summary>
    ulong UploadWebGl2Texture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888);

    /// <summary>Deletes a previously uploaded external WebGL 2.0 texture.</summary>
    void ReleaseWebGl2Texture(ulong textureHandle);

    /// <summary>
    /// Executes all offscreen <c>SaveLayer</c> passes and root instanced SDF draw batches for one frame in a single call,
    /// optionally reading back <c>RGBA8888</c> pixels into <paramref name="capturedRgbaPixels"/> when <paramref name="captureFrame"/> is true.
    /// </summary>
    bool SubmitWebGl2FrameBatches(
        ReadOnlySpan<byte> rootInstancesBytes,
        int rootInstanceCount,
        ReadOnlySpan<byte> batchesBytes,
        int totalBatchCount,
        int rootBatchStart,
        int rootBatchCount,
        ReadOnlySpan<byte> offscreenInstancesBytes,
        int offscreenInstanceCount,
        ReadOnlySpan<byte> offscreenPassesBytes,
        int offscreenPassCount,
        uint clearColorRgba,
        int viewportPhysicalWidth,
        int viewportPhysicalHeight,
        bool captureFrame,
        out byte[]? capturedRgbaPixels);

    /// <summary>Releases transient offscreen FBOs and shrinkable GPU buffers.</summary>
    void TrimWebGl2Resources() { }

    /// <summary>Measures single-line text advance width in pixels using the browser's native OS font stack (<c>Canvas2D.measureText</c>).</summary>
    float INativeSystemTypographyBridge.MeasureSystemTextAdvance(string text, string fontFamily, float fontSizePx, int fontWeight, bool italic)
        => MeasureSystemTextAdvance(text, fontFamily, fontSizePx, fontWeight, italic);

    /// <summary>Measures single-line text advance width in pixels using the browser's native OS font stack (<c>Canvas2D.measureText</c>).</summary>
    new float MeasureSystemTextAdvance(string text, string fontFamily, float fontSizePx, int fontWeight, bool italic) => -1f;

    /// <summary>Queries typographic vertical metrics in pixels using the browser's native OS font stack.</summary>
    bool INativeSystemTypographyBridge.TryGetSystemFontVerticalMetrics(
        string fontFamily,
        float fontSizePx,
        int fontWeight,
        bool italic,
        out float ascentPx,
        out float descentPx,
        out float lineGapPx)
        => TryGetSystemFontVerticalMetrics(fontFamily, fontSizePx, fontWeight, italic, out ascentPx, out descentPx, out lineGapPx);

    /// <summary>Queries typographic vertical metrics in pixels using the browser's native OS font stack.</summary>
    new bool TryGetSystemFontVerticalMetrics(
        string fontFamily,
        float fontSizePx,
        int fontWeight,
        bool italic,
        out float ascentPx,
        out float descentPx,
        out float lineGapPx)
    {
        ascentPx = 0f;
        descentPx = 0f;
        lineGapPx = 0f;
        return false;
    }

    /// <summary>
    /// Rasterizes a single grapheme cluster (<c>R8</c> coverage mask for monochrome text or premultiplied <c>RGBA8</c> for color emoji)
    /// at physical pixel resolution using the browser's native OS font engine into <paramref name="destinationBuffer"/>.
    /// </summary>
    bool INativeSystemTypographyBridge.TryRasterizeSystemGlyph(
        string clusterText,
        string fontFamily,
        float fontSizePhysPx,
        int fontWeight,
        bool italic,
        Span<byte> destinationBuffer,
        out WebGl2SystemGlyphMetrics metrics)
        => TryRasterizeSystemGlyph(clusterText, fontFamily, fontSizePhysPx, fontWeight, italic, destinationBuffer, out metrics);

    /// <summary>
    /// Rasterizes a single grapheme cluster (<c>R8</c> coverage mask for monochrome text or premultiplied <c>RGBA8</c> for color emoji)
    /// at physical pixel resolution using the browser's native OS font engine into <paramref name="destinationBuffer"/>.
    /// </summary>
    new bool TryRasterizeSystemGlyph(
        string clusterText,
        string fontFamily,
        float fontSizePhysPx,
        int fontWeight,
        bool italic,
        Span<byte> destinationBuffer,
        out WebGl2SystemGlyphMetrics metrics)
    {
        metrics = default;
        return false;
    }
}

/// <summary>Win32 native surface handles and DirectComposition presentation metadata.</summary>
public readonly record struct Win32RenderSurface(
    nint HInstance,
    nint Hwnd,
    nint PresentationHwnd,
    bool IsDirectCompositionActive,
    nint DirectCompositionTargetVisual = 0)
{
    /// <summary> Optional callback binding an <c>IDXGISwapChain1*</c> directly onto the window's DirectComposition visual. </summary>
    public Func<nint, bool>? BindDirectCompositionSwapChain { get; init; }
}

/// <summary>Discriminant identifying the active native window/surface family passed to an <see cref="IWowUIRenderBackendFactory"/>.</summary>
public enum NativeRenderSurfaceKind : byte
{
    Headless = 0,
    Win32 = 1,
    Metal = 2,
    Vulkan = 3,
    OpenGles = 4,
    WebGl2 = 5
}

/// <summary>
/// Backend-agnostic description of a native window, mobile view, or browser WebGL2 canvas surface used by pluggable rendering engines
/// (<c>WowUI.Rendering.Gpu</c>, <c>WowUI.Rendering.Impeller</c>, <c>WowUI.Rendering.Web</c>, or custom user <see cref="IWowUIRenderBackendFactory"/> implementations).
/// </summary>
public readonly struct NativeRenderSurface
{
    public NativeRenderSurfaceKind Kind { get; init; }
    public int PhysicalWidth { get; init; }
    public int PhysicalHeight { get; init; }
    public int BackingPhysicalWidth { get; init; }
    public int BackingPhysicalHeight { get; init; }
    public float ScaleFactor { get; init; }
    public Win32RenderSurface Win32 { get; init; }
    public INativeMetalDrawableSource? MetalSource { get; init; }
    public INativeVulkanSurfaceProvider? VulkanProvider { get; init; }
    public INativeOpenGlesFramebufferProvider? OpenGlesProvider { get; init; }
    public Func<INativeOpenGlesFramebufferProvider?>? OpenGlesFallbackFactory { get; init; }
    public INativeWebGl2GpuBridge? WebGl2Bridge { get; init; }
    public INativeSystemTypographyBridge? SystemTypographyBridge { get; init; }

    public static NativeRenderSurface CreateHeadless(int physicalWidth = 1280, int physicalHeight = 720, float scaleFactor = 1f) => new()
    {
        Kind = NativeRenderSurfaceKind.Headless,
        PhysicalWidth = physicalWidth,
        PhysicalHeight = physicalHeight,
        ScaleFactor = scaleFactor > 0f ? scaleFactor : 1f
    };

    public static NativeRenderSurface CreateWin32(
        in Win32RenderSurface win32,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        int backingPhysicalWidth = 0,
        int backingPhysicalHeight = 0) => new()
    {
        Kind = NativeRenderSurfaceKind.Win32,
        Win32 = win32,
        PhysicalWidth = physicalWidth,
        PhysicalHeight = physicalHeight,
        BackingPhysicalWidth = backingPhysicalWidth,
        BackingPhysicalHeight = backingPhysicalHeight,
        ScaleFactor = scaleFactor > 0f ? scaleFactor : 1f
    };

    public static NativeRenderSurface CreateMetal(
        INativeMetalDrawableSource metalSource,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor) => new()
    {
        Kind = NativeRenderSurfaceKind.Metal,
        MetalSource = metalSource,
        PhysicalWidth = physicalWidth,
        PhysicalHeight = physicalHeight,
        ScaleFactor = scaleFactor > 0f ? scaleFactor : 1f
    };

    public static NativeRenderSurface CreateVulkan(
        INativeVulkanSurfaceProvider vulkanProvider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        Func<INativeOpenGlesFramebufferProvider?>? openGlesFallbackFactory = null) => new()
    {
        Kind = NativeRenderSurfaceKind.Vulkan,
        VulkanProvider = vulkanProvider,
        OpenGlesFallbackFactory = openGlesFallbackFactory,
        PhysicalWidth = physicalWidth,
        PhysicalHeight = physicalHeight,
        ScaleFactor = scaleFactor > 0f ? scaleFactor : 1f
    };

    public static NativeRenderSurface CreateOpenGles(
        INativeOpenGlesFramebufferProvider openGlesProvider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor) => new()
    {
        Kind = NativeRenderSurfaceKind.OpenGles,
        OpenGlesProvider = openGlesProvider,
        PhysicalWidth = physicalWidth,
        PhysicalHeight = physicalHeight,
        ScaleFactor = scaleFactor > 0f ? scaleFactor : 1f
    };

    public static NativeRenderSurface CreateWebGl2(
        INativeWebGl2GpuBridge webGl2Bridge,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor) => new()
    {
        Kind = NativeRenderSurfaceKind.WebGl2,
        WebGl2Bridge = webGl2Bridge,
        PhysicalWidth = physicalWidth,
        PhysicalHeight = physicalHeight,
        ScaleFactor = scaleFactor > 0f ? scaleFactor : 1f
    };
}

/// <summary>Common creation parameters forwarded by desktop, mobile, and browser hosts when instantiating an <see cref="IRenderBackend"/>.</summary>
public readonly record struct RenderBackendCreationOptions(
    RenderExecutionMode ExecutionMode = RenderExecutionMode.DualThreadPipelined,
    FontRegistryOptions? Fonts = null,
    long MaxTextureCacheBytes = -1L,
    bool TrimCachesOnMinimize = true,
    bool PreferUncappedPresentMode = false,
    bool EnableValidation = false);

/// <summary>
/// Pluggable rendering engine factory registered via <c>builder.UseGpuRenderer()</c>, <c>builder.UseImpeller()</c>,
/// <c>builder.UseSkiaWasm()</c>, or <c>builder.UseRenderBackend(...)</c>. Allows applications across all 6 platforms
/// to swap GPU rendering engines or supply custom ones.
/// </summary>
public interface IWowUIRenderBackendFactory
{
    /// <summary>Human-readable engine identifier (e.g. <c>"WowUI.Gpu"</c>, <c>"NImpeller"</c>, <c>"SkiaWasm"</c>, or custom name).</summary>
    string EngineName { get; }

    /// <summary>
    /// True when this backend natively prefers a Vulkan <c>VkSurfaceKHR</c> over an <c>EGLSurface</c> on multi-API hosts
    /// such as Android (true for <c>NImpeller</c>, false for OpenGL ES 3.0 <c>WowUI.Gpu</c>).
    /// </summary>
    bool PreferNativeVulkan => false;

    /// <summary>Creates an <see cref="IRenderBackend"/> attached to <paramref name="surface"/> (or unattached if <see cref="NativeRenderSurfaceKind.Headless"/>).</summary>
    IRenderBackend CreateBackend(in NativeRenderSurface surface, in RenderBackendCreationOptions options);

    /// <summary>
    /// Attaches or reattaches <paramref name="surface"/> onto an existing <paramref name="backend"/> created by this factory
    /// (used for deferred mobile surface creation and <c>SurfaceDestroyed</c> -&gt; <c>SurfaceRecreated</c> recovery).
    /// </summary>
    void AttachSurface(IRenderBackend backend, in NativeRenderSurface surface) { }
}

/// <summary>
/// Backend-agnostic registry mapping Win32 presentation HWNDs to their attached <see cref="IRenderBackend"/>
/// so <c>Win32NativeWindow</c> can perform direct GPU surface frame capture without coupling to a specific backend package.
/// </summary>
public static class Win32SurfaceCaptureRegistry
{
    private readonly record struct Entry(nint PresentationHwnd, IRenderBackend Backend);

    private static readonly Lock s_lock = new();
    private static Entry[] s_entries = [];
    private static int s_count;

    /// <summary>Registers <paramref name="backend"/> as the active GPU surface capture provider for <paramref name="presentationHwnd"/>.</summary>
    public static void Register(nint presentationHwnd, IRenderBackend backend)
    {
        if (presentationHwnd == 0 || backend is null) return;
        lock (s_lock)
        {
            for (var i = 0; i < s_count; i++)
            {
                if (s_entries[i].PresentationHwnd == presentationHwnd)
                {
                    s_entries[i] = new Entry(presentationHwnd, backend);
                    return;
                }
            }

            if (s_count == s_entries.Length)
            {
                Array.Resize(ref s_entries, s_entries.Length == 0 ? 4 : s_entries.Length * 2);
            }
            s_entries[s_count++] = new Entry(presentationHwnd, backend);
        }
    }

    /// <summary>Unregisters <paramref name="backend"/> for <paramref name="presentationHwnd"/> when its surface detaches or disposes.</summary>
    public static void Unregister(nint presentationHwnd, IRenderBackend backend)
    {
        if (presentationHwnd == 0) return;
        lock (s_lock)
        {
            for (var i = s_count - 1; i >= 0; i--)
            {
                if (s_entries[i].PresentationHwnd == presentationHwnd
                    && ReferenceEquals(s_entries[i].Backend, backend))
                {
                    s_entries[i] = s_entries[--s_count];
                    s_entries[s_count] = default;
                }
            }
        }
    }

    /// <summary>Attempts to capture the most recently presented GPU frame for <paramref name="presentationHwnd"/>.</summary>
    public static bool TryCaptureAttachedSurface(nint presentationHwnd, out FrameCaptureResult result)
    {
        if (presentationHwnd == 0)
        {
            result = FrameCaptureResult.Failure("Invalid Win32 presentation HWND (0).");
            return false;
        }

        IRenderBackend? target = null;
        lock (s_lock)
        {
            for (var i = 0; i < s_count; i++)
            {
                if (s_entries[i].PresentationHwnd == presentationHwnd)
                {
                    target = s_entries[i].Backend;
                    break;
                }
            }
        }

        if (target is null)
        {
            result = FrameCaptureResult.Failure("No live GPU render backend is registered for this window.");
            return false;
        }

        return target.TryCapturePresentedFrame(out result);
    }
}
