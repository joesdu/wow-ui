using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Avalonia.NImpeller;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Demo.Mobile;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using WowUI.Platform.Mobile.Ios;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Deterministic cross-platform unit tests for M9-03 (Android SurfaceView + Vulkan/GLES + Surface Lifecycle)
/// and M9-04 (iOS UIView/CAMetalLayer + Metal + static impeller.framework + CADisplayLink + SafeArea).
/// All tests execute deterministically without mobile workloads, emulators, or real-time sleeps.
/// </summary>
public sealed class MobilePlatformTests
{
    private sealed class FakeTimeProvider : TimeProvider
    {
        private long _timestampTicks = 1_000_000;

        public override long TimestampFrequency => 1_000_000; // 1 tick == 1 microsecond
        public override long GetTimestamp() => _timestampTicks;

        public void AdvanceMilliseconds(double ms)
            => _timestampTicks += (long)(ms * 1000.0);
    }

    private sealed class FakeAndroidNativeDriver : IAndroidNativeDriver
    {
        private nint _nextHandle = 0x5000;
        private int _currentEglThreadId;
        private int _eglMakeCurrentCount;
        private int _eglReleaseCurrentCount;
        private int _eglSwapCount;

        public bool IsVulkanAvailable { get; set; } = true;
        public bool IsOpenGlesAvailable { get; set; } = true;
        public bool ThrowOnVulkanSurfaceCreate { get; set; }
        public bool FailCreateEglWindowSurface { get; set; }
        public bool EnforceStrictEglThreadOwnership { get; set; }

        public int AcquiredWindows { get; private set; }
        public int ReleasedWindows { get; private set; }
        public int LiveWindowRefCount => AcquiredWindows - ReleasedWindows;
        public int VulkanSurfaceCreations { get; private set; }
        public int EglContextCreations { get; private set; }
        public int EglContextDestructions { get; private set; }
        public int EglSurfaceCreations { get; private set; }
        public int EglSurfaceDestructions { get; private set; }
        public int LiveEglSurfaceCount => EglSurfaceCreations - EglSurfaceDestructions;
        public int EglSwapCount => Volatile.Read(ref _eglSwapCount);
        public int EglMakeCurrentCount => Volatile.Read(ref _eglMakeCurrentCount);
        public int EglReleaseCurrentCount => Volatile.Read(ref _eglReleaseCurrentCount);
        public int CurrentEglThreadId => Volatile.Read(ref _currentEglThreadId);

        public void AcquireNativeWindow(nint nativeWindow) => AcquiredWindows++;
        public void ReleaseNativeWindow(nint nativeWindow) => ReleasedWindows++;

        public nint GetVulkanInstanceProcAddr(nint vkInstance, nint procNameUtf8) => 0x7777;

        public nint CreateAndroidVulkanSurface(nint vkInstance, nint nativeWindow)
        {
            if (ThrowOnVulkanSurfaceCreate)
            {
                throw new InvalidOperationException("Simulated vkCreateAndroidSurfaceKHR failure.");
            }

            VulkanSurfaceCreations++;
            return ++_nextHandle;
        }

        public void DestroyVulkanSurface(nint vkInstance, nint vkSurface) { }

        public bool InitializeEglContext(out nint display, out nint config, out nint context)
        {
            if (!IsOpenGlesAvailable)
            {
                display = 0;
                config = 0;
                context = 0;
                return false;
            }

            EglContextCreations++;
            display = 0xE100;
            config = 0xE200;
            context = 0xE300;
            return true;
        }

        public nint CreateEglWindowSurface(nint display, nint config, nint nativeWindow)
        {
            if (FailCreateEglWindowSurface)
            {
                return AndroidEglConstants.EglNoSurface;
            }

            EglSurfaceCreations++;
            return ++_nextHandle;
        }

        public void DestroyEglWindowSurface(nint display, nint surface)
        {
            Volatile.Write(ref _currentEglThreadId, 0);
            EglSurfaceDestructions++;
        }

        public void DestroyEglContext(nint display, nint context)
        {
            Volatile.Write(ref _currentEglThreadId, 0);
            EglContextDestructions++;
        }

        public bool MakeEglCurrent(nint display, nint surface, nint context)
        {
            if (display == 0 || surface == 0 || context == 0)
            {
                return false;
            }

            var tid = Environment.CurrentManagedThreadId;
            if (EnforceStrictEglThreadOwnership)
            {
                var owner = Volatile.Read(ref _currentEglThreadId);
                if (owner != 0 && owner != tid)
                {
                    // Simulates EGL_BAD_ACCESS when another thread still holds the EGLContext current.
                    return false;
                }
            }

            Volatile.Write(ref _currentEglThreadId, tid);
            Interlocked.Increment(ref _eglMakeCurrentCount);
            return true;
        }

        public void ReleaseEglCurrent(nint display)
        {
            Volatile.Write(ref _currentEglThreadId, 0);
            Interlocked.Increment(ref _eglReleaseCurrentCount);
        }

        public bool SwapEglBuffers(nint display, nint surface)
        {
            Interlocked.Increment(ref _eglSwapCount);
            return true;
        }

        public nint GetEglProcAddress(string procName) => 0x8888;
    }

    private sealed class FakeIosMetalLayerDriver : IIosMetalLayerDriver
    {
        private long _nextDrawable = 0x9000;
        private int _configureCalls;
        private int _resizeCalls;
        private int _acquiredDrawables;
        private int _releasedDrawables;
        private int _expectedUiThreadId;
        private int _nonUiLayerMutationCount;

        public int ConfigureCalls => Volatile.Read(ref _configureCalls);
        public int ResizeCalls => Volatile.Read(ref _resizeCalls);
        public int LastWidth { get; private set; }
        public int LastHeight { get; private set; }
        public float LastScale { get; private set; }
        public int AcquiredDrawables => Volatile.Read(ref _acquiredDrawables);
        public int ReleasedDrawables => Volatile.Read(ref _releasedDrawables);
        public int NonUiLayerMutationCount => Volatile.Read(ref _nonUiLayerMutationCount);
        public bool ReturnNullDrawable { get; set; }

        public void SetExpectedUiThreadId(int threadId) => Volatile.Write(ref _expectedUiThreadId, threadId);

        public void ConfigureMetalLayer(nint metalLayerHandle, int physicalWidth, int physicalHeight, float scaleFactor)
        {
            var expected = Volatile.Read(ref _expectedUiThreadId);
            if (expected != 0 && Environment.CurrentManagedThreadId != expected)
            {
                Interlocked.Increment(ref _nonUiLayerMutationCount);
            }

            Interlocked.Increment(ref _configureCalls);
            LastWidth = physicalWidth;
            LastHeight = physicalHeight;
            LastScale = scaleFactor;
        }

        public void ResizeMetalLayer(nint metalLayerHandle, int physicalWidth, int physicalHeight, float scaleFactor)
        {
            var expected = Volatile.Read(ref _expectedUiThreadId);
            if (expected != 0 && Environment.CurrentManagedThreadId != expected)
            {
                Interlocked.Increment(ref _nonUiLayerMutationCount);
            }

            Interlocked.Increment(ref _resizeCalls);
            LastWidth = physicalWidth;
            LastHeight = physicalHeight;
            LastScale = scaleFactor;
        }

        public nint AcquireNextDrawable(nint metalLayerHandle)
        {
            if (ReturnNullDrawable)
            {
                return 0;
            }

            Interlocked.Increment(ref _acquiredDrawables);
            return unchecked((nint)Interlocked.Increment(ref _nextDrawable));
        }

        public void ReleaseDrawable(nint metalDrawable) => Interlocked.Increment(ref _releasedDrawables);
    }

    private sealed class FailingVulkanBackendBridge : IAndroidSurfaceBackendBridge
    {
        public bool IsContextInitialized { get; private set; }
        public bool IsSurfaceAttached { get; private set; }
        public int ContextCreationCount { get; private set; }
        public int SwapchainAttachCount { get; private set; }
        public int SurfaceDetachCount { get; private set; }
        public int SwapchainReattachCount { get; private set; }
        public AndroidGraphicsBackendKind AttachedBackendKind { get; private set; }

        public void AttachVulkan(IRenderBackend backend, AndroidVulkanSurfaceProvider provider, int physicalWidth, int physicalHeight, float scaleFactor, bool enableValidation)
            => throw new InvalidOperationException("Simulated Vulkan driver init error.");

        public void ReattachVulkan(IRenderBackend backend, AndroidVulkanSurfaceProvider provider, int physicalWidth, int physicalHeight, float scaleFactor)
            => throw new InvalidOperationException("Simulated Vulkan reattach error.");

        public void AttachOpenGles(IRenderBackend backend, AndroidOpenGlesSurfaceProvider provider, int physicalWidth, int physicalHeight, float scaleFactor)
        {
            IsContextInitialized = true;
            IsSurfaceAttached = true;
            ContextCreationCount++;
            SwapchainAttachCount++;
            AttachedBackendKind = AndroidGraphicsBackendKind.OpenGles3;
            backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);
        }

        public void DetachSurfaceKeepContext(IRenderBackend backend)
        {
            IsSurfaceAttached = false;
            SurfaceDetachCount++;
        }

