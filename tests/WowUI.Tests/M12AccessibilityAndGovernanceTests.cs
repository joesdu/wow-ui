using System.Text.RegularExpressions;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M12-09 regression tests verifying AntDesign SemanticsTree accessibility wiring
/// (including AntWatermark screen-reader hiding and password masking) and project/doc count governance.
/// </summary>
public sealed class M12AccessibilityAndGovernanceTests
{
    [Fact]
    public void AntWatermark_HidesDecorativeOverlayFromSemanticsSnapshot_WhilePreservingSlotContent()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var watermark = new AntWatermark
        {
            Content = "CONFIDENTIAL",
            Rows = 3,
            Columns = 3,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag disposables) =>
            {
                ctx.MountChild(new AntButton { Text = "Download Report" }, parent, ref disposables, before);
            }
        };
        watermark.Mount(arena, root);
        scheduler.FlushFrame();

        var snapshot = SemanticsTree.BuildSnapshot(arena, root, "WatermarkTest");
        Assert.DoesNotContain(snapshot.Nodes, n => n.Data.Name.Contains("CONFIDENTIAL", StringComparison.Ordinal));
        Assert.Contains(snapshot.Nodes, n => n.Data.Role == SemanticsRole.Button && n.Data.Name == "Download Report");

        watermark.Unmount(arena);
    }

    [Fact]
    public void AntFormControls_ExposeSemanticsRolesNamesValuesAndCheckedStates()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var overlays = PortalOverlayManager.Create(arena, root);

        var checkbox = new AntCheckbox { Label = "Remember me", Checked = false };
        checkbox.Mount(arena, root);

        var radio = new AntRadio { Label = "Express shipping", Checked = true };
        radio.Mount(arena, root);

        var sw = new AntSwitch { CheckedText = "ON", UncheckedText = "OFF", Checked = false };
        sw.Mount(arena, root);

        var input = new AntInput { Placeholder = "Username", Value = "alice" };
        input.Mount(arena, root);

        var pwd = new AntInputPassword { Placeholder = "Secret", DefaultValue = "s3cr3t!" };
        pwd.Mount(arena, root);

        var otp = new AntInputOtp { Length = 4, DefaultValue = "1234", Mask = true };
        otp.Mount(arena, root);

        var select = new AntSelect<string>
        {
            Placeholder = "Region",
            OverlayManager = overlays,
            Options = [new AntSelectOption<string>("us", "United States"), new AntSelectOption<string>("jp", "Japan")]
        };
        select.Mount(arena, root);

        var slider = new AntSlider { Min = 0f, Max = 100f, DefaultValue = 40f, AriaLabel = "Volume" };
        slider.Mount(arena, root);

        var rate = new AntRate { Count = 5, AllowHalf = true, DefaultValue = 3.5f, AriaLabel = "Score" };
        rate.Mount(arena, root);

        var hiddenCard = new AntAlert { Message = "Hidden Note", AriaHidden = true };
        hiddenCard.Mount(arena, root);

        scheduler.FlushFrame();

        // Checkbox state updates
        var cbSem = SemanticsTree.ResolveNode(arena, checkbox.RootNode);
        Assert.Equal(SemanticsRole.CheckBox, cbSem.Role);
        Assert.Equal("Remember me", cbSem.Name);
        Assert.False(cbSem.IsChecked);
        checkbox.Toggle();
        Assert.True(SemanticsTree.ResolveNode(arena, checkbox.RootNode).IsChecked);

        // Radio state
        var radioSem = SemanticsTree.ResolveNode(arena, radio.RootNode);
        Assert.Equal(SemanticsRole.RadioButton, radioSem.Role);
        Assert.Equal("Express shipping", radioSem.Name);
        Assert.True(radioSem.IsChecked);

        // Switch state updates
        var swSem = SemanticsTree.ResolveNode(arena, sw.RootNode);
        Assert.Equal(SemanticsRole.CheckBox, swSem.Role);
        Assert.Equal("Switch", swSem.HelpText);
        Assert.False(swSem.IsChecked);
        sw.Toggle();
        Assert.True(SemanticsTree.ResolveNode(arena, sw.RootNode).IsChecked);

        // Input TextBox
        var inputSem = SemanticsTree.ResolveNode(arena, input.InputNode);
        Assert.Equal(SemanticsRole.TextBox, inputSem.Role);
        Assert.Equal("Username", inputSem.Name);
        Assert.Equal("alice", inputSem.Value);

        // Password must mask accessible value when hidden and reveal only when toggled visible
        var pwdSnapshotHidden = SemanticsTree.BuildSnapshot(arena, pwd.RootNode);
        var pwdNodeHidden = Assert.Single(pwdSnapshotHidden.Nodes, n => n.Data.Role == SemanticsRole.TextBox);
        Assert.Equal("Secret", pwdNodeHidden.Data.Name);
        Assert.Equal("•••••••", pwdNodeHidden.Data.Value);
        pwd.ToggleVisibility();
        scheduler.FlushFrame();
        var pwdSnapshotVisible = SemanticsTree.BuildSnapshot(arena, pwd.RootNode);
        var pwdNodeVisible = Assert.Single(pwdSnapshotVisible.Nodes, n => n.Data.Role == SemanticsRole.TextBox);
        Assert.Equal("s3cr3t!", pwdNodeVisible.Data.Value);

        // OTP masked value
        var otpSem = SemanticsTree.ResolveNode(arena, otp.RootNode);
        Assert.Equal(SemanticsRole.Group, otpSem.Role);
        Assert.Equal("••••", otpSem.Value);

        // Select trigger + option list items
        var selSem = SemanticsTree.ResolveNode(arena, select.RootNode);
        Assert.Equal(SemanticsRole.Button, selSem.Role);
        Assert.Equal("Region", selSem.Name);
        Assert.True(select.OpenDropdown());
        Assert.True(select.SelectOption(1));
        Assert.Equal("Japan", SemanticsTree.ResolveNode(arena, select.RootNode).Value);

        // Slider & Rate with custom AriaLabel
        var sliderSem = SemanticsTree.ResolveNode(arena, slider.RootNode);
        Assert.Equal(SemanticsRole.Group, sliderSem.Role);
        Assert.Equal("Volume", sliderSem.Name);
        Assert.Equal("40", sliderSem.Value);

        var rateSem = SemanticsTree.ResolveNode(arena, rate.RootNode);
        Assert.Equal(SemanticsRole.Group, rateSem.Role);
        Assert.Equal("Score", rateSem.Name);
        Assert.Equal("3.5/5", rateSem.Value);

        // AriaHidden prunes subtree from full snapshot
        var fullSnapshot = SemanticsTree.BuildSnapshot(arena, root, "FormTest");
        Assert.DoesNotContain(fullSnapshot.Nodes, n => n.Data.Name == "Hidden Note");

        overlays.Dispose();
    }

    [Fact]
    public void AntOverlaysTabsAndFeedback_ExposeDialogTabListAndProgressSemantics()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var overlays = PortalOverlayManager.Create(arena, root);

        var modal = new AntModal { Title = "Delete Confirmation", Open = true, OverlayManager = overlays };
        modal.Mount(arena, root);

        var drawer = new AntDrawer { Title = "Inspector Settings", Open = true, OverlayManager = overlays };
        drawer.Mount(arena, root);

        var tabs = new AntTabs
        {
            Items =
            [
                new AntTabItem { Key = "a", Label = "General" },
                new AntTabItem { Key = "b", Label = "Security" }
            ],
            ActiveKey = "a"
        };
        tabs.Mount(arena, root);

        var alert = new AntAlert { Message = "System Maintenance", Description = "Scheduled at 02:00 UTC" };
        alert.Mount(arena, root);

        var progress = new AntProgress { Percent = 75f, AriaLabel = "Upload Progress" };
        progress.Mount(arena, root);

        var menu = new AntMenu { Items = [new AntMenuItem("home", "Home")] };
        menu.Mount(arena, root);

        var tree = new AntTree { TreeData = [new AntTreeNode("n1", "Root")] };
        tree.Mount(arena, root);

        var pagination = new AntPagination { Total = 50, PageSize = 10, DefaultCurrent = 2 };
        pagination.Mount(arena, root);

        scheduler.FlushFrame();

        // Modal & Drawer expose SemanticsRole.Dialog
        Assert.False(modal.DialogNode.IsNone);
        var modalSem = SemanticsTree.ResolveNode(arena, modal.DialogNode);
        Assert.Equal(SemanticsRole.Dialog, modalSem.Role);
        Assert.Equal("Delete Confirmation", modalSem.Name);

        var overlaySnapshot = SemanticsTree.BuildSnapshot(arena, overlays.OverlayLayerRoot, "Overlays");
        Assert.Contains(overlaySnapshot.Nodes, n => n.Data.Role == SemanticsRole.Dialog && n.Data.Name == "Inspector Settings");

        // Tabs expose Tab container and TabItem selection state
        var tabsSnapshot = SemanticsTree.BuildSnapshot(arena, tabs.RootNode);
        Assert.Contains(tabsSnapshot.Nodes, n => n.Data.Role == SemanticsRole.Tab);
        Assert.Contains(tabsSnapshot.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "General" && n.Data.IsChecked == true);
        Assert.Contains(tabsSnapshot.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Security" && n.Data.IsChecked == false);

        tabs.ActiveKey = "b";
        scheduler.FlushFrame();
        var tabsSnapshotAfter = SemanticsTree.BuildSnapshot(arena, tabs.RootNode);
        Assert.Contains(tabsSnapshotAfter.Nodes, n => n.Data.Role == SemanticsRole.TabItem && n.Data.Name == "Security" && n.Data.IsChecked == true);

        // Alert exposes Group + Description, and hides once closed
        var alertSem = SemanticsTree.ResolveNode(arena, alert.RootNode);
        Assert.Equal(SemanticsRole.Group, alertSem.Role);
        Assert.Equal("System Maintenance", alertSem.Name);
        Assert.Equal("Scheduled at 02:00 UTC", alertSem.HelpText);
        Assert.False(alertSem.IsHidden);
        alert.Close();
        scheduler.FlushFrame();
        Assert.True(SemanticsTree.ResolveNode(arena, alert.RootNode).IsHidden);

        // Progress, Menu, Tree, Pagination
        var progressSem = SemanticsTree.ResolveNode(arena, progress.RootNode);
        Assert.Equal(SemanticsRole.Group, progressSem.Role);
        Assert.Equal("Upload Progress", progressSem.Name);
        Assert.Equal("75%", progressSem.Value);

        Assert.Equal(SemanticsRole.List, SemanticsTree.ResolveNode(arena, menu.RootNode).Role);
        Assert.Equal(SemanticsRole.List, SemanticsTree.ResolveNode(arena, tree.RootNode).Role);
        var pagSem = SemanticsTree.ResolveNode(arena, pagination.RootNode);
        Assert.Equal(SemanticsRole.Group, pagSem.Role);
        Assert.Equal("2/5", pagSem.Value);

        overlays.Dispose();
    }

    [Fact]
    public void ProjectAndDocsGovernance_CentralPackageVersionAndCountsMatchRepoReality()
    {
        var repoRoot = FindRepoRoot();

        // 1. Mobile csproj must not hardcode Avalonia.NImpeller version; version lives centrally in Directory.Packages.props
        var mobileCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Mobile", "WowUI.Platform.Mobile.csproj"));
        var directoryPackages = File.ReadAllText(Path.Combine(repoRoot, "Directory.Packages.props"));
        Assert.DoesNotContain("3.50.0.7", mobileCsproj, StringComparison.Ordinal);
        Assert.Contains("$(AvaloniaNImpellerVersion)", mobileCsproj, StringComparison.Ordinal);
        Assert.Contains("<AvaloniaNImpellerVersion>", directoryPackages, StringComparison.Ordinal);
        Assert.Contains("Include=\"Avalonia.NImpeller\" Version=\"$(AvaloniaNImpellerVersion)\"", directoryPackages, StringComparison.Ordinal);

        // 2. Actual AntDesign .wowui and [DesignToken] counts match WowUI.AntDesign.csproj and docs/COMPONENTS.md
        var antDesignDir = Path.Combine(repoRoot, "src", "WowUI.AntDesign");
        var actualWowuiCount = Directory.EnumerateFiles(antDesignDir, "*.wowui", SearchOption.AllDirectories).Count();
        var tokenRegex = new Regex(@"^\s*\[DesignToken\]\s*$", RegexOptions.Multiline);
        var actualTokenCount = Directory.EnumerateFiles(antDesignDir, "*.cs", SearchOption.AllDirectories)
            .Sum(f => tokenRegex.Count(File.ReadAllText(f)));

        var antDesignCsproj = File.ReadAllText(Path.Combine(antDesignDir, "WowUI.AntDesign.csproj"));
        var componentsDoc = File.ReadAllText(Path.Combine(repoRoot, "docs", "COMPONENTS.md"));

        Assert.Contains($"{actualWowuiCount} .wowui", antDesignCsproj, StringComparison.Ordinal);
        Assert.Contains($"{actualTokenCount} [DesignToken]", antDesignCsproj, StringComparison.Ordinal);
        Assert.Contains($"{actualWowuiCount} 组 `.wowui`", componentsDoc, StringComparison.Ordinal);
        Assert.Contains($"{actualTokenCount} 组 `[DesignToken]`", componentsDoc, StringComparison.Ordinal);
        Assert.Contains($"全部 {actualTokenCount} 组 Ant Design `[DesignToken]`", componentsDoc, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate WowUI.slnx above test output directory.");
    }
}
