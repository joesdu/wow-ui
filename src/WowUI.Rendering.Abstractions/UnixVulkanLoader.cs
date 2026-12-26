using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Impeller;

/// <summary>Blittable Vulkan <c>VkMemoryType</c> struct (8 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VkMemoryType
{
    public uint propertyFlags;
    public uint heapIndex;
}

/// <summary>Blittable Vulkan <c>VkMemoryHeap</c> struct (16 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VkMemoryHeap
{
    public ulong size;
    public uint flags;
}

/// <summary>Blittable Vulkan <c>VkPhysicalDeviceMemoryProperties</c> struct (520 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct VkPhysicalDeviceMemoryProperties
{
    public uint memoryTypeCount;
    public fixed uint memoryTypesRaw[64]; // 32 * VkMemoryType (2 uints each)
    public uint memoryHeapCount;
    public fixed ulong memoryHeapsRaw[32]; // 16 * VkMemoryHeap (2 ulongs each, 8-byte aligned)
}

/// <summary>
/// Pure C# Vulkan swapchain pixel format decoder and staging memory type selector
/// (unit-testable headless on any platform without a Vulkan driver).
/// </summary>
public static class VulkanSwapchainPixelDecoder
{
    public const uint VkFormatR8G8B8A8Unorm = 37u;
    public const uint VkFormatR8G8B8A8Srgb = 43u;
    public const uint VkFormatB8G8R8A8Unorm = 44u;
    public const uint VkFormatB8G8R8A8Srgb = 50u;
    public const uint VkFormatA2R10G10B10UnormPack32 = 58u;
    public const uint VkFormatA2B10G10R10UnormPack32 = 64u;

    public const uint VkMemoryPropertyHostVisibleBit = 0x00000002u;
    public const uint VkMemoryPropertyHostCoherentBit = 0x00000004u;
    public const uint VkMemoryPropertyHostCachedBit = 0x00000008u;

    /// <summary>True when <paramref name="vkFormat"/> is a 4-byte-per-pixel swapchain format supported by <see cref="TryDecodeToBgra8888"/>.</summary>
    public static bool IsSupportedFormat(uint vkFormat) => vkFormat is
        VkFormatB8G8R8A8Unorm or
        VkFormatB8G8R8A8Srgb or
        VkFormatR8G8B8A8Unorm or
        VkFormatR8G8B8A8Srgb or
        VkFormatA2R10G10B10UnormPack32 or
        VkFormatA2B10G10R10UnormPack32;

    /// <summary>
    /// Converts tightly-packed raw Vulkan swapchain staging buffer bytes into tightly-packed <see cref="CapturedPixelFormat.Bgra8888"/>.
    /// </summary>
    public static bool TryDecodeToBgra8888(
        ReadOnlySpan<byte> rawBytes,
        int width,
        int height,
        uint vkFormat,
        out byte[] bgraPixels,
        out string? failureReason)
    {
        if (width <= 0 || height <= 0)
        {
            bgraPixels = [];
            failureReason = $"Invalid Vulkan capture dimensions ({width}x{height}).";
            return false;
        }

        var requiredBytesLong = (long)width * height * 4L;
        if (requiredBytesLong > int.MaxValue || rawBytes.Length < requiredBytesLong)
        {
            bgraPixels = [];
            failureReason = $"Vulkan staging buffer is smaller than expected ({rawBytes.Length} < {requiredBytesLong} bytes).";
            return false;
        }

        var byteCount = (int)requiredBytesLong;
        var output = new byte[byteCount];

        switch (vkFormat)
        {
            case VkFormatB8G8R8A8Unorm:
            case VkFormatB8G8R8A8Srgb:
                rawBytes[..byteCount].CopyTo(output);
                bgraPixels = output;
                failureReason = null;
                return true;

            case VkFormatR8G8B8A8Unorm:
            case VkFormatR8G8B8A8Srgb:
                for (var i = 0; i < byteCount; i += 4)
                {
                    output[i] = rawBytes[i + 2];     // B
                    output[i + 1] = rawBytes[i + 1]; // G
                    output[i + 2] = rawBytes[i];     // R
                    output[i + 3] = rawBytes[i + 3]; // A
                }
                bgraPixels = output;
                failureReason = null;
                return true;

            case VkFormatA2B10G10R10UnormPack32:
            case VkFormatA2R10G10B10UnormPack32:
                var rInLowBits = vkFormat == VkFormatA2B10G10R10UnormPack32;
                for (var i = 0; i < byteCount; i += 4)
                {
                    var packed = BitConverter.ToUInt32(rawBytes.Slice(i, 4));
                    var c0 = (byte)(((packed & 0x3FFu) * 255u + 511u) / 1023u);
                    var g8 = (byte)((((packed >> 10) & 0x3FFu) * 255u + 511u) / 1023u);
                    var c2 = (byte)((((packed >> 20) & 0x3FFu) * 255u + 511u) / 1023u);
                    var a8 = (byte)(((packed >> 30) & 0x3u) * 85u);
                    output[i] = rInLowBits ? c2 : c0;     // B
                    output[i + 1] = g8;                   // G
                    output[i + 2] = rInLowBits ? c0 : c2; // R
                    output[i + 3] = a8;                   // A
                }
                bgraPixels = output;
                failureReason = null;
                return true;

            default:
                bgraPixels = [];
                failureReason = $"Unsupported Vulkan swapchain pixel format ({vkFormat}) for direct GPU surface capture.";
                return false;
        }
    }

    /// <summary>
    /// Picks the best host-visible Vulkan memory type matching <paramref name="memoryTypeBits"/>,
    /// preferring <c>HOST_VISIBLE | HOST_COHERENT | HOST_CACHED</c> for fast CPU readback.
    /// </summary>
    public static bool TrySelectHostVisibleMemoryType(
        uint memoryTypeBits,
        uint memoryTypeCount,
        ReadOnlySpan<VkMemoryType> memoryTypes,
        out uint memoryTypeIndex,
        out bool isHostCoherent)
    {
        var count = (int)Math.Min(memoryTypeCount, (uint)memoryTypes.Length);
        var bestIndex = -1;
        var bestScore = -1;
        var bestCoherent = false;

        for (var i = 0; i < count; i++)
        {
            if ((memoryTypeBits & (1u << i)) == 0) continue;
            var flags = memoryTypes[i].propertyFlags;
            if ((flags & VkMemoryPropertyHostVisibleBit) == 0) continue;

            var coherent = (flags & VkMemoryPropertyHostCoherentBit) != 0;
            var cached = (flags & VkMemoryPropertyHostCachedBit) != 0;
            var score = (cached ? 2 : 0) + (coherent ? 1 : 0);
            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = i;
                bestCoherent = coherent;
            }
        }

        if (bestIndex < 0)
        {
            memoryTypeIndex = 0;
            isHostCoherent = false;
            return false;
        }

        memoryTypeIndex = (uint)bestIndex;
        isHostCoherent = bestCoherent;
        return true;
    }
}

/// <summary>
/// Blittable <c>VkWaylandSurfaceCreateInfoKHR</c> matching <c>vulkan_wayland.h</c>
/// (40 bytes on 64-bit, 20 bytes on 32-bit).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct VkWaylandSurfaceCreateInfoKHR
{
    public const uint StructureType = 1000006000u;

    public uint sType;
    public nint pNext;
    public uint flags;
    public nint display;
    public nint surface;
}

/// <summary>
/// Blittable <c>VkXlibSurfaceCreateInfoKHR</c> matching <c>vulkan_xlib.h</c>
/// (40 bytes on 64-bit LP64 Linux where <c>Window</c> is <c>unsigned long</c>, 20 bytes on 32-bit).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct VkXlibSurfaceCreateInfoKHR
{
    public const uint StructureType = 1000004000u;

    public uint sType;
    public nint pNext;
    public uint flags;
    public nint dpy;
    public nuint window;
}

/// <summary>
/// Blittable <c>VkAndroidSurfaceCreateInfoKHR</c> matching <c>vulkan_android.h</c>
/// (32 bytes on 64-bit, 16 bytes on 32-bit).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct VkAndroidSurfaceCreateInfoKHR
{
    public const uint StructureType = 1000008000u;

    public uint sType;
    public nint pNext;
    public uint flags;
    public nint window;
}

