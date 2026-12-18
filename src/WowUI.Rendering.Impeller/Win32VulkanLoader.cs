using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace WowUI.Rendering.Impeller;

/// <summary>
/// Minimal zero-dependency Vulkan loader binding vulkan-1.dll for ImpellerContext.CreateVulkanNew
/// and creating/destroying native Win32 VkSurfaceKHR handles.
/// Supports optional <c>VK_PRESENT_MODE_MAILBOX_KHR</c> / <c>IMMEDIATE_KHR</c> swapchain negotiation
/// so 120 Hz / 240 Hz / uncapped pacing works tear-free even when Impeller requests <c>FIFO_KHR</c>.
/// </summary>
public sealed unsafe class Win32VulkanLoader : IDisposable
{
    private const uint VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR = 1000009000;
    private const uint VK_PRESENT_MODE_IMMEDIATE_KHR = 0;
    private const uint VK_PRESENT_MODE_MAILBOX_KHR = 1;
    private const uint VK_PRESENT_MODE_FIFO_KHR = 2;

    private static nint s_realGetDeviceProcAddr;
    private static nint s_realCreateSwapchainKhr;
    private static readonly ConcurrentDictionary<nint, nint> s_deviceCreateSwapchainMap = new();
    private static readonly ConcurrentDictionary<nint, uint> s_deviceVerifiedPresentMode = new();
    private static int s_preferUncappedPresent;
    private static int s_lastPresentMode = (int)VK_PRESENT_MODE_FIFO_KHR;
    private static uint s_lastMinImageCount;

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

    /// <summary>
    /// When true, newly created Vulkan swapchains negotiate <c>VK_PRESENT_MODE_MAILBOX_KHR</c>
    /// (tear-free triple-buffered high-refresh) or <c>IMMEDIATE_KHR</c>, falling back cleanly to <c>FIFO_KHR</c>.
    /// </summary>
    public bool PreferUncappedPresentMode
    {
        get => Volatile.Read(ref s_preferUncappedPresent) != 0;
        set => Volatile.Write(ref s_preferUncappedPresent, value ? 1 : 0);
    }

    /// <summary>Human-readable name of the most recently created Vulkan swapchain present mode.</summary>
    public string LastPresentModeName => (uint)Volatile.Read(ref s_lastPresentMode) switch
    {
        VK_PRESENT_MODE_MAILBOX_KHR => $"MAILBOX/{Volatile.Read(ref s_lastMinImageCount)}buf",
        VK_PRESENT_MODE_IMMEDIATE_KHR => $"IMMEDIATE/{Volatile.Read(ref s_lastMinImageCount)}buf",
        _ => $"FIFO/{Volatile.Read(ref s_lastMinImageCount)}buf"
    };

