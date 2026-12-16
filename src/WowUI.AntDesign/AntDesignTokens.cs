using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design compatible Component Token for Button.
/// </summary>
[DesignToken]
public readonly record struct ButtonToken(
    AliasToken Alias,
    ColorRgba PrimaryColor,
    float ContentFontSize,
    float PaddingInline,
    float BorderRadius,
    float ControlHeight) : IComponentToken<ButtonToken>
{
    static ButtonToken IComponentToken<ButtonToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static ButtonToken FromAlias(in AliasToken alias, in ButtonTokenPatch patch = default) => new(
        Alias: alias,
        PrimaryColor: patch.PrimaryColor.OrElse(ColorRgba.FromHex("#FFFFFF")),
        ContentFontSize: patch.ContentFontSize.OrElse(alias.FontSize),
        PaddingInline: patch.PaddingInline.OrElse(alias.PaddingMD - 1f),
        BorderRadius: patch.BorderRadius.OrElse(alias.BorderRadius),
        ControlHeight: patch.ControlHeight.OrElse(alias.ControlHeight));
}

public struct ButtonTokenPatch
{
    public Optional<ColorRgba> PrimaryColor;
    public Optional<float> ContentFontSize;
    public Optional<float> PaddingInline;
    public Optional<float> BorderRadius;
    public Optional<float> ControlHeight;

    public uint GetHash() => unchecked((uint)HashCode.Combine(PrimaryColor, ContentFontSize, PaddingInline, BorderRadius, ControlHeight));
}

/// <summary>
/// Ant Design ConfigProvider: supports nested theme scopes, dynamic algorithm switching, and live Token editing.
/// </summary>
public sealed class ConfigProvider
{
    private readonly Signal<ResolvedTheme> _resolvedTheme;
    private readonly ConfigProvider? _parent;

    public StyleSheetCache StyleCache { get; }
    public ButtonTokenPatch ButtonOverride { get; private set; }
    public IReadOnlySignal<ResolvedTheme> Theme => _resolvedTheme;

    public ConfigProvider(ThemeConfig? config = null, ConfigProvider? parent = null, StyleSheetCache? sharedCache = null)
    {
        _parent = parent;
        StyleCache = sharedCache ?? parent?.StyleCache ?? new StyleSheetCache();
        _resolvedTheme = new Signal<ResolvedTheme>(ThemeEngine.Resolve(config, parent?.Theme.Value));
    }

    public void UpdateTheme(ThemeConfig nextConfig, ButtonTokenPatch buttonPatch = default)
    {
        ButtonOverride = buttonPatch;
        _resolvedTheme.Value = ThemeEngine.Resolve(nextConfig, _parent?.Theme.Value);
    }

    public StyleSheetHandle UseButtonStyle(out ButtonToken resolvedToken)
    {
        var theme = _resolvedTheme.Value;
        resolvedToken = ButtonToken.FromAlias(theme.Alias, ButtonOverride);
        return StyleCache.GetOrCreate(theme, ButtonStyles.StyleKey, resolvedToken, ButtonOverride.GetHash(), ButtonStyles.Generate);
    }
}

/// <summary>
/// Reference AntD CSS-in-C# style factory demonstrating 1:1 migration ergonomics with zero CSS string overhead.
/// </summary>
public static class ButtonStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntButton");
    public static readonly ushort ClassBtn = CssAtomRegistry.Intern("ant-btn");
    public static readonly ushort ClassPrimary = CssAtomRegistry.Intern("ant-btn-primary");

    public static ResolvedStyleSheet Generate(in ButtonToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassBtn)
            .FlexRow().JustifyCenter().AlignCenter()
            .Height(t.ControlHeight)
            .Padding(0f, t.PaddingInline)
            .FontSize(t.ContentFontSize)
            .BorderRadius(t.BorderRadius)
            .Background(t.Alias.ColorBgContainer)
            .Border(1f, t.Alias.ColorBorder)
            .Color(t.Alias.ColorText)
            .When(ElementStateFlags.Hover, r => r
                .BorderColor(t.Alias.ColorPrimaryHover)
                .Color(t.Alias.ColorPrimaryHover))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.Alias.ColorBgContainerDisabled)
                .Color(t.Alias.ColorTextDisabled));

        css.Rule(ClassBtn, extraClassAtom: ClassPrimary)
            .Background(t.Alias.ColorPrimary)
            .BorderColor(t.Alias.ColorPrimary)
            .Color(t.PrimaryColor)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.Alias.ColorPrimaryHover)
                .BorderColor(t.Alias.ColorPrimaryHover))
            .When(ElementStateFlags.Active, r => r
                .Background(t.Alias.ColorPrimaryActive)
                .BorderColor(t.Alias.ColorPrimaryActive));

        return css.Build();
    }
}
