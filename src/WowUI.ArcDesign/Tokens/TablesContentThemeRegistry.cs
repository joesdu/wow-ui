using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component-group Design Token for Arc Design Tables &amp; data inspection components
/// (<see cref="ArcTable{TRow, TKey}"/>, <see cref="ArcTreeTable"/>, <see cref="ArcTreeView"/>,
/// <see cref="ArcReorderableList"/>, <see cref="ArcFilterToolbar"/>, <see cref="ArcTextFilterBox"/>,
/// <see cref="ArcNumberFilterBox"/>, <see cref="ArcCodeBlock"/>, and <see cref="ArcJsonViewer"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcTableToken(
    AliasToken Alias,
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
    ColorRgba HeaderBg,
    ColorRgba HeaderHoverBg,
    ColorRgba HeaderActiveBg,
    ColorRgba RowHoverBg,
    ColorRgba RowSelectedBg,
    ColorRgba RowStripeBg,
    ColorRgba CodeBg,
    ColorRgba CodeHeaderBg,
    ColorRgba Success,
    ColorRgba Warning,
    ColorRgba Danger,
    ColorRgba Info,
    float EdgeWidth,
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusPill,
    float TableRowHeight,
    float RowHeightCompact,
    float HeaderHeight,
    float ControlSizeSM,
    float ControlSizeMD,
    float Space1,
    float Space2,
    float Space3,
    float Space4,
    float TypeXS,
    float TypeSM,
    float TypeBase,
    float LeadingBody,
    int WeightMedium,
    int WeightSemibold,
    BoxShadowToken ShadowResting) : IComponentToken<ArcTableToken>
{
    static ArcTableToken IComponentToken<ArcTableToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcTableToken"/> from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcTableToken FromAlias(in AliasToken alias, in ArcTableTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcTableToken"/> from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcTableToken FromGlobal(in ArcGlobalToken g, in ArcTableTokenPatch patch = default)
    {
        var headerBg = g.SurfaceMuted;
        var headerHoverBg = g.IsDark
            ? FastColor.Lighten(g.SurfaceMuted, 0.06f)
            : FastColor.Darken(g.SurfaceMuted, 0.04f);
        var headerActiveBg = g.AccentSubtle;
        var rowHoverBg = g.IsDark
            ? FastColor.Lighten(g.Surface, 0.05f)
            : FastColor.Darken(g.Surface, 0.025f);
        var rowStripeBg = g.IsDark
            ? FastColor.Lighten(g.Surface, 0.025f)
            : g.SurfaceMuted;
        var codeBg = g.IsDark
            ? FastColor.Darken(g.Surface, 0.14f)
            : g.SurfaceMuted;
        var codeHeaderBg = g.IsDark
            ? g.SurfaceRaised
            : FastColor.Darken(g.SurfaceMuted, 0.03f);

        var defaults = new ArcTableToken(
            Alias: g.Alias,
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
            HeaderBg: headerBg,
            HeaderHoverBg: headerHoverBg,
            HeaderActiveBg: headerActiveBg,
            RowHoverBg: rowHoverBg,
            RowSelectedBg: g.AccentSubtle,
            RowStripeBg: rowStripeBg,
            CodeBg: codeBg,
            CodeHeaderBg: codeHeaderBg,
            Success: g.Success,
            Warning: g.Warning,
            Danger: g.Danger,
            Info: g.Info,
            EdgeWidth: g.EdgeWidth,
            RadiusXS: g.RadiusXS,
            RadiusSM: g.RadiusSM,
            RadiusControl: g.RadiusControl,
            RadiusPanel: g.RadiusPanel,
            RadiusSurface: g.RadiusSurface,
            RadiusPill: g.RadiusPill,
            TableRowHeight: g.TableRowHeight,
            RowHeightCompact: MathF.Min(32f, g.TableRowHeight),
            HeaderHeight: g.IsCompact ? 34f : 40f,
            ControlSizeSM: g.ControlSizeSM,
            ControlSizeMD: g.ControlSizeMD,
            Space1: g.Space1,
            Space2: g.Space2,
            Space3: g.Space3,
            Space4: g.Space4,
            TypeXS: g.TypeXS,
            TypeSM: g.TypeSM,
            TypeBase: g.TypeBase,
            LeadingBody: g.LeadingBody,
            WeightMedium: g.WeightMedium,
            WeightSemibold: g.WeightSemibold,
            ShadowResting: g.ShadowResting);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component-group Design Token for Arc Design Editors &amp; capture components
/// (<see cref="ArcAvatarUpload"/>, <see cref="ArcFileDropzone"/>, <see cref="ArcPropertyGrid"/>,
/// and <see cref="ArcSignaturePad"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcEditorToken(
    AliasToken Alias,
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
    ColorRgba ControlOn,
    ColorRgba ControlTrack,
    ColorRgba ControlThumb,
    ColorRgba Danger,
    ColorRgba DangerSubtle,
    ColorRgba Success,
    ColorRgba SuccessSubtle,
    ColorRgba DropzoneBg,
    ColorRgba DropzoneHoverBg,
    ColorRgba CanvasBg,
    ColorRgba InkColor,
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
    float Space6,
    float TypeXS,
    float TypeSM,
    float TypeBase,
    float TypeLG,
    float LeadingBody,
    int WeightMedium,
    int WeightSemibold,
    float CardPadding,
    BoxShadowToken ShadowResting) : IComponentToken<ArcEditorToken>
{
    static ArcEditorToken IComponentToken<ArcEditorToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcEditorToken"/> from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcEditorToken FromAlias(in AliasToken alias, in ArcEditorTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcEditorToken"/> from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcEditorToken FromGlobal(in ArcGlobalToken g, in ArcEditorTokenPatch patch = default)
    {
        var dropzoneHover = g.AccentSubtle;
        var canvasBg = g.IsDark ? g.SurfaceMuted : g.Surface;

        var defaults = new ArcEditorToken(
            Alias: g.Alias,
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
            ControlOn: g.ControlOn,
            ControlTrack: g.ControlTrack,
            ControlThumb: g.ControlThumb,
            Danger: g.Danger,
            DangerSubtle: g.DangerSubtle,
            Success: g.Success,
            SuccessSubtle: g.SuccessSubtle,
            DropzoneBg: g.SurfaceMuted,
            DropzoneHoverBg: dropzoneHover,
            CanvasBg: canvasBg,
            InkColor: g.Foreground,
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
            Space6: g.Space6,
            TypeXS: g.TypeXS,
            TypeSM: g.TypeSM,
            TypeBase: g.TypeBase,
            TypeLG: g.TypeLG,
            LeadingBody: g.LeadingBody,
            WeightMedium: g.WeightMedium,
            WeightSemibold: g.WeightSemibold,
            CardPadding: g.CardPadding,
            ShadowResting: g.ShadowResting);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Shared zero-reflection helpers for Batch 6 Tables, Editors, Expand, and Content components.</summary>
internal static class ArcTablesContentShared
{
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
}

/// <summary>
/// Zero-reflection theme registry for Batch 6 Arc Design components:
/// Tables (9), Editors (4), Expand (5), and Content/Markdown (4) = 22 components.
/// </summary>
internal static class ArcTablesContentThemeRegistry
{
    /// <summary>Registers all 22 Batch 6 component style factories into <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Tables (9)
        coordinator.RegisterComponentType<ArcTableToken>(ArcTableStyles.StyleKey, ArcTableStyles.GenerateStyles);
        coordinator.RegisterComponentType<ArcTableToken>(ArcTreeTable.StyleKey, ArcTreeTable.GenerateStyles);
        coordinator.RegisterComponentType<ArcTableToken>(ArcTreeView.StyleKey, ArcTreeView.GenerateStyles);
        coordinator.RegisterComponentType<ArcTableToken>(ArcReorderableList.StyleKey, ArcReorderableList.GenerateStyles);
        coordinator.RegisterComponentType<ArcTableToken>(ArcFilterToolbar.StyleKey, ArcFilterToolbar.GenerateStyles);
        coordinator.RegisterComponentType<ArcTableToken>(ArcTextFilterBox.StyleKey, ArcTextFilterBox.GenerateStyles);
        coordinator.RegisterComponentType<ArcTableToken>(ArcNumberFilterBox.StyleKey, ArcNumberFilterBox.GenerateStyles);
        coordinator.RegisterComponentType<ArcTableToken>(ArcCodeBlock.StyleKey, ArcCodeBlock.GenerateStyles);
        coordinator.RegisterComponentType<ArcTableToken>(ArcJsonViewer.StyleKey, ArcJsonViewer.GenerateStyles);

        // Editors (4)
        coordinator.RegisterComponentType<ArcEditorToken>(ArcAvatarUpload.StyleKey, ArcAvatarUpload.GenerateStyles);
        coordinator.RegisterComponentType<ArcEditorToken>(ArcFileDropzone.StyleKey, ArcFileDropzone.GenerateStyles);
        coordinator.RegisterComponentType<ArcEditorToken>(ArcPropertyGrid.StyleKey, ArcPropertyGrid.GenerateStyles);
        coordinator.RegisterComponentType<ArcEditorToken>(ArcSignaturePad.StyleKey, ArcSignaturePad.GenerateStyles);

        // Expand (5)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcAccordion.StyleKey, ArcAccordion.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcExpandableCard.StyleKey, ArcExpandableCard.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcExpandableText.StyleKey, ArcExpandableText.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcResizablePanels.StyleKey, ArcResizablePanels.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcScrollArea.StyleKey, ArcScrollArea.GenerateStyles);

        // Content & Markdown (4)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcWindow.StyleKey, ArcWindow.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcMarkdown.StyleKey, ArcMarkdown.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcChatThread.StyleKey, ArcChatThread.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcChatComposer.StyleKey, ArcChatComposer.GenerateStyles);
    }

    /// <summary>Registers all 22 Batch 6 scoped stylesheets into <paramref name="arena"/>.</summary>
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
        var tableToken = ArcTableToken.FromGlobal(in global);
        var editorToken = ArcEditorToken.FromGlobal(in global);

        // Tables (9)
        RegisterTable(arena, in theme, cache, ArcTableStyles.StyleKey, in tableToken, patchHash, ArcTableStyles.GenerateStyles);
        RegisterTable(arena, in theme, cache, ArcTreeTable.StyleKey, in tableToken, patchHash, ArcTreeTable.GenerateStyles);
        RegisterTable(arena, in theme, cache, ArcTreeView.StyleKey, in tableToken, patchHash, ArcTreeView.GenerateStyles);
        RegisterTable(arena, in theme, cache, ArcReorderableList.StyleKey, in tableToken, patchHash, ArcReorderableList.GenerateStyles);
        RegisterTable(arena, in theme, cache, ArcFilterToolbar.StyleKey, in tableToken, patchHash, ArcFilterToolbar.GenerateStyles);
        RegisterTable(arena, in theme, cache, ArcTextFilterBox.StyleKey, in tableToken, patchHash, ArcTextFilterBox.GenerateStyles);
        RegisterTable(arena, in theme, cache, ArcNumberFilterBox.StyleKey, in tableToken, patchHash, ArcNumberFilterBox.GenerateStyles);
        RegisterTable(arena, in theme, cache, ArcCodeBlock.StyleKey, in tableToken, patchHash, ArcCodeBlock.GenerateStyles);
        RegisterTable(arena, in theme, cache, ArcJsonViewer.StyleKey, in tableToken, patchHash, ArcJsonViewer.GenerateStyles);

        // Editors (4)
        RegisterEditor(arena, in theme, cache, ArcAvatarUpload.StyleKey, in editorToken, patchHash, ArcAvatarUpload.GenerateStyles);
        RegisterEditor(arena, in theme, cache, ArcFileDropzone.StyleKey, in editorToken, patchHash, ArcFileDropzone.GenerateStyles);
        RegisterEditor(arena, in theme, cache, ArcPropertyGrid.StyleKey, in editorToken, patchHash, ArcPropertyGrid.GenerateStyles);
        RegisterEditor(arena, in theme, cache, ArcSignaturePad.StyleKey, in editorToken, patchHash, ArcSignaturePad.GenerateStyles);

        // Expand (5)
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcAccordion.StyleKey, in global, patchHash, ArcAccordion.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcExpandableCard.StyleKey, in global, patchHash, ArcExpandableCard.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcExpandableText.StyleKey, in global, patchHash, ArcExpandableText.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcResizablePanels.StyleKey, in global, patchHash, ArcResizablePanels.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcScrollArea.StyleKey, in global, patchHash, ArcScrollArea.GenerateStyles);

        // Content & Markdown (4)
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcWindow.StyleKey, in global, patchHash, ArcWindow.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcMarkdown.StyleKey, in global, patchHash, ArcMarkdown.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcChatThread.StyleKey, in global, patchHash, ArcChatThread.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcChatComposer.StyleKey, in global, patchHash, ArcChatComposer.GenerateStyles);
    }

    private static void RegisterTable(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcTableToken token,
        uint patchHash,
        TokenStyleFactory<ArcTableToken> factory)
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    private static void RegisterEditor(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcEditorToken token,
        uint patchHash,
        TokenStyleFactory<ArcEditorToken> factory)
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