    /// <summary>Zero-allocation proc address resolver passed directly into ImpellerContext.CreateVulkanNew.</summary>
    public nint GetInstanceProcAddr(nint vkInstance, nint procNameUtf8)
    {
        var real = _vkGetInstanceProcAddr(vkInstance, procNameUtf8);
        if (real == 0 || procNameUtf8 == 0) return real;

        var nameSpan = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)procNameUtf8);
        if (nameSpan.SequenceEqual("vkGetDeviceProcAddr"u8))
        {
            Volatile.Write(ref s_realGetDeviceProcAddr, real);
            return (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint>)&InterceptGetDeviceProcAddr;
        }

        if (nameSpan.SequenceEqual("vkCreateSwapchainKHR"u8))
        {
            Volatile.Write(ref s_realCreateSwapchainKhr, real);
            return (nint)(delegate* unmanaged[Stdcall]<nint, VkSwapchainCreateInfoKHR*, nint, ulong*, int>)&InterceptCreateSwapchainKHR;
        }

        return real;
    }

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

        var createFn = (delegate* unmanaged[Stdcall]<nint, VkWin32SurfaceCreateInfoKHR*, nint, ulong*, int>)createFnPtr;
        var createInfo = new VkWin32SurfaceCreateInfoKHR
        {
            sType = VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR,
            pNext = 0,
            flags = 0,
            hinstance = hInstance,
            hwnd = hwnd
        };

        ulong surface = 0;
        var result = createFn(vkInstance, &createInfo, 0, &surface);
        if (result != 0 || surface == 0)
            throw new InvalidOperationException($"vkCreateWin32SurfaceKHR failed with VkResult={result}.");

        return unchecked((nint)surface);
    }

    public void DestroySurface(nint vkInstance, nint vkSurface)
    {
        if (vkInstance == 0 || vkSurface == 0) return;
        var destroyFnPtr = GetInstanceProcAddr(vkInstance, "vkDestroySurfaceKHR");
        if (destroyFnPtr == 0) return;

        var destroyFn = (delegate* unmanaged[Stdcall]<nint, ulong, nint, void>)destroyFnPtr;
        destroyFn(vkInstance, unchecked((ulong)vkSurface), 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint InterceptGetDeviceProcAddr(nint device, nint procNameUtf8)
    {
        var realGetDevice = (delegate* unmanaged[Stdcall]<nint, nint, nint>)Volatile.Read(ref s_realGetDeviceProcAddr);
        if (realGetDevice == null) return 0;

        var real = realGetDevice(device, procNameUtf8);
        if (real != 0 && procNameUtf8 != 0)
        {
            var nameSpan = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)procNameUtf8);
            if (nameSpan.SequenceEqual("vkCreateSwapchainKHR"u8))
            {
                if (device != 0)
                {
                    s_deviceCreateSwapchainMap[device] = real;
                }
                Volatile.Write(ref s_realCreateSwapchainKhr, real);
                return (nint)(delegate* unmanaged[Stdcall]<nint, VkSwapchainCreateInfoKHR*, nint, ulong*, int>)&InterceptCreateSwapchainKHR;
            }
        }

        return real;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int InterceptCreateSwapchainKHR(
        nint device,
        VkSwapchainCreateInfoKHR* pCreateInfo,
        nint pAllocator,
        ulong* pSwapchain)
    {
        var procPtr = device != 0 && s_deviceCreateSwapchainMap.TryGetValue(device, out var perDeviceProc)
            ? perDeviceProc
            : Volatile.Read(ref s_realCreateSwapchainKhr);
        var realCreate = (delegate* unmanaged[Stdcall]<nint, VkSwapchainCreateInfoKHR*, nint, ulong*, int>)procPtr;
        if (realCreate == null) return -13; // VK_ERROR_UNKNOWN

        if (pCreateInfo != null && Volatile.Read(ref s_preferUncappedPresent) != 0)
        {
            // When recreating with a non-null oldSwapchain, never probe failing present modes that could
            // retire oldSwapchain (VUID-01933); only apply an already-verified mode for this VkDevice.
            if (pCreateInfo->oldSwapchain != 0)
            {
                if (device != 0 && s_deviceVerifiedPresentMode.TryGetValue(device, out var verifiedMode))
                {
                    var modified = *pCreateInfo;
                    modified.presentMode = verifiedMode;
                    var res = realCreate(device, &modified, pAllocator, pSwapchain);
                    if (res == 0)
                    {
                        Volatile.Write(ref s_lastPresentMode, (int)verifiedMode);
                        Volatile.Write(ref s_lastMinImageCount, modified.minImageCount);
                        return 0;
                    }
                    // Retire failure safety: never reuse oldSwapchain after a failed create call.
                    modified = *pCreateInfo;
                    modified.oldSwapchain = 0;
                    var cleanFallback = realCreate(device, &modified, pAllocator, pSwapchain);
                    if (cleanFallback == 0)
                    {
                        Volatile.Write(ref s_lastPresentMode, (int)modified.presentMode);
                        Volatile.Write(ref s_lastMinImageCount, modified.minImageCount);
                    }
                    return cleanFallback;
                }
            }
            else
            {
                var modified = *pCreateInfo;
                var targetMinImages = Math.Max(modified.minImageCount, 3u);

                // 1. Prefer VK_PRESENT_MODE_IMMEDIATE_KHR for true >display-Hz 120/240Hz/uncapped rendering on Windows DWM
                modified.presentMode = VK_PRESENT_MODE_IMMEDIATE_KHR;
                modified.minImageCount = targetMinImages;
                var res = realCreate(device, &modified, pAllocator, pSwapchain);
                if (res == 0)
                {
                    if (device != 0) s_deviceVerifiedPresentMode[device] = VK_PRESENT_MODE_IMMEDIATE_KHR;
                    Volatile.Write(ref s_lastPresentMode, (int)VK_PRESENT_MODE_IMMEDIATE_KHR);
                    Volatile.Write(ref s_lastMinImageCount, modified.minImageCount);
                    return 0;
                }

                // 2. Fall back to VK_PRESENT_MODE_MAILBOX_KHR (tear-free triple-buffered)
                modified = *pCreateInfo;
                modified.presentMode = VK_PRESENT_MODE_MAILBOX_KHR;
                modified.minImageCount = targetMinImages;
                res = realCreate(device, &modified, pAllocator, pSwapchain);
                if (res == 0)
                {
                    if (device != 0) s_deviceVerifiedPresentMode[device] = VK_PRESENT_MODE_MAILBOX_KHR;
                    Volatile.Write(ref s_lastPresentMode, (int)VK_PRESENT_MODE_MAILBOX_KHR);
                    Volatile.Write(ref s_lastMinImageCount, modified.minImageCount);
                    return 0;
                }
            }
        }

        var fallbackRes = realCreate(device, pCreateInfo, pAllocator, pSwapchain);
        if (fallbackRes == 0 && pCreateInfo != null)
        {
            Volatile.Write(ref s_lastPresentMode, (int)pCreateInfo->presentMode);
            Volatile.Write(ref s_lastMinImageCount, pCreateInfo->minImageCount);
        }
        return fallbackRes;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct VkSwapchainCreateInfoKHR
    {
        public uint sType;
        public nint pNext;
        public uint flags;
        public ulong surface;
        public uint minImageCount;
        public uint imageFormat;
        public uint imageColorSpace;
        public uint imageExtentWidth;
        public uint imageExtentHeight;
        public uint imageArrayLayers;
        public uint imageUsage;
        public uint imageSharingMode;
        public uint queueFamilyIndexCount;
        public nint pQueueFamilyIndices;
        public uint preTransform;
        public uint compositeAlpha;
        public uint presentMode;
        public uint clipped;
        public ulong oldSwapchain;
    }
}
