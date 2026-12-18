using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Built-in Ant Design Mobile v5 SVG icon identifiers rendered natively on GPU via <see cref="VectorPathTable"/>.
/// </summary>
public enum AdmIconName : byte
{
    /// <summary>Left chevron / back arrow.</summary>
    LeftOutline = 0,

    /// <summary>Right chevron / disclosure arrow.</summary>
    RightOutline = 1,

    /// <summary>Close / dismiss cross.</summary>
    CloseOutline = 2,

    /// <summary>Checkmark tick.</summary>
    CheckOutline = 3,

    /// <summary>Filled success circle with checkmark.</summary>
    CheckCircleFill = 4,

    /// <summary>Filled error/clear circle with cross.</summary>
    CloseCircleFill = 5,

    /// <summary>Filled warning/exclamation circle.</summary>
    ExclamationCircleFill = 6,

    /// <summary>Filled informational circle.</summary>
    InformationCircleFill = 7,

    /// <summary>Magnifying glass search icon.</summary>
    SearchOutline = 8,

    /// <summary>Plus / add icon.</summary>
    AddOutline = 9,

    /// <summary>Minus / subtract icon.</summary>
    MinusOutline = 10,

    /// <summary>Horizontal ellipsis / more actions.</summary>
    MoreOutline = 11,

    /// <summary>Up chevron.</summary>
    UpOutline = 12,

    /// <summary>Down chevron.</summary>
    DownOutline = 13,

    /// <summary>Filled five-point star.</summary>
    StarFill = 14,

    /// <summary>Outlined five-point star.</summary>
    StarOutline = 15,

    /// <summary>Grid / app home icon.</summary>
    AppOutline = 16,

    /// <summary>Chat bubble / message icon.</summary>
    MessageOutline = 17,

    /// <summary>User / profile avatar outline.</summary>
    UserOutline = 18,

    /// <summary>Settings / gear outline.</summary>
    SetOutline = 19,

    /// <summary>Unordered list / menu lines.</summary>
    UnorderedListOutline = 20,

    /// <summary>Circular refresh / redo arrow.</summary>
    RedoOutline = 21,

    /// <summary>Trash bin / delete outline.</summary>
    DeleteOutline = 22,

    /// <summary>Visible eye icon.</summary>
    EyeOutline = 23,

    /// <summary>Hidden / slashed eye icon.</summary>
    EyeInvisibleOutline = 24,

    /// <summary>Picture / gallery placeholder outline.</summary>
    PictureOutline = 25,

    /// <summary>Calendar date outline.</summary>
    CalendarOutline = 26,

    /// <summary>Filter funnel outline.</summary>
    FilterOutline = 27,

    /// <summary>Filled map location pin.</summary>
    LocationFill = 28,

    /// <summary>Filled heart icon.</summary>
    HeartFill = 29
}

/// <summary>
/// Zero-reflection static GPU vector icon catalog for Ant Design Mobile v5 (<c>24x24</c> viewBox,
/// <c>currentColor</c> inheritance for instant light/dark theme adaptation).
/// </summary>
public static class AdmIconCatalog
{
    private const float ViewBox = 24f;
    private const float DefaultStrokeWidth = 1.8f;

    private static readonly AdmIconName[] s_allNames =
    [
        AdmIconName.LeftOutline,
        AdmIconName.RightOutline,
        AdmIconName.CloseOutline,
        AdmIconName.CheckOutline,
        AdmIconName.CheckCircleFill,
        AdmIconName.CloseCircleFill,
        AdmIconName.ExclamationCircleFill,
        AdmIconName.InformationCircleFill,
        AdmIconName.SearchOutline,
        AdmIconName.AddOutline,
        AdmIconName.MinusOutline,
        AdmIconName.MoreOutline,
        AdmIconName.UpOutline,
        AdmIconName.DownOutline,
        AdmIconName.StarFill,
        AdmIconName.StarOutline,
        AdmIconName.AppOutline,
        AdmIconName.MessageOutline,
        AdmIconName.UserOutline,
        AdmIconName.SetOutline,
        AdmIconName.UnorderedListOutline,
        AdmIconName.RedoOutline,
        AdmIconName.DeleteOutline,
        AdmIconName.EyeOutline,
        AdmIconName.EyeInvisibleOutline,
        AdmIconName.PictureOutline,
        AdmIconName.CalendarOutline,
        AdmIconName.FilterOutline,
        AdmIconName.LocationFill,
        AdmIconName.HeartFill
    ];

    private static readonly NodeVectorPathSpec[] s_specs = BuildCatalog();

    /// <summary>All built-in <see cref="AdmIconName"/> entries in deterministic order.</summary>
    public static IReadOnlyList<AdmIconName> AllNames => s_allNames;

