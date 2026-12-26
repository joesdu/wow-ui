using System.Runtime.CompilerServices;
using Avalonia.NImpeller;
using WowUI.Rendering.Abstractions;

[assembly: InternalsVisibleTo("WowUI.Tests")]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.VkMemoryType))]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.VkMemoryHeap))]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.VkPhysicalDeviceMemoryProperties))]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.VulkanSwapchainPixelDecoder))]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.VkWaylandSurfaceCreateInfoKHR))]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.VkXlibSurfaceCreateInfoKHR))]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.VkAndroidSurfaceCreateInfoKHR))]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.UnixVulkanLoader))]
[assembly: TypeForwardedTo(typeof(WowUI.Rendering.Impeller.OpenGlesProcLoader))]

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
/// Platform-neutral, Native-AOT-safe Vulkan surface provider used by <see cref="ImpellerRenderBackend.AttachVulkanSurface(IVulkanSurfaceProvider, int, int, float, bool)"/>
/// and <see cref="ImpellerRenderBackend.ReattachVulkanSurface(IVulkanSurfaceProvider, int, int, float)"/> across Win32, Linux (Wayland/X11), and Android (<c>ANativeWindow</c>).
/// </summary>
public interface IVulkanSurfaceProvider : INativeVulkanSurfaceProvider
{
}

/// <summary>
/// Optional capability implemented by Vulkan surface providers (such as <c>LinuxVulkanSurfaceProvider</c>)
/// supporting direct GPU swapchain readback via <c>VK_IMAGE_USAGE_TRANSFER_SRC_BIT</c> and <c>vkQueuePresentKHR</c>.
/// </summary>
public interface IVulkanSwapchainCaptureHost : INativeVulkanSwapchainCaptureHost
{
}

/// <summary>
/// Platform-neutral, Native-AOT-safe Metal drawable provider backed by a <c>CAMetalLayer</c> on macOS and iOS.
/// </summary>
public interface IMetalDrawableSource : INativeMetalDrawableSource
{
}

/// <summary>
/// Platform-neutral, Native-AOT-safe OpenGL ES framebuffer provider (e.g. Android EGL or Linux GLES fallback)
/// wrapping an existing FBO via <see cref="ImpellerContext.SurfaceCreateWrappedFBONew"/>.
/// </summary>
public interface IOpenGlesFramebufferProvider : INativeOpenGlesFramebufferProvider
{
    /// <summary>Pixel format of the wrapped OpenGL ES framebuffer.</summary>
    ImpellerPixelFormat PixelFormat { get; }

    /// <inheritdoc />
    NativeSurfacePixelFormat INativeOpenGlesFramebufferProvider.SurfacePixelFormat
        => (NativeSurfacePixelFormat)(int)PixelFormat;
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
