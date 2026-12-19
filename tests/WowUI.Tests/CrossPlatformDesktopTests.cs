using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.NImpeller;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using Xunit;

namespace WowUI.Tests;

public sealed class CrossPlatformDesktopTests
{
    private sealed class FakeVulkanSurfaceProvider : IVulkanSurfaceProvider
    {
        private long _nextSurfaceHandle = 0x1000;

        public FakeVulkanSurfaceProvider(string platformLabel = "Linux-Wayland")
        {
            PlatformLabel = platformLabel;
        }

        public string PlatformLabel { get; }
        public int CreateSurfaceCalls { get; private set; }
        public int ProcLookupCalls { get; private set; }
        public nint LastVkInstance { get; private set; }
        public bool ReturnZeroSurface { get; set; }
        public bool IsDisposed { get; private set; }

        public nint GetInstanceProcAddr(nint instance, nint namePtr)
        {
            ProcLookupCalls++;
            return 0x7000;
        }

        public nint CreateVulkanSurface(nint vkInstance)
        {
            CreateSurfaceCalls++;
            LastVkInstance = vkInstance;
            if (ReturnZeroSurface) return 0;
            return unchecked((nint)Interlocked.Increment(ref _nextSurfaceHandle));
        }

        public void Dispose() => IsDisposed = true;
    }

    private sealed class FakeOpenGlesFramebufferProvider : IOpenGlesFramebufferProvider
    {
        private int _boundThreadId;

        public ulong FramebufferHandle { get; set; } = 42UL;
        public ImpellerPixelFormat PixelFormat { get; set; } = ImpellerPixelFormat.kImpellerPixelFormatRGBA8888;
        public bool MakeCurrentSucceeds { get; set; } = true;
        public bool EnforceSingleThreadAffinity { get; set; }
        public int MakeCurrentCalls { get; private set; }
        public int ReleaseCurrentCalls { get; private set; }
        public int SwapBuffersCalls { get; private set; }
        public int ProcLookupCalls { get; private set; }
        public int BadAccessFailures { get; private set; }
        public int BoundThreadId => Volatile.Read(ref _boundThreadId);
        public bool IsDisposed { get; private set; }

        public nint GetProcAddress(string procName)
        {
            ProcLookupCalls++;
            return string.IsNullOrEmpty(procName) ? 0 : 0x5000;
        }

        public bool MakeCurrent()
        {
            MakeCurrentCalls++;
            if (!MakeCurrentSucceeds) return false;

            var tid = Environment.CurrentManagedThreadId;
            if (EnforceSingleThreadAffinity)
            {
                var current = Volatile.Read(ref _boundThreadId);
                if (current != 0 && current != tid)
                {
                    // Simulates EGL_BAD_ACCESS when context is still current on another thread.
                    BadAccessFailures++;
                    return false;
                }
            }

            Volatile.Write(ref _boundThreadId, tid);
            return true;
        }

        public void ReleaseCurrent()
        {
            ReleaseCurrentCalls++;
            var tid = Environment.CurrentManagedThreadId;
            if (!EnforceSingleThreadAffinity || Volatile.Read(ref _boundThreadId) == tid)
            {
                Volatile.Write(ref _boundThreadId, 0);
            }
        }

        public void SwapBuffers() => SwapBuffersCalls++;

        public void Dispose() => IsDisposed = true;
    }

    private sealed class FakeSurfaceTestRuntime : IImpellerSurfaceTestRuntime
    {
        private long _nextContextId = 0x100;
        private long _nextSwapchainId = 0x2000;

        public int VulkanContextCreateCount { get; private set; }
        public int MetalContextCreateCount { get; private set; }
        public int GlesContextCreateCount { get; private set; }
        public int ContextDisposeCount { get; private set; }
        public int SwapchainCreateCount { get; private set; }
        public int SwapchainDisposeCount { get; private set; }
        public int DestroySurfaceOnFailureCount { get; private set; }
        public int VulkanPresentCount { get; private set; }
        public int MetalPresentCount { get; private set; }
        public int GlesPresentCount { get; private set; }

        public nint LastContextHandle { get; private set; }
        public nint LastMetalDrawable { get; private set; }
        public ulong LastGlesFbo { get; private set; }
        public ImpellerPixelFormat LastGlesFormat { get; private set; }
        public int LastPhysWidth { get; private set; }
        public int LastPhysHeight { get; private set; }

        public bool FailNextSwapchainCreate { get; set; }
        public bool ThrowOnNextSwapchainCreate { get; set; }
        public bool FailNextVulkanPresent { get; set; }
        public bool FailNextMetalContext { get; set; }

