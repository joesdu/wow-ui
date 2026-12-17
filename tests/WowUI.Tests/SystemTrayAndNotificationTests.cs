using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Desktop;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using WowUI.Platform.Mobile.Ios;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Cross-platform unit and live-host verification for System Tray (<see cref="ISystemTrayIcon"/>)
/// and OS Notification Center (<see cref="INotificationCenter"/>) across Windows, macOS, Linux,
/// Android, iOS, and WebAssembly.
/// </summary>
public sealed class SystemTrayAndNotificationTests
{
    [Fact]
    public void TrayIconImage_CreateDefaultBrandIcon_ProducesNonEmptyRgbaPixels()
    {
        var icon = TrayIconImage.CreateDefaultBrandIcon(32);
        Assert.Equal(32, icon.Width);
        Assert.Equal(32, icon.Height);
        Assert.True(icon.HasPixelData);
        Assert.Equal(32 * 32 * 4, icon.RgbaPixels.Length);

        var span = icon.RgbaPixels.Span;
        var opaquePixels = 0;
        var whitePixels = 0;
        for (var i = 0; i < span.Length; i += 4)
        {
            if (span[i + 3] > 200) opaquePixels++;
            if (span[i] == 255 && span[i + 1] == 255 && span[i + 2] == 255 && span[i + 3] > 200) whitePixels++;
        }

        Assert.True(opaquePixels > 600, $"Expected filled rounded badge, found {opaquePixels} opaque pixels.");
        Assert.True(whitePixels > 40, $"Expected white 'W' glyph pixels, found {whitePixels}.");
    }

    [Fact]
    public async Task InMemoryTrayAndNotificationCenter_HandleMenuSubmenusClicksPermissionsAndLifecycle()
    {
        using var tray = new InMemorySystemTrayIcon();
        var clicks = new List<TrayClickKind>();
        var menuEvents = new List<string>();
        tray.Clicked += clicks.Add;
        tray.MenuItemActivated += menuEvents.Add;

        Assert.True(tray.IsSupported);
        Assert.False(tray.IsVisible);

        tray.SetTooltip("WowUI Headless");
        tray.SetIcon(TrayIconImage.CreateDefaultBrandIcon(24));
        tray.SetMenu(
        [
            TrayMenuItem.Action("open", "Open"),
            TrayMenuItem.Check("mute", "Mute Alerts", isChecked: true),
            TrayMenuItem.Action("disabled_cmd", "Disabled", enabled: false),
            TrayMenuItem.Submenu("sub", "More", [TrayMenuItem.Action("sub_a", "Sub A")]),
            TrayMenuItem.Separator()
        ]);

        Assert.True(tray.Show());
        tray.SimulateClick(TrayClickKind.LeftClick);
        tray.SimulateClick(TrayClickKind.DoubleClick);
        Assert.True(tray.SimulateMenuItemActivated("open"));
        Assert.True(tray.SimulateMenuItemActivated("sub_a"));
        Assert.False(tray.SimulateMenuItemActivated("disabled_cmd"));
        Assert.True(tray.Hide());

        Assert.Equal([TrayClickKind.LeftClick, TrayClickKind.DoubleClick], clicks);
        Assert.Equal(["open", "sub_a"], menuEvents);

        using var notif = new InMemoryNotificationCenter(NotificationPermissionStatus.NotDetermined);
        var activated = new List<NotificationActivatedEvent>();
        var dismissed = new List<NotificationDismissedEvent>();
        notif.Activated += activated.Add;
        notif.Dismissed += dismissed.Add;

        Assert.Equal(NotificationPermissionStatus.NotDetermined, notif.PermissionStatus);
        var granted = await notif.RequestPermissionAsync();
        Assert.Equal(NotificationPermissionStatus.Granted, granted);

        var res = await notif.ShowAsync(new NotificationRequest
        {
            Id = "n-1",
            Title = "Build Done",
            Body = "Native AOT ready",
            BadgeCount = 4
        });
        Assert.True(res.Succeeded);
        Assert.Equal("n-1", res.NotificationId);
        Assert.Equal(4, notif.BadgeCount);

        Assert.True(notif.SimulateActivate("n-1", "open"));
        Assert.True(notif.Dismiss("n-1"));
        Assert.Single(activated);
        Assert.Equal("open", activated[0].ActionId);
        Assert.Single(dismissed);
        Assert.Equal(NotificationDismissReason.ApplicationHidden, dismissed[0].Reason);
    }

