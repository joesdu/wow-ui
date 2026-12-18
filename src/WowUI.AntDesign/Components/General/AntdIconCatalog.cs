using System.Collections.Concurrent;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Built-in Ant Design icon identifiers rendered natively via GPU vector <see cref="VectorPath"/>.</summary>
public enum AntIconName : ushort
{
    None = 0,
    // Directional
    Down = 1,
    Up = 2,
    Left = 3,
    Right = 4,
    DoubleLeft = 5,
    DoubleRight = 6,
    ArrowUp = 7,
    ArrowDown = 8,
    ArrowLeft = 9,
    ArrowRight = 10,
    VerticalAlignTop = 11,
    MenuFold = 12,
    MenuUnfold = 13,
    Swap = 14,
    CaretDown = 15,
    CaretUp = 16,
    CaretRight = 17,

    // Status & Feedback
    Check = 20,
    CheckCircle = 21,
    CheckCircleFilled = 22,
    Close = 23,
    CloseCircle = 24,
    CloseCircleFilled = 25,
    InfoCircle = 26,
    InfoCircleFilled = 27,
    ExclamationCircle = 28,
    ExclamationCircleFilled = 29,
    Warning = 30,
    WarningFilled = 31,
    QuestionCircle = 32,
    QuestionCircleFilled = 33,
    Stop = 34,
    Loading = 35,

    // Actions
    Plus = 40,
    Minus = 41,
    Search = 42,
    Delete = 43,
    Edit = 44,
    Copy = 45,
    Download = 46,
    Upload = 47,
    CloudUpload = 48,
    Reload = 49,
    Sync = 50,
    ZoomIn = 51,
    ZoomOut = 52,
    RotateLeft = 53,
    RotateRight = 54,
    Filter = 55,
    Link = 56,
    More = 57,
    Ellipsis = 58,
    ShareAlt = 59,

    // Application & Objects
    Home = 60,
    User = 61,
    Team = 62,
    Setting = 63,
    Appstore = 64,
    Bars = 65,
    Calendar = 66,
    ClockCircle = 67,
    Star = 68,
    StarFilled = 69,
    Heart = 70,
    HeartFilled = 71,
    Eye = 72,
    EyeInvisible = 73,
    Folder = 74,
    FolderOpen = 75,
    File = 76,
    FileText = 77,
    Inbox = 78,
    Picture = 79,
    Bell = 80,
    Mail = 81,
    Tag = 82,
    Lock = 83,
    Unlock = 84,
    BgColors = 85,
    Qrcode = 86,
    CustomerService = 87,
    Comment = 88,

    // Window Chrome
    WindowMinimize = 89,
    WindowMaximize = 90,
    WindowRestore = 91,
    WindowClose = 92
}

/// <summary>Descriptor for a built-in Ant Design vector icon on a 24x24 viewBox.</summary>
public readonly record struct AntIconGlyph(
    VectorPath Path,
    bool IsFilled,
    float StrokeWidth = 2f,
    float ViewBoxSize = 24f,
    VectorFillRule FillRule = VectorFillRule.NonZero);

/// <summary>
/// Zero-dependency catalog of 68 built-in Ant Design icons compiled to cached <see cref="VectorPath"/> instances
/// for crisp native GPU rendering across NImpeller and Skwasm.
/// </summary>
public static class AntdIconCatalog
{
    private static readonly ConcurrentDictionary<AntIconName, AntIconGlyph> BuiltInCache = new();
    private static readonly ConcurrentDictionary<string, VectorPath> CustomSvgCache = new(StringComparer.Ordinal);

    /// <summary>Resolves a cached <see cref="AntIconGlyph"/> for <paramref name="name"/>.</summary>
    public static AntIconGlyph GetGlyph(AntIconName name)
    {
        if (name == AntIconName.None)
        {
            return new AntIconGlyph(VectorPath.Empty, IsFilled: true);
        }

        return BuiltInCache.GetOrAdd(name, static icon =>
        {
            var (svg, filled, strokeWidth) = GetSvgDefinition(icon);
            return new AntIconGlyph(VectorPath.ParseSvg(svg), filled, strokeWidth);
        });
    }

