namespace WowUI.Platform.Abstractions;

/// <summary>Kind of entry inside a native system tray context menu.</summary>
public enum TrayMenuItemKind : byte
{
    Action = 0,
    Separator = 1,
    Checkable = 2,
    Submenu = 3
}

/// <summary>Mouse/pointer interaction kind received on a native system tray icon.</summary>
public enum TrayClickKind : byte
{
    LeftClick = 1,
    DoubleClick = 2,
    RightClick = 3,
    MiddleClick = 4
}

/// <summary>
/// Platform-neutral icon bitmap payload for system tray / menu bar status items.
/// Supports raw premultiplied or straight RGBA8888 pixels (width x height x 4 bytes) and/or an optional file path.
/// </summary>
public sealed class TrayIconImage
{
    public TrayIconImage(int width, int height, ReadOnlyMemory<byte> rgbaPixels, string? iconFilePath = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (width > 0 && height > 0 && rgbaPixels.Length < width * height * 4)
        {
            throw new ArgumentException($"RGBA buffer length ({rgbaPixels.Length}) is smaller than {width}x{height}x4.", nameof(rgbaPixels));
        }

        Width = width;
        Height = height;
        RgbaPixels = rgbaPixels;
        IconFilePath = iconFilePath;
    }

    public int Width { get; }
    public int Height { get; }
    public ReadOnlyMemory<byte> RgbaPixels { get; }
    public string? IconFilePath { get; }

    public bool HasPixelData => Width > 0 && Height > 0 && RgbaPixels.Length >= Width * Height * 4;

    /// <summary>Creates a file-path-backed icon reference (for example <c>.ico</c>, <c>.png</c>, or themed icon name).</summary>
    public static TrayIconImage FromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return new TrayIconImage(0, 0, ReadOnlyMemory<byte>.Empty, filePath);
    }

    /// <summary>
    /// Generates a crisp procedural WowUI emblem RGBA8888 icon (rounded blue-violet gradient badge with white 'W' mark)
    /// so apps have a valid native tray icon out of the box with zero external asset files.
    /// </summary>
    public static TrayIconImage CreateDefaultBrandIcon(int size = 32)
    {
        var dim = Math.Clamp(size, 16, 128);
        var pixels = new byte[dim * dim * 4];
        var half = dim * 0.5f;
        var corner = dim * 0.24f;

        for (var y = 0; y < dim; y++)
        {
            for (var x = 0; x < dim; x++)
            {
                var fx = x + 0.5f;
                var fy = y + 0.5f;

                // Signed distance to rounded square inset by 1px
                var qx = MathF.Abs(fx - half) - (half - corner - 1f);
                var qy = MathF.Abs(fy - half) - (half - corner - 1f);
                var dist = MathF.Sqrt(MathF.Max(qx, 0f) * MathF.Max(qx, 0f) + MathF.Max(qy, 0f) * MathF.Max(qy, 0f))
                    + MathF.Min(MathF.Max(qx, qy), 0f) - corner;

                var alpha = Math.Clamp(0.5f - dist, 0f, 1f);
                if (alpha <= 0f) continue;

                // Diagonal gradient: AntD Brand Blue (#1677FF) -> Violet (#722ED1)
                var t = Math.Clamp((fx + fy) / (2f * dim), 0f, 1f);
                var r = 22f + (114f - 22f) * t;
                var g = 119f + (46f - 119f) * t;
                var b = 255f + (209f - 255f) * t;

                // Draw crisp white 'W' glyph in normalized [0..1] coordinates
                var u = fx / dim;
                var v = fy / dim;
                if (IsInsideWMark(u, v))
                {
                    r = 255f;
                    g = 255f;
                    b = 255f;
                }

                var idx = (y * dim + x) * 4;
                pixels[idx] = (byte)Math.Clamp((int)MathF.Round(r), 0, 255);
                pixels[idx + 1] = (byte)Math.Clamp((int)MathF.Round(g), 0, 255);
                pixels[idx + 2] = (byte)Math.Clamp((int)MathF.Round(b), 0, 255);
                pixels[idx + 3] = (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
            }
        }

        return new TrayIconImage(dim, dim, pixels);
    }

    private static bool IsInsideWMark(float u, float v)
    {
        if (v < 0.27f || v > 0.74f || u < 0.18f || u > 0.82f) return false;
        const float halfStroke = 0.055f;
        return DistToSegment(u, v, 0.23f, 0.30f, 0.34f, 0.70f) <= halfStroke
            || DistToSegment(u, v, 0.34f, 0.70f, 0.50f, 0.42f) <= halfStroke
            || DistToSegment(u, v, 0.50f, 0.42f, 0.66f, 0.70f) <= halfStroke
            || DistToSegment(u, v, 0.66f, 0.70f, 0.77f, 0.30f) <= halfStroke;
    }

    private static float DistToSegment(float px, float py, float ax, float ay, float bx, float by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var lenSq = dx * dx + dy * dy;
        var t = lenSq > 1e-6f ? Math.Clamp(((px - ax) * dx + (py - ay) * dy) / lenSq, 0f, 1f) : 0f;
        var projX = ax + t * dx;
        var projY = ay + t * dy;
        return MathF.Sqrt((px - projX) * (px - projX) + (py - projY) * (py - projY));
    }
}