    [Fact]
    public void Win32NotificationCenter_BuildToastXml_EscapesContentAndEncodesActionsAndSilence()
    {
        var xml = Win32NotificationCenter.BuildToastXml(
            new NotificationRequest
            {
                Id = "toast&1",
                Title = "Hello <WowUI>",
                Body = "A & B \"quoted\"",
                Subtitle = "Desktop Core",
                IconPath = "C:\\icons\\app.png",
                Urgency = NotificationUrgency.Critical,
                Silent = true,
                Actions =
                [
                    new NotificationAction("reply", "Reply & Open"),
                    new NotificationAction("mute", "Mute")
                ]
            },
            "toast&1");

        Assert.Contains("scenario=\"urgent\"", xml, StringComparison.Ordinal);
        Assert.Contains("launch=\"wowui:id=toast&amp;1\"", xml, StringComparison.Ordinal);
        Assert.Contains("<text>Hello &lt;WowUI&gt;</text>", xml, StringComparison.Ordinal);
        Assert.Contains("<text>A &amp; B &quot;quoted&quot;</text>", xml, StringComparison.Ordinal);
        Assert.Contains("placement=\"attribution\">Desktop Core</text>", xml, StringComparison.Ordinal);
        Assert.Contains("placement=\"appLogoOverride\" src=\"C:\\icons\\app.png\"", xml, StringComparison.Ordinal);
        Assert.Contains("content=\"Reply &amp; Open\" arguments=\"wowui:action=reply\"", xml, StringComparison.Ordinal);
        Assert.Contains("<audio silent=\"true\"/>", xml, StringComparison.Ordinal);

        Assert.Equal("reply", Win32NotificationCenter.ParseActionFromArguments("wowui:action=reply"));
        Assert.Null(Win32NotificationCenter.ParseActionFromArguments("wowui:id=toast1"));
        Assert.Equal(64, Win32NotificationCenter.ComputeToastTag(new string('x', 100)).Length);
    }

    [Fact]
    public async Task Win32TrayAndNotifications_LiveWindowsHost_CreateIconShowMenuAndDeliverNotification()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var tray = new Win32SystemTrayIcon("WowUI UnitTest Tray");
        var clicks = new List<TrayClickKind>();
        var menus = new List<string>();
        tray.Clicked += clicks.Add;
        tray.MenuItemActivated += menus.Add;

        tray.SetIcon(TrayIconImage.CreateDefaultBrandIcon(32));
        tray.SetMenu(
        [
            TrayMenuItem.Action("show", "Show"),
            TrayMenuItem.Check("pin", "Pin", isChecked: true),
            TrayMenuItem.Submenu("more", "More", [TrayMenuItem.Action("nested", "Nested")]),
            TrayMenuItem.Separator()
        ]);

        Assert.True(tray.IsSupported);
        Assert.True(tray.Show());
        Assert.True(tray.HasNativeIconHandle);
        Assert.True(tray.SimulateTrayCallback(TrayClickKind.LeftClick));
        Assert.True(tray.SimulateMenuActivation("nested"));
        Assert.Equal([TrayClickKind.LeftClick], clicks);
        Assert.Equal(["nested"], menus);