        public bool TryCreateVulkanContext(Func<nint, nint, nint> procResolver, bool enableValidation, out nint contextHandle, out nint vkInstance)
        {
            _ = procResolver(0, 0);
            VulkanContextCreateCount++;
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContextId));
            vkInstance = 0x9000 + VulkanContextCreateCount;
            LastContextHandle = contextHandle;
            return true;
        }

        public bool TryCreateVulkanSwapchain(nint contextHandle, nint vkSurfaceKhr, out nint swapchainHandle)
        {
            if (ThrowOnNextSwapchainCreate)
            {
                ThrowOnNextSwapchainCreate = false;
                throw new InvalidOperationException("Simulated native exception inside VulkanSwapchainCreateNew.");
            }

            if (FailNextSwapchainCreate)
            {
                FailNextSwapchainCreate = false;
                swapchainHandle = 0;
                return false;
            }

            SwapchainCreateCount++;
            swapchainHandle = unchecked((nint)Interlocked.Increment(ref _nextSwapchainId));
            return true;
        }

        public void DisposeVulkanSwapchain(nint swapchainHandle)
        {
            if (swapchainHandle != 0)
            {
                SwapchainDisposeCount++;
            }
        }

        public bool TryDrawAndPresentVulkanSwapchain(nint swapchainHandle, int commandCount, int physicalWidth, int physicalHeight)
        {
            LastPhysWidth = physicalWidth;
            LastPhysHeight = physicalHeight;
            if (FailNextVulkanPresent)
            {
                FailNextVulkanPresent = false;
                return false;
            }

            VulkanPresentCount++;
            return swapchainHandle != 0;
        }

        public void DestroyVulkanSurfaceOnFailure(IVulkanSurfaceProvider provider, nint vkInstance, nint vkSurfaceKhr)
        {
            DestroySurfaceOnFailureCount++;
        }

        public bool TryCreateMetalContext(out nint contextHandle)
        {
            if (FailNextMetalContext)
            {
                FailNextMetalContext = false;
                contextHandle = 0;
                return false;
            }

            MetalContextCreateCount++;
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContextId));
            LastContextHandle = contextHandle;
            return true;
        }

        public bool TryWrapDrawAndPresentMetalDrawable(nint contextHandle, nint metalDrawable, int commandCount, int physicalWidth, int physicalHeight)
        {
            LastMetalDrawable = metalDrawable;
            LastPhysWidth = physicalWidth;
            LastPhysHeight = physicalHeight;
            MetalPresentCount++;
            return contextHandle != 0 && metalDrawable != 0;
        }

        public bool TryCreateOpenGlesContext(Func<string, nint> glProcResolver, out nint contextHandle)
        {
            _ = glProcResolver("glGetString");
            GlesContextCreateCount++;
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContextId));
            LastContextHandle = contextHandle;
            return true;
        }

        public bool TryWrapDrawAndPresentOpenGlesFbo(
            nint contextHandle,
            ulong fboHandle,
            ImpellerPixelFormat pixelFormat,
            int physicalWidth,
            int physicalHeight,
            int commandCount)
        {
            LastGlesFbo = fboHandle;
            LastGlesFormat = pixelFormat;
            LastPhysWidth = physicalWidth;
            LastPhysHeight = physicalHeight;
            GlesPresentCount++;
            return contextHandle != 0;
        }

        public void DisposeContext(nint contextHandle)
        {
            if (contextHandle != 0)
            {
                ContextDisposeCount++;
            }
        }
    }

    private sealed class FakeDesktopWindow : INativeDesktopWindow
    {
        public TargetPlatformKind Platform { get; init; } = TargetPlatformKind.Linux;
        public WindowChromeMode ChromeMode { get; init; } = WindowChromeMode.System;
        public WindowVisualState WindowState { get; private set; } = WindowVisualState.Normal;
        public bool UsesNativeTrafficLights { get; init; }
        public float NativeTitleBarHeight { get; init; }
        public nint NativeWindowHandle => 0x1234;
        public int UiThreadId => Environment.CurrentManagedThreadId;
        public int PhysicalWidth { get; private set; } = 960;
        public int PhysicalHeight { get; private set; } = 640;
        public float ScaleFactor { get; private set; } = 1f;
        public float LogicalWidth => PhysicalWidth / MathF.Max(0.5f, ScaleFactor);
        public float LogicalHeight => PhysicalHeight / MathF.Max(0.5f, ScaleFactor);
        public bool IsMinimized { get; private set; }
        public bool IsClosing { get; private set; }
        public CursorKind Cursor { get; set; }
        public Func<CursorKind>? CursorResolver { get; set; }
        public bool IsDisposed { get; private set; }

        public event Action? Destroying;
        public event Action<WindowVisualState>? WindowStateChanged;
        public Func<LayoutRect?>? MaximizeButtonRectProvider { get; set; }
        public event Action<bool>? MaximizeButtonNcHoverChanged;
        public event Action<int, int, float>? Resized;
        public event Action<bool>? MinimizedStateChanged;
        public event Action<float>? DpiChanged;
        public event Action<float, float>? PointerMoved;
        public event Action<float, float>? PointerDown;
        public event Action<float, float>? PointerUp;
        public event Action<float, float>? PointerDoubleClick;
        public event Action? PointerCaptureLost;
        public event Action<MouseWheelEvent>? MouseWheel;
        public event Action<DesktopKey>? KeyDown;
        public event Action<VirtualKey, KeyModifiers>? VirtualKeyDown;
        public event Action<string>? TextInput;
        public event Action? ImeCompositionStarted;
        public event Action<ImeCompositionUpdate>? ImeCompositionUpdated;
        public event Action<string>? ImeCompositionCommitted;
        public event Action? ImeCompositionCanceled;
        public event Action? ImeCompositionEnded;
        public event Action<ExternalDragEventArgs>? ExternalDragDrop { add { } remove { } }
        public event Action? PaintRequested;

        public void TriggerResize(int physW, int physH, float scale)
        {
            PhysicalWidth = physW;
            PhysicalHeight = physH;
            ScaleFactor = scale;
            Resized?.Invoke(physW, physH, scale);
        }

        public void SetTitle(string title) { }
        public void SetCursor(CursorKind cursor) => Cursor = cursor;
        public void CapturePointer() { }
        public void ReleasePointer() => PointerCaptureLost?.Invoke();
        public bool UpdateImeWindowPosition(LayoutRect logicalCaretRect) => true;
        public bool CancelImeComposition() { ImeCompositionCanceled?.Invoke(); ImeCompositionEnded?.Invoke(); return true; }
        public bool PollEvents() => !IsClosing;
        public bool WaitForEvents(int timeoutMs = Timeout.Infinite) => true;
        public void PostWakeUp() { }
        public void RequestClose() => IsClosing = true;
        public bool SetClientSize(int logicalWidth, int logicalHeight) { TriggerResize(logicalWidth, logicalHeight, ScaleFactor); return true; }
        public void Minimize() { IsMinimized = true; WindowState = WindowVisualState.Minimized; WindowStateChanged?.Invoke(WindowState); MinimizedStateChanged?.Invoke(true); }
        public void Maximize() { IsMinimized = false; WindowState = WindowVisualState.Maximized; WindowStateChanged?.Invoke(WindowState); }
        public void Restore() { IsMinimized = false; WindowState = WindowVisualState.Normal; WindowStateChanged?.Invoke(WindowState); MinimizedStateChanged?.Invoke(false); }
        public void BeginMoveDrag() { }
        public void BeginResizeDrag(WindowResizeEdge edge) { _ = edge; }

        public void SuppressUnusedEventWarnings()
        {
            WindowStateChanged?.Invoke(WindowState);
            MaximizeButtonNcHoverChanged?.Invoke(false);
            DpiChanged?.Invoke(ScaleFactor);
            PointerMoved?.Invoke(0f, 0f);
            PointerDown?.Invoke(0f, 0f);
            PointerUp?.Invoke(0f, 0f);
            PointerDoubleClick?.Invoke(0f, 0f);
            MouseWheel?.Invoke(default);
            KeyDown?.Invoke(DesktopKey.Unknown);
            VirtualKeyDown?.Invoke(VirtualKey.None, KeyModifiers.None);
            TextInput?.Invoke(string.Empty);
            ImeCompositionStarted?.Invoke();
            ImeCompositionUpdated?.Invoke(new ImeCompositionUpdate(string.Empty, 0));
            ImeCompositionCommitted?.Invoke(string.Empty);
            PaintRequested?.Invoke();
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            Destroying?.Invoke();
        }
    }

    private static DisplayList CreateSampleDisplayList()
    {
        var dl = new DisplayList();
        dl.DrawRect(new LayoutRect(0, 0, 120, 48), 0xFF1677FFu);
        return dl;
    }

    private static void AssertImplementsDesktopWindow<T>() where T : INativeDesktopWindow { }

    // -------------------------------------------------------------------------
    // 1. Native ABI Struct Size & Offset Verification (AOT-Safe)
    // -------------------------------------------------------------------------

    [Fact]
    public void NativeStructLayouts_MatchVulkanAndCoreGraphicsAbiSpecs()
    {
        var ptrSize = IntPtr.Size;

        // VkWaylandSurfaceCreateInfoKHR
        VkWaylandSurfaceCreateInfoKHR wl = default;
        Assert.Equal(ptrSize == 8 ? 40 : 20, Unsafe.SizeOf<VkWaylandSurfaceCreateInfoKHR>());
        Assert.Equal(0, (int)Unsafe.ByteOffset(ref Unsafe.As<VkWaylandSurfaceCreateInfoKHR, byte>(ref wl), ref Unsafe.As<uint, byte>(ref wl.sType)));
        Assert.Equal(ptrSize, (int)Unsafe.ByteOffset(ref Unsafe.As<VkWaylandSurfaceCreateInfoKHR, byte>(ref wl), ref Unsafe.As<nint, byte>(ref wl.pNext)));
        Assert.Equal(ptrSize * 2, (int)Unsafe.ByteOffset(ref Unsafe.As<VkWaylandSurfaceCreateInfoKHR, byte>(ref wl), ref Unsafe.As<uint, byte>(ref wl.flags)));
        Assert.Equal(ptrSize * 3, (int)Unsafe.ByteOffset(ref Unsafe.As<VkWaylandSurfaceCreateInfoKHR, byte>(ref wl), ref Unsafe.As<nint, byte>(ref wl.display)));
        Assert.Equal(ptrSize * 4, (int)Unsafe.ByteOffset(ref Unsafe.As<VkWaylandSurfaceCreateInfoKHR, byte>(ref wl), ref Unsafe.As<nint, byte>(ref wl.surface)));
        Assert.Equal(1000006000u, VkWaylandSurfaceCreateInfoKHR.StructureType);

        // VkXlibSurfaceCreateInfoKHR
        VkXlibSurfaceCreateInfoKHR xlib = default;
        Assert.Equal(ptrSize == 8 ? 40 : 20, Unsafe.SizeOf<VkXlibSurfaceCreateInfoKHR>());
        Assert.Equal(0, (int)Unsafe.ByteOffset(ref Unsafe.As<VkXlibSurfaceCreateInfoKHR, byte>(ref xlib), ref Unsafe.As<uint, byte>(ref xlib.sType)));
        Assert.Equal(ptrSize, (int)Unsafe.ByteOffset(ref Unsafe.As<VkXlibSurfaceCreateInfoKHR, byte>(ref xlib), ref Unsafe.As<nint, byte>(ref xlib.pNext)));
        Assert.Equal(ptrSize * 2, (int)Unsafe.ByteOffset(ref Unsafe.As<VkXlibSurfaceCreateInfoKHR, byte>(ref xlib), ref Unsafe.As<uint, byte>(ref xlib.flags)));
        Assert.Equal(ptrSize * 3, (int)Unsafe.ByteOffset(ref Unsafe.As<VkXlibSurfaceCreateInfoKHR, byte>(ref xlib), ref Unsafe.As<nint, byte>(ref xlib.dpy)));
        Assert.Equal(ptrSize * 4, (int)Unsafe.ByteOffset(ref Unsafe.As<VkXlibSurfaceCreateInfoKHR, byte>(ref xlib), ref Unsafe.As<nuint, byte>(ref xlib.window)));
        Assert.Equal(1000004000u, VkXlibSurfaceCreateInfoKHR.StructureType);

        // VkAndroidSurfaceCreateInfoKHR
        VkAndroidSurfaceCreateInfoKHR android = default;
        Assert.Equal(ptrSize == 8 ? 32 : 16, Unsafe.SizeOf<VkAndroidSurfaceCreateInfoKHR>());
        Assert.Equal(0, (int)Unsafe.ByteOffset(ref Unsafe.As<VkAndroidSurfaceCreateInfoKHR, byte>(ref android), ref Unsafe.As<uint, byte>(ref android.sType)));
        Assert.Equal(ptrSize, (int)Unsafe.ByteOffset(ref Unsafe.As<VkAndroidSurfaceCreateInfoKHR, byte>(ref android), ref Unsafe.As<nint, byte>(ref android.pNext)));
        Assert.Equal(ptrSize * 2, (int)Unsafe.ByteOffset(ref Unsafe.As<VkAndroidSurfaceCreateInfoKHR, byte>(ref android), ref Unsafe.As<uint, byte>(ref android.flags)));
        Assert.Equal(ptrSize * 3, (int)Unsafe.ByteOffset(ref Unsafe.As<VkAndroidSurfaceCreateInfoKHR, byte>(ref android), ref Unsafe.As<nint, byte>(ref android.window)));
        Assert.Equal(1000008000u, VkAndroidSurfaceCreateInfoKHR.StructureType);

        // CoreGraphics structs & Wayland union wl_argument
        CGPoint pt = default;
        CGSize sz = default;
        CGRect rect = default;
        NSRange range = default;
        Assert.Equal(16, Unsafe.SizeOf<CGPoint>());
        Assert.Equal(8, (int)Unsafe.ByteOffset(ref Unsafe.As<CGPoint, byte>(ref pt), ref Unsafe.As<double, byte>(ref pt.Y)));
        Assert.Equal(16, Unsafe.SizeOf<CGSize>());
        Assert.Equal(8, (int)Unsafe.ByteOffset(ref Unsafe.As<CGSize, byte>(ref sz), ref Unsafe.As<double, byte>(ref sz.Height)));
        Assert.Equal(32, Unsafe.SizeOf<CGRect>());
        Assert.Equal(0, (int)Unsafe.ByteOffset(ref Unsafe.As<CGRect, byte>(ref rect), ref Unsafe.As<CGPoint, byte>(ref rect.Origin)));
        Assert.Equal(16, (int)Unsafe.ByteOffset(ref Unsafe.As<CGRect, byte>(ref rect), ref Unsafe.As<CGSize, byte>(ref rect.Size)));
        Assert.Equal(ptrSize * 2, Unsafe.SizeOf<NSRange>());
        Assert.Equal(ptrSize, (int)Unsafe.ByteOffset(ref Unsafe.As<NSRange, byte>(ref range), ref Unsafe.As<nuint, byte>(ref range.Length)));
        Assert.Equal(8, Unsafe.SizeOf<WlArgument>());

        // Objective-C x64 vs ARM64 stret ABI dispatch rule
        Assert.True(ObjCRuntime.UsesStructReturnTrampoline(Architecture.X64, Unsafe.SizeOf<CGRect>()));
        Assert.False(ObjCRuntime.UsesStructReturnTrampoline(Architecture.X64, Unsafe.SizeOf<CGSize>()));
        Assert.False(ObjCRuntime.UsesStructReturnTrampoline(Architecture.Arm64, Unsafe.SizeOf<CGRect>()));
    }

    // -------------------------------------------------------------------------
    // 2. Vulkan Attach / Detach-Keep-Context / Reattach Lifecycle
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(RenderExecutionMode.SingleThreaded)]
    [InlineData(RenderExecutionMode.DualThreadPipelined)]
    public void VulkanSurface_Attach_DetachKeepContext_Reattach_PreservesContextAndCaches(RenderExecutionMode mode)
    {
        var runtime = new FakeSurfaceTestRuntime();
        using var backend = new ImpellerRenderBackend(runtime, ImpellerGraphicsApi.Vulkan, mode);
        using var provider1 = new FakeVulkanSurfaceProvider("Android");
        using var provider2 = new FakeVulkanSurfaceProvider("Android");

        // Attach initial surface
        backend.AttachVulkanSurface(provider1, 1080, 1920, 3f);
        Assert.True(backend.IsContextAlive);
        Assert.True(backend.HasAttachedSurface);
        Assert.True(backend.IsNativeGpuActive);
        Assert.Equal(ImpellerGraphicsApi.Vulkan, backend.ActiveGraphicsApi);
        Assert.Equal(ImpellerSurfaceKind.Vulkan, backend.ActiveSurfaceKind);
        Assert.Equal("Android", backend.ActivePlatformLabel);
        Assert.Equal(1, runtime.VulkanContextCreateCount);
        Assert.Equal(1, runtime.SwapchainCreateCount);
        Assert.Equal(0, runtime.DestroySurfaceOnFailureCount);

        // Submit frame with a cached texture so we can prove GPU cache survives detach/reattach
        var dl = CreateSampleDisplayList();
        var img = new DecodedImage(4, 4, new byte[4 * 4 * 4]);
        dl.DrawImage(new LayoutRect(10, 10, 32, 32), new ImageKey(77), img, imageVersion: 1);

        backend.SubmitFrame(dl, 360f, 640f, 3f);
        backend.Flush();
        Assert.Equal(1, backend.GpuPresentedFrames);
        Assert.Equal(1, backend.GetCacheStats().CachedTextures);
        Assert.Equal(1, backend.GetCacheStats().TextureCacheMisses);

        // Detach surface (e.g. Android SurfaceDestroyed on lock screen): swapchain disposed, context & cache KEPT!
        backend.DetachSurfaceKeepContext();
        Assert.True(backend.IsContextAlive);
        Assert.False(backend.HasAttachedSurface);
        Assert.False(backend.IsNativeGpuActive);
        Assert.Equal(1, backend.SurfaceDetachCount);
        Assert.Equal(0, runtime.ContextDisposeCount);
        Assert.Equal(1, runtime.SwapchainDisposeCount);
        Assert.Equal(1, backend.GetCacheStats().CachedTextures);

        // Submitting frames while detached safely skips without presenting or throwing
        backend.SubmitFrame(dl, 360f, 640f, 3f);
        backend.Flush();
        Assert.Equal(1, backend.GpuPresentedFrames);

        // Reattach new ANativeWindow surface (SurfaceRecreated): reuses SAME context & textures!
        backend.ReattachVulkanSurface(provider2, 1920, 1080, 3f);
        Assert.True(backend.IsContextAlive);
        Assert.True(backend.HasAttachedSurface);
        Assert.True(backend.IsNativeGpuActive);
        Assert.Equal(1, backend.SurfaceReattachCount);
        Assert.Equal(1, runtime.VulkanContextCreateCount); // Still 1: context was never recreated!
        Assert.Equal(2, runtime.SwapchainCreateCount);
        Assert.Equal(0, runtime.ContextDisposeCount);

        // Present again and verify texture cache HIT (not evicted during detach)
        backend.SubmitFrame(dl, 640f, 360f, 3f);
        backend.Flush();
        Assert.Equal(2, backend.GpuPresentedFrames);
        Assert.Equal(1920, runtime.LastPhysWidth);
        Assert.Equal(1080, runtime.LastPhysHeight);
        Assert.Equal(1, backend.GetCacheStats().TextureCacheHits);

        // Transient out-of-date present triggers 1-shot swapchain recreate & recovery
        runtime.FailNextVulkanPresent = true;
        backend.SubmitFrame(dl, 640f, 360f, 3f);
        backend.Flush();
        Assert.Equal(1, backend.SwapchainRecoveryRetries);
        Assert.Equal(1, backend.SwapchainRecreateCount);
        Assert.Equal(3, backend.GpuPresentedFrames);
    }

    [Fact]
    public void VulkanSurface_SwapchainFailure_DestroysRawSurface_AndReattachWithoutContextThrows()
    {
        var runtime = new FakeSurfaceTestRuntime { FailNextSwapchainCreate = true };
        using var backend = new ImpellerRenderBackend(runtime, ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        using var provider = new FakeVulkanSurfaceProvider("Linux-X11");

        Assert.Throws<InvalidOperationException>(() => backend.AttachVulkanSurface(provider, 800, 600, 1f));
        Assert.Equal(1, runtime.DestroySurfaceOnFailureCount);
        Assert.False(backend.IsContextAlive);
        Assert.Equal(1, runtime.ContextDisposeCount);

        // Reattach without an active context must throw clearly
        Assert.Throws<InvalidOperationException>(() => backend.ReattachVulkanSurface(provider, 800, 600, 1f));
    }

    [Fact]
    public void UnixVulkanLoader_AndLinuxVulkanSurfaceProvider_BuildVerifiedPayloads()
    {
        Assert.Equal(["libvulkan.so.1", "libvulkan.so"], UnixVulkanLoader.DefaultLibraryNames);

        using var customLoader = UnixVulkanLoader.FromProcResolver((_, _) => 0, "test-icd");
        Assert.Equal("test-icd", customLoader.LoadedLibraryName);

        using var wlProvider = LinuxVulkanSurfaceProvider.CreateForWayland(0x1111, 0x2222, customLoader);
        Assert.Equal(LinuxDisplayServer.Wayland, wlProvider.DisplayServer);
        Assert.Equal("Linux-Wayland", wlProvider.PlatformLabel);
        var wlInfo = wlProvider.BuildWaylandCreateInfo();
        Assert.Equal(VkWaylandSurfaceCreateInfoKHR.StructureType, wlInfo.sType);
        Assert.Equal((nint)0x1111, wlInfo.display);
        Assert.Equal((nint)0x2222, wlInfo.surface);
        Assert.Throws<InvalidOperationException>(() => wlProvider.CreateVulkanSurface(0x9999));

        using var x11Provider = LinuxVulkanSurfaceProvider.CreateForX11(0x3333, 0x4444u, customLoader);
        Assert.Equal(LinuxDisplayServer.X11, x11Provider.DisplayServer);
        Assert.Equal("Linux-X11", x11Provider.PlatformLabel);
        var x11Info = x11Provider.BuildXlibCreateInfo();
        Assert.Equal(VkXlibSurfaceCreateInfoKHR.StructureType, x11Info.sType);
        Assert.Equal((nint)0x3333, x11Info.dpy);
        Assert.Equal((nuint)0x4444u, x11Info.window);
        Assert.Throws<InvalidOperationException>(() => x11Provider.CreateVulkanSurface(0x9999));

        var androidInfo = UnixVulkanLoader.BuildAndroidCreateInfo(0x5555);
        Assert.Equal(VkAndroidSurfaceCreateInfoKHR.StructureType, androidInfo.sType);
        Assert.Equal((nint)0x5555, androidInfo.window);
    }

    // -------------------------------------------------------------------------
    // 3. Metal Drawable Acquire / Retina Resize / Null-Drawable Recovery
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(RenderExecutionMode.SingleThreaded)]
    [InlineData(RenderExecutionMode.DualThreadPipelined)]
    public void MetalDrawableSource_AcquireResizeRetinaAndNullRecovery_LifecycleIsBalanced(RenderExecutionMode mode)
    {
        var runtime = new FakeSurfaceTestRuntime();
        using var backend = new ImpellerRenderBackend(runtime, ImpellerGraphicsApi.Metal, mode);

        var drawableQueue = new Queue<nint>([0xA001, 0, 0xA002, 0xA003]);
        var released = new List<nint>();
        var resizes = new List<(int W, int H, float Scale)>();

        using var metalSource = new MacOsMetalDrawableSource(
            acquireDrawable: () => drawableQueue.Count > 0 ? drawableQueue.Dequeue() : 0,
            releaseDrawable: handle => released.Add(handle),
            onResize: (w, h, scale) => resizes.Add((w, h, scale)),
            initialPhysicalWidth: 1920,
            initialPhysicalHeight: 1280,
            initialScaleFactor: 2f);

        backend.AttachMetalDrawableSource(metalSource, 1920, 1280, 2f);
        Assert.True(backend.IsNativeGpuActive);
        Assert.Equal(ImpellerGraphicsApi.Metal, backend.ActiveGraphicsApi);
        Assert.Equal(ImpellerSurfaceKind.Metal, backend.ActiveSurfaceKind);
        Assert.Equal("Metal", backend.ActivePlatformLabel);
        Assert.Single(resizes);
        Assert.Equal((1920, 1280, 2f), resizes[0]);

        var dl = CreateSampleDisplayList();

        // Frame 1: valid drawable 0xA001 acquired, presented, and released
        backend.SubmitFrame(dl, 960f, 640f, 2f);
        backend.Flush();
        Assert.Equal(1, backend.GpuPresentedFrames);
        Assert.Equal(0, backend.DrawableAcquireFailureCount);
        Assert.Equal((nint)0xA001, runtime.LastMetalDrawable);
        Assert.Equal([(nint)0xA001], released);

        // Frame 2: transient null drawable (0) -> safely skipped, no ReleaseDrawable(0), no crash
        backend.SubmitFrame(dl, 960f, 640f, 2f);
        backend.Flush();
        Assert.Equal(1, backend.GpuPresentedFrames);
        Assert.Equal(1, backend.DrawableAcquireFailureCount);
        Assert.Equal(1, metalSource.NullDrawableCount);
        Assert.Single(released);

        // Retina 3x resize updates CAMetalLayer drawableSize & contentsScale
        backend.OnSurfaceChanged(2880, 1920, 3f);
        Assert.Equal(2, resizes.Count);
        Assert.Equal((2880, 1920, 3f), resizes[1]);
        Assert.Equal(2880, metalSource.PhysicalWidth);
        Assert.Equal(1920, metalSource.PhysicalHeight);
        Assert.Equal(3f, metalSource.ScaleFactor);

        // Frame 3: recovers cleanly on next drawable at 3x Retina dimensions
        backend.SubmitFrame(dl, 960f, 640f, 3f);
        backend.Flush();
        Assert.Equal(2, backend.GpuPresentedFrames);
        Assert.Equal(2880, runtime.LastPhysWidth);
        Assert.Equal(1920, runtime.LastPhysHeight);
        Assert.Equal([(nint)0xA001, (nint)0xA002], released);

        // Detach -> Reattach keeps Metal context alive
        backend.DetachSurfaceKeepContext();
        Assert.True(backend.IsContextAlive);
        Assert.False(backend.HasAttachedSurface);
        backend.ReattachMetalDrawableSource(metalSource, 1440, 900, 2f);
        Assert.Equal(1, runtime.MetalContextCreateCount);
        Assert.Equal(1, backend.SurfaceReattachCount);

        backend.SubmitFrame(dl, 720f, 450f, 2f);
        backend.Flush();
        Assert.Equal(3, backend.GpuPresentedFrames);
        Assert.Equal(metalSource.AcquiredDrawableCount, metalSource.ReleasedDrawableCount);
    }

    // -------------------------------------------------------------------------
    // 4. OpenGL ES Framebuffer Attach & Recovery Lifecycle
    // -------------------------------------------------------------------------

    [Fact]
    public void OpenGlesFramebuffer_Attach_Present_MakeCurrentRecovery_AndReattach()
    {
        Assert.Equal(["libEGL.so.1", "libEGL.so"], OpenGlesProcLoader.DefaultEglLibraryNames);
        using var procLoader = OpenGlesProcLoader.FromProcResolver(name => name == "glClear" ? 0x8001 : 0, "test-egl");
        Assert.Equal((nint)0x8001, procLoader.GetProcAddress("glClear"));

        var runtime = new FakeSurfaceTestRuntime();
        using var backend = new ImpellerRenderBackend(runtime, ImpellerGraphicsApi.OpenGLES, RenderExecutionMode.SingleThreaded);
        using var glesProvider = new FakeOpenGlesFramebufferProvider { FramebufferHandle = 7UL };

        // MakeCurrent failure during initial attach throws cleanly and cleans up
        glesProvider.MakeCurrentSucceeds = false;
        Assert.Throws<InvalidOperationException>(() => backend.AttachOpenGlesFramebuffer(glesProvider, 1080, 1920, 2f));
        Assert.False(backend.IsContextAlive);

        // Normal attach
        glesProvider.MakeCurrentSucceeds = true;
        backend.AttachOpenGlesFramebuffer(glesProvider, 1080, 1920, 2f);
        Assert.True(backend.IsNativeGpuActive);
        Assert.Equal(ImpellerGraphicsApi.OpenGLES, backend.ActiveGraphicsApi);
        Assert.Equal(ImpellerSurfaceKind.OpenGLES, backend.ActiveSurfaceKind);
        Assert.Equal("OpenGLES", backend.ActivePlatformLabel);
        Assert.Equal(1, runtime.GlesContextCreateCount);

        var dl = CreateSampleDisplayList();
        backend.SubmitFrame(dl, 540f, 960f, 2f);
        Assert.Equal(1, backend.GpuPresentedFrames);
        Assert.Equal(1, glesProvider.SwapBuffersCalls);
        Assert.Equal(7UL, runtime.LastGlesFbo);
        Assert.Equal(ImpellerPixelFormat.kImpellerPixelFormatRGBA8888, runtime.LastGlesFormat);
        Assert.Equal(1080, runtime.LastPhysWidth);
        Assert.Equal(1920, runtime.LastPhysHeight);

        // Transient MakeCurrent failure skips frame cleanly without calling SwapBuffers
        glesProvider.MakeCurrentSucceeds = false;
        backend.SubmitFrame(dl, 540f, 960f, 2f);
        Assert.Equal(1, backend.GpuPresentedFrames);
        Assert.Equal(1, backend.DrawableAcquireFailureCount);
        Assert.Equal(1, glesProvider.SwapBuffersCalls);

        // Detach + Reattach preserves live GLES context
        glesProvider.MakeCurrentSucceeds = true;
        backend.DetachSurfaceKeepContext();
        Assert.True(backend.IsContextAlive);
        Assert.False(backend.HasAttachedSurface);
        backend.ReattachOpenGlesFramebuffer(glesProvider, 1280, 720, 2f);
        Assert.Equal(1, runtime.GlesContextCreateCount);
        Assert.Equal(1, backend.SurfaceReattachCount);

        backend.SubmitFrame(dl, 640f, 360f, 2f);
        Assert.Equal(2, backend.GpuPresentedFrames);
        Assert.Equal(2, glesProvider.SwapBuffersCalls);
        Assert.Equal(1280, runtime.LastPhysWidth);
        Assert.Equal(720, runtime.LastPhysHeight);
    }

    // -------------------------------------------------------------------------
    // 5. Linux Display Server Auto-Selection & Override
    // -------------------------------------------------------------------------

    [Fact]
    public void LinuxSessionDetector_SelectsWaylandX11FallbackAndHonorsOverride()
    {
        // Both WAYLAND_DISPLAY and DISPLAY present -> prefers Wayland
        var both = LinuxSessionDetector.Detect(null, "wayland-0", ":0");
        Assert.Equal(LinuxDisplayServer.Wayland, both.Backend);
        Assert.False(both.WasOverridden);

        // Explicit WOWUI_LINUX_BACKEND=x11 overrides Wayland
        var forcedX11 = LinuxSessionDetector.Detect("x11", "wayland-0", ":0");
        Assert.Equal(LinuxDisplayServer.X11, forcedX11.Backend);
        Assert.True(forcedX11.WasOverridden);

        // Explicit WOWUI_LINUX_BACKEND=wayland overrides X11
        var forcedWl = LinuxSessionDetector.Detect("wayland", null, ":0");
        Assert.Equal(LinuxDisplayServer.Wayland, forcedWl.Backend);
        Assert.True(forcedWl.WasOverridden);

        // WAYLAND_DISPLAY set, but libwayland-client.so.0 absent -> graceful fallback to X11
        var libFallback = LinuxSessionDetector.Detect(null, "wayland-0", ":0", waylandLibraryAvailable: false, x11LibraryAvailable: true);
        Assert.Equal(LinuxDisplayServer.X11, libFallback.Backend);
        Assert.False(libFallback.WasOverridden);

        // Only DISPLAY set -> selects X11
        var x11Only = LinuxSessionDetector.Detect(null, null, ":0");
        Assert.Equal(LinuxDisplayServer.X11, x11Only.Backend);

        // Fallback to XDG_SESSION_TYPE when display env vars omitted
        var xdgWl = LinuxSessionDetector.Detect(null, null, null, xdgSessionType: "wayland");
        Assert.Equal(LinuxDisplayServer.Wayland, xdgWl.Backend);

        // Neither available -> Unknown
        var headless = LinuxSessionDetector.Detect(null, null, null, null, waylandLibraryAvailable: false, x11LibraryAvailable: false);
        Assert.Equal(LinuxDisplayServer.Unknown, headless.Backend);
    }

    // -------------------------------------------------------------------------
    // 6. macOS KeyCodes, X11 KeySym, Linux Evdev KeyCodes, Scroll & HiDPI
    // -------------------------------------------------------------------------

    [Fact]
    public void MacOsKeyMap_MapsVirtualKeyCodesModifiersCoordinatesAndScroll()
    {
        Assert.Equal(VirtualKey.A, MacOsKeyMap.MapKeyCode(0x00));
        Assert.Equal(VirtualKey.L, MacOsKeyMap.MapKeyCode(0x25));
        Assert.Equal(VirtualKey.T, MacOsKeyMap.MapKeyCode(0x11));
        Assert.Equal(VirtualKey.Z, MacOsKeyMap.MapKeyCode(0x06));
        Assert.Equal(VirtualKey.D0, MacOsKeyMap.MapKeyCode(0x1D));
        Assert.Equal(VirtualKey.D5, MacOsKeyMap.MapKeyCode(0x17));
        Assert.Equal(VirtualKey.Enter, MacOsKeyMap.MapKeyCode(0x24));
        Assert.Equal(VirtualKey.Enter, MacOsKeyMap.MapKeyCode(0x4C));
        Assert.Equal(VirtualKey.Escape, MacOsKeyMap.MapKeyCode(0x35));
        Assert.Equal(VirtualKey.Space, MacOsKeyMap.MapKeyCode(0x31));
        Assert.Equal(VirtualKey.Backspace, MacOsKeyMap.MapKeyCode(0x33));
        Assert.Equal(VirtualKey.Delete, MacOsKeyMap.MapKeyCode(0x75));
        Assert.Equal(VirtualKey.Left, MacOsKeyMap.MapKeyCode(0x7B));
        Assert.Equal(VirtualKey.Right, MacOsKeyMap.MapKeyCode(0x7C));
        Assert.Equal(VirtualKey.Down, MacOsKeyMap.MapKeyCode(0x7D));
        Assert.Equal(VirtualKey.Up, MacOsKeyMap.MapKeyCode(0x7E));
        Assert.Equal(VirtualKey.F1, MacOsKeyMap.MapKeyCode(0x7A));
        Assert.Equal(VirtualKey.F12, MacOsKeyMap.MapKeyCode(0x6F));
        Assert.Equal(VirtualKey.None, MacOsKeyMap.MapKeyCode(0xFF));

        var mods = MacOsKeyMap.MapModifiers(MacOsKeyMap.ModifierFlagShift | MacOsKeyMap.ModifierFlagOption | MacOsKeyMap.ModifierFlagCommand);
        Assert.Equal(KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta, mods);

        var (lx, ly) = MacOsKeyMap.CocoaPointToLogical(new CGPoint(120.0, 100.0), contentHeight: 600.0);
        Assert.Equal(120f, lx, precision: 3);
        Assert.Equal(500f, ly, precision: 3);

        var preciseWheel = MacOsKeyMap.DecodeScrollWheel(50f, 60f, 0.0, 24.0, hasPreciseDeltas: true);
        Assert.False(preciseWheel.IsHorizontal);
        Assert.Equal(2f, preciseWheel.DeltaY, precision: 3);
        Assert.Equal(240, preciseWheel.RawDelta);

        Assert.Equal("pointingHandCursor", MacOsKeyMap.GetCursorSelectorName(CursorKind.Hand));
        Assert.Equal("IBeamCursor", MacOsKeyMap.GetCursorSelectorName(CursorKind.Text));
    }

    [Fact]
    public void LinuxKeyMap_MapsX11KeySymsEvdevCodesModifiersScrollAndHiDpi()
    {
        // X11 KeySym mappings
        Assert.Equal(VirtualKey.A, LinuxKeyMap.MapX11KeySym(0x0061u));
        Assert.Equal(VirtualKey.Z, LinuxKeyMap.MapX11KeySym(0x005Au));
        Assert.Equal(VirtualKey.D9, LinuxKeyMap.MapX11KeySym(0x0039u));
        Assert.Equal(VirtualKey.Space, LinuxKeyMap.MapX11KeySym(0x0020u));
        Assert.Equal(VirtualKey.Backspace, LinuxKeyMap.MapX11KeySym(0xFF08u));
        Assert.Equal(VirtualKey.Tab, LinuxKeyMap.MapX11KeySym(0xFF09u));
        Assert.Equal(VirtualKey.Enter, LinuxKeyMap.MapX11KeySym(0xFF0Du));
        Assert.Equal(VirtualKey.Escape, LinuxKeyMap.MapX11KeySym(0xFF1Bu));
        Assert.Equal(VirtualKey.Home, LinuxKeyMap.MapX11KeySym(0xFF50u));
        Assert.Equal(VirtualKey.Left, LinuxKeyMap.MapX11KeySym(0xFF51u));
        Assert.Equal(VirtualKey.Up, LinuxKeyMap.MapX11KeySym(0xFF52u));
        Assert.Equal(VirtualKey.Right, LinuxKeyMap.MapX11KeySym(0xFF53u));
        Assert.Equal(VirtualKey.Down, LinuxKeyMap.MapX11KeySym(0xFF54u));
        Assert.Equal(VirtualKey.Delete, LinuxKeyMap.MapX11KeySym(0xFFFFu));
        Assert.Equal(VirtualKey.F1, LinuxKeyMap.MapX11KeySym(0xFFBEu));
        Assert.Equal(VirtualKey.F12, LinuxKeyMap.MapX11KeySym(0xFFC9u));

        // Linux evdev / Wayland keycodes
        Assert.Equal(VirtualKey.Escape, LinuxKeyMap.MapEvdevKeyCode(1u));
        Assert.Equal(VirtualKey.D1, LinuxKeyMap.MapEvdevKeyCode(2u));
        Assert.Equal(VirtualKey.D0, LinuxKeyMap.MapEvdevKeyCode(11u));
        Assert.Equal(VirtualKey.Backspace, LinuxKeyMap.MapEvdevKeyCode(14u));
        Assert.Equal(VirtualKey.Tab, LinuxKeyMap.MapEvdevKeyCode(15u));
        Assert.Equal(VirtualKey.T, LinuxKeyMap.MapEvdevKeyCode(20u));
        Assert.Equal(VirtualKey.Enter, LinuxKeyMap.MapEvdevKeyCode(28u));
        Assert.Equal(VirtualKey.A, LinuxKeyMap.MapEvdevKeyCode(30u));
        Assert.Equal(VirtualKey.L, LinuxKeyMap.MapEvdevKeyCode(38u));
        Assert.Equal(VirtualKey.Space, LinuxKeyMap.MapEvdevKeyCode(57u));
        Assert.Equal(VirtualKey.F1, LinuxKeyMap.MapEvdevKeyCode(59u));
        Assert.Equal(VirtualKey.F12, LinuxKeyMap.MapEvdevKeyCode(88u));
        Assert.Equal(VirtualKey.Up, LinuxKeyMap.MapEvdevKeyCode(103u));
        Assert.Equal(VirtualKey.Delete, LinuxKeyMap.MapEvdevKeyCode(111u));

        // Modifiers
        Assert.Equal(
            KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta,
            LinuxKeyMap.MapX11Modifiers(LinuxKeyMap.X11ControlMask | LinuxKeyMap.X11Mod1Mask | LinuxKeyMap.X11Mod4Mask));
        Assert.Equal(
            KeyModifiers.Shift | KeyModifiers.Control,
            LinuxKeyMap.MapXkbModifiers(LinuxKeyMap.XkbShiftMask | LinuxKeyMap.XkbControlMask));

        // HiDPI parsing
        Assert.Equal(1.5f, LinuxKeyMap.ParseXftDpiScale("Xcursor.size:\t24\nXft.dpi:\t144\n"), precision: 3);
        Assert.Equal(2.0f, LinuxKeyMap.ParseXftDpiScale("Xft.dpi: 192"), precision: 3);
        Assert.Equal(1.0f, LinuxKeyMap.ParseXftDpiScale(null), precision: 3);
        Assert.Equal(2.0f, LinuxKeyMap.ComputeWaylandScaleFactor(2), precision: 3);
        Assert.Equal(1.5f, LinuxKeyMap.ComputeWaylandScaleFactor(1, fractionalScale120: 180u), precision: 3);

        // Scroll decoding
        Assert.True(LinuxKeyMap.TryDecodeX11ScrollButton(4u, 10f, 20f, out var upWheel));
        Assert.Equal(1f, upWheel.DeltaY);
        Assert.False(upWheel.IsHorizontal);
        Assert.True(LinuxKeyMap.TryDecodeX11ScrollButton(7u, 10f, 20f, out var rightWheel));
        Assert.True(rightWheel.IsHorizontal);
        Assert.Equal(1f, rightWheel.DeltaX);

        var wlScroll = LinuxKeyMap.DecodeWaylandAxisScroll(LinuxKeyMap.WaylandAxisVerticalScroll, 15.0, 10f, 20f);
        Assert.Equal(-1f, wlScroll.DeltaY, precision: 3);
        Assert.Equal(-120, wlScroll.RawDelta);
    }

    // -------------------------------------------------------------------------
    // 7. macOS & Linux IME Composition, Clipboard Routing & Accessibility Bridges
    // -------------------------------------------------------------------------

    [Fact]
    public void MacOsImeBridge_AndLinuxImeBridge_HandlePreeditCommitAndCaretProjection()
    {
        // macOS NSTextInputClient bridge
        using var macIme = new MacOsImeBridge();
        var macEvents = new List<string>();
        macIme.CompositionStarted += () => macEvents.Add("start");
        macIme.CompositionUpdated += u => macEvents.Add($"update:{u.Text}@{u.CaretIndex}");
        macIme.CompositionCommitted += t => macEvents.Add($"commit:{t}");
        macIme.CompositionEnded += () => macEvents.Add("end");

        macIme.BeginTextInput(new LayoutRect(40f, 80f, 2f, 20f));
        Assert.True(macIme.IsTextInputActive);

        macIme.HandleSetMarkedText("nihao", 5);
        Assert.True(macIme.IsComposing);
        Assert.True(macIme.HasMarkedText);
        Assert.Equal(new NSRange(0, 5), macIme.MarkedRange);

        macIme.HandleInsertText("你好");
        Assert.False(macIme.IsComposing);
        Assert.False(macIme.HasMarkedText);
        Assert.Equal(["start", "update:nihao@5", "commit:你好", "end"], macEvents);

        // Cocoa bottom-left screen projection for firstRectForCharacterRange
        var macRect = MacOsImeBridge.ComputeFirstRectForCharacterRange(
            new LayoutRect(40f, 80f, 2f, 20f),
            windowOriginScreenX: 100.0,
            windowOriginScreenY: 200.0,
            contentHeight: 600.0);
        Assert.Equal(140.0, macRect.X, precision: 3);
        Assert.Equal(700.0, macRect.Y, precision: 3); // 200 + (600 - (80 + 20))
        Assert.Equal(2.0, macRect.Width, precision: 3);
        Assert.Equal(20.0, macRect.Height, precision: 3);

        // Linux Wayland zwp_text_input_v3 double-buffered commit -> preedit -> done(serial)
        using var wlIme = new LinuxImeBridge(LinuxImeProtocol.WaylandTextInputV3);
        var wlEvents = new List<string>();
        wlIme.CompositionStarted += () => wlEvents.Add("start");
        wlIme.CompositionUpdated += u => wlEvents.Add($"update:{u.Text}@{u.CaretIndex}");
        wlIme.CompositionCommitted += t => wlEvents.Add($"commit:{t}");
        wlIme.CompositionEnded += () => wlEvents.Add("end");

        wlIme.BeginTextInput(new LayoutRect(50f, 100f, 2f, 18f));
        // "中文" is 6 UTF-8 bytes; byte offset 3 maps to UTF-16 char index 1
        wlIme.HandleWaylandPreeditString("中文", cursorBegin: 3, cursorEnd: 3);
        Assert.Empty(wlEvents); // Buffered until done(serial)!

        wlIme.HandleWaylandDone(serial: 1u);
        Assert.True(wlIme.IsComposing);
        Assert.Equal(1u, wlIme.LastWaylandDoneSerial);
        Assert.Equal(["start", "update:中文@1"], wlEvents);

        wlIme.HandleWaylandCommitString("中文");
        wlIme.HandleWaylandPreeditString(null, 0, 0);
        wlIme.HandleWaylandDone(serial: 2u);
        Assert.False(wlIme.IsComposing);
        Assert.Equal(["start", "update:中文@1", "commit:中文", "end"], wlEvents);

        // Linux XIM bridge & HiDPI cursor rect
        using var ximIme = new LinuxImeBridge(LinuxImeProtocol.Xim);
        var ximCommitted = string.Empty;
        ximIme.CompositionCommitted += t => ximCommitted = t;
        ximIme.HandleXimPreeditStart();
        ximIme.HandleXimPreeditDraw("abc", 2);
        ximIme.HandleXimCommit("世界");
        ximIme.HandleXimPreeditDone();
        Assert.Equal("世界", ximCommitted);
        Assert.False(ximIme.IsComposing);

        var physCaret = LinuxImeBridge.ComputeCursorRect(new LayoutRect(50f, 100f, 2f, 18f), 1.5f);
        Assert.Equal(new LinuxImeCursorRect(75, 150, 3, 27), physCaret);

        // Clipboard backend resolution (Wayland vs X11)
        Assert.Equal(
            LinuxClipboardBackend.WaylandWlClipboard,
            LinuxClipboard.ResolveBackend(LinuxDisplayServer.Wayland, cmd => cmd is "wl-copy" or "wl-paste"));
        Assert.Equal(
            LinuxClipboardBackend.X11Xclip,
            LinuxClipboard.ResolveBackend(LinuxDisplayServer.X11, cmd => cmd == "xclip"));
        Assert.Equal(
            LinuxClipboardBackend.X11Xsel,
            LinuxClipboard.ResolveBackend(LinuxDisplayServer.X11, cmd => cmd == "xsel"));
    }

    [Fact]
    public void MacOsAndLinuxAccessibilityBridges_ProjectSemanticsRolesBoundsAndActions()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "App");
        var btn = arena.CreateNode(ElementTag.Button, "SubmitBtn");
        var btnText = arena.CreateNode(ElementTag.Text, "SubmitText");
        arena.SetText(btnText, "Submit");
        arena.AppendChild(btn, btnText);
        arena.GetBoxModel(btn).BorderBox = new LayoutRect(20f, 40f, 120f, 36f);

        var input = arena.CreateNode(ElementTag.Input, "NameInput");
        arena.SetText(input, "Alice");
        SemanticsTree.SetSemantics(arena, input, name: "Username", isFocused: true);
        arena.GetBoxModel(input).BorderBox = new LayoutRect(20f, 90f, 200f, 32f);

        var dialog = arena.CreateNode(ElementTag.Div, "ConfirmDialog");
        SemanticsTree.SetSemantics(arena, dialog, role: SemanticsRole.Dialog, name: "Confirm");

        arena.AppendChild(root, btn);
        arena.AppendChild(root, input);
        arena.AppendChild(root, dialog);

        var clicks = 0;
        arena.AddEventListener(btn, EventKind.Click, _ => clicks++);

        // macOS NSAccessibility projection
        using var macA11y = new MacOsAccessibilityBridge { PrimaryScreenHeight = 1000.0 };
        macA11y.Attach(arena, root);
        macA11y.NotifyTreeChanged();
        Assert.Equal(0, macA11y.SnapshotBuildCount); // 0 work while client inactive!

        macA11y.SetClientActive(true);
        var macTree = macA11y.ProjectTree("WowUI macOS");
        Assert.Equal(1, macA11y.SnapshotBuildCount);
        Assert.Equal(4, macTree.Count);
        Assert.Equal("AXWindow", macTree[0].AccessibilityRole);
        Assert.Equal("AXButton", macTree[1].AccessibilityRole);
        Assert.Equal("Submit", macTree[1].Title);
        Assert.Equal(924.0, macTree[1].AccessibilityFrame.Y, precision: 3); // 1000 - (40 + 36)
        Assert.Equal("AXTextField", macTree[2].AccessibilityRole);
        Assert.Equal("Alice", macTree[2].Value);
        Assert.True(macTree[2].IsFocused);
        Assert.Equal("AXWindow", macTree[3].AccessibilityRole);
        Assert.Equal("AXDialog", macTree[3].AccessibilitySubrole);
        Assert.Equal("AXTabButton", MacOsAccessibilityBridge.MapSubrole(SemanticsRole.TabItem));

        Assert.True(macA11y.TryPerformPressAction(btn));
        Assert.Equal(1, clicks);

        // Linux AT-SPI2 projection
        using var linuxA11y = new LinuxAccessibilityBridge();
        linuxA11y.Attach(arena, root);
        linuxA11y.SetClientActive(true);
        var atspiTree = linuxA11y.ProjectTree("WowUI Linux");
        Assert.Equal(4, atspiTree.Count);
        Assert.Equal(AtspiRole.Frame, atspiTree[0].Role);
        Assert.Equal(AtspiRole.PushButton, atspiTree[1].Role);
        Assert.StartsWith("/org/a11y/atspi/accessible/", atspiTree[1].ObjectPath, StringComparison.Ordinal);
        Assert.Equal(AtspiRole.Text, atspiTree[2].Role);
        Assert.True((atspiTree[2].States & AtspiStates.Focused) != 0);
        Assert.Equal(AtspiRole.Dialog, atspiTree[3].Role);
        Assert.Equal(AtspiRole.PageTabList, LinuxAccessibilityBridge.MapRole(SemanticsRole.Tab));
        Assert.Equal(AtspiRole.PageTab, LinuxAccessibilityBridge.MapRole(SemanticsRole.TabItem));

        Assert.True(linuxA11y.TryDoAction(btn, actionIndex: 0));
        Assert.Equal(2, clicks);
        Assert.False(linuxA11y.TryDoAction(input, actionIndex: 0));
    }

    // -------------------------------------------------------------------------
    // 8. macOS & Linux System Font Probing (Windows Unchanged)
    // -------------------------------------------------------------------------

    [Fact]
    public void ImpellerFontRegistry_ProbesMacOsLinuxAndWindowsFontPathsDeterministically()
    {
        // macOS discovery: SFNS + SFNSMono + PingFang (lazy CJK respected)
        var macFiles = new HashSet<string>(StringComparer.Ordinal)
        {
            "/System/Library/Fonts/SFNS.ttf",
            "/System/Library/Fonts/SFNSMono.ttf",
            "/System/Library/Fonts/PingFang.ttc"
        };
        var macFonts = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.MacOS,
            FontRegistryOptions.Default,
            macFiles.Contains);
        Assert.Contains(macFonts, f => f.FilePath == "/System/Library/Fonts/SFNS.ttf" && !f.LazyLoad);
        Assert.Contains(macFonts, f => f.FilePath == "/System/Library/Fonts/SFNSMono.ttf" && !f.LazyLoad);
        Assert.Contains(macFonts, f => f.FilePath == "/System/Library/Fonts/PingFang.ttc" && f.LazyLoad);

        // macOS fallback to HelveticaNeue.ttc & /Library/Fonts/
        var macFallbackFiles = new HashSet<string>(StringComparer.Ordinal)
        {
            "/System/Library/Fonts/HelveticaNeue.ttc",
            "/Library/Fonts/Courier New.ttf",
            "/Library/Fonts/PingFang.ttc"
        };
        var macFallback = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.MacOS,
            FontRegistryOptions.EagerSystemFonts,
            macFallbackFiles.Contains);
        Assert.Contains(macFallback, f => f.FilePath == "/System/Library/Fonts/HelveticaNeue.ttc");
        Assert.Contains(macFallback, f => f.FilePath == "/Library/Fonts/Courier New.ttf");
        Assert.Contains(macFallback, f => f.FilePath == "/Library/Fonts/PingFang.ttc" && !f.LazyLoad);

        // Linux discovery: NotoSans + DejaVuSansMono + NotoSansCJK (lazy CJK respected)
        var linuxFiles = new HashSet<string>(StringComparer.Ordinal)
        {
            "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf",
            "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc"
        };
        var linuxFonts = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Linux,
            FontRegistryOptions.Default,
            linuxFiles.Contains);
        Assert.Contains(linuxFonts, f => f.FilePath == "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf" && !f.LazyLoad);
        Assert.Contains(linuxFonts, f => f.FilePath == "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf" && !f.LazyLoad);
        Assert.Contains(linuxFonts, f => f.FilePath == "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc" && f.LazyLoad);

        // Linux Arch-style /usr/share/fonts/TTF/ fallback
        var archFiles = new HashSet<string>(StringComparer.Ordinal)
        {
            "/usr/share/fonts/TTF/DejaVuSans.ttf",
            "/usr/share/fonts/TTF/DejaVuSansMono.ttf"
        };
        var archFonts = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Linux,
            FontRegistryOptions.Default,
            archFiles.Contains);
        Assert.Contains(archFonts, f => f.FilePath == "/usr/share/fonts/TTF/DejaVuSans.ttf");
        Assert.Contains(archFonts, f => f.FamilyAlias == FontRegistryOptions.DefaultCjkFamily && f.FilePath is null && f.LazyLoad);

        // Windows discovery unchanged
        var winDir = @"C:\Windows\Fonts";
        var winFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(winDir, "segoeui.ttf"),
            Path.Combine(winDir, "consola.ttf"),
            Path.Combine(winDir, "msyh.ttc")
        };
        var winFonts = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Windows,
            FontRegistryOptions.Default,
            winFiles.Contains,
            d => string.Equals(d, winDir, StringComparison.OrdinalIgnoreCase),
            winDir);
        Assert.Contains(winFonts, f => f.FilePath == Path.Combine(winDir, "segoeui.ttf") && !f.LazyLoad);
        Assert.Contains(winFonts, f => f.FilePath == Path.Combine(winDir, "consola.ttf") && !f.LazyLoad);
        Assert.Contains(winFonts, f => f.FilePath == Path.Combine(winDir, "msyh.ttc") && f.LazyLoad);
    }

    // -------------------------------------------------------------------------
    // 9. Unified DesktopPlatformHost & OS Guards (Zero Win32 Regression)
    // -------------------------------------------------------------------------

    [Fact]
    public void DesktopPlatformHost_UnifiesINativeDesktopWindowAndRespectsOsGuards()
    {
        // Compile-time verification that all 4 desktop window classes implement INativeDesktopWindow
        AssertImplementsDesktopWindow<Win32NativeWindow>();
        AssertImplementsDesktopWindow<MacOsNativeWindow>();
        AssertImplementsDesktopWindow<LinuxWaylandWindow>();
        AssertImplementsDesktopWindow<LinuxX11Window>();

        // Unified DesktopPlatformHost.FromWindow forwards resize events to CurrentMetrics & ImpellerRenderBackend
        var fakeWindow = new FakeDesktopWindow { Platform = TargetPlatformKind.MacOS };
        fakeWindow.SuppressUnusedEventWarnings();
        using var host = DesktopPlatformHost.FromWindow(fakeWindow);
        Assert.Equal(TargetPlatformKind.MacOS, host.Platform);
        Assert.Same(fakeWindow, host.NativeWindow);
        Assert.Null(host.Window); // Non-Win32 host leaves legacy Win32 Window null

        using var backend = Assert.IsType<ImpellerRenderBackend>(host.CreateRenderBackend());
        fakeWindow.TriggerResize(2560, 1440, 2f);
        Assert.Equal(1280f, host.CurrentMetrics.LogicalWidth, precision: 2);
        Assert.Equal(720f, host.CurrentMetrics.LogicalHeight, precision: 2);
        Assert.Equal(2f, host.CurrentMetrics.ScaleFactor, precision: 2);
        Assert.Equal(2560, backend.SurfacePhysicalWidth);
        Assert.Equal(1440, backend.SurfacePhysicalHeight);
        Assert.Equal(2f, backend.SurfaceScaleFactor, precision: 2);

        // On Windows, macOS & Linux window constructors throw PlatformNotSupportedException cleanly
        // and macOS/Linux clipboards safely return false without crashing.
        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<PlatformNotSupportedException>(() => new MacOsNativeWindow("Test"));
            Assert.Throws<PlatformNotSupportedException>(() => new LinuxWaylandWindow("Test"));
            Assert.Throws<PlatformNotSupportedException>(() => new LinuxX11Window("Test"));

            var macClip = new MacOsClipboard();
            Assert.False(macClip.TryGetText(out _));
            Assert.False(macClip.SetText("hello"));
            Assert.False(macClip.Clear());

            var linuxClip = new LinuxClipboard(LinuxDisplayServer.Wayland);
            Assert.False(linuxClip.TryGetText(out _));
            Assert.False(linuxClip.SetText("hello"));
            Assert.False(linuxClip.Clear());
        }
    }

    // -------------------------------------------------------------------------
    // 10. Astra Audit Regression Tests (P0 & P1 ABI / Lifecycle / Thread Safety)
    // -------------------------------------------------------------------------

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int VkCreateWaylandSurfaceDelegate(nint vkInstance, in VkWaylandSurfaceCreateInfoKHR info, nint alloc, out ulong surface);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int VkCreateXlibSurfaceDelegate(nint vkInstance, in VkXlibSurfaceCreateInfoKHR info, nint alloc, out ulong surface);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int VkCreateAndroidSurfaceDelegate(nint vkInstance, in VkAndroidSurfaceCreateInfoKHR info, nint alloc, out ulong surface);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void VkDestroySurfaceDelegate(nint vkInstance, ulong surface, nint alloc);

    [Fact]
    public void UnixVulkanLoader_Uses64BitSurfaceHandles_AndGuards32BitTruncation()
    {
        const ulong HighBitHandle = 0xDEAD_BEEF_1234_5678UL;
        nint capturedWlDisplay = 0;
        nuint capturedX11Window = 0;
        nint capturedAndroidWindow = 0;
        ulong destroyedSurface = 0;

        VkCreateWaylandSurfaceDelegate createWl = (_, in info, _, out surface) =>
        {
            capturedWlDisplay = info.display;
            surface = HighBitHandle;
            return 0;
        };
        VkCreateXlibSurfaceDelegate createXlib = (_, in info, _, out surface) =>
        {
            capturedX11Window = info.window;
            surface = HighBitHandle + 1UL;
            return 0;
        };
        VkCreateAndroidSurfaceDelegate createAndroid = (_, in info, _, out surface) =>
        {
            capturedAndroidWindow = info.window;
            surface = HighBitHandle + 2UL;
            return 0;
        };
        VkDestroySurfaceDelegate destroySurface = (_, surface, _) => destroyedSurface = surface;

        var createWlPtr = Marshal.GetFunctionPointerForDelegate(createWl);
        var createXlibPtr = Marshal.GetFunctionPointerForDelegate(createXlib);
        var createAndroidPtr = Marshal.GetFunctionPointerForDelegate(createAndroid);
        var destroyPtr = Marshal.GetFunctionPointerForDelegate(destroySurface);

        using var loader = UnixVulkanLoader.FromProcResolver((_, namePtr) =>
        {
            var name = Marshal.PtrToStringUTF8(namePtr);
            return name switch
            {
                "vkCreateWaylandSurfaceKHR" => createWlPtr,
                "vkCreateXlibSurfaceKHR" => createXlibPtr,
                "vkCreateAndroidSurfaceKHR" => createAndroidPtr,
                "vkDestroySurfaceKHR" => destroyPtr,
                _ => 0
            };
        });

        // Full 64-bit non-dispatchable handles round-trip with zero stack corruption or high-bit truncation
        var wlHandle = loader.CreateWaylandSurfaceHandle(0x100, 0x200, 0x300);
        Assert.Equal(HighBitHandle, wlHandle);
        Assert.Equal((nint)0x200, capturedWlDisplay);

        var xlibHandle = loader.CreateXlibSurfaceHandle(0x100, 0x400, 0x500u);
        Assert.Equal(HighBitHandle + 1UL, xlibHandle);
        Assert.Equal((nuint)0x500u, capturedX11Window);

        var androidHandle = loader.CreateAndroidSurfaceHandle(0x100, 0x600);
        Assert.Equal(HighBitHandle + 2UL, androidHandle);
        Assert.Equal((nint)0x600, capturedAndroidWindow);

        loader.DestroySurface(0x100, HighBitHandle);
        Assert.Equal(HighBitHandle, destroyedSurface);

        // Keep unmanaged delegate thunks alive across all native calls
        GC.KeepAlive(createWl);
        GC.KeepAlive(createXlib);
        GC.KeepAlive(createAndroid);
        GC.KeepAlive(destroySurface);

        // 32-bit IntPtr conversion guard prevents silent truncation of >32-bit VkSurfaceKHR handles
        Assert.Equal(unchecked((nint)HighBitHandle), UnixVulkanLoader.ConvertSurfaceHandleToIntPtr(HighBitHandle, pointerByteSize: 8));
        Assert.Equal((nint)0x12345678, UnixVulkanLoader.ConvertSurfaceHandleToIntPtr(0x12345678UL, pointerByteSize: 4));
        Assert.Throws<OverflowException>(() => UnixVulkanLoader.ConvertSurfaceHandleToIntPtr(HighBitHandle, pointerByteSize: 4));
    }

    [Fact]
    public void LinuxWaylandWindow_SeatV5ListenerTablesCapabilitiesAndInitialConfigureLoop()
    {
        // Complete v5 listener slot counts prevent out-of-bounds vtable dispatch for wl_pointer.frame/axis_* & wl_keyboard.repeat_info
        Assert.Equal(5u, LinuxWaylandWindow.MaxSupportedWlSeatVersion);
        Assert.Equal(2, LinuxWaylandWindow.WlSeatListenerSlotCount);
        Assert.Equal(9, LinuxWaylandWindow.WlPointerListenerSlotCount);
        Assert.Equal(6, LinuxWaylandWindow.WlKeyboardListenerSlotCount);
        Assert.Equal(4, LinuxWaylandWindow.WlOutputListenerSlotCount);

        // wl_seat.capabilities state machine avoids missing_capability errors and cleans up removed devices
        var none = LinuxWaylandWindow.EvaluateSeatCapabilities(0u, hasPointer: false, hasKeyboard: false);
        Assert.Equal((false, false, false, false), none);

        var ptrOnly = LinuxWaylandWindow.EvaluateSeatCapabilities(LinuxWaylandWindow.WlSeatCapabilityPointer, hasPointer: false, hasKeyboard: false);
        Assert.Equal((true, false, false, false), ptrOnly);

        var bothAdded = LinuxWaylandWindow.EvaluateSeatCapabilities(
            LinuxWaylandWindow.WlSeatCapabilityPointer | LinuxWaylandWindow.WlSeatCapabilityKeyboard,
            hasPointer: true,
            hasKeyboard: false);
        Assert.Equal((false, false, true, false), bothAdded);

        var ptrRemoved = LinuxWaylandWindow.EvaluateSeatCapabilities(
            LinuxWaylandWindow.WlSeatCapabilityKeyboard,
            hasPointer: true,
            hasKeyboard: true);
        Assert.Equal((false, true, false, false), ptrRemoved);

        // Initial xdg_surface.configure loop dispatches until acked (avoiding unconfigured_buffer disconnect)
        var acked = false;
        var dispatches = 0;
        var ok = LinuxWaylandWindow.WaitForInitialConfigureLoop(
            isInitialConfigureAcked: () => acked,
            isClosing: () => false,
            dispatchNextEvents: () =>
            {
                dispatches++;
                if (dispatches == 3) acked = true;
                return 1;
            });
        Assert.True(ok);
        Assert.Equal(3, dispatches);

        // Compositor error (<0) or close before initial configure fails cleanly
        Assert.False(LinuxWaylandWindow.WaitForInitialConfigureLoop(() => false, () => false, () => -1));
        Assert.False(LinuxWaylandWindow.WaitForInitialConfigureLoop(() => false, () => true, () => 1));
    }

    [Fact]
    public void LinuxX11Window_EnsureXlibThreadsInitialized_RunsOnceIdempotently()
    {
        var flag = 0;
        var calls = 0;
        Assert.True(LinuxX11Window.EnsureXlibThreadsInitialized(ref flag, () => { calls++; return 1; }));
        Assert.True(LinuxX11Window.EnsureXlibThreadsInitialized(ref flag, () => { calls++; return 1; }));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void VulkanSurface_SwapchainException_DestroysRawSurfaceWithoutLeak()
    {
        var runtime = new FakeSurfaceTestRuntime { ThrowOnNextSwapchainCreate = true };
        using var backend = new ImpellerRenderBackend(runtime, ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        using var provider = new FakeVulkanSurfaceProvider("Linux-Wayland");

        Assert.Throws<InvalidOperationException>(() => backend.AttachVulkanSurface(provider, 1280, 720, 1f));
        Assert.Equal(1, runtime.DestroySurfaceOnFailureCount);
        Assert.False(backend.IsContextAlive);
        Assert.Equal(1, runtime.ContextDisposeCount);
    }

    [Fact]
    public void OpenGlesFramebuffer_ModeSwitch_ReleasesCurrentContextBeforeTransferringThreads()
    {
        var runtime = new FakeSurfaceTestRuntime();
        using var backend = new ImpellerRenderBackend(runtime, ImpellerGraphicsApi.OpenGLES, RenderExecutionMode.SingleThreaded);
        using var glesProvider = new FakeOpenGlesFramebufferProvider
        {
            FramebufferHandle = 9UL,
            EnforceSingleThreadAffinity = true
        };

        var dl = CreateSampleDisplayList();

        // Start in SingleThreaded mode: GLES context is bound to the UI thread
        backend.AttachOpenGlesFramebuffer(glesProvider, 1080, 1920, 2f);
        backend.SubmitFrame(dl, 540f, 960f, 2f);
        Assert.Equal(1, backend.GpuPresentedFrames);
        Assert.Equal(Environment.CurrentManagedThreadId, glesProvider.BoundThreadId);
        Assert.Equal(0, glesProvider.BadAccessFailures);

        // Switch SingleThreaded -> DualThreadPipelined: ReleaseCurrent() MUST unbind UI thread before Raster thread calls MakeCurrent()
        backend.SetExecutionMode(RenderExecutionMode.DualThreadPipelined);
        Assert.Equal(1, glesProvider.ReleaseCurrentCalls);
        backend.SubmitFrame(dl, 540f, 960f, 2f);
        backend.Flush();
        Assert.Equal(2, backend.GpuPresentedFrames);
        Assert.Equal(0, glesProvider.BadAccessFailures);
        Assert.Equal(backend.RasterThreadId, glesProvider.BoundThreadId);

        // Switch DualThreadPipelined -> SingleThreaded: ReleaseCurrent() MUST run on Raster thread before UI thread calls MakeCurrent()
        backend.SetExecutionMode(RenderExecutionMode.SingleThreaded);
        Assert.Equal(2, glesProvider.ReleaseCurrentCalls);
        backend.SubmitFrame(dl, 540f, 960f, 2f);
        Assert.Equal(3, backend.GpuPresentedFrames);
        Assert.Equal(0, glesProvider.BadAccessFailures);
        Assert.Equal(Environment.CurrentManagedThreadId, glesProvider.BoundThreadId);

        // Detach unbinds current thread cleanly
        backend.DetachSurfaceKeepContext();
        Assert.Equal(0, glesProvider.BoundThreadId);
    }

    [Fact]
    public async Task ImpellerRenderBackend_Dispose_ReEntrantCallFromRasterCallback_ThrowsInsteadOfDeadlocking()
    {
        var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.DualThreadPipelined);
        using var inCallback = new ManualResetEventSlim(false);
        using var disposeEntered = new ManualResetEventSlim(false);
        Exception? reEntrantDisposeError = null;
        Exception? reEntrantResizeError = null;

        backend.RasterFrameExecuting += _frame =>
        {
            inCallback.Set();
            disposeEntered.Wait(TimeSpan.FromSeconds(5));
            // Wait deterministically until Dispose() acquires _lifecycleLock and sets IsDisposed before entering InvokeBarrier.
            _ = SpinWait.SpinUntil(() => backend.IsDisposed, TimeSpan.FromSeconds(5));
            try { backend.Dispose(); } catch (Exception ex) { reEntrantDisposeError = ex; }
            try { backend.OnSurfaceChanged(640, 480, 1f); } catch (Exception ex) { reEntrantResizeError = ex; }
        };

        var dl = CreateSampleDisplayList();
        backend.SubmitFrame(dl, 800f, 600f, 1f);
        Assert.True(inCallback.Wait(TimeSpan.FromSeconds(5)));

        var disposeTask = Task.Run(() =>
        {
            disposeEntered.Set();
            backend.Dispose();
        });

        await disposeTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsType<InvalidOperationException>(reEntrantDisposeError);
        Assert.IsType<InvalidOperationException>(reEntrantResizeError);
        Assert.True(backend.IsDisposed);
    }

    [Fact]
    public void MacOsMetalBlitStructsAndFrameCaptureState_MatchNativeAbiAndContract()
    {
        Assert.Equal(nint.Size * 3, Marshal.SizeOf<MtlOrigin>());
        Assert.Equal(nint.Size * 3, Marshal.SizeOf<MtlSize>());

        var released = new List<nint>();
        using var source = new MacOsMetalDrawableSource(
            acquireDrawable: () => 0xC001,
            releaseDrawable: h => released.Add(h),
            initialPhysicalWidth: 1920,
            initialPhysicalHeight: 1080,
            initialScaleFactor: 2f);

        Assert.False(source.IsFrameCapturePending);
        Assert.False(source.TryConsumeCapturedFrame(out var emptyPixels, out var w, out var h));
        Assert.Empty(emptyPixels);
        Assert.Equal(0, w);
        Assert.Equal(0, h);

        source.RequestNextFrameCapture();
        Assert.True(source.IsFrameCapturePending);

        // Simulated release hook runs without touching live Obj-C runtime on non-macOS hosts.
        source.ReleaseDrawable(0xC001);
        Assert.Equal([(nint)0xC001], released);
    }
}
