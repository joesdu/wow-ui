using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Lifecycle overlay status for <see cref="ArcQrCode"/>.</summary>
public enum ArcQrCodeStatus : byte
{
    Active = 0,
    Expired = 1,
    Loading = 2,
    Scanned = 3
}

/// <summary>
/// Crisp native GPU <see cref="VectorPath"/> QR Code component (<c>ArcQrCode.wowui</c> +
/// <c>ArcQrCode.wowui.cs</c>) encoding deterministic ISO/IEC 18004 QR matrices via <see cref="ArcQrEncoder"/>
/// and attaching vector geometry directly to <see cref="VectorPathTable"/> with zero external dependencies.
/// </summary>
public partial class ArcQrCode
{
    private NodeId _containerNode = NodeId.None;
    private NodeId _qrPathNode = NodeId.None;
    private ArcQrMatrix? _matrix;

    /// <summary>Most recently encoded ISO/IEC 18004 QR module matrix.</summary>
    public ArcQrMatrix? Matrix => _matrix;

    /// <summary>Vector path <see cref="NodeId"/> rendering the QR dark modules.</summary>
    public NodeId QrPathNode => _qrPathNode;

    /// <summary>Outer QR container <see cref="NodeId"/>.</summary>
    public NodeId ContainerNode => _containerNode;

    /// <summary>Clamped outer widget size in logical pixels.</summary>
    public float SafeSizePx => float.IsFinite(SizePx) && SizePx >= 48f ? SizePx : 160f;

    /// <summary>Clamped non-negative quiet zone width in modules.</summary>
    public int SafeQuietZoneModules => Math.Clamp(QuietZoneModules, 0, 8);

    private float InnerCanvasSizePx => MathF.Max(24f, SafeSizePx - 24f);
    private string EffectiveRefreshLabel => !string.IsNullOrEmpty(RefreshLabel) ? RefreshLabel : "Refresh";

    private string StatusAttr => Status switch
    {
        ArcQrCodeStatus.Expired => "expired",
        ArcQrCodeStatus.Loading => "loading",
        ArcQrCodeStatus.Scanned => "scanned",
        _ => "active"
    };

    private void HandleRefresh() => OnRefresh?.Invoke();

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Value;
            _ = SizePx;
            _ = QuietZoneModules;
            _ = ForegroundColor;
            _ = BackgroundColor;
            _ = ErrorLevel;
            _ = Status;
            SyncQrVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncQrVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_qrPathNode.IsNone && arena.IsAlive(_qrPathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _qrPathNode);
            }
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
        SyncQrVector(arena);
    }

    private void SyncQrVector(NodeArena arena)
    {
        var size = SafeSizePx;
        if (!_containerNode.IsNone && arena.IsAlive(_containerNode))
        {
            var decl = new StyleDeclaration { Width = size, Height = size };
            if (BackgroundColor.HasValue)
            {
                decl.Background = BackgroundColor.Value;
            }
            StyleResolver.SetInlineStyle(arena, _containerNode, decl);
        }

        if (_qrPathNode.IsNone || !arena.IsAlive(_qrPathNode))
        {
            return;
        }

        _matrix = ArcQrEncoder.Encode(Value, ErrorLevel);
        var quiet = SafeQuietZoneModules;
        var totalModules = _matrix.Size + quiet * 2;
        var path = _matrix.ToVectorPath(quiet);
        var explicitFg = ForegroundColor;
        var layer = new VectorPathLayer(
            path,
            ViewBoxWidth: totalModules,
            ViewBoxHeight: totalModules,
            FillRgba: explicitFg?.Packed ?? 0u,
            UseCurrentColorForFill: !explicitFg.HasValue,
            FillRule: VectorFillRule.NonZero);
        VectorPathTable.For(arena).SetLayer(arena, _qrPathNode, in layer);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "QR Code",
            value: StatusAttr);
    }
}
