using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Pure Native AOT Win32 system tray icon implementing <see cref="ISystemTrayIcon"/> via
/// <c>Shell_NotifyIconW</c>, <c>CreatePopupMenu</c>/<c>TrackPopupMenuEx</c>, and ARGB32 <c>CreateIconIndirect</c>.
/// Owns an isolated hidden message window so the tray stays active even while main windows are minimized or hidden,
/// and automatically restores the icon if Windows Explorer restarts (<c>TaskbarCreated</c>).
/// </summary>
public sealed unsafe partial class Win32SystemTrayIcon : ISystemTrayIcon
{
    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIM_SETVERSION = 0x00000004;
    private const uint NOTIFYICON_VERSION_4 = 4;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;
    private const uint NIF_REALTIME = 0x00000040;
    private const uint NIF_SHOWTIP = 0x00000080;

    private const uint NIIF_NONE = 0x00000000;
    private const uint NIIF_INFO = 0x00000001;
    private const uint NIIF_WARNING = 0x00000002;
    private const uint NIIF_ERROR = 0x00000003;
    private const uint NIIF_NOSOUND = 0x00000010;

    private const uint WM_APP_TRAY = 0x8020;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_MBUTTONUP = 0x0208;
    private const uint WM_CONTEXTMENU = 0x007B;
    private const uint WM_NULL = 0x0000;
    private const uint NIN_SELECT = 0x0400;
    private const uint NIN_KEYSELECT = 0x0401;
    private const uint NIN_BALLOONHIDE = 0x0403;
    private const uint NIN_BALLOONTIMEOUT = 0x0404;
    private const uint NIN_BALLOONUSERCLICK = 0x0405;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_ENABLED = 0x00000000;
    private const uint MF_GRAYED = 0x00000001;
    private const uint MF_CHECKED = 0x00000008;
    private const uint MF_POPUP = 0x00000010;
    private const uint MF_SEPARATOR = 0x00000800;

    private const uint TPM_LEFTALIGN = 0x0000;
    private const uint TPM_BOTTOMALIGN = 0x0020;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_NONOTIFY = 0x0080;
    private const uint TPM_RETURNCMD = 0x0100;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint LR_DEFAULTSIZE = 0x00000040;
    private const nint IDI_APPLICATION = 32512;

    private const string TrayWindowClassName = "WowUI_Win32_TrayMessageHost";

    private static readonly Lock s_classLock = new();
    private static readonly ConcurrentDictionary<nint, Win32SystemTrayIcon> s_instances = new();
    private static ushort s_classAtom;
    private static uint s_taskbarCreatedMessage;
    private static int s_nextIconId;

    private readonly uint _iconId;
    private readonly List<TrayMenuItem> _menuItems = [];
    private readonly Dictionary<uint, string> _commandIdToItemId = new();
    private nint _hInstance;
    private nint _messageHwnd;
    private nint _hIcon;
    private bool _ownsHIcon;
    private bool _isVisible;
    private bool _usesVersion4;
    private string _tooltip = "WowUI";
    private TrayIconImage? _icon;
    private bool _disposed;

    public Win32SystemTrayIcon(string initialTooltip = "WowUI")
    {
        _iconId = (uint)Interlocked.Increment(ref s_nextIconId);
        _tooltip = initialTooltip ?? string.Empty;
        if (OperatingSystem.IsWindows())
        {
            _hInstance = GetModuleHandleW(null);
            EnsureWindowClassRegistered(_hInstance);
            _messageHwnd = CreateHiddenMessageWindow(_hInstance);
            if (_messageHwnd != 0)
            {
                s_instances[_messageHwnd] = this;
            }
        }
    }

    public bool IsSupported => OperatingSystem.IsWindows();
    public bool IsVisible => _isVisible;
    public string Tooltip => _tooltip;
    public TrayIconImage? Icon => _icon;
    public IReadOnlyList<TrayMenuItem> MenuItems => _menuItems;