        using var notif = new Win32NotificationCenter("WowUI.Tests.App", "WowUI Tests", fallbackTray: tray);
        var result = await notif.ShowAsync(new NotificationRequest
        {
            Id = "wowui-xunit-win32",
            Title = "WowUI Unit Test",
            Body = "Verifying Windows notification pipeline.",
            Silent = true,
            BadgeCount = 2
        });

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.NotEqual(Win32NotificationDeliveryBackend.None, notif.LastDeliveryBackend);
        Assert.Equal(2, notif.BadgeCount);
        Assert.True(notif.Dismiss(result.NotificationId));
        Assert.True(tray.Hide());
    }

    [Fact]
    public async Task MacOsTrayAndNotificationCenter_DriveStatusItemMenuAppleScriptAndDockBadge()
    {
        var trayDriver = new FakeMacOsTrayDriver();
        using var tray = new MacOsSystemTrayIcon("WowUI macOS", trayDriver);
        var clicked = new List<TrayClickKind>();
        var activated = new List<string>();
        tray.Clicked += clicked.Add;
        tray.MenuItemActivated += activated.Add;

        tray.SetMenu([TrayMenuItem.Action("prefs", "Preferences"), TrayMenuItem.Separator(), TrayMenuItem.Action("quit", "Quit")]);
        Assert.True(tray.Show());
        tray.SetTooltip("WowUI Updated");
        tray.SetIcon(TrayIconImage.CreateDefaultBrandIcon(18));

        trayDriver.RaiseClick(TrayClickKind.LeftClick);
        trayDriver.RaiseMenu("prefs");
        Assert.True(tray.Hide());

        Assert.Equal("WowUI Updated", trayDriver.LastTooltip);
        Assert.Equal(1, trayDriver.IconUpdates);
        Assert.Equal([TrayClickKind.LeftClick], clicked);
        Assert.Equal(["prefs"], activated);

        var script = MacOsNotificationCenter.BuildAppleScript(new NotificationRequest
        {
            Title = "Build \"OK\"",
            Subtitle = "macOS Metal",
            Body = "Line1\nLine2",
            Silent = false
        });
        Assert.Contains("display notification \"Line1 Line2\"", script, StringComparison.Ordinal);
        Assert.Contains("with title \"Build \\\"OK\\\"\"", script, StringComparison.Ordinal);
        Assert.Contains("subtitle \"macOS Metal\"", script, StringComparison.Ordinal);
        Assert.Contains("sound name \"default\"", script, StringComparison.Ordinal);

        var notifDriver = new FakeMacOsNotificationDriver();
        using var notif = new MacOsNotificationCenter(notifDriver);
        Assert.Equal(NotificationPermissionStatus.Granted, await notif.RequestPermissionAsync());
        var res = await notif.ShowAsync(new NotificationRequest { Id = "mac-1", Title = "Hi", Body = "Body", BadgeCount = 5 });
        Assert.True(res.Succeeded);
        Assert.Equal("5", notifDriver.LastDockBadge);
        Assert.True(notif.Dismiss("mac-1"));
        Assert.Contains("mac-1", notifDriver.RemovedIds);
        Assert.True(notif.SetBadgeCount(0));
        Assert.Equal(string.Empty, notifDriver.LastDockBadge);
    }

    [Fact]
    public async Task LinuxTrayAndNotificationCenter_EncodeSniArgbDbusMenuGdbusAndReplaceIds()
    {
        // Verify SNI big-endian ARGB32 byte order conversion from RGBA8888
        byte[] rgba = [0x11, 0x22, 0x33, 0xFF, 0xAA, 0xBB, 0xCC, 0x80];
        var argb = LinuxSystemTrayIcon.ConvertRgbaToSniArgb32BigEndian(2, 1, rgba);
        Assert.Equal(new byte[] { 0xFF, 0x11, 0x22, 0x33, 0x80, 0xAA, 0xBB, 0xCC }, argb);

        var menuDescriptors = LinuxSystemTrayIcon.BuildDbusMenuDescriptors(
        [
            TrayMenuItem.Action("open", "Open"),
            TrayMenuItem.Check("auto", "Auto-Start", isChecked: true),
            TrayMenuItem.Submenu("grp", "Group", [TrayMenuItem.Action("child", "Child")]),
            TrayMenuItem.Separator()
        ]);
        Assert.Equal(5, menuDescriptors.Count);
        Assert.Contains("toggle-state=1", menuDescriptors[1], StringComparison.Ordinal);
        Assert.Contains("children-display=submenu", menuDescriptors[2], StringComparison.Ordinal);
        Assert.Contains("d=1|type=standard|id=child", menuDescriptors[3], StringComparison.Ordinal);
        Assert.Contains("type=separator", menuDescriptors[4], StringComparison.Ordinal);

        Assert.Equal(LinuxTrayBackendKind.StatusNotifierItem, LinuxSystemTrayIcon.ResolveBackend(LinuxDisplayServer.Wayland, hasStatusNotifierWatcher: true, hasX11Display: false));
        Assert.Equal(LinuxTrayBackendKind.XEmbedFallback, LinuxSystemTrayIcon.ResolveBackend(LinuxDisplayServer.X11, hasStatusNotifierWatcher: false, hasX11Display: true));

        var trayDriver = new FakeLinuxTrayDriver();
        using var linuxTray = new LinuxSystemTrayIcon("WowUI Linux", driver: trayDriver);
        Assert.True(linuxTray.Show());
        Assert.True(linuxTray.IsVisible);
        Assert.True(linuxTray.Hide());

        // Verify freedesktop.org gdbus / notify-send formatting & parsing
        Assert.Equal(LinuxNotificationBackend.FreedesktopDbusGdbus, LinuxNotificationCenter.ResolveBackend(cmd => cmd == "gdbus"));
        Assert.Equal(LinuxNotificationBackend.NotifySendCli, LinuxNotificationCenter.ResolveBackend(cmd => cmd == "notify-send"));
        Assert.True(LinuxNotificationCenter.TryParseGdbusNotifyId("(uint32 42,)\n", out var parsedId));
        Assert.Equal(42u, parsedId);

        var req = new NotificationRequest
        {
            Id = "lnx-1",
            Title = "Alert",
            Body = "Disk ready",
            Urgency = NotificationUrgency.Critical,
            Silent = true,
            ChannelId = "device.added",
            ExpirationMs = 5000,
            Actions = [new NotificationAction("mount", "Mount Now")]
        };
        var gdbusArgs = LinuxNotificationCenter.BuildGdbusNotifyArguments("WowUI", replaceId: 7u, req);
        Assert.Contains("7", gdbusArgs);
        Assert.Contains("['mount', 'Mount Now']", gdbusArgs);
        Assert.Contains("{'urgency': <byte 2>, 'suppress-sound': <true>, 'category': <'device.added'>}", gdbusArgs);

        var nsArgs = LinuxNotificationCenter.BuildNotifySendArguments("WowUI", replaceId: 7u, req);
        Assert.Contains("--urgency", nsArgs);
        Assert.Contains("critical", nsArgs);
        Assert.Contains("--replace-id", nsArgs);

        var notifDriver = new FakeLinuxNotificationDriver();
        using var linuxNotif = new LinuxNotificationCenter("WowUI", notifDriver);
        var r1 = await linuxNotif.ShowAsync(req);
        Assert.True(r1.Succeeded);
        // Re-sending same logical ID reuses native replace_id
        var r2 = await linuxNotif.ShowAsync(req);
        Assert.True(r2.Succeeded);
        Assert.Equal(101u, notifDriver.LastReplaceId);

        NotificationActivatedEvent? act = null;
        linuxNotif.Activated += e => act = e;
        linuxNotif.NotifyActionInvoked(101u, "mount");
        Assert.NotNull(act);
        Assert.Equal("lnx-1", act.Value.NotificationId);
        Assert.Equal("mount", act.Value.ActionId);

        Assert.True(linuxNotif.Dismiss("lnx-1"));
        Assert.Contains(101u, notifDriver.ClosedNativeIds);
    }

    [Fact]
    public async Task AndroidIosBrowserAndDesktopHosts_WireNotificationsAndTrayCapabilitiesCleanly()
    {
        // Android: NotificationChannels, adapter, permission, intent activation, unsupported tray
        var androidAdapter = new FakeAndroidNotificationAdapter();
        var androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions { NotificationAdapter = androidAdapter });
        using var mobileAndroid = new MobilePlatformHost(androidHost);
        Assert.False(mobileAndroid.SystemTray.IsSupported);
        Assert.True(mobileAndroid.Notifications.IsSupported);

        androidHost.Notifications.RegisterChannel(new AndroidNotificationChannel("chat", "Messages", NotificationUrgency.Critical));
        Assert.Equal(NotificationPermissionStatus.Granted, await mobileAndroid.Notifications.RequestPermissionAsync());
        var aRes = await mobileAndroid.Notifications.ShowAsync(new NotificationRequest
        {
            Id = "msg-1",
            Title = "New Message",
            Body = "Hello Android",
            ChannelId = "chat",
            BadgeCount = 7
        });
        Assert.True(aRes.Succeeded);
        Assert.Equal("chat", androidAdapter.LastChannelId);
        Assert.Equal(7, androidAdapter.LastBadgeCount);

        string? androidActivatedAction = null;
        mobileAndroid.Notifications.Activated += e => androidActivatedAction = e.ActionId;
        androidHost.Notifications.NotifyIntentActivated("msg-1", "reply");
        Assert.Equal("reply", androidActivatedAction);
        Assert.True(mobileAndroid.Notifications.Dismiss("msg-1"));
        Assert.Equal(1, androidAdapter.CancelCount);

        // iOS: UNUserNotificationCenter adapter, badge count, default action normalization, unsupported tray
        var iosAdapter = new FakeIosNotificationAdapter();
        var iosHost = new IosSurfaceHost(new IosSurfaceHostOptions { NotificationAdapter = iosAdapter });
        using var mobileIos = new MobilePlatformHost(iosHost);
        Assert.False(mobileIos.SystemTray.IsSupported);
        Assert.True(mobileIos.Notifications.IsSupported);

        Assert.Equal(NotificationPermissionStatus.Granted, await mobileIos.Notifications.RequestPermissionAsync());
        var iRes = await mobileIos.Notifications.ShowAsync(new NotificationRequest { Id = "ios-1", Title = "Hello iOS", Body = "Push", BadgeCount = 3 });
        Assert.True(iRes.Succeeded);
        Assert.Equal(3, iosAdapter.LastBadgeNumber);

        NotificationActivatedEvent? iosAct = null;
        mobileIos.Notifications.Activated += e => iosAct = e;
        iosHost.Notifications.NotifyResponseReceived("ios-1", "com.apple.UNNotificationDefaultActionIdentifier");
        Assert.NotNull(iosAct);
        Assert.Null(iosAct.Value.ActionId);
        mobileIos.Notifications.ClearAll();
        Assert.Equal(1, iosAdapter.RemoveAllCount);

        // WebAssembly Browser: Web Notifications API + Navigator Badging API via IBrowserJsHost
        var jsHost = new InMemoryBrowserJsHost();
        using var browserHost = new BrowserPlatformHost(jsHost: jsHost);
        Assert.False(browserHost.SystemTray.IsSupported);
        Assert.True(browserHost.Notifications.IsSupported);
        Assert.Equal(NotificationPermissionStatus.NotDetermined, browserHost.Notifications.PermissionStatus);

        // Before permission granted, ShowAsync returns false with helpful message
        var blocked = await browserHost.Notifications.ShowAsync(new NotificationRequest { Id = "web-0", Title = "Early", Body = "Blocked" });
        Assert.False(blocked.Succeeded);

        Assert.Equal(NotificationPermissionStatus.Granted, await browserHost.Notifications.RequestPermissionAsync());
        var wRes = await browserHost.Notifications.ShowAsync(new NotificationRequest { Id = "web-1", Title = "Web Alert", Body = "Skwasm Ready", BadgeCount = 9 });
        Assert.True(wRes.Succeeded);
        Assert.True(jsHost.ActiveNotifications.ContainsKey("web-1"));
        Assert.Equal(9, jsHost.LastAppBadgeCount);

        string? webActId = null;
        browserHost.Notifications.Activated += e => webActId = e.NotificationId;
        browserHost.Notifications.HandleJsActivated("web-1");
        Assert.Equal("web-1", webActId);
        Assert.True(browserHost.Notifications.Dismiss("web-1"));
        Assert.Empty(jsHost.ActiveNotifications);

        // Headless DesktopPlatformHost exposes ready in-memory tray & notifications
        using var headlessDesktop = new DesktopPlatformHost();
        Assert.True(headlessDesktop.SystemTray.IsSupported);
        Assert.True(headlessDesktop.Notifications.IsSupported);
        Assert.True(headlessDesktop.SystemTray.Show());
        Assert.True((await headlessDesktop.Notifications.ShowAsync(new NotificationRequest { Title = "Headless", Body = "OK" })).Succeeded);
    }

    private sealed class FakeMacOsTrayDriver : IMacOsTrayDriver
    {
        public string LastTooltip { get; private set; } = string.Empty;
        public int IconUpdates { get; private set; }
        public event Action<TrayClickKind>? Clicked;
        public event Action<string>? MenuItemActivated;

        public bool Show(string tooltip, TrayIconImage? icon, IReadOnlyList<TrayMenuItem> menuItems) { LastTooltip = tooltip; return true; }
        public bool Hide() => true;
        public void UpdateTooltip(string tooltip) => LastTooltip = tooltip;
        public void UpdateIcon(TrayIconImage icon) => IconUpdates++;
        public void UpdateMenu(IReadOnlyList<TrayMenuItem> menuItems) { }
        public void RaiseClick(TrayClickKind kind) => Clicked?.Invoke(kind);
        public void RaiseMenu(string id) => MenuItemActivated?.Invoke(id);
        public void Dispose() { }
    }

    private sealed class FakeMacOsNotificationDriver : IMacOsNotificationDriver
    {
        public List<string> RemovedIds { get; } = [];
        public string? LastDockBadge { get; private set; }
        public MacOsNotificationBackend ActiveBackend => MacOsNotificationBackend.UserNotificationsFramework;
        public NotificationPermissionStatus RequestPermission() => NotificationPermissionStatus.Granted;
        public bool Deliver(string id, NotificationRequest request, out string? error) { error = null; return true; }
        public bool RemoveDelivered(string id) { RemovedIds.Add(id); return true; }
        public void RemoveAllDelivered() { }
        public bool SetDockBadge(string? label) { LastDockBadge = label; return true; }
        public void Dispose() { }
    }

    private sealed class FakeLinuxTrayDriver : ILinuxTrayDriver
    {
        public LinuxTrayBackendKind BackendKind => LinuxTrayBackendKind.StatusNotifierItem;
#pragma warning disable CS0067
        public event Action<TrayClickKind>? Clicked;
        public event Action<string>? MenuItemActivated;
#pragma warning restore CS0067
        public bool RegisterItem(string serviceName, string objectPath, string tooltip, TrayIconImage? icon, IReadOnlyList<TrayMenuItem> menuItems) => true;
        public bool UnregisterItem() => true;
        public void UpdateTooltip(string tooltip) { }
        public void UpdateIcon(TrayIconImage icon) { }
        public void UpdateMenu(IReadOnlyList<TrayMenuItem> menuItems) { }
        public void Dispose() { }
    }

    private sealed class FakeLinuxNotificationDriver : ILinuxNotificationDriver
    {
        private uint _nextId = 101u;
        public uint LastReplaceId { get; private set; }
        public List<uint> ClosedNativeIds { get; } = [];
        public LinuxNotificationBackend Backend => LinuxNotificationBackend.FreedesktopDbusGdbus;
        public bool Notify(string appName, uint replaceId, NotificationRequest request, out uint assignedNativeId, out string? error)
        {
            error = null;
            LastReplaceId = replaceId;
            assignedNativeId = replaceId != 0 ? replaceId : _nextId++;
            return true;
        }
        public bool CloseNotification(uint nativeId) { ClosedNativeIds.Add(nativeId); return true; }
        public void Dispose() { }
    }

    private sealed class FakeAndroidNotificationAdapter : IAndroidNotificationAdapter
    {
        public string? LastChannelId { get; private set; }
        public int LastBadgeCount { get; private set; }
        public int CancelCount { get; private set; }
        public NotificationPermissionStatus CheckPermission() => NotificationPermissionStatus.NotDetermined;
        public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(NotificationPermissionStatus.Granted);
        public void EnsureChannel(AndroidNotificationChannel channel) { }
        public bool Notify(string tag, int id, AndroidNotificationChannel channel, NotificationRequest request)
        {
            LastChannelId = channel.Id;
            return true;
        }
        public bool Cancel(string tag, int id) { CancelCount++; return true; }
        public void CancelAll() { }
        public bool SetBadgeCount(int count) { LastBadgeCount = count; return true; }
    }

    private sealed class FakeIosNotificationAdapter : IIosNotificationAdapter
    {
        public int LastBadgeNumber { get; private set; }
        public int RemoveAllCount { get; private set; }
        public ValueTask<NotificationPermissionStatus> RequestAuthorizationAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(NotificationPermissionStatus.Granted);
        public bool AddNotificationRequest(string identifier, NotificationRequest request) => true;
        public bool RemoveDelivered(string identifier) => true;
        public void RemoveAllDelivered() => RemoveAllCount++;
        public bool SetApplicationBadgeNumber(int count) { LastBadgeNumber = count; return true; }
    }
}
