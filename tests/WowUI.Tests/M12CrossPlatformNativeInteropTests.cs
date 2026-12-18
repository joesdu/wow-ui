using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Platform.Mobile.Android;
using WowUI.Platform.Mobile.Ios;
using Xunit;

namespace WowUI.Tests;

public sealed class M12CrossPlatformNativeInteropTests
{
    [Fact]
    public void ObjCRuntime_PlatformGuards_ThrowPlatformNotSupportedOffMacOs()
    {
        if (OperatingSystem.IsMacOS())
        {
            return;
        }

        Assert.Throws<PlatformNotSupportedException>(() => ObjCRuntime.Retain(1));
        Assert.Throws<PlatformNotSupportedException>(() => ObjCRuntime.Release(1));
        Assert.Throws<PlatformNotSupportedException>(() => ObjCRuntime.PushAutoreleasePool());
        Assert.Throws<PlatformNotSupportedException>(() => ObjCRuntime.PopAutoreleasePool(1));
        Assert.Throws<PlatformNotSupportedException>(() => ObjCRuntime.SendCGRect(1, 1));
    }

    [Fact]
    public void LinuxNotificationCenter_BuildArguments_GuardsLeadingDashAndQuotesGVariantStrings()
    {
        var req = new NotificationRequest
        {
            Title = "-5°C Alert",
            Body = "--force 'check' \\path",
            IconPath = "-icon",
            ChannelId = "ops'alert"
        };

        var notifySendArgs = LinuxNotificationCenter.BuildNotifySendArguments("WowUI", 3u, req);
        var sepIndex = -1;
        for (var i = 0; i < notifySendArgs.Count; i++)
        {
            if (notifySendArgs[i] == "--")
            {
                sepIndex = i;
                break;
            }
        }

        Assert.True(sepIndex >= 0, "notify-send arguments must include '--' before positional title/body.");
        Assert.Equal("-5°C Alert", notifySendArgs[sepIndex + 1]);
        Assert.Equal("--force 'check' \\path", notifySendArgs[sepIndex + 2]);

        var gdbusArgs = LinuxNotificationCenter.BuildGdbusNotifyArguments("WowUI", 3u, req);
        var gdbusSep = -1;
        for (var i = 0; i < gdbusArgs.Count; i++)
        {
            if (gdbusArgs[i] == "--")
            {
                gdbusSep = i;
                break;
            }
        }

        Assert.True(gdbusSep >= 0, "gdbus call arguments must include '--' before GVariant positional args.");
        Assert.Equal("'WowUI'", gdbusArgs[gdbusSep + 1]);
        Assert.Equal("3", gdbusArgs[gdbusSep + 2]);
        Assert.Equal("'-icon'", gdbusArgs[gdbusSep + 3]);
        Assert.Equal("'-5°C Alert'", gdbusArgs[gdbusSep + 4]);
        Assert.Equal("'--force \\'check\\' \\\\path'", gdbusArgs[gdbusSep + 5]);
    }

    [Fact]
    public void LinuxSystemTrayIcon_WithoutCustomDriver_DoesNotFakeVisibleState()
    {
        using var tray = new LinuxSystemTrayIcon("WowUI");
        Assert.False(tray.IsSupported);
        Assert.Equal(LinuxTrayBackendKind.None, tray.BackendKind);
        Assert.False(tray.Show());
        Assert.False(tray.IsVisible);
    }

    [Fact]
    public void AndroidOpenGlesSurfaceProvider_AttachWindowSurface_CleansUpSurfaceWhenMakeCurrentFails()
    {
        var driver = new FlakyMakeCurrentAndroidDriver { AllowMakeCurrent = false };
        using var provider = new AndroidOpenGlesSurfaceProvider(driver);

        // First attach fails at MakeCurrent(): surface must be destroyed immediately while context stays alive.
        Assert.False(provider.AttachWindowSurface(new nint(0x1234)));
        Assert.True(provider.HasEglContext);
        Assert.False(provider.HasWindowSurface);
        Assert.Equal(1, driver.CreatedSurfaces);
        Assert.Equal(1, driver.DestroyedSurfaces);

        // Subsequent attach once MakeCurrent() succeeds should reuse the live context cleanly.
        driver.AllowMakeCurrent = true;
        Assert.True(provider.AttachWindowSurface(new nint(0x1234)));
        Assert.True(provider.HasWindowSurface);
        Assert.Equal(2, driver.CreatedSurfaces);
        Assert.Equal(1, driver.DestroyedSurfaces);
        Assert.Equal(1, driver.ReleaseCurrentCalls);
    }

    [Fact]
    public async Task IosNotificationCenter_DeniedPermission_RejectsDelivery()
    {
        var adapter = new DeniedIosNotificationAdapter();
        using var center = new IosNotificationCenter(adapter);

        var status = await center.RequestPermissionAsync();
        Assert.Equal(NotificationPermissionStatus.Denied, status);

        var result = await center.ShowAsync(new NotificationRequest
        {
            Id = "ios-denied-1",
            Title = "Blocked",
            Body = "Should not deliver"
        });

        Assert.False(result.Succeeded);
        Assert.Equal(0, adapter.AddCount);
    }

