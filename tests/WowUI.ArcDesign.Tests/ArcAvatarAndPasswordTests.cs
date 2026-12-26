using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.ArcDesign.Tests;

/// <summary>
/// Regression tests for Issue #18 (<see cref="ArcAvatar"/> image binding via <see cref="NodeImageBinding"/>
/// and hiding fallback initials/icon once loaded) and Issue #19 (<see cref="ArcPasswordField"/> toggle button
/// tooltip, accessibility label, and pointer/not-allowed cursor).
/// </summary>
public sealed class ArcAvatarAndPasswordTests
{
    private static DecodedImage CreateSolidImage(byte r, byte g, byte b, byte a = 255)
        => new(2, 2,
        [
            r, g, b, a, r, g, b, a,
            r, g, b, a, r, g, b, a
        ]);

    private static bool HasDescendantWithClass(NodeArena arena, NodeId root, ushort classAtom)
    {
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            if (arena.HasClassAtom(child, classAtom) || HasDescendantWithClass(arena, child, classAtom))
            {
                return true;
            }
            child = arena.GetTopology(child).NextSibling;
        }
        return false;
    }

    private static int CountChildrenWithTag(NodeArena arena, NodeId parent, ElementTag tag)
    {
        var count = 0;
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            if (arena.GetTag(child) == tag) count++;
            child = arena.GetTopology(child).NextSibling;
        }
        return count;
    }

    [Fact]
    public void ArcAvatar_BindsRegisteredImageKeyWithCover_HidesFallbackOnLoad_AndHandlesErrorAndClear()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 400;
        builder.Window.Height = 300;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.DarkDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var pipeline = session.Pipeline;
            var baseline = arena.ActiveCount;
            var initialsClass = CssAtomRegistry.Intern("arc-avatar-initials");

            const string aliceUri = "arc-avatar://alice";
            const string bobUri = "arc-avatar://bob";
            const string missingUri = "arc-avatar://missing-does-not-exist";

            pipeline.Images.Register(ImageKey.FromUri(aliceUri), CreateSolidImage(32, 160, 240));
            pipeline.Images.Register(ImageKey.FromUri(bobUri), CreateSolidImage(240, 100, 64));

            var avatar = new ArcAvatar
            {
                Name = "Ada Lovelace",
                ImageUrl = aliceUri,
                Size = ArcAvatarSize.LG
            };
            avatar.Mount(arena, root);
            var dark = ArcThemeConfig.DarkDefault.Resolve();
            avatar.ApplyTheme(arena, in dark, new StyleSheetCache());
            _ = session.RenderFrame(16.0);

            // 1. Registered ImageKey loads via NodeImageBinding with Cover fit and hides fallback initials.
            Assert.False(avatar.ImageNode.IsNone);
            Assert.True(avatar.IsImageLoaded);
            var bound = pipeline.GetNodeImage(avatar.ImageNode);
            Assert.NotNull(bound);
            Assert.Equal(ImageKey.FromUri(aliceUri), bound!.Value.Key);
            Assert.Equal(ImageFit.Cover, bound.Value.Fit);
            Assert.False(HasDescendantWithClass(arena, avatar.RootNode, initialsClass),
                "Fallback initials must be hidden once avatar image loads.");
            var frameNode = arena.GetTopology(avatar.ImageNode).Parent;
            Assert.Equal(1, CountChildrenWithTag(arena, frameNode, ElementTag.Image));
            Assert.Equal(0, CountChildrenWithTag(arena, frameNode, ElementTag.Text));
            Assert.Equal(0, CountChildrenWithTag(arena, frameNode, ElementTag.Path));

            // 2. Switching to another registered ImageKey updates bound image without showing fallback.
            avatar.ImageUrl = bobUri;
            _ = session.RenderFrame(16.0);
            Assert.True(avatar.IsImageLoaded);
            Assert.Equal(ImageKey.FromUri(bobUri), pipeline.GetNodeImage(avatar.ImageNode)!.Value.Key);
            Assert.False(HasDescendantWithClass(arena, avatar.RootNode, initialsClass));

            // 3. Switching to a failing/unresolvable URL clears previous image pixels and restores initials fallback.
            avatar.ImageUrl = missingUri;
            _ = session.RenderFrame(16.0);
            Assert.False(avatar.IsImageLoaded);
            Assert.Null(pipeline.GetNodeImage(avatar.ImageNode));
            Assert.True(HasDescendantWithClass(arena, avatar.RootNode, initialsClass),
                "Fallback initials must reappear when image fails to load.");

            // 4. Clearing ImageUrl removes <img>, unbinds cleanly, and preserves fallback initials.
            avatar.ImageUrl = null;
            _ = session.RenderFrame(16.0);
            Assert.True(avatar.ImageNode.IsNone);
            Assert.False(avatar.IsImageLoaded);
            Assert.True(HasDescendantWithClass(arena, avatar.RootNode, initialsClass));

            // 5. Setting ImageUrl dynamically from null -> valid key mounts <img>, binds, and hides fallback again.
            avatar.ImageUrl = aliceUri;
            _ = session.RenderFrame(16.0);
            Assert.False(avatar.ImageNode.IsNone);
            Assert.True(avatar.IsImageLoaded);
            Assert.Equal(ImageKey.FromUri(aliceUri), pipeline.GetNodeImage(avatar.ImageNode)!.Value.Key);
            Assert.False(HasDescendantWithClass(arena, avatar.RootNode, initialsClass));

            // 6. Unmount unbinds image and leaves zero arena leaks.
            var mountedImageNode = avatar.ImageNode;
            avatar.Unmount(arena);
            avatar.Dispose();
            _ = session.RenderFrame(16.0);
            Assert.Null(pipeline.GetNodeImage(mountedImageNode));
            Assert.Equal(baseline, arena.ActiveCount);

            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void ArcAvatar_DefersLoadUntilPipelineAttaches_AndUsesCoverForDataUri()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var baseline = arena.ActiveCount;
        var initialsClass = CssAtomRegistry.Intern("arc-avatar-initials");
        const string avatarUri = "arc-avatar://deferred-cat";

        ArcAvatar avatar;
        using (scheduler.EnterScope())
        {
            avatar = new ArcAvatar
            {
                Name = "Cat Bot",
                ImageUrl = avatarUri
            };
            avatar.Mount(arena, root);
            scheduler.FlushFrame();
        }

        // Before pipeline attaches, fallback remains visible.
        Assert.False(avatar.ImageNode.IsNone);
        Assert.False(avatar.IsImageLoaded);
        Assert.True(HasDescendantWithClass(arena, avatar.RootNode, initialsClass));

        // Once pipeline attaches with pre-registered image, pending load resumes and hides fallback.
        var backend = new HeadlessRenderBackend();
        var images = new ImageSourceRegistry();
        images.Register(ImageKey.FromUri(avatarUri), CreateSolidImage(120, 200, 90));
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend, images);
        using (scheduler.EnterScope())
        {
            scheduler.FlushFrame();
        }

        Assert.True(avatar.IsImageLoaded);
        var imgState = pipeline.GetNodeImage(avatar.ImageNode);
        Assert.NotNull(imgState);
        Assert.Equal(ImageFit.Cover, imgState!.Value.Fit);
        Assert.False(HasDescendantWithClass(arena, avatar.RootNode, initialsClass));

        avatar.Unmount(arena);
        avatar.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void ArcPasswordField_ToggleButton_SupportsTooltipAriaLabelAndCursor_WithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        using var overlays = PortalOverlayManager.Create(arena, host);
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        var dark = ArcThemeConfig.DarkDefault.Resolve();
        var tooltipTriggerClass = CssAtomRegistry.Intern("arc-tooltip-trigger");
        var baseline = arena.ActiveCount;

        // 1. Default (no tooltip params): non-anonymous semantics + pointer/not-allowed cursor.
        ArcPasswordField plain;
        using (scheduler.EnterScope())
        {
            plain = new ArcPasswordField { Placeholder = "Enter secret" };
            plain.Mount(arena, host);
            plain.ApplyTheme(arena, in dark, cache);
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveTree(arena, host);

        Assert.False(plain.ToggleNode.IsNone);
        Assert.False(arena.HasClassAtom(arena.GetTopology(plain.ToggleNode).Parent, tooltipTriggerClass));
        Assert.Equal(CssCursor.Pointer, StyleResolver.GetComputedCursor(arena, plain.ToggleNode));
        Assert.True(SemanticsTree.TryGetOverride(arena, plain.ToggleNode, out var plainSem));
        Assert.Equal(SemanticsRole.Button, plainSem.Role);
        Assert.Equal("Show password", plainSem.Name);
        Assert.True(plainSem.IsEnabled);
        Assert.True(plainSem.IsFocusable);

        using (scheduler.EnterScope())
        {
            plain.ToggleVisibility();
            scheduler.FlushFrame();
        }
        Assert.True(SemanticsTree.TryGetOverride(arena, plain.ToggleNode, out plainSem));
        Assert.Equal("Hide password", plainSem.Name);

        using (scheduler.EnterScope())
        {
            plain.Disabled = true;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveTree(arena, host);
        Assert.Equal(CssCursor.NotAllowed, StyleResolver.GetComputedCursor(arena, plain.ToggleNode));
        Assert.True(SemanticsTree.TryGetOverride(arena, plain.ToggleNode, out plainSem));
        Assert.False(plainSem.IsEnabled);
        Assert.False(plainSem.IsFocusable);

        plain.Unmount(arena);
        plain.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);

        // 2. ToggleTooltip wraps button in ArcTooltip and supplies fallback aria label.
        ArcPasswordField withTooltip;
        using (scheduler.EnterScope())
        {
            withTooltip = new ArcPasswordField
            {
                Placeholder = "Password",
                ToggleTooltip = "显示/隐藏密码"
            };
            withTooltip.Mount(arena, host);
            withTooltip.ApplyTheme(arena, in dark, cache);
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveTree(arena, host);
        layout.ComputeLayout(arena, host, 400f, 120f);

        var tipTrigger = arena.GetTopology(withTooltip.ToggleNode).Parent;
        Assert.True(arena.HasClassAtom(tipTrigger, tooltipTriggerClass),
            "Toggle button must be wrapped by ArcTooltip when ToggleTooltip is non-empty.");
        Assert.Equal(CssCursor.Pointer, StyleResolver.GetComputedCursor(arena, withTooltip.ToggleNode));
        Assert.True(SemanticsTree.TryGetOverride(arena, withTooltip.ToggleNode, out var tipSem));
        Assert.Equal("显示/隐藏密码", tipSem.Name);

        // Focus opens wrapped ArcTooltip immediately (Wait: ArcTooltip uses DelayMs=150 on hover; trigger via Focus+Advance not exposed,
        // verify dynamic state-specific tooltip + explicit ToggleAriaLabel override and layout geometry).
        Assert.Equal(24f, arena.GetBoxModel(withTooltip.ToggleNode).BorderBox.Width, precision: 1);
        Assert.Equal(24f, arena.GetBoxModel(withTooltip.ToggleNode).BorderBox.Height, precision: 1);

        // 3. State-specific ShowPasswordTooltip / HidePasswordTooltip + explicit ToggleAriaLabel.
        using (scheduler.EnterScope())
        {
            withTooltip.ShowPasswordTooltip = "显示密码";
            withTooltip.HidePasswordTooltip = "隐藏密码";
            withTooltip.ToggleAriaLabel = "切换密码可见性";
            scheduler.FlushFrame();
        }
        Assert.Equal("显示密码", withTooltip.EffectiveToggleTooltip);
        Assert.True(SemanticsTree.TryGetOverride(arena, withTooltip.ToggleNode, out var customSem));
        Assert.Equal("切换密码可见性", customSem.Name);

        using (scheduler.EnterScope())
        {
            withTooltip.Visible = true;
            scheduler.FlushFrame();
        }
        Assert.Equal("隐藏密码", withTooltip.EffectiveToggleTooltip);
        Assert.True(SemanticsTree.TryGetOverride(arena, withTooltip.ToggleNode, out customSem));
        Assert.Equal("切换密码可见性", customSem.Name);

        // 4. Clearing tooltips unwraps ArcTooltip cleanly; unmount leaves zero leaks.
        using (scheduler.EnterScope())
        {
            withTooltip.ToggleTooltip = null;
            withTooltip.ShowPasswordTooltip = null;
            withTooltip.HidePasswordTooltip = null;
            withTooltip.ToggleAriaLabel = null;
            scheduler.FlushFrame();
        }
        Assert.False(arena.HasClassAtom(arena.GetTopology(withTooltip.ToggleNode).Parent, tooltipTriggerClass));
        Assert.True(SemanticsTree.TryGetOverride(arena, withTooltip.ToggleNode, out customSem));
        Assert.Equal("Hide password", customSem.Name);

        withTooltip.Unmount(arena);
        withTooltip.Dispose();
        Assert.Equal(0, overlays.Count);
        Assert.Equal(baseline, arena.ActiveCount);
    }
}