/// <summary>
/// Zero-dependency Native AOT Vulkan loader for Unix-like platforms (Linux Wayland/X11 and Android)
/// binding <c>libvulkan.so.1</c> / <c>libvulkan.so</c> via <see cref="NativeLibrary"/> and unmanaged function pointers.
/// Supports opt-in direct Vulkan swapchain GPU framebuffer readback via <see cref="EnableSwapchainCapture"/>
/// (immune to window occlusion or off-screen clipping, while keeping <c>[SuppressGCTransition]</c> teardown functions unintercepted).
/// </summary>
public sealed unsafe class UnixVulkanLoader : INativeVulkanSwapchainCaptureHost, IDisposable
{
    private const uint VK_STRUCTURE_TYPE_SUBMIT_INFO = 4u;
    private const uint VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO = 5u;
    private const uint VK_STRUCTURE_TYPE_MAPPED_MEMORY_RANGE = 6u;
    private const uint VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO = 12u;
    private const uint VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO = 39u;
    private const uint VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO = 40u;
    private const uint VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO = 42u;
    private const uint VK_STRUCTURE_TYPE_BUFFER_MEMORY_BARRIER = 44u;
    private const uint VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER = 45u;

    private const uint VK_IMAGE_USAGE_TRANSFER_SRC_BIT = 0x00000001u;
    private const uint VK_BUFFER_USAGE_TRANSFER_DST_BIT = 0x00000002u;
    private const uint VK_SHARING_MODE_EXCLUSIVE = 0u;
    private const uint VK_IMAGE_ASPECT_COLOR_BIT = 0x00000001u;
    private const uint VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL = 6u;
    private const uint VK_IMAGE_LAYOUT_PRESENT_SRC_KHR = 1000001002u;
    private const uint VK_COMMAND_POOL_CREATE_TRANSIENT_BIT = 0x00000001u;
    private const uint VK_COMMAND_BUFFER_LEVEL_PRIMARY = 0u;
    private const uint VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT = 0x00000001u;
    private const uint VK_PIPELINE_STAGE_TRANSFER_BIT = 0x00001000u;
    private const uint VK_PIPELINE_STAGE_HOST_BIT = 0x00004000u;
    private const uint VK_PIPELINE_STAGE_ALL_COMMANDS_BIT = 0x00010000u;
    private const uint VK_ACCESS_TRANSFER_READ_BIT = 0x00000800u;
    private const uint VK_ACCESS_TRANSFER_WRITE_BIT = 0x00001000u;
    private const uint VK_ACCESS_HOST_READ_BIT = 0x00002000u;
    private const uint VK_ACCESS_MEMORY_READ_BIT = 0x00008000u;
    private const uint VK_QUEUE_FAMILY_IGNORED = uint.MaxValue;
    private const ulong VK_WHOLE_SIZE = ulong.MaxValue;

    private const int ProcGetSwapchainImages = 0;
    private const int ProcDeviceWaitIdle = 1;
    private const int ProcQueueWaitIdle = 2;
    private const int ProcQueueSubmit = 3;
    private const int ProcCreateBuffer = 4;
    private const int ProcDestroyBuffer = 5;
    private const int ProcGetBufferMemoryRequirements = 6;
    private const int ProcAllocateMemory = 7;
    private const int ProcFreeMemory = 8;
    private const int ProcBindBufferMemory = 9;
    private const int ProcMapMemory = 10;
    private const int ProcUnmapMemory = 11;
    private const int ProcCreateCommandPool = 12;
    private const int ProcDestroyCommandPool = 13;
    private const int ProcAllocateCommandBuffers = 14;
    private const int ProcFreeCommandBuffers = 15;
    private const int ProcBeginCommandBuffer = 16;
    private const int ProcEndCommandBuffer = 17;
    private const int ProcCmdPipelineBarrier = 18;
    private const int ProcCmdCopyImageToBuffer = 19;
    private const int RequiredDeviceProcCount = 20;
    private const int ProcInvalidateMappedMemoryRanges = 20;
    private const int TotalDeviceProcCount = 21;

    private static ReadOnlySpan<byte> DeviceProcNameTable =>
        "vkGetSwapchainImagesKHR\0"u8 +
        "vkDeviceWaitIdle\0"u8 +
        "vkQueueWaitIdle\0"u8 +
        "vkQueueSubmit\0"u8 +
        "vkCreateBuffer\0"u8 +
        "vkDestroyBuffer\0"u8 +
        "vkGetBufferMemoryRequirements\0"u8 +
        "vkAllocateMemory\0"u8 +
        "vkFreeMemory\0"u8 +
        "vkBindBufferMemory\0"u8 +
        "vkMapMemory\0"u8 +
        "vkUnmapMemory\0"u8 +
        "vkCreateCommandPool\0"u8 +
        "vkDestroyCommandPool\0"u8 +
        "vkAllocateCommandBuffers\0"u8 +
        "vkFreeCommandBuffers\0"u8 +
        "vkBeginCommandBuffer\0"u8 +
        "vkEndCommandBuffer\0"u8 +
        "vkCmdPipelineBarrier\0"u8 +
        "vkCmdCopyImageToBuffer\0"u8 +
        "vkInvalidateMappedMemoryRanges\0"u8;

    private sealed class UnixDeviceCaptureContext
    {
        public nint PhysicalDevice;
        public nint LogicalDevice;
        public uint GraphicsQueueFamilyIndex;
        public VkPhysicalDeviceMemoryProperties MemoryProperties;
        public nint GetPhysicalDeviceSurfaceCapabilitiesKhr;
        public readonly nint[] Procs = new nint[TotalDeviceProcCount];
        public bool IsCaptureReady;
    }

    private sealed class UnixSwapchainCaptureRecord(
        ulong swapchain,
        nint device,
        ulong surface,
        uint format,
        uint extentWidth,
        uint extentHeight,
        bool supportsTransferSrc,
        ulong[] images)
    {
        public ulong Swapchain { get; } = swapchain;
        public nint Device { get; } = device;
        public ulong Surface { get; } = surface;
        public uint Format { get; } = format;
        public uint ExtentWidth { get; } = extentWidth;
        public uint ExtentHeight { get; } = extentHeight;
        public bool SupportsTransferSrc { get; } = supportsTransferSrc;
        public ulong[] Images { get; } = images;
        public bool HasPendingCapture;
        public int PendingVisibleWidth;
        public int PendingVisibleHeight;
        public bool HasCompletedCapture;
        public FrameCaptureResult CompletedCapture;
    }

    private static readonly string[] s_defaultLibraryNames = ["libvulkan.so.1", "libvulkan.so"];
    private static nint s_realGetDeviceProcAddr;
    private static nint s_realCreateSwapchainKhr;
    private static nint s_realQueuePresentKhr;
    private static readonly ConcurrentDictionary<nint, nint> s_deviceCreateSwapchainMap = new();
    private static readonly ConcurrentDictionary<nint, nint> s_deviceQueuePresentMap = new();
    private static readonly Lock s_captureStateLock = new();
    private static UnixDeviceCaptureContext[] s_deviceContexts = [];
    private static int s_deviceContextCount;
    private static UnixSwapchainCaptureRecord[] s_swapchains = [];
    private static int s_swapchainCount;
    private static int s_pendingCaptureCount;

    private readonly nint _vulkanModule;
    private readonly bool _ownsModule;
    private readonly delegate* unmanaged[Cdecl]<nint, nint, nint> _vkGetInstanceProcAddr;
    private readonly Func<nint, nint, nint>? _managedResolver;
    private bool _disposed;

    /// <summary>
    /// When <see langword="true"/>, intercepts only non-<c>[SuppressGCTransition]</c> Vulkan entry points
    /// (<c>vkGetDeviceProcAddr</c>, <c>vkCreateSwapchainKHR</c>, <c>vkQueuePresentKHR</c>) to enable direct GPU
    /// swapchain framebuffer readback on Linux Wayland/X11. Never intercepts <c>vkDestroy*</c> functions.
    /// </summary>
    public bool EnableSwapchainCapture { get; set; }

