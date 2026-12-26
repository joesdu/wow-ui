using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests proving <see cref="ArcTooltip"/> sizes dynamically to actual measured text width
/// (hugging short labels without an oversized tail, keeping medium CJK labels on one line, and wrapping
/// genuinely long or multi-line descriptions cleanly).
/// </summary>
public sealed class ArcTooltipSizingTests
{
    [Fact]
    public void ArcTooltip_AdaptsWidthToShortMediumCjkAndMultiLineText()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 960;
        builder.Window.Height = 640;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.DarkCompact);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;

            LayoutRect MeasureTooltipFor(string text)
            {
                var baseline = arena.ActiveCount;
                var tip = new ArcTooltip
                {
                    Text = text,
                    Placement = OverlayPlacement.Top,
                    DelayMs = 0,
                    Visible = true,
                    ViewportRect = new LayoutRect(0f, 0f, 960f, 640f),
                    DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                    {
                        var btn = ctx.CreateElement(ElementTag.Button, "TipTarget");
                        StyleResolver.SetInlineStyle(arena, btn, new StyleDeclaration { Width = 28f, Height = 28f, Margin = new EdgeInsets(120f, 0f, 0f, 300f) });
                        ctx.AttachChild(parent, btn, before);
                    }
                };
                _ = tip.Mount(arena, root);
                var dark = ArcThemeConfig.DarkCompact.Resolve();
                tip.ApplyTheme(arena, in dark, new StyleSheetCache());
                _ = session.RenderFrame(16.0);

                Assert.True(tip.IsVisible);
                Assert.False(tip.TooltipNode.IsNone);
                var box = arena.GetBoxModel(tip.TooltipNode).BorderBox;
                tip.Unmount(arena);
                _ = session.RenderFrame(16.0);
                Assert.Equal(baseline, arena.ActiveCount);
                return box;
            }

            // 1. Very short ASCII/CJK tooltips must hug text tightly (no artificial 52px minimum or long blank tail).
            var tinyAscii = MeasureTooltipFor("OK");
            var tinyCjk = MeasureTooltipFor("设置");
            Assert.True(tinyAscii.Width < 46f, $"Short 'OK' tooltip should hug text tightly, got width={tinyAscii.Width:0.##}.");
            Assert.True(tinyCjk.Width < 52f, $"Short 2-char CJK tooltip should hug text tightly, got width={tinyCjk.Width:0.##}.");

            // 2. Medium CJK tooltips (6-12 chars) must fit on ONE single line instead of wrapping onto 2 lines!
            var mediumCjk = MeasureTooltipFor("开启新会话与历史记录");
            Assert.True(mediumCjk.Width > tinyCjk.Width + 60f, $"Medium CJK tooltip must expand to fit text on one line (width={mediumCjk.Width:0.##}).");
            Assert.True(mediumCjk.Height <= 36f, $"Medium CJK tooltip must remain single-line (height={mediumCjk.Height:0.##}).");

            // 3. Multi-line / long tooltip wraps cleanly within MaxWidth (360px) and expands height without clipping.
            var multiLine = MeasureTooltipFor("第一行较长提示说明内容\n第二行详细补充说明信息");
            Assert.True(multiLine.Width <= 360.5f, $"Tooltip width must respect MaxWidth cap (width={multiLine.Width:0.##}).");
            Assert.True(multiLine.Height > mediumCjk.Height + 10f, $"Multi-line tooltip must expand vertically (height={multiLine.Height:0.##} vs single={mediumCjk.Height:0.##}).");

            // 4. Long single-line CJK text exceeding MaxWidth wraps cleanly within 360px.
            var longWrap = MeasureTooltipFor("这是一段非常长的中文提示文本，用于验证超过默认最大宽度三百六十像素时会自动换行并且增高而不被裁切掉");
            Assert.True(longWrap.Width <= 360.5f, $"Long wrapping tooltip must not exceed MaxWidth (width={longWrap.Width:0.##}).");
            Assert.True(longWrap.Height > mediumCjk.Height + 10f, $"Long wrapping tooltip must expand vertically (height={longWrap.Height:0.##}).");

            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void ArcTooltip_DynamicTextCustomMaxWidthThemeSwitchAndAmbientMeasurer_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        using var overlays = PortalOverlayManager.Create(arena, host);
        var spy = new SpyTextMeasurer();
        using var inputReg = InputServicesAmbient.Register(arena, textMeasurer: spy);
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine(spy);
        var defaultTheme = ArcThemeConfig.DarkDefault.Resolve();
        var compactTheme = ArcThemeConfig.DarkCompact.Resolve();
        var baseline = arena.ActiveCount;

        StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { FontFamily = "MockArcFont" });

        ArcTooltip tip;
        using (scheduler.EnterScope())
        {
            tip = new ArcTooltip
            {
                OverlayManager = overlays,
                Text = "OK",
                Placement = OverlayPlacement.Top,
                DelayMs = 0,
                Visible = true,
                MaxWidth = 180f,
                ViewportRect = new LayoutRect(0f, 0f, 960f, 640f),
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    var btn = ctx.CreateElement(ElementTag.Button, "TipTarget");
                    StyleResolver.SetInlineStyle(arena, btn, new StyleDeclaration { Width = 28f, Height = 28f, Margin = new EdgeInsets(120f, 0f, 0f, 300f) });
                    ctx.AttachChild(parent, btn, before);
                }
            };
            _ = tip.Mount(arena, host);
            tip.ApplyTheme(arena, in defaultTheme, cache);
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveTree(arena, host);
        layout.ComputeLayout(arena, host, 960f, 640f);
        tip.RepositionIfOpen();
        layout.ComputeLayout(arena, host, 960f, 640f);

        Assert.True(tip.IsVisible);
        Assert.NotNull(tip.ActiveOverlay);
        var lastReq = spy.LastRequest;
        Assert.Equal("OK", lastReq.Text);
        Assert.Equal("MockArcFont", lastReq.FontFamily);
        var defaultAlias = defaultTheme.Alias;
        var defaultGlobal = ArcGlobalToken.FromAlias(in defaultAlias);
        var defaultOverlay = ArcOverlayToken.FromGlobal(in defaultGlobal);
        Assert.Equal(defaultOverlay.SmallFontSize, lastReq.FontSize);
        Assert.Equal(defaultGlobal.WeightMedium, lastReq.FontWeight);
        Assert.Equal(defaultGlobal.LeadingBody, lastReq.LineHeight);

        var textNode = arena.GetTopology(tip.TooltipNode).FirstChild;
        Assert.False(textNode.IsNone);
        Assert.Equal("MockArcFont", StyleResolver.GetComputedStyle(arena, textNode).FontFamily);

        var shortWidth = tip.ActiveOverlay!.AssignedRect!.Value.Width;

        // Dynamic Text change re-measures and widens the open bubble.
        using (scheduler.EnterScope())
        {
            tip.Text = "开启新会话与历史记录";
            scheduler.FlushFrame();
        }
        layout.ComputeLayout(arena, host, 960f, 640f);
        var mediumRect = tip.ActiveOverlay!.AssignedRect!.Value;
        Assert.True(mediumRect.Width > shortWidth + 50f, $"Dynamic Text update must widen tooltip ({shortWidth:0.##} -> {mediumRect.Width:0.##}).");
        Assert.True(mediumRect.Width <= 180.5f, $"Custom MaxWidth=180 must be enforced (got {mediumRect.Width:0.##}).");

        // Theme switch to DarkCompact must preserve custom MaxWidth=180 AND shrink padding/font metrics.
        using (scheduler.EnterScope())
        {
            tip.ApplyTheme(arena, in compactTheme, cache);
            scheduler.FlushFrame();
        }
        layout.ComputeLayout(arena, host, 960f, 640f);
        var bubbleExt = LayoutStyleTable.Edit(arena, tip.TooltipNode);
        Assert.Equal(180f, bubbleExt.MaxWidth.Value);
        var compactRect = tip.ActiveOverlay!.AssignedRect!.Value;
        Assert.True(compactRect.Width < mediumRect.Width, $"Compact theme switch must shrink open tooltip ({mediumRect.Width:0.##} -> {compactRect.Width:0.##}).");

        // Changing Text to empty while Visible=true closes overlay; non-empty reopens it.
        using (scheduler.EnterScope())
        {
            tip.Text = "";
            scheduler.FlushFrame();
        }
        Assert.Null(tip.ActiveOverlay);
        using (scheduler.EnterScope())
        {
            tip.Text = "设置";
            scheduler.FlushFrame();
        }
        Assert.NotNull(tip.ActiveOverlay);

        // Changing MaxWidth dynamically while open re-measures & enforces the new cap.
        using (scheduler.EnterScope())
        {
            tip.Text = "这是一段用于测试动态最大宽度限制的中英文混合提示文本";
            tip.MaxWidth = 140f;
            scheduler.FlushFrame();
        }
        var cappedRect = tip.ActiveOverlay!.AssignedRect!.Value;
        Assert.True(cappedRect.Width <= 140.5f, $"Dynamic MaxWidth=140 must cap bubble width (got {cappedRect.Width:0.##}).");

        tip.Unmount(arena);
        tip.Dispose();
        Assert.Equal(0, overlays.Count);
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void ArcTooltip_OverlayOpenedTypographyOverrideAndMultiLinePlacements_HugAnchorWithZeroSlack()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 1280;
        builder.Window.Height = 800;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.DarkCompact);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var overlays = session.Context.Overlays;
            var textCls = CssAtomRegistry.Intern("arc-tooltip-text");

            // Simulate host popup typography hook (like VelaPopupStyles.OnOpened) shrinking tooltip font-size on open.
            overlays.OverlayOpened += entry =>
            {
                if (entry.Kind != OverlayKind.Tooltip) return;
                var bubble = arena.GetTopology(entry.ContentNode).FirstChild;
                if (bubble.IsNone) return;
                var text = arena.GetTopology(bubble).FirstChild;
                if (!text.IsNone && arena.GetClassAtoms(text).Contains(textCls))
                {
                    StyleResolver.SetInlineStyle(arena, text, new StyleDeclaration { FontSize = 10f });
                }
            };

            var longMultiLine = string.Join("\n", Enumerable.Range(0, 32).Select(i => $"CPU{i}: {i % 5}%"));
            var dark = ArcThemeConfig.DarkCompact.Resolve();
            var cache = new StyleSheetCache();

            var hostSlot = arena.CreateNode(ElementTag.Div, "BottomBarSlot");
            StyleResolver.SetInlineStyle(arena, hostSlot, new StyleDeclaration
            {
                IsFlexRow = true,
                Padding = new EdgeInsets(774f, 0f, 0f, 920f)
            });
            arena.AppendChild(session.Context.Root, hostSlot);

            // 1. Top placement on a bottom status-bar button: bubble bottom must touch anchor.Y - 6 on Frame 1.
            var topTip = new ArcTooltip
            {
                Text = longMultiLine,
                Placement = OverlayPlacement.Top,
                DelayMs = 0,
                ViewportRect = new LayoutRect(0f, 0f, 1280f, 800f),
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    var btn = ctx.CreateElement(ElementTag.Button, "StatusBtnTop");
                    StyleResolver.SetInlineStyle(arena, btn, new StyleDeclaration { Width = 24f, Height = 22f });
                    ctx.AttachChild(parent, btn, before);
                }
            };
            _ = topTip.Mount(arena, hostSlot);
            topTip.ApplyTheme(arena, in dark, cache);
            _ = session.RenderFrame(16.0);

            topTip.Show();
            _ = session.RenderFrame(16.0);

            var topAnchor = OverlayPositioner.ComputeNodeViewportRect(arena, topTip.RootNode);
            var topBubble = arena.GetBoxModel(topTip.TooltipNode).BorderBox;
            Assert.InRange(topAnchor.Y - topBubble.Bottom, 5.0f, 7.5f);
            topTip.Unmount(arena);
            _ = session.RenderFrame(16.0);

            // 2. Left placement on a bottom status-bar button: bubble right must touch anchor.X - 6 on Frame 1.
            var leftTip = new ArcTooltip
            {
                Text = longMultiLine,
                Placement = OverlayPlacement.Left,
                DelayMs = 0,
                ViewportRect = new LayoutRect(0f, 0f, 1280f, 800f),
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    var btn = ctx.CreateElement(ElementTag.Button, "StatusBtnLeft");
                    StyleResolver.SetInlineStyle(arena, btn, new StyleDeclaration { Width = 24f, Height = 22f });
                    ctx.AttachChild(parent, btn, before);
                }
            };
            _ = leftTip.Mount(arena, hostSlot);
            leftTip.ApplyTheme(arena, in dark, cache);
            _ = session.RenderFrame(16.0);

            leftTip.Show();
            _ = session.RenderFrame(16.0);

            var leftAnchor = OverlayPositioner.ComputeNodeViewportRect(arena, leftTip.RootNode);
            var leftBubble = arena.GetBoxModel(leftTip.TooltipNode).BorderBox;
            Assert.InRange(leftAnchor.X - leftBubble.Right, 5.0f, 7.5f);
            leftTip.Unmount(arena);
            _ = session.RenderFrame(16.0);

            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    private sealed class SpyTextMeasurer : ITextMeasurer
    {
        public bool IsNativeBacked => true;
        public TextMeasureRequest LastRequest { get; private set; }

        public TextMetrics Measure(in TextMeasureRequest request)
        {
            LastRequest = request;
            return EstimatedTextMeasurer.Instance.Measure(in request);
        }
    }
}