    [Fact]
    public void CrossPlatformNativeInterop_SourceGuards_AreInPlaceForNonWindowsTargets()
    {
        var repoRoot = FindRepoRoot();

        // macOS window retain/release + window check + Cmd+H isHidden guard
        var macWin = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Desktop", "MacOs", "MacOsNativeWindow.cs"));
        Assert.Contains("ObjCRuntime.Retain(ev)", macWin, StringComparison.Ordinal);
        Assert.Contains("ObjCRuntime.Release(_lastMouseDownEvent)", macWin, StringComparison.Ordinal);
        Assert.Contains("ObjCRuntime.Sel(\"isHidden\")", macWin, StringComparison.Ordinal);

        // macOS tray detached menu popup + no nil block authorization crash
        var macTray = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Desktop", "MacOs", "MacOsSystemTrayIcon.cs"));
        Assert.Contains("popUpStatusItemMenu:", macTray, StringComparison.Ordinal);

        var macNotif = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Desktop", "MacOs", "MacOsNotificationCenter.cs"));
        Assert.DoesNotContain("requestAuthorizationWithOptions:completionHandler:\"), opts, 0", macNotif, StringComparison.Ordinal);

        // macOS Metal drawable lock + actual texture dimensions
        var macMetal = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Desktop", "MacOs", "MacOsMetalDrawableSource.cs"));
        Assert.Contains("lock (_captureLock)", macMetal, StringComparison.Ordinal);
        Assert.Contains("ObjCRuntime.Sel(\"texture\")", macMetal, StringComparison.Ordinal);

        // iOS clipboard empty NSArray clear + no nil block authorization crash
        var iosClip = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Ios", "IosClipboard.cs"));
        Assert.Contains("setItems:", iosClip, StringComparison.Ordinal);
        Assert.DoesNotContain("setString:\"), 0", iosClip, StringComparison.Ordinal);

        var iosNotif = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Ios", "IosNotificationCenter.cs"));
        Assert.DoesNotContain("requestAuthorizationWithOptions:completionHandler:\"), opts, 0", iosNotif, StringComparison.Ordinal);

        // Wayland thread-safe prepare_read/read_events/cancel_read + buffer scale + toplevel states + non-null types
        var wayland = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Desktop", "Linux", "LinuxWaylandWindow.cs"));
        Assert.Contains("wl_display_prepare_read", wayland, StringComparison.Ordinal);
        Assert.Contains("wl_display_read_events", wayland, StringComparison.Ordinal);
        Assert.Contains("wl_display_cancel_read", wayland, StringComparison.Ordinal);
        Assert.Contains("ApplyToplevelStates", wayland, StringComparison.Ordinal);
        Assert.Contains("WlSurfaceSetBufferScaleOpcode", wayland, StringComparison.Ordinal);
        Assert.DoesNotContain("Types = null", wayland, StringComparison.Ordinal);

        // X11 root pointer update on ButtonPress
        var x11 = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Desktop", "Linux", "LinuxX11Window.cs"));
        Assert.Contains("ButtonPressEventType", x11, StringComparison.Ordinal);
        Assert.Contains("_lastRootPointerX = ev.Button.XRoot", x11, StringComparison.Ordinal);

        // Android Choreographer resets _nativeScheduled when post fails
        var pacer = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "Android", "AndroidChoreographerPacer.cs"));
        Assert.Contains("if (OperatingSystem.IsAndroid() && !PostNativeChoreographerCallbackIfAndroid())", pacer, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate WowUI.slnx from test base directory.");
    }

    private sealed class FlakyMakeCurrentAndroidDriver : IAndroidNativeDriver
    {
        private nint _nextSurface = new(0x5000);
        public bool AllowMakeCurrent { get; set; }
        public int CreatedSurfaces { get; private set; }
        public int DestroyedSurfaces { get; private set; }
        public int ReleaseCurrentCalls { get; private set; }

        public bool IsVulkanAvailable => false;
        public bool IsOpenGlesAvailable => true;
        public void AcquireNativeWindow(nint nativeWindow) { }
        public void ReleaseNativeWindow(nint nativeWindow) { }
        public nint GetVulkanInstanceProcAddr(nint vkInstance, nint procNameUtf8) => 0;
        public nint CreateAndroidVulkanSurface(nint vkInstance, nint nativeWindow) => 0;
        public void DestroyVulkanSurface(nint vkInstance, nint vkSurface) { }

        public bool InitializeEglContext(out nint display, out nint config, out nint context)
        {
            display = new nint(0x100);
            config = new nint(0x200);
            context = new nint(0x300);
            return true;
        }

        public nint CreateEglWindowSurface(nint display, nint config, nint nativeWindow)
        {
            CreatedSurfaces++;
            return ++_nextSurface;
        }

        public void DestroyEglWindowSurface(nint display, nint surface) => DestroyedSurfaces++;
        public void DestroyEglContext(nint display, nint context) { }
        public bool MakeEglCurrent(nint display, nint surface, nint context) => AllowMakeCurrent;
        public void ReleaseEglCurrent(nint display) => ReleaseCurrentCalls++;
        public bool SwapEglBuffers(nint display, nint surface) => true;
        public nint GetEglProcAddress(string procName) => 0;
    }

    private sealed class DeniedIosNotificationAdapter : IIosNotificationAdapter
    {
        public int AddCount { get; private set; }

        public ValueTask<NotificationPermissionStatus> RequestAuthorizationAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(NotificationPermissionStatus.Denied);

        public bool AddNotificationRequest(string identifier, NotificationRequest request)
        {
            AddCount++;
            return true;
        }

        public bool RemoveDelivered(string identifier) => true;
        public void RemoveAllDelivered() { }
        public bool SetApplicationBadgeNumber(int count) => true;
    }
}
