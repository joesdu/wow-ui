using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Unified zero-reflection registry covering all 70 Ant Design components and subcomponents
/// across General, Layout, Navigation, Data Entry, Data Display, Feedback, and Other categories.
/// </summary>
public static class AntdFullThemeRegistry
{
    private static readonly ConditionalWeakTable<NodeArena, List<Action<ResolvedTheme>>> ThemeListeners = [];

    /// <summary>
    /// Subscribes a vector-backed component in <paramref name="arena"/> to refresh theme-dependent
    /// colors whenever <see cref="ApplyFullTheme(NodeArena, NodeId, in ResolvedTheme, StyleSheetCache, ConfigProvider?)"/>
    /// or <see cref="RegisterAllStyleSheets"/> runs.
    /// </summary>
    internal static IDisposable SubscribeArenaTheme(NodeArena arena, Action<ResolvedTheme> onThemeApplied)
    {
        var list = ThemeListeners.GetValue(arena, static _ => [with(8)]);
        list.Add(onThemeApplied);
        return new ActionDisposable(() => list.Remove(onThemeApplied));
    }

    internal static void NotifyArenaThemeApplied(NodeArena arena, in ResolvedTheme theme)
    {
        if (!ThemeListeners.TryGetValue(arena, out var list) || list.Count == 0) return;
        var snapshot = list.ToArray();
        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i](theme);
        }
    }
    /// <summary>Registers all Ant Design component stylesheets into <paramref name="coordinator"/>.</summary>
    public static void RegisterAllComponents(ThemeSwitchCoordinator coordinator, ConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Existing M7 registries (25 foundation/form/data-display/feedback stylesheets)
        AntdThemeRegistry.RegisterFoundationComponents(coordinator, config);
        DataDisplayThemeRegistry.RegisterDataDisplayComponents(coordinator);
        FeedbackThemeRegistry.RegisterFeedbackComponents(coordinator);

        // General & Other
        coordinator.RegisterComponentType(AntIcon.StyleKey, AntIcon.GenerateStyles);
        coordinator.RegisterComponentType<FloatButtonToken>(AntFloatButton.StyleKey, AntFloatButton.GenerateStyles);
        coordinator.RegisterComponentType<FloatButtonToken>(AntFloatButtonGroup.StyleKey, AntFloatButtonGroup.GenerateStyles);
        coordinator.RegisterComponentType<FloatButtonToken>(AntBackTop.StyleKey, AntBackTop.GenerateStyles);
        coordinator.RegisterComponentType(AntAffix.StyleKey, AntAffix.GenerateStyles);
        coordinator.RegisterComponentType(AntConfigProvider.StyleKey, AntConfigProvider.GenerateStyles);
        coordinator.RegisterComponentType(AntApp.StyleKey, AntApp.GenerateStyles);
        coordinator.RegisterComponentType<TypographyToken>(AntLink.StyleKey, AntLink.GenerateStyles);
        coordinator.RegisterComponentType<SpaceToken>(AntSpaceCompact.StyleKey, AntSpaceCompact.GenerateStyles);

        // Layout
        coordinator.RegisterComponentType<LayoutToken>(AntLayout.StyleKey, AntLayout.GenerateStyles);
        coordinator.RegisterComponentType<LayoutToken>(AntLayoutHeader.StyleKey, AntLayoutHeader.GenerateStyles);
        coordinator.RegisterComponentType<LayoutToken>(AntLayoutSider.StyleKey, AntLayoutSider.GenerateStyles);
        coordinator.RegisterComponentType<LayoutToken>(AntLayoutContent.StyleKey, AntLayoutContent.GenerateStyles);
        coordinator.RegisterComponentType<LayoutToken>(AntLayoutFooter.StyleKey, AntLayoutFooter.GenerateStyles);
        coordinator.RegisterComponentType<SplitterToken>(AntSplitter.StyleKey, AntSplitter.GenerateStyles);
        coordinator.RegisterComponentType<SplitterToken>(AntSplitterPanel.StyleKey, AntSplitterPanel.GenerateStyles);
        coordinator.RegisterComponentType(AntMasonryStyles.StyleKey, AntMasonryStyles.GenerateStyles);
        coordinator.RegisterComponentType<WindowTitleBarToken>(AntWindowTitleBar.StyleKey, AntWindowTitleBar.GenerateStyles);

        // Navigation
        coordinator.RegisterComponentType<AnchorToken>(AntAnchor.StyleKey, AntAnchor.GenerateStyles);
        coordinator.RegisterComponentType<BreadcrumbToken>(AntBreadcrumb.StyleKey, AntBreadcrumb.GenerateStyles);
        coordinator.RegisterComponentType<DropdownToken>(AntDropdown.StyleKey, AntDropdown.GenerateStyles);
        coordinator.RegisterComponentType<DropdownToken>(AntDropdownButton.StyleKey, AntDropdownButton.GenerateStyles);
        coordinator.RegisterComponentType<MenuToken>(AntMenu.StyleKey, AntMenu.GenerateStyles);
        coordinator.RegisterComponentType<PaginationToken>(AntPagination.StyleKey, AntPagination.GenerateStyles);
        coordinator.RegisterComponentType<StepsToken>(AntSteps.StyleKey, AntSteps.GenerateStyles);

        // Feedback extended
        coordinator.RegisterComponentType<AlertToken>(AntAlert.StyleKey, AntAlert.GenerateStyles);
        coordinator.RegisterComponentType<DrawerToken>(AntDrawer.StyleKey, AntDrawer.GenerateStyles);
        coordinator.RegisterComponentType<PopconfirmToken>(AntPopconfirm.StyleKey, AntPopconfirm.GenerateStyles);
        coordinator.RegisterComponentType<ProgressToken>(AntProgress.StyleKey, AntProgress.GenerateStyles);
        coordinator.RegisterComponentType<ResultToken>(AntResult.StyleKey, AntResult.GenerateStyles);
        coordinator.RegisterComponentType<SkeletonToken>(AntSkeleton.StyleKey, AntSkeleton.GenerateStyles);
        coordinator.RegisterComponentType(AntWatermark.StyleKey, AntWatermark.GenerateStyles);

        // Data Display extended + subcomponents
        coordinator.RegisterComponentType<AvatarToken>(AntAvatar.StyleKey, AntAvatar.GenerateStyles);
        coordinator.RegisterComponentType<AvatarToken>(AntAvatarGroup.StyleKey, AntAvatarGroup.GenerateStyles);
        coordinator.RegisterComponentType(AntEmpty.StyleKey, AntEmpty.GenerateStyles);
        coordinator.RegisterComponentType<DescriptionsToken>(AntDescriptions.StyleKey, AntDescriptions.GenerateStyles);
        coordinator.RegisterComponentType<StatisticToken>(AntStatistic.StyleKey, AntStatistic.GenerateStyles);
        coordinator.RegisterComponentType<StatisticToken>(AntStatisticCountdown.StyleKey, AntStatisticCountdown.GenerateStyles);
        coordinator.RegisterComponentType<SegmentedToken>(AntSegmented.StyleKey, AntSegmented.GenerateStyles);
        coordinator.RegisterComponentType<TimelineToken>(AntTimeline.StyleKey, AntTimeline.GenerateStyles);
        coordinator.RegisterComponentType<CollapseToken>(AntCollapse.StyleKey, AntCollapse.GenerateStyles);
        coordinator.RegisterComponentType<CarouselToken>(AntCarousel.StyleKey, AntCarousel.GenerateStyles);
        coordinator.RegisterComponentType<QRCodeToken>(AntQRCode.StyleKey, AntQRCode.GenerateStyles);
        coordinator.RegisterComponentType<QRCodeToken>(AntBarcode.StyleKey, AntBarcode.GenerateStyles);
        coordinator.RegisterComponentType<ImageToken>(AntImage.StyleKey, AntImage.GenerateStyles);
        coordinator.RegisterComponentType<ImageToken>(AntImagePreviewGroup.StyleKey, AntImagePreviewGroup.GenerateStyles);
        coordinator.RegisterComponentType<CalendarToken>(AntCalendar.StyleKey, AntCalendar.GenerateStyles);
        coordinator.RegisterComponentType<TreeToken>(AntTree.StyleKey, AntTree.GenerateStyles);
        coordinator.RegisterComponentType<TreeToken>(AntDirectoryTree.StyleKey, AntDirectoryTree.GenerateStyles);
        coordinator.RegisterComponentType<TourToken>(AntTour.StyleKey, AntTour.GenerateStyles);
        coordinator.RegisterComponentType<BadgeToken>(AntBadgeRibbon.StyleKey, AntBadgeRibbon.GenerateStyles);
        coordinator.RegisterComponentType<CardToken>(AntCardMeta.StyleKey, AntCardMeta.GenerateStyles);
        coordinator.RegisterComponentType<CardToken>(AntCardGrid.StyleKey, AntCardGrid.GenerateStyles);

        // Data Entry extended + subcomponents
        coordinator.RegisterComponentType<RateToken>(AntRate.StyleKey, AntRate.GenerateStyles);
        coordinator.RegisterComponentType<SliderToken>(AntSlider.StyleKey, AntSlider.GenerateStyles);
        coordinator.RegisterComponentType<InputToken>(AntAutoComplete.StyleKey, AntAutoComplete.GenerateStyles);
        coordinator.RegisterComponentType<InputToken>(AntMentions.StyleKey, AntMentions.GenerateStyles);
        coordinator.RegisterComponentType<ColorPickerToken>(AntColorPicker.StyleKey, AntColorPicker.GenerateStyles);
        coordinator.RegisterComponentType<UploadToken>(AntUpload.StyleKey, AntUpload.GenerateStyles);
        coordinator.RegisterComponentType<UploadToken>(AntUploadDragger.StyleKey, AntUploadDragger.GenerateStyles);
        coordinator.RegisterComponentType<DatePickerToken>(AntTimePicker.StyleKey, AntTimePicker.GenerateStyles);
        coordinator.RegisterComponentType<DatePickerToken>(AntTimeRangePicker.StyleKey, AntTimeRangePicker.GenerateStyles);
        coordinator.RegisterComponentType<DatePickerToken>(AntDatePicker.StyleKey, AntDatePicker.GenerateStyles);
        coordinator.RegisterComponentType<DatePickerToken>(AntRangePicker.StyleKey, AntRangePicker.GenerateStyles);
        coordinator.RegisterComponentType<CascaderToken>(AntCascader.StyleKey, AntCascader.GenerateStyles);
        coordinator.RegisterComponentType<CascaderToken>(AntTreeSelect.StyleKey, AntTreeSelect.GenerateStyles);
        coordinator.RegisterComponentType<TransferToken>(AntTransfer.StyleKey, AntTransfer.GenerateStyles);
        coordinator.RegisterComponentType<InputToken>(AntTextArea.StyleKey, AntTextArea.GenerateStyles);
        coordinator.RegisterComponentType<InputToken>(AntInputPassword.StyleKey, AntInputPassword.GenerateStyles);
        coordinator.RegisterComponentType<InputToken>(AntInputSearch.StyleKey, AntInputSearch.GenerateStyles);
        coordinator.RegisterComponentType<InputToken>(AntInputOtp.StyleKey, AntInputOtp.GenerateStyles);
        coordinator.RegisterComponentType<InputToken>(AntBarcodeScannerInput.StyleKey, AntBarcodeScannerInput.GenerateStyles);
    }

    /// <summary>
    /// Registers all 70+ Ant Design component scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>
    /// and resolves styles across <paramref name="root"/> in a single zero-reflection pass.
    /// </summary>
    public static StyleChangeImpact ApplyFullTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        RegisterAllSheets(arena, in theme, cache, config);
        return StyleResolver.ResolveTree(arena, root);
    }

    /// <summary>Registers all 70+ Ant Design scoped stylesheets into <paramref name="arena"/> without resolving yet.</summary>
    public static void RegisterAllSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var patches = config?.ComponentOverrides ?? default;
        if (config is not null)
        {
            patches.Button = config.ButtonOverride;
        }

        // Existing M7 registries (25 foundation/form/data-display/feedback stylesheets)
        _ = AntdThemeRegistry.ApplyFoundationTheme(arena, NodeId.None, in theme, cache, in patches);
        _ = DataDisplayThemeRegistry.ApplyDataDisplayTheme(arena, NodeId.None, in theme, cache);
        _ = FeedbackThemeRegistry.ApplyFeedbackTheme(arena, NodeId.None, in theme, cache);

        var alias = theme.Alias;

        // General & Other
        RegisterAlias(arena, in theme, cache, AntIcon.StyleKey, in alias, AntIcon.GenerateStyles);
        RegisterToken<FloatButtonToken>(arena, in theme, cache, AntFloatButton.StyleKey, AntFloatButton.GenerateStyles);
        RegisterToken<FloatButtonToken>(arena, in theme, cache, AntFloatButtonGroup.StyleKey, AntFloatButtonGroup.GenerateStyles);
        RegisterToken<FloatButtonToken>(arena, in theme, cache, AntBackTop.StyleKey, AntBackTop.GenerateStyles);
        RegisterAlias(arena, in theme, cache, AntAffix.StyleKey, in alias, AntAffix.GenerateStyles);
        RegisterAlias(arena, in theme, cache, AntConfigProvider.StyleKey, in alias, AntConfigProvider.GenerateStyles);
        RegisterAlias(arena, in theme, cache, AntApp.StyleKey, in alias, AntApp.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntLink.StyleKey, TypographyToken.FromAlias(in alias, in patches.Typography), patches.Typography.GetHash(), AntLink.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntSpaceCompact.StyleKey, SpaceToken.FromAlias(in alias, in patches.Space), patches.Space.GetHash(), AntSpaceCompact.GenerateStyles);

        // Layout
        RegisterToken<LayoutToken>(arena, in theme, cache, AntLayout.StyleKey, AntLayout.GenerateStyles);
        RegisterToken<LayoutToken>(arena, in theme, cache, AntLayoutHeader.StyleKey, AntLayoutHeader.GenerateStyles);
        RegisterToken<LayoutToken>(arena, in theme, cache, AntLayoutSider.StyleKey, AntLayoutSider.GenerateStyles);
        RegisterToken<LayoutToken>(arena, in theme, cache, AntLayoutContent.StyleKey, AntLayoutContent.GenerateStyles);
        RegisterToken<LayoutToken>(arena, in theme, cache, AntLayoutFooter.StyleKey, AntLayoutFooter.GenerateStyles);
        RegisterToken<SplitterToken>(arena, in theme, cache, AntSplitter.StyleKey, AntSplitter.GenerateStyles);
        RegisterToken<SplitterToken>(arena, in theme, cache, AntSplitterPanel.StyleKey, AntSplitterPanel.GenerateStyles);
        RegisterAlias(arena, in theme, cache, AntMasonryStyles.StyleKey, in alias, AntMasonryStyles.GenerateStyles);
        RegisterToken<WindowTitleBarToken>(arena, in theme, cache, AntWindowTitleBar.StyleKey, AntWindowTitleBar.GenerateStyles);

        // Navigation
        RegisterToken<AnchorToken>(arena, in theme, cache, AntAnchor.StyleKey, AntAnchor.GenerateStyles);
        RegisterToken<BreadcrumbToken>(arena, in theme, cache, AntBreadcrumb.StyleKey, AntBreadcrumb.GenerateStyles);
        RegisterToken<DropdownToken>(arena, in theme, cache, AntDropdown.StyleKey, AntDropdown.GenerateStyles);
        RegisterToken<DropdownToken>(arena, in theme, cache, AntDropdownButton.StyleKey, AntDropdownButton.GenerateStyles);
        RegisterToken<MenuToken>(arena, in theme, cache, AntMenu.StyleKey, AntMenu.GenerateStyles);
        RegisterToken<PaginationToken>(arena, in theme, cache, AntPagination.StyleKey, AntPagination.GenerateStyles);
        RegisterToken<StepsToken>(arena, in theme, cache, AntSteps.StyleKey, AntSteps.GenerateStyles);

        // Feedback extended
        RegisterToken<AlertToken>(arena, in theme, cache, AntAlert.StyleKey, AntAlert.GenerateStyles);
        RegisterToken<DrawerToken>(arena, in theme, cache, AntDrawer.StyleKey, AntDrawer.GenerateStyles);
        RegisterToken<PopconfirmToken>(arena, in theme, cache, AntPopconfirm.StyleKey, AntPopconfirm.GenerateStyles);
        RegisterToken<ProgressToken>(arena, in theme, cache, AntProgress.StyleKey, AntProgress.GenerateStyles);
        RegisterToken<ResultToken>(arena, in theme, cache, AntResult.StyleKey, AntResult.GenerateStyles);
        RegisterToken<SkeletonToken>(arena, in theme, cache, AntSkeleton.StyleKey, AntSkeleton.GenerateStyles);
        RegisterAlias(arena, in theme, cache, AntWatermark.StyleKey, in alias, AntWatermark.GenerateStyles);

        // Data Display extended + subcomponents
        RegisterToken<AvatarToken>(arena, in theme, cache, AntAvatar.StyleKey, AntAvatar.GenerateStyles);
        RegisterToken<AvatarToken>(arena, in theme, cache, AntAvatarGroup.StyleKey, AntAvatarGroup.GenerateStyles);
        RegisterAlias(arena, in theme, cache, AntEmpty.StyleKey, in alias, AntEmpty.GenerateStyles);
        RegisterToken<DescriptionsToken>(arena, in theme, cache, AntDescriptions.StyleKey, AntDescriptions.GenerateStyles);
        RegisterToken<StatisticToken>(arena, in theme, cache, AntStatistic.StyleKey, AntStatistic.GenerateStyles);
        RegisterToken<StatisticToken>(arena, in theme, cache, AntStatisticCountdown.StyleKey, AntStatisticCountdown.GenerateStyles);
        RegisterToken<SegmentedToken>(arena, in theme, cache, AntSegmented.StyleKey, AntSegmented.GenerateStyles);
        RegisterToken<TimelineToken>(arena, in theme, cache, AntTimeline.StyleKey, AntTimeline.GenerateStyles);
        RegisterToken<CollapseToken>(arena, in theme, cache, AntCollapse.StyleKey, AntCollapse.GenerateStyles);
        RegisterToken<CarouselToken>(arena, in theme, cache, AntCarousel.StyleKey, AntCarousel.GenerateStyles);
        RegisterToken<QRCodeToken>(arena, in theme, cache, AntQRCode.StyleKey, AntQRCode.GenerateStyles);
        RegisterToken<QRCodeToken>(arena, in theme, cache, AntBarcode.StyleKey, AntBarcode.GenerateStyles);
        RegisterToken<ImageToken>(arena, in theme, cache, AntImage.StyleKey, AntImage.GenerateStyles);
        RegisterToken<ImageToken>(arena, in theme, cache, AntImagePreviewGroup.StyleKey, AntImagePreviewGroup.GenerateStyles);
        RegisterToken<CalendarToken>(arena, in theme, cache, AntCalendar.StyleKey, AntCalendar.GenerateStyles);
        RegisterToken<TreeToken>(arena, in theme, cache, AntTree.StyleKey, AntTree.GenerateStyles);
        RegisterToken<TreeToken>(arena, in theme, cache, AntDirectoryTree.StyleKey, AntDirectoryTree.GenerateStyles);
        RegisterToken<TourToken>(arena, in theme, cache, AntTour.StyleKey, AntTour.GenerateStyles);
        RegisterToken<BadgeToken>(arena, in theme, cache, AntBadgeRibbon.StyleKey, AntBadgeRibbon.GenerateStyles);
        RegisterToken<CardToken>(arena, in theme, cache, AntCardMeta.StyleKey, AntCardMeta.GenerateStyles);
        RegisterToken<CardToken>(arena, in theme, cache, AntCardGrid.StyleKey, AntCardGrid.GenerateStyles);

        // Data Entry extended + subcomponents
        var inputToken = InputToken.FromAlias(in alias, in patches.Input);
        var inputPatchHash = patches.Input.GetHash();
        RegisterToken<RateToken>(arena, in theme, cache, AntRate.StyleKey, AntRate.GenerateStyles);
        RegisterToken<SliderToken>(arena, in theme, cache, AntSlider.StyleKey, AntSlider.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntAutoComplete.StyleKey, in inputToken, inputPatchHash, AntAutoComplete.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntMentions.StyleKey, in inputToken, inputPatchHash, AntMentions.GenerateStyles);
        RegisterToken<ColorPickerToken>(arena, in theme, cache, AntColorPicker.StyleKey, AntColorPicker.GenerateStyles);
        RegisterToken<UploadToken>(arena, in theme, cache, AntUpload.StyleKey, AntUpload.GenerateStyles);
        RegisterToken<UploadToken>(arena, in theme, cache, AntUploadDragger.StyleKey, AntUploadDragger.GenerateStyles);
        RegisterToken<DatePickerToken>(arena, in theme, cache, AntTimePicker.StyleKey, AntTimePicker.GenerateStyles);
        RegisterToken<DatePickerToken>(arena, in theme, cache, AntTimeRangePicker.StyleKey, AntTimeRangePicker.GenerateStyles);
        RegisterToken<DatePickerToken>(arena, in theme, cache, AntDatePicker.StyleKey, AntDatePicker.GenerateStyles);
        RegisterToken<DatePickerToken>(arena, in theme, cache, AntRangePicker.StyleKey, AntRangePicker.GenerateStyles);
        RegisterToken<CascaderToken>(arena, in theme, cache, AntCascader.StyleKey, AntCascader.GenerateStyles);
        RegisterToken<CascaderToken>(arena, in theme, cache, AntTreeSelect.StyleKey, AntTreeSelect.GenerateStyles);
        RegisterToken<TransferToken>(arena, in theme, cache, AntTransfer.StyleKey, AntTransfer.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntTextArea.StyleKey, in inputToken, inputPatchHash, AntTextArea.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntInputPassword.StyleKey, in inputToken, inputPatchHash, AntInputPassword.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntInputSearch.StyleKey, in inputToken, inputPatchHash, AntInputSearch.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntInputOtp.StyleKey, in inputToken, inputPatchHash, AntInputOtp.GenerateStyles);
        RegisterToken(arena, in theme, cache, AntBarcodeScannerInput.StyleKey, in inputToken, inputPatchHash, AntBarcodeScannerInput.GenerateStyles);

        NotifyArenaThemeApplied(arena, in theme);
    }

    private static void RegisterToken<TToken>(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in TToken token,
        uint patchHash,
        TokenStyleFactory<TToken> factory)
        where TToken : struct
    {
        var handle = cache.GetOrCreate(in theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    private static void RegisterAlias(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in AliasToken alias,
        TokenStyleFactory<AliasToken> factory)
    {
        var handle = cache.GetOrCreate(in theme, key, in alias, 0u, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    private static void RegisterToken<TToken>(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        TokenStyleFactory<TToken> factory)
        where TToken : struct, IComponentToken<TToken>
    {
        var alias = theme.Alias;
        var token = TToken.FromAlias(in alias);
        var handle = cache.GetOrCreate(in theme, key, in token, 0u, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
