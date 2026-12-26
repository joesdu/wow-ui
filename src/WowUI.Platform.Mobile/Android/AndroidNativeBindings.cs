using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Rendering.Abstractions;
using UnixVulkanLoader = WowUI.Rendering.Impeller.UnixVulkanLoader;
using VkAndroidSurfaceCreateInfoKHR = WowUI.Rendering.Impeller.VkAndroidSurfaceCreateInfoKHR;

namespace WowUI.Platform.Mobile.Android;

/// <summary>Blittable Khronos <c>VkExtent2D</c> matching <c>vulkan_core.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VkExtent2D
{
    public uint Width;
    public uint Height;
}

/// <summary>Blittable Khronos <c>VkSurfaceCapabilitiesKHR</c> matching <c>vulkan_core.h</c> (52 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VkSurfaceCapabilitiesKHR
{
    public uint MinImageCount;
    public uint MaxImageCount;
    public VkExtent2D CurrentExtent;
    public VkExtent2D MinImageExtent;
    public VkExtent2D MaxImageExtent;
    public uint MaxImageArrayLayers;
    public uint SupportedTransforms;
    public uint CurrentTransform;
    public uint SupportedCompositeAlpha;
    public uint SupportedUsageFlags;
}

/// <summary>Blittable Khronos <c>VkPhysicalDeviceSurfaceInfo2KHR</c> matching <c>vulkan_core.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VkPhysicalDeviceSurfaceInfo2KHR
{
    public uint StructureType;
    public nint Next;
    public ulong Surface;
}

/// <summary>Blittable Khronos <c>VkSurfaceCapabilities2KHR</c> matching <c>vulkan_core.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VkSurfaceCapabilities2KHR
{
    public uint StructureType;
    public nint Next;
    public VkSurfaceCapabilitiesKHR SurfaceCapabilities;
}

/// <summary>
/// Resolves Android <c>VkSurfaceCapabilitiesKHR</c> extents so <c>ImpellerContext.VulkanSwapchainCreateNew</c>
/// (which initializes <c>KHRSwapchainImplVK</c> with a <c>1x1</c> placeholder clamped to
/// <c>[minImageExtent, maxImageExtent]</c>) creates swapchain images, render targets, and viewports at full
/// native <c>ANativeWindow</c> resolution instead of collapsing to <c>1x1</c>.
/// </summary>
internal static class AndroidVulkanSurfaceExtentPatcher
{
    internal const uint UnconstrainedExtentSentinel = 0xFFFFFFFFu;

    private static readonly Lock s_lock = new();
    private static readonly Dictionary<ulong, (int Width, int Height)> s_surfaceExtents = new();
    private static int s_lastKnownWidth;
    private static int s_lastKnownHeight;
    private static string s_lastDiagnostics = "none";

    internal static string LastDiagnostics
    {
        get
        {
            lock (s_lock)
            {
                return s_lastDiagnostics;
            }
        }
    }

    internal static void RegisterSurfaceExtent(ulong vkSurface, int width, int height)
    {
        if (vkSurface == 0 || width <= 0 || height <= 0)
        {
            return;
        }

        lock (s_lock)
        {
            if (s_surfaceExtents.Count >= 16)
            {
                s_surfaceExtents.Clear();
            }

            s_surfaceExtents[vkSurface] = (width, height);
            s_lastKnownWidth = width;
            s_lastKnownHeight = height;
        }
    }

    internal static void UnregisterSurface(ulong vkSurface)
    {
        if (vkSurface == 0)
        {
            return;
        }

        lock (s_lock)
        {
            s_surfaceExtents.Remove(vkSurface);
        }
    }

    internal static bool TryGetRegisteredExtent(ulong vkSurface, out int width, out int height)
    {
        lock (s_lock)
        {
            if (vkSurface != 0 && s_surfaceExtents.TryGetValue(vkSurface, out var pair))
            {
                width = pair.Width;
                height = pair.Height;
                return width > 0 && height > 0;
            }

            if (s_lastKnownWidth > 0 && s_lastKnownHeight > 0)
            {
                width = s_lastKnownWidth;
                height = s_lastKnownHeight;
                return true;
            }
        }

        width = 0;
        height = 0;
        return false;
    }