    /// <summary>Parses and caches an arbitrary custom SVG path string into an immutable <see cref="VectorPath"/>.</summary>
    public static VectorPath GetOrParseCustomSvg(string svgPath)
    {
        if (string.IsNullOrWhiteSpace(svgPath)) return VectorPath.Empty;
        return CustomSvgCache.GetOrAdd(svgPath, static d => VectorPath.ParseSvg(d));
    }

    private static (string Svg, bool Filled, float StrokeWidth) GetSvgDefinition(AntIconName icon) => icon switch
    {
        // Directional (stroked clean 24x24 geometry)
        AntIconName.Down => ("M6 9L12 15L18 9", false, 2f),
        AntIconName.Up => ("M18 15L12 9L6 15", false, 2f),
        AntIconName.Left => ("M15 6L9 12L15 18", false, 2f),
        AntIconName.Right => ("M9 6L15 12L9 18", false, 2f),
        AntIconName.DoubleLeft => ("M12 6L6 12L12 18M18 6L12 12L18 18", false, 2f),
        AntIconName.DoubleRight => ("M6 6L12 12L6 18M12 6L18 12L12 18", false, 2f),
        AntIconName.ArrowUp => ("M12 19V5M5 12L12 5L19 12", false, 2f),
        AntIconName.ArrowDown => ("M12 5V19M5 12L12 19L19 12", false, 2f),
        AntIconName.ArrowLeft => ("M19 12H5M12 5L5 12L12 19", false, 2f),
        AntIconName.ArrowRight => ("M5 12H19M12 5L19 12L12 19", false, 2f),
        AntIconName.VerticalAlignTop => ("M4 5H20M12 20V9M7 14L12 9L17 14", false, 2f),
        AntIconName.MenuFold => ("M3 6H21M9 12H21M3 18H21M6 9L3 12L6 15", false, 2f),
        AntIconName.MenuUnfold => ("M3 6H21M9 12H21M3 18H21M3 9L6 12L3 15", false, 2f),
        AntIconName.Swap => ("M4 8H20M16 4L20 8L16 12M20 16H4M8 12L4 16L8 20", false, 2f),
        AntIconName.CaretDown => ("M7 10L12 16L17 10Z", true, 0f),
        AntIconName.CaretUp => ("M7 14L12 8L17 14Z", true, 0f),
        AntIconName.CaretRight => ("M10 7L16 12L10 17Z", true, 0f),

        // Status & Feedback
        AntIconName.Check => ("M5 13L9.5 17.5L19 7", false, 2.2f),
        AntIconName.CheckCircle => ("M12 2A10 10 0 1 1 11.99 2ZM8 12.5L10.8 15.3L16.5 9.2", false, 1.9f),
        AntIconName.CheckCircleFilled => ("M12 2A10 10 0 1 1 2 12A10 10 0 0 1 12 2ZM16.8 8.3L10.7 14.4L7.7 11.4L6.3 12.8L10.7 17.2L18.2 9.7Z", true, 0f),
        AntIconName.Close => ("M6 6L18 18M18 6L6 18", false, 2.1f),
        AntIconName.CloseCircle => ("M12 2A10 10 0 1 1 11.99 2ZM9 9L15 15M15 9L9 15", false, 1.9f),
        AntIconName.CloseCircleFilled => ("M12 2A10 10 0 1 1 2 12A10 10 0 0 1 12 2ZM15.5 7.1L12 10.6L8.5 7.1L7.1 8.5L10.6 12L7.1 15.5L8.5 16.9L12 13.4L15.5 16.9L16.9 15.5L13.4 12L16.9 8.5Z", true, 0f),
        AntIconName.InfoCircle => ("M12 2A10 10 0 1 1 11.99 2ZM12 11V17M12 7.5V8", false, 1.9f),
        AntIconName.InfoCircleFilled => ("M12 2A10 10 0 1 1 2 12A10 10 0 0 1 12 2ZM11 10V17H13V10ZM11 6.8V8.8H13V6.8Z", true, 0f),
        AntIconName.ExclamationCircle => ("M12 2A10 10 0 1 1 11.99 2ZM12 7V13M12 16.2V16.8", false, 1.9f),
        AntIconName.ExclamationCircleFilled => ("M12 2A10 10 0 1 1 2 12A10 10 0 0 1 12 2ZM11 6.8V13.4H13V6.8ZM11 15.2V17.2H13V15.2Z", true, 0f),
        AntIconName.Warning => ("M12 3L21.5 19.5H2.5ZM12 9V14M12 16.8V17.2", false, 1.9f),
        AntIconName.WarningFilled => ("M12 2.5L22 20H2ZM11 9V14.5H13V9ZM11 16V18H13V16Z", true, 0f),
        AntIconName.QuestionCircle => ("M12 2A10 10 0 1 1 11.99 2ZM9.4 9.2A2.6 2.6 0 1 1 13.6 11.3C12.7 11.9 12 12.6 12 13.8M12 16.8V17.2", false, 1.9f),
        AntIconName.QuestionCircleFilled => ("M12 2A10 10 0 1 1 2 12A10 10 0 0 1 12 2ZM11 15.5V17.5H13V15.5ZM12 6.5C9.9 6.5 8.5 7.8 8.5 9.6H10.4C10.4 8.7 11.1 8.2 12 8.2C12.9 8.2 13.5 8.7 13.5 9.4C13.5 10.1 13 10.5 12.1 11.1C11.2 11.7 10.9 12.4 10.9 13.8V14.2H12.8V13.8C12.8 13 13.1 12.6 13.9 12C14.8 11.4 15.5 10.6 15.5 9.3C15.5 7.6 14.1 6.5 12 6.5Z", true, 0f),
        AntIconName.Stop => ("M12 2A10 10 0 1 1 11.99 2ZM5.6 5.6L18.4 18.4", false, 2f),
        AntIconName.Loading => ("M12 3A9 9 0 0 1 21 12", false, 2.4f),

        // Actions
        AntIconName.Plus => ("M12 5V19M5 12H19", false, 2f),
        AntIconName.Minus => ("M5 12H19", false, 2f),
        AntIconName.Search => ("M11 4A7 7 0 1 1 10.99 4ZM16.2 16.2L20.5 20.5", false, 2f),
        AntIconName.Delete => ("M4 7H20M9 7V4H15V7M6 7L7 20H17L18 7M10 11V16M14 11V16", false, 1.8f),
        AntIconName.Edit => ("M4 20H8L19 9L15 5L4 16ZM13 7L17 11", false, 1.8f),
        AntIconName.Copy => ("M9 9H19V19H9ZM5 15V5H15", false, 1.8f),
        AntIconName.Download => ("M12 4V15M7 10L12 15L17 10M4 19H20", false, 2f),
        AntIconName.Upload => ("M12 15V4M7 9L12 4L17 9M4 19H20", false, 2f),
        AntIconName.CloudUpload => ("M7 18H18A4 4 0 0 0 18.5 10.1A5.5 5.5 0 0 0 7.7 8.8A4.2 4.2 0 0 0 7 18ZM12 12V19M9.5 14.5L12 12L14.5 14.5", false, 1.8f),
        AntIconName.Reload => ("M20 12A8 8 0 1 1 17.6 6.3M20 4V9H15", false, 2f),
        AntIconName.Sync => ("M20 11A8 8 0 0 0 6.3 6.3M4 13A8 8 0 0 0 17.7 17.7M20 5V11H14M4 19V13H10", false, 1.9f),
        AntIconName.ZoomIn => ("M11 4A7 7 0 1 1 10.99 4ZM16.2 16.2L20.5 20.5M11 8V14M8 11H14", false, 1.9f),
        AntIconName.ZoomOut => ("M11 4A7 7 0 1 1 10.99 4ZM16.2 16.2L20.5 20.5M8 11H14", false, 1.9f),
        AntIconName.RotateLeft => ("M7 7A7.5 7.5 0 1 1 4.6 14M4 4V9H9", false, 2f),
        AntIconName.RotateRight => ("M17 7A7.5 7.5 0 1 0 19.4 14M20 4V9H15", false, 2f),
        AntIconName.Filter => ("M3 5H21L14 13V19L10 21V13Z", false, 1.8f),
        AntIconName.Link => ("M10 14A4.5 4.5 0 0 0 16.4 14L19 11.4A4.5 4.5 0 0 0 12.6 5L10.8 6.8M14 10A4.5 4.5 0 0 0 7.6 10L5 12.6A4.5 4.5 0 0 0 11.4 19L13.2 17.2", false, 1.9f),
        AntIconName.More => ("M12 5.5A1.5 1.5 0 1 1 11.99 5.5ZM12 11.5A1.5 1.5 0 1 1 11.99 11.5ZM12 17.5A1.5 1.5 0 1 1 11.99 17.5Z", true, 0f),
        AntIconName.Ellipsis => ("M6 10.5A1.5 1.5 0 1 1 5.99 10.5ZM12 10.5A1.5 1.5 0 1 1 11.99 10.5ZM18 10.5A1.5 1.5 0 1 1 17.99 10.5Z", true, 0f),
        AntIconName.ShareAlt => ("M18 4A2.5 2.5 0 1 1 17.99 4ZM6 10A2.5 2.5 0 1 1 5.99 10ZM18 16A2.5 2.5 0 1 1 17.99 16ZM8.2 11.2L15.8 7.3M8.2 13.8L15.8 17.7", false, 1.8f),

        // Application & Objects
        AntIconName.Home => ("M3 11L12 3L21 11M5 10V20H10V14H14V20H19V10", false, 1.8f),
        AntIconName.User => ("M12 4A4 4 0 1 1 11.99 4ZM4 20C4 16 7.5 14 12 14C16.5 14 20 16 20 20", false, 1.9f),
        AntIconName.Team => ("M9 5A3.2 3.2 0 1 1 8.99 5ZM16.5 6.5A2.5 2.5 0 1 1 16.49 6.5ZM3 19C3 16 5.8 14 9 14C12.2 14 15 16 15 19M15 14.5C18 14.7 21 16.2 21 19", false, 1.8f),
        AntIconName.Setting => ("M12 8.5A3.5 3.5 0 1 1 11.99 8.5ZM12 2V5M12 19V22M4.9 4.9L7 7M17 17L19.1 19.1M2 12H5M19 12H22M4.9 19.1L7 17M17 7L19.1 4.9", false, 1.9f),
        AntIconName.Appstore => ("M4 4H10V10H4ZM14 4H20V10H14ZM4 14H10V20H4ZM14 14H20V20H14Z", false, 1.8f),
        AntIconName.Bars => ("M4 6H20M4 12H20M4 18H20", false, 2f),
        AntIconName.Calendar => ("M4 6H20V20H4ZM8 3V7M16 3V7M4 10H20", false, 1.8f),
        AntIconName.ClockCircle => ("M12 2A10 10 0 1 1 11.99 2ZM12 7V12L15.5 14", false, 1.9f),
        AntIconName.Star => ("M12 3L14.9 8.9L21.4 9.8L16.7 14.4L17.8 20.9L12 17.8L6.2 20.9L7.3 14.4L2.6 9.8L9.1 8.9Z", false, 1.8f),
        AntIconName.StarFilled => ("M12 2.6L15 8.8L21.8 9.8L16.9 14.5L18.1 21.3L12 18.1L5.9 21.3L7.1 14.5L2.2 9.8L9 8.8Z", true, 0f),
        AntIconName.Heart => ("M12 20.5L4.5 13.2A4.8 4.8 0 0 1 12 6.8A4.8 4.8 0 0 1 19.5 13.2Z", false, 1.9f),
        AntIconName.HeartFilled => ("M12 20.8L4.2 13.2A5 5 0 0 1 12 6.5A5 5 0 0 1 19.8 13.2Z", true, 0f),
        AntIconName.Eye => ("M2 12C4.8 7.5 8.2 5.5 12 5.5C15.8 5.5 19.2 7.5 22 12C19.2 16.5 15.8 18.5 12 18.5C8.2 18.5 4.8 16.5 2 12ZM12 9A3 3 0 1 1 11.99 9Z", false, 1.8f),
        AntIconName.EyeInvisible => ("M3 3L21 21M10.6 10.6A2.5 2.5 0 0 0 13.4 13.4M2 12C4.8 7.5 8.2 5.5 12 5.5C14.1 5.5 16.1 6.2 17.9 7.6M22 12C19.2 16.5 15.8 18.5 12 18.5C9.8 18.5 7.7 17.8 5.9 16.3", false, 1.8f),
        AntIconName.Folder => ("M3 6H9.5L11.5 8.5H21V19H3Z", false, 1.8f),
        AntIconName.FolderOpen => ("M3 7H9L11 9.5H19V12M3 19L5.5 12H21.5L19 19Z", false, 1.8f),
        AntIconName.File => ("M6 3H14L19 8V21H6ZM14 3V8H19", false, 1.8f),
        AntIconName.FileText => ("M6 3H14L19 8V21H6ZM14 3V8H19M9 12H16M9 16H14", false, 1.8f),
        AntIconName.Inbox => ("M4 6H20L21 15V19H3V15ZM3 15H8.5L10 17H14L15.5 15H21", false, 1.8f),
        AntIconName.Picture => ("M3 5H21V19H3ZM3 16L8.5 11L13 15.5L16.5 12.5L21 17M8.5 9A1.5 1.5 0 1 1 8.49 9Z", false, 1.8f),
        AntIconName.Bell => ("M6 16V10A6 6 0 0 1 18 10V16L20 18H4ZM10 18A2 2 0 0 0 14 18", false, 1.8f),
        AntIconName.Mail => ("M3 6H21V18H3ZM3 6L12 13L21 6", false, 1.8f),
        AntIconName.Tag => ("M4 4H11.5L20 12.5L12.5 20L4 11.5ZM8.5 8.5A1.2 1.2 0 1 1 8.49 8.5Z", false, 1.8f),
        AntIconName.Lock => ("M5 11H19V20H5ZM8 11V7A4 4 0 0 1 16 7V11", false, 1.8f),
        AntIconName.Unlock => ("M5 11H19V20H5ZM8 11V7A4 4 0 0 1 15.5 5", false, 1.8f),
        AntIconName.BgColors => ("M12 3L5 11A7 7 0 1 0 19 11Z", false, 1.8f),
        AntIconName.Qrcode => ("M4 4H10V10H4ZM14 4H20V10H14ZM4 14H10V20H4ZM14 14H17V17H14ZM18 18H20V20H18Z", false, 1.8f),
        AntIconName.CustomerService => ("M4 13V11A8 8 0 0 1 20 11V13M4 13H7V18H4ZM17 13H20V18H17ZM20 18C20 20 18 21 14 21", false, 1.8f),
        AntIconName.Comment => ("M4 5H20V16H9L4 20Z", false, 1.8f),

        // Window Chrome
        AntIconName.WindowMinimize => ("M4 12H20", false, 1.7f),
        AntIconName.WindowMaximize => ("M5 5H19V19H5Z", false, 1.7f),
        AntIconName.WindowRestore => ("M5 8H16V19H5ZM8 8V5H19V16H16", false, 1.7f),
        AntIconName.WindowClose => ("M6 6L18 18M18 6L6 18", false, 1.8f),
        _ => ("", true, 0f)
    };
}
