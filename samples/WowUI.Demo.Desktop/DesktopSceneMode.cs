namespace WowUI.Demo.Desktop;

/// <summary>Interactive visual scenes selectable from the desktop switcher bar or <c>--scene</c>.</summary>
public enum DesktopSceneMode : byte
{
    PerfLab = 0,
    StyleCompat = 1,
    Basic = 2,
    TextMeasure = 3,
    Typography = 4,
    RepaintBoundary = 5,
    Compositor = 6,
    Effects = 7,
    Images = 8,
    Animation = 9
}

/// <summary>Theme preset modes available in the desktop demo.</summary>
public enum DesktopThemePreset : byte
{
    Light = 0,
    Dark = 1,
    DarkCompact = 2
}

/// <summary>Parses and formats <see cref="DesktopSceneMode"/> values without runtime reflection.</summary>
public static class DesktopSceneModeInfo
{
    public static readonly DesktopSceneMode[] AllModes =
    [
        DesktopSceneMode.PerfLab,
        DesktopSceneMode.StyleCompat,
        DesktopSceneMode.Basic,
        DesktopSceneMode.TextMeasure,
        DesktopSceneMode.Typography,
        DesktopSceneMode.RepaintBoundary,
        DesktopSceneMode.Compositor,
        DesktopSceneMode.Effects,
        DesktopSceneMode.Images,
        DesktopSceneMode.Animation
    ];

    public static bool TryParse(string? raw, out DesktopSceneMode mode)
    {
        mode = DesktopSceneMode.PerfLab;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        switch (raw.Trim().ToLowerInvariant())
        {
            case "perf":
            case "perflab":
            case "perf-lab":
            case "perf-showcase":
                mode = DesktopSceneMode.PerfLab;
                return true;
            case "compat":
            case "style-compat":
            case "compat-showcase":
                mode = DesktopSceneMode.StyleCompat;
                return true;
            case "basic":
            case "showcase":
                mode = DesktopSceneMode.Basic;
                return true;
            case "text":
            case "text-measure":
            case "textmeasure":
            case "measure":
                mode = DesktopSceneMode.TextMeasure;
                return true;
            case "typo":
            case "typography":
            case "text-typography":
                mode = DesktopSceneMode.Typography;
                return true;
            case "rb":
            case "repaint":
            case "repaint-boundary":
                mode = DesktopSceneMode.RepaintBoundary;
                return true;
            case "compositor":
            case "clip":
                mode = DesktopSceneMode.Compositor;
                return true;
            case "effects":
            case "shadow":
            case "shadows":
                mode = DesktopSceneMode.Effects;
                return true;
            case "image":
            case "images":
                mode = DesktopSceneMode.Images;
                return true;
            case "anim":
            case "animation":
                mode = DesktopSceneMode.Animation;
                return true;
            default:
                return false;
        }
    }

    public static string GetShortLabel(DesktopSceneMode mode) => mode switch
    {
        DesktopSceneMode.PerfLab => "Perf Lab",
        DesktopSceneMode.StyleCompat => "Style Compat",
        DesktopSceneMode.Basic => "Basic",
        DesktopSceneMode.TextMeasure => "Text Measure",
        DesktopSceneMode.Typography => "Typography",
        DesktopSceneMode.RepaintBoundary => "Repaint",
        DesktopSceneMode.Compositor => "Compositor",
        DesktopSceneMode.Effects => "Effects",
        DesktopSceneMode.Images => "Images",
        DesktopSceneMode.Animation => "Animation",
        _ => "Perf Lab"
    };

    public static string GetSlug(DesktopSceneMode mode) => mode switch
    {
        DesktopSceneMode.PerfLab => "perflab",
        DesktopSceneMode.StyleCompat => "compat",
        DesktopSceneMode.Basic => "basic",
        DesktopSceneMode.TextMeasure => "text-measure",
        DesktopSceneMode.Typography => "typography",
        DesktopSceneMode.RepaintBoundary => "repaint-boundary",
        DesktopSceneMode.Compositor => "compositor",
        DesktopSceneMode.Effects => "effects",
        DesktopSceneMode.Images => "images",
        DesktopSceneMode.Animation => "animation",
        _ => "perflab"
    };
}