    internal static bool PatchSurfaceCapabilities(ulong vkSurface, ref VkSurfaceCapabilitiesKHR caps)
    {
        var rawW = caps.CurrentExtent.Width;
        var rawH = caps.CurrentExtent.Height;
        var rawMinW = caps.MinImageExtent.Width;
        var rawMinH = caps.MinImageExtent.Height;
        var rawMaxW = caps.MaxImageExtent.Width;
        var rawMaxH = caps.MaxImageExtent.Height;

        uint targetW;
        uint targetH;
        if (rawW != UnconstrainedExtentSentinel && rawH != UnconstrainedExtentSentinel && rawW > 1u && rawH > 1u)
        {
            targetW = rawW;
            targetH = rawH;
        }
        else if (TryGetRegisteredExtent(vkSurface, out var regW, out var regH) && regW > 1 && regH > 1)
        {
            var minW = Math.Max(1u, rawMinW);
            var minH = Math.Max(1u, rawMinH);
            var maxW = rawMaxW >= minW ? rawMaxW : (uint)regW;
            var maxH = rawMaxH >= minH ? rawMaxH : (uint)regH;
            targetW = Math.Clamp((uint)regW, minW, maxW);
            targetH = Math.Clamp((uint)regH, minH, maxH);
        }
        else
        {
            lock (s_lock)
            {
                s_lastDiagnostics =
                    $"caps raw=0x{rawW:X}x0x{rawH:X} min={rawMinW}x{rawMinH} max={rawMaxW}x{rawMaxH} skipped=True";
            }
            return false;
        }

        // Avalonia.NImpeller's ImpellerVulkanSwapchainCreateNew passes a 1x1 placeholder size into
        // KHRSwapchainImplVK and clamps it against [minImageExtent, maxImageExtent]. Android's libvulkan
        // reports minImageExtent=(1,1) and maxImageExtent=(4096,4096) even when currentExtent is full-screen,
        // so clamping collapses Impeller's swapchain AND internal render-target/viewport size to 1x1.
        // Pinning [minImageExtent, maxImageExtent] to targetExtent matches Win32/X11 semantics and lets
        // Impeller create swapchain images, MSAA/depth attachments, and viewports at full native resolution.
        var patched = caps.CurrentExtent.Width != targetW
            || caps.CurrentExtent.Height != targetH
            || caps.MinImageExtent.Width != targetW
            || caps.MinImageExtent.Height != targetH
            || caps.MaxImageExtent.Width != targetW
            || caps.MaxImageExtent.Height != targetH;

        caps.CurrentExtent.Width = targetW;
        caps.CurrentExtent.Height = targetH;
        caps.MinImageExtent.Width = targetW;
        caps.MinImageExtent.Height = targetH;
        caps.MaxImageExtent.Width = targetW;
        caps.MaxImageExtent.Height = targetH;

        lock (s_lock)
        {
            s_lastDiagnostics =
                $"caps raw=0x{rawW:X}x0x{rawH:X} rawMin={rawMinW}x{rawMinH} rawMax={rawMaxW}x{rawMaxH} -> pinned={targetW}x{targetH} patched={patched} xform={caps.CurrentTransform}";
        }

        return patched;
    }
}

/// <summary>Khronos EGL 1.4/1.5 constants used by Android OpenGL ES 3.0 fallback.</summary>
public static class AndroidEglConstants
{
    public const int EglFalse = 0;
    public const int EglTrue = 1;
    public const nint EglDefaultDisplay = 0;
    public const nint EglNoDisplay = 0;
    public const nint EglNoContext = 0;
    public const nint EglNoSurface = 0;

    public const int EglBufferSize = 0x3020;
    public const int EglAlphaSize = 0x3021;
    public const int EglBlueSize = 0x3022;
    public const int EglGreenSize = 0x3023;
    public const int EglRedSize = 0x3024;
    public const int EglDepthSize = 0x3025;
    public const int EglStencilSize = 0x3026;
    public const int EglSurfaceType = 0x3033;
    public const int EglNone = 0x3038;
    public const int EglRenderableType = 0x3040;
    public const int EglWidth = 0x3057;
    public const int EglHeight = 0x3056;
    public const int EglContextClientVersion = 0x3098;

    public const int EglWindowBit = 0x0004;
    public const int EglOpenglEs2Bit = 0x0004;
    public const int EglOpenglEs3Bit = 0x0040;

    /// <summary>Default RGBA8888 + D24S8 + OpenGL ES 3.0 EGL configuration attribute list.</summary>
    public static ReadOnlySpan<int> DefaultConfigAttributes =>
    [
        EglSurfaceType, EglWindowBit,
        EglRenderableType, EglOpenglEs3Bit,
        EglRedSize, 8,
        EglGreenSize, 8,
        EglBlueSize, 8,
        EglAlphaSize, 8,
        EglDepthSize, 24,
        EglStencilSize, 8,
        EglNone
    ];

    /// <summary>EGL context attribute list requesting an OpenGL ES 3.0 context.</summary>
    public static ReadOnlySpan<int> OpenGles3ContextAttributes =>
    [
        EglContextClientVersion, 3,
        EglNone
    ];
}

/// <summary>
/// Abstraction over Android NDK native window, Vulkan (<c>libvulkan.so</c>), and EGL (<c>libEGL.so</c>) calls,
/// enabling live Android execution via <see cref="LiveAndroidNativeDriver"/> and deterministic unit tests off-device.
/// </summary>
public interface IAndroidNativeDriver
{
    /// <summary>True when <c>libvulkan.so</c> and <c>vkGetInstanceProcAddr</c> are available on the host.</summary>
    bool IsVulkanAvailable { get; }