    /// <summary>Returns the pre-compiled <see cref="NodeVectorPathSpec"/> for <paramref name="name"/>.</summary>
    public static NodeVectorPathSpec GetSpec(AdmIconName name)
    {
        var idx = (int)name;
        return (uint)idx < (uint)s_specs.Length ? s_specs[idx] : s_specs[0];
    }

    /// <summary>Attempts to resolve a built-in <see cref="NodeVectorPathSpec"/> for <paramref name="name"/>.</summary>
    public static bool TryGetSpec(AdmIconName name, out NodeVectorPathSpec spec)
    {
        var idx = (int)name;
        if ((uint)idx < (uint)s_specs.Length)
        {
            spec = s_specs[idx];
            return true;
        }

        spec = s_specs[0];
        return false;
    }

    private static NodeVectorPathSpec[] BuildCatalog()
    {
        var specs = new NodeVectorPathSpec[s_allNames.Length];

        specs[(int)AdmIconName.LeftOutline] = Stroke("M15 5L8 12L15 19");
        specs[(int)AdmIconName.RightOutline] = Stroke("M9 5L16 12L9 19");
        specs[(int)AdmIconName.CloseOutline] = Stroke("M6 6L18 18M18 6L6 18");
        specs[(int)AdmIconName.CheckOutline] = Stroke("M4.5 12.5L9.5 17.5L19.5 7");

        specs[(int)AdmIconName.CheckCircleFill] = Fill(
            "M12 2C6.48 2 2 6.48 2 12C2 17.52 6.48 22 12 22C17.52 22 22 17.52 22 12C22 6.48 17.52 2 12 2ZM10.4 16.2L6.7 12.5L8.1 11.1L10.4 13.4L16 7.8L17.4 9.2L10.4 16.2Z",
            VectorFillRule.EvenOdd);

        specs[(int)AdmIconName.CloseCircleFill] = Fill(
            "M12 2C6.48 2 2 6.48 2 12C2 17.52 6.48 22 12 22C17.52 22 22 17.52 22 12C22 6.48 17.52 2 12 2ZM15.5 16.9L12 13.4L8.5 16.9L7.1 15.5L10.6 12L7.1 8.5L8.5 7.1L12 10.6L15.5 7.1L16.9 8.5L13.4 12L16.9 15.5L15.5 16.9Z",
            VectorFillRule.EvenOdd);

        specs[(int)AdmIconName.ExclamationCircleFill] = Fill(
            "M12 2C6.48 2 2 6.48 2 12C2 17.52 6.48 22 12 22C17.52 22 22 17.52 22 12C22 6.48 17.52 2 12 2ZM11 7H13V13H11V7ZM11 15H13V17H11V15Z",
            VectorFillRule.EvenOdd);

        specs[(int)AdmIconName.InformationCircleFill] = Fill(
            "M12 2C6.48 2 2 6.48 2 12C2 17.52 6.48 22 12 22C17.52 22 22 17.52 22 12C22 6.48 17.52 2 12 2ZM11 7H13V9H11V7ZM11 11H13V17H11V11Z",
            VectorFillRule.EvenOdd);

        specs[(int)AdmIconName.SearchOutline] = Stroke("M11 4A7 7 0 1 0 11 18A7 7 0 1 0 11 4ZM16.2 16.2L20.5 20.5");
        specs[(int)AdmIconName.AddOutline] = Stroke("M12 5V19M5 12H19");
        specs[(int)AdmIconName.MinusOutline] = Stroke("M5 12H19");
        specs[(int)AdmIconName.MoreOutline] = Fill(
            "M6 10.5A1.5 1.5 0 1 0 6 13.5A1.5 1.5 0 1 0 6 10.5ZM12 10.5A1.5 1.5 0 1 0 12 13.5A1.5 1.5 0 1 0 12 10.5ZM18 10.5A1.5 1.5 0 1 0 18 13.5A1.5 1.5 0 1 0 18 10.5Z");
        specs[(int)AdmIconName.UpOutline] = Stroke("M5 15L12 8L19 15");
        specs[(int)AdmIconName.DownOutline] = Stroke("M5 9L12 16L19 9");

        specs[(int)AdmIconName.StarFill] = Fill(
            "M12 2.5L14.95 8.48L21.55 9.44L16.77 14.1L17.9 20.68L12 17.57L6.1 20.68L7.23 14.1L2.45 9.44L9.05 8.48L12 2.5Z");
        specs[(int)AdmIconName.StarOutline] = Stroke(
            "M12 3L14.8 8.67L21 9.57L16.5 13.95L17.56 20.15L12 17.22L6.44 20.15L7.5 13.95L3 9.57L9.2 8.67L12 3Z");

        specs[(int)AdmIconName.AppOutline] = Stroke(
            "M4 4H10V10H4V4ZM14 4H20V10H14V4ZM4 14H10V20H4V14ZM14 14H20V20H14V14Z");
        specs[(int)AdmIconName.MessageOutline] = Stroke(
            "M4 5H20V16H9L5 19.5V16H4V5ZM8 9.5H16M8 12.5H13");
        specs[(int)AdmIconName.UserOutline] = Stroke(
            "M12 4A4 4 0 1 0 12 12A4 4 0 1 0 12 4ZM5 20C5.5 16.5 8.3 14.5 12 14.5C15.7 14.5 18.5 16.5 19 20");
        specs[(int)AdmIconName.SetOutline] = Stroke(
            "M12 8.5A3.5 3.5 0 1 0 12 15.5A3.5 3.5 0 1 0 12 8.5ZM12 3V5.5M12 18.5V21M3 12H5.5M18.5 12H21M5.6 5.6L7.4 7.4M16.6 16.6L18.4 18.4M18.4 5.6L16.6 7.4M7.4 16.6L5.6 18.4");
        specs[(int)AdmIconName.UnorderedListOutline] = Stroke(
            "M8 6H20M8 12H20M8 18H20M4 6H4.5M4 12H4.5M4 18H4.5");
        specs[(int)AdmIconName.RedoOutline] = Stroke(
            "M19.5 12A7.5 7.5 0 1 1 17.3 6.7L19.5 9M19.5 4.5V9H15");
        specs[(int)AdmIconName.DeleteOutline] = Stroke(
            "M4 7H20M9 4H15M6 7L7 20H17L18 7M10 11V16M14 11V16");
        specs[(int)AdmIconName.EyeOutline] = Stroke(
            "M2.5 12C4.5 7.5 8 5.5 12 5.5C16 5.5 19.5 7.5 21.5 12C19.5 16.5 16 18.5 12 18.5C8 18.5 4.5 16.5 2.5 12ZM12 9.5A2.5 2.5 0 1 0 12 14.5A2.5 2.5 0 1 0 12 9.5Z");
        specs[(int)AdmIconName.EyeInvisibleOutline] = Stroke(
            "M3 3L21 21M10.5 6C11 5.8 11.5 5.7 12 5.7C16 5.7 19.5 7.7 21.5 12C20.7 13.7 19.6 15.1 18.2 16.1M15.2 17.8C14.2 18.2 13.1 18.4 12 18.4C8 18.4 4.5 16.4 2.5 12C3.5 9.8 5 8.1 6.8 7");
        specs[(int)AdmIconName.PictureOutline] = Stroke(
            "M3.5 5H20.5V19H3.5V5ZM8.5 9A1.5 1.5 0 1 0 8.5 12A1.5 1.5 0 1 0 8.5 9ZM4 17L9 12.5L13 16L16.5 12.5L20 16.5");
        specs[(int)AdmIconName.CalendarOutline] = Stroke(
            "M4 6H20V20H4V6ZM8 3V7M16 3V7M4 10.5H20");
        specs[(int)AdmIconName.FilterOutline] = Stroke(
            "M3.5 5H20.5L14 12.5V19L10 17.2V12.5L3.5 5Z");
        specs[(int)AdmIconName.LocationFill] = Fill(
            "M12 2C7.86 2 4.5 5.36 4.5 9.5C4.5 14.75 12 22 12 22C12 22 19.5 14.75 19.5 9.5C19.5 5.36 16.14 2 12 2ZM12 12.2A2.7 2.7 0 1 1 12 6.8A2.7 2.7 0 1 1 12 12.2Z",
            VectorFillRule.EvenOdd);
        specs[(int)AdmIconName.HeartFill] = Fill(
            "M12 20.6L10.55 19.28C5.4 14.61 2 11.53 2 7.75C2 4.66 4.42 2.25 7.5 2.25C9.24 2.25 10.91 3.06 12 4.34C13.09 3.06 14.76 2.25 16.5 2.25C19.58 2.25 22 4.66 22 7.75C22 11.53 18.6 14.61 13.45 19.29L12 20.6Z");

        return specs;
    }

    private static NodeVectorPathSpec Stroke(string svgData, float strokeWidth = DefaultStrokeWidth)
        => NodeVectorPathSpec.FromLayer(
            VectorPathLayer.Stroked(
                VectorPath.ParseSvg(svgData),
                ViewBox,
                strokeRgba: 0u,
                strokeWidth: strokeWidth,
                strokeCap: VectorStrokeCap.Round,
                strokeJoin: VectorStrokeJoin.Round,
                useCurrentColor: true));

    private static NodeVectorPathSpec Fill(string svgData, VectorFillRule fillRule = VectorFillRule.NonZero)
        => NodeVectorPathSpec.FromLayer(
            VectorPathLayer.FilledIcon(
                VectorPath.ParseSvg(svgData),
                ViewBox,
                fillRule));
}