        public void OnSurfaceChanged(IRenderBackend backend, int physicalWidth, int physicalHeight, float scaleFactor)
            => backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);

        public void Dispose() { }
    }

    private static string FindRepoRoot() => LocateRepositoryRoot();

    private static string LocateRepositoryRoot()
    {
        string[] probeRoots = [AppContext.BaseDirectory, Directory.GetCurrentDirectory()];
        for (var i = 0; i < probeRoots.Length; i++)
        {
            var dir = new DirectoryInfo(probeRoots[i]);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        throw new InvalidOperationException("Could not locate WowUI.slnx above AppContext.BaseDirectory or working directory.");
    }

    private sealed class FakeIosTextInputResponderAdapter : IIosTextInputResponderAdapter
    {
        public int BecomeCount { get; private set; }
        public int ResignCount { get; private set; }
        public int CaretNotifyCount { get; private set; }
        public IosCgRect LastCaretRect { get; private set; }

        public void BecomeFirstResponder() => BecomeCount++;
        public void ResignFirstResponder() => ResignCount++;

        public void NotifyCaretRectChanged(IosCgRect caretRect)
        {
            CaretNotifyCount++;
            LastCaretRect = caretRect;
        }
    }

    private sealed class FailingIosBackendBridge : IIosSurfaceBackendBridge
    {
        public bool IsMetalAttached { get; private set; }
        public int MetalAttachCount { get; private set; }
        public int SurfaceDetachCount { get; private set; }
        public IosMetalDrawableSource? CapturedDrawableSource { get; private set; }

        public void AttachMetal(
            IRenderBackend backend,
            IosMetalDrawableSource drawableSource,
            int physicalWidth,
            int physicalHeight,
            float scaleFactor)
        {
            CapturedDrawableSource = drawableSource;
            throw new InvalidOperationException("Simulated Metal surface attach failure.");
        }

        public void DetachSurfaceKeepContext(IRenderBackend backend)
        {
            IsMetalAttached = false;
            SurfaceDetachCount++;
        }

        public void OnSurfaceChanged(IRenderBackend backend, int physicalWidth, int physicalHeight, float scaleFactor)
            => backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);

        public void Dispose() { }
    }

    private sealed class StubMobilePermissionService : IMobilePermissionService
    {
        public bool IsNativeRuntime => true;
        public string RuntimeLabel => "Stub Native Runtime";

        public MobilePermissionStatus CheckStatus(MobilePermissionKind permission)
            => MobilePermissionStatus.Granted;

        public void RequestPermission(MobilePermissionKind permission, Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
            => onCompleted(permission, MobilePermissionStatus.Granted);

        public bool OpenAppSettings() => true;
    }

    private sealed class IosImeInputRoot : WowComponent
    {
        public int EnterPressCount { get; private set; }
        public AdmInput Input { get; }

        public IosImeInputRoot()
        {
            Input = new AdmInput
            {
                Placeholder = "Type on iOS...",
                OnEnterPress = () => EnterPressCount++
            };
        }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "ios-ime-root");
            StyleResolver.SetInlineStyle(ctx.Arena, root, new StyleDeclaration
            {
                Width = 320f,
                Height = 120f
            });
            ctx.MountChild(Input, root, ref disposables);
            return root;
        }
    }

    private sealed class TallScrollableRoot : WowComponent
    {
        public NodeId ScrollNode { get; private set; } = NodeId.None;
        public NodeId ContentNode { get; private set; } = NodeId.None;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var scroll = ctx.CreateElement(ElementTag.ScrollView, "fling-scroll-viewport");
            StyleResolver.SetInlineStyle(ctx.Arena, scroll, new StyleDeclaration
            {
                Width = 400f,
                Height = 300f
            });
            LayoutStyleTable.Edit(ctx.Arena, scroll).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);

            var content = ctx.CreateElement(ElementTag.Div, "fling-scroll-content");
            StyleResolver.SetInlineStyle(ctx.Arena, content, new StyleDeclaration
            {
                Width = 400f,
                Height = 1200f,
                Background = ColorRgba.FromHex("#FFFFFF")
            });
            ref var contentExt = ref LayoutStyleTable.Edit(ctx.Arena, content);
            contentExt.HasFlexShrink = true;
            contentExt.FlexShrink = 0f;

            ctx.AttachChild(scroll, content);
            ScrollNode = scroll;
            ContentNode = content;
            return scroll;
        }
    }

    private sealed class FakeAndroidClipboardAdapter : IAndroidClipboardAdapter
    {
        private string? _text;

        public int GetCalls { get; private set; }
        public int SetCalls { get; private set; }
        public int ClearCalls { get; private set; }

        public bool TryGetPrimaryPlainText(out string text)
        {
            GetCalls++;
            if (_text is null)
            {
                text = string.Empty;
                return false;
            }

            text = _text;
            return true;
        }

        public bool SetPrimaryPlainText(string text)
        {
            SetCalls++;
            _text = text;
            return true;
        }

        public bool ClearPrimaryClip()
        {
            ClearCalls++;
            _text = null;
            return true;
        }
    }

    private sealed class StubMobileDeviceFeatureService : IMobileDeviceFeatureService
    {
        public bool IsNativeRuntime => true;
        public bool IsAudioPlaying { get; private set; }
        public int DisposeCalls { get; private set; }
        public MobileLauncherIconPreset ActiveIcon { get; private set; } = MobileLauncherIconPreset.Blue;

        public event Action<MobileBackgroundServiceSnapshot>? BackgroundServiceChanged { add { } remove { } }
        public event Action<bool, string>? AudioStateChanged { add { } remove { } }
        public event Action<MobileCameraCaptureResult>? CameraCaptureCompleted { add { } remove { } }

        public string SendNotification(string title, string body, bool urgent, int? badgeCount = null) => $"Stub:{title}";
        public void ClearNotifications() { }
        public MobileBackgroundServiceSnapshot GetBackgroundServiceSnapshot() => new(false, 0, "Stub");
        public string StartBackgroundService() => "StubStarted";
        public string StopBackgroundService() => "StubStopped";
        public string StartAudio(MobileAudioPreset preset, float volume01)
        {
            IsAudioPlaying = true;
            return $"StubAudio:{preset}";
        }
        public string StopAudio()
        {
            IsAudioPlaying = false;
            return "StubStopped";
        }
        public void SetAudioVolume(float volume01) { }
        public string GetCameraHardwareSummary() => "StubCamera";
        public string LaunchCameraCapture() => "StubCapture";
        public MobileLauncherIconPreset GetActiveLauncherIcon() => ActiveIcon;
        public string SwitchLauncherIcon(MobileLauncherIconPreset preset)
        {
            ActiveIcon = preset;
            return $"StubIcon:{preset}";
        }
        public void Dispose() => DisposeCalls++;
    }

    // =========================================================================
    // 1. Native Struct Layout & ABI Contracts (Android Vulkan + iOS ObjC/CG)
    // =========================================================================

    [Fact]
    public void NativeStructLayouts_MatchVulkanAndroidAndIosCoreGraphicsAbi()
    {
        Assert.Equal(1000008000u, VkAndroidSurfaceCreateInfoKHR.StructureType);
        var vkInfo = UnixVulkanLoader.BuildAndroidCreateInfo(0x1234);
        Assert.Equal(VkAndroidSurfaceCreateInfoKHR.StructureType, vkInfo.sType);
        Assert.Equal((nint)0, vkInfo.pNext);
        Assert.Equal(0u, vkInfo.flags);
        Assert.Equal((nint)0x1234, vkInfo.window);

        var expectedVkSize = nint.Size == 8 ? 32 : 16;
        Assert.Equal(expectedVkSize, Unsafe.SizeOf<VkAndroidSurfaceCreateInfoKHR>());
        Assert.Equal(0, Marshal.OffsetOf<VkAndroidSurfaceCreateInfoKHR>(nameof(VkAndroidSurfaceCreateInfoKHR.sType)).ToInt32());
        Assert.Equal(nint.Size, Marshal.OffsetOf<VkAndroidSurfaceCreateInfoKHR>(nameof(VkAndroidSurfaceCreateInfoKHR.pNext)).ToInt32());
        Assert.Equal(nint.Size * 2, Marshal.OffsetOf<VkAndroidSurfaceCreateInfoKHR>(nameof(VkAndroidSurfaceCreateInfoKHR.flags)).ToInt32());
        Assert.Equal(nint.Size * 3, Marshal.OffsetOf<VkAndroidSurfaceCreateInfoKHR>(nameof(VkAndroidSurfaceCreateInfoKHR.window)).ToInt32());

        // iOS 64-bit CoreGraphics / UIKit / QuartzCore blittable structs
        Assert.Equal(16, Unsafe.SizeOf<IosCgPoint>());
        Assert.Equal(16, Unsafe.SizeOf<IosCgSize>());
        Assert.Equal(32, Unsafe.SizeOf<IosCgRect>());
        Assert.Equal(32, Unsafe.SizeOf<IosUiEdgeInsets>());
        Assert.Equal(12, Unsafe.SizeOf<IosCaFrameRateRange>());
    }

    // =========================================================================
    // 2. Android Surface Lifecycle: Multi-Cycle 0-Leak + Preserved Signal State
    // =========================================================================

    [Fact]
    public void AndroidSurfaceHost_MultiCycleDestroyRecreate_ZeroLeaksAndPreservesContextAndSignals()
    {
        var driver = new FakeAndroidNativeDriver { IsVulkanAvailable = true };
        var clock = new FakeTimeProvider();
        using var host = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            NativeDriver = driver,
            TimeProvider = clock,
            RefreshRateHz = 120f,
            RenderBackendFactory = ImpellerRenderBackendFactory.Default
        });
        using var backend = host.CreateRenderBackend();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var counter = new Signal<int>(42);
        var stateTransitions = new List<SurfaceState>();
        host.SurfaceStateChanged += stateTransitions.Add;

        host.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);

        for (var cycle = 1; cycle <= 5; cycle++)
        {
            var handle = (nint)(0xA000 + cycle);
            host.OnSurfaceCreated(handle, physicalWidth: 1080, physicalHeight: 2400, scaleFactor: 3f);
            Assert.Equal(SurfaceState.Active, host.SurfaceState);
            Assert.Equal(AndroidGraphicsBackendKind.Vulkan, host.ActiveBackendKind);
            Assert.Equal(1, host.LiveNativeWindowLeaseCount);
            Assert.Equal(1, driver.LiveWindowRefCount);
            Assert.Equal(360f, host.CurrentMetrics.LogicalWidth, precision: 2);
            Assert.Equal(800f, host.CurrentMetrics.LogicalHeight, precision: 2);

            // Resize / orientation change
            host.OnSurfaceChanged(physicalWidth: 2400, physicalHeight: 1080, scaleFactor: 3f);
            Assert.Equal(800f, host.CurrentMetrics.LogicalWidth, precision: 2);
            Assert.Equal(360f, host.CurrentMetrics.LogicalHeight, precision: 2);

            // Mutate retained reactive state while active
            counter.Value += 10;

            // Simulate backgrounding / lock screen -> SurfaceDestroyed
            host.OnSurfaceDestroyed();
            Assert.Equal(SurfaceState.Lost, host.SurfaceState);
            Assert.Equal((nint)0, host.NativeWindowHandle);
            Assert.Equal(0, host.LiveNativeWindowLeaseCount);
            Assert.Equal(0, driver.LiveWindowRefCount);
            Assert.True(host.Choreographer.IsPaused);

            // Background VSync ticks must be suppressed completely
            var backgroundExecuted = host.Choreographer.OnVsyncTick();
            Assert.Equal(0, backgroundExecuted);
            Assert.Equal(cycle, host.Choreographer.SuppressedTickCount);

            // NodeArena & Signal state remain 100% preserved across surface loss
            Assert.True(arena.IsAlive(root));
            Assert.Equal(42 + (cycle * 10), counter.Value);
        }

        // GPU context created once, swapchain detached 5 times, reattached 4 times without recreating context
        Assert.Equal(1, host.BackendBridge.ContextCreationCount);
        Assert.Equal(5, host.BackendBridge.SurfaceDetachCount);
        Assert.Equal(4, host.BackendBridge.SwapchainReattachCount);
        Assert.Equal(5, host.SurfaceCreationCount);
        Assert.Equal(4, host.SurfaceRecreationCount);
        Assert.Equal(5, host.SurfaceDestructionCount);
        Assert.Equal(0, driver.LiveWindowRefCount);
        Assert.True(stateTransitions.Count >= 10);
    }

    // =========================================================================
    // 3. Android Vulkan -> OpenGL ES 3.0 Automatic Fallback
    // =========================================================================

    [Fact]
    public void AndroidSurfaceHost_FallsBackToOpenGles3_WhenVulkanUnavailableOrPreferredOrAttachFails()
    {
        // Case A: Vulkan unavailable -> automatic fallback to OpenGL ES 3.0
        var noVkDriver = new FakeAndroidNativeDriver { IsVulkanAvailable = false, IsOpenGlesAvailable = true };
        using (var host = new AndroidSurfaceHost(new AndroidSurfaceHostOptions { NativeDriver = noVkDriver }))
        using (var backend = host.CreateRenderBackend())
        {
            host.OnSurfaceCreated(0xB001, 1080, 1920, 3f);
            Assert.Equal(AndroidGraphicsBackendKind.OpenGles3, host.ActiveBackendKind);
            Assert.Contains("libvulkan.so unavailable", host.FallbackReason ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal(1, noVkDriver.EglContextCreations);
            Assert.Equal(1, noVkDriver.LiveEglSurfaceCount);

            // Destroy + recreate must keep EGLContext alive and replace only EGLSurface
            host.OnSurfaceDestroyed();
            Assert.Equal(0, noVkDriver.LiveEglSurfaceCount);
            Assert.Equal(0, noVkDriver.EglContextDestructions);

            host.OnSurfaceCreated(0xB002, 1080, 1920, 3f);
            Assert.Equal(1, noVkDriver.EglContextCreations);
            Assert.Equal(1, noVkDriver.LiveEglSurfaceCount);
        }

        Assert.Equal(0, noVkDriver.LiveEglSurfaceCount);
        Assert.Equal(1, noVkDriver.EglContextDestructions);
        Assert.Equal(0, noVkDriver.LiveWindowRefCount);

        // Case B: PreferOpenGles = true even when Vulkan is available
        var vkAvailableDriver = new FakeAndroidNativeDriver { IsVulkanAvailable = true, IsOpenGlesAvailable = true };
        using (var host = new AndroidSurfaceHost(new AndroidSurfaceHostOptions { PreferOpenGles = true, NativeDriver = vkAvailableDriver }))
        using (var backend = host.CreateRenderBackend())
        {
            host.OnSurfaceCreated(0xB003, 720, 1280, 2f);
            Assert.Equal(AndroidGraphicsBackendKind.OpenGles3, host.ActiveBackendKind);
            Assert.Contains("PreferOpenGles", host.FallbackReason ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal(0, vkAvailableDriver.VulkanSurfaceCreations);
            Assert.Equal(1, vkAvailableDriver.EglContextCreations);
        }

        // Case C: Vulkan attach throws -> graceful fallback to OpenGL ES 3.0 with 0 leaked leases
        var failingBridge = new FailingVulkanBackendBridge();
        var fallbackDriver = new FakeAndroidNativeDriver { IsVulkanAvailable = true, IsOpenGlesAvailable = true };
        using (var host = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            NativeDriver = fallbackDriver,
            BackendBridge = failingBridge
        }))
        using (var backend = host.CreateRenderBackend())
        {
            host.OnSurfaceCreated(0xB004, 1080, 2340, 3f);
            Assert.Equal(AndroidGraphicsBackendKind.OpenGles3, host.ActiveBackendKind);
            Assert.Contains("Vulkan attach failed", host.FallbackReason ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal(1, fallbackDriver.EglContextCreations);
        }

        Assert.Equal(0, fallbackDriver.LiveWindowRefCount);
    }

    // =========================================================================
    // 4. Choreographer & CADisplayLink Background Pause / Resume
    // =========================================================================

    [Fact]
    public void ChoreographerAndDisplayLink_PauseAutomaticallyInBackgroundAndResumeCleanly()
    {
        var clock = new FakeTimeProvider();

        // Android Choreographer
        using var choreographer = new AndroidChoreographerPacer(refreshRateHz: 90f, timeProvider: clock);
        var androidFrames = 0;
        choreographer.UpdateLifecycleState(MobileAppLifecycleState.Resumed);
        choreographer.UpdateSurfaceState(SurfaceState.Active);
        Assert.False(choreographer.IsPaused);

        choreographer.RequestNextFrame(() => androidFrames++);
        Assert.Equal(1, choreographer.OnVsyncTick());
        Assert.Equal(1, androidFrames);

        // Background pause -> zero wasted frames
        choreographer.UpdateLifecycleState(MobileAppLifecycleState.Paused);
        Assert.True(choreographer.IsPaused);
        choreographer.RequestNextFrame(() => androidFrames++);
        Assert.Equal(0, choreographer.OnVsyncTick());
        Assert.Equal(0, choreographer.OnVsyncTick());
        Assert.Equal(1, androidFrames);
        Assert.Equal(2, choreographer.SuppressedTickCount);

        // Resume delivers queued callback
        choreographer.UpdateLifecycleState(MobileAppLifecycleState.Resumed);
        Assert.False(choreographer.IsPaused);
        clock.AdvanceMilliseconds(11.1);
        Assert.Equal(1, choreographer.OnVsyncTick());
        Assert.Equal(2, androidFrames);

        // iOS CADisplayLink 120Hz ProMotion
        using var displayLink = new IosDisplayLinkPacer(enableProMotion: true, timeProvider: clock);
        Assert.True(displayLink.IsProMotionEnabled);
        Assert.Equal(120f, displayLink.PreferredFrameRateHz);
        Assert.InRange(displayLink.TargetFrameIntervalMs, 8.3, 8.4);

        var iosFrames = 0;
        displayLink.UpdateLifecycleState(MobileAppLifecycleState.Resumed);
        displayLink.UpdateSurfaceState(SurfaceState.Active);
        displayLink.RequestNextFrame(() => iosFrames++);
        Assert.Equal(1, displayLink.OnDisplayLinkTick(timestampSeconds: 1.0, targetTimestampSeconds: 1.008333));
        Assert.Equal(1, iosFrames);

        // Background stop suppresses all ticks
        displayLink.UpdateLifecycleState(MobileAppLifecycleState.Stopped);
        Assert.True(displayLink.IsPaused);
        displayLink.RequestNextFrame(() => iosFrames++);
        Assert.Equal(0, displayLink.OnDisplayLinkTick());
        Assert.Equal(1, iosFrames);
        Assert.Equal(1, displayLink.SuppressedTickCount);

        // Switch to 60Hz and resume
        displayLink.SetPreferredFrameRateRange(30f, 60f, 60f);
        Assert.False(displayLink.IsProMotionEnabled);
        displayLink.UpdateLifecycleState(MobileAppLifecycleState.Resumed);
        Assert.Equal(1, displayLink.OnDisplayLinkTick(timestampSeconds: 2.0));
        Assert.Equal(2, iosFrames);
    }

    // =========================================================================
    // 5. TouchInputRouter: Tap, DoubleTap, Drag/Scroll/Fling, Pinch, Cancel
    // =========================================================================

    [Fact]
    public void TouchInputRouter_HandlesTapDoubleTapScrollFlingPinchAndCancellation()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var button = arena.CreateNode(ElementTag.Button, "Btn");
        arena.AppendChild(root, button);

        arena.GetBoxModel(root).BorderBox = new LayoutRect(0, 0, 400, 800);
        arena.GetBoxModel(button).BorderBox = new LayoutRect(20, 40, 200, 60);

        var events = new List<EventKind>();
        var clickCount = 0;
        var doubleClickCount = 0;
        var scrollEvents = new List<MouseWheelEvent>();
        var impulses = new List<TouchScrollImpulse>();
        var pinches = new List<PinchGestureDelta>();
        var cancelNotifies = 0;

        arena.AddEventListener(button, EventKind.PointerDown, e => events.Add(e.Kind));
        arena.AddEventListener(button, EventKind.PointerMove, e => events.Add(e.Kind));
        arena.AddEventListener(button, EventKind.PointerUp, e => events.Add(e.Kind));
        arena.AddEventListener(button, EventKind.PointerCancel, e => events.Add(e.Kind));
        arena.AddEventListener(button, EventKind.Click, _ => clickCount++);
        arena.AddEventListener(button, EventKind.DoubleClick, _ => doubleClickCount++);
        arena.AddEventListener(root, EventKind.Scroll, e => events.Add(e.Kind));

        var router = new TouchInputRouter(arena, root);
        router.ScrollWheelGenerated += scrollEvents.Add;
        router.ScrollImpulseGenerated += impulses.Add;
        router.PinchZoomChanged += pinches.Add;
        router.GestureCancelled += () => cancelNotifies++;

        // 1. Single tap -> PointerDown, PointerUp, Click + Active flag cleared
        router.ProcessTouch(new TouchPoint(1, 50f, 60f, 1f, TouchPhase.Began), timestampMs: 100);
        Assert.True((arena.GetState(button) & ElementStateFlags.Active) != 0);
        router.ProcessTouch(new TouchPoint(1, 52f, 61f, 1f, TouchPhase.Ended), timestampMs: 140);
        Assert.True((arena.GetState(button) & ElementStateFlags.Active) == 0);
        Assert.Equal(1, clickCount);
        Assert.Equal(0, doubleClickCount);

        // 2. Second quick tap -> DoubleClick
        router.ProcessTouch(new TouchPoint(1, 51f, 60f, 1f, TouchPhase.Began), timestampMs: 220);
        router.ProcessTouch(new TouchPoint(1, 51f, 60f, 1f, TouchPhase.Ended), timestampMs: 260);
        Assert.Equal(2, clickCount);
        Assert.Equal(1, doubleClickCount);

        // 3. Vertical pan drag beyond slop -> MouseWheelEvent + EventKind.Scroll + fling (no spurious click!)
        router.ProcessTouch(new TouchPoint(2, 100f, 300f, 1f, TouchPhase.Began), timestampMs: 1000);
        router.ProcessTouch(new TouchPoint(2, 100f, 260f, 1f, TouchPhase.Moved), timestampMs: 1020);
        router.ProcessTouch(new TouchPoint(2, 100f, 210f, 1f, TouchPhase.Moved), timestampMs: 1040);
        router.ProcessTouch(new TouchPoint(2, 100f, 210f, 1f, TouchPhase.Ended), timestampMs: 1050);

        Assert.Equal(2, clickCount); // drag did NOT trigger click
        Assert.Equal(2, scrollEvents.Count);
        Assert.Equal(-40f, scrollEvents[0].DeltaY, precision: 2);
        Assert.False(scrollEvents[0].IsHorizontal);
        Assert.Contains(events, k => k == EventKind.Scroll);
        Assert.Contains(impulses, imp => imp.IsFling && MathF.Abs(imp.VelocityY) > 1000f);

        // 4. Two-finger pinch-zoom out (scale > 1) and back in (scale < 1)
        router.ProcessTouches(
        [
            new TouchPoint(10, 150f, 400f, 1f, TouchPhase.Began),
            new TouchPoint(11, 250f, 400f, 1f, TouchPhase.Began)
        ], timestampMs: 2000);
        Assert.Equal(TouchGestureState.Pinching, router.GestureState);

        router.ProcessTouches(
        [
            new TouchPoint(10, 100f, 400f, 1f, TouchPhase.Moved),
            new TouchPoint(11, 300f, 400f, 1f, TouchPhase.Moved)
        ], timestampMs: 2016);

        Assert.NotEmpty(pinches);
        var lastPinch = pinches[^1];
        Assert.Equal(200f, lastPinch.CenterX, precision: 1);
        Assert.Equal(400f, lastPinch.CenterY, precision: 1);
        Assert.Equal(2.0f, lastPinch.CumulativeScale, precision: 2);

        // 5. SurfaceDestroyed automatically cancels all active pointers
        using var androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions { NativeDriver = new FakeAndroidNativeDriver() });
        androidHost.AttachTouchRouter(router);
        androidHost.OnSurfaceCreated(0xC001, 1200, 2400, 3f);
        androidHost.OnSurfaceDestroyed();

        Assert.Equal(0, router.ActiveTouchCount);
        Assert.Equal(TouchGestureState.Idle, router.GestureState);
        Assert.True(cancelNotifies >= 1);
        Assert.True(router.CancelledTouchCount >= 2);

        // 6. Explicit TouchPhase.Cancelled clears Active flag and dispatches PointerCancel
        router.ProcessTouch(new TouchPoint(20, 50f, 60f, 1f, TouchPhase.Began), timestampMs: 3000);
        Assert.True((arena.GetState(button) & ElementStateFlags.Active) != 0);
        router.ProcessTouch(new TouchPoint(20, 50f, 60f, 1f, TouchPhase.Cancelled), timestampMs: 3020);
        Assert.True((arena.GetState(button) & ElementStateFlags.Active) == 0);
        Assert.Contains(events, k => k == EventKind.PointerCancel);
    }

    // =========================================================================
    // 6. iOS CAMetalLayer 3x Retina + SafeArea + Virtual Keyboard Insets
    // =========================================================================

    [Fact]
    public void IosSurfaceHost_RetinaScaleSafeAreaKeyboardAndBackgroundMetalSuspension_WorkCleanly()
    {
        var metalDriver = new FakeIosMetalLayerDriver();
        using var host = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            InitialLogicalWidth = 390f,
            InitialLogicalHeight = 844f,
            InitialScaleFactor = 2f,
            InitialSafeArea = IosSafeAreaObserver.DynamicIslandPortrait,
            MetalLayerDriver = metalDriver
        });
        using var backend = host.CreateRenderBackend();

        host.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        host.AttachMetalView(uiViewHandle: 0xD001, caMetalLayerHandle: 0xD002, logicalWidth: 390f, logicalHeight: 844f, contentScaleFactor: 2f);

        Assert.Equal(SurfaceState.Active, host.SurfaceState);
        Assert.Equal(780, host.PhysicalWidth);
        Assert.Equal(1688, host.PhysicalHeight);
        Assert.Equal(2f, host.CurrentMetrics.ScaleFactor);
        Assert.Equal(1, metalDriver.ConfigureCalls);

        // Upgrade Retina contentScaleFactor 2x -> 3x (1170x2532)
        host.OnRetinaScaleChanged(3f);
        Assert.Equal(3f, host.CurrentMetrics.ScaleFactor);
        Assert.Equal(1170, host.PhysicalWidth);
        Assert.Equal(2532, host.PhysicalHeight);
        Assert.Equal(1170, metalDriver.LastWidth);
        Assert.Equal(2532, metalDriver.LastHeight);
        Assert.Equal(3f, metalDriver.LastScale);

        // Drawable acquire & release -> zero outstanding drawables
        Assert.NotNull(host.DrawableSource);
        Assert.True(host.DrawableSource!.TryAcquireNextDrawable(out var drawable, out var dw, out var dh));
        Assert.NotEqual((nint)0, drawable);
        Assert.Equal(1170, dw);
        Assert.Equal(2532, dh);
        Assert.Equal(1, host.DrawableSource.OutstandingDrawableCount);
        host.DrawableSource.ReleaseDrawable(drawable);
        Assert.Equal(0, host.DrawableSource.OutstandingDrawableCount);

        // Backgrounding suspends Metal drawable acquisition & pauses CADisplayLink
        host.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
        Assert.True(host.DrawableSource.IsBackgroundSuspended);
        Assert.False(host.DrawableSource.TryAcquireNextDrawable(out _, out _, out _));
        Assert.True(host.DisplayLink.IsPaused);

        // SafeArea + UIKeyboardWillShow / Hide update WindowMetrics.SafeArea.KeyboardHeight
        var observedKeyboardHeights = new List<float>();
        host.ImeBridge.KeyboardInsetChanged += observedKeyboardHeights.Add;

        host.SafeAreaObserver.OnKeyboardWillShow(336f, animationDurationMs: 250.0);
        Assert.Equal(59f, host.CurrentMetrics.SafeArea.Top);
        Assert.Equal(34f, host.CurrentMetrics.SafeArea.Bottom);
        Assert.Equal(336f, host.CurrentMetrics.SafeArea.KeyboardHeight);
        Assert.True(host.ImeBridge.IsKeyboardVisible);
        Assert.Equal(250.0, host.SafeAreaObserver.LastKeyboardAnimationDurationMs);

        host.SafeAreaObserver.OnKeyboardWillHide(animationDurationMs: 200.0);
        Assert.Equal(0f, host.CurrentMetrics.SafeArea.KeyboardHeight);
        Assert.False(host.ImeBridge.IsKeyboardVisible);
        Assert.Equal([336f, 0f], observedKeyboardHeights);

        // Orientation switch to landscape Dynamic Island
        host.SetOrientation(MobileOrientation.LandscapeLeft, IosSafeAreaObserver.DynamicIslandLandscape);
        Assert.Equal(MobileOrientation.LandscapeLeft, host.Orientation);
        Assert.Equal(59f, host.CurrentMetrics.SafeArea.Left);
        Assert.Equal(59f, host.CurrentMetrics.SafeArea.Right);
        Assert.Equal(21f, host.CurrentMetrics.SafeArea.Bottom);
    }

    // =========================================================================
    // 7. Avalonia.NImpeller.Native.ios impeller.framework NuGet Contract
    // =========================================================================

    [Fact]
    public void ImpellerIosFrameworkContract_VerifiesNuGetAssetsAndMobileCsprojConfiguration()
    {
        // Verify local NuGet cache contains valid ios + iossimulator impeller.framework slices
        var nugetRoot = ImpellerIosFrameworkContract.FindDefaultNuGetPackagesRoot();
        var result = ImpellerIosFrameworkContract.VerifyNuGetPackageLayout(nugetRoot);

        Assert.True(result.DeviceSlice.Exists, $"Missing iOS device impeller.framework at '{result.DeviceSlice.BinaryPath}'.");
        Assert.True(result.DeviceSlice.BinarySizeBytes > 1_000_000, "Device impeller binary unexpectedly small.");
        Assert.True(result.DeviceSlice.HasValidMachOMagic, "Device impeller binary does not have valid Mach-O header.");
        Assert.Equal(ImpellerIosFrameworkContract.ExpectedBundleIdentifier, result.DeviceSlice.BundleIdentifier);
        Assert.Equal(ImpellerIosFrameworkContract.ExpectedMinimumOsVersion, result.DeviceSlice.MinimumOsVersion);

        Assert.True(result.SimulatorSlice.Exists, $"Missing iOS simulator impeller.framework at '{result.SimulatorSlice.BinaryPath}'.");
        Assert.True(result.SimulatorSlice.BinarySizeBytes > 1_000_000, "Simulator impeller binary unexpectedly small.");
        Assert.True(result.SimulatorSlice.HasValidMachOMagic, "Simulator impeller binary does not have valid Mach-O header.");
        Assert.Equal(ImpellerIosFrameworkContract.ExpectedBundleIdentifier, result.SimulatorSlice.BundleIdentifier);
        Assert.True(result.IsValid);

        // Verify WowUI.Platform.Mobile.csproj conditional targets & WowUI.Rendering.Impeller.targets impeller.framework NativeReference
        var repoRoot = FindRepoRoot();
        var mobileCsprojPath = Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "WowUI.Platform.Mobile.csproj");
        var xmlText = File.ReadAllText(mobileCsprojPath);
        var impellerTargetsPath = Path.Combine(repoRoot, "src", "WowUI.Rendering.Impeller", "buildTransitive", "WowUI.Rendering.Impeller.targets");
        var impellerTargetsDoc = XDocument.Load(impellerTargetsPath);
        var impellerTargetsText = File.ReadAllText(impellerTargetsPath);

        Assert.Contains("net11.0-android", xmlText, StringComparison.Ordinal);
        Assert.Contains("net11.0-ios", xmlText, StringComparison.Ordinal);
        Assert.Contains("EnableMobileTargets", xmlText, StringComparison.Ordinal);
        Assert.DoesNotContain("WowUI.Rendering.Impeller", xmlText, StringComparison.Ordinal);
        Assert.Contains("-framework Metal", xmlText, StringComparison.Ordinal);
        Assert.Contains("impeller.framework", impellerTargetsText, StringComparison.Ordinal);
        Assert.NotNull(impellerTargetsDoc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "NativeReference"));

        // Verify Demo.Mobile is non-packable
        var demoCsprojPath = Path.Combine(repoRoot, "samples", "WowUI.Demo.Mobile", "WowUI.Demo.Mobile.csproj");
        var demoDoc = XDocument.Load(demoCsprojPath);
        var isPackable = demoDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "IsPackable")?.Value.Trim();
        Assert.Equal("false", isPackable);
    }

    // =========================================================================
    // 8. IME, Clipboard & Accessibility Bridges (Android & iOS)
    // =========================================================================

    [Fact]
    public void MobileImeClipboardAndAccessibilityBridges_FunctionDeterministicallyOnAndroidAndIos()
    {
        // Android IME + virtual keyboard -> WindowMetrics.SafeArea.KeyboardHeight
        using var androidHost = new AndroidSurfaceHost();
        var androidUpdates = new List<ImeCompositionUpdate>();
        var androidCommits = new List<string>();
        var androidEnded = 0;

        androidHost.ImeBridge.CompositionUpdated += androidUpdates.Add;
        androidHost.ImeBridge.CompositionCommitted += androidCommits.Add;
        androidHost.ImeBridge.CompositionEnded += () => androidEnded++;

        androidHost.ImeBridge.BeginTextInput(new LayoutRect(16, 120, 2, 22));
        Assert.True(androidHost.ImeBridge.IsTextInputActive);
        Assert.True(androidHost.ImeBridge.IsKeyboardVisible);

        androidHost.ImeBridge.OnWindowInsetsKeyboardHeightChanged(296f);
        Assert.Equal(296f, androidHost.CurrentMetrics.SafeArea.KeyboardHeight);

        androidHost.ImeBridge.SetComposingText("nihao", newCursorPosition: 1);
        Assert.True(androidHost.ImeBridge.IsComposing);
        Assert.Single(androidUpdates);
        Assert.Equal("nihao", androidUpdates[0].Text);

        androidHost.ImeBridge.CommitText("你好", newCursorPosition: 1);
        Assert.False(androidHost.ImeBridge.IsComposing);
        Assert.Equal(["你好"], androidCommits);
        Assert.Equal(1, androidEnded);

        androidHost.ImeBridge.EndTextInput();
        Assert.Equal(0f, androidHost.CurrentMetrics.SafeArea.KeyboardHeight);

        // iOS IME (UITextInput)
        using var iosHost = new IosSurfaceHost();
        var iosCommits = new List<string>();
        iosHost.ImeBridge.CompositionCommitted += iosCommits.Add;
        iosHost.ImeBridge.BeginTextInput(new LayoutRect(24, 200, 2, 24));
        var caretCgRect = iosHost.ImeBridge.GetFirstRectForCaret();
        Assert.Equal(24.0, caretCgRect.Origin.X);
        Assert.Equal(200.0, caretCgRect.Origin.Y);

        iosHost.ImeBridge.SetMarkedText("wo", selectedLocation: 2);
        Assert.True(iosHost.ImeBridge.IsComposing);
        iosHost.ImeBridge.InsertText("我");
        Assert.False(iosHost.ImeBridge.IsComposing);
        Assert.Equal(["我"], iosCommits);

        // Android & iOS Clipboard round-trips
        Assert.True(androidHost.Clipboard.SetText("WowUI-Android"));
        Assert.True(androidHost.Clipboard.TryGetText(out var androidClip));
        Assert.Equal("WowUI-Android", androidClip);
        Assert.True(androidHost.Clipboard.Clear());
        Assert.False(androidHost.Clipboard.TryGetText(out _));

        Assert.True(iosHost.Clipboard.SetText("WowUI-iOS"));
        Assert.True(iosHost.Clipboard.TryGetText(out var iosClip));
        Assert.Equal("WowUI-iOS", iosClip);
        Assert.True(iosHost.Clipboard.Clear());
        Assert.False(iosHost.Clipboard.TryGetText(out _));

        // Android TalkBack & iOS VoiceOver Accessibility projection over SemanticsTree
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn = arena.CreateNode(ElementTag.Button, "SubmitBtn");
        var disabledBtn = arena.CreateNode(ElementTag.Button, "DisabledBtn");
        arena.SetText(btn, "Submit");
        arena.SetText(disabledBtn, "Locked");
        arena.SetStateFlag(disabledBtn, ElementStateFlags.Disabled, true);
        arena.AppendChild(root, btn);
        arena.AppendChild(root, disabledBtn);
        arena.GetBoxModel(btn).BorderBox = new LayoutRect(10, 20, 100, 40);

        var buttonClicks = 0;
        arena.BindEvent(btn, EventKind.Click, () => buttonClicks++);

        androidHost.AccessibilityBridge.Attach(arena, root);
        // Inactive client performs zero work on notifications
        androidHost.AccessibilityBridge.NotifyTreeChanged();
        Assert.Equal(0, androidHost.AccessibilityBridge.SnapshotBuildCount);

        androidHost.AccessibilityBridge.SetClientActive(true);
        var androidNodes = androidHost.AccessibilityBridge.BuildNodeInfos("Mobile App");
        var projectedBtn = Assert.Single(androidNodes, n => n.NodeId == btn);
        Assert.Equal("android.widget.Button", projectedBtn.ClassName);
        Assert.Equal("Submit", projectedBtn.Text);
        Assert.Equal(30f, projectedBtn.BoundsInScreenPx.X); // 10 * 3x density
        Assert.Equal(60f, projectedBtn.BoundsInScreenPx.Y); // 20 * 3x density
        Assert.True(androidHost.AccessibilityBridge.PerformAction(projectedBtn.VirtualViewId, AndroidAccessibilityAction.Click));
        Assert.False(androidHost.AccessibilityBridge.PerformAction(AndroidAccessibilityBridge.ToVirtualViewId(disabledBtn), AndroidAccessibilityAction.Click));
        Assert.Equal(1, buttonClicks);

        iosHost.AccessibilityBridge.Attach(arena, root);
        iosHost.AccessibilityBridge.SetClientActive(true);
        var iosElements = iosHost.AccessibilityBridge.BuildAccessibilityElements("Mobile App");
        var iosBtn = Assert.Single(iosElements, e => e.NodeId == btn);
        var iosDisabled = Assert.Single(iosElements, e => e.NodeId == disabledBtn);
        Assert.True((iosBtn.Traits & IosAccessibilityTraits.Button) != 0);
        Assert.True((iosDisabled.Traits & IosAccessibilityTraits.NotEnabled) != 0);
        Assert.True(iosHost.AccessibilityBridge.AccessibilityActivate(btn));
        Assert.False(iosHost.AccessibilityBridge.AccessibilityActivate(disabledBtn));
        Assert.Equal(2, buttonClicks);
    }

    // =========================================================================
    // 9. MobileShowcaseHost Headless Rendering (Android & iOS)
    // =========================================================================

    [Fact]
    public void MobileShowcaseHost_RendersShowcaseAppAcrossAndroidAndIosWithSafeAreaTouchAndLifecycle()
    {
        // Android Showcase: safe area, keyboard inset, touch tap -> Signal increment, destroy -> recreate preserves state
        var androidDriver = new FakeAndroidNativeDriver { IsVulkanAvailable = true };
        var androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            NativeDriver = androidDriver,
            InitialSafeArea = new SafeAreaInsets(Top: 32f, Right: 0f, Bottom: 24f, Left: 0f)
        });
        using var androidPlatform = new MobilePlatformHost(androidHost);
        using var androidShowcase = new MobileShowcaseHost(androidPlatform);

        androidPlatform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        androidPlatform.OnSurfaceCreated(0xF001, physicalWidth: 1236, physicalHeight: 2745, scaleFactor: 3f);

        var frame1 = androidShowcase.RenderFrame(forceRender: true);
        Assert.True(frame1.DrawCommands > 10, $"Expected rich ShowcaseApp draw commands, got {frame1.DrawCommands}.");
        Assert.Equal(32f, androidShowcase.RootPadding.Top);
        Assert.Equal(24f, androidShowcase.RootPadding.Bottom);

        // Locate "+1 Reactive Click" button and tap via TouchInputRouter
        var plusButton = FindNodeByText(androidShowcase.Arena, androidShowcase.RootNode, "+1 Reactive Click");
        Assert.False(plusButton.IsNone, "Could not find '+1 Reactive Click' button in ShowcaseApp.");
        var btnBox = androidShowcase.Arena.GetBoxModel(plusButton).BorderBox;
        var tapX = btnBox.X + (btnBox.Width * 0.5f);
        var tapY = btnBox.Y + (btnBox.Height * 0.5f);

        androidShowcase.DispatchTouch(new TouchPoint(1, tapX, tapY, 1f, TouchPhase.Began), timestampMs: 100);
        androidShowcase.DispatchTouch(new TouchPoint(1, tapX, tapY, 1f, TouchPhase.Ended), timestampMs: 130);
        Assert.Equal(1, androidShowcase.App.ClickCount.Value);

        // Virtual keyboard inset grows bottom padding
        androidHost.ImeBridge.OnWindowInsetsKeyboardHeightChanged(280f);
        Assert.Equal(304f, androidShowcase.RootPadding.Bottom); // 24 + 280

        // SurfaceDestroyed skips rendering cleanly & preserves Signal state; SurfaceRecreated renders cleanly
        androidPlatform.OnSurfaceDestroyed();
        Assert.Equal(0, androidShowcase.RenderFrame().DrawCommands);
        Assert.Equal(1, androidShowcase.App.ClickCount.Value);

        androidPlatform.OnSurfaceCreated(0xF002, physicalWidth: 1236, physicalHeight: 2745, scaleFactor: 3f);
        var frameAfterRecreate = androidShowcase.RenderFrame(forceRender: true);
        Assert.True(frameAfterRecreate.DrawCommands > 10);
        Assert.Equal(1, androidShowcase.App.ClickCount.Value);

        // iOS Showcase: Dynamic Island safe area + Dark theme switch
        using var iosShowcase = new MobileShowcaseHost(TargetPlatformKind.IOS);
        iosShowcase.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        iosShowcase.PlatformHost.OnSurfaceCreated(0xF010, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);

        var iosFrameLight = iosShowcase.RenderFrame(forceRender: true);
        Assert.True(iosFrameLight.DrawCommands > 10);
        Assert.Equal(59f, iosShowcase.RootPadding.Top);
        Assert.False(iosShowcase.IsDarkTheme);

        iosShowcase.ToggleTheme();
        var iosFrameDark = iosShowcase.RenderFrame(forceRender: true);
        Assert.True(iosFrameDark.DrawCommands > 10);
        Assert.True(iosShowcase.IsDarkTheme);

        var summary = iosShowcase.GetSummary();
        Assert.Equal(TargetPlatformKind.IOS, summary.Platform);
        Assert.True(summary.RenderedFrames >= 2);
        Assert.True(summary.ActiveNodeCount > 10);
    }

    [Fact]
    public void TouchRouterHorizontalPan_ImeEdgeCasesAndUnifiedMobilePlatformHost_WorkCleanly()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetBoxModel(root).BorderBox = new LayoutRect(0, 0, 400, 800);

        var wheels = new List<MouseWheelEvent>();
        var router = new TouchInputRouter(arena, root);
        router.ScrollWheelGenerated += wheels.Add;

        // Horizontal swipe -> IsHorizontal == true
        router.ProcessTouch(new TouchPoint(1, 300f, 200f, 1f, TouchPhase.Began), timestampMs: 10);
        router.ProcessTouch(new TouchPoint(1, 240f, 202f, 1f, TouchPhase.Moved), timestampMs: 26);
        router.ProcessTouch(new TouchPoint(1, 240f, 202f, 1f, TouchPhase.Ended), timestampMs: 42);

        Assert.Single(wheels);
        Assert.True(wheels[0].IsHorizontal);
        Assert.Equal(-60f, wheels[0].DeltaX, precision: 2);

        // Android IME FinishComposingText + SetSelection + DeleteSurroundingText
        using var androidIme = new AndroidImeBridge();
        var androidCommits = new List<string>();
        var deletedBefore = 0;
        var deletedAfter = 0;
        androidIme.CompositionCommitted += androidCommits.Add;
        androidIme.SurroundingTextDeleteRequested += (b, a) => { deletedBefore = b; deletedAfter = a; };
        androidIme.SetComposingText("wow", 1);
        androidIme.FinishComposingText();
        androidIme.SetSelection(1, 3);
        androidIme.DeleteSurroundingText(2, 1);

        Assert.Equal(["wow"], androidCommits);
        Assert.Equal(1, androidIme.SelectionStart);
        Assert.Equal(3, androidIme.SelectionEnd);
        Assert.Equal(2, deletedBefore);
        Assert.Equal(1, deletedAfter);

        // iOS IME UnmarkText + DeleteBackward + OnKeyboardWillChangeFrame
        var observer = new IosSafeAreaObserver(IosSafeAreaObserver.NotchPortrait);
        using var iosIme = new IosImeBridge(observer);
        var iosCommits = new List<string>();
        var backDeletes = 0;
        iosIme.CompositionCommitted += iosCommits.Add;
        iosIme.BackwardDeleteRequested += () => backDeletes++;
        iosIme.SetMarkedText("ui", 2);
        iosIme.UnmarkText();
        iosIme.DeleteBackward();
        observer.OnKeyboardWillChangeFrame(new IosCgRect(0, 540, 390, 304), windowLogicalHeight: 844);

        Assert.Equal(["ui"], iosCommits);
        Assert.Equal(1, backDeletes);
        Assert.Equal(304f, observer.KeyboardHeight, precision: 1);

        // Unified MobilePlatformHost legacy & ISurfaceLifecycleHost notifications
        using var mobileHost = new MobilePlatformHost(TargetPlatformKind.Android);
        var destroyedEvents = 0;
        var recreatedEvents = 0;
        mobileHost.SurfaceDestroyed += () => destroyedEvents++;
        mobileHost.SurfaceRecreated += () => recreatedEvents++;
        mobileHost.NotifyAndroidSurfaceCreated(0x1111);
        mobileHost.NotifyAndroidSurfaceLost();
        mobileHost.NotifyAndroidSurfaceCreated(0x2222);

        Assert.Equal(1, destroyedEvents);
        Assert.Equal(2, recreatedEvents);
        Assert.Equal(SurfaceState.Active, mobileHost.SurfaceState);
    }

    [Fact]
    public void ImpellerFontRegistry_AndroidSystemFontDiscovery_FindsRobotoMonoAndDeferredCjk()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal)
        {
            "/system/fonts/Roboto-Regular.ttf",
            "/system/fonts/Roboto-Bold.ttf",
            "/system/fonts/DroidSansMono.ttf",
            "/system/fonts/NotoSansCJK-Regular.ttc"
        };

        var discovered = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Android,
            FontRegistryOptions.Default,
            existing.Contains);

        Assert.Contains(discovered, f => f.FilePath == "/system/fonts/Roboto-Regular.ttf" && !f.LazyLoad && f.Weight == 400);
        Assert.Contains(discovered, f => f.FilePath == "/system/fonts/Roboto-Bold.ttf" && !f.LazyLoad && f.Weight == 700);
        Assert.Contains(discovered, f => f.FilePath == "/system/fonts/DroidSansMono.ttf" && !f.LazyLoad);
        Assert.Contains(discovered, f => f.FilePath == "/system/fonts/NotoSansCJK-Regular.ttc" && f.LazyLoad);
    }

    [Fact]
    public void ImpellerFontRegistry_IosSystemFontDiscovery_FindsSfUiMonoAndDeferredPingFang()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal)
        {
            "/System/Library/Fonts/CoreUI/SFUI.ttf",
            "/System/Library/Fonts/Core/Menlo.ttc",
            "/System/Library/Fonts/LanguageSupport/PingFang.ttc"
        };

        var discovered = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.IOS,
            FontRegistryOptions.Default,
            existing.Contains);

        Assert.Contains(discovered, f => f.FilePath == "/System/Library/Fonts/CoreUI/SFUI.ttf" && !f.LazyLoad && f.Weight == 400);
        Assert.Contains(discovered, f => f.FilePath == "/System/Library/Fonts/Core/Menlo.ttc" && !f.LazyLoad);
        Assert.Contains(discovered, f => f.FilePath == "/System/Library/Fonts/LanguageSupport/PingFang.ttc" && f.LazyLoad);
    }

    private sealed class FakeMobileImpellerRuntime : IImpellerSurfaceTestRuntime
    {
        private long _nextContextId = 0x100;
        private long _nextSwapchainId = 0x2000;
        private Func<nint, nint, nint>? _retainedVulkanProcResolver;
        private int _vulkanContextCreates;
        private int _vulkanSwapchainCreates;
        private int _vulkanSwapchainDisposes;
        private int _vulkanPresents;
        private int _metalContextCreates;
        private int _metalPresents;
        private int _glesContextCreates;
        private int _glesPresents;
        private int _contextDisposes;

        public int VulkanContextCreates => Volatile.Read(ref _vulkanContextCreates);
        public int VulkanSwapchainCreates => Volatile.Read(ref _vulkanSwapchainCreates);
        public int VulkanSwapchainDisposes => Volatile.Read(ref _vulkanSwapchainDisposes);
        public int VulkanPresents => Volatile.Read(ref _vulkanPresents);
        public int MetalContextCreates => Volatile.Read(ref _metalContextCreates);
        public int MetalPresents => Volatile.Read(ref _metalPresents);
        public int GlesContextCreates => Volatile.Read(ref _glesContextCreates);
        public int GlesPresents => Volatile.Read(ref _glesPresents);
        public int ContextDisposes => Volatile.Read(ref _contextDisposes);
        public ulong LastGlesFbo { get; private set; }
        public ImpellerPixelFormat LastGlesFormat { get; private set; }
        public int LastPhysWidth { get; private set; }
        public int LastPhysHeight { get; private set; }

        public bool TryCreateVulkanContext(Func<nint, nint, nint> procResolver, bool enableValidation, out nint contextHandle, out nint vkInstance)
        {
            _retainedVulkanProcResolver = procResolver;
            _ = procResolver(0, 0);
            var count = Interlocked.Increment(ref _vulkanContextCreates);
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContextId));
            vkInstance = 0x9000 + count;
            return true;
        }

        public bool TryCreateVulkanSwapchain(nint contextHandle, nint vkSurfaceKhr, out nint swapchainHandle)
        {
            // Simulate Impeller calling its retained procResolver during swapchain recreation after SurfaceDestroyed.
            _ = _retainedVulkanProcResolver?.Invoke(contextHandle, 0);
            Interlocked.Increment(ref _vulkanSwapchainCreates);
            swapchainHandle = vkSurfaceKhr != 0 ? unchecked((nint)Interlocked.Increment(ref _nextSwapchainId)) : 0;
            return swapchainHandle != 0;
        }

        public void DisposeVulkanSwapchain(nint swapchainHandle)
        {
            if (swapchainHandle != 0)
            {
                Interlocked.Increment(ref _vulkanSwapchainDisposes);
            }
        }

        public bool TryDrawAndPresentVulkanSwapchain(nint swapchainHandle, int commandCount, int physicalWidth, int physicalHeight)
        {
            LastPhysWidth = physicalWidth;
            LastPhysHeight = physicalHeight;
            Interlocked.Increment(ref _vulkanPresents);
            return swapchainHandle != 0;
        }

        public void DestroyVulkanSurfaceOnFailure(IVulkanSurfaceProvider provider, nint vkInstance, nint vkSurfaceKhr) { }

        public bool TryCreateMetalContext(out nint contextHandle)
        {
            Interlocked.Increment(ref _metalContextCreates);
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContextId));
            return true;
        }

        public bool TryWrapDrawAndPresentMetalDrawable(nint contextHandle, nint metalDrawable, int commandCount, int physicalWidth, int physicalHeight)
        {
            LastPhysWidth = physicalWidth;
            LastPhysHeight = physicalHeight;
            Interlocked.Increment(ref _metalPresents);
            return contextHandle != 0 && metalDrawable != 0;
        }

        public bool TryCreateOpenGlesContext(Func<string, nint> glProcResolver, out nint contextHandle)
        {
            _ = glProcResolver("glGetString");
            Interlocked.Increment(ref _glesContextCreates);
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContextId));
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
            Interlocked.Increment(ref _glesPresents);
            return contextHandle != 0;
        }

        public void DisposeContext(nint contextHandle)
        {
            if (contextHandle != 0)
            {
                // Simulate Impeller calling its retained procResolver during context teardown.
                _ = _retainedVulkanProcResolver?.Invoke(contextHandle, 0);
                Interlocked.Increment(ref _contextDisposes);
            }
        }
    }

    private static DisplayList CreateSimpleFrameDisplayList()
    {
        var dl = new DisplayList { ClearColorRgba = 0xFFF5F5F5u };
        dl.DrawRect(new LayoutRect(0, 0, 200, 100), 0xFF1677FFu);
        return dl;
    }

    // =========================================================================
    // 10. Direct ImpellerRenderBackend Multi-Platform Wiring (Android & iOS)
    // =========================================================================

    [Fact]
    public void AndroidSurfaceHost_WiresDirectlyToImpellerRenderBackend_VulkanAndOpenGlesLifecycle()
    {
        // A. Android Vulkan direct attach -> present -> DetachSurfaceKeepContext -> ReattachVulkanSurface -> present
        var vkRuntime = new FakeMobileImpellerRuntime();
        var vkDriver = new FakeAndroidNativeDriver { IsVulkanAvailable = true, IsOpenGlesAvailable = true };
        using (var backend = new ImpellerRenderBackend(vkRuntime, ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded))
        using (var host = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            NativeDriver = vkDriver,
            AttachNativeImpeller = true,
            RenderBackendFactory = ImpellerRenderBackendFactory.Default
        }))
        {
            host.AttachRenderBackend(backend, ImpellerRenderBackendFactory.Default);
            host.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            host.OnSurfaceCreated(0xAA01, physicalWidth: 1080, physicalHeight: 2400, scaleFactor: 3f);

            Assert.True(backend.IsNativeGpuActive);
            Assert.Equal(ImpellerSurfaceKind.Vulkan, backend.ActiveSurfaceKind);
            Assert.Equal("Android/ANativeWindow (Vulkan)", backend.ActivePlatformLabel);
            Assert.Equal(1, vkRuntime.VulkanContextCreates);
            Assert.Equal(1, vkRuntime.VulkanSwapchainCreates);

            var frame = CreateSimpleFrameDisplayList();
            backend.SubmitFrame(frame, 360f, 800f, 3f);
            Assert.Equal(1, backend.GpuPresentedFrames);
            Assert.Equal(1, vkRuntime.VulkanPresents);

            // SurfaceDestroyed detaches swapchain via DetachSurfaceKeepContext while keeping ImpellerContext alive
            host.OnSurfaceDestroyed();
            Assert.True(backend.IsContextAlive);
            Assert.False(backend.HasAttachedSurface);
            Assert.False(backend.IsNativeGpuActive);
            Assert.Equal(1, backend.SurfaceDetachCount);
            Assert.Equal(1, vkRuntime.VulkanSwapchainDisposes);
            Assert.Equal(0, vkRuntime.ContextDisposes);

            // SurfaceRecreated invokes ReattachVulkanSurface without recreating VkInstance/ImpellerContext
            host.OnSurfaceCreated(0xAA02, physicalWidth: 1080, physicalHeight: 2400, scaleFactor: 3f);
            Assert.True(backend.IsNativeGpuActive);
            Assert.Equal(1, vkRuntime.VulkanContextCreates);
            Assert.Equal(2, vkRuntime.VulkanSwapchainCreates);
            Assert.Equal(1, backend.SurfaceReattachCount);

            backend.SubmitFrame(frame, 360f, 800f, 3f);
            Assert.Equal(2, backend.GpuPresentedFrames);
            Assert.Equal(2, vkRuntime.VulkanPresents);
        }

        Assert.Equal(1, vkRuntime.ContextDisposes);
        Assert.Equal(0, vkDriver.LiveWindowRefCount);

        // B. Android OpenGL ES 3.0 fallback direct attach -> present -> detach -> reattach -> present
        var glesRuntime = new FakeMobileImpellerRuntime();
        var glesDriver = new FakeAndroidNativeDriver { IsVulkanAvailable = false, IsOpenGlesAvailable = true };
        using (var backend = new ImpellerRenderBackend(glesRuntime, ImpellerGraphicsApi.OpenGLES, RenderExecutionMode.SingleThreaded))
        using (var host = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            NativeDriver = glesDriver,
            AttachNativeImpeller = true,
            RenderBackendFactory = ImpellerRenderBackendFactory.Default
        }))
        {
            host.AttachRenderBackend(backend, ImpellerRenderBackendFactory.Default);
            host.OnSurfaceCreated(0xBB01, physicalWidth: 720, physicalHeight: 1280, scaleFactor: 2f);

            Assert.Equal(AndroidGraphicsBackendKind.OpenGles3, host.ActiveBackendKind);
            Assert.Equal(ImpellerSurfaceKind.OpenGLES, backend.ActiveSurfaceKind);
            Assert.True(backend.IsNativeGpuActive);
            Assert.Equal(1, glesRuntime.GlesContextCreates);

            var frame = CreateSimpleFrameDisplayList();
            backend.SubmitFrame(frame, 360f, 640f, 2f);
            Assert.Equal(1, glesRuntime.GlesPresents);
            Assert.Equal(0UL, glesRuntime.LastGlesFbo);
            Assert.Equal(ImpellerPixelFormat.kImpellerPixelFormatRGBA8888, glesRuntime.LastGlesFormat);
            Assert.Equal(1, glesDriver.EglSwapCount);

            // Background destroy -> foreground recreate preserves GLES context & EGLContext
            host.OnSurfaceDestroyed();
            Assert.True(backend.IsContextAlive);
            Assert.False(backend.HasAttachedSurface);
            Assert.Equal(1, backend.SurfaceDetachCount);

            host.OnSurfaceCreated(0xBB02, physicalWidth: 720, physicalHeight: 1280, scaleFactor: 2f);
            Assert.True(backend.IsNativeGpuActive);
            Assert.Equal(1, glesRuntime.GlesContextCreates);
            Assert.Equal(1, backend.SurfaceReattachCount);

            backend.SubmitFrame(frame, 360f, 640f, 2f);
            Assert.Equal(2, glesRuntime.GlesPresents);
            Assert.Equal(2, glesDriver.EglSwapCount);
        }

        Assert.Equal(1, glesRuntime.ContextDisposes);
        Assert.Equal(0, glesDriver.LiveWindowRefCount);

        // Regression 1: AndroidVulkanSurfaceProvider.GetInstanceProcAddr stays callable after Dispose()
        // (ImpellerContext retains the proc resolver across SurfaceDestroyed -> SurfaceRecreated -> Dispose),
        // while CreateVulkanSurface still throws ObjectDisposedException.
        var disposedVkProvider = new AndroidVulkanSurfaceProvider(0xAA99, vkDriver);
        disposedVkProvider.Dispose();
        Assert.Equal((nint)0x7777, disposedVkProvider.GetInstanceProcAddr(0x100, 0x200));
        Assert.Throws<ObjectDisposedException>(() => disposedVkProvider.CreateVulkanSurface(0x100));

        // Regression 2: AndroidOpenGlesSurfaceProvider releases EGL from UI thread after AttachWindowSurface
        // so DualThreadPipelined Raster thread acquires EGL cleanly without EGL_BAD_ACCESS!
        var strictEglDriver = new FakeAndroidNativeDriver
        {
            IsVulkanAvailable = false,
            IsOpenGlesAvailable = true,
            EnforceStrictEglThreadOwnership = true
        };
        var dualGlesRuntime = new FakeMobileImpellerRuntime();
        using (var dualBackend = new ImpellerRenderBackend(dualGlesRuntime, ImpellerGraphicsApi.OpenGLES, RenderExecutionMode.DualThreadPipelined))
        using (var dualHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            NativeDriver = strictEglDriver,
            PreferredExecutionMode = RenderExecutionMode.DualThreadPipelined,
            AttachNativeImpeller = true,
            RenderBackendFactory = ImpellerRenderBackendFactory.Default
        }))
        {
            dualHost.AttachRenderBackend(dualBackend, ImpellerRenderBackendFactory.Default);
            dualHost.OnSurfaceCreated(0xBB77, physicalWidth: 720, physicalHeight: 1280, scaleFactor: 2f);
            Assert.True(dualBackend.IsNativeGpuActive);
            Assert.True(strictEglDriver.EglReleaseCurrentCount >= 1);

            dualBackend.SubmitFrame(CreateSimpleFrameDisplayList(), 360f, 640f, 2f);
            dualBackend.Flush();
            Assert.Equal(1, dualGlesRuntime.GlesPresents);
            Assert.Equal(1, strictEglDriver.EglSwapCount);
            Assert.Equal(dualBackend.RasterThreadId, strictEglDriver.CurrentEglThreadId);
            Assert.NotEqual(Environment.CurrentManagedThreadId, strictEglDriver.CurrentEglThreadId);
        }

        Assert.Equal((nint)0, AndroidNativeWindowInterop.FromJavaSurface(0x1234, 0x5678));
    }

    [Fact]
    public void IosSurfaceHost_WiresDirectlyToImpellerRenderBackend_MetalDrawableAndBackgroundSuspension()
    {
        var metalRuntime = new FakeMobileImpellerRuntime();
        var metalDriver = new FakeIosMetalLayerDriver();

        using (var backend = new ImpellerRenderBackend(metalRuntime, ImpellerGraphicsApi.Metal, RenderExecutionMode.SingleThreaded))
        using (var host = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            InitialLogicalWidth = 390f,
            InitialLogicalHeight = 844f,
            InitialScaleFactor = 2f,
            MetalLayerDriver = metalDriver,
            AttachNativeImpeller = true,
            RenderBackendFactory = ImpellerRenderBackendFactory.Default
        }))
        {
            host.AttachRenderBackend(backend, ImpellerRenderBackendFactory.Default);
            host.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            host.AttachMetalView(0xCC01, 0xCC02, logicalWidth: 390f, logicalHeight: 844f, contentScaleFactor: 2f);

            Assert.True(backend.IsNativeGpuActive);
            Assert.Equal(ImpellerSurfaceKind.Metal, backend.ActiveSurfaceKind);
            Assert.Equal(1, metalRuntime.MetalContextCreates);

            var frame = CreateSimpleFrameDisplayList();
            backend.SubmitFrame(frame, 390f, 844f, 2f);
            Assert.Equal(1, metalRuntime.MetalPresents);
            Assert.Equal(780, metalRuntime.LastPhysWidth);
            Assert.Equal(1688, metalRuntime.LastPhysHeight);
            Assert.Equal(0, host.DrawableSource!.OutstandingDrawableCount);

            // 3x Retina scale resize -> Metal drawableSize updates cleanly
            host.OnRetinaScaleChanged(3f);
            backend.SubmitFrame(frame, 390f, 844f, 3f);
            Assert.Equal(2, metalRuntime.MetalPresents);
            Assert.Equal(1170, metalRuntime.LastPhysWidth);
            Assert.Equal(2532, metalRuntime.LastPhysHeight);
            Assert.Equal(0, host.DrawableSource.OutstandingDrawableCount);

            // Background suspension blocks Metal drawable acquisition (0 background GPU presents!)
            host.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
            backend.SubmitFrame(frame, 390f, 844f, 3f);
            Assert.Equal(2, metalRuntime.MetalPresents);
            Assert.Equal(1, backend.DrawableAcquireFailureCount);

            // Surface loss -> DetachSurfaceKeepContext -> recreate -> ReattachMetalDrawableSource
            host.OnSurfaceDestroyed();
            Assert.True(backend.IsContextAlive);
            Assert.False(backend.HasAttachedSurface);
            Assert.Equal(1, backend.SurfaceDetachCount);

            host.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            host.OnSurfaceCreated(0xCC03, physicalWidth: 1170, physicalHeight: 2532, scaleFactor: 3f);
            Assert.True(backend.IsNativeGpuActive);
            Assert.Equal(1, metalRuntime.MetalContextCreates);
            Assert.Equal(1, backend.SurfaceReattachCount);

            backend.SubmitFrame(frame, 390f, 844f, 3f);
            Assert.Equal(3, metalRuntime.MetalPresents);
            Assert.Equal(0, host.DrawableSource!.OutstandingDrawableCount);
        }

        Assert.Equal(1, metalRuntime.ContextDisposes);

        // Regression 3: DualThreadPipelined iOS Metal concurrent UI-thread resize/suspend + Raster-thread present
        var dualMetalRuntime = new FakeMobileImpellerRuntime();
        var dualMetalDriver = new FakeIosMetalLayerDriver();
        using (var dualBackend = new ImpellerRenderBackend(dualMetalRuntime, ImpellerGraphicsApi.Metal, RenderExecutionMode.DualThreadPipelined))
        using (var dualHost = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            InitialLogicalWidth = 393f,
            InitialLogicalHeight = 852f,
            InitialScaleFactor = 3f,
            MetalLayerDriver = dualMetalDriver,
            PreferredExecutionMode = RenderExecutionMode.DualThreadPipelined,
            AttachNativeImpeller = true,
            RenderBackendFactory = ImpellerRenderBackendFactory.Default
        }))
        {
            dualHost.AttachRenderBackend(dualBackend, ImpellerRenderBackendFactory.Default);
            dualHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            dualHost.AttachMetalView(0xDD01, 0xDD02, logicalWidth: 393f, logicalHeight: 852f, contentScaleFactor: 3f);

            var frame = CreateSimpleFrameDisplayList();
            for (var i = 0; i < 6; i++)
            {
                dualBackend.SubmitFrame(frame, 393f, 852f, 3f);
                dualHost.OnRetinaScaleChanged(i % 2 == 0 ? 2f : 3f);
            }

            dualBackend.Flush();
            Assert.True(dualMetalRuntime.MetalPresents >= 1);
            Assert.Equal(0, dualHost.DrawableSource!.OutstandingDrawableCount);

            dualHost.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
            var presentsBeforeBg = dualMetalRuntime.MetalPresents;
            dualBackend.SubmitFrame(frame, 393f, 852f, 3f);
            dualBackend.Flush();
            Assert.Equal(presentsBeforeBg, dualMetalRuntime.MetalPresents);
            Assert.Equal(0, dualHost.DrawableSource.OutstandingDrawableCount);
        }

        // Verify IosObjcRuntime binds MTLCreateSystemDefaultDevice for nil CAMetalLayer.device
        var iosObjcPath = Path.Combine(FindRepoRoot(), "src", "WowUI.Platform.Mobile", "Ios", "IosObjcRuntime.cs");
        var iosObjcSource = File.ReadAllText(iosObjcPath);
        Assert.Contains("MTLCreateSystemDefaultDevice", iosObjcSource, StringComparison.Ordinal);
        Assert.Contains("setDevice:", iosObjcSource, StringComparison.Ordinal);
    }

    // =========================================================================
    // 11. Astra Audit P1 Regression Tests (Android API-24/EGL/Leases, iOS Threading/Flush, Touch Capture)
    // =========================================================================

    [Fact]
    public void AndroidChoreographerAndEglLifecycle_AstraP1Regressions_AreFixed()
    {
        // P1-1: API 29 AChoreographer_postFrameCallback64 -> API 24 AChoreographer_postFrameCallback fallback
        Assert.Equal(AndroidChoreographerCallbackApi.Api29Frame64, AndroidChoreographerPacer.SelectCallbackApi(true, true));
        Assert.Equal(AndroidChoreographerCallbackApi.Api24Legacy, AndroidChoreographerPacer.SelectCallbackApi(false, true));
        Assert.Equal(AndroidChoreographerCallbackApi.None, AndroidChoreographerPacer.SelectCallbackApi(false, false));

        var repoRoot = FindRepoRoot();
        var bindingsSource = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Android", "AndroidNativeBindings.cs"));
        var pacerSource = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Android", "AndroidChoreographerPacer.cs"));
        Assert.Contains("AChoreographer_postFrameCallback\"", bindingsSource, StringComparison.Ordinal);
        Assert.Contains("TryGetExport(lib, \"AChoreographer_postFrameCallback64\"", pacerSource, StringComparison.Ordinal);

        // P1-2: Continuous animation calling RequestNextFrame during dispatch posts AT MOST 1 native callback per frame
        var clock = new FakeTimeProvider();
        using var pacer = new AndroidChoreographerPacer(refreshRateHz: 60f, timeProvider: clock);
        pacer.UpdateLifecycleState(MobileAppLifecycleState.Resumed);
        pacer.UpdateSurfaceState(SurfaceState.Active);

        var animationTicks = 0;
        void ScheduleContinuousFrame()
        {
            pacer.RequestNextFrame(_ =>
            {
                animationTicks++;
                if (animationTicks < 5)
                {
                    ScheduleContinuousFrame();
                    // Second sibling frame request in the same tick must still coalesce into ONE native post.
                    pacer.RequestNextFrame(() => { });
                }
            });
        }

        ScheduleContinuousFrame();
        Assert.Equal(1, pacer.NativeCallbackPostCount);

        for (var tick = 1; tick <= 5; tick++)
        {
            clock.AdvanceMilliseconds(16.6);
            _ = pacer.OnVsyncTick();
            var expectedPosts = tick < 5 ? tick + 1 : 5;
            Assert.Equal(expectedPosts, pacer.NativeCallbackPostCount);
        }
        Assert.Equal(5, animationTicks);

        // P1-3: Surface recreation WITHOUT intervening OnSurfaceDestroyed detaches Raster/EGL first (zero EGL_BAD_ACCESS)
        var strictDriver = new FakeAndroidNativeDriver
        {
            IsVulkanAvailable = false,
            IsOpenGlesAvailable = true,
            EnforceStrictEglThreadOwnership = true
        };
        var glesRuntime = new FakeMobileImpellerRuntime();
        using (var backend = new ImpellerRenderBackend(glesRuntime, ImpellerGraphicsApi.OpenGLES, RenderExecutionMode.DualThreadPipelined))
        using (var host = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            NativeDriver = strictDriver,
            PreferredExecutionMode = RenderExecutionMode.DualThreadPipelined,
            AttachNativeImpeller = true,
            RenderBackendFactory = ImpellerRenderBackendFactory.Default
        }))
        {
            host.AttachRenderBackend(backend, ImpellerRenderBackendFactory.Default);
            host.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            host.OnSurfaceCreated(0xE101, 720, 1280, 2f);

            backend.SubmitFrame(CreateSimpleFrameDisplayList(), 360f, 640f, 2f);
            backend.Flush();
            Assert.Equal(1, glesRuntime.GlesPresents);
            Assert.Equal(backend.RasterThreadId, strictDriver.CurrentEglThreadId);

            // Direct recreation without OnSurfaceDestroyed: must detach backend & release EGL before replacing EGLSurface!
            host.OnSurfaceCreated(0xE102, 1080, 1920, 3f);
            Assert.Equal(1, backend.SurfaceDetachCount);
            Assert.Equal(1, backend.SurfaceReattachCount);
            Assert.Equal(1, host.LiveNativeWindowLeaseCount);
            Assert.Equal(1, strictDriver.LiveWindowRefCount);

            backend.SubmitFrame(CreateSimpleFrameDisplayList(), 360f, 640f, 3f);
            backend.Flush();
            Assert.Equal(2, glesRuntime.GlesPresents);
            Assert.Equal(2, strictDriver.EglSwapCount);
        }
        Assert.Equal(0, strictDriver.LiveWindowRefCount);

        // P1-4: AttachWindowSurface failure throws and rolls back ANativeWindow lease cleanly (zero leaks!)
        var failingEglDriver = new FakeAndroidNativeDriver
        {
            IsVulkanAvailable = false,
            IsOpenGlesAvailable = true,
            FailCreateEglWindowSurface = true
        };
        using var failingHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            NativeDriver = failingEglDriver,
            AttachNativeImpeller = false
        });
        Assert.Throws<InvalidOperationException>(() => failingHost.OnSurfaceCreated(0xE103, 720, 1280, 2f));
        Assert.Equal(0, failingHost.LiveNativeWindowLeaseCount);
        Assert.Equal(0, failingEglDriver.LiveWindowRefCount);
        Assert.Equal((nint)0, failingHost.NativeWindowHandle);
        Assert.Equal(SurfaceState.Lost, failingHost.SurfaceState);
    }

    [Fact]
    public async Task IosMetalUiThreadAffinityAndBackgroundFlush_AstraP1Regressions_AreFixed()
    {
        var uiThreadId = Environment.CurrentManagedThreadId;
        var metalRuntime = new FakeMobileImpellerRuntime();
        var metalDriver = new FakeIosMetalLayerDriver();
        metalDriver.SetExpectedUiThreadId(uiThreadId);

        using var backend = new ImpellerRenderBackend(metalRuntime, ImpellerGraphicsApi.Metal, RenderExecutionMode.DualThreadPipelined);
        using var host = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            InitialLogicalWidth = 393f,
            InitialLogicalHeight = 852f,
            InitialScaleFactor = 2f,
            MetalLayerDriver = metalDriver,
            PreferredExecutionMode = RenderExecutionMode.DualThreadPipelined,
            AttachNativeImpeller = true,
            RenderBackendFactory = ImpellerRenderBackendFactory.Default
        });

        host.AttachRenderBackend(backend, ImpellerRenderBackendFactory.Default);
        host.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        host.AttachMetalView(0xEE01, 0xEE02, logicalWidth: 393f, logicalHeight: 852f, contentScaleFactor: 2f);

        // P1-6: Resize & attach must never invoke CAMetalLayer ObjC mutations from the Raster thread!
        var frame = CreateSimpleFrameDisplayList();
        backend.SubmitFrame(frame, 393f, 852f, 2f);
        host.OnRetinaScaleChanged(3f);
        backend.SubmitFrame(frame, 393f, 852f, 3f);
        backend.Flush();

        Assert.Equal(0, metalDriver.NonUiLayerMutationCount);
        Assert.Equal(1, metalDriver.ConfigureCalls);
        Assert.Equal(1, metalDriver.ResizeCalls);
        Assert.Equal(2, metalRuntime.MetalPresents);

        // P1-5: Entering background sets suspended=true AND blocks in backend.Flush() until in-flight Raster frames finish!
        using var rasterEntered = new ManualResetEventSlim(false);
        using var allowRasterFinish = new ManualResetEventSlim(false);
        backend.RasterFrameExecuting += _ =>
        {
            rasterEntered.Set();
            allowRasterFinish.Wait(TimeSpan.FromSeconds(5));
        };

        backend.SubmitFrame(frame, 393f, 852f, 3f);
        Assert.True(rasterEntered.Wait(TimeSpan.FromSeconds(5)), "Raster thread did not pick up queued frame.");

        var backgroundTask = Task.Run(() => host.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped));
        Assert.True(
            SpinWait.SpinUntil(() => host.DrawableSource!.IsBackgroundSuspended, TimeSpan.FromSeconds(5)),
            "OnAppLifecycleChanged did not suspend drawable acquisition before flushing.");

        // Release the blocked in-flight Raster frame and verify backgrounding waits for full completion.
        allowRasterFinish.Set();
        await backgroundTask;

        Assert.True(host.DrawableSource!.IsBackgroundSuspended);
        Assert.Equal(backend.SubmittedFrames, backend.CompletedFrames);
        Assert.Equal(0, host.DrawableSource.OutstandingDrawableCount);
    }

    [Fact]
    public void TouchInputRouter_ReleasesPointerCaptureOnNormalEnded_PreventingCrossControlMisrouting()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var buttonA = arena.CreateNode(ElementTag.Button, "ButtonA");
        var buttonB = arena.CreateNode(ElementTag.Button, "ButtonB");
        arena.AppendChild(root, buttonA);
        arena.AppendChild(root, buttonB);

        arena.GetBoxModel(root).BorderBox = new LayoutRect(0, 0, 400, 800);
        arena.GetBoxModel(buttonA).BorderBox = new LayoutRect(20, 40, 160, 60);
        arena.GetBoxModel(buttonB).BorderBox = new LayoutRect(20, 140, 160, 60);

        var aDownCount = 0;
        var aUpCount = 0;
        var aLostCaptureCount = 0;
        var bDownCount = 0;
        var bClickCount = 0;

        arena.AddEventListener(buttonA, EventKind.PointerDown, e =>
        {
            aDownCount++;
            arena.SetPointerCapture(buttonA, e.PointerId);
        });
        arena.AddEventListener(buttonA, EventKind.PointerUp, _ => aUpCount++);
        arena.AddEventListener(buttonA, EventKind.LostPointerCapture, _ => aLostCaptureCount++);
        arena.AddEventListener(buttonB, EventKind.PointerDown, _ => bDownCount++);
        arena.AddEventListener(buttonB, EventKind.Click, _ => bClickCount++);

        var router = new TouchInputRouter(arena, root);

        // First touch (PointerId = 0) captures on buttonA and ends normally
        router.ProcessTouch(new TouchPoint(0, 60f, 60f, 1f, TouchPhase.Began), timestampMs: 100);
        Assert.True(arena.HasPointerCapture(buttonA, pointerId: 0));
        router.ProcessTouch(new TouchPoint(0, 60f, 60f, 1f, TouchPhase.Ended), timestampMs: 130);

        // P1-7: Capture must have been released after PointerUp so PointerId 0 is free for the next touch!
        Assert.Equal(1, aDownCount);
        Assert.Equal(1, aUpCount);
        Assert.Equal(1, aLostCaptureCount);
        Assert.False(arena.HasPointerCapture(buttonA, pointerId: 0));

        // Second touch reusing PointerId = 0 on buttonB must route cleanly to buttonB, NOT buttonA!
        router.ProcessTouch(new TouchPoint(0, 60f, 160f, 1f, TouchPhase.Began), timestampMs: 500);
        router.ProcessTouch(new TouchPoint(0, 60f, 160f, 1f, TouchPhase.Ended), timestampMs: 530);

        Assert.Equal(1, aDownCount);
        Assert.Equal(1, bDownCount);
        Assert.Equal(1, bClickCount);
    }

    [Fact]
    public void AndroidVulkanSurfaceExtentPatcher_PinsMinMaxToNativeExtent_ForExplicitAndUnconstrainedCaps()
    {
        // Guard exact Vulkan C ABI struct sizes against accidental layout drift.
        Assert.Equal(8, System.Runtime.CompilerServices.Unsafe.SizeOf<VkExtent2D>());
        Assert.Equal(52, System.Runtime.CompilerServices.Unsafe.SizeOf<VkSurfaceCapabilitiesKHR>());

        // 1. Typical Android Vulkan driver (e.g. Adreno Android 17): currentExtent=1440x3200, min=1x1, max=4096x4096.
        // Impeller's ImpellerVulkanSwapchainCreateNew clamps its 1x1 placeholder to [min, max], so pinning min/max
        // to currentExtent prevents 1x1 swapchain/render-target collapse.
        var explicitCaps = new VkSurfaceCapabilitiesKHR
        {
            MinImageCount = 2,
            MaxImageCount = 8,
            CurrentExtent = new VkExtent2D { Width = 1440, Height = 3200 },
            MinImageExtent = new VkExtent2D { Width = 1, Height = 1 },
            MaxImageExtent = new VkExtent2D { Width = 4096, Height = 4096 },
            CurrentTransform = 1
        };

        var patchedExplicit = AndroidVulkanSurfaceExtentPatcher.PatchSurfaceCapabilities(0x5501UL, ref explicitCaps);
        Assert.True(patchedExplicit);
        Assert.Equal(1440u, explicitCaps.CurrentExtent.Width);
        Assert.Equal(3200u, explicitCaps.CurrentExtent.Height);
        Assert.Equal(1440u, explicitCaps.MinImageExtent.Width);
        Assert.Equal(3200u, explicitCaps.MinImageExtent.Height);
        Assert.Equal(1440u, explicitCaps.MaxImageExtent.Width);
        Assert.Equal(3200u, explicitCaps.MaxImageExtent.Height);

        // 2. Unconstrained sentinel (0xFFFFFFFF, 0xFFFFFFFF): resolves from registered ANativeWindow dimensions.
        const ulong surfHandle = 0x5502UL;
        AndroidVulkanSurfaceExtentPatcher.RegisterSurfaceExtent(surfHandle, 1080, 2400);
        try
        {
            var unconstrainedCaps = new VkSurfaceCapabilitiesKHR
            {
                CurrentExtent = new VkExtent2D
                {
                    Width = AndroidVulkanSurfaceExtentPatcher.UnconstrainedExtentSentinel,
                    Height = AndroidVulkanSurfaceExtentPatcher.UnconstrainedExtentSentinel
                },
                MinImageExtent = new VkExtent2D { Width = 1, Height = 1 },
                MaxImageExtent = new VkExtent2D { Width = 4096, Height = 4096 }
            };

            var patchedUnconstrained = AndroidVulkanSurfaceExtentPatcher.PatchSurfaceCapabilities(surfHandle, ref unconstrainedCaps);
            Assert.True(patchedUnconstrained);
            Assert.Equal(1080u, unconstrainedCaps.CurrentExtent.Width);
            Assert.Equal(2400u, unconstrainedCaps.CurrentExtent.Height);
            Assert.Equal(1080u, unconstrainedCaps.MinImageExtent.Width);
            Assert.Equal(2400u, unconstrainedCaps.MinImageExtent.Height);
            Assert.Equal(1080u, unconstrainedCaps.MaxImageExtent.Width);
            Assert.Equal(2400u, unconstrainedCaps.MaxImageExtent.Height);
        }
        finally
        {
            AndroidVulkanSurfaceExtentPatcher.UnregisterSurface(surfHandle);
        }
    }

    // =========================================================================
    // 12. iOS Parity Fixes: IME Session Flow, SafeArea Net Keyboard, Surface Guards & Contracts
    // =========================================================================

    [Fact]
    public void IosImeBridge_WithWowUIMobileSession_HandlesMarkedTextInsertBackspaceEnterResponderAndEndTextInput()
    {
        var responder = new FakeIosTextInputResponderAdapter();
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.InitialSafeArea = IosSafeAreaObserver.DynamicIslandPortrait;
        });
        builder.UseAntDesignMobile(opts => opts.Locale = AdmLocale.EnUS);

        using var app = builder.Build();
        using var session = app.CreateSession<IosImeInputRoot>();

        var root = Assert.IsType<IosImeInputRoot>(session.RootComponent);
        var iosIme = Assert.IsType<IosImeBridge>(session.Platform.ImeBridge);
        iosIme.AttachResponderAdapter(responder);

        var specialKeys = new List<(VirtualKey Key, KeyModifiers Modifiers)>();
        iosIme.SpecialKeyPressed += (key, mods) => specialKeys.Add((key, mods));

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0xF101, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
        _ = session.RenderFrame(forceRender: true);

        // Focus <AdmInput> via touch -> activates IosImeBridge and forwards BecomeFirstResponder + caret rect.
        var inputNode = root.Input.InputNode;
        Assert.False(inputNode.IsNone);
        var inputBox = session.Arena.GetBoxModel(inputNode).BorderBox;
        Assert.True(inputBox.Width > 0f && inputBox.Height > 0f);
        var tapX = inputBox.X + 12f;
        var tapY = inputBox.Y + (inputBox.Height * 0.5f);

        session.DispatchTouch(new TouchPoint(1, tapX, tapY, 1f, TouchPhase.Began), timestampMs: 100);
        session.DispatchTouch(new TouchPoint(1, tapX, tapY, 1f, TouchPhase.Ended), timestampMs: 130);
        _ = session.RenderFrame(forceRender: true);

        Assert.Equal(inputNode, session.Context.Focus.FocusedNode);
        Assert.True(iosIme.IsTextInputActive);
        Assert.Equal(1, responder.BecomeCount);
        Assert.Equal(0, responder.ResignCount);
        Assert.True(responder.CaretNotifyCount >= 1);

        // SetMarkedText -> live preedit preview in session and <input>.
        iosIme.SetMarkedText("nihao", selectedLocation: 5);
        _ = session.RenderFrame(forceRender: true);
        Assert.True(iosIme.IsComposing);
        Assert.Equal("nihao", session.ActiveCompositionText);
        Assert.Equal("nihao", root.Input.ComposingPreview.Value);
        Assert.Equal("nihao", session.Arena.GetText(inputNode));

        // InsertText commits final CJK text and clears live preedit.
        iosIme.InsertText("你好");
        _ = session.RenderFrame(forceRender: true);
        Assert.False(iosIme.IsComposing);
        Assert.Equal(string.Empty, session.ActiveCompositionText);
        Assert.Equal(string.Empty, root.Input.ComposingPreview.Value);
        Assert.Equal("你好", root.Input.Value);
        Assert.Equal("你好", session.Arena.GetText(inputNode));

        // DeleteBackward dispatches VirtualKey.Backspace ("你好" -> "你").
        iosIme.DeleteBackward();
        _ = session.RenderFrame(forceRender: true);
        Assert.Equal("你", root.Input.Value);
        Assert.Equal("你", session.Arena.GetText(inputNode));

        // InsertText("\n") dispatches VirtualKey.Enter -> OnEnterPress fires, NO raw newline inserted.
        iosIme.InsertText("\n");
        _ = session.RenderFrame(forceRender: true);
        Assert.Equal(1, root.EnterPressCount);
        Assert.Equal("你", root.Input.Value);
        Assert.DoesNotContain("\n", root.Input.Value, StringComparison.Ordinal);
        Assert.Single(specialKeys);
        Assert.Equal(VirtualKey.Enter, specialKeys[0].Key);

        // Active marked text + InsertText("\r\n") unmarks first, then dispatches Enter.
        iosIme.SetMarkedText("ok", selectedLocation: 2);
        iosIme.InsertText("\r\n");
        _ = session.RenderFrame(forceRender: true);
        Assert.Equal(2, root.EnterPressCount);
        Assert.Equal("你ok", root.Input.Value);
        Assert.DoesNotContain("\r", root.Input.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", root.Input.Value, StringComparison.Ordinal);

        // EndTextInput forwards ResignFirstResponder and hides the virtual keyboard inset.
        session.Platform.IosHost!.SafeAreaObserver.OnKeyboardWillShow(336f, subtractBottomSafeArea: true);
        Assert.True(iosIme.IsKeyboardVisible);
        Assert.Equal(302f, iosIme.KeyboardHeight, precision: 2);

        iosIme.EndTextInput();
        Assert.False(iosIme.IsTextInputActive);
        Assert.False(iosIme.IsKeyboardVisible);
        Assert.Equal(0f, iosIme.KeyboardHeight, precision: 2);
        Assert.Equal(1, responder.ResignCount);
    }

    [Fact]
    public void IosSafeAreaObserver_SubtractedKeyboardAvoidsDoublePadding_AndUpdateHardwareSafeAreaFiresKeyboardInsetChanged()
    {
        // DynamicIslandPortrait has Bottom = 34pt; 336pt keyboard minus 34pt home indicator = 302pt net KeyboardHeight.
        var observer = new IosSafeAreaObserver(IosSafeAreaObserver.DynamicIslandPortrait);
        var keyboardEvents = new List<float>();
        observer.KeyboardInsetChanged += keyboardEvents.Add;

        const double windowHeight = 852.0;
        var keyboardEndFrame = new IosCgRect(x: 0.0, y: windowHeight - 336.0, width: 393.0, height: 336.0);
        observer.OnKeyboardWillChangeFrame(keyboardEndFrame, windowHeight, animationDurationMs: 250.0, subtractBottomSafeArea: true);

        Assert.Equal(34f, observer.CurrentSafeArea.Bottom, precision: 2);
        Assert.Equal(302f, observer.KeyboardHeight, precision: 2);
        Assert.Equal(302f, observer.CurrentSafeArea.KeyboardHeight, precision: 2);
        Assert.Equal(336f, observer.CurrentSafeArea.Bottom + observer.CurrentSafeArea.KeyboardHeight, precision: 2);
        Assert.Equal([302f], keyboardEvents);

        // Verify zero double-padding end-to-end inside WowUIMobileSession (RootPadding.Bottom == 336pt, not 370pt).
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.InitialSafeArea = IosSafeAreaObserver.DynamicIslandPortrait;
        });
        using (var app = builder.Build())
        using (var session = app.CreateSession())
        {
            session.Platform.IosHost!.SafeAreaObserver.OnKeyboardWillChangeFrame(
                keyboardEndFrame,
                windowHeight,
                animationDurationMs: 250.0,
                subtractBottomSafeArea: true);

            Assert.Equal(34f, session.SafeArea.Bottom, precision: 2);
            Assert.Equal(302f, session.SafeArea.KeyboardHeight, precision: 2);
            Assert.Equal(336f, session.RootPadding.Bottom, precision: 2);
            Assert.True(session.IsKeyboardVisible);
        }

        // UpdateHardwareSafeArea with explicit KeyboardHeight > 0 must raise KeyboardInsetChanged accurately.
        var hardwareObserver = new IosSafeAreaObserver(IosSafeAreaObserver.DynamicIslandPortrait);
        var hwKeyboardEvents = new List<float>();
        hardwareObserver.KeyboardInsetChanged += hwKeyboardEvents.Add;

        hardwareObserver.UpdateHardwareSafeArea(new SafeAreaInsets(Top: 59f, Right: 0f, Bottom: 34f, Left: 0f, KeyboardHeight: 280f));
        Assert.Equal(280f, hardwareObserver.KeyboardHeight, precision: 2);
        Assert.True(hardwareObserver.IsKeyboardVisible);
        Assert.Equal([280f], hwKeyboardEvents);

        // Re-applying same KeyboardHeight with different Top must not emit a duplicate KeyboardInsetChanged.
        hardwareObserver.UpdateHardwareSafeArea(new SafeAreaInsets(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f, KeyboardHeight: 280f));
        Assert.Single(hwKeyboardEvents);

        // Updating KeyboardHeight to a new value fires KeyboardInsetChanged again.
        hardwareObserver.UpdateHardwareSafeArea(new SafeAreaInsets(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f, KeyboardHeight: 300f));
        Assert.Equal([280f, 300f], hwKeyboardEvents);
    }

    [Fact]
    public void IosSurfaceHost_ZeroDimensionGuards_AttachFailureRollback_AndMobilePlatformHostParity()
    {
        // 1. AttachMetalView and OnSurfaceChanged with 0x0 / <= 0 defer cleanly without 1x1 collapse or minimize cache trim.
        var metalDriver = new FakeIosMetalLayerDriver();
        using (var host = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            InitialLogicalWidth = 393f,
            InitialLogicalHeight = 852f,
            InitialScaleFactor = 3f,
            MetalLayerDriver = metalDriver
        }))
        using (var backend = host.CreateRenderBackend())
        {
            host.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);

            host.AttachMetalView(0xD101, 0xD102, logicalWidth: 0f, logicalHeight: 0f, contentScaleFactor: 3f);
            host.AttachMetalView(0xD101, 0xD102, logicalWidth: -10f, logicalHeight: 852f, contentScaleFactor: 3f);
            host.AttachMetalView(0xD101, 0xD102, logicalWidth: 393f, logicalHeight: 0f, contentScaleFactor: 3f);
            host.AttachMetalView(0xD101, 0xD102, logicalWidth: float.NaN, logicalHeight: 852f, contentScaleFactor: 3f);
            host.OnSurfaceCreated(0xD102, physicalWidth: 0, physicalHeight: 0, scaleFactor: 3f);

            Assert.Equal(SurfaceState.None, host.SurfaceState);
            Assert.Null(host.DrawableSource);
            Assert.Equal((nint)0, host.MetalLayerHandle);
            Assert.Equal(0, host.SurfaceCreationCount);
            Assert.Equal(0, metalDriver.ConfigureCalls);

            // Attach with valid dimensions -> activates 1179x2556.
            host.AttachMetalView(0xD101, 0xD102, logicalWidth: 393f, logicalHeight: 852f, contentScaleFactor: 3f);
            Assert.Equal(SurfaceState.Active, host.SurfaceState);
            Assert.Equal(1179, host.PhysicalWidth);
            Assert.Equal(2556, host.PhysicalHeight);
            Assert.Equal(1, metalDriver.ConfigureCalls);
            Assert.False(backend.IsSurfaceMinimized);

            // OnSurfaceChanged with 0x0 / <= 0 defers cleanly: no 1x1 collapse and no minimize cache trim.
            host.OnSurfaceChanged(0, 0, 3f);
            host.OnSurfaceChanged(-1, 2556, 3f);
            host.OnSurfaceChanged(1179, 0, 3f);

            Assert.Equal(SurfaceState.Active, host.SurfaceState);
            Assert.Equal(1179, host.PhysicalWidth);
            Assert.Equal(2556, host.PhysicalHeight);
            Assert.Equal(1179, backend.SurfacePhysicalWidth);
            Assert.Equal(2556, backend.SurfacePhysicalHeight);
            Assert.Equal(0, metalDriver.ResizeCalls);
            Assert.False(backend.IsSurfaceMinimized);
        }

        // 2. OnSurfaceCreated attach failure rolls back cleanly: SurfaceState.Lost, zero leaked _drawableSource.
        var failingBridge = new FailingIosBackendBridge();
        var failingDriver = new FakeIosMetalLayerDriver();
        using (var failingHost = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            MetalLayerDriver = failingDriver,
            BackendBridge = failingBridge
        }))
        using (var backend = failingHost.CreateRenderBackend())
        {
            failingHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            Assert.Throws<InvalidOperationException>(() =>
                failingHost.OnSurfaceCreated(0xE201, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f));

            Assert.Equal(SurfaceState.Lost, failingHost.SurfaceState);
            Assert.Null(failingHost.DrawableSource);
            Assert.Equal((nint)0, failingHost.MetalLayerHandle);
            Assert.Equal(0, failingHost.SurfaceCreationCount);
            Assert.Equal(1, failingBridge.SurfaceDetachCount);
            Assert.True(failingHost.DisplayLink.IsPaused);

            Assert.NotNull(failingBridge.CapturedDrawableSource);
            Assert.True(failingBridge.CapturedDrawableSource!.IsBackgroundSuspended);
            Assert.False(failingBridge.CapturedDrawableSource.TryAcquireNextDrawable(out _, out _, out _));
        }

        // 3. MobilePlatformHost forwards iOS SurfaceDestroyed and SurfaceRecreated events (parity with Android).
        using (var iosPlatform = new MobilePlatformHost(TargetPlatformKind.IOS))
        {
            var destroyed = 0;
            var recreated = 0;
            iosPlatform.SurfaceDestroyed += () => destroyed++;
            iosPlatform.SurfaceRecreated += () => recreated++;

            iosPlatform.OnSurfaceCreated(0xF301, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
            Assert.Equal(0, destroyed);
            Assert.Equal(1, recreated);
            Assert.Equal(SurfaceState.Active, iosPlatform.SurfaceState);

            iosPlatform.OnSurfaceDestroyed();
            Assert.Equal(1, destroyed);
            Assert.Equal(1, recreated);
            Assert.Equal(SurfaceState.Lost, iosPlatform.SurfaceState);

            iosPlatform.OnSurfaceCreated(0xF302, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
            Assert.Equal(1, destroyed);
            Assert.Equal(2, recreated);
            Assert.Equal(SurfaceState.Active, iosPlatform.SurfaceState);
            Assert.Equal(2, iosPlatform.IosHost!.SurfaceCreationCount);
            Assert.Equal(1, iosPlatform.IosHost.SurfaceRecreationCount);
            Assert.Equal(1, iosPlatform.IosHost.SurfaceDestructionCount);
        }

        // Also verify MobilePlatformHost(IosSurfaceHost) overload forwards iOS surface lifecycle events.
        using (var wrappedIosHost = new IosSurfaceHost())
        using (var wrappedPlatform = new MobilePlatformHost(wrappedIosHost))
        {
            var destroyed = 0;
            var recreated = 0;
            wrappedPlatform.SurfaceDestroyed += () => destroyed++;
            wrappedPlatform.SurfaceRecreated += () => recreated++;

            wrappedPlatform.OnSurfaceCreated(0xF311, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
            wrappedPlatform.OnSurfaceDestroyed();
            wrappedPlatform.OnSurfaceCreated(0xF312, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);

            Assert.Equal(1, destroyed);
            Assert.Equal(2, recreated);
        }

        // 4. MobilePlatformHost.Permissions defaults to HeadlessMobilePermissionService and exposes injected service.
        using (var defaultIos = new MobilePlatformHost(TargetPlatformKind.IOS))
        using (var defaultAndroid = new MobilePlatformHost(TargetPlatformKind.Android))
        {
            Assert.IsType<HeadlessMobilePermissionService>(defaultIos.Permissions);
            Assert.Same(defaultIos.IosHost!.Permissions, defaultIos.Permissions);
            Assert.IsType<HeadlessMobilePermissionService>(defaultAndroid.Permissions);
            Assert.Same(defaultAndroid.AndroidHost!.Permissions, defaultAndroid.Permissions);
        }

        var injectedPermissions = new StubMobilePermissionService();
        using (var customIos = new MobilePlatformHost(TargetPlatformKind.IOS, safeArea: null, permissionService: injectedPermissions))
        using (var customAndroid = new MobilePlatformHost(TargetPlatformKind.Android, safeArea: null, permissionService: injectedPermissions))
        {
            Assert.Same(injectedPermissions, customIos.Permissions);
            Assert.Same(injectedPermissions, customIos.IosHost!.Permissions);
            Assert.Same(injectedPermissions, customAndroid.Permissions);
            Assert.Same(injectedPermissions, customAndroid.AndroidHost!.Permissions);
        }
    }

    [Fact]
    public void WowUIMobileSession_RenderFrame_SkipsWhenPausedStoppedOrDestroyed_AndResumesOnResumed()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.InitialSafeArea = IosSafeAreaObserver.DynamicIslandPortrait;
        });
        builder.UseAntDesignMobile(opts => opts.Locale = AdmLocale.EnUS);

        using var app = builder.Build();
        using var session = app.CreateSession<IosImeInputRoot>();

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0xF401, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);

        var initialFrame = session.RenderFrame(forceRender: true);
        Assert.False(initialFrame.Skipped);
        Assert.True(initialFrame.DrawCommands > 0);
        Assert.Equal(1, session.RenderedFrames);

        // On iOS, SurfaceState remains Active when entering background/paused states; RenderFrame must skip cleanly.
        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
        Assert.Equal(SurfaceState.Active, session.Platform.SurfaceState);
        Assert.Equal(default(FrameMetrics), session.RenderFrame(forceRender: true));
        Assert.Equal(1, session.RenderedFrames);

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
        Assert.Equal(SurfaceState.Active, session.Platform.SurfaceState);
        Assert.Equal(default(FrameMetrics), session.RenderFrame(forceRender: true));
        Assert.Equal(1, session.RenderedFrames);

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        Assert.Equal(default(FrameMetrics), session.RenderFrame(forceRender: true));
        Assert.Equal(1, session.RenderedFrames);

        // Returning to Resumed restores normal frame rendering.
        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        var resumedFrame = session.RenderFrame(forceRender: true);
        Assert.False(resumedFrame.Skipped);
        Assert.True(resumedFrame.DrawCommands > 0);
        Assert.Equal(2, session.RenderedFrames);
    }

    [Fact]
    public void IosDeploymentContracts_InfoPlistPrivacyKeysAndMetalAutoreleasePool_ArePresent()
    {
        var repoRoot = LocateRepositoryRoot();

        // 1. samples/WowUI.Demo.Mobile/Platforms/iOS/Info.plist declares required privacy keys & iPad orientations.
        var plistPath = Path.Combine(repoRoot, "samples", "WowUI.Demo.Mobile", "Platforms", "iOS", "Info.plist");
        Assert.True(File.Exists(plistPath), $"Expected iOS Info.plist at '{plistPath}'.");
        var plistDoc = XDocument.Load(plistPath);
        var dict = plistDoc.Root?.Element("dict");
        Assert.NotNull(dict);

        static XElement? FindPlistValue(XElement dictElement, string keyName)
        {
            var children = dictElement.Elements().ToList();
            for (var i = 0; i < children.Count - 1; i++)
            {
                if (children[i].Name.LocalName == "key"
                    && string.Equals(children[i].Value.Trim(), keyName, StringComparison.Ordinal))
                {
                    return children[i + 1];
                }
            }
            return null;
        }

        string[] requiredUsageKeys =
        [
            "NSCameraUsageDescription",
            "NSLocationWhenInUseUsageDescription",
            "NSPhotoLibraryUsageDescription"
        ];
        foreach (var key in requiredUsageKeys)
        {
            var valueElem = FindPlistValue(dict!, key);
            Assert.NotNull(valueElem);
            Assert.Equal("string", valueElem!.Name.LocalName);
            Assert.False(string.IsNullOrWhiteSpace(valueElem.Value), $"Expected non-empty usage description for '{key}'.");
        }

        var ipadOrientations = FindPlistValue(dict!, "UISupportedInterfaceOrientations~ipad");
        Assert.NotNull(ipadOrientations);
        Assert.Equal("array", ipadOrientations!.Name.LocalName);
        Assert.True(ipadOrientations.Elements("string").Any(), "Expected at least one iPad orientation in UISupportedInterfaceOrientations~ipad.");

        // 2. ImpellerRenderBackend wraps Metal frame & attach paths with AppleAutoreleasePoolScope.
        var backendPath = Path.Combine(repoRoot, "src", "WowUI.Rendering.Impeller", "ImpellerRenderBackend.cs");
        var backendSource = File.ReadAllText(backendPath);
        Assert.Contains("AppleAutoreleasePoolScope", backendSource, StringComparison.Ordinal);
        Assert.Contains("objc_autoreleasePoolPush", backendSource, StringComparison.Ordinal);
        Assert.Contains("objc_autoreleasePoolPop", backendSource, StringComparison.Ordinal);

        string[] metalCoreMethods =
        [
            "private void AttachMetalDrawableSourceCore(",
            "private void ReattachMetalDrawableSourceCore(",
            "private void ExecuteMetalFrameCore("
        ];
        foreach (var signature in metalCoreMethods)
        {
            var idx = backendSource.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"Expected method signature '{signature}' in ImpellerRenderBackend.cs.");
            var window = backendSource.Substring(idx, Math.Min(600, backendSource.Length - idx));
            Assert.Contains("AppleAutoreleasePoolScope.Enter()", window, StringComparison.Ordinal);
        }
    }

    // =========================================================================
    // 13. MOB-07a Fling Momentum + Auto-Fading Scrollbars & MOB-07b Clipboard/DeviceFeatures
    // =========================================================================

    [Fact]
    public void WowUIMobileSession_FlingMomentum_DecaysMonotonically_EmitsAutoFadingScrollbar_AndCancelsOnTouchAndIdle()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.Android;
            m.InitialSafeArea = new SafeAreaInsets(0f, 0f, 0f, 0f);
            m.EnableFlingMomentum = true;
            m.EnableAutoFadingScrollbars = true;
        });

        using var app = builder.Build();
        using var session = app.CreateSession<TallScrollableRoot>();
        var root = Assert.IsType<TallScrollableRoot>(session.RootComponent);

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0xF501, physicalWidth: 800, physicalHeight: 600, scaleFactor: 2f); // 400x300 logical
        var initialFrame = session.RenderFrame(forceRender: true);
        Assert.False(initialFrame.Skipped);

        var scrollBounds = session.Layout.GetScrollBounds(session.Arena, root.ScrollNode);
        Assert.Equal(900f, scrollBounds.MaxScrollY, precision: 1);
        Assert.False(session.IsFlingActive);
        Assert.False(session.Pipeline.HasActiveScrollIndicator);
        Assert.False(session.NeedsContinuousFrames);

        var impulses = new List<TouchScrollImpulse>();
        session.TouchRouter.ScrollImpulseGenerated += impulses.Add;

        // Fast upward touch pan + release -> emits TouchScrollImpulse with IsFling = true
        session.DispatchTouch(new TouchPoint(1, 200f, 260f, 1f, TouchPhase.Began), timestampMs: 100);
        session.DispatchTouch(new TouchPoint(1, 200f, 220f, 1f, TouchPhase.Moved), timestampMs: 116);
        session.DispatchTouch(new TouchPoint(1, 200f, 160f, 1f, TouchPhase.Moved), timestampMs: 132);
        session.DispatchTouch(new TouchPoint(1, 200f, 160f, 1f, TouchPhase.Ended), timestampMs: 136);

        Assert.Contains(impulses, static imp => imp.IsFling && imp.VelocityY < -1000f);
        Assert.True(session.IsFlingActive);
        Assert.True(session.NeedsContinuousFrames);
        Assert.True(session.Pipeline.HasActiveScrollIndicator);

        // Step 5 deterministic 16.6ms frames: verify monotonic ScrollOffsetY advance with strictly decaying momentum increments
        // AND verify the 3dp-wide rounded overlay scrollbar DrawRRect is emitted in DisplayList.
        var scrollbarRects = new List<LayoutRect>();
        var scrollbarLock = new object();
        void CaptureScrollbar(DisplayList dl)
        {
            var cmds = dl.Commands;
            for (var i = 0; i < cmds.Count; i++)
            {
                var cmd = cmds[i];
                if (cmd.Kind == DisplayListCommandKind.DrawRRect
                    && MathF.Abs(cmd.Rect.Width - 3f) < 0.05f
                    && MathF.Abs(cmd.Radius - 1.5f) < 0.05f
                    && cmd.Rect.X >= 390f
                    && cmd.Rect.Right <= 400f
                    && (cmd.ColorRgba & 0x00FFFFFFu) == 0x00808080u
                    && (cmd.ColorRgba >> 24) > 0)
                {
                    lock (scrollbarLock)
                    {
                        scrollbarRects.Add(cmd.Rect);
                    }
                }
            }
        }

        var prevOffset = LayoutStyleTable.GetScrollState(session.Arena, root.ScrollNode).ScrollOffsetY;
        var increments = new float[5];
        session.Backend.RasterFrameExecuting += CaptureScrollbar;
        try
        {
            for (var i = 0; i < increments.Length; i++)
            {
                var frame = session.RenderFrame(forceRender: false, deltaMs: 16.6);
                Assert.False(frame.Skipped);
                var currentOffset = LayoutStyleTable.GetScrollState(session.Arena, root.ScrollNode).ScrollOffsetY;
                var stepDelta = currentOffset - prevOffset;
                Assert.True(stepDelta > 0f, $"Expected frame {i} fling delta > 0, got {stepDelta:F3}.");
                increments[i] = stepDelta;
                prevOffset = currentOffset;
            }
            session.Backend.Flush();
        }
        finally
        {
            session.Backend.RasterFrameExecuting -= CaptureScrollbar;
        }

        for (var i = 1; i < increments.Length; i++)
        {
            Assert.True(
                increments[i] < increments[i - 1],
                $"Expected decaying fling momentum increments (frame {i - 1}={increments[i - 1]:F3}, frame {i}={increments[i]:F3}).");
        }

        lock (scrollbarLock)
        {
            Assert.NotEmpty(scrollbarRects);
            Assert.All(scrollbarRects, static r =>
            {
                Assert.Equal(3f, r.Width, precision: 2);
                Assert.True(r.Height >= 28f);
            });
        }

        // Dispatch TouchPhase.Began mid-fling -> cancels fling immediately!
        Assert.True(session.IsFlingActive);
        session.DispatchTouch(new TouchPoint(2, 200f, 150f, 1f, TouchPhase.Began), timestampMs: 300);
        Assert.False(session.IsFlingActive);
        session.DispatchTouch(new TouchPoint(2, 200f, 150f, 1f, TouchPhase.Ended), timestampMs: 330);

        // Advance idle frames (200ms x 7 = 1400ms > 600ms hold + 450ms fade):
        // scrollbar fades out cleanly and stops requesting continuous frames (zero wasted idle frames).
        for (var i = 0; i < 7; i++)
        {
            _ = session.RenderFrame(forceRender: false, deltaMs: 200.0);
        }

        Assert.False(session.Pipeline.HasActiveScrollIndicator);
        Assert.False(session.NeedsContinuousFrames);
        var idleFrame = session.RenderFrame(forceRender: false, deltaMs: 16.6);
        Assert.True(idleFrame.Skipped);
    }

    [Fact]
    public void MobilePlatformHost_AndroidClipboardAdapterAndDeviceFeaturesParity_WorkForDefaultAndInjectedServices()
    {
        // 1. AndroidClipboard wired via AndroidSurfaceHostOptions.ClipboardAdapter delegates SetText/TryGetText/Clear.
        var clipboardAdapter = new FakeAndroidClipboardAdapter();
        using (var androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions { ClipboardAdapter = clipboardAdapter }))
        using (var androidPlatform = new MobilePlatformHost(androidHost))
        {
            Assert.Same(androidHost.Clipboard, androidPlatform.Clipboard);

            Assert.False(androidPlatform.Clipboard.TryGetText(out var initialText));
            Assert.Equal(string.Empty, initialText);
            Assert.Equal(1, clipboardAdapter.GetCalls);

            Assert.True(androidPlatform.Clipboard.SetText("WowUI Mobile Clipboard"));
            Assert.Equal(1, clipboardAdapter.SetCalls);

            Assert.True(androidPlatform.Clipboard.TryGetText(out var roundTripped));
            Assert.Equal("WowUI Mobile Clipboard", roundTripped);
            Assert.Equal(2, clipboardAdapter.GetCalls);

            Assert.True(androidPlatform.Clipboard.Clear());
            Assert.Equal(1, clipboardAdapter.ClearCalls);

            Assert.False(androidPlatform.Clipboard.TryGetText(out var afterClear));
            Assert.Equal(string.Empty, afterClear);
            Assert.Equal(3, clipboardAdapter.GetCalls);
        }

        // 2. MobilePlatformHost.DeviceFeatures exposes default HeadlessMobileDeviceFeatureService on both Android & iOS.
        using (var defaultAndroid = new MobilePlatformHost(TargetPlatformKind.Android))
        using (var defaultIos = new MobilePlatformHost(TargetPlatformKind.IOS))
        {
            Assert.IsType<HeadlessMobileDeviceFeatureService>(defaultAndroid.DeviceFeatures);
            Assert.Same(defaultAndroid.AndroidHost!.DeviceFeatures, defaultAndroid.DeviceFeatures);
            Assert.IsType<HeadlessMobileDeviceFeatureService>(defaultIos.DeviceFeatures);
            Assert.Same(defaultIos.IosHost!.DeviceFeatures, defaultIos.DeviceFeatures);
        }

        // 3. Custom injected IMobileDeviceFeatureService is surfaced cleanly on both Android & iOS without disposing caller-owned instance.
        var customAndroidDevice = new StubMobileDeviceFeatureService();
        var customIosDevice = new StubMobileDeviceFeatureService();
        using (var customAndroidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions { DeviceService = customAndroidDevice }))
        using (var customAndroidPlatform = new MobilePlatformHost(customAndroidHost))
        using (var customIosHost = new IosSurfaceHost(new IosSurfaceHostOptions { DeviceService = customIosDevice }))
        using (var customIosPlatform = new MobilePlatformHost(customIosHost))
        {
            Assert.Same(customAndroidDevice, customAndroidHost.DeviceFeatures);
            Assert.Same(customAndroidDevice, customAndroidPlatform.DeviceFeatures);
            Assert.Same(customIosDevice, customIosHost.DeviceFeatures);
            Assert.Same(customIosDevice, customIosPlatform.DeviceFeatures);
        }

        Assert.Equal(0, customAndroidDevice.DisposeCalls);
        Assert.Equal(0, customIosDevice.DisposeCalls);
    }

    [Fact]
    public void ScrollPipelineAndTouchPan_SnapScrollTransformToPhysicalPixels_SuppressPanHoverMove_AndSkipHoldFrames()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.Android;
            m.InitialSafeArea = new SafeAreaInsets(0f, 0f, 0f, 0f);
            m.EnableFlingMomentum = false;
            m.EnableAutoFadingScrollbars = true;
        });

        using var app = builder.Build();
        using var session = app.CreateSession<TallScrollableRoot>();
        var root = Assert.IsType<TallScrollableRoot>(session.RootComponent);

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0xF603, physicalWidth: 1200, physicalHeight: 900, scaleFactor: 3f); // 400x300 @ 3x
        _ = session.RenderFrame(forceRender: true);

        // 1. Sub-pixel ScrollOffsetY snaps PushTransform to exact integer physical pixels (40.251px -> 40px = 40/3 dp)
        // while preserving full float ScrollOffsetY precision in LayoutStyleTable.
        Assert.True(LayoutStyleTable.SetScrollOffset(session.Arena, root.ScrollNode, 0f, 13.417f));
        session.Pipeline.NotifyScrollActivity(root.ScrollNode);

        float? capturedTranslateY = null;
        var captureLock = new object();
        void CaptureTransform(DisplayList dl)
        {
            var cmds = dl.Commands;
            for (var i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].Kind == DisplayListCommandKind.PushTransform && cmds[i].Rect.Y < 0f)
                {
                    lock (captureLock)
                    {
                        capturedTranslateY = cmds[i].Rect.Y;
                    }
                    break;
                }
            }
        }

        session.Backend.RasterFrameExecuting += CaptureTransform;
        try
        {
            var scrollFrame = session.RenderFrame(forceRender: false, deltaMs: 8.33);
            Assert.False(scrollFrame.Skipped);
            session.Backend.Flush();
        }
        finally
        {
            session.Backend.RasterFrameExecuting -= CaptureTransform;
        }

        Assert.Equal(13.417f, LayoutStyleTable.GetScrollState(session.Arena, root.ScrollNode).ScrollOffsetY, precision: 3);
        Assert.NotNull(capturedTranslateY);
        Assert.Equal(-40f / 3f, capturedTranslateY!.Value, precision: 4);

        // 2. During the 600ms constant-opacity scrollbar hold window with no scroll/dirty changes,
        // idle frames are skipped (zero wasted GPU redraws) while HasActiveScrollIndicator remains true.
        var holdFrame = session.RenderFrame(forceRender: false, deltaMs: 16.6);
        Assert.True(holdFrame.Skipped);
        Assert.True(session.Pipeline.HasActiveScrollIndicator);

        // 3. During touch pan without pointer capture, TouchInputRouter suppresses hover PointerMove while emitting Scroll.
        var panHoverMoves = 0;
        var panScrolls = 0;
        session.Arena.AddEventListener(root.ScrollNode, EventKind.PointerMove, _ =>
        {
            if (session.TouchRouter.GestureState == TouchGestureState.Panning)
            {
                panHoverMoves++;
            }
        });
        session.Arena.AddEventListener(root.ScrollNode, EventKind.Scroll, _ => panScrolls++);

        session.DispatchTouch(new TouchPoint(7, 200f, 240f, 1f, TouchPhase.Began), timestampMs: 100);
        session.DispatchTouch(new TouchPoint(7, 200f, 210f, 1f, TouchPhase.Moved), timestampMs: 116); // enters Panning
        session.DispatchTouch(new TouchPoint(7, 200f, 170f, 1f, TouchPhase.Moved), timestampMs: 132); // already Panning
        session.DispatchTouch(new TouchPoint(7, 200f, 130f, 1f, TouchPhase.Moved), timestampMs: 148); // already Panning
        session.DispatchTouch(new TouchPoint(7, 200f, 130f, 1f, TouchPhase.Ended), timestampMs: 164);

        Assert.Equal(0, panHoverMoves);
        Assert.True(panScrolls >= 3);
    }

    [Fact]
    public void Mob08a_MobileSynthAudioGenerator_AndIosClipboardAdapterAndSourceContracts_AreComplete()
    {
        // 1. Shared zero-allocation 44.1kHz PCM synth generates valid bounded waveforms across all 3 presets.
        var floatBuf = new float[2048];
        var pcm16Buf = new short[2048];
        foreach (var preset in new[] { MobileAudioPreset.Melody, MobileAudioPreset.AmbientPad, MobileAudioPreset.Chime })
        {
            Assert.True(MobileSynthAudioGenerator.GetCanonicalSampleCount(preset) >= 20_000);

            Array.Clear(floatBuf);
            Array.Clear(pcm16Buf);
            MobileSynthAudioGenerator.FillFloatSamples(preset, floatBuf, startSampleIndex: 512);
            MobileSynthAudioGenerator.FillPcm16Samples(preset, pcm16Buf, startSampleIndex: 512);

            var peakFloat = 0f;
            var peakShort = 0;
            for (var i = 0; i < floatBuf.Length; i++)
            {
                Assert.True(float.IsFinite(floatBuf[i]));
                Assert.InRange(floatBuf[i], -1f, 1f);
                peakFloat = MathF.Max(peakFloat, MathF.Abs(floatBuf[i]));
                peakShort = Math.Max(peakShort, Math.Abs((int)pcm16Buf[i]));
            }

            Assert.True(peakFloat > 0.1f, $"Preset {preset} produced near-silent float PCM ({peakFloat}).");
            Assert.True(peakShort > 3000, $"Preset {preset} produced near-silent PCM16 ({peakShort}).");
        }

        // Chime cleanly outputs silence beyond ChimeSampleCount.
        var tail = new float[64];
        MobileSynthAudioGenerator.FillFloatSamples(MobileAudioPreset.Chime, tail, startSampleIndex: MobileSynthAudioGenerator.ChimeSampleCount);
        Assert.All(tail, static s => Assert.Equal(0f, s));

        // 2. IosSurfaceHostOptions.ClipboardAdapter wires deterministically into IosSurfaceHost.Clipboard & MobilePlatformHost.Clipboard.
        var fakeIosClipboard = new FakeIosClipboardAdapter();
        using (var iosHost = new IosSurfaceHost(new IosSurfaceHostOptions { ClipboardAdapter = fakeIosClipboard }))
        using (var iosPlatform = new MobilePlatformHost(iosHost))
        {
            Assert.Same(iosHost.Clipboard, iosPlatform.Clipboard);
            Assert.False(iosPlatform.Clipboard.TryGetText(out _));
            Assert.True(iosPlatform.Clipboard.SetText("WowUI iOS Pasteboard"));
            Assert.True(iosPlatform.Clipboard.TryGetText(out var roundTrip));
            Assert.Equal("WowUI iOS Pasteboard", roundTrip);
            Assert.True(iosPlatform.Clipboard.Clear());
            Assert.False(iosPlatform.Clipboard.TryGetText(out _));
        }

        // 3. Static source contracts guarding Xcode 27 / .NET 11 iOS CI build cleanliness & native parity.
        var repoRoot = FindRepoRoot();
        var notifSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Ios", "IosPlatformNotificationAdapter.cs"));
        Assert.Contains("UNNotificationInterruptionLevel.Passive2", notifSrc, StringComparison.Ordinal);
        Assert.Contains("UNNotificationInterruptionLevel.TimeSensitive2", notifSrc, StringComparison.Ordinal);
        Assert.Contains("UNNotificationInterruptionLevel.Active2", notifSrc, StringComparison.Ordinal);

        var permSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Ios", "IosMobilePermissionService.cs"));
        Assert.DoesNotContain("CanOpenUrl(", permSrc, StringComparison.Ordinal);
        Assert.Contains("_locationManager.WeakDelegate = null", permSrc, StringComparison.Ordinal);

        var metalViewSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Ios", "WowUiIosMetalView.cs"));
        Assert.Contains("CA1010", metalViewSrc, StringComparison.Ordinal);

        var vcSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Mobile", "Ios", "WowUiIosViewController.cs"));
        Assert.Contains("CA1010", vcSrc, StringComparison.Ordinal);
        Assert.Contains("transitionContext =>", vcSrc, StringComparison.Ordinal);

        var clipSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Ios", "IosPlatformClipboardAdapter.cs"));
        Assert.Contains("UIPasteboard.General", clipSrc, StringComparison.Ordinal);

        var devSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Ios", "IosMobileDeviceService.cs"));
        Assert.Contains("AVAudioEngine", devSrc, StringComparison.Ordinal);
        Assert.Contains("AVAudioPlayerNode", devSrc, StringComparison.Ordinal);
        Assert.Contains("UIImagePickerController", devSrc, StringComparison.Ordinal);
        Assert.Contains("AttachPresenter(", devSrc, StringComparison.Ordinal);

        var sceneSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Mobile", "Ios", "WowUiIosSceneDelegate.cs"));
        Assert.Contains("CreateClipboardAdapter()", sceneSrc, StringComparison.Ordinal);
        Assert.Contains("AttachPresenter(() => RootController)", sceneSrc, StringComparison.Ordinal);
    }

    private sealed class FakeIosClipboardAdapter : IIosClipboardAdapter
    {
        private string? _text;
        public bool TryGetString(out string text)
        {
            if (_text is null)
            {
                text = string.Empty;
                return false;
            }
            text = _text;
            return true;
        }
        public bool SetString(string text) { _text = text; return true; }
        public bool Clear() { _text = null; return true; }
    }

    [Fact]
    public void Mob08b_AxisLockOverscrollPinchZoomAndHaptics_WorkEndToEnd()
    {
        var haptics = new HeadlessMobileHapticsService();
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.Android;
            m.InitialSafeArea = new SafeAreaInsets(0f, 0f, 0f, 0f);
            m.EnableFlingMomentum = true;
            m.EnableOverscrollBounce = true;
            m.HapticsService = haptics;
        });

        using var app = builder.Build();
        using var session = app.CreateSession<TallScrollableRoot>();
        var root = Assert.IsType<TallScrollableRoot>(session.RootComponent);

        Assert.Same(haptics, app.Services.GetService(typeof(IMobileHapticsService)));
        Assert.Same(haptics, MobileHapticsAmbient.TryGet(session.Arena));

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0xF801, physicalWidth: 800, physicalHeight: 600, scaleFactor: 2f); // 400x300
        _ = session.RenderFrame(forceRender: true);

        // 1. Axis lock: horizontal-dominant diagonal drag locks Horizontal and zeroes vertical scroll delta.
        var wheelDeltas = new List<MouseWheelEvent>();
        session.TouchRouter.ScrollWheelGenerated += wheelDeltas.Add;

        session.DispatchTouch(new TouchPoint(1, 100f, 150f, 1f, TouchPhase.Began), timestampMs: 100);
        session.DispatchTouch(new TouchPoint(1, 140f, 165f, 1f, TouchPhase.Moved), timestampMs: 116); // |dx|=40 >= |dy|*1.15
        Assert.Equal(TouchPanAxisLock.Horizontal, session.TouchRouter.ActivePanAxis);
        Assert.NotEmpty(wheelDeltas);
        Assert.Equal(0f, wheelDeltas[^1].DeltaY, precision: 3);
        Assert.Equal(0f, LayoutStyleTable.GetScrollState(session.Arena, root.ScrollNode).ScrollOffsetY, precision: 2);
        session.DispatchTouch(new TouchPoint(1, 140f, 165f, 1f, TouchPhase.Ended), timestampMs: 132);
        Assert.Equal(TouchPanAxisLock.None, session.TouchRouter.ActivePanAxis);

        // 2. Overscroll rubber-band at top (ScrollOffsetY == 0, pulling finger downward) stretches visually & springs back to 0 on lift.
        session.DispatchTouch(new TouchPoint(2, 200f, 100f, 1f, TouchPhase.Began), timestampMs: 200);
        session.DispatchTouch(new TouchPoint(2, 200f, 160f, 1f, TouchPhase.Moved), timestampMs: 216);
        session.DispatchTouch(new TouchPoint(2, 200f, 220f, 1f, TouchPhase.Moved), timestampMs: 232);
        Assert.Equal(TouchPanAxisLock.Vertical, session.TouchRouter.ActivePanAxis);
        Assert.True(session.ActiveOverscrollOffsetY > 5f, $"Expected positive top overscroll, got {session.ActiveOverscrollOffsetY:F2}.");

        session.DispatchTouch(new TouchPoint(2, 200f, 220f, 1f, TouchPhase.Ended), timestampMs: 248);
        Assert.True(session.IsOverscrollRebounding);
        Assert.True(session.NeedsContinuousFrames);

        var peakOverscroll = session.ActiveOverscrollOffsetY;
        for (var i = 0; i < 40 && session.IsOverscrollRebounding; i++)
        {
            _ = session.RenderFrame(forceRender: false, deltaMs: 16.6);
        }
        Assert.False(session.IsOverscrollRebounding);
        Assert.Equal(0f, session.ActiveOverscrollOffsetY, precision: 2);
        Assert.True(peakOverscroll > 5f);

        // 3. Two-finger pinch dispatches bubbling EventKind.PinchZoom onto the hit node.
        var pinchEvents = new List<float>();
        session.Arena.AddEventListener(root.ScrollNode, EventKind.PinchZoom, e => pinchEvents.Add(e.ScaleDelta));
        session.DispatchTouches(
        [
            new TouchPoint(10, 150f, 150f, 1f, TouchPhase.Began),
            new TouchPoint(11, 250f, 150f, 1f, TouchPhase.Began)
        ], timestampMs: 500);
        session.DispatchTouches(
        [
            new TouchPoint(10, 100f, 150f, 1f, TouchPhase.Moved),
            new TouchPoint(11, 300f, 150f, 1f, TouchPhase.Moved)
        ], timestampMs: 516);
        Assert.NotEmpty(pinchEvents);
        var cumulativePinch = 1f;
        for (var i = 0; i < pinchEvents.Count; i++)
        {
            cumulativePinch *= pinchEvents[i];
        }
        Assert.Equal(2.0f, cumulativePinch, precision: 2);

        // 4. Haptics ambient triggers cleanly and respects IsEnabled mute switch.
        Assert.True(MobileHapticsAmbient.Trigger(session.Arena, MobileHapticFeedbackKind.MediumImpact));
        Assert.Equal(MobileHapticFeedbackKind.MediumImpact, haptics.LastKind);
        haptics.IsEnabled = false;
        Assert.False(MobileHapticsAmbient.Trigger(session.Arena, MobileHapticFeedbackKind.Success));
        Assert.Equal(1, haptics.TriggerCount);
    }

    [Fact]
    public async Task Mob08c_DeepLinkNormalizerRouterDispatchStateRestorationAndFileShareDi_WorkEndToEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        // 1. MobileDeepLinkNormalizer handles custom schemes, https App/Universal Links, and plain route paths.
        Assert.Equal("/detail/impeller?tab=1", MobileDeepLinkNormalizer.NormalizeToRoutePath("wowui://detail/impeller?tab=1"));
        Assert.Equal("/charts?mode=trend", MobileDeepLinkNormalizer.NormalizeToRoutePath("https://wowui.dev/charts?mode=trend"));
        Assert.Equal("/device", MobileDeepLinkNormalizer.NormalizeToRoutePath("/device"));
        Assert.Null(MobileDeepLinkNormalizer.NormalizeToRoutePath("   "));

        // 2. WowUIMobileApplication registers IFileDialogService and IMobileShareService in DI and FileDialogAmbient.
        var fileDialogs = new InMemoryFileDialogService();
        fileDialogs.EnqueueOpenFiles(new SelectedFileInfo("/tmp/report.pdf", "report.pdf", 4096));
        var shareService = new HeadlessMobileShareService();

        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.Android;
            m.FileDialogService = fileDialogs;
            m.ShareService = shareService;
        });

        using var app = builder.Build();
        using var session = app.CreateSession();
        Assert.Same(fileDialogs, app.Services.GetService(typeof(IFileDialogService)));
        Assert.Same(shareService, app.Services.GetService(typeof(IMobileShareService)));
        Assert.Same(fileDialogs, FileDialogAmbient.TryGet(session.Arena));

        var picked = await fileDialogs.ShowOpenFileDialogAsync(cancellationToken: ct);
        Assert.Single(picked);
        Assert.Equal("report.pdf", picked[0].Name);

        var shared = await shareService.ShareAsync(new MobileShareRequest(Text: "Hello WowUI", Url: "wowui://detail/impeller"), ct);
        Assert.True(shared);
        Assert.Equal("Hello WowUI", shareService.LastRequest?.Text);

        // 3. Decoupled Deep Link routing + route restoration snapshot via Demo.Mobile MobileShowcaseHost.
        using var showcase = new WowUI.Demo.Mobile.MobileShowcaseHost(TargetPlatformKind.Android);
        Assert.Equal("/home", showcase.Session.CaptureRestorationRoutePath());
        Assert.True(showcase.Session.HandleDeepLink("wowui://detail/vulkan"));
        _ = showcase.RenderFrame(forceRender: true);
        Assert.True(showcase.App.IsDetailRoute.Value);
        Assert.Equal("vulkan", showcase.App.DetailTopic.Value);
        Assert.Equal("/detail/vulkan", showcase.Session.CaptureRestorationRoutePath());

        // Simulating Android OnSaveInstanceState -> OnCreate restoration navigates directly to the saved route.
        var savedRoute = showcase.Session.CaptureRestorationRoutePath();
        Assert.True(showcase.HandleBackNavigation());
        Assert.Equal("/home", showcase.Session.CaptureRestorationRoutePath());
        Assert.True(showcase.Session.HandleDeepLink(savedRoute));
        Assert.Equal("/detail/vulkan", showcase.Session.CaptureRestorationRoutePath());
    }

    [Fact]
    public void Mob08d_MobileTalkBackAndVoiceOverBridges_ProjectSemanticsZeroCostWhenInactiveAndHandleActions()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "A11yRoot");
        var btn = arena.CreateNode(ElementTag.Button, "ActionBtn");
        arena.AppendChild(root, btn);
        arena.GetBoxModel(root).BorderBox = new LayoutRect(0, 0, 390, 844);
        arena.GetBoxModel(btn).BorderBox = new LayoutRect(16, 80, 200, 48);
        SemanticsTree.SetSemantics(arena, btn, role: SemanticsRole.Button, name: "Share Report", isEnabled: true);

        var clicked = 0;
        arena.AddEventListener(btn, EventKind.Click, _ => clicked++);

        // 1. Android TalkBack bridge: zero snapshot builds while inactive; projects virtual view + executes Click action when active.
        using var androidBridge = new AndroidAccessibilityBridge(() => 3f);
        androidBridge.Attach(arena, root);
        androidBridge.NotifyTreeChanged();
        Assert.Equal(0, androidBridge.SnapshotBuildCount);

        androidBridge.SetClientActive(true);
        var btnVid = AndroidAccessibilityBridge.ToVirtualViewId(btn);
        Assert.True(androidBridge.TryCreateAccessibilityNodeInfo(btnVid, out var nodeInfo));
        Assert.Equal("android.widget.Button", nodeInfo.ClassName);
        Assert.Equal("Share Report", nodeInfo.ContentDescription ?? nodeInfo.Text);
        Assert.True(nodeInfo.IsClickable);
        Assert.Equal(48f, nodeInfo.BoundsInScreenPx.X, precision: 1); // 16dp * 3x
        Assert.True(androidBridge.PerformAction(btnVid, AndroidAccessibilityAction.Click));
        Assert.Equal(1, clicked);

        // 2. iOS VoiceOver bridge: zero snapshot builds while inactive; projects UIAccessibilityElement + executes AccessibilityActivate when active.
        using var iosBridge = new IosAccessibilityBridge();
        iosBridge.Attach(arena, root);
        iosBridge.NotifyTreeChanged();
        Assert.Equal(0, iosBridge.SnapshotBuildCount);

        iosBridge.SetClientActive(true);
        var elements = iosBridge.BuildAccessibilityElements();
        var btnEl = Assert.Single(elements, e => e.NodeId == btn);
        Assert.Equal("Share Report", btnEl.AccessibilityLabel);
        Assert.True((btnEl.Traits & IosAccessibilityTraits.Button) != 0);
        Assert.True(btnEl.IsAccessibilityElement);
        Assert.True(iosBridge.AccessibilityActivate(btn));
        Assert.Equal(2, clicked);

        // 3. Static source contracts verify native OS TalkBack AccessibilityNodeProvider & VoiceOver UIAccessibilityElement wiring.
        var repoRoot = FindRepoRoot();
        var androidViewSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Android", "WowUiAndroidSurfaceView.cs"));
        Assert.Contains("override AccessibilityNodeProvider?", androidViewSrc, StringComparison.Ordinal);
        Assert.Contains("WowUiAccessibilityNodeProvider", androidViewSrc, StringComparison.Ordinal);

        var iosViewSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Ios", "WowUiIosMetalView.cs"));
        Assert.Contains("SyncAccessibilityElementsIfActive()", iosViewSrc, StringComparison.Ordinal);
        Assert.Contains("UIAccessibility.IsVoiceOverRunning", iosViewSrc, StringComparison.Ordinal);
        Assert.Contains("UIAccessibilityElement", iosViewSrc, StringComparison.Ordinal);
    }

    [Fact]
    public void Mob08e_MobileDeveloperTools_StartsRemoteServerOnEphemeralPortAndTrimsWhenUnsupported()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m => m.Platform = TargetPlatformKind.Android);
        builder.UseDeveloperTools(opts => opts.RemoteServerPort = 0);

        using var app = builder.Build();
        using var session = app.CreateSession<TallScrollableRoot>();
        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0xF805, 800, 600, 2f);
        _ = session.RenderFrame(forceRender: true);

        if (WowUI.DevTools.DevToolsFeature.IsSupported)
        {
            Assert.True(session.DeveloperTools.IsDevToolsEnabled);
            Assert.NotNull(session.TryGetDevToolsAgent());
            Assert.False(string.IsNullOrWhiteSpace(session.DeveloperTools.RemoteEndpointUrl));
            Assert.StartsWith("http://127.0.0.1:", session.DeveloperTools.RemoteEndpointUrl, StringComparison.Ordinal);
        }
        else
        {
            Assert.False(session.DeveloperTools.IsDevToolsEnabled);
            Assert.Null(session.TryGetDevToolsAgent());
            Assert.Null(session.DeveloperTools.RemoteEndpointUrl);
        }
    }

    private static NodeId FindNodeByText(NodeArena arena, NodeId current, string expectedText)
    {
        if (current.IsNone || !arena.IsAlive(current))
        {
            return NodeId.None;
        }

        if (string.Equals(arena.GetText(current), expectedText, StringComparison.Ordinal))
        {
            return current;
        }

        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNodeByText(arena, child, expectedText);
            if (!found.IsNone)
            {
                return found;
            }
            child = arena.GetTopology(child).NextSibling;
        }

        return NodeId.None;
    }
}
