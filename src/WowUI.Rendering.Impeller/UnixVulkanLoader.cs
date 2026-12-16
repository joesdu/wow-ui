using System.Runtime.InteropServices;
using System.Text;

namespace WowUI.Rendering.Impeller;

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
/// </summary>
public sealed unsafe class UnixVulkanLoader : IDisposable
{
    private static readonly string[] s_defaultLibraryNames = ["libvulkan.so.1", "libvulkan.so"];

    private readonly nint _vulkanModule;
    private readonly bool _ownsModule;
    private readonly delegate* unmanaged[Cdecl]<nint, nint, nint> _vkGetInstanceProcAddr;
    private readonly Func<nint, nint, nint>? _managedResolver;
    private bool _disposed;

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

    /// <summary>Zero-allocation proc resolver passed directly into <see cref="Avalonia.NImpeller.ImpellerContext.CreateVulkanNew(Func{nint, nint, nint}, bool)"/>.</summary>
    public nint GetInstanceProcAddr(nint vkInstance, nint procNameUtf8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_managedResolver is not null)
        {
            return _managedResolver(vkInstance, procNameUtf8);
        }

        return _vkGetInstanceProcAddr(vkInstance, procNameUtf8);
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

        var destroyFnPtr = GetInstanceProcAddr(vkInstance, "vkDestroySurfaceKHR");
        if (destroyFnPtr == 0) return;

        var destroyFn = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)destroyFnPtr;
        destroyFn(vkInstance, vkSurface, 0);
    }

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
