using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Unified zero-reflection registry covering all 70 Ant Design components and subcomponents
/// across General, Layout, Navigation, Data Entry, Data Display, Feedback, and Other categories.
/// </summary>
public static class AntdFullThemeRegistry
{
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
    }
}
