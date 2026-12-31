using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component-group Design Token for Arc Design Pro Editors &amp; Terminal components
/// (<see cref="ArcCodeEditor"/>, <see cref="ArcDiffEditor"/>, <see cref="ArcRichTextEditor"/>,
/// and <see cref="ArcTerminalView"/>). Supplies Light &amp; Dark syntax palettes, line-number gutters,
/// active-line &amp; search-match highlights, crisp green/red diff tints, and compact line metrics.
/// </summary>
[DesignToken]
public readonly record struct ArcCodeEditorToken(
    AliasToken Alias,
    bool IsDark,
    bool IsCompact,
    ColorRgba Surface,
    ColorRgba SurfaceMuted,
    ColorRgba SurfaceRaised,
    ColorRgba Foreground,
    ColorRgba TextSecondary,
    ColorRgba TextMuted,
    ColorRgba Border,
    ColorRgba BorderSubtle,
    ColorRgba BorderStrong,
    ColorRgba Accent,
    ColorRgba AccentStrong,
    ColorRgba AccentSubtle,
    ColorRgba AccentForeground,
    ColorRgba Success,
    ColorRgba Warning,
    ColorRgba Danger,
    ColorRgba Info,
    ColorRgba SuccessSubtle,
    ColorRgba WarningSubtle,
    ColorRgba DangerSubtle,
    ColorRgba InfoSubtle,
    ColorRgba EditorBg,
    ColorRgba EditorHeaderBg,
    ColorRgba GutterBg,
    ColorRgba GutterText,
    ColorRgba ActiveLineBg,
    ColorRgba SearchMatchBg,
    ColorRgba SyntaxKeyword,
    ColorRgba SyntaxType,
    ColorRgba SyntaxString,
    ColorRgba SyntaxNumber,
    ColorRgba SyntaxComment,
    ColorRgba SyntaxOperator,
    ColorRgba SyntaxPunctuation,
    ColorRgba SyntaxProperty,
    ColorRgba SyntaxTag,
    ColorRgba DiffAddBg,
    ColorRgba DiffAddAccent,
    ColorRgba DiffRemoveBg,
    ColorRgba DiffRemoveAccent,
    ColorRgba DiffEmptyBg,
    ColorRgba TerminalBg,
    ColorRgba TerminalHeaderBg,
    ColorRgba TerminalBorder,
    ColorRgba TerminalText,
    ColorRgba TerminalMuted,
    ColorRgba TerminalPrompt,
    float EdgeWidth,
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusPill,
    float ControlSizeSM,
    float ControlSizeMD,
    float Space1,
    float Space2,
    float Space3,
    float Space4,
    float TypeXS,
    float TypeSM,
    float TypeBase,
    float TypeLG,
    float CodeFontSize,
    float CodeFontSizeCompact,
    float CodeLineHeight,
    float CodeLineHeightCompact,
    float LeadingDisplay,
    float LeadingBody,
    int WeightRegular,
    int WeightMedium,
    int WeightSemibold,
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised) : IComponentToken<ArcCodeEditorToken>
{
    private static readonly ColorRgba LightKeyword = ColorRgba.FromHex("#7C3AED");
    private static readonly ColorRgba LightType = ColorRgba.FromHex("#0E7490");
    private static readonly ColorRgba LightString = ColorRgba.FromHex("#15803D");
    private static readonly ColorRgba LightNumber = ColorRgba.FromHex("#0550AE");
    private static readonly ColorRgba LightComment = ColorRgba.FromHex("#6E7781");
    private static readonly ColorRgba LightOperator = ColorRgba.FromHex("#9A3412");
    private static readonly ColorRgba LightPunctuation = ColorRgba.FromHex("#57606A");
    private static readonly ColorRgba LightProperty = ColorRgba.FromHex("#0369A1");
    private static readonly ColorRgba LightTag = ColorRgba.FromHex("#116329");
    private static readonly ColorRgba LightSearchMatch = new(0xFD, 0xE6, 0x8A, 0x99);
    private static readonly ColorRgba LightDiffAddBg = new(0x16, 0xA3, 0x4A, 0x20);
    private static readonly ColorRgba LightDiffAddAccent = ColorRgba.FromHex("#15803D");
    private static readonly ColorRgba LightDiffRemoveBg = new(0xDC, 0x26, 0x26, 0x1C);
    private static readonly ColorRgba LightDiffRemoveAccent = ColorRgba.FromHex("#B91C1C");

    private static readonly ColorRgba DarkKeyword = ColorRgba.FromHex("#C4B5FD");
    private static readonly ColorRgba DarkType = ColorRgba.FromHex("#5EEAD4");
    private static readonly ColorRgba DarkString = ColorRgba.FromHex("#86EFAC");
    private static readonly ColorRgba DarkNumber = ColorRgba.FromHex("#93C5FD");
    private static readonly ColorRgba DarkComment = ColorRgba.FromHex("#8B949E");
    private static readonly ColorRgba DarkOperator = ColorRgba.FromHex("#FDBA74");
    private static readonly ColorRgba DarkPunctuation = ColorRgba.FromHex("#9CA3AF");
    private static readonly ColorRgba DarkProperty = ColorRgba.FromHex("#7DD3FC");
    private static readonly ColorRgba DarkTag = ColorRgba.FromHex("#6EE7B7");
    private static readonly ColorRgba DarkSearchMatch = new(0xCA, 0x8A, 0x04, 0x55);
    private static readonly ColorRgba DarkDiffAddBg = new(0x22, 0xC5, 0x5E, 0x26);
    private static readonly ColorRgba DarkDiffAddAccent = ColorRgba.FromHex("#4ADE80");
    private static readonly ColorRgba DarkDiffRemoveBg = new(0xEF, 0x44, 0x44, 0x28);
    private static readonly ColorRgba DarkDiffRemoveAccent = ColorRgba.FromHex("#F87171");

    private static readonly ColorRgba TermBgLightMode = ColorRgba.FromHex("#13151B");
    private static readonly ColorRgba TermHeaderLightMode = ColorRgba.FromHex("#1C1F28");
    private static readonly ColorRgba TermBorderLightMode = ColorRgba.FromHex("#2A2E3B");
    private static readonly ColorRgba TermBgDarkMode = ColorRgba.FromHex("#0D0F14");
    private static readonly ColorRgba TermHeaderDarkMode = ColorRgba.FromHex("#151821");
    private static readonly ColorRgba TermBorderDarkMode = ColorRgba.FromHex("#242836");
    private static readonly ColorRgba TermForeground = ColorRgba.FromHex("#E6E8EE");
    private static readonly ColorRgba TermMuted = ColorRgba.FromHex("#8E96A8");
    private static readonly ColorRgba TermPrompt = ColorRgba.FromHex("#4ADE80");

    static ArcCodeEditorToken IComponentToken<ArcCodeEditorToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcCodeEditorToken"/> from <paramref name="alias"/> with optional patch overrides.</summary>
    public static ArcCodeEditorToken FromAlias(in AliasToken alias, in ArcCodeEditorTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcCodeEditorToken"/> from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcCodeEditorToken FromGlobal(in ArcGlobalToken g, in ArcCodeEditorTokenPatch patch = default)
    {
        var isDark = g.IsDark;
        var editorBg = isDark ? FastColor.Darken(g.Surface, 0.14f) : g.Surface;
        var editorHeaderBg = isDark ? g.SurfaceRaised : g.SurfaceMuted;
        var gutterBg = isDark ? g.Surface : g.SurfaceMuted;
        var activeLineBg = ArcOklch.WithAlpha(g.Accent, isDark ? 0.16 : 0.08);
        var diffEmptyBg = isDark ? FastColor.Lighten(editorBg, 0.03f) : g.SurfaceMuted;

        var defaults = new ArcCodeEditorToken(
            Alias: g.Alias,
            IsDark: isDark,
            IsCompact: g.IsCompact,
            Surface: g.Surface,
            SurfaceMuted: g.SurfaceMuted,
            SurfaceRaised: g.SurfaceRaised,
            Foreground: g.Foreground,
            TextSecondary: g.TextSecondary,
            TextMuted: g.TextMuted,
            Border: g.Border,
            BorderSubtle: g.BorderSubtle,
            BorderStrong: g.BorderStrong,
            Accent: g.Accent,
            AccentStrong: g.AccentStrong,
            AccentSubtle: g.AccentSubtle,
            AccentForeground: g.AccentForeground,
            Success: g.Success,
            Warning: g.Warning,
            Danger: g.Danger,
            Info: g.Info,
            SuccessSubtle: g.SuccessSubtle,
            WarningSubtle: g.WarningSubtle,
            DangerSubtle: g.DangerSubtle,
            InfoSubtle: g.InfoSubtle,
            EditorBg: editorBg,
            EditorHeaderBg: editorHeaderBg,
            GutterBg: gutterBg,
            GutterText: g.TextMuted,
            ActiveLineBg: activeLineBg,
            SearchMatchBg: isDark ? DarkSearchMatch : LightSearchMatch,
            SyntaxKeyword: isDark ? DarkKeyword : LightKeyword,
            SyntaxType: isDark ? DarkType : LightType,
            SyntaxString: isDark ? DarkString : LightString,
            SyntaxNumber: isDark ? DarkNumber : LightNumber,
            SyntaxComment: isDark ? DarkComment : LightComment,
            SyntaxOperator: isDark ? DarkOperator : LightOperator,
            SyntaxPunctuation: isDark ? DarkPunctuation : LightPunctuation,
            SyntaxProperty: isDark ? DarkProperty : LightProperty,
            SyntaxTag: isDark ? DarkTag : LightTag,
            DiffAddBg: isDark ? DarkDiffAddBg : LightDiffAddBg,
            DiffAddAccent: isDark ? DarkDiffAddAccent : LightDiffAddAccent,
            DiffRemoveBg: isDark ? DarkDiffRemoveBg : LightDiffRemoveBg,
            DiffRemoveAccent: isDark ? DarkDiffRemoveAccent : LightDiffRemoveAccent,
            DiffEmptyBg: diffEmptyBg,
            TerminalBg: isDark ? TermBgDarkMode : TermBgLightMode,
            TerminalHeaderBg: isDark ? TermHeaderDarkMode : TermHeaderLightMode,
            TerminalBorder: isDark ? TermBorderDarkMode : TermBorderLightMode,
            TerminalText: TermForeground,
            TerminalMuted: TermMuted,
            TerminalPrompt: TermPrompt,
            EdgeWidth: g.EdgeWidth,
            RadiusXS: g.RadiusXS,
            RadiusSM: g.RadiusSM,
            RadiusControl: g.RadiusControl,
            RadiusPanel: g.RadiusPanel,
            RadiusSurface: g.RadiusSurface,
            RadiusPill: g.RadiusPill,
            ControlSizeSM: g.ControlSizeSM,
            ControlSizeMD: g.ControlSizeMD,
            Space1: g.Space1,
            Space2: g.Space2,
            Space3: g.Space3,
            Space4: g.Space4,
            TypeXS: g.TypeXS,
            TypeSM: g.TypeSM,
            TypeBase: g.TypeBase,
            TypeLG: g.TypeLG,
            CodeFontSize: g.IsCompact ? 12f : 13f,
            CodeFontSizeCompact: 11.5f,
            CodeLineHeight: g.IsCompact ? 18f : 22f,
            CodeLineHeightCompact: 18f,
            LeadingDisplay: g.LeadingDisplay,
            LeadingBody: g.LeadingBody,
            WeightRegular: g.WeightRegular,
            WeightMedium: g.WeightMedium,
            WeightSemibold: g.WeightSemibold,
            ShadowResting: g.ShadowResting,
            ShadowRaised: g.ShadowRaised);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }

    /// <summary>Returns the syntax foreground color corresponding to <paramref name="kind"/>.</summary>
    public ColorRgba ResolveSyntaxColor(ArcSyntaxTokenKind kind) => kind switch
    {
        ArcSyntaxTokenKind.Keyword => SyntaxKeyword,
        ArcSyntaxTokenKind.Type => SyntaxType,
        ArcSyntaxTokenKind.StringLiteral => SyntaxString,
        ArcSyntaxTokenKind.Number => SyntaxNumber,
        ArcSyntaxTokenKind.Comment => SyntaxComment,
        ArcSyntaxTokenKind.Operator => SyntaxOperator,
        ArcSyntaxTokenKind.Punctuation => SyntaxPunctuation,
        ArcSyntaxTokenKind.Property => SyntaxProperty,
        ArcSyntaxTokenKind.Tag => SyntaxTag,
        _ => Foreground
    };
}

/// <summary>Shared zero-reflection internal helpers for Wave 2 Batch C Pro Editors, Media, Mesh, and A2UI components.</summary>
internal static class ArcEditorsProShared
{
    private const float Kappa = 0.55228475f;

    public static readonly IClipboard DefaultClipboard = new InMemoryClipboard();

    public static void SyncTextInputCaret(
        NodeArena arena,
        NodeId inputNode,
        TextEditModel model,
        bool isShowingPlaceholder,
        bool isReadOnly,
        bool forceActivityBump = false)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode))
        {
            return;
        }

        var caret = isShowingPlaceholder ? 0 : model.DisplayCaretIndex;
        var selStart = isShowingPlaceholder || model.IsComposing ? caret : model.SelectionStart;
        var selEnd = isShowingPlaceholder || model.IsComposing ? caret : model.SelectionEnd;

        TextInputStateTable.For(arena).UpdateCaretAndSelection(
            arena,
            inputNode,
            caretIndex: caret,
            selectionStart: selStart,
            selectionEnd: selEnd,
            isShowingPlaceholder: isShowingPlaceholder,
            isReadOnly: isReadOnly,
            hideCaret: false,
            forceActivityBump: forceActivityBump);
    }

    public static string FormatTimeSeconds(double seconds)
    {
        var safe = double.IsFinite(seconds) && seconds > 0d ? seconds : 0d;
        var total = (int)Math.Floor(safe);
        var hours = total / 3600;
        var minutes = (total % 3600) / 60;
        var secs = total % 60;
        var inv = CultureInfo.InvariantCulture;
        return hours > 0
            ? string.Create(inv, $"{hours}:{minutes:00}:{secs:00}")
            : string.Create(inv, $"{minutes:00}:{secs:00}");
    }

    public static float SanitizeDimension(float value, float fallback, float minValue = 16f)
        => float.IsFinite(value) && value >= minValue ? value : fallback;

    public static VectorPathLayer CreateFillLayer(
        VectorPath path,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f)
        => new(
            path,
            ViewBoxWidth: viewBoxWidth,
            ViewBoxHeight: viewBoxHeight,
            FillRgba: fillColor.Packed,
            UseCurrentColorForFill: false,
            StrokeRgba: strokeColor?.Packed ?? 0u,
            UseCurrentColorForStroke: false,
            StrokeWidth: strokeColor.HasValue ? strokeWidth : 0f,
            FillRule: VectorFillRule.NonZero,
            StrokeCap: VectorStrokeCap.Round,
            StrokeJoin: VectorStrokeJoin.Round,
            Opacity: Math.Clamp(opacity, 0f, 1f));

    public static void AppendRoundedRect(VectorPathBuilder builder, float x, float y, float width, float height, float radius)
    {
        if (width <= 0.01f || height <= 0.01f) return;

        var r = Math.Clamp(radius, 0f, MathF.Min(width, height) * 0.5f);
        var x2 = x + width;
        var y2 = y + height;
        if (r <= 0.05f)
        {
            builder.MoveTo(x, y)
                .LineTo(x2, y)
                .LineTo(x2, y2)
                .LineTo(x, y2)
                .Close();
            return;
        }

        var k = r * Kappa;
        builder.MoveTo(x + r, y)
            .LineTo(x2 - r, y)
            .CubicTo(x2 - r + k, y, x2, y + r - k, x2, y + r)
            .LineTo(x2, y2 - r)
            .CubicTo(x2, y2 - r + k, x2 - r + k, y2, x2 - r, y2)
            .LineTo(x + r, y2)
            .CubicTo(x + r - k, y2, x, y2 - r + k, x, y2 - r)
            .LineTo(x, y + r)
            .CubicTo(x, y + r - k, x + r - k, y, x + r, y)
            .Close();
    }

    public static void AppendEllipse(VectorPathBuilder builder, float cx, float cy, float rx, float ry)
    {
        if (rx <= 0.01f || ry <= 0.01f || !float.IsFinite(rx) || !float.IsFinite(ry)) return;
        var kx = rx * Kappa;
        var ky = ry * Kappa;
        builder.MoveTo(cx + rx, cy)
            .CubicTo(cx + rx, cy + ky, cx + kx, cy + ry, cx, cy + ry)
            .CubicTo(cx - kx, cy + ry, cx - rx, cy + ky, cx - rx, cy)
            .CubicTo(cx - rx, cy - ky, cx - kx, cy - ry, cx, cy - ry)
            .CubicTo(cx + kx, cy - ry, cx + rx, cy - ky, cx + rx, cy)
            .Close();
    }
}

