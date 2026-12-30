using System.Runtime.InteropServices;
using NImpeller;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Cross-platform headless tests for macOS &amp; Linux Issue #7/#8 parity:
/// 1. macOS <see cref="MacOsMetalDrawableSource"/> automatic <c>framebufferOnly</c> relaxation/restoration, pinning, and diagnostics;
/// 2. Linux <see cref="UnixVulkanLoader"/> safe Vulkan proc interception (never hooking <c>[SuppressGCTransition]</c> destroy calls);
/// 3. <see cref="ImpellerRenderBackend"/> provider-backed Vulkan swapchain capture &amp; cleanup lifecycle;
/// 4. Linux Wayland <c>wp_alpha_modifier_v1</c> protocol descriptor &amp; multiplier encoding verification.
/// </summary>
public sealed class CrossPlatformCaptureAndOpacityTests
{
    private sealed class FakeVulkanCaptureProvider : IVulkanSurfaceProvider, IVulkanSwapchainCaptureHost
    {
        private long _nextSurface = 0x5000;
        private ulong _armedSurface;
        private int _armedW;
        private int _armedH;
        private FrameCaptureResult? _completed;

        public string PlatformLabel => "Linux-Wayland";
        public bool CaptureSupported { get; set; } = true;
        public int ArmCount { get; private set; }
        public int CancelCount { get; private set; }
        public int ForgetCount { get; private set; }
        public ulong LastForgottenSurface { get; private set; }

        public nint GetInstanceProcAddr(nint instance, nint namePtr) => 0x7000;

        public nint CreateVulkanSurface(nint vkInstance)
            => unchecked((nint)Interlocked.Increment(ref _nextSurface));

        public void RegisterDeviceInfo(nint vkInstance, nint physicalDevice, nint logicalDevice, uint graphicsQueueFamilyIndex) { }

        public bool IsSurfaceCaptureSupported(ulong vkSurface) => CaptureSupported && vkSurface != 0;

        public void ArmSurfaceCapture(ulong vkSurface, int visibleWidth, int visibleHeight)
        {
            ArmCount++;
            _armedSurface = vkSurface;
            _armedW = visibleWidth;
            _armedH = visibleHeight;
            _completed = null;
        }

        public void CancelSurfaceCapture(ulong vkSurface)
        {
            CancelCount++;
            if (_armedSurface == vkSurface) _armedSurface = 0;
        }

        public void SimulatePresentReadback(byte r, byte g, byte b)
        {
            if (_armedSurface == 0) return;
            var w = Math.Max(1, _armedW);
            var h = Math.Max(1, _armedH);
            var bgra = new byte[w * h * 4];
            for (var i = 0; i < bgra.Length; i += 4)
            {
                bgra[i] = b;
                bgra[i + 1] = g;
                bgra[i + 2] = r;
                bgra[i + 3] = 255;
            }
            _completed = FrameCaptureResult.Success(new CapturedFrame(w, h, CapturedPixelFormat.Bgra8888, bgra));
            _armedSurface = 0;
        }

        public bool TryConsumeSurfaceCapture(ulong vkSurface, out FrameCaptureResult result)
        {
            if (_completed is { } c)
            {
                _completed = null;
                result = c;
                return c.Succeeded;
            }
            result = FrameCaptureResult.Failure("No frame captured.");
            return false;
        }

        public void ForgetSurface(ulong vkSurface)
        {
            ForgetCount++;
            LastForgottenSurface = vkSurface;
            if (_armedSurface == vkSurface) _armedSurface = 0;
            _completed = null;
        }

        public void Dispose() { }
    }

    private sealed class CaptureAwareFakeRuntime(FakeVulkanCaptureProvider provider) : IImpellerSurfaceTestRuntime
    {
        private long _nextCtx = 0x100;
        private long _nextSwap = 0x2000;

        public byte NextPresentR { get; set; } = 0x12;
        public byte NextPresentG { get; set; } = 0x99;
        public byte NextPresentB { get; set; } = 0xEE;
        public int MetalPresentCount { get; private set; }

