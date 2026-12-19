namespace WowUI.ArcDesign;

/// <summary>Color scheme preference for <see cref="ArcThemeConfig"/>.</summary>
public enum ArcAppearance : byte
{
    Light = 0,
    Dark = 1,
    System = 2
}

/// <summary>Layout density of Arc Design controls: comfortable default or dense desktop compact mode.</summary>
public enum ArcDensity : byte
{
    /// <summary>Crisp desktop spacing and control sizing (36px medium controls, 6/8/10px AntD-aligned corners).</summary>
    Default = 0,

    /// <summary>Tighter desktop heights, paddings, typography, and corners (28px medium controls, 4/6/8px corners).</summary>
    Compact = 1
}

/// <summary>Motion intensity level controlling spring and transition animations across Arc Design.</summary>
public enum ArcMotionLevel : byte
{
    Full = 0,
    Reduced = 1,
    Off = 2
}

/// <summary>Standard control size scale shared across Arc Design interactive components.</summary>
public enum ArcControlSize : byte
{
    Small = 0,
    Medium = 1,
    Large = 2
}

/// <summary>Visual surface variant for Arc Design inputs and field controls.</summary>
public enum ArcFieldVariant : byte
{
    Default = 0,
    Filled = 1,
    Borderless = 2,
    Ghost = 3
}

/// <summary>Semantic status tone shared across Arc Design alerts, fields, badges, and feedback controls.</summary>
public enum ArcStatus : byte
{
    Default = 0,
    Info = 1,
    Success = 2,
    Warning = 3,
    Danger = 4
}

/// <summary>Text layout direction for <see cref="ArcThemeProvider"/>.</summary>
public enum ArcDirection : byte
{
    Ltr = 0,
    Rtl = 1
}

/// <summary>
/// Corner radius preset controlling border radii across all <see cref="WowUI.ArcDesign"/> components.
/// Defaults to <see cref="AntD"/> (Ant Design v5 crisp corners: 2/4/6/8/10px instead of TKCode.Arc's 18/26/34px).
/// </summary>
public readonly record struct ArcCornerStyle(float BaseControlRadius, bool KeepPillsRound = true)
{
    /// <summary>
    /// Default Ant Design v5 calibrated corners:
    /// <c>RadiusXS = 2</c>, <c>RadiusSM = 4</c>, <c>RadiusControl = 6</c>, <c>RadiusPanel = 8</c>, <c>RadiusSurface = 10</c>,
    /// and <c>RadiusPill = 9999</c>.
    /// </summary>
    public static readonly ArcCornerStyle AntD = new(6f, KeepPillsRound: true);

    /// <summary>Tighter AntD compact corners: <c>2 / 4 / 4 / 6 / 8 px</c>.</summary>
    public static readonly ArcCornerStyle Compact = new(4f, KeepPillsRound: true);

    /// <summary>Completely square corners (<c>0 px</c> everywhere including pills).</summary>
    public static readonly ArcCornerStyle Square = new(0f, KeepPillsRound: false);

    /// <summary>Original <c>TKCode.Arc</c> generous rounded corners (<c>18 / 26 / 34 px</c>) for optional compatibility.</summary>
    public static readonly ArcCornerStyle ArcOriginal = new(18f, KeepPillsRound: true);

    /// <summary>Creates a custom corner scale multiplied against the AntD base (<c>6 px</c>).</summary>
    public static ArcCornerStyle Scale(float factor, bool keepPillsRound = true)
    {
        var clamped = Math.Clamp(factor, 0f, 3.5f);
        return new ArcCornerStyle(MathF.Round(6f * clamped, 2), keepPillsRound && clamped > 0.001f);
    }

    /// <summary>True when all corners are strictly square (<c>0 px</c>).</summary>
    public bool IsSquare => BaseControlRadius <= 0.001f;

    /// <summary>
    /// Computes the calibrated Arc Design radius ladder from <paramref name="seedBorderRadius"/> and <paramref name="isCompact"/>.
    /// </summary>
    public static void ComputeLadder(
        float seedBorderRadius,
        bool isCompact,
        out float radiusXS,
        out float radiusSM,
        out float radiusControl,
        out float radiusPanel,
        out float radiusSurface,
        out float radiusOuter,
        out float radiusPill)
    {
        if (seedBorderRadius <= 0.001f)
        {
            radiusXS = 0f;
            radiusSM = 0f;
            radiusControl = 0f;
            radiusPanel = 0f;
            radiusSurface = 0f;
            radiusOuter = 0f;
            radiusPill = 0f;
            return;
        }

        radiusPill = 9999f;

        // Original Arc generous preset (>= 16px)
        if (seedBorderRadius >= 16f)
        {
            var scale = seedBorderRadius / 18f;
            if (isCompact)
            {
                radiusXS = MathF.Round(2f * scale, 1);
                radiusSM = MathF.Round(6f * scale, 1);
                radiusControl = MathF.Round(10f * scale, 1);
                radiusPanel = MathF.Round(16f * scale, 1);
                radiusSurface = MathF.Round(20f * scale, 1);
                radiusOuter = MathF.Round(6f * scale, 1);
            }
            else
            {
                radiusXS = MathF.Round(4f * scale, 1);
                radiusSM = MathF.Round(8f * scale, 1);
                radiusControl = MathF.Round(18f * scale, 1);
                radiusPanel = MathF.Round(26f * scale, 1);
                radiusSurface = MathF.Round(34f * scale, 1);
                radiusOuter = MathF.Round(8f * scale, 1);
            }
            return;
        }

        // AntD-calibrated crisp scale (default seedBorderRadius == 6f; compact tightens by 2px)
        var effectiveBase = isCompact
            ? MathF.Max(2f, seedBorderRadius - 2f)
            : seedBorderRadius;

        radiusControl = effectiveBase;
        radiusXS = effectiveBase >= 4f ? 2f : 1f;
        radiusSM = effectiveBase switch
        {
            <= 3f => 2f,
            <= 6f => 4f,
            <= 10f => MathF.Round(effectiveBase - 2f, 1),
            _ => MathF.Round(effectiveBase * 0.65f, 1)
        };
        radiusPanel = effectiveBase <= 12f
            ? effectiveBase + 2f
            : MathF.Min(16f, effectiveBase + 3f);
        radiusSurface = effectiveBase <= 12f
            ? effectiveBase + 4f
            : MathF.Min(20f, effectiveBase + 6f);
        radiusOuter = effectiveBase >= 4f ? 4f : 2f;
    }
}

