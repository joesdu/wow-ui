using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>Testable driver contract abstracting macOS <c>NSStatusBar</c> / <c>NSStatusItem</c> / <c>NSMenu</c> calls.</summary>
public interface IMacOsTrayDriver : IDisposable
{
    bool Show(string tooltip, TrayIconImage? icon, IReadOnlyList<TrayMenuItem> menuItems);
    bool Hide();
    void UpdateTooltip(string tooltip);
    void UpdateIcon(TrayIconImage icon);
    void UpdateMenu(IReadOnlyList<TrayMenuItem> menuItems);
    event Action<TrayClickKind>? Clicked;
    event Action<string>? MenuItemActivated;
}

/// <summary>
/// Pure Native AOT macOS menu-bar status item (<c>NSStatusBar.systemStatusBar</c> + <c>NSStatusItem</c> + <c>NSMenu</c>)
/// implemented directly through <see cref="ObjCRuntime"/> without managed bindings or reflection.
/// Supports injectable <see cref="IMacOsTrayDriver"/> for deterministic cross-platform verification.
/// </summary>
public sealed class MacOsSystemTrayIcon : ISystemTrayIcon
{
    private readonly IMacOsTrayDriver? _driver;
    private readonly List<TrayMenuItem> _menuItems = [];
    private string _tooltip;
    private TrayIconImage? _icon;
    private bool _isVisible;
    private bool _disposed;

    public MacOsSystemTrayIcon(string initialTooltip = "WowUI", IMacOsTrayDriver? driver = null)
    {
        _tooltip = initialTooltip ?? string.Empty;
        _driver = driver ?? (OperatingSystem.IsMacOS() ? new NativeMacOsTrayDriver() : null);
        if (_driver is not null)
        {
            _driver.Clicked += OnDriverClicked;
            _driver.MenuItemActivated += OnDriverMenuActivated;
        }
    }

    public bool IsSupported => _driver is not null || OperatingSystem.IsMacOS();
    public bool IsVisible => _isVisible;
    public string Tooltip => _tooltip;
    public TrayIconImage? Icon => _icon;
    public IReadOnlyList<TrayMenuItem> MenuItems => _menuItems;

    public event Action<TrayClickKind>? Clicked;
    public event Action<string>? MenuItemActivated;

    public bool Show()
    {
        if (_disposed || _driver is null) return false;
        _icon ??= TrayIconImage.CreateDefaultBrandIcon(32);
        var ok = _driver.Show(_tooltip, _icon, _menuItems);
        if (ok) _isVisible = true;
        return ok;
    }

    public bool Hide()
    {
        if (_disposed || _driver is null) return false;
        if (!_isVisible) return true;
        var ok = _driver.Hide();
        if (ok) _isVisible = false;
        return ok;
    }

    public void SetTooltip(string tooltip)
    {
        ArgumentNullException.ThrowIfNull(tooltip);
        if (_disposed) return;
        _tooltip = tooltip;
        if (_isVisible)
        {
            _driver?.UpdateTooltip(tooltip);
        }
    }

    public void SetIcon(TrayIconImage icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (_disposed) return;
        _icon = icon;
        if (_isVisible)
        {
            _driver?.UpdateIcon(icon);
        }
    }

