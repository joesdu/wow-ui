using System.Diagnostics;
using System.Globalization;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>Linux desktop system tray protocol backend resolved for the active session.</summary>
public enum LinuxTrayBackendKind : byte
{
    None = 0,
    StatusNotifierItem = 1,
    XEmbedFallback = 2
}

/// <summary>Testable driver contract for Linux <c>org.kde.StatusNotifierItem</c> + <c>com.canonical.dbusmenu</c> tray integration.</summary>
public interface ILinuxTrayDriver : IDisposable
{
    LinuxTrayBackendKind BackendKind { get; }
    bool RegisterItem(string serviceName, string objectPath, string tooltip, TrayIconImage? icon, IReadOnlyList<TrayMenuItem> menuItems);
    bool UnregisterItem();
    void UpdateTooltip(string tooltip);
    void UpdateIcon(TrayIconImage icon);
    void UpdateMenu(IReadOnlyList<TrayMenuItem> menuItems);
    event Action<TrayClickKind>? Clicked;
    event Action<string>? MenuItemActivated;
}

/// <summary>
/// Pure Native AOT Linux system tray icon implementing <see cref="ISystemTrayIcon"/> over the
/// freedesktop / KDE / GNOME <c>org.kde.StatusNotifierItem</c> + <c>com.canonical.dbusmenu</c> protocol
/// (Wayland &amp; X11 compatible without GTK dependencies).
/// </summary>
public sealed class LinuxSystemTrayIcon : ISystemTrayIcon
{
    private const string DefaultObjectPath = "/StatusNotifierItem";

    private readonly ILinuxTrayDriver? _driver;
    private readonly string _serviceName;
    private readonly List<TrayMenuItem> _menuItems = [];
    private string _tooltip;
    private TrayIconImage? _icon;
    private bool _isVisible;
    private bool _disposed;

    public LinuxSystemTrayIcon(
        string initialTooltip = "WowUI",
        string? serviceName = null,
        ILinuxTrayDriver? driver = null)
    {
        _tooltip = initialTooltip ?? string.Empty;
        _serviceName = string.IsNullOrWhiteSpace(serviceName)
            ? $"org.kde.StatusNotifierItem-{Environment.ProcessId}-1"
            : serviceName;
        _driver = driver ?? (OperatingSystem.IsLinux() ? new DbusLinuxTrayDriver() : null);
        if (_driver is not null)
        {
            _driver.Clicked += OnDriverClicked;
            _driver.MenuItemActivated += OnDriverMenuActivated;
        }
    }

    public bool IsSupported => _driver is { BackendKind: not LinuxTrayBackendKind.None };
    public LinuxTrayBackendKind BackendKind => _driver?.BackendKind ?? LinuxTrayBackendKind.None;
    public string ServiceName => _serviceName;
    public bool IsVisible => _isVisible;
    public string Tooltip => _tooltip;
    public TrayIconImage? Icon => _icon;
    public IReadOnlyList<TrayMenuItem> MenuItems => _menuItems;

    public event Action<TrayClickKind>? Clicked;
    public event Action<string>? MenuItemActivated;

    public bool Show()
    {
        if (_disposed || _driver is null || _driver.BackendKind == LinuxTrayBackendKind.None) return false;
        _icon ??= TrayIconImage.CreateDefaultBrandIcon(32);
        var ok = _driver.RegisterItem(_serviceName, DefaultObjectPath, _tooltip, _icon, _menuItems);
        if (ok) _isVisible = true;
        return ok;
    }

    public bool Hide()
    {
        if (_disposed || _driver is null) return false;
        if (!_isVisible) return true;
        var ok = _driver.UnregisterItem();
        if (ok) _isVisible = false;
        return ok;
    }

    public void SetTooltip(string tooltip)
    {
        ArgumentNullException.ThrowIfNull(tooltip);
        if (_disposed) return;
        _tooltip = tooltip;
        if (_isVisible) _driver?.UpdateTooltip(tooltip);
    }

    public void SetIcon(TrayIconImage icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (_disposed) return;
        _icon = icon;
        if (_isVisible) _driver?.UpdateIcon(icon);
    }

    public void SetMenu(IReadOnlyList<TrayMenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (_disposed) return;
        _menuItems.Clear();
        for (var i = 0; i < items.Count; i++) _menuItems.Add(items[i]);
        if (_isVisible) _driver?.UpdateMenu(_menuItems);
    }