    /// <summary>True when <c>libEGL.so</c> and OpenGL ES 3.0 are available on the host.</summary>
    bool IsOpenGlesAvailable { get; }

    void AcquireNativeWindow(nint nativeWindow);
    void ReleaseNativeWindow(nint nativeWindow);

    nint GetVulkanInstanceProcAddr(nint vkInstance, nint procNameUtf8);
    nint CreateAndroidVulkanSurface(nint vkInstance, nint nativeWindow);
    void DestroyVulkanSurface(nint vkInstance, nint vkSurface);

    bool InitializeEglContext(out nint display, out nint config, out nint context);
    nint CreateEglWindowSurface(nint display, nint config, nint nativeWindow);
    void DestroyEglWindowSurface(nint display, nint surface);
    void DestroyEglContext(nint display, nint context);
    bool MakeEglCurrent(nint display, nint surface, nint context);
    void ReleaseEglCurrent(nint display) { }
    bool SwapEglBuffers(nint display, nint surface);
    nint GetEglProcAddress(string procName);
}

/// <summary>
/// Pure-native Android <c>ANativeWindow</c> JNI conversion helpers (<c>libandroid.so</c>),
/// converting a Java <c>android.view.Surface</c> <c>jobject</c> into a native <c>ANativeWindow*</c>.
/// </summary>
public static class AndroidNativeWindowInterop
{
    /// <summary>
    /// Acquires an <c>ANativeWindow*</c> from a Java <c>android.view.Surface</c> <c>jobject</c> via
    /// <c>ANativeWindow_fromSurface</c>. Caller must balance with <see cref="Release"/>.
    /// Returns 0 off-Android or when either handle is 0.
    /// </summary>
    public static nint FromJavaSurface(nint jniEnv, nint javaSurface)
    {
        if (!OperatingSystem.IsAndroid() || jniEnv == 0 || javaSurface == 0)
        {
            return 0;
        }

        return AndroidNativeInterop.ANativeWindowFromSurface(jniEnv, javaSurface);
    }

    /// <summary>Decrements the reference count on an <c>ANativeWindow*</c> via <c>ANativeWindow_release</c>.</summary>
    public static void Release(nint nativeWindow)
    {
        if (OperatingSystem.IsAndroid() && nativeWindow != 0)
        {
            AndroidNativeInterop.ANativeWindowRelease(nativeWindow);
        }
    }
}

/// <summary>
/// Pure-native Android NDK <c>[LibraryImport]</c> interop bindings for <c>libandroid.so</c>, <c>libvulkan.so</c>,
/// and <c>libEGL.so</c>. Zero <c>[DllImport]</c>, zero reflection, 100% Native AOT compatible.
/// All entry points are guarded by <see cref="OperatingSystem.IsAndroid"/> at call sites.
/// </summary>
internal static unsafe partial class AndroidNativeInterop
{
    // ---- libandroid.so (ANativeWindow + AChoreographer) ----

    [LibraryImport("libandroid.so", EntryPoint = "ANativeWindow_fromSurface")]
    internal static partial nint ANativeWindowFromSurface(nint jniEnv, nint javaSurface);

    [LibraryImport("libandroid.so", EntryPoint = "ANativeWindow_acquire")]
    internal static partial void ANativeWindowAcquire(nint window);

    [LibraryImport("libandroid.so", EntryPoint = "ANativeWindow_release")]
    internal static partial void ANativeWindowRelease(nint window);

    [LibraryImport("libandroid.so", EntryPoint = "ANativeWindow_getWidth")]
    internal static partial int ANativeWindowGetWidth(nint window);

    [LibraryImport("libandroid.so", EntryPoint = "ANativeWindow_getHeight")]
    internal static partial int ANativeWindowGetHeight(nint window);

    [LibraryImport("libandroid.so", EntryPoint = "AChoreographer_getInstance")]
    internal static partial nint AChoreographerGetInstance();

    // Note: AChoreographer_postFrameCallback64 was introduced in Android API 29, whereas
    // SupportedOSPlatformVersion=24.0 targets API 24+. Resolve postFrameCallback64 dynamically
    // via NativeLibrary.TryGetExport and fall back cleanly to API-24 AChoreographer_postFrameCallback.
    [LibraryImport("libandroid.so", EntryPoint = "AChoreographer_postFrameCallback")]
    internal static partial void AChoreographerPostFrameCallbackLegacy(
        nint choreographer,
        delegate* unmanaged[Cdecl]<nint, nint, void> callback,
        nint data);

    // ---- libvulkan.so & libEGL.so ----
    // Resolved dynamically via NativeLibrary.TryLoad + TryGetExport in LiveAndroidNativeDriver
    // so calls from the dedicated Raster thread never contend on monodroid's DSO loader lock.
}

/// <summary>
/// Live Android NDK driver invoking <c>libandroid.so</c>, <c>libvulkan.so</c>, and <c>libEGL.so</c>
/// strictly when <see cref="OperatingSystem.IsAndroid"/> is true.
/// </summary>
public sealed unsafe class LiveAndroidNativeDriver : IAndroidNativeDriver
{
    public static LiveAndroidNativeDriver Shared { get; } = new();

