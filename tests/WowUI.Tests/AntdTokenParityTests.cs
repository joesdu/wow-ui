using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Ant Design v5 ComponentToken parity test suite completing M7-06:
/// verifies exact AntD v5 default derivation formulas, source-generated zero-reflection <c>*TokenPatch</c> overrides,
/// deterministic patch hashing, and Light / Dark / Dark+Compact / Custom-Brand / Motion-Off consistency across all 22
/// M7 ComponentTokens (4 Basic + 6 Form + 6 Data Display + 6 Feedback).
/// </summary>
public sealed class AntdTokenParityTests
{
    private static readonly ResolvedTheme Light = ThemeEngine.Resolve();

    private static readonly ResolvedTheme Dark = ThemeEngine.Resolve(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark]
    });

    private static readonly ResolvedTheme DarkCompact = ThemeEngine.Resolve(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact]
    });

    private static readonly ResolvedTheme PurpleBrand = ThemeEngine.Resolve(new ThemeConfig
    {
        Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
    });

    private static readonly ResolvedTheme MotionOff = ThemeEngine.Resolve(new ThemeConfig
    {
        Token = new SeedTokenPatch { Motion = false }
    });

    [Fact]
    public void BasicComponentTokens_AntdV5DefaultsAndPatches_MatchAcrossLightDarkCompact()
    {
        // 1. ButtonToken
        var btnLight = ThemeEngine.ResolveComponentToken<ButtonToken>(in Light);
        var btnDark = ThemeEngine.ResolveComponentToken<ButtonToken>(in Dark);
        var btnCompact = ThemeEngine.ResolveComponentToken<ButtonToken>(in DarkCompact);

        Assert.Equal(32f, btnLight.ControlHeight);
        Assert.Equal(24f, btnLight.ControlHeightSM);
        Assert.Equal(40f, btnLight.ControlHeightLG);
        Assert.Equal(15f, btnLight.PaddingInline);
        Assert.Equal(6f, btnLight.BorderRadius);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF"), btnLight.PrimaryColor);
        Assert.Equal(Light.Alias.ColorBgContainer, btnLight.DefaultBg);
        Assert.Equal(Dark.Alias.ColorBgContainer, btnDark.DefaultBg);
        Assert.Equal(28f, btnCompact.ControlHeight);
        Assert.Equal(11f, btnCompact.PaddingInline);

        var btnPatch = new ButtonTokenPatch { ControlHeight = 44f, BorderRadius = 12f };
        Assert.True(btnPatch.HasAnyOverride);
        Assert.NotEqual(default(ButtonTokenPatch).GetHash(), btnPatch.GetHash());
        var btnPatched = ButtonToken.FromAlias(Light.Alias, in btnPatch);
        Assert.Equal(44f, btnPatched.ControlHeight);
        Assert.Equal(12f, btnPatched.BorderRadius);
        Assert.Equal(Light.Alias, btnPatched.Alias);

        // 2. TypographyToken
        var typoLight = ThemeEngine.ResolveComponentToken<TypographyToken>(in Light);
        var typoDark = ThemeEngine.ResolveComponentToken<TypographyToken>(in Dark);
        Assert.Equal(600, typoLight.TitleFontWeight);
        Assert.Equal(1.2f, typoLight.TitleMarginTopEm);
        Assert.Equal(0.5f, typoLight.TitleMarginBottomEm);
        Assert.Equal(Light.Alias.ColorTextHeading, typoLight.TitleColor);
        Assert.Equal(Dark.Alias.ColorTextHeading, typoDark.TitleColor);
        Assert.Equal(Light.Alias.ColorError, typoLight.DangerColor);
        Assert.Equal(Light.Alias.ColorSuccess, typoLight.SuccessColor);

        var typoPatch = new TypographyTokenPatch { TitleFontWeight = 700, ParagraphMarginBottom = 20f };
        var typoPatched = TypographyToken.FromAlias(Dark.Alias, in typoPatch);
        Assert.Equal(700, typoPatched.TitleFontWeight);
        Assert.Equal(20f, typoPatched.ParagraphMarginBottom);
        Assert.Equal(Dark.Alias, typoPatched.Alias);

        // 3. DividerToken
        var divLight = ThemeEngine.ResolveComponentToken<DividerToken>(in Light);
        var divCompact = ThemeEngine.ResolveComponentToken<DividerToken>(in DarkCompact);
        Assert.Equal(1f, divLight.LineWidth);
        Assert.Equal(24f, divLight.HorizontalMarginBlock);
        Assert.Equal(16f, divCompact.HorizontalMarginBlock);
        Assert.Equal(Light.Alias.ColorSplit, divLight.ColorSplit);

        var divPatch = new DividerTokenPatch { LineWidth = 2f };
        Assert.Equal(2f, DividerToken.FromAlias(Light.Alias, in divPatch).LineWidth);

        // 4. SpaceToken
        var spaceLight = ThemeEngine.ResolveComponentToken<SpaceToken>(in Light);
        var spaceCompact = ThemeEngine.ResolveComponentToken<SpaceToken>(in DarkCompact);
        Assert.Equal(8f, spaceLight.GapSmall);
        Assert.Equal(16f, spaceLight.GapMiddle);
        Assert.Equal(24f, spaceLight.GapLarge);
        Assert.Equal(4f, spaceCompact.GapSmall);
        Assert.Equal(12f, spaceCompact.GapMiddle);
        Assert.Equal(20f, spaceCompact.GapLarge);

        var spacePatch = new SpaceTokenPatch { GapMiddle = 18f };
        Assert.Equal(18f, SpaceToken.FromAlias(Light.Alias, in spacePatch).GapMiddle);
    }

    [Fact]
    public void FormComponentTokens_AntdV5DefaultsAndPatches_MatchAcrossLightDarkCompact()
    {
        // 5. InputToken
        var inpLight = ThemeEngine.ResolveComponentToken<InputToken>(in Light);
        var inpDark = ThemeEngine.ResolveComponentToken<InputToken>(in Dark);
        var inpCompact = ThemeEngine.ResolveComponentToken<InputToken>(in DarkCompact);
        Assert.Equal(32f, inpLight.ControlHeight);
        Assert.Equal(24f, inpLight.ControlHeightSM);
        Assert.Equal(40f, inpLight.ControlHeightLG);
        Assert.Equal(11f, inpLight.PaddingInline);
        Assert.Equal(Light.Alias.ColorBgContainer, inpLight.Bg);
        Assert.Equal(Dark.Alias.ColorBgContainer, inpDark.Bg);
        Assert.Equal(28f, inpCompact.ControlHeight);
        Assert.Equal(7f, inpCompact.PaddingInline);

        var inpPatch = new InputTokenPatch { PaddingInline = 14f, ActiveBorderColor = ColorRgba.FromHex("#13C2C2") };
        var inpPatched = InputToken.FromAlias(Light.Alias, in inpPatch);
        Assert.Equal(14f, inpPatched.PaddingInline);
        Assert.Equal(ColorRgba.FromHex("#13C2C2"), inpPatched.ActiveBorderColor);

        // 6. CheckboxToken
        var chkLight = ThemeEngine.ResolveComponentToken<CheckboxToken>(in Light);
        var chkCompact = ThemeEngine.ResolveComponentToken<CheckboxToken>(in DarkCompact);
        Assert.Equal(16f, chkLight.CheckboxSize);
        Assert.Equal(14f, chkCompact.CheckboxSize);
        Assert.Equal(Light.Alias.ColorPrimary, chkLight.CheckedBg);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF"), chkLight.CheckmarkColor);

        var chkPatch = new CheckboxTokenPatch { CheckboxSize = 18f };
        Assert.Equal(18f, CheckboxToken.FromAlias(Light.Alias, in chkPatch).CheckboxSize);

        // 7. RadioToken
        var radLight = ThemeEngine.ResolveComponentToken<RadioToken>(in Light);
        var radCompact = ThemeEngine.ResolveComponentToken<RadioToken>(in DarkCompact);
        Assert.Equal(16f, radLight.RadioSize);
        Assert.Equal(6f, radLight.DotSize);
        Assert.Equal(14f, radCompact.RadioSize);
        Assert.Equal(Light.Alias.ColorPrimary, radLight.CheckedBg);

        var radPatch = new RadioTokenPatch { RadioSize = 20f, DotSize = 8f };
        var radPatched = RadioToken.FromAlias(Light.Alias, in radPatch);
        Assert.Equal(20f, radPatched.RadioSize);
        Assert.Equal(8f, radPatched.DotSize);

        // 8. SwitchToken
        var swLight = ThemeEngine.ResolveComponentToken<SwitchToken>(in Light);
        var swCompact = ThemeEngine.ResolveComponentToken<SwitchToken>(in DarkCompact);
        Assert.Equal(22f, swLight.TrackHeight);
        Assert.Equal(44f, swLight.TrackMinWidth);
        Assert.Equal(18f, swLight.HandleSize);
        Assert.Equal(16f, swLight.TrackHeightSM);
        Assert.Equal(14f, swCompact.TrackHeightSM);
        Assert.Equal(200, swLight.MotionDurationMs);

        var swPatch = new SwitchTokenPatch { TrackMinWidth = 52f };
        Assert.Equal(52f, SwitchToken.FromAlias(Light.Alias, in swPatch).TrackMinWidth);

        // 9. SelectToken
        var selLight = ThemeEngine.ResolveComponentToken<SelectToken>(in Light);
        var selDark = ThemeEngine.ResolveComponentToken<SelectToken>(in Dark);
        var selCompact = ThemeEngine.ResolveComponentToken<SelectToken>(in DarkCompact);
        Assert.Equal(32f, selLight.OptionHeight);
        Assert.Equal(28f, selCompact.OptionHeight);
        Assert.Equal(256f, selLight.DropdownMaxHeight);
        Assert.Equal(1050, selLight.ZIndexPopup);
        Assert.Equal(Light.Alias.ColorBgElevated, selLight.DropdownBg);
        Assert.Equal(Dark.Alias.ColorBgElevated, selDark.DropdownBg);

        var selPatch = new SelectTokenPatch { DropdownMaxHeight = 320f };
        Assert.Equal(320f, SelectToken.FromAlias(Light.Alias, in selPatch).DropdownMaxHeight);

        // 10. FormToken
        var formLight = ThemeEngine.ResolveComponentToken<FormToken>(in Light);
        var formCompact = ThemeEngine.ResolveComponentToken<FormToken>(in DarkCompact);
        Assert.Equal(24f, formLight.ItemMarginBottom);
        Assert.Equal(16f, formCompact.ItemMarginBottom);
        Assert.Equal(Light.Alias.ColorError, formLight.ErrorColor);
        Assert.Equal(Light.Alias.ColorWarning, formLight.WarningColor);

        var formPatch = new FormTokenPatch { ItemMarginBottom = 12f };
        Assert.Equal(12f, FormToken.FromAlias(Light.Alias, in formPatch).ItemMarginBottom);
    }

    [Fact]
    public void DataDisplayComponentTokens_AntdV5DefaultsAndPatches_MatchAcrossLightDarkCompact()
    {
        // 11. CardToken
        var cardLight = ThemeEngine.ResolveComponentToken<CardToken>(in Light);
        var cardDark = ThemeEngine.ResolveComponentToken<CardToken>(in Dark);
        var cardCompact = ThemeEngine.ResolveComponentToken<CardToken>(in DarkCompact);
        Assert.Equal(56f, cardLight.HeaderHeight);
        Assert.Equal(38f, cardLight.HeaderHeightSM);
        Assert.Equal(24f, cardLight.BodyPadding);
        Assert.Equal(12f, cardLight.BodyPaddingSM);
        Assert.Equal(48f, cardCompact.HeaderHeight);
        Assert.Equal(16f, cardCompact.BodyPadding);
        Assert.Equal(Light.Alias.BoxShadowTertiary, cardLight.HoverShadow);
        Assert.Equal(Dark.Alias.BoxShadowTertiary, cardDark.HoverShadow);

        var cardPatch = new CardTokenPatch { BodyPadding = 20f };
        Assert.Equal(20f, CardToken.FromAlias(Light.Alias, in cardPatch).BodyPadding);

        // 12. TagToken
        var tagLight = ThemeEngine.ResolveComponentToken<TagToken>(in Light);
        var tagCompact = ThemeEngine.ResolveComponentToken<TagToken>(in DarkCompact);
        Assert.Equal(12f, tagLight.FontSize);
        Assert.Equal(7f, tagLight.PaddingInline);
        Assert.Equal(4f, tagCompact.PaddingInline);
        Assert.Equal(4f, tagLight.BorderRadius);

        var tagPatch = new TagTokenPatch { PaddingInline = 10f };
        Assert.Equal(10f, TagToken.FromAlias(Light.Alias, in tagPatch).PaddingInline);

        // 13. BadgeToken
        var badgeLight = ThemeEngine.ResolveComponentToken<BadgeToken>(in Light);
        var badgeDark = ThemeEngine.ResolveComponentToken<BadgeToken>(in Dark);
        Assert.Equal(20f, badgeLight.IndicatorHeight);
        Assert.Equal(14f, badgeLight.IndicatorHeightSM);
        Assert.Equal(6f, badgeLight.DotSize);
        Assert.Equal(6f, badgeLight.StatusSize);
        Assert.Equal(Light.Alias.ColorError, badgeLight.IndicatorBg);
        Assert.Equal(Dark.Alias.ColorError, badgeDark.IndicatorBg);

        var badgePatch = new BadgeTokenPatch { DotSize = 8f };
        Assert.Equal(8f, BadgeToken.FromAlias(Light.Alias, in badgePatch).DotSize);

        // 14. TabsToken
        var tabsLight = ThemeEngine.ResolveComponentToken<TabsToken>(in Light);
        var tabsCompact = ThemeEngine.ResolveComponentToken<TabsToken>(in DarkCompact);
        Assert.Equal(Light.Alias.ColorPrimary, tabsLight.InkBarColor);
        Assert.Equal(40f, tabsLight.CardHeight);
        Assert.Equal(36f, tabsCompact.CardHeight);
        Assert.Equal(32f, tabsLight.HorizontalItemGutter);
        Assert.Equal(2f, tabsLight.InkBarThickness);

        var tabsPatch = new TabsTokenPatch { HorizontalItemGutter = 24f };
        Assert.Equal(24f, TabsToken.FromAlias(Light.Alias, in tabsPatch).HorizontalItemGutter);

        // 15. ListToken
        var listLight = ThemeEngine.ResolveComponentToken<ListToken>(in Light);
        var listCompact = ThemeEngine.ResolveComponentToken<ListToken>(in DarkCompact);
        Assert.Equal(220f, listLight.ContentWidth);
        Assert.Equal(12f, listLight.ItemPaddingVertical);
        Assert.Equal(24f, listLight.ItemPaddingHorizontal);
        Assert.Equal(8f, listCompact.ItemPaddingVertical);
        Assert.Equal(16f, listCompact.ItemPaddingHorizontal);

        var listPatch = new ListTokenPatch { ContentWidth = 260f };
        Assert.Equal(260f, ListToken.FromAlias(Light.Alias, in listPatch).ContentWidth);

        // 16. TableToken
        var tblLight = ThemeEngine.ResolveComponentToken<TableToken>(in Light);
        var tblDark = ThemeEngine.ResolveComponentToken<TableToken>(in Dark);
        var tblCompact = ThemeEngine.ResolveComponentToken<TableToken>(in DarkCompact);
        Assert.Equal(48f, tblLight.RowHeight);
        Assert.Equal(40f, tblCompact.RowHeight);
        Assert.Equal(16f, tblLight.CellPaddingInline);
        Assert.Equal(12f, tblCompact.CellPaddingInline);
        Assert.Equal(Light.Alias.ColorFillAlter, tblLight.HeaderBg);
        Assert.Equal(Dark.Alias.ColorFillAlter, tblDark.HeaderBg);
        Assert.Equal(Light.Alias.ColorBgContainer, tblLight.BodyBg);
        Assert.Equal(Dark.Alias.ColorBgContainer, tblDark.BodyBg);

        var tblPatch = new TableTokenPatch { RowHeight = 36f };
        Assert.Equal(36f, TableToken.FromAlias(Light.Alias, in tblPatch).RowHeight);
    }

    [Fact]
    public void FeedbackComponentTokens_AntdV5DefaultsAndPatches_MatchAcrossLightDarkCompact()
    {
        // 17. ModalToken
        var modalLight = ThemeEngine.ResolveComponentToken<ModalToken>(in Light);
        var modalDark = ThemeEngine.ResolveComponentToken<ModalToken>(in Dark);
        var modalCompact = ThemeEngine.ResolveComponentToken<ModalToken>(in DarkCompact);
        Assert.Equal(520f, modalLight.DefaultWidth);
        Assert.Equal(Light.Alias.ColorBgElevated, modalLight.ContentBg);
        Assert.Equal(Dark.Alias.ColorBgElevated, modalDark.ContentBg);
        Assert.Equal(Light.Alias.ColorBgMask, modalLight.MaskBg);
        Assert.Equal(24f, modalLight.HeaderPaddingHorizontal);
        Assert.Equal(16f, modalCompact.HeaderPaddingHorizontal);

        var modalPatch = new ModalTokenPatch { DefaultWidth = 640f };
        Assert.Equal(640f, ModalToken.FromAlias(Light.Alias, in modalPatch).DefaultWidth);

        // 18. MessageToken
        var msgLight = ThemeEngine.ResolveComponentToken<MessageToken>(in Light);
        var msgCompact = ThemeEngine.ResolveComponentToken<MessageToken>(in DarkCompact);
        Assert.Equal(9f, msgLight.ContentPaddingVertical);
        Assert.Equal(12f, msgLight.ContentPaddingHorizontal);
        Assert.Equal(5f, msgCompact.ContentPaddingVertical);
        Assert.Equal(8f, msgLight.TopOffset);
        Assert.Equal(1010, msgLight.ZIndexPopup);

        var msgPatch = new MessageTokenPatch { TopOffset = 16f };
        Assert.Equal(16f, MessageToken.FromAlias(Light.Alias, in msgPatch).TopOffset);

        // 19. NotificationToken
        var notifLight = ThemeEngine.ResolveComponentToken<NotificationToken>(in Light);
        var notifCompact = ThemeEngine.ResolveComponentToken<NotificationToken>(in DarkCompact);
        Assert.Equal(384f, notifLight.Width);
        Assert.Equal(20f, notifLight.PaddingVertical);
        Assert.Equal(24f, notifLight.PaddingHorizontal);
        Assert.Equal(16f, notifCompact.PaddingVertical);
        Assert.Equal(16f, notifCompact.EdgeMargin);
        Assert.Equal(1050, notifLight.ZIndexPopup);

        var notifPatch = new NotificationTokenPatch { Width = 420f };
        Assert.Equal(420f, NotificationToken.FromAlias(Light.Alias, in notifPatch).Width);

        // 20. TooltipToken
        var tipLight = ThemeEngine.ResolveComponentToken<TooltipToken>(in Light);
        var tipDark = ThemeEngine.ResolveComponentToken<TooltipToken>(in Dark);
        Assert.Equal(250f, tipLight.MaxWidth);
        Assert.Equal(Light.Alias.ColorBgSpotlight, tipLight.Bg);
        Assert.Equal(Dark.Alias.ColorBgSpotlight, tipDark.Bg);
        Assert.Equal(Light.Alias.ColorTextLightSolid, tipLight.TextColor);
        Assert.Equal(1070, tipLight.ZIndexPopup);

        var tipPatch = new TooltipTokenPatch { MaxWidth = 300f };
        Assert.Equal(300f, TooltipToken.FromAlias(Light.Alias, in tipPatch).MaxWidth);

        // 21. PopoverToken
        var popLight = ThemeEngine.ResolveComponentToken<PopoverToken>(in Light);
        var popCompact = ThemeEngine.ResolveComponentToken<PopoverToken>(in DarkCompact);
        Assert.Equal(177f, popLight.TitleMinWidth);
        Assert.Equal(12f, popLight.InnerPadding);
        Assert.Equal(8f, popCompact.InnerPadding);
        Assert.Equal(1030, popLight.ZIndexPopup);

        var popPatch = new PopoverTokenPatch { TitleMinWidth = 220f };
        Assert.Equal(220f, PopoverToken.FromAlias(Light.Alias, in popPatch).TitleMinWidth);

        // 22. SpinToken
        var spinLight = ThemeEngine.ResolveComponentToken<SpinToken>(in Light);
        var spinPurple = ThemeEngine.ResolveComponentToken<SpinToken>(in PurpleBrand);
        Assert.Equal(14f, spinLight.DotSizeSM);
        Assert.Equal(20f, spinLight.DotSize);
        Assert.Equal(32f, spinLight.DotSizeLG);
        Assert.Equal(400f, spinLight.ContentHeight);
        Assert.Equal(1200f, spinLight.SpinDurationMs);
        Assert.Equal(Light.Alias.ColorPrimary, spinLight.IndicatorColor);
        Assert.Equal(ColorRgba.FromHex("#722ED1"), spinPurple.IndicatorColor);

        var spinPatch = new SpinTokenPatch { SpinDurationMs = 800f };
        Assert.Equal(800f, SpinToken.FromAlias(Light.Alias, in spinPatch).SpinDurationMs);
    }

    [Fact]
    public void AllM7ComponentRegistriesAndGlobalMotionSwitch_WorkCohesively()
    {
        var coordinator = new ThemeSwitchCoordinator();
        AntdThemeRegistry.RegisterFoundationComponents(coordinator);
        DataDisplayThemeRegistry.RegisterDataDisplayComponents(coordinator);
        FeedbackThemeRegistry.RegisterFeedbackComponents(coordinator);

        // 6 Basic + 7 Form + 6 DataDisplay + 6 Feedback = 25 distinct scoped AntD stylesheets
        Assert.Equal(25, coordinator.RegisteredComponentTypeCount);

        // Verify global SeedToken.Motion = false zeroes motion durations & disables AnimationController
        Assert.False(MotionOff.Alias.Map.Seed.Motion);
        Assert.Equal(0, MotionOff.Alias.MotionDurationFastMs);
        Assert.Equal(0, MotionOff.Alias.MotionDurationMidMs);
        Assert.Equal(0, MotionOff.Alias.MotionDurationSlowMs);
        Assert.Equal(0, SwitchToken.FromAlias(MotionOff.Alias).MotionDurationMs);

        var animations = new AnimationController();
        animations.ApplyThemeMotion(in MotionOff);
        Assert.False(animations.MotionEnabled);
        animations.ApplyThemeMotion(in Light);
        Assert.True(animations.MotionEnabled);
    }
}
