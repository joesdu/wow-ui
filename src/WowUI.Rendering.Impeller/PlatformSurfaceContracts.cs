using System.Runtime.CompilerServices;
using Avalonia.NImpeller;
using WowUI.Rendering.Abstractions;

[assembly: InternalsVisibleTo("WowUI.Tests")]

namespace WowUI.Rendering.Impeller;

/// <summary>Active native GPU surface attachment category held by <see cref="ImpellerRenderBackend"/>.</summary>
public enum ImpellerSurfaceKind : byte
{
    None = 0,
    Win32Vulkan = 1,
    Vulkan = 2,
    Metal = 3,
    OpenGLES = 4
}

/// <summary>
/// Platform-neutral, Native-AOT-safe Vulkan surface provider used by <see cref="ImpellerRenderBackend.AttachVulkanSurface"/>
/// and <see cref="ImpellerRenderBackend.ReattachVulkanSurface"/> across Win32, Linux (Wayland/X11), and Android (<c>ANativeWindow</c>).
/// </summary>
public interface IVulkanSurfaceProvider : IDisposable
{
    /// <summary>Human-readable platform surface label (e.g. <c>"Win32"</c>, <c>"Linux-Wayland"</c>, <c>"Linux-X11"</c>, <c>"Android"</c>).</summary>
    string PlatformLabel { get; }

    /// <summary>
    /// Resolves a Vulkan entry point for <see cref="ImpellerContext.CreateVulkanNew(Func{nint, nint, nint}, bool)"/>
    /// from an ASCII null-terminated function name pointer (<c>vkGetInstanceProcAddr</c>).
    /// </summary>
    nint GetInstanceProcAddr(nint instance, nint namePtr);

    /// <summary>
    /// Creates a native <c>VkSurfaceKHR</c> handle for the Impeller-owned <paramref name="vkInstance"/>.
    /// Ownership of the returned handle transfers to Impeller upon successful <c>VulkanSwapchainCreateNew</c>.
    /// </summary>
    nint CreateVulkanSurface(nint vkInstance);
}

/// <summary>
/// Optional capability implemented by Vulkan surface providers (such as <c>LinuxVulkanSurfaceProvider</c>)
/// supporting direct GPU swapchain readback via <c>VK_IMAGE_USAGE_TRANSFER_SRC_BIT</c> and <c>vkQueuePresentKHR</c>.
/// </summary>
public interface IVulkanSwapchainCaptureHost
{
    /// <summary>Registers the active Vulkan device handles returned by <c>ImpellerContext.GetVulkanInfo()</c>.</summary>
    void RegisterDeviceInfo(nint vkInstance, nint physicalDevice, nint logicalDevice, uint graphicsQueueFamilyIndex);

    /// <summary>True when the active swapchain bound to <paramref name="vkSurface"/> supports direct GPU framebuffer readback.</summary>
    bool IsSurfaceCaptureSupported(ulong vkSurface);

    /// <summary>Arms a one-shot direct GPU swapchain readback on the next <c>vkQueuePresentKHR</c> for <paramref name="vkSurface"/>.</summary>
    void ArmSurfaceCapture(ulong vkSurface, int visibleWidth, int visibleHeight);

    /// <summary>Cancels any pending one-shot capture for <paramref name="vkSurface"/>.</summary>
    void CancelSurfaceCapture(ulong vkSurface);

    /// <summary>Retrieves and clears the most recently completed capture for <paramref name="vkSurface"/>.</summary>
    bool TryConsumeSurfaceCapture(ulong vkSurface, out FrameCaptureResult result);

    /// <summary>Drops cached swapchain metadata for <paramref name="vkSurface"/> right before <c>ImpellerVulkanSwapchain.Dispose()</c>.</summary>
    void ForgetSurface(ulong vkSurface);
}