    /// <summary>
    /// Returns <see langword="true"/> only for Vulkan entry points safely intercepted for swapchain capture
    /// (excluding all <c>vkDestroy*</c> teardown calls that execute under <c>[SuppressGCTransition]</c>).
    /// </summary>
    public static bool IsSafeInterceptedCaptureProc(ReadOnlySpan<byte> procNameUtf8)
        => procNameUtf8.SequenceEqual("vkGetDeviceProcAddr"u8)
            || procNameUtf8.SequenceEqual("vkCreateSwapchainKHR"u8)
            || procNameUtf8.SequenceEqual("vkQueuePresentKHR"u8);

    /// <summary>Ordered shared-library names probed when loading the Unix Vulkan ICD loader.</summary>
    public static IReadOnlyList<string> DefaultLibraryNames => s_defaultLibraryNames;

    /// <summary>Name of the loaded Vulkan shared library, or <c>"custom"</c> when constructed from an injected resolver.</summary>
    public string LoadedLibraryName { get; }

    /// <summary>Loads <c>libvulkan.so.1</c> (falling back to <c>libvulkan.so</c>) and binds <c>vkGetInstanceProcAddr</c>.</summary>
    public UnixVulkanLoader()
    {
        if (!TryLoadLibrary(out var module, out var loadedName))
        {
            throw new DllNotFoundException(
                "Unable to load libvulkan.so.1 or libvulkan.so. Ensure a Vulkan loader and GPU driver are installed.");
        }

        try
        {
            var procPtr = NativeLibrary.GetExport(module, "vkGetInstanceProcAddr");
            _vulkanModule = module;
            _ownsModule = true;
            _vkGetInstanceProcAddr = (delegate* unmanaged[Cdecl]<nint, nint, nint>)procPtr;
            LoadedLibraryName = loadedName;
        }
        catch
        {
            NativeLibrary.Free(module);
            throw;
        }
    }

    private UnixVulkanLoader(nint module, bool ownsModule, nint getInstanceProcAddrPtr, string loadedName)
    {
        _vulkanModule = module;
        _ownsModule = ownsModule;
        _vkGetInstanceProcAddr = (delegate* unmanaged[Cdecl]<nint, nint, nint>)getInstanceProcAddrPtr;
        LoadedLibraryName = loadedName;
    }

    private UnixVulkanLoader(Func<nint, nint, nint> managedResolver, string label)
    {
        _managedResolver = managedResolver;
        LoadedLibraryName = label;
    }

    /// <summary>Attempts to create a <see cref="UnixVulkanLoader"/> without throwing if no Vulkan loader is present.</summary>
    public static bool TryCreate(out UnixVulkanLoader? loader)
    {
        if (!TryLoadLibrary(out var module, out var loadedName))
        {
            loader = null;
            return false;
        }

        if (!NativeLibrary.TryGetExport(module, "vkGetInstanceProcAddr", out var procPtr) || procPtr == 0)
        {
            NativeLibrary.Free(module);
            loader = null;
            return false;
        }

        loader = new UnixVulkanLoader(module, ownsModule: true, procPtr, loadedName);
        return true;
    }

    /// <summary>Creates a loader backed by an externally supplied <c>vkGetInstanceProcAddr</c> resolver (e.g. for tests or custom ICD loaders).</summary>
    public static UnixVulkanLoader FromProcResolver(Func<nint, nint, nint> procResolver, string label = "custom")
    {
        ArgumentNullException.ThrowIfNull(procResolver);
        return new UnixVulkanLoader(procResolver, string.IsNullOrWhiteSpace(label) ? "custom" : label);
    }