        public bool TryCreateVulkanContext(Func<nint, nint, nint> procResolver, bool enableValidation, out nint contextHandle, out nint vkInstance)
        {
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextCtx));
            vkInstance = 0x8000;
            return true;
        }

        public bool TryCreateVulkanSwapchain(nint contextHandle, nint vkSurfaceKhr, out nint swapchainHandle)
        {
            swapchainHandle = unchecked((nint)Interlocked.Increment(ref _nextSwap));
            return true;
        }

        public void DisposeVulkanSwapchain(nint swapchainHandle) { }

        public bool TryDrawAndPresentVulkanSwapchain(nint swapchainHandle, int commandCount, int physicalWidth, int physicalHeight)
        {
            provider.SimulatePresentReadback(NextPresentR, NextPresentG, NextPresentB);
            return swapchainHandle != 0;
        }

        public void DestroyVulkanSurfaceOnFailure(IVulkanSurfaceProvider p, nint vkInstance, nint vkSurfaceKhr) { }

        public bool TryCreateMetalContext(out nint contextHandle)
        {
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextCtx));
            return true;
        }

        public bool TryWrapDrawAndPresentMetalDrawable(nint contextHandle, nint metalDrawable, int commandCount, int physicalWidth, int physicalHeight)
        {
            MetalPresentCount++;
            return contextHandle != 0 && metalDrawable != 0;
        }

        public bool TryCreateOpenGlesContext(Func<string, nint> glProcResolver, out nint contextHandle)
        {
            contextHandle = 0;
            return false;
        }

        public bool TryWrapDrawAndPresentOpenGlesFbo(nint contextHandle, ulong fboHandle, ImpellerPixelFormat pixelFormat, int physicalWidth, int physicalHeight, int commandCount)
            => false;

        public void DisposeContext(nint contextHandle) { }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MetalCapture_BindsToNextAcquisitionAndAvoidsDuplicateReadback(bool rendererCaptured)
    {
        var next = 0;
        var captures = new List<nint>();
        var released = new List<nint>();
        var changes = new List<bool>();
        using var source = new MacOsMetalDrawableSource(() => ++next, released.Add,
            setFramebufferOnly: changes.Add, captureDrawable: drawable =>
            {
                captures.Add(drawable);
                return (true, new byte[4], 1, 1, null);
            });
        Assert.True(source.TryAcquireNextDrawable(out var old, out _, out _));
        source.RequestNextFrameCapture();
        Assert.True(source.TryAcquireNextDrawable(out var current, out _, out _));
        source.ReleaseDrawable(old);
        Assert.True(source.IsFrameCapturePending);
        Assert.Empty(captures);
        source.ReleaseDrawable(current, rendererCaptured);
        Assert.False(source.IsFrameCapturePending);
        Assert.Equal(new[] { old, current }, released);
        Assert.Equal([false, true], changes);
        if (rendererCaptured) Assert.Empty(captures);
        else Assert.Equal(current, Assert.Single(captures));
    }

    [Fact]
    public void MacOsMetalDrawableSource_AutoRelaxesAndRestoresFramebufferOnly_HonorsPinningAndReportsFailures()
    {
        var framebufferOnlyHistory = new List<bool>();
        var currentFramebufferOnly = true;
        var nextDrawableId = 0x1000;
        var simulateFailure = false;

        using var source = new MacOsMetalDrawableSource(
            acquireDrawable: () => (nint)Interlocked.Increment(ref nextDrawableId),
            releaseDrawable: null,
            onResize: null,
            initialPhysicalWidth: 8,
            initialPhysicalHeight: 4,
            initialScaleFactor: 2f,
            setFramebufferOnly: fbOnly =>
            {
                currentFramebufferOnly = fbOnly;
                framebufferOnlyHistory.Add(fbOnly);
            },
            captureDrawable: _ =>
            {
                if (simulateFailure || currentFramebufferOnly)
                {
                    return (false, [], 0, 0, "Texture is framebufferOnly and cannot be copied.");
                }
                var pixels = new byte[8 * 4 * 4];
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    pixels[i] = 0xAA;     // B
                    pixels[i + 1] = 0xBB; // G
                    pixels[i + 2] = 0xCC; // R
                    pixels[i + 3] = 0xFF; // A
                }
                return (true, pixels, 8, 4, null);
            });

        Assert.True(source.SupportsFrameCapture);
        Assert.False(source.IsFramebufferReadbackPinned);
        Assert.True(currentFramebufferOnly);

        // 1. One-shot RequestNextFrameCapture relaxes framebufferOnly=false before acquire, captures, and restores true!
        source.RequestNextFrameCapture();
        Assert.False(currentFramebufferOnly);
        Assert.True(source.TryAcquireNextDrawable(out var d1, out _, out _));
        source.ReleaseDrawable(d1);
        Assert.True(currentFramebufferOnly);
        Assert.Equal([false, true], framebufferOnlyHistory);

        Assert.True(source.TryConsumeCapturedFrame(out var bgra, out var w, out var h));
        Assert.Equal((8, 4), (w, h));
        Assert.Equal((0xAA, 0xBB, 0xCC, 0xFF), (bgra[0], bgra[1], bgra[2], bgra[3]));
        Assert.Null(source.LastCaptureFailureReason);

        // 2. Pinned mode keeps framebufferOnly=false across captures until explicitly unpinned!
        framebufferOnlyHistory.Clear();
        source.SetFramebufferReadbackPinned(true);
        Assert.True(source.IsFramebufferReadbackPinned);
        Assert.False(currentFramebufferOnly);
        source.RequestNextFrameCapture();
        Assert.True(source.TryAcquireNextDrawable(out var d2, out _, out _));
        source.ReleaseDrawable(d2);
        Assert.False(currentFramebufferOnly);
        Assert.Single(framebufferOnlyHistory); // Only the pin toggle; no per-frame flicker!
        Assert.True(source.TryConsumeCapturedFrame(out _, out _, out _));

        source.SetFramebufferReadbackPinned(false);
        Assert.True(currentFramebufferOnly);

        // 3. Failure diagnostic surfaces cleanly and still restores framebufferOnly=true
        simulateFailure = true;
        source.RequestNextFrameCapture();
        Assert.False(currentFramebufferOnly);
        Assert.True(source.TryAcquireNextDrawable(out var d3, out _, out _));
        source.ReleaseDrawable(d3);
        Assert.True(currentFramebufferOnly);
        Assert.False(source.TryConsumeCapturedFrame(out _, out _, out _));
        Assert.Contains("framebufferOnly", source.LastCaptureFailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnixVulkanLoader_SafeCaptureInterception_NeverHooksDestroyFunctions()
    {
        // Static contract: only safe non-[SuppressGCTransition] procs may ever be intercepted
        Assert.True(UnixVulkanLoader.IsSafeInterceptedCaptureProc("vkGetDeviceProcAddr"u8));
        Assert.True(UnixVulkanLoader.IsSafeInterceptedCaptureProc("vkCreateSwapchainKHR"u8));
        Assert.True(UnixVulkanLoader.IsSafeInterceptedCaptureProc("vkQueuePresentKHR"u8));

        // Critical [SuppressGCTransition] teardown functions MUST NEVER be intercepted
        Assert.False(UnixVulkanLoader.IsSafeInterceptedCaptureProc("vkDestroySwapchainKHR"u8));
        Assert.False(UnixVulkanLoader.IsSafeInterceptedCaptureProc("vkDestroySurfaceKHR"u8));
        Assert.False(UnixVulkanLoader.IsSafeInterceptedCaptureProc("vkDestroyDevice"u8));
        Assert.False(UnixVulkanLoader.IsSafeInterceptedCaptureProc("vkDestroyInstance"u8));

        static nint FakeResolver(nint instance, nint namePtr) => 0x123456;

        using var loader = UnixVulkanLoader.FromProcResolver(FakeResolver, "test-unix-vk");

        nint Lookup(string name)
        {
            var ptr = Marshal.StringToCoTaskMemUTF8(name);
            try
            {
                return loader.GetInstanceProcAddr(0x1000, ptr);
            }
            finally
            {
                Marshal.FreeCoTaskMem(ptr);
            }
        }

        // Disabled by default: every proc passes through untouched
        Assert.False(loader.EnableSwapchainCapture);
        Assert.Equal((nint)0x123456, Lookup("vkGetDeviceProcAddr"));
        Assert.Equal((nint)0x123456, Lookup("vkCreateSwapchainKHR"));
        Assert.Equal((nint)0x123456, Lookup("vkQueuePresentKHR"));

        // Enabled: ONLY the 3 safe hooks return wrapper pointers; destroy procs STILL pass through untouched!
        loader.EnableSwapchainCapture = true;
        Assert.NotEqual((nint)0x123456, Lookup("vkGetDeviceProcAddr"));
        Assert.NotEqual((nint)0x123456, Lookup("vkCreateSwapchainKHR"));
        Assert.NotEqual((nint)0x123456, Lookup("vkQueuePresentKHR"));

        Assert.Equal((nint)0x123456, Lookup("vkDestroySwapchainKHR"));
        Assert.Equal((nint)0x123456, Lookup("vkDestroySurfaceKHR"));
        Assert.Equal((nint)0x123456, Lookup("vkDestroyDevice"));
        Assert.Equal((nint)0x123456, Lookup("vkDestroyInstance"));
    }

    [Fact]
    public void ImpellerRenderBackend_LinuxVulkanProviderCapture_SupportsNextFramePresentedFrameAndDetachCleanup()
    {
        using var provider = new FakeVulkanCaptureProvider();
        var runtime = new CaptureAwareFakeRuntime(provider);
        using var backend = new ImpellerRenderBackend(runtime, ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);

        backend.AttachVulkanSurface(provider, 320, 180, scaleFactor: 1f);
        Assert.True(backend.SupportsSurfaceCapture);

        // 1. One-shot RequestNextFrameCapture -> SubmitFrame -> TryConsumeCapturedFrame
        var dl = new DisplayList { ClearColorRgba = 0xFF1299EEu };
        backend.RequestNextFrameCapture();
        backend.SubmitFrame(dl, 320f, 180f, 1f);
        Assert.Equal(1, provider.ArmCount);
        Assert.True(backend.TryConsumeCapturedFrame(out var nextCap));
        Assert.True(nextCap.Succeeded);
        Assert.Equal((320, 180), (nextCap.Frame.Width, nextCap.Frame.Height));
        Assert.True(nextCap.Frame.TryGetPixelRgba(10, 10, out var r, out var g, out var b, out var a));
        Assert.Equal((0x12, 0x99, 0xEE, 0xFF), (r, g, b, a));

        // 2. Synchronous TryCapturePresentedFrame re-presents & captures exact pixels
        runtime.NextPresentR = 0x44;
        runtime.NextPresentG = 0xCC;
        runtime.NextPresentB = 0x22;
        Assert.True(backend.TryCapturePresentedFrame(out var syncCap));
        Assert.True(syncCap.Succeeded);
        Assert.True(syncCap.Frame.TryGetPixelRgba(5, 5, out r, out g, out b, out a));
        Assert.Equal((0x44, 0xCC, 0x22, 0xFF), (r, g, b, a));

        // 3. DetachSurfaceKeepContext cleanly invokes ForgetSurface (no [SuppressGCTransition] hook needed!)
        backend.DetachSurfaceKeepContext();
        Assert.Equal(1, provider.ForgetCount);
        Assert.NotEqual(0UL, provider.LastForgottenSurface);
        Assert.False(backend.SupportsSurfaceCapture);
    }

    [Fact]
    public void LinuxWaylandWindow_AlphaModifierProtocolDescriptorsAndEncoding_MatchWaylandStagingSpec()
    {
        Assert.Equal("wp_alpha_modifier_v1", LinuxWaylandWindow.WpAlphaModifierInterfaceName);
        Assert.Equal("wp_alpha_modifier_surface_v1", LinuxWaylandWindow.WpAlphaModifierSurfaceInterfaceName);
        Assert.Equal(0u, LinuxWaylandWindow.WpAlphaModifierDestroyOpcode);
        Assert.Equal(1u, LinuxWaylandWindow.WpAlphaModifierGetSurfaceOpcode);
        Assert.Equal(0u, LinuxWaylandWindow.WpAlphaModifierSurfaceDestroyOpcode);
        Assert.Equal(1u, LinuxWaylandWindow.WpAlphaModifierSurfaceSetMultiplierOpcode);

        // Verify exact unmanaged wl_interface descriptors matching alpha-modifier-v1.xml
        var desc = LinuxWaylandWindow.InspectAlphaModifierDescriptorsForTest();
        Assert.Equal("wp_alpha_modifier_v1", desc.ManagerName);
        Assert.Equal(2, desc.ManagerMethods);
        Assert.Equal(0, desc.ManagerEvents);
        Assert.Equal("no", desc.GetSurfaceSig);

        Assert.Equal("wp_alpha_modifier_surface_v1", desc.SurfaceName);
        Assert.Equal(2, desc.SurfaceMethods);
        Assert.Equal(0, desc.SurfaceEvents);
        Assert.Equal("u", desc.SetMultiplierSig);

        // Verify 32-bit unsigned fixed-point alpha multiplier encoding
        Assert.Equal(0u, WindowOpacityMath.ToWaylandAlphaMultiplier(0f));
        Assert.Equal(uint.MaxValue, WindowOpacityMath.ToWaylandAlphaMultiplier(1f));
        Assert.Equal(uint.MaxValue, WindowOpacityMath.ToWaylandAlphaMultiplier(float.NaN));
        Assert.Equal(WindowOpacityMath.ToX11Cardinal(0.6f), WindowOpacityMath.ToWaylandAlphaMultiplier(0.6f));
    }
}