    /// <summary>Native hidden message window HWND receiving tray callback messages.</summary>
    public nint MessageHwnd => _messageHwnd;

    /// <summary>True when a native Win32 <c>HICON</c> handle has been created for this tray item.</summary>
    public bool HasNativeIconHandle => _hIcon != 0;

    public event Action<TrayClickKind>? Clicked;
    public event Action<string>? MenuItemActivated;

    internal event Action? BalloonClicked;
    internal event Action<NotificationDismissReason>? BalloonDismissed;

    public bool Show()
    {
        if (_disposed || !OperatingSystem.IsWindows() || _messageHwnd == 0)
        {
            return false;
        }

        EnsureNativeIcon();
        var data = BuildNotifyIconData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        var op = _isVisible ? NIM_MODIFY : NIM_ADD;
        var ok = Shell_NotifyIconW(op, &data) != 0;
        if (ok && !_isVisible)
        {
            _isVisible = true;
            data.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
            _usesVersion4 = Shell_NotifyIconW(NIM_SETVERSION, &data) != 0;
        }
        return ok;
    }

    public bool Hide()
    {
        if (_disposed || !OperatingSystem.IsWindows() || _messageHwnd == 0)
        {
            return false;
        }

        if (!_isVisible)
        {
            return true;
        }

        var data = BuildNotifyIconData(0);
        var ok = Shell_NotifyIconW(NIM_DELETE, &data) != 0;
        _isVisible = false;
        return ok;
    }

    public void SetTooltip(string tooltip)
    {
        ArgumentNullException.ThrowIfNull(tooltip);
        if (_disposed) return;

        _tooltip = tooltip;
        if (_isVisible && OperatingSystem.IsWindows() && _messageHwnd != 0)
        {
            var data = BuildNotifyIconData(NIF_TIP | NIF_SHOWTIP);
            _ = Shell_NotifyIconW(NIM_MODIFY, &data);
        }
    }

    public void SetIcon(TrayIconImage icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (_disposed) return;

        _icon = icon;
        if (!OperatingSystem.IsWindows()) return;

        ReplaceNativeIcon(CreateNativeIcon(icon));
        if (_isVisible && _messageHwnd != 0)
        {
            var data = BuildNotifyIconData(NIF_ICON);
            _ = Shell_NotifyIconW(NIM_MODIFY, &data);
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

        RebuildCommandMap();
    }

    /// <summary>
    /// Displays a Windows Shell notification balloon (<c>NIF_INFO</c>) anchored to this tray icon,
    /// used as an automatic fallback by <see cref="Win32NotificationCenter"/> when WinRT Toast activation is unavailable.
    /// </summary>
    internal bool ShowBalloon(string title, string body, NotificationUrgency urgency, bool silent)
    {
        if (_disposed || !OperatingSystem.IsWindows() || _messageHwnd == 0)
        {
            return false;
        }

        if (!_isVisible && !Show())
        {
            return false;
        }

        var data = BuildNotifyIconData(NIF_INFO | NIF_REALTIME);
        WriteFixedWString(data.szInfoTitle, 64, title);
        WriteFixedWString(data.szInfo, 256, body);
        var flags = urgency switch
        {
            NotificationUrgency.Critical => NIIF_ERROR,
            NotificationUrgency.Low => NIIF_NONE,
            _ => NIIF_INFO
        };
        if (silent)
        {
            flags |= NIIF_NOSOUND;
        }
        data.dwInfoFlags = flags;

        return Shell_NotifyIconW(NIM_MODIFY, &data) != 0;
    }

    /// <summary>
    /// Dispatches a synthetic tray notification message through the real Win32 callback path
    /// (for deterministic Windows verification without blocking on <c>TrackPopupMenuEx</c>).
    /// </summary>
    public bool SimulateTrayCallback(TrayClickKind clickKind)
    {
        if (_disposed || !OperatingSystem.IsWindows() || _messageHwnd == 0) return false;
        uint msgCode = clickKind switch
        {
            TrayClickKind.LeftClick => _usesVersion4 ? NIN_SELECT : WM_LBUTTONUP,
            TrayClickKind.DoubleClick => WM_LBUTTONDBLCLK,
            TrayClickKind.RightClick => _usesVersion4 ? WM_CONTEXTMENU : WM_RBUTTONUP,
            TrayClickKind.MiddleClick => WM_MBUTTONUP,
            _ => 0
        };
        if (msgCode == 0) return false;

        HandleTrayEvent(msgCode, allowPopupMenu: false);
        return true;
    }

    /// <summary>Activates a menu item by its declarative <see cref="TrayMenuItem.Id"/> through the resolved Win32 command ID table.</summary>
    public bool SimulateMenuActivation(string itemId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(itemId)) return false;
        foreach (var kv in _commandIdToItemId)
        {
            if (string.Equals(kv.Value, itemId, StringComparison.Ordinal))
            {
                MenuItemActivated?.Invoke(kv.Value);
                return true;
            }
        }
        return false;
    }