/// <summary>
/// Zero-reflection theme registry for Wave 2 Batch C:
/// Pro Editors, Terminal, Media Viewers, GradientMesh, and A2UI Renderer (9 C+D components).
/// </summary>
internal static class ArcEditorsProThemeRegistry
{
    /// <summary>Registers all 9 Batch C component stylesheet factories into <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Code / Diff / RichText / Terminal (ArcCodeEditorToken)
        coordinator.RegisterComponentType<ArcCodeEditorToken>(ArcCodeEditor.StyleKey, ArcCodeEditor.GenerateStyles);
        coordinator.RegisterComponentType<ArcCodeEditorToken>(ArcDiffEditor.StyleKey, ArcDiffEditor.GenerateStyles);
        coordinator.RegisterComponentType<ArcCodeEditorToken>(ArcRichTextEditor.StyleKey, ArcRichTextEditor.GenerateStyles);
        coordinator.RegisterComponentType<ArcCodeEditorToken>(ArcTerminalView.StyleKey, ArcTerminalView.GenerateStyles);

        // Document / Media / Mesh / A2UI (ArcGlobalToken)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcPdfViewer.StyleKey, ArcPdfViewer.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcAudioPlayer.StyleKey, ArcAudioPlayer.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcVideoPlayer.StyleKey, ArcVideoPlayer.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcGradientMesh.StyleKey, ArcGradientMesh.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcA2UiRenderer.StyleKey, ArcA2UiRenderer.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcWebView.StyleKey, ArcWebView.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcPrintPreview.StyleKey, ArcPrintPreview.GenerateStyles);
    }

    /// <summary>Registers all 9 Batch C scoped stylesheets into <paramref name="arena"/>.</summary>
    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        var patchHash = patch.GetHash();
        var global = ArcGlobalToken.FromAlias(in alias, in patch);
        var codeToken = ArcCodeEditorToken.FromGlobal(in global);

        // Code / Diff / RichText / Terminal
        RegisterCodeEditorSheet(arena, in theme, cache, ArcCodeEditor.StyleKey, in codeToken, patchHash, ArcCodeEditor.GenerateStyles);
        RegisterCodeEditorSheet(arena, in theme, cache, ArcDiffEditor.StyleKey, in codeToken, patchHash, ArcDiffEditor.GenerateStyles);
        RegisterCodeEditorSheet(arena, in theme, cache, ArcRichTextEditor.StyleKey, in codeToken, patchHash, ArcRichTextEditor.GenerateStyles);
        RegisterCodeEditorSheet(arena, in theme, cache, ArcTerminalView.StyleKey, in codeToken, patchHash, ArcTerminalView.GenerateStyles);

        // Document / Media / Mesh / A2UI
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcPdfViewer.StyleKey, in global, patchHash, ArcPdfViewer.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcAudioPlayer.StyleKey, in global, patchHash, ArcAudioPlayer.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcVideoPlayer.StyleKey, in global, patchHash, ArcVideoPlayer.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcGradientMesh.StyleKey, in global, patchHash, ArcGradientMesh.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcA2UiRenderer.StyleKey, in global, patchHash, ArcA2UiRenderer.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcWebView.StyleKey, in global, patchHash, ArcWebView.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcPrintPreview.StyleKey, in global, patchHash, ArcPrintPreview.GenerateStyles);
    }

    private static void RegisterCodeEditorSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcCodeEditorToken token,
        uint patchHash,
        TokenStyleFactory<ArcCodeEditorToken> factory)
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
