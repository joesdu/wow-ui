using System.Globalization;
using Microsoft.Extensions.Configuration;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;

namespace WowUI.Desktop;

/// <summary>
/// Main window and render loop options. Values from the <c>WowUI</c> configuration section (appsettings.json,
/// environment variables <c>WowUI__Title</c>, command line <c>--WowUI:Title=...</c>) override values set in code.
/// </summary>
public sealed class WowUIDesktopOptions
{
    /// <summary>Configuration section bound onto these options.</summary>
    public const string SectionName = "WowUI";

    /// <summary>Sentinel <see cref="TargetFps"/> value that follows display VSync (when <see cref="PaceToVSync"/> is enabled).</summary>
    public const int VSyncFps = 0;

    /// <summary>Sentinel <see cref="TargetFps"/> value that disables frame-rate limiting for uncapped rendering.</summary>
    public const int UncappedFps = -1;

    /// <summary>Minimum allowed positive manual FPS cap.</summary>
    public const int MinManualFps = 1;

    /// <summary>Maximum allowed positive manual FPS cap.</summary>
    public const int MaxManualFps = 1000;

    /// <summary>Window title.</summary>
    public string Title { get; set; } = "WowUI";

    /// <summary>Initial client width in logical pixels.</summary>
    public int Width { get; set; } = 1280;

    /// <summary>Initial client height in logical pixels.</summary>
    public int Height { get; set; } = 800;

    /// <summary>Minimum client width in logical pixels (<c>0</c> = platform default).</summary>
    public float MinWidth { get; set; }

    /// <summary>Minimum client height in logical pixels (<c>0</c> = platform default).</summary>
    public float MinHeight { get; set; }

    /// <summary>Centers the window on the primary work area.</summary>
    public bool CenterOnScreen { get; set; } = true;

    /// <summary>OS title bar (<see cref="WindowChromeMode.System"/>) or custom-drawn chrome (<see cref="WindowChromeMode.Borderless"/>).</summary>
    public WindowChromeMode ChromeMode { get; set; } = WindowChromeMode.System;

    /// <summary>Initial native window opacity in <c>[0.0, 1.0]</c> (default <c>1.0</c>, fully opaque). Ignored on unsupported backends.</summary>
    public float Opacity { get; set; } = 1f;

    /// <summary>Windows only: present through DirectComposition for flicker-free live resize.</summary>
    public bool EnableDirectComposition { get; set; } = true;

    /// <summary>
    /// Defers showing the main native window until after its first GPU frame is rendered and flushed (preventing a
    /// transparent DirectComposition frame flash on cold start). Always enabled automatically for <c>Run&lt;TRoot&gt;()</c>
    /// and <c>CreateSession&lt;TRoot&gt;()</c>; set <see langword="true"/> when opting in for custom <c>Run(session =&gt; ...)</c>.
    /// </summary>
    public bool DeferShow { get; set; }

    /// <summary>macOS borderless windows: keep the native AppKit traffic lights instead of self-drawn ones.</summary>
    public bool UseNativeMacOsTrafficLights { get; set; } = true;

    /// <summary>Renderer threading model; <see cref="RenderExecutionMode.SingleThreaded"/> renders on the UI thread.</summary>
    public RenderExecutionMode ExecutionMode { get; set; } = RenderExecutionMode.DualThreadPipelined;

    /// <summary>Optional font registry configuration (for example eager system font loading).</summary>
    public FontRegistryOptions? Fonts { get; set; }

    /// <summary>Maximum uncompressed CPU RGBA8888 byte budget for <see cref="ImageSourceRegistry"/> LRU caching (default 64 MiB; <c>&lt;= 0</c> = unbounded).</summary>
    public long MaxImageCacheBytes { get; set; } = ImageSourceRegistry.DefaultMaxDecodedBytes;

    /// <summary>Maximum GPU texture LRU cache budget in bytes for <c>ImpellerRenderBackend</c> (default 64 MiB).</summary>
    public long MaxTextureCacheBytes { get; set; } = 64L * 1024L * 1024L;

    /// <summary>When <see langword="true"/> (default), automatically trims native GPU caches and DisplayList scratch buffers while minimized.</summary>
    public bool TrimMemoryOnMinimize { get; set; } = true;

    /// <summary>Invoked with the native window after it is created and before the render backend attaches to it.</summary>
    public Action<INativeDesktopWindow>? ConfigureNativeWindow { get; set; }

    /// <summary>
    /// Routes pointer, wheel, keyboard and text input through <see cref="WowUIDesktopInputRouter"/>. Disable it when the
    /// application wires its own input handling to <see cref="WowUIDesktopSession.Window"/>.
    /// </summary>
    public bool EnableInputRouting { get; set; } = true;

    /// <summary>Sizes the root component to the window client area on every resize.</summary>
    public bool StretchRootToWindow { get; set; } = true;

    /// <summary>Windows: waits for the display's vertical blank between consecutive frames while animating (when <see cref="TargetFps"/> is <see cref="VSyncFps"/>).</summary>
    public bool PaceToVSync { get; set; } = true;