    private readonly Lazy<bool> _vulkanAvailable;
    private readonly Lazy<bool> _eglAvailable;

    private nint _vkLibHandle;
    private delegate* unmanaged[Cdecl]<nint, nint, nint> _vkGetInstanceProcAddr;

    private static nint s_realGetSurfaceCaps;
    private static nint s_realGetSurfaceCaps2;

    /// <summary>Diagnostic summary of the most recent Android Vulkan surface capability negotiation.</summary>
    public static string LastVulkanSwapchainDiagnostics => AndroidVulkanSurfaceExtentPatcher.LastDiagnostics;

    private nint _eglLibHandle;
    private delegate* unmanaged[Cdecl]<nint, nint> _eglGetDisplay;
    private delegate* unmanaged[Cdecl]<nint, int*, int*, int> _eglInitialize;
    private delegate* unmanaged[Cdecl]<nint, int*, nint*, int, int*, int> _eglChooseConfig;
    private delegate* unmanaged[Cdecl]<nint, nint, nint, int*, nint> _eglCreateContext;
    private delegate* unmanaged[Cdecl]<nint, nint, nint, int*, nint> _eglCreateWindowSurface;
    private delegate* unmanaged[Cdecl]<nint, nint, nint, nint, int> _eglMakeCurrent;
    private delegate* unmanaged[Cdecl]<nint, nint, int> _eglSwapBuffers;
    private delegate* unmanaged[Cdecl]<nint, nint, int> _eglDestroySurface;
    private delegate* unmanaged[Cdecl]<nint, nint, int> _eglDestroyContext;
    private delegate* unmanaged[Cdecl]<nint, int> _eglTerminate;
    private delegate* unmanaged[Cdecl]<byte*, nint> _eglGetProcAddress;

    private LiveAndroidNativeDriver()
    {
        _vulkanAvailable = new Lazy<bool>(ProbeVulkan);
        _eglAvailable = new Lazy<bool>(ProbeEgl);
    }

    public bool IsVulkanAvailable => _vulkanAvailable.Value && _vkLibHandle != 0;
    public bool IsOpenGlesAvailable => _eglAvailable.Value && _eglLibHandle != 0;

    public void AcquireNativeWindow(nint nativeWindow)
    {
        if (OperatingSystem.IsAndroid() && nativeWindow != 0)
        {
            AndroidNativeInterop.ANativeWindowAcquire(nativeWindow);
        }
    }

    public void ReleaseNativeWindow(nint nativeWindow)
    {
        if (OperatingSystem.IsAndroid() && nativeWindow != 0)
        {
            AndroidNativeInterop.ANativeWindowRelease(nativeWindow);
        }
    }

