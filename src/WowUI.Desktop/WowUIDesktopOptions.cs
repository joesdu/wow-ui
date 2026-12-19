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

    /// <summary>Windows only: present through DirectComposition for flicker-free live resize.</summary>
    public bool EnableDirectComposition { get; set; } = true;

    /// <summary>macOS borderless windows: keep the native AppKit traffic lights instead of self-drawn ones.</summary>
    public bool UseNativeMacOsTrafficLights { get; set; } = true;

    /// <summary>Renderer threading model; <see cref="RenderExecutionMode.SingleThreaded"/> renders on the UI thread.</summary>
    public RenderExecutionMode ExecutionMode { get; set; } = RenderExecutionMode.DualThreadPipelined;

    /// <summary>Optional font registry configuration (for example eager system font loading).</summary>
    public FontRegistryOptions? Fonts { get; set; }

    /// <summary>Invoked with the native window after it is created and before the render backend attaches to it.</summary>
    public Action<INativeDesktopWindow>? ConfigureNativeWindow { get; set; }

    /// <summary>
    /// Routes pointer, wheel, keyboard and text input through <see cref="WowUIDesktopInputRouter"/>. Disable it when the
    /// application wires its own input handling to <see cref="WowUIDesktopSession.Window"/>.
    /// </summary>
    public bool EnableInputRouting { get; set; } = true;

    /// <summary>Sizes the root component to the window client area on every resize.</summary>
    public bool StretchRootToWindow { get; set; } = true;

    /// <summary>Windows: waits for the display's vertical blank between consecutive frames while animating.</summary>
    public bool PaceToVSync { get; set; } = true;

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

    internal static readonly Dictionary<string, string> CommandLineSwitchMappings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["--smoke-test"] = SectionName + ":" + nameof(AutoExitAfterFrames),
        ["--screenshot"] = SectionName + ":" + nameof(ScreenshotPath),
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
        UseNativeMacOsTrafficLights = ReadBool(section, nameof(UseNativeMacOsTrafficLights), UseNativeMacOsTrafficLights);
        EnableInputRouting = ReadBool(section, nameof(EnableInputRouting), EnableInputRouting);
        StretchRootToWindow = ReadBool(section, nameof(StretchRootToWindow), StretchRootToWindow);
        PaceToVSync = ReadBool(section, nameof(PaceToVSync), PaceToVSync);
        IdleWaitMs = ReadInt(section, nameof(IdleWaitMs), IdleWaitMs);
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
        EnableDirectComposition = EnableDirectComposition,
        UseNativeMacOsTrafficLights = UseNativeMacOsTrafficLights,
        ExecutionMode = ExecutionMode,
        Fonts = Fonts,
        ConfigureNativeWindow = ConfigureNativeWindow,
        EnableInputRouting = EnableInputRouting,
        StretchRootToWindow = StretchRootToWindow,
        PaceToVSync = PaceToVSync,
        IdleWaitMs = IdleWaitMs,
        Headless = Headless,
        AutoExitAfterFrames = AutoExitAfterFrames,
        ScreenshotPath = ScreenshotPath,
        FileDialogs = FileDialogs
    };

    internal WindowCreateOptions ToWindowCreateOptions(nint ownerWindowHandle = 0, bool isModal = false) => new()
    {
        ChromeMode = ChromeMode,
        MinLogicalWidth = MinWidth,
        MinLogicalHeight = MinHeight,
        CenterOnScreen = CenterOnScreen,
        UseNativeMacOsTrafficLights = UseNativeMacOsTrafficLights,
        OwnerWindowHandle = ownerWindowHandle,
        IsModal = isModal
    };

    private static int ReadInt(IConfiguration section, string key, int fallback)
        => int.TryParse(section[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static float ReadFloat(IConfiguration section, string key, float fallback)
        => float.TryParse(section[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static bool ReadBool(IConfiguration section, string key, bool fallback)
        => bool.TryParse(section[key], out var v) ? v : fallback;
}
