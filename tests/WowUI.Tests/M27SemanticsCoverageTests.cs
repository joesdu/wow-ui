using WowUI.AntDesign.Mobile;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M27-02 Part 4 regression tests verifying full M12-09 <see cref="SemanticsTree"/> accessibility
/// coverage across <see cref="WowUI.ArcDesign"/>, <see cref="WowUI.AntDesign.Mobile"/>,
/// <see cref="WowUI.AntDesign.X"/>, and <see cref="WowUI.AntDesign.Web3"/>.
/// </summary>
public sealed class M27SemanticsCoverageTests
{
    [Fact]
    public void ArcDesign_IconTabsDialogAndSwitch_ExposeCompleteSemantics()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "ArcRoot");
        var overlays = PortalOverlayManager.Create(arena, root);

        var decorativeIcon = new ArcIcon { Name = ArcIconName.Bell };
        decorativeIcon.Mount(arena, root);

        var labeledIcon = new ArcIcon { Name = ArcIconName.Bookmark, AriaLabel = "Bookmarks" };
        labeledIcon.Mount(arena, root);

        var interactiveIcon = new ArcIcon { Name = ArcIconName.Check, OnClick = static () => { } };
        interactiveIcon.Mount(arena, root);

        var tabs = new ArcTabs
        {
            Items =
            [
                new ArcTabItem("general", "General"),
                new ArcTabItem("security", "Security"),
                new ArcTabItem("disabled", "Disabled", Disabled: true)
            ],
            ActiveKey = "general"
        };
        tabs.Mount(arena, root);

        var dialog = new ArcDialog
        {
            Title = "Delete Workspace",
            Description = "All workspace items will be removed.",
            Open = true,
            OverlayManager = overlays
        };
        dialog.Mount(arena, root);

        var sw = new ArcSwitch
        {
            Label = "Dark Mode",
            Description = "Use dark surfaces",
            Checked = false
        };
        sw.Mount(arena, root);

        scheduler.FlushFrame();

        // Decorative ArcIcon hides itself from SemanticsSnapshot
        var decSem = SemanticsTree.ResolveNode(arena, decorativeIcon.RootNode);
        Assert.True(decSem.IsHidden);
        var rootSnapshot = SemanticsTree.BuildSnapshot(arena, root, "ArcRoot");
        Assert.DoesNotContain(rootSnapshot.Nodes, n => n.NodeId == decorativeIcon.RootNode);

        // Promoting decorative icon to interactive updates semantics reactively
        decorativeIcon.OnClick = static () => { };
        scheduler.FlushFrame();
        var promotedSem = SemanticsTree.ResolveNode(arena, decorativeIcon.RootNode);
        Assert.False(promotedSem.IsHidden);
        Assert.Equal(SemanticsRole.Button, promotedSem.Role);
        Assert.Equal("Bell", promotedSem.Name);
        Assert.True(promotedSem.IsFocusable);

        // Labeled icon exposes Group + AriaLabel
        var labeledSem = SemanticsTree.ResolveNode(arena, labeledIcon.RootNode);
        Assert.False(labeledSem.IsHidden);
        Assert.Equal(SemanticsRole.Group, labeledSem.Role);
        Assert.Equal("Bookmarks", labeledSem.Name);

        // Interactive icon exposes Button + fallback icon name
        var interactiveSem = SemanticsTree.ResolveNode(arena, interactiveIcon.RootNode);
        Assert.False(interactiveSem.IsHidden);
        Assert.Equal(SemanticsRole.Button, interactiveSem.Role);
        Assert.Equal("Check", interactiveSem.Name);
        Assert.True(interactiveSem.IsFocusable);

        // ArcTabs exposes Tab container + TabItem headers with reactive isChecked
        var tabsSnapshot = SemanticsTree.BuildSnapshot(arena, tabs.RootNode);
        Assert.Contains(tabsSnapshot.Nodes, n => n.Data.Role == SemanticsRole.Tab);
        Assert.Contains(tabsSnapshot.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "General" && n.Data.IsChecked == true);
        Assert.Contains(tabsSnapshot.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Security" && n.Data.IsChecked == false);
        Assert.Contains(tabsSnapshot.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Disabled" && !n.Data.IsEnabled);

        tabs.ActiveKey = "security";
        scheduler.FlushFrame();
        var tabsSnapshotAfter = SemanticsTree.BuildSnapshot(arena, tabs.RootNode);
        Assert.Contains(tabsSnapshotAfter.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "General" && n.Data.IsChecked == false);
        Assert.Contains(tabsSnapshotAfter.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Security" && n.Data.IsChecked == true);

        // ArcDialog exposes SemanticsRole.Dialog with title & description
        Assert.False(dialog.DialogNode.IsNone);
        var dialogSem = SemanticsTree.ResolveNode(arena, dialog.DialogNode);
        Assert.Equal(SemanticsRole.Dialog, dialogSem.Role);
        Assert.Equal("Delete Workspace", dialogSem.Name);
        Assert.Equal("All workspace items will be removed.", dialogSem.HelpText);

        // ArcSwitch exposes CheckBox + Switch helpText and toggles reactively
        var swSem = SemanticsTree.ResolveNode(arena, sw.RootNode);
        Assert.Equal(SemanticsRole.CheckBox, swSem.Role);
        Assert.Equal("Dark Mode", swSem.Name);
        Assert.Contains("Switch", swSem.HelpText ?? string.Empty, StringComparison.Ordinal);
        Assert.False(swSem.IsChecked);

        Assert.True(sw.Toggle());
        scheduler.FlushFrame();
        Assert.True(SemanticsTree.ResolveNode(arena, sw.RootNode).IsChecked);

        overlays.Dispose();
    }

    [Fact]
    public void AntDesignMobile_OverlaysTabsItemsHelpTextAndWaterMark_ExposeCompleteSemantics()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "MobileRoot");

        // Closed overlays must prune cleanly from SemanticsSnapshot and appear when Visible = true
        var modal = new AdmModal { Title = "Checkout", Content = "Confirm payment", Visible = false };
        modal.Mount(arena, root);

        var dialog = new AdmDialog { Title = "Remove Item", Content = "Cannot undo", Visible = false };
        dialog.Mount(arena, root);

        var actionSheet = new AdmActionSheet { Extra = "Share Options", Visible = false };
        actionSheet.Mount(arena, root);

        var popup = new AdmPopup { Visible = false };
        popup.Mount(arena, root);

        var mask = new AdmMask { Visible = false };
        mask.Mount(arena, root);

        var picker = new AdmPicker { Title = "Select City", Visible = false };
        picker.Mount(arena, root);

        var cascader = new AdmCascader { Title = "Select Region", Visible = false };
        cascader.Mount(arena, root);

        var calendarPicker = new AdmCalendarPicker { Title = "Select Date", Visible = false };
        calendarPicker.Mount(arena, root);

        var imageViewer = new AdmImageViewer { Images = ["https://example.com/a.png"], Visible = false };
        imageViewer.Mount(arena, root);

        // Tabs & Navigation items
        var tabs = new AdmTabs
        {
            Items = [new AdmTabPane("home", "Home"), new AdmTabPane("settings", "Settings")],
            ActiveKey = "home"
        };
        tabs.Mount(arena, root);

        var capsuleTabs = new AdmCapsuleTabs
        {
            Items = [new AdmTabPane("all", "All"), new AdmTabPane("unread", "Unread")],
            ActiveKey = "all"
        };
        capsuleTabs.Mount(arena, root);

        var jumboTabs = new AdmJumboTabs
        {
            Items = [new AdmTabPane("fruit", "Fruits", "Fresh"), new AdmTabPane("drink", "Drinks", "Cold")],
            ActiveKey = "fruit"
        };
        jumboTabs.Mount(arena, root);

        var tabBarItem = new AdmTabBarItem("inbox", "Inbox") { Active = true };
        tabBarItem.Mount(arena, root);

        var sideBarItem = new AdmSideBarItem("books", "Books") { Active = false };
        sideBarItem.Mount(arena, root);

        // SwiperItem
        var swiperItem = new AdmSwiperItem("banner-1");
        swiperItem.Mount(arena, root);

        // HelpText components + AriaHelpText override
        var noticeBar = new AdmNoticeBar { Content = "Scheduled maintenance", Extra = "02:00 UTC" };
        noticeBar.Mount(arena, root);

        var noticeOverride = new AdmNoticeBar
        {
            Content = "System notice",
            Extra = "Default extra",
            AriaHelpText = "Custom accessible help"
        };
        noticeOverride.Mount(arena, root);

        var errorBlock = new AdmErrorBlock
        {
            Status = AdmErrorBlockStatus.Disconnected,
            Title = "Offline",
            Description = "Check network settings"
        };
        errorBlock.Mount(arena, root);

        var result = new AdmResult
        {
            Status = AdmResultStatus.Success,
            Title = "Order Paid",
            Description = "Receipt sent by email"
        };
        result.Mount(arena, root);

        var resultOverride = new AdmResult
        {
            Status = AdmResultStatus.Info,
            Title = "Info Result",
            Description = "Default description",
            AriaHelpText = "Custom C# help text"
        };
        resultOverride.Mount(arena, root);

        var formItem = new AdmFormItem
        {
            Name = "email",
            Label = "Email",
            Help = "Use company email"
        };
        formItem.Mount(arena, root);

        var watermark = new AdmWaterMark { Content = "CONFIDENTIAL MOBILE", Rows = 2, Columns = 2 };
        watermark.Mount(arena, root);

        scheduler.FlushFrame();

        // All closed overlays are hidden and pruned from full snapshot
        var closedSnapshot = SemanticsTree.BuildSnapshot(arena, root, "MobileRoot");
        Assert.True(SemanticsTree.ResolveNode(arena, modal.RootNode).IsHidden);
        Assert.True(SemanticsTree.ResolveNode(arena, dialog.RootNode).IsHidden);
        Assert.True(SemanticsTree.ResolveNode(arena, actionSheet.RootNode).IsHidden);
        Assert.True(SemanticsTree.ResolveNode(arena, popup.RootNode).IsHidden);
        Assert.True(SemanticsTree.ResolveNode(arena, mask.RootNode).IsHidden);
        Assert.True(SemanticsTree.ResolveNode(arena, picker.RootNode).IsHidden);
        Assert.True(SemanticsTree.ResolveNode(arena, cascader.RootNode).IsHidden);
        Assert.True(SemanticsTree.ResolveNode(arena, calendarPicker.RootNode).IsHidden);
        Assert.True(SemanticsTree.ResolveNode(arena, imageViewer.RootNode).IsHidden);

        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == modal.RootNode);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == dialog.RootNode);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == actionSheet.RootNode);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == popup.RootNode);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == mask.RootNode);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == picker.RootNode);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == cascader.RootNode);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == calendarPicker.RootNode);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.NodeId == imageViewer.RootNode);

        // WaterMark text is pruned from snapshot
        Assert.True(SemanticsTree.ResolveNode(arena, watermark.RootNode).IsHidden);
        Assert.DoesNotContain(closedSnapshot.Nodes, n => n.Data.Name.Contains("CONFIDENTIAL MOBILE", StringComparison.Ordinal));

        // Opening Modal & Dialog exposes Dialog semantics in snapshot
        modal.Visible = true;
        dialog.Visible = true;
        scheduler.FlushFrame();

        var openSnapshot = SemanticsTree.BuildSnapshot(arena, root, "MobileRoot");
        var modalSem = SemanticsTree.ResolveNode(arena, modal.RootNode);
        Assert.False(modalSem.IsHidden);
        Assert.Equal(SemanticsRole.Dialog, modalSem.Role);
        Assert.Equal("Checkout", modalSem.Name);
        Assert.Equal("Confirm payment", modalSem.HelpText);
        Assert.Contains(openSnapshot.Nodes, n => n.NodeId == modal.RootNode && n.Data.Role == SemanticsRole.Dialog);

        var dialogSem = SemanticsTree.ResolveNode(arena, dialog.RootNode);
        Assert.False(dialogSem.IsHidden);
        Assert.Equal(SemanticsRole.Dialog, dialogSem.Role);
        Assert.Equal("Remove Item", dialogSem.Name);
        Assert.Equal("Cannot undo", dialogSem.HelpText);
        Assert.Contains(openSnapshot.Nodes, n => n.NodeId == dialog.RootNode && n.Data.Role == SemanticsRole.Dialog);

        // AdmTabs / AdmCapsuleTabs / AdmJumboTabs expose Tab + TabItem + reactive isChecked
        var admTabsSnap = SemanticsTree.BuildSnapshot(arena, tabs.RootNode);
        Assert.Contains(admTabsSnap.Nodes, n => n.Data.Role == SemanticsRole.Tab);
        Assert.Contains(admTabsSnap.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Home" && n.Data.IsChecked == true);
        Assert.Contains(admTabsSnap.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Settings" && n.Data.IsChecked == false);

        tabs.SelectTab("settings");
        scheduler.FlushFrame();
        var admTabsSnapAfter = SemanticsTree.BuildSnapshot(arena, tabs.RootNode);
        Assert.Contains(admTabsSnapAfter.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Home" && n.Data.IsChecked == false);
        Assert.Contains(admTabsSnapAfter.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Settings" && n.Data.IsChecked == true);

        var capsuleSnap = SemanticsTree.BuildSnapshot(arena, capsuleTabs.RootNode);
        Assert.Contains(capsuleSnap.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "All" && n.Data.IsChecked == true);
        Assert.Contains(capsuleSnap.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Unread" && n.Data.IsChecked == false);

        var jumboSnap = SemanticsTree.BuildSnapshot(arena, jumboTabs.RootNode);
        Assert.Contains(jumboSnap.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Fruits" && n.Data.HelpText == "Fresh" && n.Data.IsChecked == true);
        Assert.Contains(jumboSnap.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Drinks" && n.Data.HelpText == "Cold" && n.Data.IsChecked == false);

        // Standalone TabBarItem & SideBarItem checkedGetter
        var tabBarItemSem = SemanticsTree.ResolveNode(arena, tabBarItem.RootNode);
        Assert.Equal(SemanticsRole.TabItem, tabBarItemSem.Role);
        Assert.Equal("Inbox", tabBarItemSem.Name);
        Assert.True(tabBarItemSem.IsChecked);

        var sideBarItemSem = SemanticsTree.ResolveNode(arena, sideBarItem.RootNode);
        Assert.Equal(SemanticsRole.TabItem, sideBarItemSem.Role);
        Assert.Equal("Books", sideBarItemSem.Name);
        Assert.False(sideBarItemSem.IsChecked);
        sideBarItem.Active = true;
        scheduler.FlushFrame();
        Assert.True(SemanticsTree.ResolveNode(arena, sideBarItem.RootNode).IsChecked);

        // AdmSwiperItem Group + name
        var swiperSem = SemanticsTree.ResolveNode(arena, swiperItem.RootNode);
        Assert.Equal(SemanticsRole.Group, swiperSem.Role);
        Assert.Equal("banner-1", swiperSem.Name);

        // HelpText wiring across NoticeBar, ErrorBlock, Result, FormItem & AriaHelpText override
        var noticeSem = SemanticsTree.ResolveNode(arena, noticeBar.RootNode);
        Assert.Equal(SemanticsRole.Group, noticeSem.Role);
        Assert.Equal("Scheduled maintenance", noticeSem.Name);
        Assert.Equal("02:00 UTC", noticeSem.HelpText);
        Assert.False(noticeSem.IsHidden);
        noticeBar.Close();
        scheduler.FlushFrame();
        Assert.True(SemanticsTree.ResolveNode(arena, noticeBar.RootNode).IsHidden);

        Assert.Equal("Custom accessible help", SemanticsTree.ResolveNode(arena, noticeOverride.RootNode).HelpText);

        var errSem = SemanticsTree.ResolveNode(arena, errorBlock.RootNode);
        Assert.Equal("Offline", errSem.Name);
        Assert.Equal("Check network settings", errSem.HelpText);

        var resSem = SemanticsTree.ResolveNode(arena, result.RootNode);
        Assert.Equal("Order Paid", resSem.Name);
        Assert.Equal("Receipt sent by email", resSem.HelpText);
        Assert.Equal("Custom C# help text", SemanticsTree.ResolveNode(arena, resultOverride.RootNode).HelpText);

        var formSem = SemanticsTree.ResolveNode(arena, formItem.RootNode);
        Assert.Equal("Email", formSem.Name);
        Assert.Equal("Use company email", formSem.HelpText);
        formItem.Error = "Invalid email format";
        scheduler.FlushFrame();
        Assert.Equal("Invalid email format", SemanticsTree.ResolveNode(arena, formItem.RootNode).HelpText);
    }

    [Fact]
    public void AntDesignX_ActionsAndAllDeclarativeComponents_ExposeSemanticsAndReactiveAriaOverrides()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "XRoot");

        var actions = new XActions
        {
            Items = [new XActionItem("copy", "Copy"), new XActionItem("like", "Like")]
        };
        actions.Mount(arena, root);

        var attachments = new XAttachments
        {
            Items = [new XAttachmentItem("a1", "spec.pdf", 2048)],
            PlaceholderTitle = "Upload Context",
            PlaceholderDescription = "PDF or Markdown"
        };
        attachments.Mount(arena, root);

        var bubbleList = new XBubbleList
        {
            Items =
            [
                new XChatMessage("m1", XMessageRole.User, "Hello"),
                new XChatMessage("m2", XMessageRole.Assistant, "Hi there")
            ]
        };
        bubbleList.Mount(arena, root);

        var code = new XCodeHighlighter
        {
            Language = "csharp",
            Code = "var x = 1;\nvar y = 2;"
        };
        code.Mount(arena, root);

        var conversations = new XConversations
        {
            Items =
            [
                new XConversationItem("c1", "Design Review"),
                new XConversationItem("c2", "Bug Triage")
            ],
            DefaultActiveKey = "c1"
        };
        conversations.Mount(arena, root);

        var mermaid = new XMermaid
        {
            HeaderTitle = "Auth Flow",
            Content = "graph TD\nA[Client] --> B[Server]"
        };
        mermaid.Mount(arena, root);

        var prompts = new XPrompts
        {
            Title = "Quick Starts",
            Items = [new XPromptItem("p1", "Summarize"), new XPromptItem("p2", "Explain")]
        };
        prompts.Mount(arena, root);

        var sources = new XSources
        {
            Title = "References",
            Items = [new XSourceItem("s1", "WowUI Spec", "https://example.com")]
        };
        sources.Mount(arena, root);

        var suggestion = new XSuggestion
        {
            Items =
            [
                new XSuggestionItem("deploy", "Deploy Release"),
                new XSuggestionItem("docs", "Search Docs")
            ]
        };
        suggestion.Mount(arena, root);

        var thoughtChain = new XThoughtChain
        {
            Items =
            [
                new XThoughtChainItem("t1", "Analyze", Content: "Checking inputs", Status: XThoughtStatus.Success)
            ]
        };
        thoughtChain.Mount(arena, root);

        scheduler.FlushFrame();

        // XActions
        var actionsSem = SemanticsTree.ResolveNode(arena, actions.RootNode);
        Assert.Equal(SemanticsRole.Group, actionsSem.Role);
        Assert.Equal("Actions", actionsSem.Name);
        Assert.Equal("2", actionsSem.Value);

        // XAttachments
        var attSem = SemanticsTree.ResolveNode(arena, attachments.RootNode);
        Assert.Equal(SemanticsRole.List, attSem.Role);
        Assert.Equal("Upload Context", attSem.Name);
        Assert.Equal("1", attSem.Value);
        Assert.Equal("PDF or Markdown", attSem.HelpText);
        Assert.True(attSem.IsEnabled);
        attachments.Disabled = true;
        scheduler.FlushFrame();
        Assert.False(SemanticsTree.ResolveNode(arena, attachments.RootNode).IsEnabled);

        // XBubbleList
        var bubbleSem = SemanticsTree.ResolveNode(arena, bubbleList.RootNode);
        Assert.Equal(SemanticsRole.List, bubbleSem.Role);
        Assert.Equal("Messages", bubbleSem.Name);
        Assert.Equal("2", bubbleSem.Value);

        // XCodeHighlighter
        var codeSem = SemanticsTree.ResolveNode(arena, code.RootNode);
        Assert.Equal(SemanticsRole.Group, codeSem.Role);
        Assert.Equal("Code (csharp)", codeSem.Name);
        Assert.Equal("2", codeSem.Value);
        code.CopyCode();
        scheduler.FlushFrame();
        Assert.Equal("Copied", SemanticsTree.ResolveNode(arena, code.RootNode).HelpText);

        // XConversations
        var convSem = SemanticsTree.ResolveNode(arena, conversations.RootNode);
        Assert.Equal(SemanticsRole.List, convSem.Role);
        Assert.Equal("Conversations", convSem.Name);
        Assert.Equal("Design Review", convSem.Value);
        Assert.True(conversations.Select("c2"));
        scheduler.FlushFrame();
        Assert.Equal("Bug Triage", SemanticsTree.ResolveNode(arena, conversations.RootNode).Value);

        // XMermaid
        var mermaidSem = SemanticsTree.ResolveNode(arena, mermaid.RootNode);
        Assert.Equal(SemanticsRole.Group, mermaidSem.Role);
        Assert.Equal("Auth Flow", mermaidSem.Name);
        Assert.Equal("diagram", mermaidSem.Value);
        Assert.Contains("2 nodes", mermaidSem.HelpText ?? string.Empty, StringComparison.Ordinal);
        mermaid.ToggleViewMode();
        scheduler.FlushFrame();
        Assert.Equal("code", SemanticsTree.ResolveNode(arena, mermaid.RootNode).Value);

        // XPrompts
        var promptsSem = SemanticsTree.ResolveNode(arena, prompts.RootNode);
        Assert.Equal(SemanticsRole.List, promptsSem.Role);
        Assert.Equal("Quick Starts", promptsSem.Name);
        Assert.Equal("2", promptsSem.Value);

        // XSources
        var sourcesSem = SemanticsTree.ResolveNode(arena, sources.RootNode);
        Assert.Equal(SemanticsRole.List, sourcesSem.Role);
        Assert.Equal("References", sourcesSem.Name);
        Assert.Equal("1", sourcesSem.Value);
        sources.SelectSource("s1");
        scheduler.FlushFrame();
        var sourcesAfter = SemanticsTree.ResolveNode(arena, sources.RootNode);
        Assert.Equal("WowUI Spec", sourcesAfter.Value);
        Assert.Equal("Expanded", sourcesAfter.HelpText);

        // XSuggestion
        var suggSem = SemanticsTree.ResolveNode(arena, suggestion.RootNode);
        Assert.Equal(SemanticsRole.Group, suggSem.Role);
        Assert.Equal("Suggestions", suggSem.Name);
        Assert.True(suggestion.EvaluateInput("/dep"));
        scheduler.FlushFrame();
        var suggAfter = SemanticsTree.ResolveNode(arena, suggestion.RootNode);
        Assert.Equal("Deploy Release", suggAfter.Value);
        Assert.Equal("dep", suggAfter.HelpText);

        // XThoughtChain
        var tcSem = SemanticsTree.ResolveNode(arena, thoughtChain.RootNode);
        Assert.Equal(SemanticsRole.List, tcSem.Role);
        Assert.Equal("Thought Chain", tcSem.Name);
        Assert.Equal("1", tcSem.Value);
        _ = thoughtChain.ToggleExpanded("t1");
        scheduler.FlushFrame();
        Assert.Equal("1 expanded", SemanticsTree.ResolveNode(arena, thoughtChain.RootNode).HelpText);

        // Reactive Aria* overrides on XDeclarativeComponentBase
        prompts.AriaLabel = "Custom Prompts";
        prompts.AriaHelpText = "Starter commands";
        prompts.AriaRole = SemanticsRole.Group;
        scheduler.FlushFrame();

        var overriddenSem = SemanticsTree.ResolveNode(arena, prompts.RootNode);
        Assert.Equal(SemanticsRole.Group, overriddenSem.Role);
        Assert.Equal("Custom Prompts", overriddenSem.Name);
        Assert.Equal("Starter commands", overriddenSem.HelpText);

        prompts.AriaHidden = true;
        scheduler.FlushFrame();
        Assert.True(SemanticsTree.ResolveNode(arena, prompts.RootNode).IsHidden);
        var fullSnap = SemanticsTree.BuildSnapshot(arena, root, "XRoot");
        Assert.DoesNotContain(fullSnap.Nodes, n => n.NodeId == prompts.RootNode);
    }

    [Fact]
    public void AntDesignWeb3_AllTwelveComponents_ExposeSemanticsAndReactiveUpdates()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Web3Root");

        const string sampleAddress = "0x1234567890abcdef1234567890abcdef12345678";
        var ethBalance = Web3Balance.FromDecimal(2.5m, 18, "ETH", 3200m);

        var modal = new Web3ConnectModal
        {
            Title = "Choose Wallet",
            Open = false,
            SelectedWallet = Web3Wallets.MetaMask
        };
        modal.Mount(arena, root);

        var web3Context = new Web3Context(initialChain: Web3Chains.Ethereum, scheduler: scheduler);
        var connector = new Web3Connector { ExplicitWeb3Context = web3Context };
        connector.Mount(arena, root);

        var cryptoInput = new Web3CryptoInput
        {
            Label = "Pay Amount",
            SelectedToken = Web3Tokens.ETH,
            Value = "1.5"
        };
        cryptoInput.Mount(arena, root);

        var payPanel = new Web3PayPanel
        {
            Amount = 42.5m,
            SelectedToken = Web3Tokens.USDC,
            SelectedChain = Web3Chains.Polygon,
            RecipientAddress = sampleAddress
        };
        payPanel.Mount(arena, root);

        var swap = new Web3Swap
        {
            FromToken = Web3Tokens.ETH,
            ToToken = Web3Tokens.USDC,
            FromAmount = "1"
        };
        swap.Mount(arena, root);

        var tokenSelect = new Web3TokenSelect
        {
            Placeholder = "Pick Asset",
            Tokens = Web3Tokens.All
        };
        tokenSelect.Mount(arena, root);

        var connectButton = new Web3ConnectButton
        {
            Chain = Web3Chains.Ethereum
        };
        connectButton.Mount(arena, root);

        var address = new Web3Address
        {
            Address = sampleAddress,
            Copyable = true
        };
        address.Mount(arena, root);

        var browserLink = new Web3BrowserLink
        {
            Address = sampleAddress,
            Chain = Web3Chains.Ethereum,
            Name = "Treasury"
        };
        browserLink.Mount(arena, root);

        var cryptoPrice = new Web3CryptoPrice
        {
            Balance = ethBalance,
            ShowFiat = true
        };
        cryptoPrice.Mount(arena, root);

        var nftCard = new Web3NftCard
        {
            Name = "Cyber Ape",
            CollectionName = "Apes",
            TokenId = "42",
            Description = "Rare edition",
            Price = Web3Balance.FromDecimal(1.2m, 18, "ETH")
        };
        nftCard.Mount(arena, root);

        var nftImage = new Web3NftImage
        {
            Name = "Cosmic Cat",
            ImageUrl = "https://example.com/nft.png"
        };
        nftImage.Mount(arena, root);

        scheduler.FlushFrame();

        // 1. Web3ConnectModal: hidden when closed, Dialog when open + error helpText
        Assert.True(SemanticsTree.ResolveNode(arena, modal.RootNode).IsHidden);
        var closedSnap = SemanticsTree.BuildSnapshot(arena, root, "Web3Root");
        Assert.DoesNotContain(closedSnap.Nodes, n => n.NodeId == modal.RootNode);

        modal.Open = true;
        modal.SetError("User rejected request");
        scheduler.FlushFrame();

        var modalSem = SemanticsTree.ResolveNode(arena, modal.RootNode);
        Assert.False(modalSem.IsHidden);
        Assert.Equal(SemanticsRole.Dialog, modalSem.Role);
        Assert.Equal("Choose Wallet", modalSem.Name);
        Assert.Equal("MetaMask", modalSem.Value);
        Assert.Equal("User rejected request", modalSem.HelpText);
        var openSnap = SemanticsTree.BuildSnapshot(arena, root, "Web3Root");
        Assert.Contains(openSnap.Nodes, n => n.NodeId == modal.RootNode && n.Data.Role == SemanticsRole.Dialog);

        // 2. Web3Connector: Group + reactive account & chain summary
        var connSem = SemanticsTree.ResolveNode(arena, connector.RootNode);
        Assert.Equal(SemanticsRole.Group, connSem.Role);
        Assert.Contains("Disconnected", connSem.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("Ethereum", connSem.Value ?? string.Empty, StringComparison.Ordinal);

        web3Context.Account.Value = new Web3Account(sampleAddress, "alice.eth", Status: Web3AccountStatus.Connected);
        web3Context.Chain.Value = Web3Chains.Arbitrum;
        scheduler.FlushFrame();
        var connAfter = SemanticsTree.ResolveNode(arena, connector.RootNode);
        Assert.Contains("alice.eth", connAfter.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("Arbitrum", connAfter.Value ?? string.Empty, StringComparison.Ordinal);

        // 3. Web3CryptoInput: root Group + AmountInputNode TextBox
        var ciRootSem = SemanticsTree.ResolveNode(arena, cryptoInput.RootNode);
        Assert.Equal(SemanticsRole.Group, ciRootSem.Role);
        Assert.Equal("Pay Amount", ciRootSem.Name);
        Assert.Equal("1.5 ETH", ciRootSem.Value);
        Assert.True(ciRootSem.IsEnabled);

        Assert.False(cryptoInput.AmountInputNode.IsNone);
        var ciInputSem = SemanticsTree.ResolveNode(arena, cryptoInput.AmountInputNode);
        Assert.Equal(SemanticsRole.TextBox, ciInputSem.Role);
        Assert.Equal("Pay Amount", ciInputSem.Name);
        Assert.Equal("1.5", ciInputSem.Value);
        Assert.True(ciInputSem.IsEnabled);
        Assert.True(ciInputSem.IsFocusable);

        cryptoInput.SetAmount("2.25");
        cryptoInput.Disabled = true;
        scheduler.FlushFrame();
        var ciInputAfter = SemanticsTree.ResolveNode(arena, cryptoInput.AmountInputNode);
        Assert.Equal("2.25", ciInputAfter.Value);
        Assert.False(ciInputAfter.IsEnabled);
        Assert.False(ciInputAfter.IsFocusable);

        // 4. Web3PayPanel: Group + summary, amount, status
        var paySem = SemanticsTree.ResolveNode(arena, payPanel.RootNode);
        Assert.Equal(SemanticsRole.Group, paySem.Role);
        Assert.Contains("USDC", paySem.Name, StringComparison.Ordinal);
        Assert.Contains("42.5 USDC", paySem.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("Polygon", paySem.Value ?? string.Empty, StringComparison.Ordinal);

        payPanel.Status = Web3PaymentStatus.Confirmed;
        scheduler.FlushFrame();
        Assert.Contains("Confirmed", SemanticsTree.ResolveNode(arena, payPanel.RootNode).Value ?? string.Empty, StringComparison.Ordinal);

        // 5. Web3Swap: Group + pair & amounts + reactive flip
        var swapSem = SemanticsTree.ResolveNode(arena, swap.RootNode);
        Assert.Equal(SemanticsRole.Group, swapSem.Role);
        Assert.Contains("ETH -> USDC", swapSem.Name, StringComparison.Ordinal);
        Assert.Contains("1 ETH", swapSem.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.True(swapSem.IsEnabled);

        swap.FlipTokens();
        scheduler.FlushFrame();
        Assert.Contains("USDC -> ETH", SemanticsTree.ResolveNode(arena, swap.RootNode).Name, StringComparison.Ordinal);

        // 6. Web3TokenSelect: Button + selected token + disabled state
        var tsSem = SemanticsTree.ResolveNode(arena, tokenSelect.RootNode);
        Assert.Equal(SemanticsRole.Button, tsSem.Role);
        Assert.Equal("Pick Asset", tsSem.Name);
        Assert.Null(tsSem.Value);
        Assert.True(tsSem.IsEnabled);

        tokenSelect.SelectToken(Web3Tokens.USDC);
        scheduler.FlushFrame();
        Assert.Equal("USDC", SemanticsTree.ResolveNode(arena, tokenSelect.RootNode).Value);

        tokenSelect.Disabled = true;
        scheduler.FlushFrame();
        Assert.False(SemanticsTree.ResolveNode(arena, tokenSelect.RootNode).IsEnabled);

        // 7. Web3ConnectButton: disconnected -> connected -> connecting
        var cbSem = SemanticsTree.ResolveNode(arena, connectButton.RootNode);
        Assert.Equal(SemanticsRole.Button, cbSem.Role);
        Assert.Equal("Connect Wallet", cbSem.Name);
        Assert.Equal("disconnected", cbSem.Value);

        connectButton.Account = new Web3Account(sampleAddress, "vitalik.eth", Status: Web3AccountStatus.Connected);
        connectButton.Balance = ethBalance;
        scheduler.FlushFrame();
        var cbConnected = SemanticsTree.ResolveNode(arena, connectButton.RootNode);
        Assert.Equal(SemanticsRole.Group, cbConnected.Role);
        Assert.Equal("vitalik.eth", cbConnected.Name);
        Assert.Equal("2.5 ETH", cbConnected.Value);
        Assert.Equal("Ethereum", cbConnected.HelpText);

        connectButton.Connecting = true;
        scheduler.FlushFrame();
        var cbConnecting = SemanticsTree.ResolveNode(arena, connectButton.RootNode);
        Assert.Equal(SemanticsRole.Button, cbConnecting.Role);
        Assert.False(cbConnecting.IsEnabled);

        // 8. Web3Address
        var addrSem = SemanticsTree.ResolveNode(arena, address.RootNode);
        Assert.Equal(SemanticsRole.Group, addrSem.Role);
        Assert.Equal(sampleAddress, addrSem.Value);
        Assert.True(address.CopyAddress());
        scheduler.FlushFrame();
        Assert.Equal("Copied", SemanticsTree.ResolveNode(arena, address.RootNode).HelpText);

        // 9. Web3BrowserLink
        var linkSem = SemanticsTree.ResolveNode(arena, browserLink.RootNode);
        Assert.Equal(SemanticsRole.Button, linkSem.Role);
        Assert.Equal("Treasury", linkSem.Name);
        Assert.Contains("etherscan.io", linkSem.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.True(linkSem.IsEnabled);

        // 10. Web3CryptoPrice
        var priceSem = SemanticsTree.ResolveNode(arena, cryptoPrice.RootNode);
        Assert.Equal(SemanticsRole.Group, priceSem.Role);
        Assert.Equal("2.5 ETH", priceSem.Name);
        Assert.Equal("$8,000.00", priceSem.Value);

        // 11. Web3NftCard
        var cardSem = SemanticsTree.ResolveNode(arena, nftCard.RootNode);
        Assert.Equal(SemanticsRole.Group, cardSem.Role);
        Assert.Equal("Cyber Ape", cardSem.Name);
        Assert.Equal("1.2 ETH", cardSem.Value);
        Assert.Equal("Rare edition", cardSem.HelpText);

        // 12. Web3NftImage
        var imgSem = SemanticsTree.ResolveNode(arena, nftImage.RootNode);
        Assert.Equal(SemanticsRole.Group, imgSem.Role);
        Assert.Equal("Cosmic Cat", imgSem.Name);
        Assert.Equal("ready", imgSem.Value);
        nftImage.SimulateLoadError();
        scheduler.FlushFrame();
        Assert.Equal("error", SemanticsTree.ResolveNode(arena, nftImage.RootNode).Value);

        // Reactive Aria* overrides on Web3DeclarativeComponentBase
        swap.AriaLabel = "DEX Trade Card";
        swap.AriaHelpText = "Live liquidity quote";
        swap.AriaHidden = true;
        scheduler.FlushFrame();
        var swapOverridden = SemanticsTree.ResolveNode(arena, swap.RootNode);
        Assert.Equal("DEX Trade Card", swapOverridden.Name);
        Assert.Equal("Live liquidity quote", swapOverridden.HelpText);
        Assert.True(swapOverridden.IsHidden);
        Assert.DoesNotContain(SemanticsTree.BuildSnapshot(arena, root, "Web3Root").Nodes, n => n.NodeId == swap.RootNode);
    }
}