    public nint GetVulkanInstanceProcAddr(nint vkInstance, nint procNameUtf8)
    {
        if (!OperatingSystem.IsAndroid() || procNameUtf8 == 0 || !IsVulkanAvailable || _vkGetInstanceProcAddr == null)
        {
            return 0;
        }

        var realPtr = _vkGetInstanceProcAddr(vkInstance, procNameUtf8);
        if (realPtr == 0)
        {
            return 0;
        }

        // Only intercept surface-capability queries (called from non-SuppressGCTransition ImpellerVulkanSwapchainCreateNew
        // and AcquireNextSurfaceNew). Never intercept vkDestroySurfaceKHR because Avalonia.NImpeller 3.50.0.7 marks
        // ImpellerVulkanSwapchainRelease with [SuppressGCTransition], where reverse P/Invoke into [UnmanagedCallersOnly] aborts CoreCLR.
        var nameSpan = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)procNameUtf8);
        if (nameSpan.SequenceEqual("vkGetPhysicalDeviceSurfaceCapabilitiesKHR"u8))
        {
            Volatile.Write(ref s_realGetSurfaceCaps, realPtr);
            return (nint)(delegate* unmanaged[Cdecl]<nint, ulong, VkSurfaceCapabilitiesKHR*, int>)&HookGetPhysicalDeviceSurfaceCapabilitiesKHR;
        }

        if (nameSpan.SequenceEqual("vkGetPhysicalDeviceSurfaceCapabilities2KHR"u8))
        {
            Volatile.Write(ref s_realGetSurfaceCaps2, realPtr);
            return (nint)(delegate* unmanaged[Cdecl]<nint, VkPhysicalDeviceSurfaceInfo2KHR*, VkSurfaceCapabilities2KHR*, int>)&HookGetPhysicalDeviceSurfaceCapabilities2KHR;
        }

        return realPtr;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int HookGetPhysicalDeviceSurfaceCapabilitiesKHR(
        nint physicalDevice,
        ulong surface,
        VkSurfaceCapabilitiesKHR* pSurfaceCapabilities)
    {
        var realPtr = Volatile.Read(ref s_realGetSurfaceCaps);
        if (realPtr == 0)
        {
            return -13; // VK_ERROR_UNKNOWN
        }

        var realFn = (delegate* unmanaged[Cdecl]<nint, ulong, VkSurfaceCapabilitiesKHR*, int>)realPtr;
        var result = realFn(physicalDevice, surface, pSurfaceCapabilities);
        if (result == 0 && pSurfaceCapabilities != null)
        {
            _ = AndroidVulkanSurfaceExtentPatcher.PatchSurfaceCapabilities(surface, ref *pSurfaceCapabilities);
        }

        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int HookGetPhysicalDeviceSurfaceCapabilities2KHR(
        nint physicalDevice,
        VkPhysicalDeviceSurfaceInfo2KHR* pSurfaceInfo,
        VkSurfaceCapabilities2KHR* pSurfaceCapabilities)
    {
        var realPtr = Volatile.Read(ref s_realGetSurfaceCaps2);
        if (realPtr == 0)
        {
            return -13; // VK_ERROR_UNKNOWN
        }

        var realFn = (delegate* unmanaged[Cdecl]<nint, VkPhysicalDeviceSurfaceInfo2KHR*, VkSurfaceCapabilities2KHR*, int>)realPtr;
        var result = realFn(physicalDevice, pSurfaceInfo, pSurfaceCapabilities);
        if (result == 0 && pSurfaceInfo != null && pSurfaceCapabilities != null)
        {
            _ = AndroidVulkanSurfaceExtentPatcher.PatchSurfaceCapabilities(pSurfaceInfo->Surface, ref pSurfaceCapabilities->SurfaceCapabilities);
        }

        return result;
    }

    public nint CreateAndroidVulkanSurface(nint vkInstance, nint nativeWindow)
    {
        if (!OperatingSystem.IsAndroid())
        {
            throw new PlatformNotSupportedException("vkCreateAndroidSurfaceKHR is only supported on Android.");
        }

        if (vkInstance == 0 || nativeWindow == 0)
        {
            throw new ArgumentException("Both VkInstance and ANativeWindow handles must be non-zero.");
        }

        var fnPtr = GetInstanceProcAddrByName(vkInstance, "vkCreateAndroidSurfaceKHR");
        if (fnPtr == 0)
        {
            throw new InvalidOperationException("vkCreateAndroidSurfaceKHR could not be resolved from libvulkan.so.");
        }

        // VkSurfaceKHR is ALWAYS a 64-bit Vulkan non-dispatchable handle (uint64_t), even on 32-bit android-arm.
        var createFn = (delegate* unmanaged[Cdecl]<nint, VkAndroidSurfaceCreateInfoKHR*, nint, ulong*, int>)fnPtr;
        var createInfo = UnixVulkanLoader.BuildAndroidCreateInfo(nativeWindow);
        ulong surface = 0;
        var vkResult = createFn(vkInstance, &createInfo, 0, &surface);
        if (vkResult != 0 || surface == 0)
        {
            throw new InvalidOperationException($"vkCreateAndroidSurfaceKHR failed with VkResult={vkResult}.");
        }

        if (nint.Size < sizeof(ulong) && surface > nuint.MaxValue)
        {
            DestroyVulkanSurfaceRaw(vkInstance, surface);
            throw new OverflowException(
                $"VkSurfaceKHR handle 0x{surface:X16} exceeds 32-bit nint width expected by Avalonia.NImpeller.");
        }

        var nwW = AndroidNativeInterop.ANativeWindowGetWidth(nativeWindow);
        var nwH = AndroidNativeInterop.ANativeWindowGetHeight(nativeWindow);
        AndroidVulkanSurfaceExtentPatcher.RegisterSurfaceExtent(surface, nwW, nwH);

        return unchecked((nint)surface);
    }

    public void DestroyVulkanSurface(nint vkInstance, nint vkSurface)
    {
        if (vkSurface == 0)
        {
            return;
        }

        DestroyVulkanSurfaceRaw(vkInstance, unchecked((ulong)(nuint)vkSurface));
    }

    private void DestroyVulkanSurfaceRaw(nint vkInstance, ulong vkSurface)
    {
        AndroidVulkanSurfaceExtentPatcher.UnregisterSurface(vkSurface);
        if (!OperatingSystem.IsAndroid() || vkInstance == 0 || vkSurface == 0)
        {
            return;
        }

        var fnPtr = GetInstanceProcAddrByName(vkInstance, "vkDestroySurfaceKHR");
        if (fnPtr == 0)
        {
            return;
        }

        var destroyFn = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)fnPtr;
        destroyFn(vkInstance, vkSurface, 0);
    }

    public bool InitializeEglContext(out nint display, out nint config, out nint context)
    {
        display = AndroidEglConstants.EglNoDisplay;
        config = 0;
        context = AndroidEglConstants.EglNoContext;
        if (!OperatingSystem.IsAndroid() || !IsOpenGlesAvailable || _eglGetDisplay == null)
        {
            return false;
        }

        display = _eglGetDisplay(AndroidEglConstants.EglDefaultDisplay);
        if (display == AndroidEglConstants.EglNoDisplay)
        {
            return false;
        }

        int major = 0, minor = 0;
        if (_eglInitialize(display, &major, &minor) == AndroidEglConstants.EglFalse)
        {
            display = AndroidEglConstants.EglNoDisplay;
            return false;
        }

        var configAttrs = AndroidEglConstants.DefaultConfigAttributes;
        nint chosenConfig = 0;
        int numConfigs = 0;
        fixed (int* pConfigAttrs = configAttrs)
        {
            if (_eglChooseConfig(display, pConfigAttrs, &chosenConfig, 1, &numConfigs) == AndroidEglConstants.EglFalse
                || numConfigs <= 0
                || chosenConfig == 0)
            {
                _ = _eglTerminate(display);
                display = AndroidEglConstants.EglNoDisplay;
                return false;
            }
        }

        var contextAttrs = AndroidEglConstants.OpenGles3ContextAttributes;
        fixed (int* pContextAttrs = contextAttrs)
        {
            context = _eglCreateContext(display, chosenConfig, AndroidEglConstants.EglNoContext, pContextAttrs);
        }

        if (context == AndroidEglConstants.EglNoContext)
        {
            _ = _eglTerminate(display);
            display = AndroidEglConstants.EglNoDisplay;
            return false;
        }

        config = chosenConfig;
        return true;
    }

    public nint CreateEglWindowSurface(nint display, nint config, nint nativeWindow)
    {
        if (!OperatingSystem.IsAndroid() || !IsOpenGlesAvailable || _eglCreateWindowSurface == null || display == 0 || config == 0 || nativeWindow == 0)
        {
            return AndroidEglConstants.EglNoSurface;
        }

        int terminator = AndroidEglConstants.EglNone;
        return _eglCreateWindowSurface(display, config, nativeWindow, &terminator);
    }

    public void DestroyEglWindowSurface(nint display, nint surface)
    {
        if (!OperatingSystem.IsAndroid() || !IsOpenGlesAvailable || display == 0 || surface == 0)
        {
            return;
        }

        if (_eglMakeCurrent != null)
        {
            _ = _eglMakeCurrent(display, AndroidEglConstants.EglNoSurface, AndroidEglConstants.EglNoSurface, AndroidEglConstants.EglNoContext);
        }
        if (_eglDestroySurface != null)
        {
            _ = _eglDestroySurface(display, surface);
        }
    }

    public void DestroyEglContext(nint display, nint context)
    {
        if (!OperatingSystem.IsAndroid() || !IsOpenGlesAvailable || display == 0)
        {
            return;
        }

        if (context != 0 && _eglDestroyContext != null)
        {
            _ = _eglDestroyContext(display, context);
        }

        if (_eglTerminate != null)
        {
            _ = _eglTerminate(display);
        }
    }

    public bool MakeEglCurrent(nint display, nint surface, nint context)
    {
        if (!OperatingSystem.IsAndroid() || !IsOpenGlesAvailable || _eglMakeCurrent == null || display == 0 || surface == 0 || context == 0)
        {
            return false;
        }

        return _eglMakeCurrent(display, surface, surface, context) != AndroidEglConstants.EglFalse;
    }

    public void ReleaseEglCurrent(nint display)
    {
        if (!OperatingSystem.IsAndroid() || !IsOpenGlesAvailable || _eglMakeCurrent == null || display == 0)
        {
            return;
        }

        _ = _eglMakeCurrent(
            display,
            AndroidEglConstants.EglNoSurface,
            AndroidEglConstants.EglNoSurface,
            AndroidEglConstants.EglNoContext);
    }

    public bool SwapEglBuffers(nint display, nint surface)
    {
        if (!OperatingSystem.IsAndroid() || !IsOpenGlesAvailable || _eglSwapBuffers == null || display == 0 || surface == 0)
        {
            return false;
        }

        return _eglSwapBuffers(display, surface) != AndroidEglConstants.EglFalse;
    }

    public nint GetEglProcAddress(string procName)
    {
        ArgumentNullException.ThrowIfNull(procName);
        if (!OperatingSystem.IsAndroid() || !IsOpenGlesAvailable || _eglGetProcAddress == null)
        {
            return 0;
        }

        var byteCount = Encoding.UTF8.GetByteCount(procName);
        Span<byte> buf = byteCount < 128 ? stackalloc byte[byteCount + 1] : new byte[byteCount + 1];
        Encoding.UTF8.GetBytes(procName, buf);
        buf[byteCount] = 0;
        fixed (byte* p = buf)
        {
            return _eglGetProcAddress(p);
        }
    }

    private nint GetInstanceProcAddrByName(nint vkInstance, string procName)
    {
        var bytes = Encoding.ASCII.GetBytes(procName + "\0");
        fixed (byte* p = bytes)
        {
            return GetVulkanInstanceProcAddr(vkInstance, (nint)p);
        }
    }

    private bool ProbeVulkan()
    {
        if (!OperatingSystem.IsAndroid())
        {
            return false;
        }

        if (!NativeLibrary.TryLoad("libvulkan.so", out var handle))
        {
            return false;
        }

        if (!NativeLibrary.TryGetExport(handle, "vkGetInstanceProcAddr", out var fn) || fn == 0)
        {
            NativeLibrary.Free(handle);
            return false;
        }

        _vkLibHandle = handle;
        _vkGetInstanceProcAddr = (delegate* unmanaged[Cdecl]<nint, nint, nint>)fn;
        return true;
    }

    private bool ProbeEgl()
    {
        if (!OperatingSystem.IsAndroid())
        {
            return false;
        }

        if (!NativeLibrary.TryLoad("libEGL.so", out var handle))
        {
            return false;
        }

        if (!NativeLibrary.TryGetExport(handle, "eglGetDisplay", out var getDisplay)
            || !NativeLibrary.TryGetExport(handle, "eglInitialize", out var initialize)
            || !NativeLibrary.TryGetExport(handle, "eglChooseConfig", out var chooseConfig)
            || !NativeLibrary.TryGetExport(handle, "eglCreateContext", out var createContext)
            || !NativeLibrary.TryGetExport(handle, "eglCreateWindowSurface", out var createWindowSurface)
            || !NativeLibrary.TryGetExport(handle, "eglMakeCurrent", out var makeCurrent)
            || !NativeLibrary.TryGetExport(handle, "eglSwapBuffers", out var swapBuffers)
            || !NativeLibrary.TryGetExport(handle, "eglDestroySurface", out var destroySurface)
            || !NativeLibrary.TryGetExport(handle, "eglDestroyContext", out var destroyContext)
            || !NativeLibrary.TryGetExport(handle, "eglTerminate", out var terminate)
            || !NativeLibrary.TryGetExport(handle, "eglGetProcAddress", out var getProcAddress))
        {
            NativeLibrary.Free(handle);
            return false;
        }

        _eglLibHandle = handle;
        _eglGetDisplay = (delegate* unmanaged[Cdecl]<nint, nint>)getDisplay;
        _eglInitialize = (delegate* unmanaged[Cdecl]<nint, int*, int*, int>)initialize;
        _eglChooseConfig = (delegate* unmanaged[Cdecl]<nint, int*, nint*, int, int*, int>)chooseConfig;
        _eglCreateContext = (delegate* unmanaged[Cdecl]<nint, nint, nint, int*, nint>)createContext;
        _eglCreateWindowSurface = (delegate* unmanaged[Cdecl]<nint, nint, nint, int*, nint>)createWindowSurface;
        _eglMakeCurrent = (delegate* unmanaged[Cdecl]<nint, nint, nint, nint, int>)makeCurrent;
        _eglSwapBuffers = (delegate* unmanaged[Cdecl]<nint, nint, int>)swapBuffers;
        _eglDestroySurface = (delegate* unmanaged[Cdecl]<nint, nint, int>)destroySurface;
        _eglDestroyContext = (delegate* unmanaged[Cdecl]<nint, nint, int>)destroyContext;
        _eglTerminate = (delegate* unmanaged[Cdecl]<nint, int>)terminate;
        _eglGetProcAddress = (delegate* unmanaged[Cdecl]<byte*, nint>)getProcAddress;
        return true;
    }
}

