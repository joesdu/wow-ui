using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>
/// Linux <see cref="INativeVulkanSurfaceProvider"/> supporting both Wayland (<c>vkCreateWaylandSurfaceKHR</c>)
/// and X11/Xlib (<c>vkCreateXlibSurfaceKHR</c>) via <see cref="UnixVulkanLoader"/>, including direct GPU
/// swapchain framebuffer readback (<see cref="INativeVulkanSwapchainCaptureHost"/>).
/// </summary>
public sealed class LinuxVulkanSurfaceProvider : INativeVulkanSurfaceProvider, INativeVulkanSwapchainCaptureHost
{
    private readonly UnixVulkanLoader _loader;
    private readonly bool _ownsLoader;
    private bool _disposed;

    private LinuxVulkanSurfaceProvider(
        LinuxDisplayServer displayServer,
        nint waylandDisplay,
        nint waylandSurface,
        nint x11Display,
        nuint x11Window,
        UnixVulkanLoader loader,
        bool ownsLoader)
    {
        DisplayServer = displayServer;
        WaylandDisplay = waylandDisplay;
        WaylandSurface = waylandSurface;
        X11Display = x11Display;
        X11Window = x11Window;
        _loader = loader;
        _ownsLoader = ownsLoader;
    }

    public LinuxDisplayServer DisplayServer { get; }
    public nint WaylandDisplay { get; }
    public nint WaylandSurface { get; }
    public nint X11Display { get; }
    public nuint X11Window { get; }

    public string PlatformLabel => DisplayServer == LinuxDisplayServer.Wayland
        ? "Linux-Wayland"
        : "Linux-X11";

    /// <summary>Creates a Wayland Vulkan surface provider bound to <c>wl_display*</c> and <c>wl_surface*</c>.</summary>
    public static LinuxVulkanSurfaceProvider CreateForWayland(
        nint wlDisplay,
        nint wlSurface,
        UnixVulkanLoader? loader = null)
    {
        if (wlDisplay == 0) throw new ArgumentException("wl_display handle cannot be zero.", nameof(wlDisplay));
        if (wlSurface == 0) throw new ArgumentException("wl_surface handle cannot be zero.", nameof(wlSurface));

        var resolvedLoader = loader ?? new UnixVulkanLoader { EnableSwapchainCapture = true };
        return new LinuxVulkanSurfaceProvider(
            LinuxDisplayServer.Wayland,
            wlDisplay,
            wlSurface,
            x11Display: 0,
            x11Window: 0,
            resolvedLoader,
            ownsLoader: loader is null);
    }

    /// <summary>Creates an X11/Xlib Vulkan surface provider bound to X11 <c>Display*</c> and <c>Window</c>.</summary>
    public static LinuxVulkanSurfaceProvider CreateForX11(
        nint xDisplay,
        nuint xWindow,
        UnixVulkanLoader? loader = null)
    {
        if (xDisplay == 0) throw new ArgumentException("X11 Display handle cannot be zero.", nameof(xDisplay));
        if (xWindow == 0) throw new ArgumentException("X11 Window handle cannot be zero.", nameof(xWindow));

        var resolvedLoader = loader ?? new UnixVulkanLoader { EnableSwapchainCapture = true };
        return new LinuxVulkanSurfaceProvider(
            LinuxDisplayServer.X11,
            waylandDisplay: 0,
            waylandSurface: 0,
            xDisplay,
            xWindow,
            resolvedLoader,
            ownsLoader: loader is null);
    }

    /// <summary>Builds the exact <see cref="VkWaylandSurfaceCreateInfoKHR"/> struct used for Wayland surface creation.</summary>
    public VkWaylandSurfaceCreateInfoKHR BuildWaylandCreateInfo()
    {
        if (DisplayServer != LinuxDisplayServer.Wayland)
        {
            throw new InvalidOperationException("This provider is configured for X11, not Wayland.");
        }

        return UnixVulkanLoader.BuildWaylandCreateInfo(WaylandDisplay, WaylandSurface);
    }

    /// <summary>Builds the exact <see cref="VkXlibSurfaceCreateInfoKHR"/> struct used for X11 surface creation.</summary>
    public VkXlibSurfaceCreateInfoKHR BuildXlibCreateInfo()
    {
        if (DisplayServer != LinuxDisplayServer.X11)
        {
            throw new InvalidOperationException("This provider is configured for Wayland, not X11.");
        }

        return UnixVulkanLoader.BuildXlibCreateInfo(X11Display, X11Window);
    }

    public nint GetInstanceProcAddr(nint instance, nint namePtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _loader.GetInstanceProcAddr(instance, namePtr);
    }

    public nint CreateVulkanSurface(nint vkInstance)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return DisplayServer == LinuxDisplayServer.Wayland
            ? _loader.CreateWaylandSurface(vkInstance, WaylandDisplay, WaylandSurface)
            : _loader.CreateXlibSurface(vkInstance, X11Display, X11Window);
    }

    public void RegisterDeviceInfo(nint vkInstance, nint physicalDevice, nint logicalDevice, uint graphicsQueueFamilyIndex)
        => _loader.RegisterDeviceInfo(vkInstance, physicalDevice, logicalDevice, graphicsQueueFamilyIndex);

    public bool IsSurfaceCaptureSupported(ulong vkSurface)
        => _loader.IsSurfaceCaptureSupported(vkSurface);

    public void ArmSurfaceCapture(ulong vkSurface, int visibleWidth, int visibleHeight)
        => _loader.ArmSurfaceCapture(vkSurface, visibleWidth, visibleHeight);

    public void CancelSurfaceCapture(ulong vkSurface)
        => _loader.CancelSurfaceCapture(vkSurface);

    public bool TryConsumeSurfaceCapture(ulong vkSurface, out FrameCaptureResult result)
        => _loader.TryConsumeSurfaceCapture(vkSurface, out result);

    public void ForgetSurface(ulong vkSurface)
        => _loader.ForgetSurface(vkSurface);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsLoader)
        {
            _loader.Dispose();
        }
    }
}