    private void RebuildCommandMap()
    {
        _commandIdToItemId.Clear();
        uint nextCmd = 1000u;
        MapMenuCommands(_menuItems, ref nextCmd);
    }

    private void MapMenuCommands(IReadOnlyList<TrayMenuItem> items, ref uint nextCmd)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Kind is TrayMenuItemKind.Action or TrayMenuItemKind.Checkable)
            {
                var cmdId = nextCmd++;
                if (item.IsEnabled && !string.IsNullOrEmpty(item.Id))
                {
                    _commandIdToItemId[cmdId] = item.Id;
                }
            }
            else if (item.Kind == TrayMenuItemKind.Submenu && item.Children is not null)
            {
                MapMenuCommands(item.Children, ref nextCmd);
            }
        }
    }

    private void ShowNativeContextMenu()
    {
        if (_disposed || _messageHwnd == 0 || _menuItems.Count == 0) return;

        var hMenu = CreatePopupMenu();
        if (hMenu == 0) return;

        var ownedSubmenus = new List<nint>();
        try
        {
            _commandIdToItemId.Clear();
            uint nextCmd = 1000u;
            PopulateMenu(hMenu, _menuItems, ref nextCmd, ownedSubmenus);

            POINT pt;
            if (GetCursorPos(&pt) == 0)
            {
                pt = new POINT { X = 0, Y = 0 };
            }

            // Win32 requirement: foreground window must be set before TrackPopupMenuEx so clicking outside dismisses cleanly.
            _ = SetForegroundWindow(_messageHwnd);
            var selected = TrackPopupMenuEx(
                hMenu,
                TPM_LEFTALIGN | TPM_BOTTOMALIGN | TPM_RIGHTBUTTON | TPM_NONOTIFY | TPM_RETURNCMD,
                pt.X,
                pt.Y,
                _messageHwnd,
                0);
            _ = PostMessageW(_messageHwnd, WM_NULL, 0, 0);

            if (selected != 0 && _commandIdToItemId.TryGetValue((uint)selected, out var itemId))
            {
                MenuItemActivated?.Invoke(itemId);
            }
        }
        finally
        {
            // DestroyMenu recursively destroys attached submenus.
            _ = DestroyMenu(hMenu);
            ownedSubmenus.Clear();
        }
    }

    private void PopulateMenu(nint hMenu, IReadOnlyList<TrayMenuItem> items, ref uint nextCmd, List<nint> submenus)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Kind == TrayMenuItemKind.Separator)
            {
                _ = AppendMenuW(hMenu, MF_SEPARATOR, 0, null);
                continue;
            }

            if (item.Kind == TrayMenuItemKind.Submenu && item.Children is not null)
            {
                var sub = CreatePopupMenu();
                if (sub == 0) continue;
                submenus.Add(sub);
                PopulateMenu(sub, item.Children, ref nextCmd, submenus);

                var subFlags = MF_POPUP | (item.IsEnabled ? MF_ENABLED : MF_GRAYED);
                fixed (char* pLabel = item.Label)
                {
                    _ = AppendMenuW(hMenu, subFlags, (nuint)sub, pLabel);
                }
                continue;
            }

            var cmdId = nextCmd++;
            if (item.IsEnabled && !string.IsNullOrEmpty(item.Id))
            {
                _commandIdToItemId[cmdId] = item.Id;
            }

            var flags = MF_STRING | (item.IsEnabled ? MF_ENABLED : MF_GRAYED);
            if (item.Kind == TrayMenuItemKind.Checkable && item.IsChecked)
            {
                flags |= MF_CHECKED;
            }

            fixed (char* pLabel = item.Label)
            {
                _ = AppendMenuW(hMenu, flags, cmdId, pLabel);
            }
        }
    }

    private void HandleTrayEvent(uint eventCode, bool allowPopupMenu)
    {
        switch (eventCode)
        {
            case WM_LBUTTONUP:
                // Under NOTIFYICON_VERSION_4, Explorer sends both WM_LBUTTONUP and NIN_SELECT for one click.
                if (!_usesVersion4)
                {
                    Clicked?.Invoke(TrayClickKind.LeftClick);
                }
                break;

            case NIN_SELECT:
            case NIN_KEYSELECT:
                Clicked?.Invoke(TrayClickKind.LeftClick);
                break;

            case WM_LBUTTONDBLCLK:
                Clicked?.Invoke(TrayClickKind.DoubleClick);
                break;

            case WM_MBUTTONUP:
                Clicked?.Invoke(TrayClickKind.MiddleClick);
                break;

            case WM_RBUTTONUP:
                // Under NOTIFYICON_VERSION_4, Explorer sends both WM_RBUTTONUP and WM_CONTEXTMENU for one click.
                if (!_usesVersion4)
                {
                    Clicked?.Invoke(TrayClickKind.RightClick);
                    if (allowPopupMenu && _menuItems.Count > 0)
                    {
                        ShowNativeContextMenu();
                    }
                }
                break;

            case WM_CONTEXTMENU:
                Clicked?.Invoke(TrayClickKind.RightClick);
                if (allowPopupMenu && _menuItems.Count > 0)
                {
                    ShowNativeContextMenu();
                }
                break;

            case NIN_BALLOONUSERCLICK:
                BalloonClicked?.Invoke();
                break;

            case NIN_BALLOONTIMEOUT:
                BalloonDismissed?.Invoke(NotificationDismissReason.TimedOut);
                break;

            case NIN_BALLOONHIDE:
                BalloonDismissed?.Invoke(NotificationDismissReason.ApplicationHidden);
                break;
        }
    }

    private nint HandleMessage(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        if (msg == WM_APP_TRAY)
        {
            var eventCode = (uint)(lParam & 0xFFFF);
            HandleTrayEvent(eventCode, allowPopupMenu: true);
            return 0;
        }

        if (s_taskbarCreatedMessage != 0 && msg == s_taskbarCreatedMessage && _isVisible)
        {
            // Explorer restarted: re-register the tray icon automatically.
            _isVisible = false;
            _ = Show();
            return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private NOTIFYICONDATAW BuildNotifyIconData(uint uFlags)
    {
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _messageHwnd,
            uID = _iconId,
            uFlags = uFlags,
            uCallbackMessage = WM_APP_TRAY,
            hIcon = _hIcon
        };
        if ((uFlags & NIF_TIP) != 0)
        {
            WriteFixedWString(data.szTip, 128, _tooltip);
        }
        return data;
    }

    private static void WriteFixedWString(char* dest, int maxChars, string value)
    {
        if (maxChars <= 0) return;
        var len = Math.Min(value.Length, maxChars - 1);
        for (var i = 0; i < len; i++)
        {
            dest[i] = value[i];
        }
        dest[len] = '\0';
    }

    private void EnsureNativeIcon()
    {
        if (_hIcon != 0) return;
        var img = _icon ?? TrayIconImage.CreateDefaultBrandIcon(32);
        _icon ??= img;
        ReplaceNativeIcon(CreateNativeIcon(img));
    }

    private void ReplaceNativeIcon(nint nextIcon)
    {
        if (_ownsHIcon && _hIcon != 0)
        {
            _ = DestroyIcon(_hIcon);
        }

        if (nextIcon != 0)
        {
            _hIcon = nextIcon;
            _ownsHIcon = true;
        }
        else
        {
            _hIcon = LoadIconW(0, IDI_APPLICATION);
            _ownsHIcon = false;
        }
    }

    private static nint CreateNativeIcon(TrayIconImage image)
    {
        if (image.HasPixelData)
        {
            var icon = CreateIconFromRgba(image.Width, image.Height, image.RgbaPixels.Span);
            if (icon != 0) return icon;
        }

        if (!string.IsNullOrWhiteSpace(image.IconFilePath) && File.Exists(image.IconFilePath))
        {
            fixed (char* pPath = image.IconFilePath)
            {
                var loaded = LoadImageW(0, pPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE);
                if (loaded != 0) return loaded;
            }
        }

        return 0;
    }

    /// <summary>Creates a genuine 32-bit alpha-blended Win32 <c>HICON</c> from straight RGBA8888 pixels.</summary>
    internal static nint CreateIconFromRgba(int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (!OperatingSystem.IsWindows() || width <= 0 || height <= 0 || rgba.Length < width * height * 4)
        {
            return 0;
        }

        var bih = new BITMAPV5HEADER
        {
            bV5Size = (uint)sizeof(BITMAPV5HEADER),
            bV5Width = width,
            bV5Height = -height, // top-down DIB
            bV5Planes = 1,
            bV5BitCount = 32,
            bV5Compression = 3, // BI_BITFIELDS
            bV5RedMask = 0x00FF0000,
            bV5GreenMask = 0x0000FF00,
            bV5BlueMask = 0x000000FF,
            bV5AlphaMask = 0xFF000000
        };

        void* pBits = null;
        var screenDc = GetDC(0);
        if (screenDc == 0) return 0;

        nint colorBmp = 0;
        nint maskBmp = 0;
        try
        {
            colorBmp = CreateDIBSection(screenDc, &bih, 0, &pBits, 0, 0);
            if (colorBmp == 0 || pBits == null) return 0;

            var dst = new Span<byte>(pBits, width * height * 4);
            for (var i = 0; i < width * height * 4; i += 4)
            {
                dst[i] = rgba[i + 2];     // B
                dst[i + 1] = rgba[i + 1]; // G
                dst[i + 2] = rgba[i];     // R
                dst[i + 3] = rgba[i + 3]; // A
            }

            // Provide a zero-initialized 1bpp AND mask so GDI never leaves uninitialized random bits in the icon mask.
            var maskStride = ((width + 15) / 16) * 2;
            var zeroMask = new byte[Math.Max(2, maskStride * height)];
            fixed (byte* pMask = zeroMask)
            {
                maskBmp = CreateBitmap(width, height, 1, 1, pMask);
            }
            if (maskBmp == 0) return 0;

            var info = new ICONINFO
            {
                fIcon = 1,
                hbmMask = maskBmp,
                hbmColor = colorBmp
            };
            return CreateIconIndirect(&info);
        }
        finally
        {
            if (colorBmp != 0) _ = DeleteObject(colorBmp);
            if (maskBmp != 0) _ = DeleteObject(maskBmp);
            _ = ReleaseDC(0, screenDc);
        }
    }

    private static void EnsureWindowClassRegistered(nint hInstance)
    {
        if (Volatile.Read(ref s_classAtom) != 0) return;
        lock (s_classLock)
        {
            if (Volatile.Read(ref s_classAtom) != 0) return;
            fixed (char* pTaskbar = "TaskbarCreated")
            {
                s_taskbarCreatedMessage = RegisterWindowMessageW(pTaskbar);
            }

            fixed (char* pClass = TrayWindowClassName)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = &TrayWndProc,
                    hInstance = hInstance,
                    lpszClassName = pClass
                };
                var atom = RegisterClassExW(&wc);
                if (atom != 0)
                {
                    Volatile.Write(ref s_classAtom, atom);
                }
            }
        }
    }

    private static nint CreateHiddenMessageWindow(nint hInstance)
    {
        fixed (char* pClass = TrayWindowClassName)
        {
            return CreateWindowExW(0, pClass, null, 0, 0, 0, 0, 0, 0, 0, hInstance, 0);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint TrayWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        if (s_instances.TryGetValue(hwnd, out var tray))
        {
            try
            {
                return tray.HandleMessage(hwnd, msg, wParam, lParam);
            }
            catch
            {
                return 0;
            }
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (OperatingSystem.IsWindows())
        {
            _ = Hide();
        }
        _disposed = true;

        if (_messageHwnd != 0)
        {
            _ = s_instances.TryRemove(_messageHwnd, out _);
            _ = DestroyWindow(_messageHwnd);
            _messageHwnd = 0;
        }

        if (_ownsHIcon && _hIcon != 0)
        {
            _ = DestroyIcon(_hIcon);
            _hIcon = 0;
            _ownsHIcon = false;
        }

        _menuItems.Clear();
        _commandIdToItemId.Clear();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        public fixed char szTip[128];
        public uint dwState;
        public uint dwStateMask;
        public fixed char szInfo[256];
        public uint uTimeoutOrVersion;
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public int fIcon;
        public uint xHotspot;
        public uint yHotspot;
        public nint hbmMask;
        public nint hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPV5HEADER
    {
        public uint bV5Size;
        public int bV5Width;
        public int bV5Height;
        public ushort bV5Planes;
        public ushort bV5BitCount;
        public uint bV5Compression;
        public uint bV5SizeImage;
        public int bV5XPelsPerMeter;
        public int bV5YPelsPerMeter;
        public uint bV5ClrUsed;
        public uint bV5ClrImportant;
        public uint bV5RedMask;
        public uint bV5GreenMask;
        public uint bV5BlueMask;
        public uint bV5AlphaMask;
        public uint bV5CSType;
        public fixed int bV5Endpoints[9];
        public uint bV5GammaRed;
        public uint bV5GammaGreen;
        public uint bV5GammaBlue;
        public uint bV5Intent;
        public uint bV5ProfileData;
        public uint bV5ProfileSize;
        public uint bV5Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetModuleHandleW(char* lpModuleName);

    [LibraryImport("shell32.dll")]
    private static partial int Shell_NotifyIconW(uint dwMessage, NOTIFYICONDATAW* lpData);

    [LibraryImport("user32.dll")]
    private static partial uint RegisterWindowMessageW(char* lpString);

    [LibraryImport("user32.dll")]
    private static partial ushort RegisterClassExW(WNDCLASSEXW* lpwcx);

    [LibraryImport("user32.dll")]
    private static partial nint CreateWindowExW(
        uint dwExStyle, char* lpClassName, char* lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll")]
    private static partial int AppendMenuW(nint hMenu, uint uFlags, nuint uIDNewItem, char* lpNewItem);

    [LibraryImport("user32.dll")]
    private static partial int TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hwnd, nint lptpm);

    [LibraryImport("user32.dll")]
    private static partial int DestroyMenu(nint hMenu);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(POINT* lpPoint);

    [LibraryImport("user32.dll")]
    private static partial int SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint LoadIconW(nint hInstance, nint lpIconName);

    [LibraryImport("user32.dll")]
    private static partial nint LoadImageW(nint hInst, char* name, uint type, int cx, int cy, uint fuLoad);

    [LibraryImport("user32.dll")]
    private static partial nint CreateIconIndirect(ICONINFO* piconinfo);

    [LibraryImport("user32.dll")]
    private static partial int DestroyIcon(nint hIcon);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hWnd, nint hDC);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint hdc, BITMAPV5HEADER* pbmi, uint usage, void** ppvBits, nint hSection, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, void* lpBits);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint ho);
}
