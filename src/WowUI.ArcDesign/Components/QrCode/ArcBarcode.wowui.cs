using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Crisp native GPU <see cref="VectorPath"/> 1D &amp; Data Matrix ECC 200 barcode component
/// (<c>ArcBarcode.wowui</c> + <c>ArcBarcode.wowui.cs</c>) supporting Code 128, Code 39, EAN-13, EAN-8,
/// UPC-A, ITF, Codabar, Data Matrix ECC 200, and optional QR interop, with standalone <c>SVG</c> and <c>PNG</c> export.
/// </summary>
public partial class ArcBarcode
{
    public BarcodeEncodeResult? EncodedResult { get; private set; }
    public NodeId BarcodePathNode { get; private set; } = NodeId.None;
    public NodeId ContainerNode { get; private set; } = NodeId.None;

    public bool HasValidEncoding => ComputeCurrentResult().IsValid;
    internal string ErrorText => ComputeCurrentResult().ErrorMessage ?? "Invalid barcode value.";
    internal string DisplayCaptionText => ComputeCurrentResult().NormalizedText;

    internal bool ShowCaptionTop => ShowText && TextPosition == BarcodeTextPosition.Top && !string.IsNullOrEmpty(DisplayCaptionText);
    internal bool ShowCaptionBottom => ShowText && TextPosition == BarcodeTextPosition.Bottom && !string.IsNullOrEmpty(DisplayCaptionText);

    internal float SafeWidthPx => float.IsFinite(WidthPx) && WidthPx >= 48f ? WidthPx : 220f;
    internal float SafeHeightPx => float.IsFinite(HeightPx) && HeightPx >= 36f ? HeightPx : 92f;

    internal float CanvasWidthPx
    {
        get
        {
            var res = ComputeCurrentResult();
            if (res.Is2D)
            {
                var side = MathF.Min(SafeWidthPx, SafeHeightPx) - 20f;
                return MathF.Max(28f, side);
            }
            return MathF.Max(32f, SafeWidthPx - 24f);
        }
    }

    internal float CanvasHeightPx
    {
        get
        {
            var res = ComputeCurrentResult();
            var labelDeduct = (ShowCaptionTop || ShowCaptionBottom) ? 18f : 0f;
            if (res.Is2D)
            {
                var side = MathF.Min(SafeWidthPx, SafeHeightPx - labelDeduct) - 20f;
                return MathF.Max(28f, side);
            }
            return MathF.Max(20f, SafeHeightPx - 18f - labelDeduct);
        }
    }

    /// <summary>Exports the current barcode as a crisp standalone UTF-8 <c>SVG</c> string.</summary>
    public string ExportSvg(int scalePxPerModule = 3)
        => ComputeCurrentResult().ToSvg(
            Math.Clamp(QuietZoneModules, 0, 16),
            scalePxPerModule,
            ShowText,
            TextPosition,
            foregroundHex: ForegroundColor?.ToHex() ?? "#000000",
            backgroundHex: BackgroundColor?.ToHex() ?? "#FFFFFF");

    /// <summary>Exports the current barcode as an RFC 2083 <c>PNG</c> byte array.</summary>
    public byte[] ExportPng(int scalePxPerModule = 3)
    {
        var fg = ForegroundColor ?? new ColorRgba(0, 0, 0, 255);
        var bg = BackgroundColor ?? new ColorRgba(255, 255, 255, 255);
        return ComputeCurrentResult().ToPng(Math.Clamp(QuietZoneModules, 0, 16), scalePxPerModule, fg, bg);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ActionDisposable(() =>
        {
            if (!BarcodePathNode.IsNone && arena.IsAlive(BarcodePathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, BarcodePathNode);
            }
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Value;
            _ = Symbology;
            _ = WidthPx;
            _ = HeightPx;
            _ = QuietZoneModules;
            _ = IncludeChecksum;
            _ = WideToNarrowRatio;
            _ = Orientation;
            _ = ShowText;
            _ = TextPosition;
            _ = ForegroundColor;
            _ = BackgroundColor;
            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncVector(arena);
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        var res = ComputeCurrentResult();
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: $"{Symbology} Barcode",
            value: res.IsValid ? res.NormalizedText : res.ErrorMessage);
    }

    private BarcodeEncodeResult ComputeCurrentResult()
    {
        var opts = new BarcodeEncodeOptions(
            Symbology,
            Math.Clamp(QuietZoneModules, 0, 16),
            IncludeChecksum,
            Math.Clamp(WideToNarrowRatio, 2, 3),
            Orientation,
            ShowText,
            TextPosition);

        var res = BarcodeEncoder.Encode(Value, opts, static qrVal =>
        {
            var qr = ArcQrEncoder.Encode(qrVal, ArcQrErrorLevel.M);
            var flat = new bool[qr.Size * qr.Size];
            for (var y = 0; y < qr.Size; y++)
            {
                for (var x = 0; x < qr.Size; x++) flat[(y * qr.Size) + x] = qr.GetModule(x, y);
            }
            return (flat, qr.Size);
        });
        EncodedResult = res;
        return res;
    }

    private void SyncVector(NodeArena arena)
    {
        if (!ContainerNode.IsNone && arena.IsAlive(ContainerNode))
        {
            var decl = new StyleDeclaration { Width = SafeWidthPx, Height = SafeHeightPx };
            if (BackgroundColor.HasValue) decl.Background = BackgroundColor.Value;
            StyleResolver.SetInlineStyle(arena, ContainerNode, decl);
        }

        if (BarcodePathNode.IsNone || !arena.IsAlive(BarcodePathNode)) return;

        var res = ComputeCurrentResult();
        if (!res.IsValid)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, BarcodePathNode);
            return;
        }

        var (path, vbW, vbH) = res.ToVectorPath(Math.Clamp(QuietZoneModules, 0, 16));
        var explicitFg = ForegroundColor;
        var layer = new VectorPathLayer(
            path,
            ViewBoxWidth: vbW,
            ViewBoxHeight: vbH,
            FillRgba: explicitFg?.Packed ?? 0u,
            UseCurrentColorForFill: !explicitFg.HasValue,
            FillRule: VectorFillRule.NonZero);
        VectorPathTable.For(arena).SetLayer(arena, BarcodePathNode, in layer);
    }
}
