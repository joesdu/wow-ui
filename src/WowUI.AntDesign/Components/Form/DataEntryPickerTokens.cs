using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Component Token for <see cref="AntDatePicker"/>, <see cref="AntRangePicker"/>, <see cref="AntTimePicker"/>, and <see cref="AntTimeRangePicker"/>.</summary>
[DesignToken]
public readonly record struct DatePickerToken(
    AliasToken Alias,
    float ControlHeight,
    float PanelWidth,
    float CellHeight,
    ColorRgba CellHoverBg,
    ColorRgba CellActiveBg,
    ColorRgba Bg,
    float BorderRadius,
    BoxShadowToken Shadow) : IComponentToken<DatePickerToken>
{
    static DatePickerToken IComponentToken<DatePickerToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static DatePickerToken FromAlias(in AliasToken alias, in DatePickerTokenPatch patch = default)
    {
        var defaults = new DatePickerToken(
            Alias: alias,
            ControlHeight: alias.ControlHeight,
            PanelWidth: 280f,
            CellHeight: 28f,
            CellHoverBg: alias.ControlItemBgHover,
            CellActiveBg: alias.ControlItemBgActive,
            Bg: alias.ColorBgElevated,
            BorderRadius: alias.BorderRadiusLG,
            Shadow: alias.BoxShadowSecondary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntCascader"/> and <see cref="AntTreeSelect"/>.</summary>
[DesignToken]
public readonly record struct CascaderToken(
    AliasToken Alias,
    float ControlWidth,
    float MenuWidth,
    float DropdownHeight,
    ColorRgba OptionSelectedBg,
    ColorRgba OptionHoverBg,
    ColorRgba Bg,
    BoxShadowToken Shadow) : IComponentToken<CascaderToken>
{
    static CascaderToken IComponentToken<CascaderToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static CascaderToken FromAlias(in AliasToken alias, in CascaderTokenPatch patch = default)
    {
        var defaults = new CascaderToken(
            Alias: alias,
            ControlWidth: 200f,
            MenuWidth: 120f,
            DropdownHeight: 180f,
            OptionSelectedBg: alias.ControlItemBgActive,
            OptionHoverBg: alias.ControlItemBgHover,
            Bg: alias.ColorBgElevated,
            Shadow: alias.BoxShadowSecondary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntTransfer"/>.</summary>
[DesignToken]
public readonly record struct TransferToken(
    AliasToken Alias,
    float ListWidth,
    float ListHeight,
    float HeaderHeight,
    float ItemHeight,
    ColorRgba ItemHoverBg) : IComponentToken<TransferToken>
{
    static TransferToken IComponentToken<TransferToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static TransferToken FromAlias(in AliasToken alias, in TransferTokenPatch patch = default)
    {
        var defaults = new TransferToken(
            Alias: alias,
            ListWidth: 200f,
            ListHeight: 240f,
            HeaderHeight: 40f,
            ItemHeight: 32f,
            ItemHoverBg: alias.ControlItemBgHover);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
