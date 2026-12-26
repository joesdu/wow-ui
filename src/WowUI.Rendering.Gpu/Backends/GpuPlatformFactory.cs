global using WowUI.Core;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Platform dispatcher instantiating the native <c>1x</c> hardware GPU device backend and typography engine
/// without third-party dependencies or runtime reflection.
/// </summary>
internal static class GpuPlatformFactory
{
    public static IGpuDeviceBackend CreateDevice(in NativeRenderSurface surface, bool preferUncappedPresent)
    {
        switch (surface.Kind)
        {
            case NativeRenderSurfaceKind.Headless:
                return new HeadlessGpuDevice(in surface, preferUncappedPresent);

            case NativeRenderSurfaceKind.Win32:
                if (OperatingSystem.IsWindows()
                    && Win32D3d11GpuDevice.TryCreate(in surface, preferUncappedPresent, out var d3d11Device))
                {
                    return d3d11Device;
                }
                return new HeadlessGpuDevice(in surface, preferUncappedPresent);

            case NativeRenderSurfaceKind.Metal:
                if ((OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
                    && AppleMetalGpuDevice.TryCreate(in surface, preferUncappedPresent, out var metalDevice))
                {
                    return metalDevice;
                }
                return new HeadlessGpuDevice(in surface, preferUncappedPresent);

            case NativeRenderSurfaceKind.Vulkan:
            case NativeRenderSurfaceKind.OpenGles:
                if ((OperatingSystem.IsLinux()
                        || OperatingSystem.IsAndroid()
                        || surface.OpenGlesProvider is not null
                        || surface.OpenGlesFallbackFactory is not null)
                    && UnixOpenGlesGpuDevice.TryCreate(in surface, preferUncappedPresent, out var glesDevice))
                {
                    return glesDevice;
                }
                return new HeadlessGpuDevice(in surface, preferUncappedPresent);

            case NativeRenderSurfaceKind.WebGl2:
                if (BrowserWebGl2GpuDevice.TryCreate(in surface, preferUncappedPresent, out var webGl2Device))
                {
                    return webGl2Device;
                }
                return new HeadlessGpuDevice(in surface, preferUncappedPresent);

            default:
                return new HeadlessGpuDevice(in surface, preferUncappedPresent);
        }
    }

    public static IGpuTextEngine CreateTextEngine(FontRegistryOptions? options, bool isHeadless, in NativeRenderSurface surface = default)
    {
        if (!isHeadless && BrowserCanvasTextEngine.TryCreate(in surface, options, out var browserCanvasEngine))
        {
            return browserCanvasEngine;
        }

        if (!isHeadless
            && OperatingSystem.IsWindows()
            && Win32DirectWriteTextEngine.TryCreate(options, out var directWriteEngine))
        {
            return directWriteEngine;
        }

        if (!isHeadless
            && (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            && AppleCoreTextEngine.TryCreate(options, out var coreTextEngine))
        {
            return coreTextEngine;
        }

        return new ManagedFallbackTextEngine(options, isHeadless);
    }
}