/// <summary>Declarative entry in a cross-platform native system tray context menu.</summary>
public sealed class TrayMenuItem
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public TrayMenuItemKind Kind { get; init; } = TrayMenuItemKind.Action;
    public bool IsEnabled { get; init; } = true;
    public bool IsChecked { get; init; }
    public IReadOnlyList<TrayMenuItem>? Children { get; init; }

    public static TrayMenuItem Action(string id, string label, bool enabled = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(label);
        return new TrayMenuItem { Id = id, Label = label, Kind = TrayMenuItemKind.Action, IsEnabled = enabled };
    }

    public static TrayMenuItem Check(string id, string label, bool isChecked = false, bool enabled = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(label);
        return new TrayMenuItem { Id = id, Label = label, Kind = TrayMenuItemKind.Checkable, IsChecked = isChecked, IsEnabled = enabled };
    }

    public static TrayMenuItem Separator()
        => new() { Kind = TrayMenuItemKind.Separator };

    public static TrayMenuItem Submenu(string id, string label, IReadOnlyList<TrayMenuItem> children, bool enabled = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(children);
        return new TrayMenuItem { Id = id, Label = label, Kind = TrayMenuItemKind.Submenu, Children = children, IsEnabled = enabled };
    }
}

/// <summary>
/// Platform-neutral system tray / status-bar icon contract (Native AOT safe).
/// Implemented natively on Windows (<c>Shell_NotifyIconW</c>), macOS (<c>NSStatusBar</c>/<c>NSMenu</c>),
/// and Linux (<c>StatusNotifierItem</c> D-Bus), with graceful unsupported fallback on mobile/browser platforms.
/// </summary>
public interface ISystemTrayIcon : IDisposable
{
    /// <summary>True when the current OS/platform supports native system tray / menu-bar icons.</summary>
    bool IsSupported { get; }

    /// <summary>True while the tray icon is currently shown in the OS shell.</summary>
    bool IsVisible { get; }

    /// <summary>Current hover tooltip string.</summary>
    string Tooltip { get; }

    /// <summary>Current icon bitmap/file payload, if configured.</summary>
    TrayIconImage? Icon { get; }

    /// <summary>Current native context menu entries.</summary>
    IReadOnlyList<TrayMenuItem> MenuItems { get; }

    /// <summary>Raised when the user clicks or double-clicks the tray icon.</summary>
    event Action<TrayClickKind>? Clicked;

    /// <summary>Raised with <see cref="TrayMenuItem.Id"/> when the user selects a context menu entry.</summary>
    event Action<string>? MenuItemActivated;

    /// <summary>Displays the tray icon in the OS notification area / status bar.</summary>
    bool Show();

    /// <summary>Hides/removes the tray icon from the OS notification area / status bar.</summary>
    bool Hide();

    /// <summary>Updates the hover tooltip shown when pointing at the tray icon.</summary>
    void SetTooltip(string tooltip);

    /// <summary>Updates the icon image rendered in the OS tray / menu bar.</summary>
    void SetIcon(TrayIconImage icon);

    /// <summary>Replaces the native context menu displayed on tray interaction.</summary>
    void SetMenu(IReadOnlyList<TrayMenuItem> items);