/// <summary>Localized UI strings for built-in Arc Design chrome (pickers, empty states, dialogs, pagination).</summary>
public sealed record ArcLocale(
    string Tag,
    string OkText,
    string CancelText,
    string ConfirmText,
    string CloseText,
    string ClearText,
    string SearchPlaceholder,
    string EmptyText,
    string LoadingText,
    string CopiedText,
    string CopyText,
    string TodayText,
    string NowText,
    string PrevText,
    string NextText,
    string SelectPlaceholder)
{
    public static readonly ArcLocale EnUS = new(
        Tag: "en-US",
        OkText: "OK",
        CancelText: "Cancel",
        ConfirmText: "Confirm",
        CloseText: "Close",
        ClearText: "Clear",
        SearchPlaceholder: "Search...",
        EmptyText: "No data",
        LoadingText: "Loading...",
        CopiedText: "Copied",
        CopyText: "Copy",
        TodayText: "Today",
        NowText: "Now",
        PrevText: "Prev",
        NextText: "Next",
        SelectPlaceholder: "Select...");

    public static readonly ArcLocale ZhCN = new(
        Tag: "zh-CN",
        OkText: "确定",
        CancelText: "取消",
        ConfirmText: "确认",
        CloseText: "关闭",
        ClearText: "清空",
        SearchPlaceholder: "搜索...",
        EmptyText: "暂无数据",
        LoadingText: "加载中...",
        CopiedText: "已复制",
        CopyText: "复制",
        TodayText: "今天",
        NowText: "此刻",
        PrevText: "上一页",
        NextText: "下一页",
        SelectPlaceholder: "请选择...");

    /// <summary>Arabic (ar-SA) right-to-left Arc Design locale.</summary>
    public static readonly ArcLocale ArSA = new(
        Tag: "ar-SA",
        OkText: "موافق",
        CancelText: "إلغاء",
        ConfirmText: "تأكيد",
        CloseText: "إغلاق",
        ClearText: "مسح",
        SearchPlaceholder: "بحث...",
        EmptyText: "لا توجد بيانات",
        LoadingText: "جارٍ التحميل...",
        CopiedText: "تم النسخ",
        CopyText: "نسخ",
        TodayText: "اليوم",
        NowText: "الآن",
        PrevText: "السابق",
        NextText: "التالي",
        SelectPlaceholder: "اختر...");

    /// <summary>Resolves the closest built-in <see cref="ArcLocale"/> preset for a BCP-47 <paramref name="culture"/> tag.</summary>
    public static ArcLocale FromCulture(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return EnUS;
        }

        var span = culture.AsSpan().Trim();
        var sep = span.IndexOfAny('-', '_');
        var primary = sep >= 0 ? span[..sep] : span;
        if (primary.Equals("zh", StringComparison.OrdinalIgnoreCase))
        {
            return ZhCN;
        }
        if (primary.Equals("ar", StringComparison.OrdinalIgnoreCase))
        {
            return ArSA;
        }
        return EnUS;
    }
}
