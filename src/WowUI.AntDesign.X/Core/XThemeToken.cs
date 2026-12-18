using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ant Design X AI-conversation Design Token derived from <see cref="AliasToken"/> for both light and dark themes,
/// providing semantic styling values for bubbles, prompt sender, thought chains, syntax-highlighted code blocks,
/// native GPU Mermaid diagrams, and RAG source chips.
/// </summary>
[DesignToken]
public readonly record struct XThemeToken(
    AliasToken Alias,
    ColorRgba BubbleBgUser,
    ColorRgba BubbleBgAssistant,
    ColorRgba BubbleBgSystem,
    ColorRgba BubbleBorderColor,
    float BubbleRadius,
    ColorRgba SenderBg,
    ColorRgba SenderBorderColor,
    ColorRgba SenderFocusBorderColor,
    ColorRgba ThoughtChainLineColor,
    ColorRgba CodeBlockBg,
    ColorRgba CodeKeywordColor,
    ColorRgba CodeStringColor,
    ColorRgba CodeCommentColor,
    ColorRgba CodeNumberColor,
    ColorRgba MermaidNodeBg,
    ColorRgba MermaidEdgeColor,
    ColorRgba SourceChipBg) : IComponentToken<XThemeToken>
{
    static XThemeToken IComponentToken<XThemeToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design X token defaults from <paramref name="alias"/> for light or dark themes and applies optional overrides.</summary>
    public static XThemeToken FromAlias(in AliasToken alias, in XThemeTokenPatch patch = default)
    {
        var isDark = alias.Map.IsDark;

        var bubbleBgUser = isDark
            ? FastColor.Mix(alias.ColorBgElevated, alias.ColorPrimary, 0.28f)
            : alias.ColorPrimaryBg;

        var bubbleBgAssistant = isDark
            ? alias.ColorBgElevated
            : alias.ColorFillTertiary;

        var bubbleBgSystem = isDark
            ? FastColor.Lighten(alias.ColorBgContainer, 0.06f)
            : alias.ColorFillQuaternary;

        var bubbleBorderColor = alias.ColorBorderSecondary;
        var bubbleRadius = MathF.Max(alias.BorderRadiusLG, 12f);

        var senderBg = isDark ? alias.ColorBgElevated : alias.ColorBgContainer;
        var senderBorderColor = alias.ColorBorder;
        var senderFocusBorderColor = alias.ColorPrimary;

        var thoughtChainLineColor = isDark
            ? FastColor.Lighten(alias.ColorBorder, 0.08f)
            : alias.ColorSplit;

        var codeBlockBg = isDark
            ? ColorRgba.FromHex("#1A1D24")
            : ColorRgba.FromHex("#F6F8FA");

        var codeKeywordColor = isDark
            ? ColorRgba.FromHex("#C678DD")
            : ColorRgba.FromHex("#722ED1");

        var codeStringColor = isDark
            ? ColorRgba.FromHex("#98C379")
            : ColorRgba.FromHex("#389E0D");

        var codeCommentColor = isDark
            ? ColorRgba.FromHex("#7F848E")
            : ColorRgba.FromHex("#8C8C8C");

        var codeNumberColor = isDark
            ? ColorRgba.FromHex("#D19A66")
            : ColorRgba.FromHex("#D46B08");

        var mermaidNodeBg = isDark
            ? FastColor.Mix(alias.ColorBgElevated, alias.ColorPrimary, 0.18f)
            : ColorRgba.FromHex("#EFF6FF");

        var mermaidEdgeColor = isDark
            ? FastColor.Lighten(alias.ColorPrimary, 0.2f)
            : alias.ColorPrimary;

        var sourceChipBg = isDark
            ? FastColor.Lighten(alias.ColorBgElevated, 0.06f)
            : alias.ColorFillSecondary;

        var defaults = new XThemeToken(
            Alias: alias,
            BubbleBgUser: bubbleBgUser,
            BubbleBgAssistant: bubbleBgAssistant,
            BubbleBgSystem: bubbleBgSystem,
            BubbleBorderColor: bubbleBorderColor,
            BubbleRadius: bubbleRadius,
            SenderBg: senderBg,
            SenderBorderColor: senderBorderColor,
            SenderFocusBorderColor: senderFocusBorderColor,
            ThoughtChainLineColor: thoughtChainLineColor,
            CodeBlockBg: codeBlockBg,
            CodeKeywordColor: codeKeywordColor,
            CodeStringColor: codeStringColor,
            CodeCommentColor: codeCommentColor,
            CodeNumberColor: codeNumberColor,
            MermaidNodeBg: mermaidNodeBg,
            MermaidEdgeColor: mermaidEdgeColor,
            SourceChipBg: sourceChipBg);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }

    /// <summary>Derives an <see cref="XThemeToken"/> directly from a <see cref="ResolvedTheme"/> and optional <paramref name="patch"/>.</summary>
    public static XThemeToken FromTheme(in ResolvedTheme theme, in XThemeTokenPatch patch = default)
        => FromAlias(theme.Alias, in patch);
}