    public void SetMenu(IReadOnlyList<TrayMenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (_disposed) return;
        _menuItems.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            _menuItems.Add(items[i]);
        }
        if (_isVisible)
        {
            _driver?.UpdateMenu(_menuItems);
        }
    }

    private void OnDriverClicked(TrayClickKind kind) => Clicked?.Invoke(kind);
    private void OnDriverMenuActivated(string itemId) => MenuItemActivated?.Invoke(itemId);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _isVisible = false;
        if (_driver is not null)
        {
            _driver.Clicked -= OnDriverClicked;
            _driver.MenuItemActivated -= OnDriverMenuActivated;
            _driver.Dispose();
        }
        _menuItems.Clear();
    }

    private sealed unsafe class NativeMacOsTrayDriver : IMacOsTrayDriver
    {
        private const double NSVariableStatusItemLength = -1.0;
        private const nint NSControlStateValueOn = 1;
        private const nint NSControlStateValueOff = 0;

        private static readonly Lock s_classLock = new();
        private static readonly ConcurrentDictionary<nint, NativeMacOsTrayDriver> s_targets = new();
        private static nint s_targetClass;

        private readonly Dictionary<nint, string> _tagToItemId = new();
        private nint _statusBar;
        private nint _statusItem;
        private nint _nsMenu;
        private nint _targetObject;
        private bool _disposed;

        public event Action<TrayClickKind>? Clicked;
        public event Action<string>? MenuItemActivated;

        public bool Show(string tooltip, TrayIconImage? icon, IReadOnlyList<TrayMenuItem> menuItems)
        {
            if (_disposed || !OperatingSystem.IsMacOS()) return false;
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                ObjCRuntime.EnsureFrameworksLoaded();
                EnsureTargetObject();

                if (_statusItem == 0)
                {
                    var statusBarClass = ObjCRuntime.GetClass("NSStatusBar");
                    _statusBar = ObjCRuntime.SendIntPtr(statusBarClass, ObjCRuntime.Sel("systemStatusBar"));
                    if (_statusBar == 0) return false;

                    var item = ObjCRuntime.SendIntPtr(_statusBar, ObjCRuntime.Sel("statusItemWithLength:"), NSVariableStatusItemLength);
                    if (item == 0) return false;
                    _statusItem = ObjCRuntime.Retain(item);
                }

                var button = ObjCRuntime.SendIntPtr(_statusItem, ObjCRuntime.Sel("button"));
                if (button != 0)
                {
                    ObjCRuntime.SendVoid(button, ObjCRuntime.Sel("setToolTip:"), ObjCRuntime.CreateNSString(tooltip));
                    ObjCRuntime.SendVoid(button, ObjCRuntime.Sel("setTarget:"), _targetObject);
                    ObjCRuntime.SendVoid(button, ObjCRuntime.Sel("setAction:"), ObjCRuntime.Sel("onStatusButtonClicked:"));
                    if (icon is not null)
                    {
                        ApplyIconToButton(button, icon);
                    }
                    else
                    {
                        ObjCRuntime.SendVoid(button, ObjCRuntime.Sel("setTitle:"), ObjCRuntime.CreateNSString("W"));
                    }
                }

                RebuildMenu(menuItems);
                return true;
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        public bool Hide()
        {
            if (_disposed || !OperatingSystem.IsMacOS()) return false;
            if (_statusItem == 0) return true;

            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                if (_statusBar != 0)
                {
                    ObjCRuntime.SendVoid(_statusBar, ObjCRuntime.Sel("removeStatusItem:"), _statusItem);
                }
                ObjCRuntime.Release(_statusItem);
                _statusItem = 0;
                if (_nsMenu != 0)
                {
                    ObjCRuntime.Release(_nsMenu);
                    _nsMenu = 0;
                }
                return true;
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        public void UpdateTooltip(string tooltip)
        {
            if (_disposed || _statusItem == 0 || !OperatingSystem.IsMacOS()) return;
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                var button = ObjCRuntime.SendIntPtr(_statusItem, ObjCRuntime.Sel("button"));
                if (button != 0)
                {
                    ObjCRuntime.SendVoid(button, ObjCRuntime.Sel("setToolTip:"), ObjCRuntime.CreateNSString(tooltip));
                }
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        public void UpdateIcon(TrayIconImage icon)
        {
            if (_disposed || _statusItem == 0 || !OperatingSystem.IsMacOS()) return;
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                var button = ObjCRuntime.SendIntPtr(_statusItem, ObjCRuntime.Sel("button"));
                if (button != 0)
                {
                    ApplyIconToButton(button, icon);
                }
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        public void UpdateMenu(IReadOnlyList<TrayMenuItem> menuItems)
        {
            if (_disposed || _statusItem == 0 || !OperatingSystem.IsMacOS()) return;
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                RebuildMenu(menuItems);
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        private void RebuildMenu(IReadOnlyList<TrayMenuItem> items)
        {
            _tagToItemId.Clear();
            if (_nsMenu != 0)
            {
                ObjCRuntime.SendVoid(_statusItem, ObjCRuntime.Sel("setMenu:"), (nint)0);
                ObjCRuntime.Release(_nsMenu);
                _nsMenu = 0;
            }

            if (items.Count == 0) return;

            nint nextTag = 1000;
            // Keep the NSMenu detached from NSStatusItem.menu so AppKit does not suppress button.action;
            // OnStatusButtonClickedCallback raises Clicked first and pops up _nsMenu on demand.
            _nsMenu = BuildNativeMenu(items, ref nextTag);
        }

        private nint BuildNativeMenu(IReadOnlyList<TrayMenuItem> items, ref nint nextTag)
        {
            var menuClass = ObjCRuntime.GetClass("NSMenu");
            var menu = ObjCRuntime.SendIntPtr(ObjCRuntime.SendIntPtr(menuClass, ObjCRuntime.Sel("alloc")), ObjCRuntime.Sel("init"));
            if (menu == 0) return 0;

            ObjCRuntime.SendVoid(menu, ObjCRuntime.Sel("setAutoenablesItems:"), (byte)0);
            var itemClass = ObjCRuntime.GetClass("NSMenuItem");
            var emptyKey = ObjCRuntime.CreateNSString(string.Empty);
            var clickSel = ObjCRuntime.Sel("onMenuItemClicked:");

            for (var i = 0; i < items.Count; i++)
            {
                var entry = items[i];
                if (entry.Kind == TrayMenuItemKind.Separator)
                {
                    var sep = ObjCRuntime.SendIntPtr(itemClass, ObjCRuntime.Sel("separatorItem"));
                    if (sep != 0)
                    {
                        ObjCRuntime.SendVoid(menu, ObjCRuntime.Sel("addItem:"), sep);
                    }
                    continue;
                }

                var titleStr = ObjCRuntime.CreateNSString(entry.Label);
                var actionSel = entry.Kind == TrayMenuItemKind.Submenu ? (nint)0 : clickSel;
                var nsItem = ObjCRuntime.SendIntPtr(
                    ObjCRuntime.SendIntPtr(itemClass, ObjCRuntime.Sel("alloc")),
                    ObjCRuntime.Sel("initWithTitle:action:keyEquivalent:"),
                    titleStr,
                    actionSel,
                    emptyKey);
                if (nsItem == 0) continue;

                ObjCRuntime.SendVoid(nsItem, ObjCRuntime.Sel("setEnabled:"), entry.IsEnabled ? (byte)1 : (byte)0);

                if (entry.Kind == TrayMenuItemKind.Submenu && entry.Children is not null)
                {
                    var sub = BuildNativeMenu(entry.Children, ref nextTag);
                    if (sub != 0)
                    {
                        ObjCRuntime.SendVoid(nsItem, ObjCRuntime.Sel("setSubmenu:"), sub);
                        ObjCRuntime.Release(sub);
                    }
                }
                else
                {
                    var tag = nextTag++;
                    if (entry.IsEnabled && !string.IsNullOrEmpty(entry.Id))
                    {
                        _tagToItemId[tag] = entry.Id;
                    }
                    ObjCRuntime.SendVoid(nsItem, ObjCRuntime.Sel("setTag:"), tag);
                    ObjCRuntime.SendVoid(nsItem, ObjCRuntime.Sel("setTarget:"), _targetObject);
                    if (entry.Kind == TrayMenuItemKind.Checkable)
                    {
                        ObjCRuntime.SendVoid(
                            nsItem,
                            ObjCRuntime.Sel("setState:"),
                            entry.IsChecked ? NSControlStateValueOn : NSControlStateValueOff);
                    }
                }

                ObjCRuntime.SendVoid(menu, ObjCRuntime.Sel("addItem:"), nsItem);
                ObjCRuntime.Release(nsItem);
            }

            return menu;
        }

        private static void ApplyIconToButton(nint button, TrayIconImage icon)
        {
            nint nsImage = 0;
            if (icon.HasPixelData)
            {
                var repClass = ObjCRuntime.GetClass("NSBitmapImageRep");
                var repAlloc = ObjCRuntime.SendIntPtr(repClass, ObjCRuntime.Sel("alloc"));
                var colorSpace = ObjCRuntime.CreateNSString("NSCalibratedRGBColorSpace");
                var rep = ObjCRuntime.SendIntPtrBitmapRep(
                    repAlloc,
                    ObjCRuntime.Sel("initWithBitmapDataPlanes:pixelsWide:pixelsHigh:bitsPerSample:samplesPerPixel:hasAlpha:isPlanar:colorSpaceName:bytesPerRow:bitsPerPixel:"),
                    0,
                    icon.Width,
                    icon.Height,
                    8,
                    4,
                    1,
                    0,
                    colorSpace,
                    icon.Width * 4,
                    32);

                if (rep != 0)
                {
                    var dstPtr = ObjCRuntime.SendIntPtr(rep, ObjCRuntime.Sel("bitmapData"));
                    if (dstPtr != 0)
                    {
                        var byteCount = icon.Width * icon.Height * 4;
                        icon.RgbaPixels.Span[..byteCount].CopyTo(new Span<byte>((void*)dstPtr, byteCount));
                    }

                    var imgClass = ObjCRuntime.GetClass("NSImage");
                    nsImage = ObjCRuntime.SendIntPtr(
                        ObjCRuntime.SendIntPtr(imgClass, ObjCRuntime.Sel("alloc")),
                        ObjCRuntime.Sel("initWithSize:"),
                        new CGSize(18.0, 18.0));
                    if (nsImage != 0)
                    {
                        ObjCRuntime.SendVoid(nsImage, ObjCRuntime.Sel("addRepresentation:"), rep);
                    }
                    ObjCRuntime.Release(rep);
                }
            }
            else if (!string.IsNullOrWhiteSpace(icon.IconFilePath) && File.Exists(icon.IconFilePath))
            {
                var imgClass = ObjCRuntime.GetClass("NSImage");
                nsImage = ObjCRuntime.SendIntPtr(
                    ObjCRuntime.SendIntPtr(imgClass, ObjCRuntime.Sel("alloc")),
                    ObjCRuntime.Sel("initWithContentsOfFile:"),
                    ObjCRuntime.CreateNSString(icon.IconFilePath));
                if (nsImage != 0)
                {
                    ObjCRuntime.SendVoid(nsImage, ObjCRuntime.Sel("setSize:"), new CGSize(18.0, 18.0));
                }
            }

            if (nsImage != 0)
            {
                ObjCRuntime.SendVoid(button, ObjCRuntime.Sel("setImage:"), nsImage);
                ObjCRuntime.Release(nsImage);
            }
        }

        private void EnsureTargetObject()
        {
            if (_targetObject != 0) return;
            EnsureTargetClassRegistered();
            _targetObject = ObjCRuntime.SendIntPtr(ObjCRuntime.SendIntPtr(s_targetClass, ObjCRuntime.Sel("alloc")), ObjCRuntime.Sel("init"));
            if (_targetObject != 0)
            {
                s_targets[_targetObject] = this;
            }
        }

        private static void EnsureTargetClassRegistered()
        {
            if (Volatile.Read(ref s_targetClass) != 0) return;
            lock (s_classLock)
            {
                if (Volatile.Read(ref s_targetClass) != 0) return;
                var nsObject = ObjCRuntime.GetClass("NSObject");
                ReadOnlySpan<byte> clsName = "WowUIMacOsTrayTarget\0"u8;
                ReadOnlySpan<byte> sig = "v@:@\0"u8;
                fixed (byte* pName = clsName)
                fixed (byte* pSig = sig)
                {
                    var cls = ObjCRuntime.objc_allocateClassPair(nsObject, pName, 0);
                    if (cls != 0)
                    {
                        _ = ObjCRuntime.class_addMethod(cls, ObjCRuntime.Sel("onMenuItemClicked:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnMenuItemClickedCallback, pSig);
                        _ = ObjCRuntime.class_addMethod(cls, ObjCRuntime.Sel("onStatusButtonClicked:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnStatusButtonClickedCallback, pSig);
                        ObjCRuntime.objc_registerClassPair(cls);
                        Volatile.Write(ref s_targetClass, cls);
                    }
                }
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnMenuItemClickedCallback(nint self, nint cmd, nint sender)
        {
            if (!s_targets.TryGetValue(self, out var driver) || driver._disposed || sender == 0) return;
            try
            {
                var tag = ObjCRuntime.SendNInt(sender, ObjCRuntime.Sel("tag"));
                if (driver._tagToItemId.TryGetValue(tag, out var itemId))
                {
                    driver.MenuItemActivated?.Invoke(itemId);
                }
            }
            catch
            {
                // Never cross Objective-C boundary with managed exceptions.
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnStatusButtonClickedCallback(nint self, nint cmd, nint sender)
        {
            if (!s_targets.TryGetValue(self, out var driver) || driver._disposed) return;
            try
            {
                driver.Clicked?.Invoke(TrayClickKind.LeftClick);
                if (driver._nsMenu != 0 && driver._statusItem != 0)
                {
                    ObjCRuntime.SendVoid(driver._statusItem, ObjCRuntime.Sel("popUpStatusItemMenu:"), driver._nsMenu);
                }
            }
            catch
            {
                // Never cross Objective-C boundary with managed exceptions.
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _ = Hide();
            _disposed = true;
            if (_targetObject != 0)
            {
                _ = s_targets.TryRemove(_targetObject, out _);
                ObjCRuntime.Release(_targetObject);
                _targetObject = 0;
            }
            _tagToItemId.Clear();
        }
    }
}