    /// <summary>
    /// Target frame rate cap in frames per second.
    /// <list type="bullet">
    /// <item><description><c>0</c> (<see cref="VSyncFps"/>, default): follow display VSync (honoring <see cref="PaceToVSync"/>).</description></item>
    /// <item><description><c>&gt; 0</c> (e.g. <c>30</c>, <c>60</c>, <c>120</c>, <c>144</c>, <c>240</c>): manually lock rendering to at most this many FPS.</description></item>
    /// <item><description><c>&lt; 0</c> (<see cref="UncappedFps"/>): uncap frame rate with no pacing wait.</description></item>
    /// </list>
    /// Configurable via <c>WowUI:TargetFps</c> or command line <c>--fps 60</c> / <c>--fps vsync</c> / <c>--fps uncapped</c>.
    /// </summary>
    public int TargetFps { get; set; } = VSyncFps;

    /// <summary>Maximum wait (ms) for OS events while idle; the loop renders only when something changed.</summary>
    public int IdleWaitMs { get; set; } = 50;

    /// <summary>
    /// Renders without a native window or GPU (CI / tests). Also enabled by the <c>--headless</c> command line switch.
    /// Headless runs exit after <see cref="AutoExitAfterFrames"/> frames (default 3).
    /// </summary>
    public bool Headless { get; set; }

    /// <summary>Closes the window after this many rendered frames (<c>0</c> = run until closed). Command line: <c>--smoke-test N</c>.</summary>
    public int AutoExitAfterFrames { get; set; }

    /// <summary>Windows only: saves the client area as BMP before auto-exit. Command line: <c>--screenshot path.bmp</c>.</summary>
    public string? ScreenshotPath { get; set; }

    /// <summary>Optional file dialog service override (primarily for tests or custom hosts; defaults to the native OS dialog service).</summary>
    public IFileDialogService? FileDialogs { get; set; }

    /// <summary>Optional WebView service override (primarily for tests or custom hosts; defaults to Windows Edge WebView2 or headless service).</summary>
    public IWebViewService? WebViews { get; set; }

    /// <summary>Optional print service override (primarily for tests or custom hosts; defaults to Windows winspool/GDI or headless service).</summary>
    public IPrintService? Prints { get; set; }

    /// <summary>Optional encrypted credential storage override (defaults to Windows DPAPI, macOS Keychain, Linux Secret Service, or headless memory store).</summary>
    public ISecureStorage? SecureStorage { get; set; }