/// <summary>
/// Android Vulkan surface provider implementing <see cref="INativeVulkanSurfaceProvider"/> by binding an
/// <c>ANativeWindow</c> handle to <c>vkCreateAndroidSurfaceKHR</c> (<c>libvulkan.so</c>).
/// Ownership of the created <c>VkSurfaceKHR</c> transfers to the swapchain backend upon successful swapchain creation.
/// </summary>
public sealed class AndroidVulkanSurfaceProvider : INativeVulkanSurfaceProvider
{
    private readonly IAndroidNativeDriver _driver;
    private nint _nativeWindow;
    private bool _disposed;

    public AndroidVulkanSurfaceProvider(nint nativeWindow, IAndroidNativeDriver? driver = null)
    {
        if (nativeWindow == 0)
        {
            throw new ArgumentException("ANativeWindow handle must be non-zero.", nameof(nativeWindow));
        }

        _driver = driver ?? LiveAndroidNativeDriver.Shared;
        _nativeWindow = nativeWindow;
    }

    /// <summary>Human-readable backend surface label.</summary>
    public string PlatformLabel => "Android/ANativeWindow (Vulkan)";

    /// <summary>Bound <c>ANativeWindow</c> handle (0 after disposal).</summary>
    public nint NativeWindowHandle => _nativeWindow;