    /// <summary>Zero-allocation proc resolver passed directly into <c>ImpellerContext.CreateVulkanNew(Func&lt;nint, nint, nint&gt;, bool)</c> or custom Vulkan device initializers.</summary>
    public nint GetInstanceProcAddr(nint vkInstance, nint procNameUtf8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var real = _managedResolver is not null
            ? _managedResolver(vkInstance, procNameUtf8)
            : _vkGetInstanceProcAddr(vkInstance, procNameUtf8);
        if (!EnableSwapchainCapture || real == 0 || procNameUtf8 == 0)
        {
            return real;
        }

        var nameSpan = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)procNameUtf8);
        if (nameSpan.SequenceEqual("vkGetDeviceProcAddr"u8))
        {
            Volatile.Write(ref s_realGetDeviceProcAddr, real);
            return (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&InterceptGetDeviceProcAddr;
        }

        if (nameSpan.SequenceEqual("vkCreateSwapchainKHR"u8))
        {
            Volatile.Write(ref s_realCreateSwapchainKhr, real);
            return (nint)(delegate* unmanaged[Cdecl]<nint, VkSwapchainCreateInfoKHR*, nint, ulong*, int>)&InterceptCreateSwapchainKHR;
        }

        if (nameSpan.SequenceEqual("vkQueuePresentKHR"u8))
        {
            Volatile.Write(ref s_realQueuePresentKhr, real);
            return (nint)(delegate* unmanaged[Cdecl]<nint, VkPresentInfoKHR*, int>)&InterceptQueuePresentKHR;
        }

        return real;
    }

    private nint ResolveRawInstanceProcAddr(nint vkInstance, nint procNameUtf8)
        => _managedResolver is not null
            ? _managedResolver(vkInstance, procNameUtf8)
            : _vkGetInstanceProcAddr(vkInstance, procNameUtf8);

    /// <inheritdoc />
    public void RegisterDeviceInfo(nint vkInstance, nint physicalDevice, nint logicalDevice, uint graphicsQueueFamilyIndex)
    {
        if (_disposed || !EnableSwapchainCapture || vkInstance == 0 || physicalDevice == 0 || logicalDevice == 0) return;

        var realGetDevProc = (delegate* unmanaged[Cdecl]<nint, nint, nint>)Volatile.Read(ref s_realGetDeviceProcAddr);
        if (realGetDevProc == null)
        {
            fixed (byte* pName = "vkGetDeviceProcAddr\0"u8)
            {
                realGetDevProc = (delegate* unmanaged[Cdecl]<nint, nint, nint>)ResolveRawInstanceProcAddr(vkInstance, (nint)pName);
            }
        }

        var ctx = new UnixDeviceCaptureContext
        {
            PhysicalDevice = physicalDevice,
            LogicalDevice = logicalDevice,
            GraphicsQueueFamilyIndex = graphicsQueueFamilyIndex
        };

        fixed (byte* pCapsName = "vkGetPhysicalDeviceSurfaceCapabilitiesKHR\0"u8)
        {
            ctx.GetPhysicalDeviceSurfaceCapabilitiesKhr = ResolveRawInstanceProcAddr(vkInstance, (nint)pCapsName);
        }

        var table = DeviceProcNameTable;
        var allRequired = true;
        fixed (byte* pTable = table)
        {
            var offset = 0;
            for (var i = 0; i < TotalDeviceProcCount; i++)
            {
                var namePtr = (nint)(pTable + offset);
                var fn = realGetDevProc != null ? realGetDevProc(logicalDevice, namePtr) : 0;
                if (fn == 0) fn = ResolveRawInstanceProcAddr(vkInstance, namePtr);
                ctx.Procs[i] = fn;
                if (i < RequiredDeviceProcCount && fn == 0) allRequired = false;

                while (offset < table.Length && table[offset] != 0) offset++;
                offset++;
            }
        }

        nint getMemPropsPtr;
        fixed (byte* pMemName = "vkGetPhysicalDeviceMemoryProperties\0"u8)
        {
            getMemPropsPtr = ResolveRawInstanceProcAddr(vkInstance, (nint)pMemName);
        }
        if (getMemPropsPtr != 0)
        {
            var getMemProps = (delegate* unmanaged[Cdecl]<nint, VkPhysicalDeviceMemoryProperties*, void>)getMemPropsPtr;
            VkPhysicalDeviceMemoryProperties memProps = default;
            getMemProps(physicalDevice, &memProps);
            ctx.MemoryProperties = memProps;
            ctx.IsCaptureReady = allRequired && memProps.memoryTypeCount > 0;
        }

        lock (s_captureStateLock)
        {
            UpsertDeviceContextLocked(ctx);
        }
    }

    /// <inheritdoc />
    public bool IsSurfaceCaptureSupported(ulong vkSurface)
    {
        if (!EnableSwapchainCapture || vkSurface == 0) return false;
        lock (s_captureStateLock)
        {
            var rec = FindSwapchainBySurfaceLocked(vkSurface);
            if (rec is null || !rec.SupportsTransferSrc || rec.Images.Length == 0 || !VulkanSwapchainPixelDecoder.IsSupportedFormat(rec.Format))
            {
                return false;
            }
            var devCtx = FindDeviceContextLocked(rec.Device);
            return devCtx is { IsCaptureReady: true };
        }
    }

    /// <inheritdoc />
    public void ArmSurfaceCapture(ulong vkSurface, int visibleWidth, int visibleHeight)
    {
        if (!EnableSwapchainCapture || vkSurface == 0) return;

        lock (s_captureStateLock)
        {
            var rec = FindSwapchainBySurfaceLocked(vkSurface);
            if (rec is null) return;
            rec.HasCompletedCapture = false;
            rec.CompletedCapture = default;
            rec.PendingVisibleWidth = visibleWidth;
            rec.PendingVisibleHeight = visibleHeight;
            rec.HasPendingCapture = true;
            RecountPendingCapturesLocked();
        }
    }

    /// <inheritdoc />
    public void CancelSurfaceCapture(ulong vkSurface)
    {
        if (vkSurface == 0) return;
        lock (s_captureStateLock)
        {
            var rec = FindSwapchainBySurfaceLocked(vkSurface);
            if (rec is not null && rec.HasPendingCapture)
            {
                rec.HasPendingCapture = false;
                RecountPendingCapturesLocked();
            }
        }
    }

    /// <inheritdoc />
    public bool TryConsumeSurfaceCapture(ulong vkSurface, out FrameCaptureResult result)
    {
        if (vkSurface != 0)
        {
            lock (s_captureStateLock)
            {
                var rec = FindSwapchainBySurfaceLocked(vkSurface);
                if (rec is not null && rec.HasCompletedCapture)
                {
                    result = rec.CompletedCapture;
                    rec.HasCompletedCapture = false;
                    rec.CompletedCapture = default;
                    return result.Succeeded;
                }
            }
        }

        result = FrameCaptureResult.Failure("No GPU surface capture has completed for this Linux Vulkan window yet.");
        return false;
    }

    /// <inheritdoc />
    public void ForgetSurface(ulong vkSurface)
    {
        if (vkSurface == 0) return;
        lock (s_captureStateLock)
        {
            RemoveSwapchainsBySurfaceLocked(vkSurface);
        }
    }

    /// <summary>Resolves a Vulkan entry point by ASCII procedure name.</summary>
    public nint GetInstanceProcAddr(nint vkInstance, string procName)
    {
        ArgumentException.ThrowIfNullOrEmpty(procName);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var maxBytes = Encoding.ASCII.GetByteCount(procName) + 1;
        if (maxBytes <= 128)
        {
            Span<byte> buf = stackalloc byte[maxBytes];
            var written = Encoding.ASCII.GetBytes(procName.AsSpan(), buf);
            buf[written] = 0;
            fixed (byte* p = buf)
            {
                return GetInstanceProcAddr(vkInstance, (nint)p);
            }
        }

        var heap = new byte[maxBytes];
        var len = Encoding.ASCII.GetBytes(procName, 0, procName.Length, heap, 0);
        heap[len] = 0;
        fixed (byte* p = heap)
        {
            return GetInstanceProcAddr(vkInstance, (nint)p);
        }
    }

    /// <summary>Builds a populated <see cref="VkWaylandSurfaceCreateInfoKHR"/> struct for <c>vkCreateWaylandSurfaceKHR</c>.</summary>
    public static VkWaylandSurfaceCreateInfoKHR BuildWaylandCreateInfo(nint wlDisplay, nint wlSurface) => new()
    {
        sType = VkWaylandSurfaceCreateInfoKHR.StructureType,
        pNext = 0,
        flags = 0,
        display = wlDisplay,
        surface = wlSurface
    };

    /// <summary>Builds a populated <see cref="VkXlibSurfaceCreateInfoKHR"/> struct for <c>vkCreateXlibSurfaceKHR</c>.</summary>
    public static VkXlibSurfaceCreateInfoKHR BuildXlibCreateInfo(nint xDisplay, nuint xWindow) => new()
    {
        sType = VkXlibSurfaceCreateInfoKHR.StructureType,
        pNext = 0,
        flags = 0,
        dpy = xDisplay,
        window = xWindow
    };

    /// <summary>Builds a populated <see cref="VkAndroidSurfaceCreateInfoKHR"/> struct for <c>vkCreateAndroidSurfaceKHR</c>.</summary>
    public static VkAndroidSurfaceCreateInfoKHR BuildAndroidCreateInfo(nint aNativeWindow) => new()
    {
        sType = VkAndroidSurfaceCreateInfoKHR.StructureType,
        pNext = 0,
        flags = 0,
        window = aNativeWindow
    };

    /// <summary>
    /// Converts a 64-bit Vulkan non-dispatchable <c>VkSurfaceKHR</c> handle (<see cref="ulong"/>) into <see cref="nint"/>
    /// for <c>Avalonia.NImpeller.ImpellerContext.VulkanSwapchainCreateNew(nint)</c>, verifying no high-bit truncation occurs on 32-bit targets.
    /// </summary>
    public static nint ConvertSurfaceHandleToIntPtr(ulong surfaceHandle, int pointerByteSize)
    {
        if (pointerByteSize >= sizeof(ulong))
        {
            return unchecked((nint)surfaceHandle);
        }

        if (surfaceHandle > uint.MaxValue)
        {
            throw new OverflowException(
                $"64-bit VkSurfaceKHR handle 0x{surfaceHandle:X16} exceeds 32-bit IntPtr range and cannot be passed to VulkanSwapchainCreateNew(nint) without truncation.");
        }

        return unchecked((nint)(uint)surfaceHandle);
    }

    /// <summary>Creates a Wayland <c>VkSurfaceKHR</c> as a 64-bit non-dispatchable handle via <c>vkCreateWaylandSurfaceKHR</c>.</summary>
    public ulong CreateWaylandSurfaceHandle(nint vkInstance, nint wlDisplay, nint wlSurface)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (vkInstance == 0) throw new ArgumentException("VkInstance handle cannot be zero.", nameof(vkInstance));
        if (wlDisplay == 0) throw new ArgumentException("wl_display handle cannot be zero.", nameof(wlDisplay));
        if (wlSurface == 0) throw new ArgumentException("wl_surface handle cannot be zero.", nameof(wlSurface));

        var createFnPtr = GetInstanceProcAddr(vkInstance, "vkCreateWaylandSurfaceKHR");
        if (createFnPtr == 0)
        {
            throw new InvalidOperationException("vkCreateWaylandSurfaceKHR could not be resolved from the Impeller VkInstance.");
        }

        // VkSurfaceKHR is always a 64-bit non-dispatchable Vulkan handle (uint64_t), even on 32-bit architectures.
        var createFn = (delegate* unmanaged[Cdecl]<nint, VkWaylandSurfaceCreateInfoKHR*, nint, ulong*, int>)createFnPtr;
        var createInfo = BuildWaylandCreateInfo(wlDisplay, wlSurface);
        ulong surface = 0;
        var result = createFn(vkInstance, &createInfo, 0, &surface);
        if (result != 0 || surface == 0)
        {
            throw new InvalidOperationException($"vkCreateWaylandSurfaceKHR failed with VkResult={result}.");
        }

        return surface;
    }

    /// <summary>Creates a Wayland <c>VkSurfaceKHR</c> via <c>vkCreateWaylandSurfaceKHR</c> and validates conversion to <see cref="nint"/>.</summary>
    public nint CreateWaylandSurface(nint vkInstance, nint wlDisplay, nint wlSurface)
    {
        var surface = CreateWaylandSurfaceHandle(vkInstance, wlDisplay, wlSurface);
        try
        {
            return ConvertSurfaceHandleToIntPtr(surface, IntPtr.Size);
        }
        catch
        {
            DestroySurface(vkInstance, surface);
            throw;
        }
    }

    /// <summary>Creates an Xlib <c>VkSurfaceKHR</c> as a 64-bit non-dispatchable handle via <c>vkCreateXlibSurfaceKHR</c>.</summary>
    public ulong CreateXlibSurfaceHandle(nint vkInstance, nint xDisplay, nuint xWindow)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (vkInstance == 0) throw new ArgumentException("VkInstance handle cannot be zero.", nameof(vkInstance));
        if (xDisplay == 0) throw new ArgumentException("X11 Display handle cannot be zero.", nameof(xDisplay));
        if (xWindow == 0) throw new ArgumentException("X11 Window handle cannot be zero.", nameof(xWindow));

        var createFnPtr = GetInstanceProcAddr(vkInstance, "vkCreateXlibSurfaceKHR");
        if (createFnPtr == 0)
        {
            throw new InvalidOperationException("vkCreateXlibSurfaceKHR could not be resolved from the Impeller VkInstance.");
        }

        // VkSurfaceKHR is always a 64-bit non-dispatchable Vulkan handle (uint64_t), even on 32-bit architectures.
        var createFn = (delegate* unmanaged[Cdecl]<nint, VkXlibSurfaceCreateInfoKHR*, nint, ulong*, int>)createFnPtr;
        var createInfo = BuildXlibCreateInfo(xDisplay, xWindow);
        ulong surface = 0;
        var result = createFn(vkInstance, &createInfo, 0, &surface);
        if (result != 0 || surface == 0)
        {
            throw new InvalidOperationException($"vkCreateXlibSurfaceKHR failed with VkResult={result}.");
        }

        return surface;
    }

    /// <summary>Creates an Xlib <c>VkSurfaceKHR</c> via <c>vkCreateXlibSurfaceKHR</c> and validates conversion to <see cref="nint"/>.</summary>
    public nint CreateXlibSurface(nint vkInstance, nint xDisplay, nuint xWindow)
    {
        var surface = CreateXlibSurfaceHandle(vkInstance, xDisplay, xWindow);
        try
        {
            return ConvertSurfaceHandleToIntPtr(surface, IntPtr.Size);
        }
        catch
        {
            DestroySurface(vkInstance, surface);
            throw;
        }
    }

    /// <summary>Creates an Android <c>VkSurfaceKHR</c> as a 64-bit non-dispatchable handle via <c>vkCreateAndroidSurfaceKHR</c>.</summary>
    public ulong CreateAndroidSurfaceHandle(nint vkInstance, nint aNativeWindow)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (vkInstance == 0) throw new ArgumentException("VkInstance handle cannot be zero.", nameof(vkInstance));
        if (aNativeWindow == 0) throw new ArgumentException("ANativeWindow handle cannot be zero.", nameof(aNativeWindow));

        var createFnPtr = GetInstanceProcAddr(vkInstance, "vkCreateAndroidSurfaceKHR");
        if (createFnPtr == 0)
        {
            throw new InvalidOperationException("vkCreateAndroidSurfaceKHR could not be resolved from the Impeller VkInstance.");
        }

        // VkSurfaceKHR is always a 64-bit non-dispatchable Vulkan handle (uint64_t), even on 32-bit Android ARM.
        var createFn = (delegate* unmanaged[Cdecl]<nint, VkAndroidSurfaceCreateInfoKHR*, nint, ulong*, int>)createFnPtr;
        var createInfo = BuildAndroidCreateInfo(aNativeWindow);
        ulong surface = 0;
        var result = createFn(vkInstance, &createInfo, 0, &surface);
        if (result != 0 || surface == 0)
        {
            throw new InvalidOperationException($"vkCreateAndroidSurfaceKHR failed with VkResult={result}.");
        }

        return surface;
    }

    /// <summary>Creates an Android <c>VkSurfaceKHR</c> via <c>vkCreateAndroidSurfaceKHR</c> and validates conversion to <see cref="nint"/>.</summary>
    public nint CreateAndroidSurface(nint vkInstance, nint aNativeWindow)
    {
        var surface = CreateAndroidSurfaceHandle(vkInstance, aNativeWindow);
        try
        {
            return ConvertSurfaceHandleToIntPtr(surface, IntPtr.Size);
        }
        catch
        {
            DestroySurface(vkInstance, surface);
            throw;
        }
    }

    /// <summary>
    /// Destroys a 64-bit <c>VkSurfaceKHR</c> via <c>vkDestroySurfaceKHR</c>.
    /// IMPORTANT: Never call after <c>ImpellerContext.VulkanSwapchainCreateNew</c> succeeds — Impeller takes ownership of the surface.
    /// </summary>
    public void DestroySurface(nint vkInstance, ulong vkSurface)
    {
        if (_disposed || vkInstance == 0 || vkSurface == 0) return;
        ForgetSurface(vkSurface);

        var destroyFnPtr = GetInstanceProcAddr(vkInstance, "vkDestroySurfaceKHR");
        if (destroyFnPtr == 0) return;

        var destroyFn = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)destroyFnPtr;
        destroyFn(vkInstance, vkSurface, 0);
    }

    private static void UpsertDeviceContextLocked(UnixDeviceCaptureContext ctx)
    {
        for (var i = 0; i < s_deviceContextCount; i++)
        {
            if (s_deviceContexts[i].LogicalDevice == ctx.LogicalDevice)
            {
                s_deviceContexts[i] = ctx;
                return;
            }
        }
        if (s_deviceContextCount == s_deviceContexts.Length)
        {
            Array.Resize(ref s_deviceContexts, s_deviceContexts.Length == 0 ? 4 : s_deviceContexts.Length * 2);
        }
        s_deviceContexts[s_deviceContextCount++] = ctx;
    }

    private static UnixDeviceCaptureContext? FindDeviceContextLocked(nint device)
    {
        for (var i = 0; i < s_deviceContextCount; i++)
        {
            if (s_deviceContexts[i].LogicalDevice == device) return s_deviceContexts[i];
        }
        return null;
    }

    private static UnixSwapchainCaptureRecord? FindSwapchainByHandleLocked(ulong swapchain)
    {
        for (var i = 0; i < s_swapchainCount; i++)
        {
            if (s_swapchains[i].Swapchain == swapchain) return s_swapchains[i];
        }
        return null;
    }

    private static UnixSwapchainCaptureRecord? FindSwapchainBySurfaceLocked(ulong surface)
    {
        for (var i = s_swapchainCount - 1; i >= 0; i--)
        {
            if (s_swapchains[i].Surface == surface) return s_swapchains[i];
        }
        return null;
    }

    private static void RecountPendingCapturesLocked()
    {
        var count = 0;
        for (var i = 0; i < s_swapchainCount; i++)
        {
            if (s_swapchains[i].HasPendingCapture) count++;
        }
        Volatile.Write(ref s_pendingCaptureCount, count);
    }

    private static void RemoveSwapchainByHandleLocked(ulong swapchain)
    {
        for (var i = s_swapchainCount - 1; i >= 0; i--)
        {
            if (s_swapchains[i].Swapchain == swapchain)
            {
                s_swapchains[i] = s_swapchains[--s_swapchainCount];
                s_swapchains[s_swapchainCount] = null!;
            }
        }
        RecountPendingCapturesLocked();
    }

    private static void RemoveSwapchainsBySurfaceLocked(ulong surface)
    {
        for (var i = s_swapchainCount - 1; i >= 0; i--)
        {
            if (s_swapchains[i].Surface == surface)
            {
                s_swapchains[i] = s_swapchains[--s_swapchainCount];
                s_swapchains[s_swapchainCount] = null!;
            }
        }
        RecountPendingCapturesLocked();
    }

    private static void AddSwapchainLocked(UnixSwapchainCaptureRecord record)
    {
        if (record.Surface != 0) RemoveSwapchainsBySurfaceLocked(record.Surface);
        RemoveSwapchainByHandleLocked(record.Swapchain);
        if (s_swapchainCount == s_swapchains.Length)
        {
            Array.Resize(ref s_swapchains, s_swapchains.Length == 0 ? 4 : s_swapchains.Length * 2);
        }
        s_swapchains[s_swapchainCount++] = record;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint InterceptGetDeviceProcAddr(nint device, nint procNameUtf8)
    {
        var realGetDevice = (delegate* unmanaged[Cdecl]<nint, nint, nint>)Volatile.Read(ref s_realGetDeviceProcAddr);
        if (realGetDevice == null) return 0;

        var real = realGetDevice(device, procNameUtf8);
        if (real != 0 && procNameUtf8 != 0)
        {
            var nameSpan = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)procNameUtf8);
            if (nameSpan.SequenceEqual("vkCreateSwapchainKHR"u8))
            {
                if (device != 0) s_deviceCreateSwapchainMap[device] = real;
                Volatile.Write(ref s_realCreateSwapchainKhr, real);
                return (nint)(delegate* unmanaged[Cdecl]<nint, VkSwapchainCreateInfoKHR*, nint, ulong*, int>)&InterceptCreateSwapchainKHR;
            }

            if (nameSpan.SequenceEqual("vkQueuePresentKHR"u8))
            {
                if (device != 0) s_deviceQueuePresentMap[device] = real;
                Volatile.Write(ref s_realQueuePresentKhr, real);
                return (nint)(delegate* unmanaged[Cdecl]<nint, VkPresentInfoKHR*, int>)&InterceptQueuePresentKHR;
            }
        }

        return real;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int InterceptCreateSwapchainKHR(
        nint device,
        VkSwapchainCreateInfoKHR* pCreateInfo,
        nint pAllocator,
        ulong* pSwapchain)
    {
        var procPtr = device != 0 && s_deviceCreateSwapchainMap.TryGetValue(device, out var perDeviceProc)
            ? perDeviceProc
            : Volatile.Read(ref s_realCreateSwapchainKhr);
        var realCreate = (delegate* unmanaged[Cdecl]<nint, VkSwapchainCreateInfoKHR*, nint, ulong*, int>)procPtr;
        if (realCreate == null) return -13;

        if (pCreateInfo == null)
        {
            return realCreate(device, pCreateInfo, pAllocator, pSwapchain);
        }

        var wantsTransferSrc = ShouldRequestTransferSrc(device, pCreateInfo->surface);
        var effectiveInfo = *pCreateInfo;
        if (wantsTransferSrc)
        {
            effectiveInfo.imageUsage |= VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
        }

        var result = realCreate(device, &effectiveInfo, pAllocator, pSwapchain);
        var transferSrcActive = wantsTransferSrc && result == 0;

        if (result != 0 && wantsTransferSrc)
        {
            effectiveInfo = *pCreateInfo;
            effectiveInfo.oldSwapchain = 0; // Never reuse a potentially retired oldSwapchain (VUID-01933).
            result = realCreate(device, &effectiveInfo, pAllocator, pSwapchain);
            transferSrcActive = false;
        }

        if (result == 0 && pSwapchain != null && *pSwapchain != 0)
        {
            RegisterSwapchainImages(device, *pSwapchain, in effectiveInfo, pCreateInfo->oldSwapchain, transferSrcActive);
        }

        return result;
    }

    private static bool ShouldRequestTransferSrc(nint device, ulong surface)
    {
        if (device == 0 || surface == 0) return false;
        UnixDeviceCaptureContext? devCtx;
        lock (s_captureStateLock)
        {
            devCtx = FindDeviceContextLocked(device);
        }
        if (devCtx is null || devCtx.PhysicalDevice == 0 || devCtx.GetPhysicalDeviceSurfaceCapabilitiesKhr == 0)
        {
            return false;
        }

        var getCaps = (delegate* unmanaged[Cdecl]<nint, ulong, VkSurfaceCapabilitiesKHR*, int>)devCtx.GetPhysicalDeviceSurfaceCapabilitiesKhr;
        VkSurfaceCapabilitiesKHR caps = default;
        if (getCaps(devCtx.PhysicalDevice, surface, &caps) != 0)
        {
            return false;
        }

        return (caps.supportedUsageFlags & VK_IMAGE_USAGE_TRANSFER_SRC_BIT) != 0;
    }

    private static void RegisterSwapchainImages(
        nint device,
        ulong swapchain,
        in VkSwapchainCreateInfoKHR createInfo,
        ulong oldSwapchain,
        bool supportsTransferSrc)
    {
        try
        {
            UnixDeviceCaptureContext? devCtx;
            lock (s_captureStateLock)
            {
                if (oldSwapchain != 0) RemoveSwapchainByHandleLocked(oldSwapchain);
                devCtx = FindDeviceContextLocked(device);
            }

            ulong[] images = [];
            if (supportsTransferSrc && devCtx is not null && devCtx.Procs[ProcGetSwapchainImages] != 0)
            {
                var getImages = (delegate* unmanaged[Cdecl]<nint, ulong, uint*, ulong*, int>)devCtx.Procs[ProcGetSwapchainImages];
                uint count = 0;
                if (getImages(device, swapchain, &count, null) == 0 && count > 0 && count <= 32)
                {
                    images = new ulong[count];
                    fixed (ulong* pImages = images)
                    {
                        if (getImages(device, swapchain, &count, pImages) != 0)
                        {
                            images = [];
                        }
                    }
                }
            }

            var record = new UnixSwapchainCaptureRecord(
                swapchain,
                device,
                createInfo.surface,
                createInfo.imageFormat,
                createInfo.imageExtentWidth,
                createInfo.imageExtentHeight,
                supportsTransferSrc && images.Length > 0,
                images);
            lock (s_captureStateLock)
            {
                AddSwapchainLocked(record);
            }
        }
        catch
        {
            // Never propagate managed exceptions across [UnmanagedCallersOnly] Vulkan callbacks.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int InterceptQueuePresentKHR(nint queue, VkPresentInfoKHR* pPresentInfo)
    {
        if (Volatile.Read(ref s_pendingCaptureCount) != 0 && pPresentInfo != null)
        {
            CapturePendingSwapchainsBeforePresent(queue, pPresentInfo);
        }

        nint procPtr = 0;
        if (s_deviceQueuePresentMap.Count > 1 && pPresentInfo != null && pPresentInfo->swapchainCount > 0 && pPresentInfo->pSwapchains != null)
        {
            nint dev = 0;
            lock (s_captureStateLock)
            {
                var rec = FindSwapchainByHandleLocked(pPresentInfo->pSwapchains[0]);
                if (rec is not null) dev = rec.Device;
            }
            if (dev != 0 && s_deviceQueuePresentMap.TryGetValue(dev, out var perDeviceProc))
            {
                procPtr = perDeviceProc;
            }
        }
        if (procPtr == 0)
        {
            procPtr = Volatile.Read(ref s_realQueuePresentKhr);
        }

        var realPresent = (delegate* unmanaged[Cdecl]<nint, VkPresentInfoKHR*, int>)procPtr;
        return realPresent != null ? realPresent(queue, pPresentInfo) : -13;
    }

    private static void CapturePendingSwapchainsBeforePresent(nint queue, VkPresentInfoKHR* pPresentInfo)
    {
        try
        {
            var count = pPresentInfo->swapchainCount;
            if (count == 0 || pPresentInfo->pSwapchains == null || pPresentInfo->pImageIndices == null) return;

            for (uint i = 0; i < count; i++)
            {
                var sc = pPresentInfo->pSwapchains[i];
                var imageIndex = pPresentInfo->pImageIndices[i];
                UnixSwapchainCaptureRecord? record;
                int visibleW;
                int visibleH;
                UnixDeviceCaptureContext? devCtx;
                lock (s_captureStateLock)
                {
                    record = FindSwapchainByHandleLocked(sc);
                    if (record is null || !record.HasPendingCapture) continue;
                    visibleW = record.PendingVisibleWidth;
                    visibleH = record.PendingVisibleHeight;
                    record.HasPendingCapture = false;
                    RecountPendingCapturesLocked();
                    devCtx = FindDeviceContextLocked(record.Device);
                }

                var result = CaptureSwapchainImageCore(queue, record, devCtx, imageIndex, visibleW, visibleH);
                lock (s_captureStateLock)
                {
                    record.CompletedCapture = result;
                    record.HasCompletedCapture = true;
                }
            }
        }
        catch
        {
            // Never propagate managed exceptions across [UnmanagedCallersOnly] Vulkan callbacks.
        }
    }

    private static FrameCaptureResult VkCallFailed(string op, int vkResult)
        => FrameCaptureResult.Failure(string.Concat(op, " failed (VkResult=", vkResult.ToString(CultureInfo.InvariantCulture), ")."));

    private static FrameCaptureResult CaptureSwapchainImageCore(
        nint queue,
        UnixSwapchainCaptureRecord record,
        UnixDeviceCaptureContext? devCtx,
        uint imageIndex,
        int visibleWidth,
        int visibleHeight)
    {
        if (!record.SupportsTransferSrc)
            return FrameCaptureResult.Failure("Vulkan swapchain does not support VK_IMAGE_USAGE_TRANSFER_SRC_BIT for direct GPU readback.");
        if (imageIndex >= (uint)record.Images.Length)
            return FrameCaptureResult.Failure("Swapchain image index out of range.");
        if (!VulkanSwapchainPixelDecoder.IsSupportedFormat(record.Format))
            return FrameCaptureResult.Failure("Unsupported Vulkan swapchain pixel format.");
        if (devCtx is null || !devCtx.IsCaptureReady)
            return FrameCaptureResult.Failure("Vulkan device capture functions are not initialized.");

        var copyW = visibleWidth > 0 ? Math.Min(visibleWidth, (int)record.ExtentWidth) : (int)record.ExtentWidth;
        var copyH = visibleHeight > 0 ? Math.Min(visibleHeight, (int)record.ExtentHeight) : (int)record.ExtentHeight;
        if (copyW <= 0 || copyH <= 0)
            return FrameCaptureResult.Failure("Invalid Vulkan swapchain capture extent.");

        var byteCountLong = (long)copyW * copyH * 4L;
        if (byteCountLong <= 0 || byteCountLong > int.MaxValue)
            return FrameCaptureResult.Failure("Vulkan capture buffer size overflow.");

        var device = record.Device;
        var image = record.Images[imageIndex];
        var byteSize = (ulong)byteCountLong;
        var procs = devCtx.Procs;

        var deviceWaitIdle = (delegate* unmanaged[Cdecl]<nint, int>)procs[ProcDeviceWaitIdle];
        var queueWaitIdle = (delegate* unmanaged[Cdecl]<nint, int>)procs[ProcQueueWaitIdle];
        var queueSubmit = (delegate* unmanaged[Cdecl]<nint, uint, VkSubmitInfo*, ulong, int>)procs[ProcQueueSubmit];
        var createBuffer = (delegate* unmanaged[Cdecl]<nint, VkBufferCreateInfo*, nint, ulong*, int>)procs[ProcCreateBuffer];
        var destroyBuffer = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)procs[ProcDestroyBuffer];
        var getBufferMemReqs = (delegate* unmanaged[Cdecl]<nint, ulong, VkMemoryRequirements*, void>)procs[ProcGetBufferMemoryRequirements];
        var allocateMemory = (delegate* unmanaged[Cdecl]<nint, VkMemoryAllocateInfo*, nint, ulong*, int>)procs[ProcAllocateMemory];
        var freeMemory = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)procs[ProcFreeMemory];
        var bindBufferMemory = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, ulong, int>)procs[ProcBindBufferMemory];
        var mapMemory = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, ulong, uint, void**, int>)procs[ProcMapMemory];
        var unmapMemory = (delegate* unmanaged[Cdecl]<nint, ulong, void>)procs[ProcUnmapMemory];
        var invalidateMapped = (delegate* unmanaged[Cdecl]<nint, uint, VkMappedMemoryRange*, int>)procs[ProcInvalidateMappedMemoryRanges];
        var createCmdPool = (delegate* unmanaged[Cdecl]<nint, VkCommandPoolCreateInfo*, nint, ulong*, int>)procs[ProcCreateCommandPool];
        var destroyCmdPool = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)procs[ProcDestroyCommandPool];
        var allocCmdBufs = (delegate* unmanaged[Cdecl]<nint, VkCommandBufferAllocateInfo*, nint*, int>)procs[ProcAllocateCommandBuffers];
        var freeCmdBufs = (delegate* unmanaged[Cdecl]<nint, ulong, uint, nint*, void>)procs[ProcFreeCommandBuffers];
        var beginCmdBuf = (delegate* unmanaged[Cdecl]<nint, VkCommandBufferBeginInfo*, int>)procs[ProcBeginCommandBuffer];
        var endCmdBuf = (delegate* unmanaged[Cdecl]<nint, int>)procs[ProcEndCommandBuffer];
        var cmdBarrier = (delegate* unmanaged[Cdecl]<nint, uint, uint, uint, uint, nint, uint, VkBufferMemoryBarrier*, uint, VkImageMemoryBarrier*, void>)procs[ProcCmdPipelineBarrier];
        var cmdCopyImgToBuf = (delegate* unmanaged[Cdecl]<nint, ulong, uint, ulong, uint, VkBufferImageCopy*, void>)procs[ProcCmdCopyImageToBuffer];

        ulong stagingBuffer = 0;
        ulong stagingMemory = 0;
        ulong commandPool = 0;
        nint commandBuffer = 0;
        var isMapped = false;

        try
        {
            var res = deviceWaitIdle(device);
            if (res != 0) return VkCallFailed("vkDeviceWaitIdle", res);

            var bufInfo = new VkBufferCreateInfo
            {
                sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO,
                size = byteSize,
                usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT,
                sharingMode = VK_SHARING_MODE_EXCLUSIVE
            };
            res = createBuffer(device, &bufInfo, 0, &stagingBuffer);
            if (res != 0 || stagingBuffer == 0) return VkCallFailed("vkCreateBuffer", res);

            VkMemoryRequirements memReqs = default;
            getBufferMemReqs(device, stagingBuffer, &memReqs);

            var memProps = devCtx.MemoryProperties;
            var memTypes = new ReadOnlySpan<VkMemoryType>(&memProps.memoryTypesRaw[0], 32);
            if (!VulkanSwapchainPixelDecoder.TrySelectHostVisibleMemoryType(
                    memReqs.memoryTypeBits,
                    memProps.memoryTypeCount,
                    memTypes,
                    out var memTypeIndex,
                    out var isHostCoherent))
            {
                return FrameCaptureResult.Failure("No host-visible Vulkan memory type available for staging readback buffer.");
            }

            var allocInfo = new VkMemoryAllocateInfo
            {
                sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO,
                allocationSize = memReqs.size,
                memoryTypeIndex = memTypeIndex
            };
            res = allocateMemory(device, &allocInfo, 0, &stagingMemory);
            if (res != 0 || stagingMemory == 0) return VkCallFailed("vkAllocateMemory", res);

            res = bindBufferMemory(device, stagingBuffer, stagingMemory, 0);
            if (res != 0) return VkCallFailed("vkBindBufferMemory", res);

            var poolInfo = new VkCommandPoolCreateInfo
            {
                sType = VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO,
                flags = VK_COMMAND_POOL_CREATE_TRANSIENT_BIT,
                queueFamilyIndex = devCtx.GraphicsQueueFamilyIndex
            };
            res = createCmdPool(device, &poolInfo, 0, &commandPool);
            if (res != 0 || commandPool == 0) return VkCallFailed("vkCreateCommandPool", res);

            var cmdAlloc = new VkCommandBufferAllocateInfo
            {
                sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO,
                commandPool = commandPool,
                level = VK_COMMAND_BUFFER_LEVEL_PRIMARY,
                commandBufferCount = 1u
            };
            res = allocCmdBufs(device, &cmdAlloc, &commandBuffer);
            if (res != 0 || commandBuffer == 0) return VkCallFailed("vkAllocateCommandBuffers", res);

            var beginInfo = new VkCommandBufferBeginInfo
            {
                sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO,
                flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT
            };
            res = beginCmdBuf(commandBuffer, &beginInfo);
            if (res != 0) return VkCallFailed("vkBeginCommandBuffer", res);

            var toTransferBarrier = new VkImageMemoryBarrier
            {
                sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
                srcAccessMask = VK_ACCESS_MEMORY_READ_BIT,
                dstAccessMask = VK_ACCESS_TRANSFER_READ_BIT,
                oldLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
                newLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                image = image,
                subresourceRange = new VkImageSubresourceRange
                {
                    aspectMask = VK_IMAGE_ASPECT_COLOR_BIT,
                    baseMipLevel = 0,
                    levelCount = 1,
                    baseArrayLayer = 0,
                    layerCount = 1
                }
            };
            cmdBarrier(commandBuffer, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT, 0, 0, 0, 0, null, 1, &toTransferBarrier);

            var copyRegion = new VkBufferImageCopy
            {
                bufferOffset = 0,
                bufferRowLength = 0,
                bufferImageHeight = 0,
                imageSubresource = new VkImageSubresourceLayers
                {
                    aspectMask = VK_IMAGE_ASPECT_COLOR_BIT,
                    mipLevel = 0,
                    baseArrayLayer = 0,
                    layerCount = 1
                },
                imageOffset = new VkOffset3D { x = 0, y = 0, z = 0 },
                imageExtent = new VkExtent3D { width = (uint)copyW, height = (uint)copyH, depth = 1u }
            };
            cmdCopyImgToBuf(commandBuffer, image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, stagingBuffer, 1u, &copyRegion);

            var toPresentBarrier = new VkImageMemoryBarrier
            {
                sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
                srcAccessMask = VK_ACCESS_TRANSFER_READ_BIT,
                dstAccessMask = VK_ACCESS_MEMORY_READ_BIT,
                oldLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                newLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
                srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                image = image,
                subresourceRange = toTransferBarrier.subresourceRange
            };
            cmdBarrier(commandBuffer, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, 0, 0, 0, 0, null, 1, &toPresentBarrier);

            var hostReadBarrier = new VkBufferMemoryBarrier
            {
                sType = VK_STRUCTURE_TYPE_BUFFER_MEMORY_BARRIER,
                srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT,
                dstAccessMask = VK_ACCESS_HOST_READ_BIT,
                srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                buffer = stagingBuffer,
                offset = 0,
                size = VK_WHOLE_SIZE
            };
            cmdBarrier(commandBuffer, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_HOST_BIT, 0, 0, 0, 1, &hostReadBarrier, 0, null);

            res = endCmdBuf(commandBuffer);
            if (res != 0) return VkCallFailed("vkEndCommandBuffer", res);

            var submitInfo = new VkSubmitInfo
            {
                sType = VK_STRUCTURE_TYPE_SUBMIT_INFO,
                commandBufferCount = 1u,
                pCommandBuffers = &commandBuffer
            };
            res = queueSubmit(queue, 1u, &submitInfo, 0);
            if (res != 0) return VkCallFailed("vkQueueSubmit", res);

            res = queueWaitIdle(queue);
            if (res != 0) return VkCallFailed("vkQueueWaitIdle", res);

            void* mappedPtr = null;
            res = mapMemory(device, stagingMemory, 0, byteSize, 0, &mappedPtr);
            if (res != 0 || mappedPtr == null) return VkCallFailed("vkMapMemory", res);
            isMapped = true;

            if (!isHostCoherent && invalidateMapped != null)
            {
                var range = new VkMappedMemoryRange
                {
                    sType = VK_STRUCTURE_TYPE_MAPPED_MEMORY_RANGE,
                    memory = stagingMemory,
                    offset = 0,
                    size = VK_WHOLE_SIZE
                };
                _ = invalidateMapped(device, 1u, &range);
            }

            var rawSpan = new ReadOnlySpan<byte>(mappedPtr, (int)byteCountLong);
            if (!VulkanSwapchainPixelDecoder.TryDecodeToBgra8888(rawSpan, copyW, copyH, record.Format, out var bgraPixels, out var decodeError))
            {
                return FrameCaptureResult.Failure(decodeError ?? "Failed to decode Vulkan swapchain pixels.");
            }

            return FrameCaptureResult.Success(new CapturedFrame(copyW, copyH, CapturedPixelFormat.Bgra8888, bgraPixels));
        }
        catch (Exception ex)
        {
            return FrameCaptureResult.Failure("Unix Vulkan GPU surface readback failed: " + ex.Message);
        }
        finally
        {
            if (isMapped) unmapMemory(device, stagingMemory);
            if (commandBuffer != 0 && commandPool != 0) freeCmdBufs(device, commandPool, 1u, &commandBuffer);
            if (commandPool != 0) destroyCmdPool(device, commandPool, 0);
            if (stagingBuffer != 0) destroyBuffer(device, stagingBuffer, 0);
            if (stagingMemory != 0) freeMemory(device, stagingMemory, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct VkExtent2D { public uint width; public uint height; }
    [StructLayout(LayoutKind.Sequential)] private struct VkExtent3D { public uint width; public uint height; public uint depth; }
    [StructLayout(LayoutKind.Sequential)] private struct VkOffset3D { public int x; public int y; public int z; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSurfaceCapabilitiesKHR { public uint minImageCount; public uint maxImageCount; public VkExtent2D currentExtent; public VkExtent2D minImageExtent; public VkExtent2D maxImageExtent; public uint maxImageArrayLayers; public uint supportedTransforms; public uint currentTransform; public uint supportedCompositeAlpha; public uint supportedUsageFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSwapchainCreateInfoKHR { public uint sType; public nint pNext; public uint flags; public ulong surface; public uint minImageCount; public uint imageFormat; public uint imageColorSpace; public uint imageExtentWidth; public uint imageExtentHeight; public uint imageArrayLayers; public uint imageUsage; public uint imageSharingMode; public uint queueFamilyIndexCount; public nint pQueueFamilyIndices; public uint preTransform; public uint compositeAlpha; public uint presentMode; public uint clipped; public ulong oldSwapchain; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPresentInfoKHR { public uint sType; public nint pNext; public uint waitSemaphoreCount; public ulong* pWaitSemaphores; public uint swapchainCount; public ulong* pSwapchains; public uint* pImageIndices; public int* pResults; }
    [StructLayout(LayoutKind.Sequential)] private struct VkBufferCreateInfo { public uint sType; public nint pNext; public uint flags; public ulong size; public uint usage; public uint sharingMode; public uint queueFamilyIndexCount; public uint* pQueueFamilyIndices; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryRequirements { public ulong size; public ulong alignment; public uint memoryTypeBits; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryAllocateInfo { public uint sType; public nint pNext; public ulong allocationSize; public uint memoryTypeIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMappedMemoryRange { public uint sType; public nint pNext; public ulong memory; public ulong offset; public ulong size; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandPoolCreateInfo { public uint sType; public nint pNext; public uint flags; public uint queueFamilyIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandBufferAllocateInfo { public uint sType; public nint pNext; public ulong commandPool; public uint level; public uint commandBufferCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandBufferBeginInfo { public uint sType; public nint pNext; public uint flags; public nint pInheritanceInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageSubresourceRange { public uint aspectMask; public uint baseMipLevel; public uint levelCount; public uint baseArrayLayer; public uint layerCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageMemoryBarrier { public uint sType; public nint pNext; public uint srcAccessMask; public uint dstAccessMask; public uint oldLayout; public uint newLayout; public uint srcQueueFamilyIndex; public uint dstQueueFamilyIndex; public ulong image; public VkImageSubresourceRange subresourceRange; }
    [StructLayout(LayoutKind.Sequential)] private struct VkBufferMemoryBarrier { public uint sType; public nint pNext; public uint srcAccessMask; public uint dstAccessMask; public uint srcQueueFamilyIndex; public uint dstQueueFamilyIndex; public ulong buffer; public ulong offset; public ulong size; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageSubresourceLayers { public uint aspectMask; public uint mipLevel; public uint baseArrayLayer; public uint layerCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkBufferImageCopy { public ulong bufferOffset; public uint bufferRowLength; public uint bufferImageHeight; public VkImageSubresourceLayers imageSubresource; public VkOffset3D imageOffset; public VkExtent3D imageExtent; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSubmitInfo { public uint sType; public nint pNext; public uint waitSemaphoreCount; public ulong* pWaitSemaphores; public uint* pWaitDstStageMask; public uint commandBufferCount; public nint* pCommandBuffers; public uint signalSemaphoreCount; public ulong* pSignalSemaphores; }

    /// <summary>
    /// Destroys a <c>VkSurfaceKHR</c> via <c>vkDestroySurfaceKHR</c>.
    /// IMPORTANT: Never call after <c>ImpellerContext.VulkanSwapchainCreateNew</c> succeeds — Impeller takes ownership of the surface.
    /// </summary>
    public void DestroySurface(nint vkInstance, nint vkSurface)
        => DestroySurface(vkInstance, unchecked((ulong)(nuint)vkSurface));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsModule && _vulkanModule != 0)
        {
            NativeLibrary.Free(_vulkanModule);
        }
    }

    private static bool TryLoadLibrary(out nint handle, out string loadedName)
    {
        for (var i = 0; i < s_defaultLibraryNames.Length; i++)
        {
            var candidate = s_defaultLibraryNames[i];
            if (NativeLibrary.TryLoad(candidate, out handle))
            {
                loadedName = candidate;
                return true;
            }
        }

        handle = 0;
        loadedName = string.Empty;
        return false;
    }
}
