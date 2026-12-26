using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.ArcDesign.Tests;

/// <summary>
/// Regression tests for Issues #20 (<see cref="ArcSlider"/> Compact padding/thumb offset),
/// #21 (<see cref="ArcSegmentedControl"/> / <see cref="ArcButton"/> nowrap labels),
/// #22 (<see cref="ArcDiffEditor"/> split-mode nowrap cells), and
/// #23 (<see cref="ArcMetricCard"/> nowrap metric label).
/// </summary>
public sealed class ArcLayoutAndStyleFixesTests
{
    private static NodeId? FindFirstDescendantWithClass(NodeArena arena, NodeId root, ushort classAtom)
    {
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            if (arena.HasClassAtom(child, classAtom)) return child;
            var nested = FindFirstDescendantWithClass(arena, child, classAtom);
            if (nested.HasValue) return nested;
            child = arena.GetTopology(child).NextSibling;
        }
        return null;
    }

    private static void CollectDescendantsWithClass(NodeArena arena, NodeId root, ushort classAtom, List<NodeId> results)
    {
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            if (arena.HasClassAtom(child, classAtom)) results.Add(child);
            CollectDescendantsWithClass(arena, child, classAtom, results);
            child = arena.GetTopology(child).NextSibling;
        }
    }

    [Fact]
    public void ArcSlider_CompactAndDefault_KeepThumbCenteredAndInsideBoundsAtEndpoints()
    {
        foreach (var cfg in new[] { ArcThemeConfig.DarkDefault, ArcThemeConfig.DarkCompact })
        {
            var scheduler = new ReactiveScheduler();
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var cache = new StyleSheetCache();
            var layout = new FlexLayoutEngine();
            var resolved = cfg.Resolve();
            var alias = resolved.Alias;
            var global = ArcGlobalToken.FromAlias(in alias);
            var token = ArcSliderToken.FromGlobal(in global);
            var baseline = arena.ActiveCount;

            Assert.Equal(-token.ThumbSize * 0.5f, token.ThumbOffsetLeft);
            Assert.True(token.HorizontalPadding >= token.ThumbSize * 0.5f);
            Assert.Equal((22f - token.ThumbSize) * 0.5f, token.ThumbTop);

            ArcSlider slider;
            using (scheduler.EnterScope())
            {
                slider = new ArcSlider { Min = 0, Max = 100, Value = 0, TrackLengthPx = 200f };
                slider.Mount(arena, root);
                slider.ApplyTheme(arena, in resolved, cache);
                scheduler.FlushFrame();
            }

            StyleResolver.ResolveTree(arena, root);
            layout.ComputeLayout(arena, root, 400f, 120f);

            var thumbNode = FindFirstDescendantWithClass(arena, slider.RootNode, CssAtomRegistry.Intern("arc-slider-thumb"));
            Assert.True(thumbNode.HasValue);

            var sliderBox = arena.GetBoxModel(slider.RootNode).BorderBox;
            var railNode = FindFirstDescendantWithClass(arena, slider.RootNode, CssAtomRegistry.Intern("arc-slider-rail"));
            Assert.True(railNode.HasValue);
            var railBox = arena.GetBoxModel(railNode!.Value).BorderBox;
            var thumbAtMin = arena.GetBoxModel(thumbNode!.Value).BorderBox;
            var txMin = arena.GetVisualStyle(thumbNode.Value).TranslateX;
            var thumbExt = LayoutStyleTable.Edit(arena, thumbNode.Value);
            Assert.Equal(token.ThumbOffsetLeft, thumbExt.InsetLeft.Value, precision: 2);
            Assert.Equal(token.ThumbTop, thumbExt.InsetTop.Value, precision: 2);
            Assert.Equal(railBox.X, thumbAtMin.X + txMin + thumbAtMin.Width * 0.5f, precision: 1);
            Assert.True(thumbAtMin.X + txMin >= sliderBox.X - 0.01f,
                $"[{cfg.Density}] Thumb at 0% overflowed left: thumbX={thumbAtMin.X + txMin:0.##} < sliderX={sliderBox.X:0.##}");

            using (scheduler.EnterScope())
            {
                slider.Value = 100;
                scheduler.FlushFrame();
            }
            layout.ComputeLayout(arena, root, 400f, 120f);

            var thumbAtMax = arena.GetBoxModel(thumbNode.Value).BorderBox;
            var txMax = arena.GetVisualStyle(thumbNode.Value).TranslateX;
            Assert.Equal(railBox.Right, thumbAtMax.X + txMax + thumbAtMax.Width * 0.5f, precision: 1);
            Assert.True(thumbAtMax.X + txMax + thumbAtMax.Width <= sliderBox.Right + 0.01f,
                $"[{cfg.Density}] Thumb at 100% overflowed right: thumbRight={thumbAtMax.X + txMax + thumbAtMax.Width:0.##} > sliderRight={sliderBox.Right:0.##}");

            slider.Unmount(arena);
            slider.Dispose();
            Assert.Equal(baseline, arena.ActiveCount);
        }
    }

    [Fact]
    public void ArcSegmentedControl_And_ArcButton_KeepLabelsNoWrapAndPreventTrackOverflow()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        var dark = ArcThemeConfig.DarkDefault.Resolve();
        var baseline = arena.ActiveCount;

        ArcSegmentedOption[] options =
        [
            new("pwd", "密码"),
            new("key", "密钥"),
            new("cert", "证书"),
            new("agent", "Agent"),
            new("ts", "Tailscale SSH"),
            new("kc", "系统密钥库"),
            new("krb", "Kerberos")
        ];

        ArcSegmentedControl seg;
        ArcButton btn;
        using (scheduler.EnterScope())
        {
            seg = new ArcSegmentedControl
            {
                Options = options,
                SelectedValue = "pwd",
                Block = true,
                Size = ArcControlSize.Small
            };
            btn = new ArcButton { Text = "Tailscale SSH", Size = ArcControlSize.Small };
            seg.Mount(arena, root);
            btn.Mount(arena, root);
            seg.ApplyTheme(arena, in dark, cache);
            btn.ApplyTheme(arena, in dark, cache);
            scheduler.FlushFrame();
        }

        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 460f, 160f);

        var items = new List<NodeId>();
        var labels = new List<NodeId>();
        CollectDescendantsWithClass(arena, seg.RootNode, CssAtomRegistry.Intern("arc-segmented-item"), items);
        CollectDescendantsWithClass(arena, seg.RootNode, CssAtomRegistry.Intern("arc-segmented-label"), labels);
        Assert.Equal(7, items.Count);
        Assert.Equal(7, labels.Count);

        for (var i = 0; i < items.Count; i++)
        {
            var itemExt = LayoutStyleTable.Edit(arena, items[i]);
            Assert.Equal(LayoutLength.Px(0f), itemExt.MinWidth);
            Assert.True(itemExt.ClipsOverflow, "Segmented item must clip overflowing text.");
            var itemBox = arena.GetBoxModel(items[i]).BorderBox;
            Assert.True(itemBox.Height <= 24f, $"Small segmented item expanded unexpectedly: {itemBox.Height:0.##}");
        }

        for (var i = 0; i < labels.Count; i++)
        {
            Assert.True(StyleResolver.TryGetComputedTextStyle(arena, labels[i], out _, out var ws, out var ov));
            Assert.Equal(CssWhiteSpace.NoWrap, ws);
            Assert.Equal(CssTextOverflow.Ellipsis, ov);
            var labelBox = arena.GetBoxModel(labels[i]).BorderBox;
            Assert.True(labelBox.Height <= 22f, $"Segmented label wrapped onto multiple lines: height={labelBox.Height:0.##}");
        }

        var btnLabel = FindFirstDescendantWithClass(arena, btn.RootNode, CssAtomRegistry.Intern("arc-btn-label"));
        Assert.True(btnLabel.HasValue);
        Assert.True(StyleResolver.TryGetComputedTextStyle(arena, btnLabel!.Value, out _, out var btnWs, out _));
        Assert.Equal(CssWhiteSpace.NoWrap, btnWs);

        seg.Unmount(arena);
        btn.Unmount(arena);
        seg.Dispose();
        btn.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void ArcDiffEditor_SplitMode_PreventsWrappingAndVerticalClippingOnLongTokens()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        var dark = ArcThemeConfig.DarkDefault.Resolve();
        var baseline = arena.ActiveCount;

        const string oldCode = "mysqld --defaults-file=/etc/mysql/my.cnf --socket=/var/run/mysqld/mysqld.sock";
        const string newCode = "mysqld --defaults-file=/etc/mysql/conf.d/custom.cnf --bind-address=127.0.0.1";

        ArcDiffEditor diff;
        using (scheduler.EnterScope())
        {
            diff = new ArcDiffEditor
            {
                OriginalCode = oldCode,
                ModifiedCode = newCode,
                InlineMode = false
            };
            diff.Mount(arena, root);
            diff.ApplyTheme(arena, in dark, cache);
            scheduler.FlushFrame();
        }

        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 420f, 300f);

        var cells = new List<NodeId>();
        var codes = new List<NodeId>();
        var spans = new List<NodeId>();
        CollectDescendantsWithClass(arena, diff.RootNode, CssAtomRegistry.Intern("arc-diff-cell"), cells);
        CollectDescendantsWithClass(arena, diff.RootNode, CssAtomRegistry.Intern("arc-diff-code"), codes);
        CollectDescendantsWithClass(arena, diff.RootNode, CssAtomRegistry.Intern("arc-diff-span"), spans);

        Assert.NotEmpty(cells);
        Assert.NotEmpty(codes);
        Assert.NotEmpty(spans);

        foreach (var cell in cells)
        {
            var ext = LayoutStyleTable.Edit(arena, cell);
            Assert.Equal(LayoutLength.Px(0f), ext.MinWidth);
            Assert.True(ext.ClipsOverflow);
        }

        foreach (var code in codes)
        {
            var ext = LayoutStyleTable.Edit(arena, code);
            Assert.Equal(LayoutLength.Px(0f), ext.MinWidth);
            Assert.True(ext.ClipsOverflow);
        }

        foreach (var span in spans)
        {
            Assert.True(StyleResolver.TryGetComputedTextStyle(arena, span, out _, out var ws, out _));
            Assert.Equal(CssWhiteSpace.NoWrap, ws);
            var spanBox = arena.GetBoxModel(span).BorderBox;
            Assert.True(spanBox.Height <= 24f, $"Diff token span wrapped onto multiple lines: height={spanBox.Height:0.##}");
        }

        diff.Unmount(arena);
        diff.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void ArcMetricCard_LabelStaysSingleLineWithEllipsis()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        var dark = ArcThemeConfig.DarkDefault.Resolve();
        var baseline = arena.ActiveCount;

        ArcMetricCard card;
        using (scheduler.EnterScope())
        {
            card = new ArcMetricCard
            {
                Label = "Token 总量",
                Value = "1,234,567",
                Icon = ArcIconName.Activity
            };
            card.Mount(arena, root);
            card.ApplyTheme(arena, in dark, cache);
            scheduler.FlushFrame();
        }

        StyleResolver.SetInlineStyle(arena, card.RootNode, new StyleDeclaration { Width = 300f });
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 400f, 200f);

        var label = FindFirstDescendantWithClass(arena, card.RootNode, CssAtomRegistry.Intern("arc-metric-label"));
        Assert.True(label.HasValue);
        Assert.True(StyleResolver.TryGetComputedTextStyle(arena, label!.Value, out _, out var ws, out var ov));
        Assert.Equal(CssWhiteSpace.NoWrap, ws);
        Assert.Equal(CssTextOverflow.Ellipsis, ov);
        Assert.Equal(LayoutLength.Px(0f), LayoutStyleTable.Edit(arena, label.Value).MinWidth);
        Assert.True(arena.GetBoxModel(label.Value).BorderBox.Height <= 24f, "Short metric label wrapped onto multiple lines.");

        card.Unmount(arena);
        card.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }
}
