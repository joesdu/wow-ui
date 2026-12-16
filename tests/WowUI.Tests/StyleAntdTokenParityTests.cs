using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class StyleAntdTokenParityTests
{
    private static void AssertColorClose(string expectedHex, ColorRgba actual, int maxChannelDelta = 1)
    {
        var expected = ColorRgba.Parse(expectedHex);
        Assert.True(
            Math.Abs(expected.R - actual.R) <= maxChannelDelta &&
            Math.Abs(expected.G - actual.G) <= maxChannelDelta &&
            Math.Abs(expected.B - actual.B) <= maxChannelDelta &&
            Math.Abs(expected.A - actual.A) <= maxChannelDelta,
            $"Expected ~{expected.ToHex()} ({expected.R},{expected.G},{expected.B},{expected.A}), got {actual.ToHex()} ({actual.R},{actual.G},{actual.B},{actual.A}) (tolerance ±{maxChannelDelta}).");
    }

    [Fact]
    public void AntdV5_DefaultLight_PrimarySuccessWarningErrorInfo_10StepPalettes_MatchReferenceSamples()
    {
        var theme = ThemeEngine.Resolve();
        var t = theme.Alias;

        // AntD v5 official light Primary (#1677FF) semantic tokens
        AssertColorClose("#E6F4FF", t.ColorPrimaryBg);
        AssertColorClose("#BAE0FF", t.ColorPrimaryBgHover);
        AssertColorClose("#91CAFF", t.ColorPrimaryBorder);
        AssertColorClose("#69B1FF", t.ColorPrimaryBorderHover);
        AssertColorClose("#4096FF", t.ColorPrimaryHover);
        AssertColorClose("#1677FF", t.ColorPrimary, 0);
        AssertColorClose("#0958D9", t.ColorPrimaryActive);
        AssertColorClose("#4096FF", t.ColorPrimaryTextHover);
        AssertColorClose("#1677FF", t.ColorPrimaryText, 0);
        AssertColorClose("#0958D9", t.ColorPrimaryTextActive);

        // AntD v5 official light Success (#52C41A) semantic tokens
        AssertColorClose("#F6FFED", t.ColorSuccessBg);
        AssertColorClose("#D9F7BE", t.ColorSuccessBgHover);
        AssertColorClose("#B7EB8F", t.ColorSuccessBorder);
        AssertColorClose("#95DE64", t.ColorSuccessBorderHover);
        AssertColorClose("#73D13D", t.ColorSuccessHover);
        AssertColorClose("#52C41A", t.ColorSuccess, 0);
        AssertColorClose("#389E0D", t.ColorSuccessActive);
        AssertColorClose("#73D13D", t.ColorSuccessTextHover);
        AssertColorClose("#52C41A", t.ColorSuccessText, 0);
        AssertColorClose("#389E0D", t.ColorSuccessTextActive);

        // AntD v5 official light Warning (#FAAD14) semantic tokens
        AssertColorClose("#FFFBE6", t.ColorWarningBg);
        AssertColorClose("#FFF1B8", t.ColorWarningBgHover);
        AssertColorClose("#FFE58F", t.ColorWarningBorder);
        AssertColorClose("#FFD666", t.ColorWarningBorderHover);
        AssertColorClose("#FFC53D", t.ColorWarningHover);
        AssertColorClose("#FAAD14", t.ColorWarning, 0);
        AssertColorClose("#D48806", t.ColorWarningActive);
        AssertColorClose("#FFC53D", t.ColorWarningTextHover);
        AssertColorClose("#FAAD14", t.ColorWarningText, 0);
        AssertColorClose("#D48806", t.ColorWarningTextActive);

        // AntD v5 official light Error (#FF4D4F) semantic tokens
        AssertColorClose("#FFF2F0", t.ColorErrorBg);
        AssertColorClose("#FFF1F0", t.ColorErrorBgHover);
        AssertColorClose("#FFCCC7", t.ColorErrorBorder);
        AssertColorClose("#FFA39E", t.ColorErrorBorderHover);
        AssertColorClose("#FF7875", t.ColorErrorHover);
        AssertColorClose("#FF4D4F", t.ColorError, 0);
        AssertColorClose("#D9363E", t.ColorErrorActive);
        AssertColorClose("#FF7875", t.ColorErrorTextHover);
        AssertColorClose("#FF4D4F", t.ColorErrorText, 0);
        AssertColorClose("#D9363E", t.ColorErrorTextActive);

        // AntD v5 official light Info (#1677FF) semantic tokens
        AssertColorClose("#E6F4FF", t.ColorInfoBg);
        AssertColorClose("#BAE0FF", t.ColorInfoBgHover);
        AssertColorClose("#91CAFF", t.ColorInfoBorder);
        AssertColorClose("#69B1FF", t.ColorInfoBorderHover);
        AssertColorClose("#4096FF", t.ColorInfoHover);
        AssertColorClose("#1677FF", t.ColorInfo, 0);
        AssertColorClose("#0958D9", t.ColorInfoActive);
        AssertColorClose("#4096FF", t.ColorInfoTextHover);
        AssertColorClose("#1677FF", t.ColorInfoText, 0);
        AssertColorClose("#0958D9", t.ColorInfoTextActive);
    }

    [Fact]
    public void AntdV5_CustomBrandColor_Purple722ED1_10StepHsvPalette_MatchesOfficialColors()
    {
        var palette = FastColor.GeneratePalette(ColorRgba.FromHex("#722ED1"), isDark: false);
        string[] expected =
        [
            "#F9F0FF", "#EFDBFF", "#D3ADF7", "#B37FEB", "#9254DE",
            "#722ED1", "#531DAB", "#391085", "#22075E", "#120338"
        ];

        Assert.Equal(10, palette.Length);
        for (var i = 0; i < 10; i++)
        {
            AssertColorClose(expected[i], palette[i], maxChannelDelta: 2);
        }
    }

    [Fact]
    public void AntdV5_DarkAlgorithm_PrimarySemanticAndNeutralTokens_MatchReferenceSamples()
    {
        var dark = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark]
        });
        var t = dark.Alias;

        Assert.True(t.Map.IsDark);

        // AntD v5 official dark neutral surfaces & borders
        AssertColorClose("#000000", t.ColorBgBase, 0);
        AssertColorClose("#141414", t.ColorBgContainer, 0);
        AssertColorClose("#1F1F1F", t.ColorBgElevated, 0);
        AssertColorClose("#000000", t.ColorBgLayout, 0);
        AssertColorClose("#424242", t.ColorBorder, 0);
        AssertColorClose("#303030", t.ColorBorderSecondary, 0);
        AssertColorClose("#424242", t.ColorBgSpotlight, 0);

        // AntD v5 dark text & fill alpha ramp
        Assert.Equal(new ColorRgba(255, 255, 255).WithAlpha(0.85f), t.ColorText);
        Assert.Equal(new ColorRgba(255, 255, 255).WithAlpha(0.65f), t.ColorTextSecondary);
        Assert.Equal(new ColorRgba(255, 255, 255).WithAlpha(0.45f), t.ColorTextTertiary);
        Assert.Equal(new ColorRgba(255, 255, 255).WithAlpha(0.25f), t.ColorTextQuaternary);
        Assert.Equal(t.ColorTextQuaternary, t.ColorTextDisabled);

        Assert.Equal(new ColorRgba(255, 255, 255).WithAlpha(0.18f), t.ColorFill);
        Assert.Equal(new ColorRgba(255, 255, 255).WithAlpha(0.12f), t.ColorFillSecondary);
        Assert.Equal(new ColorRgba(255, 255, 255).WithAlpha(0.08f), t.ColorFillTertiary);
        Assert.Equal(new ColorRgba(255, 255, 255).WithAlpha(0.04f), t.ColorFillQuaternary);

        // AntD v5 official dark Primary (#1677FF over #141414)
        AssertColorClose("#111A2C", t.ColorPrimaryBg, maxChannelDelta: 2);
        AssertColorClose("#112545", t.ColorPrimaryBgHover, maxChannelDelta: 2);
        AssertColorClose("#15325B", t.ColorPrimaryBorder, maxChannelDelta: 2);
        AssertColorClose("#15417E", t.ColorPrimaryBorderHover, maxChannelDelta: 2);
        AssertColorClose("#3C89E8", t.ColorPrimaryHover, maxChannelDelta: 2);
        AssertColorClose("#1668DC", t.ColorPrimary, maxChannelDelta: 2);
        AssertColorClose("#1554AD", t.ColorPrimaryActive, maxChannelDelta: 2);

        // AntD v5 official dark Success / Warning / Error base & bg spots
        AssertColorClose("#162312", t.ColorSuccessBg, maxChannelDelta: 2);
        AssertColorClose("#49AA19", t.ColorSuccess, maxChannelDelta: 2);
        AssertColorClose("#2B2111", t.ColorWarningBg, maxChannelDelta: 2);
        AssertColorClose("#D89614", t.ColorWarning, maxChannelDelta: 2);
        AssertColorClose("#2C1618", t.ColorErrorBg, maxChannelDelta: 2);
        AssertColorClose("#DC4446", t.ColorError, maxChannelDelta: 2);
    }

    [Fact]
    public void AntdV5_TypographyAndLineHeightScale_MatchOfficialFormulas()
    {
        var t = ThemeEngine.Resolve().Alias;

        // Default 14px seed -> exact AntD v5 font size ramp
        Assert.Equal(12f, t.FontSizeSM);
        Assert.Equal(14f, t.FontSize);
        Assert.Equal(16f, t.FontSizeLG);
        Assert.Equal(20f, t.FontSizeXL);
        Assert.Equal(12f, t.FontSizeIcon);
        Assert.Equal(38f, t.FontSizeHeading1);
        Assert.Equal(30f, t.FontSizeHeading2);
        Assert.Equal(24f, t.FontSizeHeading3);
        Assert.Equal(20f, t.FontSizeHeading4);
        Assert.Equal(16f, t.FontSizeHeading5);

        // Exact AntD v5 line-height scale: (fontSize + 8) / fontSize
        Assert.Equal(22f / 14f, t.LineHeight, 5);
        Assert.Equal(20f / 12f, t.LineHeightSM, 5);
        Assert.Equal(24f / 16f, t.LineHeightLG, 5);
        Assert.Equal(46f / 38f, t.LineHeightHeading1, 5);
        Assert.Equal(38f / 30f, t.LineHeightHeading2, 5);
        Assert.Equal(32f / 24f, t.LineHeightHeading3, 5);
        Assert.Equal(28f / 20f, t.LineHeightHeading4, 5);
        Assert.Equal(24f / 16f, t.LineHeightHeading5, 5);

        // Custom FontSize = 16px scales headings & line-heights proportionally
        var large = ThemeEngine.Resolve(new ThemeConfig
        {
            Token = new SeedTokenPatch { FontSize = 16f }
        }).Alias;
        Assert.Equal(14f, large.FontSizeSM);
        Assert.Equal(16f, large.FontSize);
        Assert.Equal(18f, large.FontSizeLG);
        Assert.Equal(24f / 16f, large.LineHeight, 5);
        Assert.True(large.FontSizeHeading1 > t.FontSizeHeading1);
    }

    [Fact]
    public void AntdV5_AlphaOutlines_Radius_LineWidth_ControlOutlineWidth_And_BoxShadows_MatchReference()
    {
        var light = ThemeEngine.Resolve().Alias;
        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] }).Alias;

        // Neutral light borders & alpha-blended outlines (getAlphaColor)
        AssertColorClose("#D9D9D9", light.ColorBorder, 0);
        AssertColorClose("#F0F0F0", light.ColorBorderSecondary, 0);
        AssertColorClose("#F5F5F5", light.ColorBgLayout, 0);
        AssertColorClose("rgba(5, 5, 5, 0.06)", light.ColorSplit, maxChannelDelta: 1);
        AssertColorClose("rgba(5, 145, 255, 0.1)", light.ControlOutline, maxChannelDelta: 1);
        AssertColorClose("rgba(255, 38, 5, 0.06)", light.ColorErrorOutline, maxChannelDelta: 1);
        AssertColorClose("rgba(255, 215, 5, 0.1)", light.ColorWarningOutline, maxChannelDelta: 1);

        // BorderRadius scale (seed = 6)
        Assert.Equal(2f, light.BorderRadiusXS);
        Assert.Equal(4f, light.BorderRadiusSM);
        Assert.Equal(6f, light.BorderRadius);
        Assert.Equal(8f, light.BorderRadiusLG);
        Assert.Equal(4f, light.BorderRadiusOuter);

        // LineWidth & ControlOutlineWidth
        Assert.Equal(1f, light.LineWidth);
        Assert.Equal(2f, light.LineWidthBold);
        Assert.Equal(2f, light.ControlOutlineWidth);
        Assert.Equal(3f, light.LineWidthFocus);

        var thickBorder = ThemeEngine.Resolve(new ThemeConfig
        {
            Token = new SeedTokenPatch { LineWidth = 2f, BorderRadius = 10f }
        }).Alias;
        Assert.Equal(2f, thickBorder.LineWidth);
        Assert.Equal(3f, thickBorder.LineWidthBold);
        Assert.Equal(4f, thickBorder.ControlOutlineWidth);
        Assert.Equal(6f, thickBorder.LineWidthFocus);
        Assert.Equal(6f, thickBorder.BorderRadiusSM);
        Assert.Equal(12f, thickBorder.BorderRadiusLG);
        Assert.Equal(6f, thickBorder.BorderRadiusOuter);

        // BoxShadow 3-layer elevation tokens (Light vs Dark)
        Assert.Equal((byte)3, light.BoxShadow.LayerCount);
        Assert.Equal(6f, light.BoxShadow.Layer1.OffsetY);
        Assert.Equal(16f, light.BoxShadow.Layer1.BlurRadius);
        Assert.Equal(-4f, light.BoxShadow.Layer2.SpreadRadius);
        Assert.Equal(28f, light.BoxShadow.Layer3.BlurRadius);
        Assert.Equal((byte)3, light.BoxShadowTertiary.LayerCount);
        Assert.Contains("0px 6px 16px 0px rgba(0, 0, 0, 0.08)", light.BoxShadow.ToCss());
        Assert.True(dark.BoxShadow.Layer1.Color.A > light.BoxShadow.Layer1.Color.A);
        Assert.Equal("none", BoxShadowToken.None.ToCss());
    }

    [Fact]
    public void AntdV5_CompactAndCustomColorInfoLink_DeriveIndependentlyAndUpdateThemeHash()
    {
        var defaultTheme = ThemeEngine.Resolve();
        var compact = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Compact]
        });
        var customLinkInfo = ThemeEngine.Resolve(new ThemeConfig
        {
            Token = new SeedTokenPatch
            {
                ColorInfo = ColorRgba.FromHex("#13C2C2"),
                ColorLink = ColorRgba.FromHex("#722ED1")
            }
        });

        Assert.True(compact.Alias.Map.IsCompact);
        Assert.Equal(28f, compact.Alias.ControlHeight);
        Assert.Equal(20f, compact.Alias.ControlHeightSM);
        Assert.Equal(36f, compact.Alias.ControlHeightLG);
        Assert.Equal(8f, compact.Alias.PaddingSM);
        Assert.Equal(12f, compact.Alias.PaddingMD);
        Assert.Equal(16f, compact.Alias.PaddingLG);

        // Independent ColorInfo and ColorLink derivations
        AssertColorClose("#13C2C2", customLinkInfo.Alias.ColorInfo, 0);
        AssertColorClose("#E6FFFB", customLinkInfo.Alias.ColorInfoBg, maxChannelDelta: 2);
        AssertColorClose("#722ED1", customLinkInfo.Alias.ColorLink, 0);
        AssertColorClose("#9254DE", customLinkInfo.Alias.ColorLinkHover, maxChannelDelta: 2);
        AssertColorClose("#531DAB", customLinkInfo.Alias.ColorLinkActive, maxChannelDelta: 2);

        Assert.NotEqual(defaultTheme.ThemeHash, compact.ThemeHash);
        Assert.NotEqual(defaultTheme.ThemeHash, customLinkInfo.ThemeHash);
    }
}
