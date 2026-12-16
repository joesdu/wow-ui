using System.Runtime.InteropServices;
using System.Text;

namespace WowUI.Rendering.Impeller;

/// <summary>
/// Minimal zero-dependency Vulkan loader binding vulkan-1.dll for ImpellerContext.CreateVulkanNew
/// and creating/destroying native Win32 VkSurfaceKHR handles.
/// </summary>
public sealed unsafe class Win32VulkanLoader : IDisposable
{
    private const uint VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR = 1000009000;
    private readonly nint _vulkanModule;
    private readonly delegate* unmanaged[Stdcall]<nint, nint, nint> _vkGetInstanceProcAddr;
    private bool _disposed;

    public Win32VulkanLoader()
    {
        if (!NativeLibrary.TryLoad("vulkan-1.dll", out _vulkanModule))
        {
            throw new DllNotFoundException("Unable to load vulkan-1.dll. Ensure a Vulkan-capable GPU driver is installed.");
        }

        var procPtr = NativeLibrary.GetExport(_vulkanModule, "vkGetInstanceProcAddr");
        _vkGetInstanceProcAddr = (delegate* unmanaged[Stdcall]<nint, nint, nint>)procPtr;
    }

    /// <summary>Zero-allocation proc address resolver passed directly into ImpellerContext.CreateVulkanNew.</summary>
    public nint GetInstanceProcAddr(nint vkInstance, nint procNameUtf8)
        => _vkGetInstanceProcAddr(vkInstance, procNameUtf8);

    public nint GetInstanceProcAddr(nint vkInstance, string procName)
    {
        var bytes = Encoding.ASCII.GetBytes(procName + "\0");
        fixed (byte* p = bytes)
        {
            return _vkGetInstanceProcAddr(vkInstance, (nint)p);
        }
    }

    public nint CreateWin32Surface(nint vkInstance, nint hInstance, nint hwnd)
    {
        var createFnPtr = GetInstanceProcAddr(vkInstance, "vkCreateWin32SurfaceKHR");
        if (createFnPtr == 0)
            throw new InvalidOperationException("vkCreateWin32SurfaceKHR could not be resolved from the Impeller VkInstance.");

        var createFn = (delegate* unmanaged[Stdcall]<nint, VkWin32SurfaceCreateInfoKHR*, nint, nint*, int>)createFnPtr;
        var createInfo = new VkWin32SurfaceCreateInfoKHR
        {
            sType = VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR,
            pNext = 0,
            flags = 0,
            hinstance = hInstance,
            hwnd = hwnd
        };

        nint surface = 0;
        var result = createFn(vkInstance, &createInfo, 0, &surface);
        if (result != 0 || surface == 0)
            throw new InvalidOperationException($"vkCreateWin32SurfaceKHR failed with VkResult={result}.");

        return surface;
    }

    public void DestroySurface(nint vkInstance, nint vkSurface)
    {
        if (vkInstance == 0 || vkSurface == 0) return;
        var destroyFnPtr = GetInstanceProcAddr(vkInstance, "vkDestroySurfaceKHR");
        if (destroyFnPtr == 0) return;

        var destroyFn = (delegate* unmanaged[Stdcall]<nint, nint, nint, void>)destroyFnPtr;
        destroyFn(vkInstance, vkSurface, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_vulkanModule != 0)
        {
            NativeLibrary.Free(_vulkanModule);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkWin32SurfaceCreateInfoKHR
    {
        public uint sType;
        public nint pNext;
        public uint flags;
        public nint hinstance;
        public nint hwnd;
    }
}