    /// <summary>Asynchronously displays the tray icon without blocking the UI thread.</summary>
    ValueTask<bool> ShowAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Show());
    }

    /// <summary>Asynchronously hides the tray icon without blocking the UI thread.</summary>
    ValueTask<bool> HideAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Hide());
    }

    /// <summary>Asynchronously updates the tray icon tooltip.</summary>
    ValueTask SetTooltipAsync(string tooltip, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetTooltip(tooltip);
        return ValueTask.CompletedTask;
    }

    /// <summary>Asynchronously updates the tray icon image.</summary>
    ValueTask SetIconAsync(TrayIconImage icon, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetIcon(icon);
        return ValueTask.CompletedTask;
    }

    /// <summary>Asynchronously replaces the tray context menu entries.</summary>
    ValueTask SetMenuAsync(IReadOnlyList<TrayMenuItem> items, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetMenu(items);
        return ValueTask.CompletedTask;
    }
}

/// <summary>Safe no-op <see cref="ISystemTrayIcon"/> for platforms without a desktop tray (Android, iOS, WebAssembly).</summary>
public sealed class UnsupportedSystemTrayIcon : ISystemTrayIcon
{
    public static UnsupportedSystemTrayIcon Instance { get; } = new();

    private UnsupportedSystemTrayIcon()
    {
    }

    public bool IsSupported => false;
    public bool IsVisible => false;
    public string Tooltip => string.Empty;
    public TrayIconImage? Icon => null;
    public IReadOnlyList<TrayMenuItem> MenuItems => [];

#pragma warning disable CS0067 // Interface events intentionally unused on unsupported stub
    public event Action<TrayClickKind>? Clicked;
    public event Action<string>? MenuItemActivated;
#pragma warning restore CS0067

    public bool Show() => false;
    public bool Hide() => true;
    public void SetTooltip(string tooltip) { }
    public void SetIcon(TrayIconImage icon) { }
    public void SetMenu(IReadOnlyList<TrayMenuItem> items) { }
    public void Dispose() { }
}

/// <summary>Deterministic in-memory <see cref="ISystemTrayIcon"/> for headless execution and automated testing.</summary>
public sealed class InMemorySystemTrayIcon : ISystemTrayIcon
{
    private readonly List<TrayMenuItem> _menuItems = [];
    private bool _disposed;

    public bool IsSupported => true;
    public bool IsVisible { get; private set; }
    public string Tooltip { get; private set; } = string.Empty;
    public TrayIconImage? Icon { get; private set; }
    public IReadOnlyList<TrayMenuItem> MenuItems => _menuItems;

    public int ShowCount { get; private set; }
    public int HideCount { get; private set; }
    public int MenuUpdateCount { get; private set; }

    public event Action<TrayClickKind>? Clicked;
    public event Action<string>? MenuItemActivated;

    public bool Show()
    {
        if (_disposed) return false;
        IsVisible = true;
        ShowCount++;
        return true;
    }

    public bool Hide()
    {
        if (_disposed) return false;
        IsVisible = false;
        HideCount++;
        return true;
    }

    public void SetTooltip(string tooltip)
    {
        ArgumentNullException.ThrowIfNull(tooltip);
        if (_disposed) return;
        Tooltip = tooltip;
    }

    public void SetIcon(TrayIconImage icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (_disposed) return;
        Icon = icon;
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
        MenuUpdateCount++;
    }

    public void SimulateClick(TrayClickKind kind)
    {
        if (!_disposed && IsVisible)
        {
            Clicked?.Invoke(kind);
        }
    }

    public bool SimulateMenuItemActivated(string itemId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        if (_disposed || !FindEnabledItem(_menuItems, itemId))
        {
            return false;
        }

        MenuItemActivated?.Invoke(itemId);
        return true;
    }

    private static bool FindEnabledItem(IReadOnlyList<TrayMenuItem> items, string id)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Kind is TrayMenuItemKind.Action or TrayMenuItemKind.Checkable
                && item.IsEnabled
                && string.Equals(item.Id, id, StringComparison.Ordinal))
            {
                return true;
            }
            if (item.Kind == TrayMenuItemKind.Submenu && item.IsEnabled && item.Children is not null)
            {
                if (FindEnabledItem(item.Children, id)) return true;
            }
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsVisible = false;
        _menuItems.Clear();
    }
}