/// <summary>
/// Platform-neutral, Native-AOT-safe Metal drawable provider backed by a <c>CAMetalLayer</c> on macOS and iOS.
/// </summary>
public interface IMetalDrawableSource : IDisposable
{
    /// <summary>
    /// Acquires the next <c>id&lt;CAMetalDrawable&gt;</c> pointer and its physical pixel dimensions for the current frame.
    /// Returns <see langword="false"/> when no drawable is currently available (e.g. window occluded or transitioning).
    /// </summary>
    bool TryAcquireNextDrawable(out nint metalDrawable, out int physicalWidth, out int physicalHeight);

    /// <summary>Releases a previously acquired <c>CAMetalDrawable</c> handle after Impeller presentation finishes.</summary>
    void ReleaseDrawable(nint metalDrawable);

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
/// Platform-neutral, Native-AOT-safe OpenGL ES framebuffer provider (e.g. Android EGL or Linux GLES fallback)
/// wrapping an existing FBO via <see cref="ImpellerContext.SurfaceCreateWrappedFBONew"/>.
/// </summary>
public interface IOpenGlesFramebufferProvider : IDisposable
{
    /// <summary>Resolves an OpenGL ES entry point by ASCII procedure name (<c>eglGetProcAddress</c>).</summary>
    nint GetProcAddress(string procName);

    /// <summary>Target OpenGL ES framebuffer object handle (<c>0</c> for the default window-system backbuffer).</summary>
    ulong FramebufferHandle { get; }

    /// <summary>Pixel format of the wrapped OpenGL ES framebuffer.</summary>
    ImpellerPixelFormat PixelFormat { get; }

    /// <summary>Makes the backing EGL/OpenGL ES context current on the calling Raster thread.</summary>
    bool MakeCurrent();

    /// <summary>
    /// Releases the backing EGL/OpenGL ES context from the calling thread
    /// (e.g. <c>eglMakeCurrent(dpy, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT)</c>)
    /// before migrating execution between threads (such as <see cref="ImpellerRenderBackend.SetExecutionMode"/>)
    /// so the destination thread never encounters <c>EGL_BAD_ACCESS</c>.
    /// </summary>
    void ReleaseCurrent() { }

    /// <summary>Swaps the backing EGL/OpenGL ES window surface buffers after Impeller draws and presents.</summary>
    void SwapBuffers();
}

/// <summary>
/// Internal seam enabling deterministic cross-platform lifecycle testing of <see cref="ImpellerRenderBackend"/>
/// (Vulkan attach/detach-keep-context/reattach, Metal drawable acquire/release/recovery, OpenGL ES FBO wrap)
/// on hosts where target GPU drivers are absent. Production code leaves this null and invokes <c>Avalonia.NImpeller</c> directly.
/// </summary>
internal interface IImpellerSurfaceTestRuntime
{
    bool TryCreateVulkanContext(Func<nint, nint, nint> procResolver, bool enableValidation, out nint contextHandle, out nint vkInstance);
    bool TryCreateVulkanSwapchain(nint contextHandle, nint vkSurfaceKhr, out nint swapchainHandle);
    void DisposeVulkanSwapchain(nint swapchainHandle);
    bool TryDrawAndPresentVulkanSwapchain(nint swapchainHandle, int commandCount, int physicalWidth, int physicalHeight);
    void DestroyVulkanSurfaceOnFailure(IVulkanSurfaceProvider provider, nint vkInstance, nint vkSurfaceKhr);

    bool TryCreateMetalContext(out nint contextHandle);
    bool TryWrapDrawAndPresentMetalDrawable(nint contextHandle, nint metalDrawable, int commandCount, int physicalWidth, int physicalHeight);

    bool TryCreateOpenGlesContext(Func<string, nint> glProcResolver, out nint contextHandle);
    bool TryWrapDrawAndPresentOpenGlesFbo(
        nint contextHandle,
        ulong fboHandle,
        ImpellerPixelFormat pixelFormat,
        int physicalWidth,
        int physicalHeight,
        int commandCount);

    void DisposeContext(nint contextHandle);
}
