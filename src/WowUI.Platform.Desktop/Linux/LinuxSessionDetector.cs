using System.Runtime.InteropServices;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>Linux display server protocol selected for native window creation.</summary>
public enum LinuxDisplayServer : byte
{
    Unknown = 0,
    Wayland = 1,
    X11 = 2
}

/// <summary>Resolved Linux display server session information and selection diagnostics.</summary>
public readonly record struct LinuxSessionInfo(
    LinuxDisplayServer Backend,
    string? WaylandDisplay,
    string? X11Display,
    bool WasOverridden,
    string SelectionReason);

/// <summary>
/// Detects whether to launch a native Wayland or X11 window on Linux based on
/// <c>WOWUI_LINUX_BACKEND</c>, <c>WAYLAND_DISPLAY</c>, <c>DISPLAY</c>, <c>XDG_SESSION_TYPE</c>,
/// and native client library availability (<c>libwayland-client.so.0</c> / <c>libX11.so.6</c>).
/// </summary>
public static class LinuxSessionDetector
{
    public const string BackendOverrideEnvVar = "WOWUI_LINUX_BACKEND";
    public const string WaylandDisplayEnvVar = "WAYLAND_DISPLAY";
    public const string X11DisplayEnvVar = "DISPLAY";
    public const string XdgSessionTypeEnvVar = "XDG_SESSION_TYPE";
    public const string WaylandClientLibrary = "libwayland-client.so.0";
    public const string X11ClientLibrary = "libX11.so.6";

    /// <summary>Inspects the live process environment and native Linux client libraries to choose Wayland or X11.</summary>
    public static LinuxSessionInfo Detect()
    {
        var backendOverride = Environment.GetEnvironmentVariable(BackendOverrideEnvVar);
        var waylandDisplay = Environment.GetEnvironmentVariable(WaylandDisplayEnvVar);
        var x11Display = Environment.GetEnvironmentVariable(X11DisplayEnvVar);
        var xdgSessionType = Environment.GetEnvironmentVariable(XdgSessionTypeEnvVar);

        var hasWaylandLib = OperatingSystem.IsLinux() && CanLoadLibrary(WaylandClientLibrary);
        var hasX11Lib = OperatingSystem.IsLinux() && CanLoadLibrary(X11ClientLibrary);

        return Detect(backendOverride, waylandDisplay, x11Display, xdgSessionType, hasWaylandLib, hasX11Lib);
    }

    /// <summary>
    /// Pure C# deterministic session selection logic (unit-testable on any OS without mutating environment variables).
    /// </summary>
    public static LinuxSessionInfo Detect(
        string? backendOverride,
        string? waylandDisplay,
        string? x11Display,
        string? xdgSessionType = null,
        bool waylandLibraryAvailable = true,
        bool x11LibraryAvailable = true)
    {
        var normalizedOverride = backendOverride?.Trim();
        var wlDisp = string.IsNullOrWhiteSpace(waylandDisplay) ? null : waylandDisplay.Trim();
        var xDisp = string.IsNullOrWhiteSpace(x11Display) ? null : x11Display.Trim();
        var sessionType = string.IsNullOrWhiteSpace(xdgSessionType) ? null : xdgSessionType.Trim();

        if (!string.IsNullOrEmpty(normalizedOverride))
        {
            if (string.Equals(normalizedOverride, "wayland", StringComparison.OrdinalIgnoreCase))
            {
                return new LinuxSessionInfo(
                    LinuxDisplayServer.Wayland,
                    wlDisp,
                    xDisp,
                    WasOverridden: true,
                    SelectionReason: $"{BackendOverrideEnvVar}=wayland");
            }

            if (string.Equals(normalizedOverride, "x11", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedOverride, "xlib", StringComparison.OrdinalIgnoreCase))
            {
                return new LinuxSessionInfo(
                    LinuxDisplayServer.X11,
                    wlDisp,
                    xDisp,
                    WasOverridden: true,
                    SelectionReason: $"{BackendOverrideEnvVar}=x11");
            }
        }

        if (wlDisp is not null && waylandLibraryAvailable)
        {
            return new LinuxSessionInfo(
                LinuxDisplayServer.Wayland,
                wlDisp,
                xDisp,
                WasOverridden: false,
                SelectionReason: $"{WaylandDisplayEnvVar} set and {WaylandClientLibrary} available");
        }

        if (xDisp is not null && x11LibraryAvailable)
        {
            var reason = wlDisp is not null && !waylandLibraryAvailable
                ? $"{WaylandClientLibrary} unavailable; fell back to {X11DisplayEnvVar}"
                : $"{X11DisplayEnvVar} set and {X11ClientLibrary} available";
            return new LinuxSessionInfo(
                LinuxDisplayServer.X11,
                wlDisp,
                xDisp,
                WasOverridden: false,
                SelectionReason: reason);
        }

        if (string.Equals(sessionType, "wayland", StringComparison.OrdinalIgnoreCase) && waylandLibraryAvailable)
        {
            return new LinuxSessionInfo(
                LinuxDisplayServer.Wayland,
                wlDisp,
                xDisp,
                WasOverridden: false,
                SelectionReason: $"{XdgSessionTypeEnvVar}=wayland");
        }

        if (string.Equals(sessionType, "x11", StringComparison.OrdinalIgnoreCase) && x11LibraryAvailable)
        {
            return new LinuxSessionInfo(
                LinuxDisplayServer.X11,
                wlDisp,
                xDisp,
                WasOverridden: false,
                SelectionReason: $"{XdgSessionTypeEnvVar}=x11");
        }

        return new LinuxSessionInfo(
            LinuxDisplayServer.Unknown,
            wlDisp,
            xDisp,
            WasOverridden: false,
            SelectionReason: "Neither Wayland nor X11 display server is available.");
    }

    private static bool CanLoadLibrary(string libraryName)
    {
        if (!NativeLibrary.TryLoad(libraryName, out var handle))
        {
            return false;
        }

        NativeLibrary.Free(handle);
        return true;
    }
}