    /// <summary>
    /// Zero-allocation Vulkan proc address resolver passed to the native Vulkan context.
    /// Intentionally remains valid even after this surface provider is disposed on <c>OnSurfaceDestroyed</c>,
    /// because a live Vulkan context retains the delegate across swapchain reattachment and teardown.
    /// </summary>
    public nint GetInstanceProcAddr(nint instance, nint namePtr)
        => _driver.GetVulkanInstanceProcAddr(instance, namePtr);

    /// <summary>Creates an Android <c>VkSurfaceKHR</c> for the bound <c>ANativeWindow</c>.</summary>
    public nint CreateVulkanSurface(nint vkInstance)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _driver.CreateAndroidVulkanSurface(vkInstance, _nativeWindow);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _nativeWindow = 0;
    }
}

/// <summary>
/// Android OpenGL ES 3.0 surface provider implementing <see cref="INativeOpenGlesFramebufferProvider"/>,
/// managing an <c>EGLDisplay</c>/<c>EGLContext</c>/<c>EGLSurface</c> lifecycle and exposing default framebuffer FBO 0.
/// Supports detaching and recreating only the <c>EGLSurface</c> across Android background/foreground transitions
/// while keeping the <c>EGLContext</c> alive.
/// </summary>
public sealed class AndroidOpenGlesSurfaceProvider : INativeOpenGlesFramebufferProvider
{
    private readonly IAndroidNativeDriver _driver;
    private nint _display;
    private nint _config;
    private nint _context;
    private nint _surface;
    private bool _disposed;

