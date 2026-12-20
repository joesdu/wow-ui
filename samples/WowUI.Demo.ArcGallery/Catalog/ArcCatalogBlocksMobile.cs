using WowUI.ArcDesign;
using WowUI.Core;

namespace WowUI.Demo.ArcGallery;

public static partial class ArcComponentCatalog
{
    private static void AddBlocksAndMobileEntries(List<ArcCatalogEntry> list)
    {
        // ═══════════════════════════════════════════════════════════════════════
        // 16. BLOCKS & SCREENS (16)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcHeroSectionBlock", typeof(ArcHeroSectionBlock), ArcGalleryPage.Blocks, "Blocks",
            "Landing hero section with eyebrow, CTA buttons & KPIs.", true,
            ctx => new ArcHeroSectionBlock
            {
                Eyebrow = "WowUI.ArcDesign",
                Headline = "276 Native GPU Components",
                Subtitle = "AntD crisp corners, Compact density, floating chart hover tooltips & zero-reflection Native AOT.",
                PrimaryCta = "Explore Gallery",
                SecondaryCta = "View Benchmarks",
                OnPrimaryClick = () => ctx.LogInteraction("ArcHeroSectionBlock: Primary CTA"),
                OnSecondaryClick = () => ctx.LogInteraction("ArcHeroSectionBlock: Secondary CTA")
            }));

        list.Add(new("ArcPageHeaderBlock", typeof(ArcPageHeaderBlock), ArcGalleryPage.Blocks, "Blocks",
            "Page header with breadcrumb, title, subtitle & badge.", true,
            ctx => new ArcPageHeaderBlock
            {
                Title = "Design System Showcase",
                Subtitle = "All 276 components organized across 17 live categories.",
                BadgeText = "v1.0 AOT",
                BreadcrumbPath = "Home / ArcDesign / Blocks",
                Compact = ctx.IsCompact,
                OnBreadcrumbClick = b => ctx.LogInteraction($"ArcPageHeaderBlock crumb={b.Label}")
            }));

        list.Add(new("ArcKpiOverviewBlock", typeof(ArcKpiOverviewBlock), ArcGalleryPage.Blocks, "Blocks",
            "Multi-card KPI overview dashboard strip.", true,
            ctx => new ArcKpiOverviewBlock
            {
                Compact = ctx.IsCompact,
                OnSelectKpi = k => ctx.LogInteraction($"ArcKpiOverviewBlock -> {k.Label}")
            }));

        list.Add(new("ArcAnalyticsDashboardScreen", typeof(ArcAnalyticsDashboardScreen), ArcGalleryPage.Blocks, "Blocks",
            "Complete analytics screen with KPIs, Bar/Donut hover charts & feed.", true,
            ctx => new ArcAnalyticsDashboardScreen
            {
                Compact = ctx.IsCompact,
                OnRefresh = () => ctx.LogInteraction("ArcAnalyticsDashboardScreen refreshed")
            }));

        list.Add(new("ArcPricingTableBlock", typeof(ArcPricingTableBlock), ArcGalleryPage.Blocks, "Blocks",
            "Monthly/Annual pricing comparison cards with tier selection.", true,
            ctx => new ArcPricingTableBlock
            {
                IsAnnual = true,
                OnSelectTier = (tier, annual) => ctx.LogInteraction($"ArcPricingTableBlock tier={tier.Name} annual={annual}")
            }));

        list.Add(new("ArcBillingCheckoutBlock", typeof(ArcBillingCheckoutBlock), ArcGalleryPage.Blocks, "Blocks",
            "Subscription billing checkout card with cycle toggle.", false,
            ctx => new ArcBillingCheckoutBlock
            {
                Email = "alex@wowui.dev",
                OnCheckout = () => ctx.LogInteraction("ArcBillingCheckoutBlock checkout")
            }));

        list.Add(new("ArcSignInBlock", typeof(ArcSignInBlock), ArcGalleryPage.Blocks, "Blocks",
            "Sign-in authentication card with SSO & Remember Me.", false,
            ctx => new ArcSignInBlock
            {
                Email = "alex@wowui.dev",
                OnSignIn = (email, _, rem) => ctx.LogInteraction($"ArcSignInBlock email={email} rem={rem}"),
                OnForgotPassword = () => ctx.LogInteraction("ArcSignInBlock forgot password"),
                OnSsoClick = p => ctx.LogInteraction($"ArcSignInBlock SSO={p}")
            }));

        list.Add(new("ArcSignUpBlock", typeof(ArcSignUpBlock), ArcGalleryPage.Blocks, "Blocks",
            "Account registration card with password strength & terms.", false,
            ctx => new ArcSignUpBlock
            {
                OnSignUp = (name, email, _) => ctx.LogInteraction($"ArcSignUpBlock {name} <{email}>")
            }));

        list.Add(new("ArcAccountSettingsBlock", typeof(ArcAccountSettingsBlock), ArcGalleryPage.Blocks, "Blocks",
            "Profile preferences card with Save & Reset actions.", false,
            ctx => new ArcAccountSettingsBlock
            {
                OnSave = () => ctx.LogInteraction("ArcAccountSettingsBlock saved"),
                OnReset = () => ctx.LogInteraction("ArcAccountSettingsBlock reset")
            }));

        list.Add(new("ArcTeamMembersBlock", typeof(ArcTeamMembersBlock), ArcGalleryPage.Blocks, "Blocks",
            "Workspace team roster with invite input & member management.", true,
            ctx => new ArcTeamMembersBlock
            {
                Compact = ctx.IsCompact,
                OnInvite = email => ctx.LogInteraction($"ArcTeamMembersBlock invited {email}"),
                OnRemoveMember = m => ctx.LogInteraction($"ArcTeamMembersBlock removed {m.Name}")
            }));

        list.Add(new("ArcAppShellBlock", typeof(ArcAppShellBlock), ArcGalleryPage.Blocks, "Blocks",
            "Collapsible sidebar + header application chrome shell.", true,
            ctx => new ArcAppShellBlock
            {
                Compact = ctx.IsCompact,
                OnNavigate = key => ctx.LogInteraction($"ArcAppShellBlock nav={key}"),
                OnToggleSidebar = c => ctx.LogInteraction($"ArcAppShellBlock collapsed={c}")
            }));

        list.Add(new("ArcAiChatScreen", typeof(ArcAiChatScreen), ArcGalleryPage.Blocks, "Blocks",
            "Full AI chat workspace with sessions sidebar, thread & composer.", true,
            ctx => new ArcAiChatScreen
            {
                Compact = ctx.IsCompact,
                OnSelectConversation = id => ctx.LogInteraction($"ArcAiChatScreen conv={id}"),
                OnNewConversation = () => ctx.LogInteraction("ArcAiChatScreen new chat"),
                OnSendMessage = msg => ctx.LogInteraction($"ArcAiChatScreen sent '{msg}'")
            }));

        list.Add(new("ArcAgentWorkspaceScreen", typeof(ArcAgentWorkspaceScreen), ArcGalleryPage.Blocks, "Blocks",
            "Autonomous agent task queue & run control screen.", true,
            ctx => new ArcAgentWorkspaceScreen
            {
                Compact = ctx.IsCompact,
                OnSelectTask = id => ctx.LogInteraction($"ArcAgentWorkspaceScreen select={id}"),
                OnRunTask = id => ctx.LogInteraction($"ArcAgentWorkspaceScreen run={id}")
            }));

        list.Add(new("ArcModelComparisonBlock", typeof(ArcModelComparisonBlock), ArcGalleryPage.Blocks, "Blocks",
            "Side-by-side LLM output A/B arena with winner voting.", true,
            ctx => new ArcModelComparisonBlock
            {
                Prompt = "Explain WowUI's Native AOT architecture in one sentence.",
                LeftModel = "Model A",
                LeftResponse = "WowUI compiles .wowui templates via Roslyn source generators with zero reflection.",
                RightModel = "Model B",
                RightResponse = "It pairs fine-grained signals, pure C# layout, and Vulkan Impeller GPU rendering.",
                OnVote = w => ctx.LogInteraction($"ArcModelComparisonBlock vote={w}")
            }));

        list.Add(new("ArcProjectBoardScreen", typeof(ArcProjectBoardScreen), ArcGalleryPage.Blocks, "Blocks",
            "Kanban project board with clickable cards & column add.", true,
            ctx => new ArcProjectBoardScreen
            {
                Compact = ctx.IsCompact,
                OnCardClick = card => ctx.LogInteraction($"ArcProjectBoardScreen card='{card.Title}'"),
                OnAddCard = col => ctx.LogInteraction($"ArcProjectBoardScreen add in '{col}'")
            }));

        list.Add(new("ArcInboxSupportScreen", typeof(ArcInboxSupportScreen), ArcGalleryPage.Blocks, "Blocks",
            "Split-pane customer support inbox with filter tabs & reply.", true,
            ctx => new ArcInboxSupportScreen
            {
                OnSelectTicket = id => ctx.LogInteraction($"ArcInboxSupportScreen ticket={id}"),
                OnSendReply = (id, msg) => ctx.LogInteraction($"ArcInboxSupportScreen reply {id}: '{msg}'")
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 17. MOBILE SUITE (16) — TOUCH-FIRST 44px DEFAULT / 36px COMPACT
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcMobileNavbar", typeof(ArcMobileNavbar), ArcGalleryPage.Mobile, "Mobile",
            "Touch-first top app bar with back & trailing action.", false,
            ctx => new ArcMobileNavbar
            {
                Title = "Arc Mobile",
                Subtitle = "Touch-First",
                ShowBack = true,
                TrailingIcon = ArcIconName.Bell,
                OnBack = () => ctx.LogInteraction("ArcMobileNavbar Back"),
                OnTrailingClick = () => ctx.LogInteraction("ArcMobileNavbar Trailing")
            }));

        list.Add(new("ArcMobileTabbar", typeof(ArcMobileTabbar), ArcGalleryPage.Mobile, "Mobile",
            "Bottom navigation bar with active state & unread badges.", false,
            ctx => new ArcMobileTabbar
            {
                ActiveKey = "home",
                Items =
                [
                    new("home", "Home", ArcIconName.House),
                    new("explore", "Explore", ArcIconName.Search),
                    new("inbox", "Inbox", ArcIconName.Bell, BadgeCount: 3),
                    new("me", "Profile", ArcIconName.User)
                ],
                OnChange = k => ctx.LogInteraction($"ArcMobileTabbar -> {k}")
            }));

        list.Add(new("ArcMobilePage", typeof(ArcMobilePage), ArcGalleryPage.Mobile, "Mobile",
            "Safe-area aware mobile screen container.", false,
            _ =>
            {
                var mp = new ArcMobilePage { Title = "Mobile Page" };
                mp.SetSlot("default", TextSlot("44px default / 36px compact touch target ergonomics."));
                return mp;
            }));

        list.Add(new("ArcMobilePinInput", typeof(ArcMobilePinInput), ArcGalleryPage.Mobile, "Mobile",
            "6-digit OTP/PIN input (click a box & type digits).", false,
            ctx => new ArcMobilePinInput
            {
                Value = "4829",
                Length = 6,
                OnChange = v => ctx.LogInteraction($"ArcMobilePinInput -> '{v}'"),
                OnComplete = v => ctx.LogInteraction($"ArcMobilePinInput COMPLETE '{v}'")
            }));

        list.Add(new("ArcMobileSearchbar", typeof(ArcMobileSearchbar), ArcGalleryPage.Mobile, "Mobile",
            "Touch search bar with clear & Cancel blur button.", false,
            ctx => new ArcMobileSearchbar
            {
                Query = "ArcDesign",
                Placeholder = "Search mobile...",
                ShowCancel = true,
                OnSearch = q => ctx.LogInteraction($"ArcMobileSearchbar search='{q}'"),
                OnCancel = () => ctx.LogInteraction("ArcMobileSearchbar canceled")
            }));

        list.Add(new("ArcMobileNumberStepper", typeof(ArcMobileNumberStepper), ArcGalleryPage.Mobile, "Mobile",
            "Touch-sized +/- quantity stepper.", false,
            ctx => new ArcMobileNumberStepper
            {
                Value = 6,
                Min = 0,
                Max = 24,
                OnChange = v => ctx.LogInteraction($"ArcMobileNumberStepper -> {v}")
            }));

        list.Add(new("ArcMobileWheelPicker", typeof(ArcMobileWheelPicker), ArcGalleryPage.Mobile, "Mobile",
            "iOS-style vertical wheel picker (drag, scroll, click or step).", false,
            ctx => new ArcMobileWheelPicker
            {
                Title = "Corner Style",
                SelectedIndex = 0,
                Options = ["AntD (6px)", "Compact (4px)", "Square (0px)", "Original (14px)", "Custom"],
                OnChange = i => ctx.LogInteraction($"ArcMobileWheelPicker -> index {i}")
            }));

        list.Add(new("ArcMobileListGroup", typeof(ArcMobileListGroup), ArcGalleryPage.Mobile, "Mobile",
            "Inset grouped mobile settings section.", false,
            ctx =>
            {
                var grp = new ArcMobileListGroup { Header = "DISPLAY", Footer = "Applies immediately across all screens." };
                grp.SetSlot("default", ChildSlot(() => new ArcMobileListItem
                {
                    Title = "Compact Density",
                    Subtitle = "36px touch targets",
                    TrailingText = ctx.IsCompact ? "On" : "Off",
                    Icon = ArcIconName.SlidersHorizontal,
                    ShowChevron = true,
                    OnClick = () => ctx.LogInteraction("ArcMobileListGroup item clicked")
                }));
                return grp;
            }));

        list.Add(new("ArcMobileListItem", typeof(ArcMobileListItem), ArcGalleryPage.Mobile, "Mobile",
            "Standalone mobile list row with icon, trailing text & chevron.", false,
            ctx => new ArcMobileListItem
            {
                Title = "Vulkan GPU Renderer",
                Subtitle = "Avalonia.NImpeller",
                TrailingText = "Active",
                Icon = ArcIconName.Cpu,
                ShowChevron = true,
                OnClick = () => ctx.LogInteraction("ArcMobileListItem clicked")
            }));

        list.Add(new("ArcMobileSwipeableRow", typeof(ArcMobileSwipeableRow), ArcGalleryPage.Mobile, "Mobile",
            "Touch-swipeable row revealing Leading / Trailing actions.", false,
            ctx =>
            {
                var row = new ArcMobileSwipeableRow
                {
                    LeadingActionLabel = "Pin",
                    TrailingActionLabel = "Delete",
                    OnLeadingAction = () => ctx.LogInteraction("ArcMobileSwipeableRow Pin"),
                    OnTrailingAction = () => ctx.LogInteraction("ArcMobileSwipeableRow Delete")
                };
                row.SetSlot("default", TextSlot("Drag horizontally or press Left/Right arrows"));
                return row;
            }));

        list.Add(new("ArcMobilePullToRefresh", typeof(ArcMobilePullToRefresh), ArcGalleryPage.Mobile, "Mobile",
            "Pull-down-to-refresh gesture wrapper.", false,
            ctx =>
            {
                var ptr = new ArcMobilePullToRefresh
                {
                    OnRefresh = () => ctx.LogInteraction("ArcMobilePullToRefresh triggered!")
                };
                ptr.SetSlot("default", TextSlot("Drag downward 56px to trigger refresh"));
                return ptr;
            }));

        list.Add(new("ArcMobileToolbar", typeof(ArcMobileToolbar), ArcGalleryPage.Mobile, "Mobile",
            "Bottom action toolbar strip with icons.", false,
            ctx => new ArcMobileToolbar
            {
                Compact = ctx.IsCompact,
                Items =
                [
                    new("add", "New", ArcIconName.Plus),
                    new("share", "Share", ArcIconName.Share2),
                    new("fav", "Star", ArcIconName.Star),
                    new("more", "More", ArcIconName.Settings)
                ],
                OnItemClick = k => ctx.LogInteraction($"ArcMobileToolbar -> {k}")
            }));

        list.Add(new("ArcMobileBannerNotification", typeof(ArcMobileBannerNotification), ArcGalleryPage.Mobile, "Mobile",
            "In-app push notification banner with tap & dismiss.", false,
            ctx => new ArcMobileBannerNotification
            {
                Visible = true,
                Title = "Native AOT Verified",
                Message = "All 276 ArcDesign components built with 0 IL warnings.",
                Icon = ArcIconName.Check,
                Status = ArcStatus.Success,
                Timestamp = "Now",
                OnTap = () => ctx.LogInteraction("ArcMobileBannerNotification tapped"),
                OnDismiss = () => ctx.LogInteraction("ArcMobileBannerNotification dismissed")
            }));

        list.Add(new("ArcMobileActionSheet", typeof(ArcMobileActionSheet), ArcGalleryPage.Mobile, "Mobile",
            "Bottom mobile action sheet rendered via Portal.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                ArcMobileActionSheet? sheet = null;
                sheet = new ArcMobileActionSheet
                {
                    Open = false,
                    Title = "Share Component",
                    Description = "Choose a destination",
                    OverlayManager = ctx.Overlays,
                    Actions =
                    [
                        new("copy", "Copy Link", Icon: ArcIconName.Copy),
                        new("export", "Export PNG", Icon: ArcIconName.Download),
                        new("del", "Remove", Icon: ArcIconName.Trash2, Destructive: true)
                    ],
                    OnSelect = a =>
                    {
                        sheet!.Open = false;
                        host?.SetStatus($"Picked {a.Label}");
                        ctx.LogInteraction($"ArcMobileActionSheet -> {a.Label}");
                    },
                    OnCancel = () =>
                    {
                        sheet!.Open = false;
                        host?.SetStatus("Canceled");
                        ctx.LogInteraction("ArcMobileActionSheet canceled");
                    }
                };
                host = new ArcOverlayDemoHost("Open Action Sheet", "Mobile portal action sheet", sheet, () =>
                {
                    sheet.Open = true;
                    ctx.LogInteraction("ArcMobileActionSheet opened");
                });
                return host;
            }));

        list.Add(new("ArcMobileSheet", typeof(ArcMobileSheet), ArcGalleryPage.Mobile, "Mobile",
            "Mobile bottom modal sheet rendered via Portal.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                var sheet = new ArcMobileSheet
                {
                    Open = false,
                    Title = "Filters",
                    HeightPx = 280f,
                    OverlayManager = ctx.Overlays,
                    OnClose = () =>
                    {
                        host?.SetStatus("Closed");
                        ctx.LogInteraction("ArcMobileSheet closed");
                    }
                };
                sheet.SetSlot("default", TextSlot("Touch-friendly mobile bottom sheet with drag handle."));
                host = new ArcOverlayDemoHost("Open Mobile Sheet", "Mobile modal bottom sheet", sheet, () =>
                {
                    sheet.Open = true;
                    ctx.LogInteraction("ArcMobileSheet opened");
                });
                return host;
            }));

        list.Add(new("ArcMobileSideDrawer", typeof(ArcMobileSideDrawer), ArcGalleryPage.Mobile, "Mobile",
            "Mobile slide-in navigation side drawer via Portal.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                var drawer = new ArcMobileSideDrawer
                {
                    Open = false,
                    Title = "Mobile Menu",
                    WidthPx = 280f,
                    OverlayManager = ctx.Overlays,
                    OnClose = () =>
                    {
                        host?.SetStatus("Closed");
                        ctx.LogInteraction("ArcMobileSideDrawer closed");
                    }
                };
                drawer.SetSlot("default", TextSlot("Slide-in mobile navigation drawer mounted via Portal."));
                host = new ArcOverlayDemoHost("Open Side Drawer", "Mobile left/right side drawer", drawer, () =>
                {
                    drawer.Open = true;
                    ctx.LogInteraction("ArcMobileSideDrawer opened");
                });
                return host;
            }));
    }
}
