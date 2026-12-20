using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Bmp;
using Sdcb.SimdCodecs.Jpeg;
using Sdcb.SimdCodecs.Png;
using Sdcb.SimdCodecs.Qoi;
using Sdcb.SimdCodecs.Webp;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

namespace WowUI.Demo.Desktop;

/// <summary>
/// Hosts the seven interactive visual showcase scenes extracted from the scripted desktop test flags
/// (<c>--text-measure-test</c>, <c>--text-typography-test</c>, <c>--repaint-boundary-test</c>,
/// <c>--compositor-test</c>, <c>--effects-test</c>, <c>--image-test</c>, <c>--animation-test</c>)
/// inside the shared interactive desktop shell with zero node leaks and zero restart.
/// </summary>
public sealed class DesktopInteractiveSceneHost
{
    private static readonly ImageKey KeyPng = ImageKey.FromUri("demo://interactive-badge.png");
    private static readonly ImageKey KeyJpeg = ImageKey.FromUri("demo://interactive-sunset.jpg");
    private static readonly ImageKey KeyWebp = ImageKey.FromUri("demo://interactive-emblem.webp");
    private static readonly ImageKey KeyBmp = ImageKey.FromUri("demo://interactive-quad.bmp");
    private static readonly ImageKey KeyQoi = ImageKey.FromUri("demo://interactive-tile.qoi");

    private readonly List<NodeId> _decoratedNodes = new(24);
    private NodeArena? _arena;
    private RenderFramePipeline? _pipeline;
    private IRenderBackend? _backend;
    private NodeId _hostNode = NodeId.None;
    private NodeId _sceneRoot = NodeId.None;
    private DesktopSceneMode? _activeMode;

    // Typography scene dynamic telemetry refs
    private NodeId _typoBaselineRow = NodeId.None;
    private NodeId _typoMonoBadge = NodeId.None;
    private NodeId _typoTelemetryText = NodeId.None;

    // RepaintBoundary scene dynamic refs
    private NodeId _rbStatic1 = NodeId.None;
    private NodeId _rbStatic2 = NodeId.None;
    private NodeId _rbStatic3 = NodeId.None;
    private NodeId _rbDynamicCard = NodeId.None;
    private NodeId _rbDynamicSub = NodeId.None;
    private NodeId _rbAutoBtn = NodeId.None;
    private int _rbMutationCount;
    private bool _rbAutoTick = true;
    private long _rbLastTickTs;

    // Animation scene interactive refs
    private AnimationController? _animController;
    private ThemeSwitchCoordinator? _animCoordinator;
    private StyleSheetCache? _animStyleCache;
    private NodeId _animCard = NodeId.None;
    private NodeId _animThemeCard = NodeId.None;
    private NodeId _animStatusText = NodeId.None;
    private bool _animThemeIsDark;
    private ColorRgba _animLightBg;
    private ColorRgba _animMidBg;
    private ColorRgba _animDarkBg;
    private long _animLastTickTs;

    // Cached synthesized images for Images scene (decoded once lazily)
    private DecodedImage? _pngImg;
    private DecodedImage? _jpegImg;
    private DecodedImage? _webpImg;
    private DecodedImage? _bmpImg;
    private DecodedImage? _qoiImg;
    private int _pngBytesLen;
    private int _webpBytesLen;
    private int _bmpBytesLen;
    private int _qoiBytesLen;

    public DesktopSceneMode? ActiveMode => _activeMode;
    public Action<DisplayList>? OverlayPaint { get; private set; }
    public bool NeedsContinuousFrame => _activeMode switch
    {
        DesktopSceneMode.RepaintBoundary => _rbAutoTick,
        DesktopSceneMode.Animation => _animController is { HasActiveAnimations: true },
        _ => false
    };

    public void Mount(
        DesktopSceneMode mode,
        NodeArena arena,
        NodeId hostNode,
        RenderFramePipeline pipeline,
        IRenderBackend backend,
        in ResolvedTheme theme)
    {
        Unmount();

        _arena = arena;
        _hostNode = hostNode;
        _pipeline = pipeline;
        _backend = backend;
        _activeMode = mode;

        switch (mode)
        {
            case DesktopSceneMode.TextMeasure:
                MountTextMeasureScene(arena, hostNode, pipeline, backend, in theme);
                break;
            case DesktopSceneMode.Typography:
                MountTypographyScene(arena, hostNode, pipeline, backend, in theme);
                break;
            case DesktopSceneMode.RepaintBoundary:
                MountRepaintBoundaryScene(arena, hostNode, pipeline, in theme);
                break;
            case DesktopSceneMode.Compositor:
                MountCanvasScene(arena, hostNode, in theme, PaintCompositorOverlay);
                break;
            case DesktopSceneMode.Effects:
                MountCanvasScene(arena, hostNode, in theme, PaintEffectsOverlay);
                break;
            case DesktopSceneMode.Images:
                EnsureDecodedImages();
                MountCanvasScene(arena, hostNode, in theme, PaintImagesOverlay);
                break;
            case DesktopSceneMode.Animation:
                MountAnimationScene(arena, hostNode, pipeline, in theme);
                break;
        }

        arena.MarkDirty(hostNode, DirtyFlags.Layout | DirtyFlags.Paint);
        pipeline.RequestFrame();
    }

    public void ApplyTheme(in ResolvedTheme theme)
    {
        if (_activeMode is not { } mode || _arena is null || _pipeline is null || _backend is null || _hostNode.IsNone || !_arena.IsAlive(_hostNode))
        {
            return;
        }

        // Rebuild lightweight scene cards with updated theme tokens while preserving active mode.
        if (mode is DesktopSceneMode.TextMeasure or DesktopSceneMode.Typography or DesktopSceneMode.RepaintBoundary or DesktopSceneMode.Compositor or DesktopSceneMode.Effects or DesktopSceneMode.Images or DesktopSceneMode.Animation)
        {
            var preservedMutations = _rbMutationCount;
            var preservedAuto = _rbAutoTick;
            Mount(mode, _arena, _hostNode, _pipeline, _backend, in theme);
            if (mode == DesktopSceneMode.RepaintBoundary)
            {
                _rbMutationCount = preservedMutations;
                _rbAutoTick = preservedAuto;
                UpdateRepaintBoundaryDynamicText();
            }
        }
    }

    public void RefreshFontTelemetry()
    {
        if (_activeMode != DesktopSceneMode.Typography || _arena is null || _typoTelemetryText.IsNone || !_arena.IsAlive(_typoTelemetryText))
        {
            return;
        }

        _arena.SetText(_typoTelemetryText, FormatFontTelemetry(_backend));
        _arena.MarkDirty(_typoTelemetryText, DirtyFlags.Layout | DirtyFlags.Paint);
        _pipeline?.RequestFrame();
    }

    public void Tick()
    {
        if (_arena is null || _pipeline is null || _activeMode is not { } mode) return;

        if (mode == DesktopSceneMode.RepaintBoundary && _rbAutoTick)
        {
            var now = Stopwatch.GetTimestamp();
            if (_rbLastTickTs == 0 || (now - _rbLastTickTs) * 1000.0 / Stopwatch.Frequency >= 450.0)
            {
                _rbLastTickTs = now;
                MutateRepaintBoundaryDynamicLayer();
            }
        }
        else if (mode == DesktopSceneMode.Animation && _animController is not null)
        {
            var now = Stopwatch.GetTimestamp();
            var dtMs = _animLastTickTs == 0 ? 16.0 : Math.Clamp((now - _animLastTickTs) * 1000.0 / Stopwatch.Frequency, 1.0, 50.0);
            _animLastTickTs = now;
            if (_animController.HasActiveAnimations)
            {
                _animController.Advance(_arena, dtMs, _pipeline);
                if (!_animThemeCard.IsNone && _arena.IsAlive(_animThemeCard))
                {
                    _animMidBg = ColorRgba.FromPacked(_arena.GetVisualStyle(_animThemeCard).BackgroundRgba);
                }
                UpdateAnimationStatusText();
                _pipeline.RequestFrame();
            }
        }
    }

    public void Unmount()
    {
        if (_pipeline is not null)
        {
            if (ReferenceEquals(_pipeline.Animations, _animController))
            {
                _pipeline.Animations = null;
            }
            for (var i = 0; i < _decoratedNodes.Count; i++)
            {
                var node = _decoratedNodes[i];
                if (node.IsNone) continue;
                _pipeline.SetNodeTextStyle(node, null);
                _pipeline.SetNodeTransform(node, null);
                _pipeline.SetNodeClip(node, false);
                _pipeline.SetNodeBoxShadow(node, null);
                _pipeline.SetNodeBackgroundGradient(node, null);
                _pipeline.SetRowBaselineAlign(node, false);
            }
        }

        _decoratedNodes.Clear();
        _animController?.Clear();
        _animController = null;
        _animCoordinator = null;
        _animStyleCache = null;
        OverlayPaint = null;

        if (_arena is not null && !_sceneRoot.IsNone && _arena.IsAlive(_sceneRoot))
        {
            _arena.DestroySubtree(_sceneRoot);
        }

        _sceneRoot = NodeId.None;
        _typoBaselineRow = NodeId.None;
        _typoMonoBadge = NodeId.None;
        _typoTelemetryText = NodeId.None;
        _rbStatic1 = NodeId.None;
        _rbStatic2 = NodeId.None;
        _rbStatic3 = NodeId.None;
        _rbDynamicCard = NodeId.None;
        _rbDynamicSub = NodeId.None;
        _rbAutoBtn = NodeId.None;
        _animCard = NodeId.None;
        _animThemeCard = NodeId.None;
        _animStatusText = NodeId.None;
        _activeMode = null;
    }

    private void TrackDecorated(NodeId node)
    {
        if (!node.IsNone) _decoratedNodes.Add(node);
    }