    public AndroidOpenGlesSurfaceProvider(IAndroidNativeDriver? driver = null)
    {
        _driver = driver ?? LiveAndroidNativeDriver.Shared;
    }

    /// <summary>Default window-system framebuffer object handle (FBO 0).</summary>
    public ulong FramebufferHandle => 0UL;

    /// <summary>Pixel format of the wrapped OpenGL ES framebuffer.</summary>
    public NativeSurfacePixelFormat SurfacePixelFormat => NativeSurfacePixelFormat.Rgba8888;

    /// <summary>True once an <c>EGLContext</c> has been created and not yet torn down.</summary>
    public bool HasEglContext => _display != 0 && _context != 0;

    /// <summary>True when an <c>EGLSurface</c> is currently bound to an <c>ANativeWindow</c>.</summary>
    public bool HasWindowSurface => _surface != 0;

    /// <summary>Current <c>EGLSurface</c> handle (0 when detached).</summary>
    public nint EglSurfaceHandle => _surface;

    /// <summary>Initializes the <c>EGLDisplay</c>/<c>EGLContext</c> (if not already initialized) and creates an <c>EGLSurface</c>.</summary>
    public bool AttachWindowSurface(nint nativeWindow)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (nativeWindow == 0)
        {
            return false;
        }

        if (!HasEglContext)
        {
            if (!_driver.InitializeEglContext(out _display, out _config, out _context))
            {
                return false;
            }
        }

        DetachWindowSurfaceKeepContext();
        _surface = _driver.CreateEglWindowSurface(_display, _config, nativeWindow);
        if (_surface == AndroidEglConstants.EglNoSurface)
        {
            return false;
        }

        // Validate that the EGLSurface binds cleanly with the EGLContext, then immediately release it
        // from the calling (UI) thread so ImpellerRenderBackend's Raster thread can call MakeCurrent()
        // without hitting EGL_BAD_ACCESS in DualThreadPipelined mode.
        if (!MakeCurrent())
        {
            DetachWindowSurfaceKeepContext();
            return false;
        }

        ReleaseCurrent();
        return true;
    }

    /// <summary>Destroys only the <c>EGLSurface</c> while preserving the <c>EGLContext</c> across background transitions.</summary>
    public void DetachWindowSurfaceKeepContext()
    {
        if (_display != 0 && _surface != 0)
        {
            _driver.DestroyEglWindowSurface(_display, _surface);
            _surface = AndroidEglConstants.EglNoSurface;
        }
    }

    public nint GetProcAddress(string procName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _driver.GetEglProcAddress(procName);
    }

    public bool MakeCurrent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return HasEglContext && HasWindowSurface && _driver.MakeEglCurrent(_display, _surface, _context);
    }

    /// <summary>
    /// Releases the EGL context from the calling thread (<c>eglMakeCurrent(..., EGL_NO_SURFACE, EGL_NO_CONTEXT)</c>)
    /// so the active <see cref="IRenderBackend"/> can safely migrate rendering between UI and Raster threads.
    /// </summary>
    public void ReleaseCurrent()
    {
        if (!_disposed && _display != 0)
        {
            _driver.ReleaseEglCurrent(_display);
        }
    }

    public void SwapBuffers()
    {
        if (!_disposed && HasEglContext && HasWindowSurface)
        {
            _ = _driver.SwapEglBuffers(_display, _surface);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachWindowSurfaceKeepContext();
        if (_display != 0)
        {
            _driver.DestroyEglContext(_display, _context);
            _display = AndroidEglConstants.EglNoDisplay;
            _config = 0;
            _context = AndroidEglConstants.EglNoContext;
        }
    }
}
