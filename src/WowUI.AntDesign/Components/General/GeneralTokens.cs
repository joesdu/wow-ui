using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Layout reading direction configured via <see cref="AntConfigProvider"/>.</summary>
public enum AntDirection : byte
{
    Ltr = 0,
    Rtl = 1
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntFloatButton"/>, <see cref="AntFloatButtonGroup"/>, and <see cref="AntBackTop"/>.
/// </summary>
[DesignToken]
public readonly record struct FloatButtonToken(
    AliasToken Alias,
    float ButtonSize,
    float IconSize,
    float MarginInsetInlineEnd,
    float MarginInsetBlockEnd,
    float GroupGap,
    ColorRgba DefaultBg,
    ColorRgba DefaultHoverBg,
    ColorRgba DefaultColor,
    ColorRgba PrimaryBg,
    ColorRgba PrimaryHoverBg,
    ColorRgba PrimaryColor,
    BoxShadowToken Shadow,
    int ZIndex) : IComponentToken<FloatButtonToken>
{
    static FloatButtonToken IComponentToken<FloatButtonToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="FloatButtonToken"/> values from <paramref name="alias"/>.</summary>
    public static FloatButtonToken FromAlias(in AliasToken alias, in FloatButtonTokenPatch patch = default)
    {
        var defaults = new FloatButtonToken(
            Alias: alias,
            ButtonSize: 40f,
            IconSize: 18f,
            MarginInsetInlineEnd: 24f,
            MarginInsetBlockEnd: 48f,
            GroupGap: 16f,
            DefaultBg: alias.ColorBgElevated,
            DefaultHoverBg: alias.ColorFillContent,
            DefaultColor: alias.ColorText,
            PrimaryBg: alias.ColorPrimary,
            PrimaryHoverBg: alias.ColorPrimaryHover,
            PrimaryColor: alias.ColorTextLightSolid,
            Shadow: alias.BoxShadowSecondary,
            ZIndex: 99);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design localization strings used by <see cref="AntConfigProvider"/> and all AntD components
/// (Pagination, Modal, Popconfirm, Table, Empty, Upload, DatePicker, TimePicker, Transfer, Tour).
/// </summary>
public sealed record AntLocale(
    string LocaleCode,
    string OkText,
    string CancelText,
    string ConfirmText,
    string EmptyDescription,
    string SearchPlaceholder,
    string SelectPlaceholder,
    string DatePlaceholder,
    string TimePlaceholder,
    string NowText,
    string TodayText,
    string ItemsPerPage,
    string JumpTo,
    string Page,
    string PrevPage,
    string NextPage,
    string TransferItemUnit,
    string TransferItemsUnit,
    string TransferNotFound,
    string TourPrev,
    string TourNext,
    string TourFinish,
    string UploadText,
    string ExpiredText,
    string RefreshText,
    string ScannedText)
{
    /// <summary>Default English (en-US) Ant Design locale.</summary>
    public static readonly AntLocale EnUS = new(
        LocaleCode: "en-US",
        OkText: "OK",
        CancelText: "Cancel",
        ConfirmText: "Confirm",
        EmptyDescription: "No Data",
        SearchPlaceholder: "Search here",
        SelectPlaceholder: "Please select",
        DatePlaceholder: "Select date",
        TimePlaceholder: "Select time",
        NowText: "Now",
        TodayText: "Today",
        ItemsPerPage: "/ page",
        JumpTo: "Go to",
        Page: "Page",
        PrevPage: "Previous Page",
        NextPage: "Next Page",
        TransferItemUnit: "item",
        TransferItemsUnit: "items",
        TransferNotFound: "Not Found",
        TourPrev: "Previous",
        TourNext: "Next",
        TourFinish: "Finish",
        UploadText: "Click or drag file to upload",
        ExpiredText: "QR code expired",
        RefreshText: "Refresh",
        ScannedText: "Scanned");

    /// <summary>Simplified Chinese (zh-CN) Ant Design locale.</summary>
    public static readonly AntLocale ZhCN = new(
        LocaleCode: "zh-CN",
        OkText: "确定",
        CancelText: "取消",
        ConfirmText: "确认",
        EmptyDescription: "暂无数据",
        SearchPlaceholder: "请输入搜索内容",
        SelectPlaceholder: "请选择",
        DatePlaceholder: "请选择日期",
        TimePlaceholder: "请选择时间",
        NowText: "此刻",
        TodayText: "今天",
        ItemsPerPage: "条/页",
        JumpTo: "跳至",
        Page: "页",
        PrevPage: "上一页",
        NextPage: "下一页",
        TransferItemUnit: "项",
        TransferItemsUnit: "项",
        TransferNotFound: "列表为空",
        TourPrev: "上一步",
        TourNext: "下一步",
        TourFinish: "结束导览",
        UploadText: "点击或拖拽文件到此区域上传",
        ExpiredText: "二维码已过期",
        RefreshText: "点击刷新",
        ScannedText: "已扫描");

    /// <summary>Arabic (ar-SA) right-to-left Ant Design locale.</summary>
    public static readonly AntLocale ArSA = new(
        LocaleCode: "ar-SA",
        OkText: "موافق",
        CancelText: "إلغاء",
        ConfirmText: "تأكيد",
        EmptyDescription: "لا توجد بيانات",
        SearchPlaceholder: "ابحث هنا",
        SelectPlaceholder: "الرجاء الاختيار",
        DatePlaceholder: "اختر التاريخ",
        TimePlaceholder: "اختر الوقت",
        NowText: "الآن",
        TodayText: "اليوم",
        ItemsPerPage: "/ صفحة",
        JumpTo: "الانتقال إلى",
        Page: "صفحة",
        PrevPage: "الصفحة السابقة",
        NextPage: "الصفحة التالية",
        TransferItemUnit: "عنصر",
        TransferItemsUnit: "عناصر",
        TransferNotFound: "غير موجود",
        TourPrev: "السابق",
        TourNext: "التالي",
        TourFinish: "إنهاء",
        UploadText: "انقر أو اسحب الملف للتحميل",
        ExpiredText: "انتهت صلاحية رمز QR",
        RefreshText: "تحديث",
        ScannedText: "تم المسح");

    /// <summary>Resolves the closest built-in <see cref="AntLocale"/> preset for a BCP-47 <paramref name="culture"/> tag.</summary>
    public static AntLocale FromCulture(string? culture)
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