    private static NodeId CreateSceneRoot(NodeArena arena, NodeId hostNode, string name, in ResolvedTheme theme, float padding = 18f, float gap = 12f)
    {
        var root = arena.CreateNode(ElementTag.Div, name);
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration
        {
            FlexGrow = 1f,
            Padding = EdgeInsets.All(padding),
            Gap = gap,
            Background = theme.Alias.ColorBgLayout
        });
        arena.AppendChild(hostNode, root);
        return root;
    }

    // ---- 1. Text Measure Scene (--text-measure-test) ----

    private void MountTextMeasureScene(NodeArena arena, NodeId hostNode, RenderFramePipeline pipeline, IRenderBackend backend, in ResolvedTheme theme)
    {
        var isDark = theme.Alias.Map.IsDark;
        var cardBg = theme.Alias.ColorBgContainer;
        var borderCol = theme.Alias.ColorBorderSecondary;
        var textCol = theme.Alias.ColorText;
        var subCol = theme.Alias.ColorTextSecondary;

        _sceneRoot = CreateSceneRoot(arena, hostNode, "InteractiveTextMeasureRoot", in theme, padding: 22f, gap: 16f);

        var header = arena.CreateNode(ElementTag.Text, "TextMeasureTitle");
        StyleResolver.SetInlineStyle(arena, header, new StyleDeclaration { FontSize = 18f, Color = textCol });
        pipeline.SetNodeTextStyle(header, new TextParagraphStyle { FontWeight = 700 });
        TrackDecorated(header);
        arena.SetText(header, "Proportional Native Text Metrics & Multi-Line Wrapping (--text-measure-test)");
        arena.AppendChild(_sceneRoot, header);

        var row = arena.CreateNode(ElementTag.Div, "ProportionalRow");
        StyleResolver.SetInlineStyle(arena, row, new StyleDeclaration { IsFlexRow = true, Height = 44f, Gap = 16f, AlignItems = (byte)AlignItems.Center });
        arena.AppendChild(_sceneRoot, row);

        NodeId AddBox(NodeId parent, string name, string text, float fontSize, string bgHex)
        {
            var n = arena.CreateNode(ElementTag.Text, name);
            StyleResolver.SetInlineStyle(arena, n, new StyleDeclaration
            {
                FontSize = fontSize,
                Color = ColorRgba.FromHex("#FFFFFF"),
                Background = ColorRgba.FromHex(bgHex),
                Padding = EdgeInsets.Symmetric(8f, 12f),
                BorderRadius = 6f
            });
            arena.SetText(n, text);
            arena.AppendChild(parent, n);
            return n;
        }

        _ = AddBox(row, "Narrow", "iiii", 18f, "#1677FF");
        _ = AddBox(row, "Wide", "WWWW", 18f, "#722ED1");
        _ = AddBox(row, "Mixed", "WowUI 中文排版度量 123", 18f, "#13C2C2");

        const string wrapSample = "WowUI uses Flutter Impeller ImpellerParagraph metrics for real proportional text layout and automatic multi-line wrapping in GPU mode.";
        var wrapCard = arena.CreateNode(ElementTag.Div, "WrapCard");
        StyleResolver.SetInlineStyle(arena, wrapCard, new StyleDeclaration
        {
            Width = 340f,
            Padding = EdgeInsets.All(16f),
            Gap = 8f,
            Background = cardBg,
            Border = EdgeInsets.All(1f),
            BorderColor = theme.Alias.ColorPrimary,
            BorderRadius = 8f
        });
        arena.AppendChild(_sceneRoot, wrapCard);

        var wrappedNode = arena.CreateNode(ElementTag.Text, "WrappedParagraph");
        StyleResolver.SetInlineStyle(arena, wrappedNode, new StyleDeclaration
        {
            FontSize = 15f,
            Color = textCol,
            Background = isDark ? ColorRgba.FromHex("#262626") : ColorRgba.FromHex("#F5F7FA"),
            Padding = EdgeInsets.All(10f),
            BorderRadius = 6f
        });
        arena.SetText(wrappedNode, wrapSample);
        arena.AppendChild(wrapCard, wrappedNode);

        var afterWrapped = AddBox(wrapCard, "AfterWrapped", "Positioned cleanly below wrapped paragraph.", 13f, "#389E0D");
        _ = afterWrapped;

        var measurer = pipeline.TextMeasurer;
        var narrowM = measurer.Measure(new TextMeasureRequest("iiii", 18f));
        var wideM = measurer.Measure(new TextMeasureRequest("WWWW", 18f));
        var mixedM = measurer.Measure(new TextMeasureRequest("WowUI 中文排版度量 123", 18f));
        var wrapM = measurer.Measure(new TextMeasureRequest(wrapSample, 15f, 288f));

        var summaryCard = arena.CreateNode(ElementTag.Div, "TextMeasureSummary");
        StyleResolver.SetInlineStyle(arena, summaryCard, new StyleDeclaration
        {
            Padding = EdgeInsets.All(14f),
            Gap = 6f,
            Background = cardBg,
            Border = EdgeInsets.All(1f),
            BorderColor = borderCol,
            BorderRadius = 8f
        });
        arena.AppendChild(_sceneRoot, summaryCard);

        var summary = arena.CreateNode(ElementTag.Text, "TextMeasureSummaryLine");
        StyleResolver.SetInlineStyle(arena, summary, new StyleDeclaration { FontSize = 13f, Color = subCol });
        arena.SetText(summary, FormattableString.Invariant(
            $"NativeBacked={measurer.IsNativeBacked} ({backend.BackendName}) | \"iiii\"={narrowM.Width:F1}px vs \"WWWW\"={wideM.Width:F1}px | Mixed={mixedM.Width:F1}px (baseline={mixedM.AlphabeticBaseline:F1}px) | Wrapped(288px): {wrapM.LineCount} lines, H={wrapM.Height:F1}px"));
        arena.AppendChild(summaryCard, summary);
    }

    // ---- 2. Typography Scene (--text-typography-test) ----

    private void MountTypographyScene(NodeArena arena, NodeId hostNode, RenderFramePipeline pipeline, IRenderBackend backend, in ResolvedTheme theme)
    {
        var isDark = theme.Alias.Map.IsDark;
        var cardBg = theme.Alias.ColorBgContainer;
        var borderCol = theme.Alias.ColorBorderSecondary;
        var textCol = theme.Alias.ColorText;
        var subCol = theme.Alias.ColorTextSecondary;
        var wellBg = isDark ? ColorRgba.FromHex("#141414") : ColorRgba.FromHex("#F5F7FA");

        _sceneRoot = CreateSceneRoot(arena, hostNode, "InteractiveTypographyRoot", in theme, padding: 18f, gap: 12f);

        NodeId CreateSectionCard(string name, string header, float height)
        {
            var card = arena.CreateNode(ElementTag.Div, name);
            StyleResolver.SetInlineStyle(arena, card, new StyleDeclaration
            {
                Height = height,
                Padding = EdgeInsets.Symmetric(12f, 16f),
                Border = EdgeInsets.All(1f),
                Gap = 8f,
                Background = cardBg,
                BorderColor = borderCol,
                BorderRadius = 8f
            });
            arena.AppendChild(_sceneRoot, card);

            var title = arena.CreateNode(ElementTag.Text, $"{name}_Header");
            StyleResolver.SetInlineStyle(arena, title, new StyleDeclaration { FontSize = 13f, Color = subCol });
            arena.SetText(title, header);
            pipeline.SetNodeTextStyle(title, new TextParagraphStyle { FontWeight = 600 });
            TrackDecorated(title);
            arena.AppendChild(card, title);
            return card;
        }

        // 1. Baseline Alignment
        var baselineCard = CreateSectionCard("TypoBaselineCard", "1. Baseline Alignment (Mixed Sizes & CJK+Latin FlexRow — cyan line = shared alphabetic baseline)", 110f);
        _typoBaselineRow = arena.CreateNode(ElementTag.Div, "TypoBaselineRow");
        StyleResolver.SetInlineStyle(arena, _typoBaselineRow, new StyleDeclaration
        {
            IsFlexRow = true,
            Height = 56f,
            Gap = 18f,
            AlignItems = 4 // Baseline
        });
        arena.AppendChild(baselineCard, _typoBaselineRow);

        var impeller = backend as ImpellerRenderBackend;
        NodeId AddRowItem(string name, string text, float fontSize, ColorRgba color, TextParagraphStyle? style = null, ColorRgba? bg = null)
        {
            var n = arena.CreateNode(ElementTag.Text, name);
            var pad = bg.HasValue ? EdgeInsets.Symmetric(3f, 8f) : EdgeInsets.Zero;
            var measured = impeller is not null
                ? impeller.MeasureRichText(text, fontSize, float.PositiveInfinity, style)
                : ToRichMetrics(pipeline.TextMeasurer.Measure(new TextMeasureRequest(text, fontSize)));
            var decl = new StyleDeclaration
            {
                FontSize = fontSize,
                Color = color,
                Width = MathF.Ceiling(measured.Width) + pad.Horizontal + 2f,
                Height = MathF.Ceiling(measured.Height) + pad.Vertical,
                Padding = pad
            };
            if (bg.HasValue)
            {
                decl.Background = bg.Value;
                decl.BorderRadius = 4f;
            }
            StyleResolver.SetInlineStyle(arena, n, decl);
            arena.SetText(n, text);
            if (style is not null)
            {
                pipeline.SetNodeTextStyle(n, style);
                TrackDecorated(n);
            }
            arena.AppendChild(_typoBaselineRow, n);
            return n;
        }

        _ = AddRowItem("BigLatin", "WowUI", 34f, ColorRgba.FromHex("#1677FF"), new TextParagraphStyle { FontWeight = 700 });
        _ = AddRowItem("MediumCjk", "中英文基线对齐", 18f, textCol, new TextParagraphStyle { FontWeight = 400 });
        _ = AddRowItem("ItalicMixed", "Typography 排版", 24f, ColorRgba.FromHex("#D48806"), new TextParagraphStyle { FontStyle = TextFontStyle.Italic });
        _typoMonoBadge = AddRowItem("MonoBadge", "v1.0-AOT", 13f, ColorRgba.FromHex("#52C41A"), new TextParagraphStyle { FontFamily = "monospace" }, isDark ? ColorRgba.FromHex("#162312") : ColorRgba.FromHex("#F6FFED"));
        _ = AddRowItem("SmallCjk", "小字号注释", 12f, subCol);

        // 2. Multi-Style TextSpanRun
        var spansCard = CreateSectionCard("TypoSpansCard", "2. Multi-Style TextSpanRun (Color / Weight / Size / Italic / Highlight / Decorations / Fallback Chain)", 98f);
        var richNode = arena.CreateNode(ElementTag.Text, "TypoRichSpans");
        StyleResolver.SetInlineStyle(arena, richNode, new StyleDeclaration { FontSize = 16f, Color = textCol });
        var richStyle = new TextParagraphStyle
        {
            Spans =
            [
                new("WowUI ", ColorRgba: ColorRgba.FromHex("#1677FF").Packed, FontSize: 24f, FontWeight: 700),
                new("多样式富文本 ", ColorRgba: textCol.Packed, FontSize: 18f, FontWeight: 400),
                new("Italic 斜体 ", ColorRgba: ColorRgba.FromHex("#D48806").Packed, FontSize: 18f, FontWeight: 400, FontStyle: TextFontStyle.Italic),
                new(" Bold 700 ", ColorRgba: ColorRgba.FromHex("#52C41A").Packed, FontSize: 15f, FontWeight: 700, BackgroundRgba: (isDark ? ColorRgba.FromHex("#1B3813") : ColorRgba.FromHex("#F6FFED")).Packed),
                new("  "),
                new("Deprecated", ColorRgba: ColorRgba.FromHex("#FF4D4F").Packed, FontSize: 15f, Decorations: TextDecorations.LineThrough),
                new("  "),
                new("中文 + English Underline", ColorRgba: ColorRgba.FromHex("#1677FF").Packed, FontSize: 16f, Decorations: TextDecorations.Underline),
                new("  "),
                new("const ok = true; // 回退链", ColorRgba: ColorRgba.FromHex("#722ED1").Packed, FontSize: 14f, FontFamily: "monospace")
            ]
        };
        pipeline.SetNodeTextStyle(richNode, richStyle);
        TrackDecorated(richNode);
        arena.AppendChild(spansCard, richNode);

        // 3. Ellipsis & maxLines
        var ellipsisCard = CreateSectionCard("TypoEllipsisCard", "3. Ellipsis (\"...\") & maxLines (1-line and 2-line CJK+Latin truncation)", 134f);
        var ellipsisRow = arena.CreateNode(ElementTag.Div, "TypoEllipsisRow");
        StyleResolver.SetInlineStyle(arena, ellipsisRow, new StyleDeclaration { IsFlexRow = true, Height = 82f, Gap = 16f });
        arena.AppendChild(ellipsisCard, ellipsisRow);

        var primaryColor = theme.Alias.ColorPrimary;
        void AddEllipsisBox(string name, string label, string content, uint maxLines, TextSpanRun[]? spans = null)
        {
            var box = arena.CreateNode(ElementTag.Div, name);
            StyleResolver.SetInlineStyle(arena, box, new StyleDeclaration
            {
                FlexGrow = 1f,
                Height = 78f,
                Padding = EdgeInsets.Symmetric(8f, 12f),
                Border = EdgeInsets.All(1f),
                Gap = 4f,
                Background = wellBg,
                BorderColor = borderCol,
                BorderRadius = 6f
            });
            arena.AppendChild(ellipsisRow, box);

            var lbl = arena.CreateNode(ElementTag.Text, $"{name}_Lbl");
            StyleResolver.SetInlineStyle(arena, lbl, new StyleDeclaration { FontSize = 12f, Color = primaryColor });
            arena.SetText(lbl, label);
            arena.AppendChild(box, lbl);

            var txt = arena.CreateNode(ElementTag.Text, $"{name}_Txt");
            StyleResolver.SetInlineStyle(arena, txt, new StyleDeclaration { FontSize = 15f, Color = textCol });
            if (spans is null) arena.SetText(txt, content);
            pipeline.SetNodeTextStyle(txt, new TextParagraphStyle { MaxLines = maxLines, Ellipsis = "...", Spans = spans });
            TrackDecorated(txt);
            arena.AppendChild(box, txt);
        }

        AddEllipsisBox("TypoEllipsis1", "maxLines = 1, ellipsis = \"...\"", "WowUI 原生 GPU 文本排版引擎支持中英文混排自动换行、最大行数限制以及超出宽度的省略号截断演示文本 (Single-line Ellipsis)", maxLines: 1);
        AddEllipsisBox("TypoEllipsis2", "maxLines = 2, ellipsis = \"...\" (multi-style CJK+Latin)", string.Empty, maxLines: 2, spans:
        [
            new("Multi-style 2-line: ", ColorRgba: ColorRgba.FromHex("#D48806").Packed, FontSize: 15f, FontWeight: 700),
            new("这是第二组多样式富文本截断测试，结合了 Latin English words 与中文汉字排版，用于在固定两行内稳定显示省略号并避免溢出容器边界，后面还有更多会被截断的文本内容。", ColorRgba: textCol.Packed, FontSize: 15f)
        ]);

        // 4. Font Registry Telemetry Card
        var telemetryCard = CreateSectionCard("TypoFontCard", "4. Configurable Font Registration & Lazy CJK / Emoji Telemetry (click \"Fonts\" in top bar to load live)", 90f);
        _typoTelemetryText = arena.CreateNode(ElementTag.Text, "TypoFontTelemetry");
        StyleResolver.SetInlineStyle(arena, _typoTelemetryText, new StyleDeclaration { FontSize = 13.5f, Color = ColorRgba.FromHex("#52C41A") });
        arena.SetText(_typoTelemetryText, FormatFontTelemetry(backend));
        arena.AppendChild(telemetryCard, _typoTelemetryText);

        OverlayPaint = dl =>
        {
            if (_arena is null || _typoBaselineRow.IsNone || !_arena.IsAlive(_typoBaselineRow)) return;
            var rowBox = _arena.GetBoxModel(_typoBaselineRow).ContentBox;
            if (rowBox.Width <= 0f) return;
            var bigM = impeller is not null
                ? impeller.MeasureRichText("WowUI", 34f, float.PositiveInfinity, new TextParagraphStyle { FontWeight = 700 })
                : ToRichMetrics(pipeline.TextMeasurer.Measure(new TextMeasureRequest("WowUI", 34f)));
            var cjkM = impeller is not null
                ? impeller.MeasureRichText("中英文基线对齐", 18f, float.PositiveInfinity, new TextParagraphStyle { FontWeight = 400 })
                : ToRichMetrics(pipeline.TextMeasurer.Measure(new TextMeasureRequest("中英文基线对齐", 18f)));
            var italM = impeller is not null
                ? impeller.MeasureRichText("Typography 排版", 24f, float.PositiveInfinity, new TextParagraphStyle { FontStyle = TextFontStyle.Italic })
                : ToRichMetrics(pipeline.TextMeasurer.Measure(new TextMeasureRequest("Typography 排版", 24f)));
            var monoM = impeller is not null
                ? impeller.MeasureRichText("v1.0-AOT", 13f, float.PositiveInfinity, new TextParagraphStyle { FontFamily = "monospace" })
                : ToRichMetrics(pipeline.TextMeasurer.Measure(new TextMeasureRequest("v1.0-AOT", 13f)));
            var monoTopInset = !_typoMonoBadge.IsNone && _arena.IsAlive(_typoMonoBadge)
                ? _arena.GetBoxModel(_typoMonoBadge).ContentBox.Y - rowBox.Y
                : 0f;
            var shared = MathF.Max(MathF.Max(bigM.AlphabeticBaseline, cjkM.AlphabeticBaseline), MathF.Max(italM.AlphabeticBaseline, monoTopInset + monoM.AlphabeticBaseline));
            dl.DrawRect(new LayoutRect(rowBox.X, rowBox.Y + shared, rowBox.Width, 1.5f), ColorRgba.FromHex("#13C2C2").Packed);
        };
    }

    private static RichTextMetrics ToRichMetrics(in TextMetrics m)
        => new(m.Width, m.Height, m.AlphabeticBaseline, m.Height, m.LineCount, m.Width, m.Width, DidExceedMaxLines: false);

    private static string FormatFontTelemetry(IRenderBackend? backend)
    {
        if (backend is not ImpellerRenderBackend impeller)
        {
            return $"Backend={backend?.BackendName ?? "Headless"} | Font metrics available on Impeller GPU backend";
        }

        var metrics = impeller.GetFontRegistryMetrics();
        return FormattableString.Invariant(
            $"Registered={impeller.RegisteredFontCount} | Deferred={impeller.DeferredFontCount} | CJK={impeller.IsCjkFontLoaded} | Emoji={impeller.IsEmojiFontLoaded} | Startup={metrics.StartupBytesLoaded / (1024.0 * 1024.0):F2}MB ({metrics.StartupReadMs + metrics.StartupRegisterMs:F1}ms) | Lazy=+{metrics.LazyBytesLoaded / (1024.0 * 1024.0):F2}MB ({metrics.LazyLoadMs:F1}ms) | Families=[{string.Join(", ", impeller.RegisteredFontFamilies)}]");
    }

    // ---- 3. RepaintBoundary Scene (--repaint-boundary-test) ----

    private void MountRepaintBoundaryScene(NodeArena arena, NodeId hostNode, RenderFramePipeline pipeline, in ResolvedTheme theme)
    {
        var isDark = theme.Alias.Map.IsDark;
        var cardBg = theme.Alias.ColorBgContainer;
        var borderCol = theme.Alias.ColorBorderSecondary;
        var textCol = theme.Alias.ColorText;
        var subCol = theme.Alias.ColorTextSecondary;

        _rbMutationCount = 0;
        _rbLastTickTs = Stopwatch.GetTimestamp();
        _sceneRoot = CreateSceneRoot(arena, hostNode, "InteractiveRepaintBoundaryRoot", in theme, padding: 22f, gap: 14f);

        var controls = arena.CreateNode(ElementTag.Div, "RbControlsRow");
        StyleResolver.SetInlineStyle(arena, controls, new StyleDeclaration { IsFlexRow = true, Height = 34f, Gap = 10f, AlignItems = (byte)AlignItems.Center });
        arena.AppendChild(_sceneRoot, controls);

        var title = arena.CreateNode(ElementTag.Text, "RbHeading");
        StyleResolver.SetInlineStyle(arena, title, new StyleDeclaration { FlexGrow = 1f, FontSize = 16f, Color = textCol });
        pipeline.SetNodeTextStyle(title, new TextParagraphStyle { FontWeight = 700 });
        TrackDecorated(title);
        arena.SetText(title, "RepaintBoundary ImpellerDisplayList Caching (--repaint-boundary-test · Toggle \"RB\" in top bar for outlines)");
        arena.AppendChild(controls, title);

        var mutateBtn = arena.CreateNode(ElementTag.Button, "RbMutateBtn");
        StyleResolver.SetInlineStyle(arena, mutateBtn, new StyleDeclaration
        {
            Height = 30f,
            Padding = EdgeInsets.Symmetric(5f, 12f),
            Background = theme.Alias.ColorPrimary,
            Color = ColorRgba.FromHex("#FFFFFF"),
            BorderRadius = 6f,
            FontSize = 12f
        });
        arena.SetText(mutateBtn, "+1 Mutate Dynamic Layer");
        arena.BindEvent(mutateBtn, EventKind.Click, MutateRepaintBoundaryDynamicLayer);
        arena.AppendChild(controls, mutateBtn);

        _rbAutoBtn = arena.CreateNode(ElementTag.Button, "RbAutoBtn");
        StyleResolver.SetInlineStyle(arena, _rbAutoBtn, new StyleDeclaration
        {
            Height = 30f,
            Padding = EdgeInsets.Symmetric(5f, 12f),
            Background = cardBg,
            Border = EdgeInsets.All(1f),
            BorderColor = theme.Alias.ColorPrimary,
            Color = textCol,
            BorderRadius = 6f,
            FontSize = 12f
        });
        arena.SetText(_rbAutoBtn, _rbAutoTick ? "Auto Tick: ON" : "Auto Tick: OFF");
        arena.BindEvent(_rbAutoBtn, EventKind.Click, () =>
        {
            _rbAutoTick = !_rbAutoTick;
            if (_arena is not null && !_rbAutoBtn.IsNone && _arena.IsAlive(_rbAutoBtn))
            {
                _arena.SetText(_rbAutoBtn, _rbAutoTick ? "Auto Tick: ON" : "Auto Tick: OFF");
            }
            _pipeline?.RequestFrame();
        });
        arena.AppendChild(controls, _rbAutoBtn);

        NodeId CreateLayerCard(string name, string cardTitle, string subtitle, ColorRgba bg, ColorRgba border, out NodeId subNode)
        {
            var card = arena.CreateNode(ElementTag.Div, name);
            arena.SetBoundaries(card, NodeBoundaryFlags.RepaintBoundary);
            StyleResolver.SetInlineStyle(arena, card, new StyleDeclaration
            {
                Height = 90f,
                Padding = EdgeInsets.All(14f),
                Border = EdgeInsets.All(1.5f),
                Gap = 6f,
                Background = bg,
                BorderColor = border,
                BorderRadius = 8f
            });
            arena.AppendChild(_sceneRoot, card);

            var t = arena.CreateNode(ElementTag.Text, $"{name}_Title");
            StyleResolver.SetInlineStyle(arena, t, new StyleDeclaration { FontSize = 16f, Color = textCol });
            pipeline.SetNodeTextStyle(t, new TextParagraphStyle { FontWeight = 600 });
            TrackDecorated(t);
            arena.SetText(t, cardTitle);
            arena.AppendChild(card, t);

            subNode = arena.CreateNode(ElementTag.Text, $"{name}_Sub");
            StyleResolver.SetInlineStyle(arena, subNode, new StyleDeclaration { FontSize = 13f, Color = subCol });
            arena.SetText(subNode, subtitle);
            arena.AppendChild(card, subNode);
            return card;
        }

        _rbStatic1 = CreateLayerCard("RbStatic1", "RepaintBoundary Layer #1 (Static)", "Cached ImpellerDisplayList — recorded once and reused across sibling updates", cardBg, borderCol, out _);
        _rbStatic2 = CreateLayerCard("RbStatic2", "RepaintBoundary Layer #2 (Static)", "Unaffected by Dynamic Layer mutations — 100% cache hit once recorded", cardBg, borderCol, out _);
        _rbStatic3 = CreateLayerCard("RbStatic3", "RepaintBoundary Layer #3 (Static)", "Composited natively via ImpellerDisplayListBuilder.DrawDisplayList()", cardBg, borderCol, out _);

        var dynamicBg = isDark ? ColorRgba.FromHex("#112A45") : ColorRgba.FromHex("#E6F4FF");
        _rbDynamicCard = CreateLayerCard("RbDynamic", "RepaintBoundary Layer #4 (Dynamic)", "Live Update #0", dynamicBg, theme.Alias.ColorPrimary, out _rbDynamicSub);
        UpdateRepaintBoundaryDynamicText();
    }

    private void MutateRepaintBoundaryDynamicLayer()
    {
        _rbMutationCount++;
        UpdateRepaintBoundaryDynamicText();
        _pipeline?.RequestFrame();
    }

    private void UpdateRepaintBoundaryDynamicText()
    {
        if (_arena is null || _pipeline is null || _rbDynamicSub.IsNone || !_arena.IsAlive(_rbDynamicSub)) return;
        var r1 = _pipeline.GetBoundaryRecordCount(_rbStatic1);
        var r2 = _pipeline.GetBoundaryRecordCount(_rbStatic2);
        var r3 = _pipeline.GetBoundaryRecordCount(_rbStatic3);
        var rDyn = _pipeline.GetBoundaryRecordCount(_rbDynamicCard);
        _arena.SetText(_rbDynamicSub, FormattableString.Invariant(
            $"Live Update #{_rbMutationCount} | Static Records=({r1},{r2},{r3}) | Dynamic Records={rDyn} | Pipeline HitRate={_pipeline.RepaintBoundaryHitRate * 100.0:F1}% ({_pipeline.RepaintBoundaryCacheHits}/{_pipeline.RepaintBoundaryCacheHits + _pipeline.RepaintBoundaryCacheMisses})"));
    }

    // ---- 4, 5, 6. Canvas Overlay Scenes (Compositor, Effects, Images) ----

    private void MountCanvasScene(NodeArena arena, NodeId hostNode, in ResolvedTheme theme, Action<DisplayList> drawCanvas960x540)
    {
        _sceneRoot = CreateSceneRoot(arena, hostNode, "InteractiveCanvasBackdrop", in theme, padding: 8f, gap: 0f);
        OverlayPaint = dl =>
        {
            if (_arena is null || _sceneRoot.IsNone || !_arena.IsAlive(_sceneRoot)) return;
            var box = _arena.GetBoxModel(_sceneRoot).ContentBox;
            if (box.Width < 16f || box.Height < 16f) return;

            var scale = MathF.Min(box.Width / 960f, box.Height / 540f);
            var drawW = 960f * scale;
            var drawH = 540f * scale;
            var offsetX = box.X + (box.Width - drawW) * 0.5f;
            var offsetY = box.Y + (box.Height - drawH) * 0.5f;

            dl.PushClipRect(box, ClipOperation.Intersect);
            dl.PushTransform(Matrix3x2.CreateScale(scale, scale) * Matrix3x2.CreateTranslation(offsetX, offsetY));
            drawCanvas960x540(dl);
            dl.PopTransform();
            dl.PopClip();
        };
    }

    internal static void PaintCompositorPanels1To3(DisplayList dl, bool drawBackdrop)
    {
        var bg = ColorRgba.FromHex("#141414").Packed;
        var panelBg = ColorRgba.FromHex("#1F1F1F").Packed;
        var panelBorder = ColorRgba.FromHex("#303030").Packed;
        var titleColor = ColorRgba.FromHex("#8C8C8C").Packed;
        var white = ColorRgba.FromHex("#FFFFFF").Packed;
        var titleStyle = new TextParagraphStyle { FontWeight = 600 };

        if (drawBackdrop)
        {
            dl.DrawRRect(new LayoutRect(0, 0, 960, 540), 10f, bg);
        }

        var q1 = new LayoutRect(20, 20, 452, 240);
        var q2 = new LayoutRect(488, 20, 452, 240);
        var q3 = new LayoutRect(20, 276, 452, 244);

        void DrawCard(LayoutRect r, string title)
        {
            dl.DrawRRect(r, 8f, panelBg);
            dl.DrawBorderRRect(r, 8f, 1f, panelBorder);
            dl.DrawText(new LayoutRect(r.X + 14, r.Y + 10, r.Width - 28, 20), title, 13f, titleColor, titleStyle);
        }

        // 1. ClipRect / ClipRRect / Difference punch-out
        DrawCard(q1, "1. ClipRect / ClipRoundedRect / Difference Clip");
        var clipRectBox = new LayoutRect(36, 60, 126, 124);
        dl.DrawRect(clipRectBox, bg);
        dl.PushClipRect(clipRectBox, ClipOperation.Intersect);
        dl.DrawRRect(new LayoutRect(16, 74, 176, 36), 6f, ColorRgba.FromHex("#1677FF").Packed);
        dl.DrawRRect(new LayoutRect(66, 98, 130, 108), 8f, ColorRgba.FromHex("#FA8C16").Packed);
        dl.DrawText(new LayoutRect(42, 82, 260, 24), "Clipped Sharp 裁剪矩形边界截断测试", 14f, white);
        dl.PopClip();
        dl.DrawBorderRRect(clipRectBox, 0f, 1.5f, ColorRgba.FromHex("#13C2C2").Packed);
        dl.DrawText(new LayoutRect(36, 192, 130, 18), "ClipRect (Intersect)", 12f, ColorRgba.FromHex("#13C2C2").Packed);

        var clipRRectBox = new LayoutRect(182, 60, 126, 124);
        dl.DrawRRect(clipRRectBox, 26f, bg);
        dl.PushClipRRect(clipRRectBox, 26f, ClipOperation.Intersect);
        dl.DrawRect(new LayoutRect(168, 52, 154, 62), ColorRgba.FromHex("#52C41A").Packed);
        dl.DrawRect(new LayoutRect(168, 124, 154, 72), ColorRgba.FromHex("#722ED1").Packed);
        dl.DrawText(new LayoutRect(188, 102, 180, 24), "Rounded r=26 圆角裁剪", 13f, white);
        dl.PopClip();
        dl.DrawBorderRRect(clipRRectBox, 26f, 1.5f, ColorRgba.FromHex("#95DE64").Packed);
        dl.DrawText(new LayoutRect(180, 192, 136, 18), "ClipRRect (r=26)", 12f, ColorRgba.FromHex("#95DE64").Packed);

        var diffOuter = new LayoutRect(328, 60, 126, 124);
        var diffHole = new LayoutRect(361, 93, 60, 58);
        dl.PushClipRRect(diffHole, 18f, ClipOperation.Difference);
        dl.DrawRRect(diffOuter, 14f, ColorRgba.FromHex("#FAAD14").Packed);
        dl.PopClip();
        dl.DrawBorderRRect(diffHole, 18f, 1f, white);
        dl.DrawText(new LayoutRect(328, 192, 132, 18), "Difference Punch-out", 12f, ColorRgba.FromHex("#FAAD14").Packed);

        // 2. SaveLayer Group Opacity vs Per-Element Alpha
        DrawCard(q2, "2. SaveLayer Group Opacity (0.50) vs Per-Element Alpha (0.50)");
        dl.PushSaveLayer(new LayoutRect(508, 58, 180, 140), 0.50f);
        dl.DrawRRect(new LayoutRect(516, 68, 96, 84), 8f, ColorRgba.FromHex("#FF4D4F").Packed);
        dl.DrawRRect(new LayoutRect(560, 96, 96, 84), 8f, ColorRgba.FromHex("#1677FF").Packed);
        dl.PopSaveLayer();
        dl.DrawText(new LayoutRect(514, 190, 196, 36), "SaveLayer (0.50)\nClean blue overlap (no bleed)", 12f, ColorRgba.FromHex("#69B1FF").Packed);

        dl.DrawRRect(new LayoutRect(722, 68, 96, 84), 8f, new ColorRgba(255, 77, 79, 128).Packed);
        dl.DrawRRect(new LayoutRect(766, 96, 96, 84), 8f, new ColorRgba(22, 119, 255, 128).Packed);
        dl.DrawText(new LayoutRect(720, 190, 200, 36), "Per-Element Alpha (0.50)\nRed bleeds through (purple)", 12f, ColorRgba.FromHex("#FF7875").Packed);

        // 3. 2D Matrix3x2 Transforms
        DrawCard(q3, "3. Arbitrary 2D Matrix3x2 Transforms (Rotate / Skew / Scale+Rotate)");
        static Matrix3x2 AroundCenter(LayoutRect r, Matrix3x2 m)
        {
            var cx = r.X + r.Width * 0.5f;
            var cy = r.Y + r.Height * 0.5f;
            return Matrix3x2.CreateTranslation(-cx, -cy) * m * Matrix3x2.CreateTranslation(cx, cy);
        }

        var rotRect = new LayoutRect(46, 342, 118, 66);
        dl.PushTransform(AroundCenter(rotRect, Matrix3x2.CreateRotation(-14f * MathF.PI / 180f)));
        dl.DrawRRect(rotRect, 8f, ColorRgba.FromHex("#1677FF").Packed);
        dl.DrawBorderRRect(rotRect, 8f, 1.5f, white);
        dl.DrawText(new LayoutRect(rotRect.X + 12, rotRect.Y + 22, rotRect.Width - 16, 24), "Rotate -14°", 14f, white, titleStyle);
        dl.PopTransform();

        var skewRect = new LayoutRect(194, 342, 118, 66);
        dl.PushTransform(AroundCenter(skewRect, Matrix3x2.CreateSkew(-0.28f, 0f)));
        dl.DrawRRect(skewRect, 6f, ColorRgba.FromHex("#D48806").Packed);
        dl.DrawBorderRRect(skewRect, 6f, 1.5f, ColorRgba.FromHex("#FFE58F").Packed);
        dl.DrawText(new LayoutRect(skewRect.X + 10, skewRect.Y + 22, skewRect.Width - 12, 24), "Skew 斜切", 14f, white, titleStyle);
        dl.PopTransform();

        var comboRect = new LayoutRect(334, 342, 114, 66);
        var comboMatrix = Matrix3x2.CreateScale(1.12f, 0.86f) * Matrix3x2.CreateRotation(16f * MathF.PI / 180f);
        dl.PushTransform(AroundCenter(comboRect, comboMatrix));
        dl.DrawRRect(comboRect, 10f, ColorRgba.FromHex("#722ED1").Packed);
        dl.DrawBorderRRect(comboRect, 10f, 1.5f, ColorRgba.FromHex("#D3ADF7").Packed);
        dl.DrawText(new LayoutRect(comboRect.X + 8, comboRect.Y + 22, comboRect.Width - 10, 24), "Scale+Rot", 14f, white, titleStyle);
        dl.PopTransform();

        dl.DrawText(new LayoutRect(36, 468, 420, 36), "ImpellerDisplayListBuilder.Transform(Matrix4x4) + Pivot-centered Matrix3x2", 12f, ColorRgba.FromHex("#A6A6A6").Packed);
    }

    private void PaintCompositorOverlay(DisplayList dl)
    {
        PaintCompositorPanels1To3(dl, drawBackdrop: true);

        var q4 = new LayoutRect(488, 276, 452, 244);
        dl.DrawRRect(q4, 8f, ColorRgba.FromHex("#1F1F1F").Packed);
        dl.DrawBorderRRect(q4, 8f, 1f, ColorRgba.FromHex("#303030").Packed);
        dl.DrawText(new LayoutRect(q4.X + 14, q4.Y + 10, q4.Width - 28, 20), "4. DisplayList IR Compositor Capabilities", 13f, ColorRgba.FromHex("#8C8C8C").Packed, new TextParagraphStyle { FontWeight = 600 });

        var execLabel = _backend is ImpellerRenderBackend imp ? $"{imp.ExecutionMode} · {imp.ActiveVulkanPresentMode}" : (_backend?.BackendName ?? "Headless");
        dl.DrawRichText(
            new LayoutRect(504, 326, 420, 170),
            [
                new TextSpanRun($"Live Backend: {execLabel}\n", ColorRgba.FromHex("#69B1FF").Packed, 14.5f, 700),
                new TextSpanRun("Synchronized DisplayList IR Commands:\n", ColorRgba.FromHex("#FAAD14").Packed, 13.5f, 600),
                new TextSpanRun("• PushClipRect / PushClipRRect (Intersect & Difference)\n• PushSaveLayer / PopSaveLayer (Offscreen Group Opacity)\n• PushTransformMatrix (Full 6-float Matrix3x2)\n• Rich TextParagraphStyle + TextSpanRun UTF-8\n", ColorRgba.FromHex("#D9D9D9").Packed, 13f),
                new TextSpanRun("Switch Theme, Threading, or F12 live in the top bar!", ColorRgba.FromHex("#52C41A").Packed, 13.5f, 700)
            ],
            defaultFontSize: 13.5f,
            defaultColorRgba: ColorRgba.FromHex("#FFFFFF").Packed);
    }

    internal static void PaintEffectsPanelsBase(DisplayList dl, in ResolvedTheme lightTheme, out LinearGradientBrush grad135)
    {
        var white = ColorRgba.FromHex("#FFFFFF").Packed;
        var darkText = ColorRgba.FromHex("#1F1F1F").Packed;
        var mutedLight = ColorRgba.FromHex("#595959").Packed;
        var boldStyle = new TextParagraphStyle { FontWeight = 600 };

        dl.DrawRect(new LayoutRect(0, 0, 960, 266), ColorRgba.FromHex("#F5F5F5").Packed);
        dl.DrawRect(new LayoutRect(0, 266, 960, 274), ColorRgba.FromHex("#141414").Packed);

        // 1. Multi-Layer AntD Elevation Shadows
        dl.DrawText(new LayoutRect(24, 14, 440, 22), "1. Multi-Layer AntD Elevation Box-Shadows (Light Surface)", 14f, darkText, boldStyle);

        var card1a = new LayoutRect(24, 52, 132, 176);
        dl.DrawBoxShadows(card1a, 12f, lightTheme.Alias.BoxShadowTertiary);
        dl.DrawRRect(card1a, 12f, white);
        dl.DrawBorderRRect(card1a, 12f, 1f, ColorRgba.FromHex("#F0F0F0").Packed);
        dl.DrawText(new LayoutRect(card1a.X + 12, card1a.Y + 18, 108, 44), "AntD\nTertiary\n3-Layer", 13f, darkText, boldStyle);
        dl.DrawText(new LayoutRect(card1a.X + 12, card1a.Y + 128, 108, 36), "Subtle Card\nElevation", 11f, mutedLight);

        var card1b = new LayoutRect(176, 52, 132, 176);
        dl.DrawBoxShadows(card1b, 12f, lightTheme.Alias.BoxShadow);
        dl.DrawRRect(card1b, 12f, white);
        dl.DrawText(new LayoutRect(card1b.X + 12, card1b.Y + 18, 108, 44), "AntD\nBoxShadow\n3-Layer", 13f, darkText, boldStyle);
        dl.DrawText(new LayoutRect(card1b.X + 12, card1b.Y + 128, 108, 36), "0 6 16 / 0 3 6 -4\n0 9 28 8", 11f, mutedLight);

        var card1c = new LayoutRect(328, 52, 132, 176);
        ReadOnlySpan<BoxShadowEffect> strongElev =
        [
            new(0f, 14f, 24f, -2f, new ColorRgba(0, 0, 0, 120).Packed),
            new(0f, 6f, 10f, 2f, new ColorRgba(22, 119, 255, 64).Packed)
        ];
        dl.DrawBoxShadows(card1c, 14f, strongElev);
        dl.DrawRRect(card1c, 14f, white);
        dl.DrawText(new LayoutRect(card1c.X + 12, card1c.Y + 18, 108, 44), "Elevated\nSpread +\nBlue Tint", 13f, darkText, boldStyle);
        dl.DrawText(new LayoutRect(card1c.X + 12, card1c.Y + 128, 108, 36), "y=14 blur=24\nspread=-2/+2", 11f, mutedLight);

        // 2. Inset Shadows & Combined Outer + Inset
        dl.DrawText(new LayoutRect(496, 14, 440, 22), "2. Inset Shadows & Combined Outer + Inset Layers", 14f, darkText, boldStyle);

        var card2a = new LayoutRect(496, 52, 136, 176);
        dl.DrawRRect(card2a, 14f, white);
        dl.DrawBoxShadow(card2a, 14f, new BoxShadowEffect(0f, 10f, 18f, 2f, new ColorRgba(0, 0, 0, 140).Packed, Inset: true));
        dl.DrawBorderRRect(card2a, 14f, 1f, ColorRgba.FromHex("#D9D9D9").Packed);
        dl.DrawText(new LayoutRect(card2a.X + 12, card2a.Y + 44, 112, 44), "Inset Well\nTop Shadow", 13f, darkText, boldStyle);
        dl.DrawText(new LayoutRect(card2a.X + 12, card2a.Y + 132, 112, 36), "inset 0 10 18 2\nrgba(0,0,0,.55)", 11f, mutedLight);

        var card2b = new LayoutRect(648, 52, 136, 176);
        dl.DrawRRect(card2b, 16f, ColorRgba.FromHex("#F0F5FF").Packed);
        dl.DrawBoxShadow(card2b, 16f, new BoxShadowEffect(0f, 0f, 22f, 4f, new ColorRgba(22, 119, 255, 190).Packed, Inset: true));
        dl.DrawBorderRRect(card2b, 16f, 1.5f, ColorRgba.FromHex("#69B1FF").Packed);
        dl.DrawText(new LayoutRect(card2b.X + 12, card2b.Y + 64, 112, 56), "Inset\nBlue Glow", 13f, ColorRgba.FromHex("#0958D9").Packed, boldStyle);
        dl.DrawText(new LayoutRect(card2b.X + 12, card2b.Y + 128, 112, 36), "inset 0 0 22 4\n#1677FF", 11f, mutedLight);

        var card2c = new LayoutRect(800, 52, 136, 176);
        var combinedCss = BoxShadowEffect.ParseCss("0 10px 22px 0px rgba(114, 46, 209, 0.35), inset 0 6px 12px 0px rgba(114, 46, 209, 0.30)");
        dl.DrawBoxShadow(card2c, 16f, in combinedCss[0]);
        dl.DrawRRect(card2c, 16f, white);
        dl.DrawBoxShadow(card2c, 16f, in combinedCss[1]);
        dl.DrawText(new LayoutRect(card2c.X + 12, card2c.Y + 64, 112, 56), "Outer +\nInset CSS", 13f, ColorRgba.FromHex("#531DAB").Packed, boldStyle);
        dl.DrawText(new LayoutRect(card2c.X + 12, card2c.Y + 128, 112, 36), "CSS Parser\n2 Layers", 11f, mutedLight);

        // 3. Colored Glows & Multi-Stop Linear Gradients
        dl.DrawText(new LayoutRect(24, 280, 440, 22), "3. Colored Glow Shadows & Multi-Stop Linear Gradients", 14f, white, boldStyle);

        var card3a = new LayoutRect(28, 316, 204, 92);
        ReadOnlySpan<BoxShadowEffect> neonGlow =
        [
            new(0f, 0f, 26f, 4f, new ColorRgba(22, 119, 255, 220).Packed),
            new(0f, 8f, 18f, 0f, new ColorRgba(114, 46, 209, 180).Packed)
        ];
        grad135 = LinearGradientBrush.Parse("linear-gradient(135deg, #1677FF 0%, #722ED1 52%, #EB2F96 100%)");
        dl.DrawBoxShadows(card3a, 14f, neonGlow);
        dl.DrawLinearGradientRRect(card3a, 14f, grad135);
        dl.DrawText(new LayoutRect(card3a.X + 14, card3a.Y + 16, 176, 24), "135deg + Neon Glow", 14f, white, boldStyle);
        dl.DrawText(new LayoutRect(card3a.X + 14, card3a.Y + 46, 176, 30), "#1677FF -> #722ED1 -> #EB2F96", 11f, white);

        var card3b = new LayoutRect(252, 316, 204, 92);
        var gradSunset = LinearGradientBrush.Parse("linear-gradient(to right, #FA541C 0%, #FAAD14 50%, #52C41A 100%)");
        dl.DrawBoxShadow(card3b, 14f, new BoxShadowEffect(0f, 4f, 18f, 0f, new ColorRgba(250, 140, 22, 150).Packed));
        dl.DrawLinearGradientRRect(card3b, 14f, gradSunset);
        dl.DrawText(new LayoutRect(card3b.X + 14, card3b.Y + 16, 176, 24), "to right (3 Stops)", 14f, darkText, boldStyle);
        dl.DrawText(new LayoutRect(card3b.X + 14, card3b.Y + 46, 176, 30), "#FA541C -> #FAAD14 -> #52C41A", 11f, darkText);

        var card3c = new LayoutRect(28, 428, 428, 86);
        var gradDiag = LinearGradientBrush.Parse("linear-gradient(to bottom right, #13C2C2 0%, #1677FF 55%, #002C8C 100%)");
        dl.DrawBoxShadow(card3c, 12f, new BoxShadowEffect(0f, 6f, 20f, 0f, new ColorRgba(19, 194, 194, 120).Packed));
        dl.DrawLinearGradientRRect(card3c, 12f, gradDiag);
        dl.DrawText(new LayoutRect(card3c.X + 16, card3c.Y + 16, 396, 24), "to bottom right Diagonal (Cyan -> Blue -> Navy)", 14f, white, boldStyle);
        dl.DrawText(new LayoutRect(card3c.X + 16, card3c.Y + 46, 396, 24), "ImpellerColorSource.CreateLinearGradientNew + ImpellerMaskFilter.CreateBlurNew", 11f, ColorRgba.FromHex("#E6F4FF").Packed);

        // 4. Radial Gradients
        dl.DrawText(new LayoutRect(496, 280, 440, 22), "4. Radial Gradients & WebGPU WOW2 Round-Trip Parity", 14f, white, boldStyle);

        var card4a = new LayoutRect(504, 316, 124, 124);
        var gradOrb = RadialGradientBrush.Parse("radial-gradient(circle at 32% 30%, #FFFFFF 0%, #69B1FF 28%, #1677FF 62%, #001D66 100%)");
        dl.DrawBoxShadow(card4a, 62f, new BoxShadowEffect(0f, 0f, 24f, 2f, new ColorRgba(64, 150, 255, 200).Packed));
        dl.DrawRadialGradientRRect(card4a, 62f, gradOrb);

        var card4b = new LayoutRect(648, 316, 288, 124);
        var gradAurora = RadialGradientBrush.Parse("radial-gradient(circle at 25% 50%, #FAAD14 0%, #EB2F96 46%, #722ED1 82%, #1F1F1F 100%)");
        dl.DrawBoxShadow(card4b, 14f, new BoxShadowEffect(0f, 6f, 22f, 0f, new ColorRgba(235, 47, 150, 140).Packed));
        dl.DrawRadialGradientRRect(card4b, 14f, gradAurora);
        dl.DrawText(new LayoutRect(card4b.X + 16, card4b.Y + 18, 256, 24), "Radial Aurora (4 Stops)", 14f, white, boldStyle);
        dl.DrawText(new LayoutRect(card4b.X + 16, card4b.Y + 48, 256, 56), "circle at 25% 50%\n#FAAD14 -> #EB2F96 -> #722ED1", 12f, white);
    }

    private static void PaintEffectsOverlay(DisplayList dl)
    {
        var lightTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        PaintEffectsPanelsBase(dl, in lightTheme, out _);

        var boldStyle = new TextParagraphStyle { FontWeight = 600 };
        dl.DrawRRect(new LayoutRect(496, 456, 440, 58), 10f, ColorRgba.FromHex("#1F1F1F").Packed);
        dl.DrawBorderRRect(new LayoutRect(496, 456, 440, 58), 10f, 1f, ColorRgba.FromHex("#303030").Packed);
        dl.DrawText(new LayoutRect(510, 464, 412, 22), "Outer Elevation + Inset Shadows + Linear & Radial Gradients", 12f, ColorRgba.FromHex("#95DE64").Packed, boldStyle);
        dl.DrawText(new LayoutRect(510, 488, 412, 20), "Snapshot-safe DisplayList IR · Zero-Alloc Steady-State", 11f, ColorRgba.FromHex("#BFBFBF").Packed);
    }

    private void EnsureDecodedImages()
    {
        if (_pngImg is not null) return;

        var decoder = SimdCodecsImageDecoder.Default;
        var pngBytes = CreateAlphaPngBytes(160, 160);
        var jpegBytes = CreateSunsetJpegBytes(240, 140);
        var webpBytes = CreateAlphaWebpBytes(160, 160);
        var bmpBytes = CreatePatternBmpBytes(160, 120);
        var qoiBytes = CreateBadgeQoiBytes(128, 128);

        _pngBytesLen = pngBytes.Length;
        _webpBytesLen = webpBytes.Length;
        _bmpBytesLen = bmpBytes.Length;
        _qoiBytesLen = qoiBytes.Length;

        _pngImg = decoder.Decode(pngBytes, premultiplyAlpha: true);
        _jpegImg = decoder.Decode(jpegBytes, premultiplyAlpha: true);
        _webpImg = decoder.Decode(webpBytes, premultiplyAlpha: true);
        _bmpImg = decoder.Decode(bmpBytes, premultiplyAlpha: true);
        _qoiImg = decoder.Decode(qoiBytes, premultiplyAlpha: true);
    }

    private void PaintImagesOverlay(DisplayList dl)
    {
        if (_pngImg is null || _jpegImg is null || _webpImg is null || _bmpImg is null || _qoiImg is null) return;

        var bg = ColorRgba.FromHex("#141414").Packed;
        var panelBg = ColorRgba.FromHex("#1F1F1F").Packed;
        var panelBorder = ColorRgba.FromHex("#303030").Packed;
        var white = ColorRgba.FromHex("#FFFFFF").Packed;
        var muted = ColorRgba.FromHex("#A6A6A6").Packed;
        var boldStyle = new TextParagraphStyle { FontWeight = 600 };

        dl.DrawRRect(new LayoutRect(0, 0, 960, 540), 10f, bg);

        var q1 = new LayoutRect(20, 16, 452, 246);
        var q2 = new LayoutRect(488, 16, 452, 246);
        var q3 = new LayoutRect(20, 278, 452, 246);
        var q4 = new LayoutRect(488, 278, 452, 246);

        void DrawPanel(LayoutRect r, string title)
        {
            dl.DrawRRect(r, 10f, panelBg);
            dl.DrawBorderRRect(r, 10f, 1f, panelBorder);
            dl.DrawText(new LayoutRect(r.X + 14, r.Y + 10, r.Width - 28, 22), title, 13.5f, white, boldStyle);
        }

        // Q1: PNG Alpha
        DrawPanel(q1, "1. PNG Alpha (Premultiplied RGBA8888, Zero Dark Fringes)");
        var pngBox = new LayoutRect(36, 48, 160, 160);
        dl.DrawRect(pngBox, bg);
        for (var row = 0; row < 8; row++)
        {
            for (var col = 0; col < 8; col++)
            {
                if (col <= 3 && row >= 5) continue;
                if (((row + col) & 1) == 0)
                {
                    dl.DrawRect(new LayoutRect(pngBox.X + col * 20f, pngBox.Y + row * 20f, 20f, 20f), ColorRgba.FromHex("#2A2A2A").Packed);
                }
            }
        }
        dl.DrawImage(pngBox, KeyPng, _pngImg, ImageFit.Fill, ImageSampling.Linear);
        dl.DrawBorderRRect(pngBox, 0f, 1f, panelBorder);

        var pngAvatar = new LayoutRect(224, 54, 136, 136);
        dl.DrawBoxShadow(pngAvatar, 68f, new BoxShadowEffect(0f, 0f, 20f, 0f, new ColorRgba(22, 119, 255, 160).Packed));
        dl.DrawRRect(pngAvatar, 68f, ColorRgba.FromHex("#0F1A2E").Packed);
        dl.DrawImage(pngAvatar, KeyPng, _pngImg, ImageFit.Contain, ImageSampling.Linear, radius: 68f);
        dl.DrawText(new LayoutRect(36, 218, 420, 32), $"PNG {_pngImg.Width}x{_pngImg.Height} ({_pngBytesLen}B -> {_pngImg.ByteSize / 1024}KB GPU) | 50% Red Swatch", 11.5f, muted);

        // Q2: JPEG Fit
        DrawPanel(q2, "2. JPEG (240x140) — ImageFit.Contain vs ImageFit.Cover + Clip");
        var containBox = new LayoutRect(504, 48, 186, 160);
        dl.DrawRRect(containBox, 10f, bg);
        dl.DrawImage(containBox, KeyJpeg, _jpegImg, ImageFit.Contain, ImageSampling.Linear, radius: 10f);
        dl.DrawBorderRRect(containBox, 10f, 1.5f, ColorRgba.FromHex("#1677FF").Packed);
        dl.DrawText(new LayoutRect(504, 216, 186, 20), "ImageFit.Contain (Letterbox)", 11.5f, ColorRgba.FromHex("#69B1FF").Packed);

        var coverBox = new LayoutRect(712, 48, 212, 160);
        dl.DrawRRect(coverBox, 20f, bg);
        dl.DrawImage(coverBox, KeyJpeg, _jpegImg, ImageFit.Cover, ImageSampling.Linear, radius: 20f);
        dl.DrawBorderRRect(coverBox, 20f, 1.5f, ColorRgba.FromHex("#FAAD14").Packed);
        dl.DrawText(new LayoutRect(712, 216, 212, 20), "ImageFit.Cover + Rounded r=20", 11.5f, ColorRgba.FromHex("#FFD666").Packed);

        // Q3: WebP + BMP + QOI
        DrawPanel(q3, "3. WebP (Alpha) + BMP + QOI via Modular Sdcb.SimdCodecs 2.1.0");
        var webpBox = new LayoutRect(36, 314, 130, 130);
        dl.DrawRRect(webpBox, 14f, bg);
        dl.DrawImage(webpBox, KeyWebp, _webpImg, ImageFit.Contain, ImageSampling.Linear, radius: 14f);
        dl.DrawText(new LayoutRect(36, 454, 130, 36), $"WebP Alpha\n{_webpBytesLen}B -> {_webpImg.ByteSize / 1024}KB", 11.5f, ColorRgba.FromHex("#95DE64").Packed);

        var bmpBox = new LayoutRect(182, 314, 136, 130);
        dl.DrawImage(bmpBox, KeyBmp, _bmpImg, ImageFit.Fill, ImageSampling.Nearest, radius: 10f);
        dl.DrawBorderRRect(bmpBox, 10f, 1f, panelBorder);
        dl.DrawText(new LayoutRect(182, 454, 136, 36), $"BMP (Nearest)\n{_bmpBytesLen}B -> {_bmpImg.ByteSize / 1024}KB", 11.5f, ColorRgba.FromHex("#69B1FF").Packed);

        var qoiBox = new LayoutRect(334, 314, 122, 130);
        dl.DrawImage(qoiBox, KeyQoi, _qoiImg, ImageFit.Cover, ImageSampling.Linear, radius: 12f);
        dl.DrawBorderRRect(qoiBox, 12f, 1f, panelBorder);
        dl.DrawText(new LayoutRect(334, 454, 122, 36), $"QOI\n{_qoiBytesLen}B -> {_qoiImg.ByteSize / 1024}KB", 11.5f, ColorRgba.FromHex("#5CDBD3").Packed);

        // Q4: Live GPU Texture Cache Telemetry
        DrawPanel(q4, "4. Live GPU Texture Memory & LRU Cache Telemetry");
        var cacheStats = _backend is ImpellerRenderBackend imp ? imp.GetCacheStats() : default;
        var decodedBytes = _pngImg.ByteSize + _jpegImg.ByteSize + _webpImg.ByteSize + _bmpImg.ByteSize + _qoiImg.ByteSize;
        dl.DrawRichText(
            new LayoutRect(504, 318, 420, 192),
            [
                new TextSpanRun($"Active Decoded Images: 5 (PNG, JPEG, WebP, BMP, QOI)\n", ColorRgba.FromHex("#69B1FF").Packed, 13.5f, 700),
                new TextSpanRun($"Decoded Pixel Footprint: {decodedBytes:N0} B ({decodedBytes / 1024.0:F1} KB)\n", ColorRgba.FromHex("#95DE64").Packed, 13f, 600),
                new TextSpanRun($"GPU Cached Textures: {cacheStats.CachedTextures} ({cacheStats.TextureCacheBytes / 1024.0:F1} KB VRAM)\n", ColorRgba.FromHex("#D9D9D9").Packed, 13f),
                new TextSpanRun($"Texture Cache Hits / Misses / Evictions: {cacheStats.TextureCacheHits} / {cacheStats.TextureCacheMisses} / {cacheStats.TextureCacheEvictions}\n", ColorRgba.FromHex("#FAAD14").Packed, 13f),
                new TextSpanRun("Zero native image-codec deps · Pure managed Sdcb.SimdCodecs", ColorRgba.FromHex("#52C41A").Packed, 13f, 700)
            ],
            defaultFontSize: 13f,
            defaultColorRgba: white);
    }

    // ---- 7. Animation Scene (--animation-test) ----

    private void MountAnimationScene(NodeArena arena, NodeId hostNode, RenderFramePipeline pipeline, in ResolvedTheme theme)
    {
        var cardBg = theme.Alias.ColorBgContainer;
        var borderCol = theme.Alias.ColorBorderSecondary;
        var textCol = theme.Alias.ColorText;
        var subCol = theme.Alias.ColorTextSecondary;

        _animController = new AnimationController { TransformSink = pipeline };
        _animController.AttachToArena(arena);
        _animController.Registry.Register(new KeyframeAnimation(
            "interactive-pulse-float",
            [
                new KeyframeStop(0f) { TranslateX = 0f, TranslateY = 0f, ScaleX = 1f, ScaleY = 1f, RotationDeg = 0f, Opacity = 1f },
                new KeyframeStop(0.5f) { TranslateX = 32f, TranslateY = -6f, ScaleX = 1.07f, ScaleY = 1.07f, RotationDeg = -4.5f, Opacity = 0.84f },
                new KeyframeStop(1f) { TranslateX = 0f, TranslateY = 0f, ScaleX = 1f, ScaleY = 1f, RotationDeg = 0f, Opacity = 1f }
            ]));

        _animStyleCache = new StyleSheetCache();
        _animCoordinator = new ThemeSwitchCoordinator();
        var panelScope = ComponentStyleKey.Register("InteractiveAnimThemePanel");
        var clsSurface = CssAtomRegistry.Intern("ianim-surface");
        var clsTitle = CssAtomRegistry.Intern("ianim-title");
        var clsAccent = CssAtomRegistry.Intern("ianim-accent");
        _animCoordinator.RegisterComponentType(panelScope, (in AliasToken token) =>
        {
            var css = new StyleSheetBuilder(panelScope.ScopeId);
            css.Rule(clsSurface).Background(token.ColorBgContainer).Border(2f, token.ColorPrimary).BorderRadius(12f).Padding(16f).Gap(10f);
            css.Rule(clsTitle).Color(token.ColorText).FontSize(14.5f);
            css.Rule(clsAccent).Background(token.ColorPrimary).Color(token.ColorWhite).BorderRadius(8f).Padding(8f, 14f).FontSize(13f);
            return css.Build();
        });
        _animCoordinator.MountComponentType(panelScope);

        _sceneRoot = CreateSceneRoot(arena, hostNode, "InteractiveAnimationRoot", in theme, padding: 18f, gap: 14f);

        var controls = arena.CreateNode(ElementTag.Div, "AnimControlsRow");
        StyleResolver.SetInlineStyle(arena, controls, new StyleDeclaration { IsFlexRow = true, Height = 32f, Gap = 10f, AlignItems = (byte)AlignItems.Center });
        arena.AppendChild(_sceneRoot, controls);

        var heading = arena.CreateNode(ElementTag.Text, "AnimHeading");
        StyleResolver.SetInlineStyle(arena, heading, new StyleDeclaration { FlexGrow = 1f, FontSize = 16f, Color = textCol });
        pipeline.SetNodeTextStyle(heading, new TextParagraphStyle { FontWeight = 700 });
        TrackDecorated(heading);
        arena.SetText(heading, "M2-10 CompositorOnly @keyframes + D-04 PaintOnly Theme Transition (--animation-test)");
        arena.AppendChild(controls, heading);

        var replayBtn = arena.CreateNode(ElementTag.Button, "AnimReplayBtn");
        StyleResolver.SetInlineStyle(arena, replayBtn, new StyleDeclaration
        {
            Height = 28f,
            Padding = EdgeInsets.Symmetric(4f, 12f),
            Background = theme.Alias.ColorPrimary,
            Color = ColorRgba.FromHex("#FFFFFF"),
            BorderRadius = 6f,
            FontSize = 12f
        });
        arena.SetText(replayBtn, "Replay @keyframes");
        arena.BindEvent(replayBtn, EventKind.Click, StartPulseKeyframe);
        arena.AppendChild(controls, replayBtn);

        var toggleTransBtn = arena.CreateNode(ElementTag.Button, "AnimThemeTransBtn");
        StyleResolver.SetInlineStyle(arena, toggleTransBtn, new StyleDeclaration
        {
            Height = 28f,
            Padding = EdgeInsets.Symmetric(4f, 12f),
            Background = cardBg,
            Border = EdgeInsets.All(1f),
            BorderColor = theme.Alias.ColorPrimary,
            Color = textCol,
            BorderRadius = 6f,
            FontSize = 12f
        });
        arena.SetText(toggleTransBtn, "Trigger PaintOnly Theme Switch");
        arena.BindEvent(toggleTransBtn, EventKind.Click, TriggerPaintOnlyThemeTransition);
        arena.AppendChild(controls, toggleTransBtn);

        var topRow = arena.CreateNode(ElementTag.Div, "AnimTopRow");
        StyleResolver.SetInlineStyle(arena, topRow, new StyleDeclaration { IsFlexRow = true, Height = 236f, Gap = 16f });
        arena.AppendChild(_sceneRoot, topRow);

        // Quadrant 1: CompositorOnly RepaintBoundary card
        var q1Host = arena.CreateNode(ElementTag.Div, "AnimQ1");
        StyleResolver.SetInlineStyle(arena, q1Host, new StyleDeclaration
        {
            FlexGrow = 1f,
            Padding = EdgeInsets.All(16f),
            Gap = 12f,
            Background = cardBg,
            Border = EdgeInsets.All(1f),
            BorderColor = borderCol,
            BorderRadius = 10f
        });
        arena.AppendChild(topRow, q1Host);

        var q1Title = arena.CreateNode(ElementTag.Text, "AnimQ1Title");
        StyleResolver.SetInlineStyle(arena, q1Title, new StyleDeclaration { FontSize = 14f, Color = textCol });
        pipeline.SetNodeTextStyle(q1Title, new TextParagraphStyle { FontWeight = 600 });
        TrackDecorated(q1Title);
        arena.SetText(q1Title, "1. CompositorOnly @keyframes (RepaintBoundary 100% Cache Hit)");
        arena.AppendChild(q1Host, q1Title);

        _animCard = arena.CreateNode(ElementTag.Div, "AnimPulseCard");
        arena.SetBoundaries(_animCard, NodeBoundaryFlags.RepaintBoundary);
        StyleResolver.SetInlineStyle(arena, _animCard, new StyleDeclaration
        {
            Width = 320f,
            Height = 114f,
            Padding = EdgeInsets.All(14f),
            Gap = 6f,
            Margin = new EdgeInsets(14f, 0f, 0f, 24f),
            Border = EdgeInsets.All(2f),
            Background = ColorRgba.FromHex("#1677FF"),
            BorderColor = ColorRgba.FromHex("#91CAFF"),
            BorderRadius = 12f
        });
        pipeline.SetNodeBoxShadow(_animCard, new BoxShadowEffect(0f, 8f, 20f, 0f, new ColorRgba(22, 119, 255, 140).Packed));
        TrackDecorated(_animCard);
        arena.AppendChild(q1Host, _animCard);

        var cardTitle = arena.CreateNode(ElementTag.Text, "AnimPulseCardTitle");
        StyleResolver.SetInlineStyle(arena, cardTitle, new StyleDeclaration { FontSize = 15f, Color = ColorRgba.FromHex("#FFFFFF") });
        pipeline.SetNodeTextStyle(cardTitle, new TextParagraphStyle { FontWeight = 700 });
        TrackDecorated(cardTitle);
        arena.SetText(cardTitle, "Pulse + Tilt + Scale + Opacity");
        arena.AppendChild(_animCard, cardTitle);

        var cardSub = arena.CreateNode(ElementTag.Text, "AnimPulseCardSub");
        StyleResolver.SetInlineStyle(arena, cardSub, new StyleDeclaration { FontSize = 12f, Color = ColorRgba.FromHex("#E6F4FF") });
        arena.SetText(cardSub, "MotionEaseOutBack | ZERO Relayout | ZERO Re-record");
        arena.AppendChild(_animCard, cardSub);

        // Quadrant 2: D-04 PaintOnly Theme Transition card
        _animThemeCard = arena.CreateNode(ElementTag.Div, "AnimThemeCard");
        StyleResolver.SetNodeScope(arena, _animThemeCard, panelScope.ScopeId);
        arena.ToggleClass(_animThemeCard, clsSurface, true);
        StyleResolver.SetInlineStyle(arena, _animThemeCard, new StyleDeclaration { FlexGrow = 1f });
        arena.AppendChild(topRow, _animThemeCard);

        var tTitle = arena.CreateNode(ElementTag.Text, "AnimThemeTitle");
        StyleResolver.SetNodeScope(arena, tTitle, panelScope.ScopeId);
        arena.ToggleClass(tTitle, clsTitle, true);
        pipeline.SetNodeTextStyle(tTitle, new TextParagraphStyle { FontWeight = 600 });
        TrackDecorated(tTitle);
        arena.SetText(tTitle, "2. D-04 Opt-in PaintOnly Theme Transition (Light ↔ Dark)");
        arena.AppendChild(_animThemeCard, tTitle);

        var tBtn = arena.CreateNode(ElementTag.Button, "AnimThemeBtn");
        StyleResolver.SetNodeScope(arena, tBtn, panelScope.ScopeId);
        arena.ToggleClass(tBtn, clsAccent, true);
        StyleResolver.SetInlineStyle(arena, tBtn, new StyleDeclaration { Width = 270f, Height = 38f });
        arena.SetText(tBtn, "Click for Smooth Color Switch");
        arena.BindEvent(tBtn, EventKind.Click, TriggerPaintOnlyThemeTransition);
        arena.AppendChild(_animThemeCard, tBtn);

        var tDesc = arena.CreateNode(ElementTag.Text, "AnimThemeDesc");
        StyleResolver.SetNodeScope(arena, tDesc, panelScope.ScopeId);
        arena.ToggleClass(tDesc, clsTitle, true);
        arena.SetText(tDesc, "Default SwitchTheme = instant 0 B | Opt-in = smooth PaintOnly");
        arena.AppendChild(_animThemeCard, tDesc);

        var lightT = ThemeEngine.Resolve();
        var darkT = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _animLightBg = lightT.Alias.ColorBgContainer;
        _animDarkBg = darkT.Alias.ColorBgContainer;
        _animMidBg = _animLightBg;
        _animThemeIsDark = false;
        _ = _animCoordinator.SwitchTheme(arena, _animThemeCard, in lightT, _animStyleCache);

        // Bottom info card
        var bottomCard = arena.CreateNode(ElementTag.Div, "AnimTelemetryCard");
        StyleResolver.SetInlineStyle(arena, bottomCard, new StyleDeclaration
        {
            FlexGrow = 1f,
            Padding = EdgeInsets.All(14f),
            Gap = 8f,
            Background = cardBg,
            Border = EdgeInsets.All(1f),
            BorderColor = borderCol,
            BorderRadius = 10f
        });
        arena.AppendChild(_sceneRoot, bottomCard);

        _animStatusText = arena.CreateNode(ElementTag.Text, "AnimStatusLine");
        StyleResolver.SetInlineStyle(arena, _animStatusText, new StyleDeclaration { FontSize = 13f, Color = subCol });
        arena.AppendChild(bottomCard, _animStatusText);

        // Start infinite smooth pulse + trigger initial smooth theme transition so the user sees live motion right away!
        _animLastTickTs = Stopwatch.GetTimestamp();
        StartPulseKeyframe();
        TriggerPaintOnlyThemeTransition();
        UpdateAnimationStatusText();
    }

    private void StartPulseKeyframe()
    {
        if (_arena is null || _animController is null || _animCard.IsNone || !_arena.IsAlive(_animCard)) return;
        _animLastTickTs = Stopwatch.GetTimestamp();
        _ = _animController.StartAnimation(
            _arena,
            _animCard,
            new AnimationSpec("interactive-pulse-float", durationMs: 1400f, easing: CssEasing.MotionEaseOutBack, iterationCount: 3f, fillMode: AnimationFillMode.Forwards));
        _pipeline?.RequestFrame();
    }

    private void TriggerPaintOnlyThemeTransition()
    {
        if (_arena is null || _animController is null || _animCoordinator is null || _animStyleCache is null || _animThemeCard.IsNone || !_arena.IsAlive(_animThemeCard))
        {
            return;
        }
        _animThemeIsDark = !_animThemeIsDark;
        var target = _animThemeIsDark
            ? ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] })
            : ThemeEngine.Resolve();
        _animLastTickTs = Stopwatch.GetTimestamp();
        _ = _animCoordinator.SwitchTheme(
            _arena,
            _animThemeCard,
            in target,
            _animStyleCache,
            _animController,
            ThemeTransitionOptions.Smooth(durationMs: 420f, easing: CssEasing.MotionEaseInOut));
        UpdateAnimationStatusText();
        _pipeline?.RequestFrame();
    }

    private void UpdateAnimationStatusText()
    {
        if (_arena is null || _pipeline is null || _animStatusText.IsNone || !_arena.IsAlive(_animStatusText)) return;
        var kf = _animController?.ActiveKeyframeCount ?? 0;
        var tr = _animController?.ActiveTransitionCount ?? 0;
        var rbRecs = _pipeline.GetBoundaryRecordCount(_animCard);
        _arena.SetText(_animStatusText, FormattableString.Invariant(
            $"Active Keyframes: {kf} | Active PaintOnly Transitions: {tr} | PulseCard RepaintBoundary Records: {rbRecs} | Theme Swatch: {_animLightBg.ToHex()} -> {_animMidBg.ToHex()} -> {_animDarkBg.ToHex()} | Pipeline RB HitRate: {_pipeline.RepaintBoundaryHitRate * 100.0:F1}%"));
    }

    // ---- Procedural Image Encoders (shared between interactive Images scene & scripted --image-test) ----

    internal static byte[] CreateAlphaPngBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        var cx = (w - 1) * 0.5f;
        var cy = (h - 1) * 0.5f;
        var rOuter = MathF.Min(w, h) * 0.44f;
        var rInner = rOuter * 0.56f;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var idx = (y * w + x) * 4;
                if (x >= 12 && x <= 56 && y >= 104 && y <= 148)
                {
                    rgba[idx] = 255;
                    rgba[idx + 3] = 128;
                    continue;
                }

                var dx = x - cx;
                var dy = y - cy;
                var d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > rOuter + 1.5f) continue;

                var edgeAlpha = Math.Clamp((rOuter - d) / 4f, 0f, 1f);
                if (d < rInner)
                {
                    var t = d / rInner;
                    rgba[idx] = (byte)(22 + 92 * t);
                    rgba[idx + 1] = (byte)(194 - 75 * t);
                    rgba[idx + 2] = 255;
                    rgba[idx + 3] = (byte)MathF.Round(215f * (1f - 0.25f * t));
                }
                else
                {
                    var angle = (MathF.Atan2(dy, dx) + MathF.PI) / (2f * MathF.PI);
                    rgba[idx] = (byte)MathF.Round(64 + 191 * angle);
                    rgba[idx + 1] = (byte)MathF.Round(150 * (1f - angle) + 47 * angle);
                    rgba[idx + 2] = (byte)MathF.Round(255 * (1f - angle) + 150 * angle);
                    rgba[idx + 3] = (byte)MathF.Round(255f * edgeAlpha);
                }
            }
        }
        return PngWriter.Encode(rgba, w, h);
    }

    internal static byte[] CreateSunsetJpegBytes(int w, int h)
    {
        var rgb = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            var ty = (float)y / (h - 1);
            for (var x = 0; x < w; x++)
            {
                var tx = (float)x / (w - 1);
                var idx = (y * w + x) * 3;
                var ridge = 0.62f + 0.12f * MathF.Sin(tx * MathF.PI * 3f) + 0.05f * MathF.Cos(tx * MathF.PI * 7f);
                if (ty > ridge)
                {
                    rgb[idx] = (byte)(28 + 24 * tx);
                    rgb[idx + 1] = (byte)(36 + 30 * (1f - ty));
                    rgb[idx + 2] = (byte)(96 + 60 * tx);
                }
                else
                {
                    var sdx = (tx - 0.5f) * (w / (float)h);
                    var sdy = ty - 0.36f;
                    var sd = MathF.Sqrt(sdx * sdx + sdy * sdy);
                    var sun = Math.Clamp(1f - sd / 0.24f, 0f, 1f);
                    rgb[idx] = (byte)Math.Clamp(235 + 20 * sun, 0, 255);
                    rgb[idx + 1] = (byte)Math.Clamp(92 + 125 * (1f - ty) + 60 * sun, 0, 255);
                    rgb[idx + 2] = (byte)Math.Clamp(36 + 90 * (1f - ty) + 140 * sun, 0, 255);
                }
            }
        }
        return JpegEncoder.Encode(rgb, w, h, channels: 3, new JpegEncodeOptions { Quality = 92 });
    }

    internal static byte[] CreateAlphaWebpBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        var cx = (w - 1) * 0.5f;
        var cy = (h - 1) * 0.5f;
        var rad = MathF.Min(w, h) * 0.45f;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var dx = x - cx;
                var dy = y - cy;
                var d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > rad) continue;
                var idx = (y * w + x) * 4;
                var a = Math.Clamp((rad - d) / 3f, 0f, 1f);
                var stripes = ((x + y) / 14) % 2 == 0;
                rgba[idx] = stripes ? (byte)82 : (byte)19;
                rgba[idx + 1] = stripes ? (byte)196 : (byte)194;
                rgba[idx + 2] = stripes ? (byte)26 : (byte)194;
                rgba[idx + 3] = (byte)MathF.Round(255f * a);
            }
        }
        return WebpEncoder.EncodeLossless(rgba, w, h, PixelFormat.Rgba32);
    }

    internal static byte[] CreatePatternBmpBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var idx = (y * w + x) * 4;
                var right = x >= w / 2;
                var bottom = y >= h / 2;
                (byte r, byte g, byte b) = (right, bottom) switch
                {
                    (false, false) => ((byte)22, (byte)119, (byte)255),
                    (true, false) => ((byte)114, (byte)46, (byte)209),
                    (false, true) => ((byte)250, (byte)173, (byte)20),
                    _ => ((byte)82, (byte)196, (byte)26)
                };
                rgba[idx] = r;
                rgba[idx + 1] = g;
                rgba[idx + 2] = b;
                rgba[idx + 3] = 255;
            }
        }
        return BmpEncoder.Encode(rgba, w, h, PixelFormat.Rgba32);
    }

    internal static byte[] CreateBadgeQoiBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var idx = (y * w + x) * 4;
                rgba[idx] = (byte)(40 + x * 200 / w);
                rgba[idx + 1] = (byte)(200 - y * 140 / h);
                rgba[idx + 2] = 220;
                rgba[idx + 3] = 255;
            }
        }
        return QoiEncoder.Encode(rgba, w, h, PixelFormat.Rgba32);
    }
}