    internal static readonly Dictionary<string, string> CommandLineSwitchMappings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["--smoke-test"] = SectionName + ":" + nameof(AutoExitAfterFrames),
        ["--screenshot"] = SectionName + ":" + nameof(ScreenshotPath),
        ["--fps"] = SectionName + ":" + nameof(TargetFps),
    };

    /// <summary>Normalizes a raw target FPS value into <see cref="UncappedFps"/>, <see cref="VSyncFps"/>, or [<see cref="MinManualFps"/>, <see cref="MaxManualFps"/>].</summary>
    public static int NormalizeTargetFps(int targetFps)
        => targetFps < 0 ? UncappedFps : targetFps == 0 ? VSyncFps : Math.Clamp(targetFps, MinManualFps, MaxManualFps);

    /// <summary>
    /// Parses a target FPS setting from configuration, CLI (<c>--fps</c>), or UI text.
    /// Supports <c>"vsync"</c>/<c>"auto"</c>/<c>"0"</c>, <c>"uncapped"</c>/<c>"max"</c>/<c>"unlimited"</c>/<c>"off"</c>/<c>"-1"</c>,
    /// and positive integers with optional <c>"fps"</c>/<c>"hz"</c> suffix (e.g. <c>"60"</c>, <c>"120fps"</c>, <c>"144Hz"</c>).
    /// </summary>
    public static bool TryParseTargetFps(string? raw, out int targetFps)
    {
        targetFps = VSyncFps;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var trimmed = raw.AsSpan().Trim();
        if (trimmed.Equals("vsync", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            targetFps = VSyncFps;
            return true;
        }

        if (trimmed.Equals("uncapped", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("max", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("unlimited", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            targetFps = UncappedFps;
            return true;
        }

        if (trimmed.EndsWith("fps", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^3].TrimEnd();
        }
        else if (trimmed.EndsWith("hz", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^2].TrimEnd();
        }

        if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        targetFps = NormalizeTargetFps(parsed);
        return true;
    }

    /// <summary>Formats a normalized <see cref="TargetFps"/> value for display (e.g. <c>"VSync"</c>, <c>"60 FPS"</c>, <c>"Uncapped"</c>).</summary>
    public static string FormatTargetFps(int targetFps) => NormalizeTargetFps(targetFps) switch
    {
        VSyncFps => "VSync",
        UncappedFps => "Uncapped",
        var fps => string.Create(CultureInfo.InvariantCulture, $"{fps} FPS")
    };

    /// <summary>Overrides option values present in <paramref name="section"/> (AOT-safe, no reflection binder).</summary>
    internal void ApplyConfiguration(IConfiguration section)
    {
        Title = section[nameof(Title)] ?? Title;
        Width = ReadInt(section, nameof(Width), Width);
        Height = ReadInt(section, nameof(Height), Height);
        MinWidth = ReadFloat(section, nameof(MinWidth), MinWidth);
        MinHeight = ReadFloat(section, nameof(MinHeight), MinHeight);
        CenterOnScreen = ReadBool(section, nameof(CenterOnScreen), CenterOnScreen);
        EnableDirectComposition = ReadBool(section, nameof(EnableDirectComposition), EnableDirectComposition);
        DeferShow = ReadBool(section, nameof(DeferShow), DeferShow);
        UseNativeMacOsTrafficLights = ReadBool(section, nameof(UseNativeMacOsTrafficLights), UseNativeMacOsTrafficLights);
        EnableInputRouting = ReadBool(section, nameof(EnableInputRouting), EnableInputRouting);
        StretchRootToWindow = ReadBool(section, nameof(StretchRootToWindow), StretchRootToWindow);
        PaceToVSync = ReadBool(section, nameof(PaceToVSync), PaceToVSync);
        TargetFps = TryParseTargetFps(section[nameof(TargetFps)], out var parsedFps)
            ? parsedFps
            : NormalizeTargetFps(TargetFps);
        IdleWaitMs = ReadInt(section, nameof(IdleWaitMs), IdleWaitMs);
        MaxImageCacheBytes = ReadLong(section, nameof(MaxImageCacheBytes), MaxImageCacheBytes);
        MaxTextureCacheBytes = ReadLong(section, nameof(MaxTextureCacheBytes), MaxTextureCacheBytes);
        TrimMemoryOnMinimize = ReadBool(section, nameof(TrimMemoryOnMinimize), TrimMemoryOnMinimize);
        if (Enum.TryParse<RenderExecutionMode>(section[nameof(ExecutionMode)], ignoreCase: true, out var mode))
        {
            ExecutionMode = mode;
        }
        Headless = ReadBool(section, nameof(Headless), Headless);
        AutoExitAfterFrames = ReadInt(section, nameof(AutoExitAfterFrames), AutoExitAfterFrames);
        ScreenshotPath = section[nameof(ScreenshotPath)] ?? ScreenshotPath;
        if (Enum.TryParse<WindowChromeMode>(section[nameof(ChromeMode)], ignoreCase: true, out var chrome))
        {
            ChromeMode = chrome;
        }
        var rawOpacity = ReadFloat(section, nameof(Opacity), Opacity);
        Opacity = WindowOpacityMath.TryNormalize(rawOpacity, out var normalizedOpacity) ? normalizedOpacity : 1f;
    }

    /// <summary>Creates a shallow copy of these options suitable for deriving secondary window settings.</summary>
    public WowUIDesktopOptions Clone() => new()
    {
        Title = Title,
        Width = Width,
        Height = Height,
        MinWidth = MinWidth,
        MinHeight = MinHeight,
        CenterOnScreen = CenterOnScreen,
        ChromeMode = ChromeMode,
        Opacity = Opacity,
        EnableDirectComposition = EnableDirectComposition,
        DeferShow = DeferShow,
        UseNativeMacOsTrafficLights = UseNativeMacOsTrafficLights,
        ExecutionMode = ExecutionMode,
        Fonts = Fonts,
        MaxImageCacheBytes = MaxImageCacheBytes,
        MaxTextureCacheBytes = MaxTextureCacheBytes,
        TrimMemoryOnMinimize = TrimMemoryOnMinimize,
        ConfigureNativeWindow = ConfigureNativeWindow,
        EnableInputRouting = EnableInputRouting,
        StretchRootToWindow = StretchRootToWindow,
        PaceToVSync = PaceToVSync,
        TargetFps = TargetFps,
        IdleWaitMs = IdleWaitMs,
        Headless = Headless,
        AutoExitAfterFrames = AutoExitAfterFrames,
        ScreenshotPath = ScreenshotPath,
        FileDialogs = FileDialogs
    };

    internal WindowCreateOptions ToWindowCreateOptions(nint ownerWindowHandle = 0, bool isModal = false, bool deferShow = false, bool activateOnShow = true) => new()
    {
        ChromeMode = ChromeMode,
        MinLogicalWidth = MinWidth,
        MinLogicalHeight = MinHeight,
        CenterOnScreen = CenterOnScreen,
        UseNativeMacOsTrafficLights = UseNativeMacOsTrafficLights,
        OwnerWindowHandle = ownerWindowHandle,
        IsModal = isModal,
        DeferShow = deferShow,
        ActivateOnShow = activateOnShow,
        Opacity = WindowOpacityMath.TryNormalize(Opacity, out var normalizedOpacity) ? normalizedOpacity : 1f
    };

    private static int ReadInt(IConfiguration section, string key, int fallback)
        => int.TryParse(section[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static long ReadLong(IConfiguration section, string key, long fallback)
        => long.TryParse(section[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static float ReadFloat(IConfiguration section, string key, float fallback)
        => float.TryParse(section[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static bool ReadBool(IConfiguration section, string key, bool fallback)
        => bool.TryParse(section[key], out var v) ? v : fallback;
}