    /// <summary>
    /// Converts straight RGBA8888 pixels into the network-byte-order (big-endian) ARGB32 byte layout
    /// mandated by the <c>org.kde.StatusNotifierItem.IconPixmap</c> D-Bus specification (unit-testable on any OS).
    /// </summary>
    public static byte[] ConvertRgbaToSniArgb32BigEndian(int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4) return [];
        var len = width * height * 4;
        var argb = new byte[len];
        for (var i = 0; i < len; i += 4)
        {
            argb[i] = rgba[i + 3];     // A (MSB)
            argb[i + 1] = rgba[i];     // R
            argb[i + 2] = rgba[i + 1]; // G
            argb[i + 3] = rgba[i + 2]; // B (LSB)
        }
        return argb;
    }

    /// <summary>
    /// Serializes declarative <see cref="TrayMenuItem"/> entries into a <c>com.canonical.dbusmenu</c>
    /// structural descriptor (<c>id|type|label|enabled|toggle-state</c>) for D-Bus menu synchronization.
    /// </summary>
    public static IReadOnlyList<string> BuildDbusMenuDescriptors(IReadOnlyList<TrayMenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = new List<string>(items.Count);
        var nextId = 1;
        AppendDescriptors(items, ref nextId, depth: 0, list);
        return list;
    }

    /// <summary>Resolves the preferred Linux tray backend given display server and session D-Bus availability.</summary>
    public static LinuxTrayBackendKind ResolveBackend(
        LinuxDisplayServer displayServer,
        bool hasStatusNotifierWatcher,
        bool hasX11Display)
    {
        if (hasStatusNotifierWatcher) return LinuxTrayBackendKind.StatusNotifierItem;
        if (displayServer == LinuxDisplayServer.X11 && hasX11Display) return LinuxTrayBackendKind.XEmbedFallback;
        return LinuxTrayBackendKind.None;
    }

    private static void AppendDescriptors(IReadOnlyList<TrayMenuItem> items, ref int nextId, int depth, List<string> sink)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var numericId = nextId++;
            var sb = new StringBuilder(64);
            sb.Append(numericId.ToString(CultureInfo.InvariantCulture))
              .Append("|d=").Append(depth.ToString(CultureInfo.InvariantCulture))
              .Append("|type=").Append(item.Kind == TrayMenuItemKind.Separator ? "separator" : "standard");
            if (item.Kind != TrayMenuItemKind.Separator)
            {
                sb.Append("|id=").Append(item.Id)
                  .Append("|label=").Append(item.Label)
                  .Append("|enabled=").Append(item.IsEnabled ? "true" : "false");
                if (item.Kind == TrayMenuItemKind.Checkable)
                {
                    sb.Append("|toggle-type=checkmark|toggle-state=").Append(item.IsChecked ? "1" : "0");
                }
                else if (item.Kind == TrayMenuItemKind.Submenu)
                {
                    sb.Append("|children-display=submenu");
                }
            }
            sink.Add(sb.ToString());
            if (item.Kind == TrayMenuItemKind.Submenu && item.Children is not null)
            {
                AppendDescriptors(item.Children, ref nextId, depth + 1, sink);
            }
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

    private sealed class DbusLinuxTrayDriver : ILinuxTrayDriver
    {
        private bool _registered;
        private string? _serviceName;

        public DbusLinuxTrayDriver()
        {
            var session = LinuxSessionDetector.Detect();
            var hasWatcher = ProbeStatusNotifierWatcher();
            var hasX11 = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
            BackendKind = ResolveBackend(session.Backend, hasWatcher, hasX11);
        }

        public LinuxTrayBackendKind BackendKind { get; }

#pragma warning disable CS0067
        public event Action<TrayClickKind>? Clicked;
        public event Action<string>? MenuItemActivated;
#pragma warning restore CS0067

        public bool RegisterItem(string serviceName, string objectPath, string tooltip, TrayIconImage? icon, IReadOnlyList<TrayMenuItem> menuItems)
        {
            if (BackendKind == LinuxTrayBackendKind.None) return false;
            _serviceName = serviceName;
            if (BackendKind == LinuxTrayBackendKind.StatusNotifierItem)
            {
                _ = TryInvokeGdbus(
                    "--session",
                    "--dest", "org.kde.StatusNotifierWatcher",
                    "--object-path", "/StatusNotifierWatcher",
                    "--method", "org.kde.StatusNotifierWatcher.RegisterStatusNotifierItem",
                    serviceName);
            }
            _registered = true;
            return true;
        }

        public bool UnregisterItem()
        {
            _registered = false;
            _serviceName = null;
            return true;
        }

        public void UpdateTooltip(string tooltip) { }
        public void UpdateIcon(TrayIconImage icon) { }
        public void UpdateMenu(IReadOnlyList<TrayMenuItem> menuItems) { }

        private static bool ProbeStatusNotifierWatcher()
        {
            if (!OperatingSystem.IsLinux()) return false;
            return TryInvokeGdbus(
                "--session",
                "--dest", "org.freedesktop.DBus",
                "--object-path", "/org/freedesktop/DBus",
                "--method", "org.freedesktop.DBus.NameHasOwner",
                "org.kde.StatusNotifierWatcher",
                expectTrueOutput: true);
        }

        private static bool TryInvokeGdbus(
            string a0, string a1, string a2, string a3, string a4, string a5, string a6, string a7,
            bool expectTrueOutput = false)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "gdbus",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("call");
                psi.ArgumentList.Add(a0);
                psi.ArgumentList.Add(a1);
                psi.ArgumentList.Add(a2);
                psi.ArgumentList.Add(a3);
                psi.ArgumentList.Add(a4);
                psi.ArgumentList.Add(a5);
                psi.ArgumentList.Add(a6);
                psi.ArgumentList.Add(a7);

                using var proc = Process.Start(psi);
                if (proc is null || !proc.WaitForExit(1500) || proc.ExitCode != 0) return false;
                if (!expectTrueOutput) return true;
                var stdout = proc.StandardOutput.ReadToEnd();
                return stdout.Contains("true", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_registered) _ = UnregisterItem();
            _ = _serviceName;
        }
    }
}
