using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design 1D &amp; Data Matrix ECC 200 barcode component (<c>AntBarcode.wowui</c> + <c>AntBarcode.wowui.cs</c>)
/// rendering crisp GPU <see cref="VectorPath"/> geometry and supporting standalone <c>SVG</c> and <c>PNG</c> export.
/// </summary>
public partial class AntBarcode
{
    private NodeId _containerNode = NodeId.None;

    public BarcodeEncodeResult? EncodedResult { get; private set; }
    public NodeId BarcodePathNode { get; private set; } = NodeId.None;

    public bool HasValidEncoding => ComputeCurrentResult().IsValid;
    internal string ErrorText => ComputeCurrentResult().ErrorMessage ?? "Invalid barcode value.";
    internal string DisplayCaptionText => ComputeCurrentResult().NormalizedText;
    internal bool ShowCaptionTop => ShowText && TextPosition == BarcodeTextPosition.Top && !string.IsNullOrEmpty(DisplayCaptionText);
    internal bool ShowCaptionBottom => ShowText && TextPosition == BarcodeTextPosition.Bottom && !string.IsNullOrEmpty(DisplayCaptionText);

    private float SafeWidth => float.IsFinite(Width) && Width >= 48f ? Width : 220f;
    private float SafeHeight => float.IsFinite(Height) && Height >= 36f ? Height : 92f;
    private ColorRgba ResolvedFg => Color ?? CurrentTheme.Alias.ColorText;

    internal float CanvasWidthPx
    {
        get
        {
            var res = ComputeCurrentResult();
            if (res.Is2D) return MathF.Max(28f, MathF.Min(SafeWidth, SafeHeight) - 20f);
            return MathF.Max(32f, SafeWidth - 24f);
        }
    }

    internal float CanvasHeightPx
    {
        get
        {
            var res = ComputeCurrentResult();
            var labelDeduct = (ShowCaptionTop || ShowCaptionBottom) ? 18f : 0f;
            if (res.Is2D) return MathF.Max(28f, MathF.Min(SafeWidth, SafeHeight - labelDeduct) - 20f);
            return MathF.Max(20f, SafeHeight - 18f - labelDeduct);
        }
    }

    public string ExportSvg(int scalePxPerModule = 3)
        => ComputeCurrentResult().ToSvg(
            Math.Clamp(QuietZoneModules, 0, 16),
            scalePxPerModule,
            ShowText,
            TextPosition,
            foregroundHex: Color?.ToHex() ?? "#000000",
            backgroundHex: BgColor?.ToHex() ?? "#FFFFFF");

    public byte[] ExportPng(int scalePxPerModule = 3)
    {
        var fg = Color ?? new ColorRgba(0, 0, 0, 255);
        var bg = BgColor ?? new ColorRgba(255, 255, 255, 255);
        return ComputeCurrentResult().ToPng(Math.Clamp(QuietZoneModules, 0, 16), scalePxPerModule, fg, bg);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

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
            _ = Width;
            _ = Height;
            _ = QuietZoneModules;
            _ = IncludeChecksum;
            _ = WideToNarrowRatio;
            _ = Orientation;
            _ = ShowText;
            _ = TextPosition;
            _ = Color;
            _ = BgColor;
            SyncVector(arena);
        }, scheduler));

        disposables.Add(AntdFullThemeRegistry.SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncVector(arena);
        }));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = QRCodeToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        SyncVector(arena);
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
            var qr = QrCodeEncoder.Encode(qrVal, AntQrErrorLevel.M);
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
        if (!_containerNode.IsNone && arena.IsAlive(_containerNode))
        {
            var decl = new StyleDeclaration { Width = SafeWidth, Height = SafeHeight };
            if (BgColor.HasValue) decl.Background = BgColor.Value;
            StyleResolver.SetInlineStyle(arena, _containerNode, decl);
        }
        if (BarcodePathNode.IsNone || !arena.IsAlive(BarcodePathNode)) return;

        var res = ComputeCurrentResult();
        if (!res.IsValid)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, BarcodePathNode);
            return;
        }

        var (path, vbW, vbH) = res.ToVectorPath(Math.Clamp(QuietZoneModules, 0, 16));
        var layer = new VectorPathLayer(
            path,
            ViewBoxWidth: vbW,
            ViewBoxHeight: vbH,
            FillRgba: ResolvedFg.Packed,
            UseCurrentColorForFill: !Color.HasValue);
        VectorPathTable.For(arena).SetLayer(arena, BarcodePathNode, in layer);
    }
}
