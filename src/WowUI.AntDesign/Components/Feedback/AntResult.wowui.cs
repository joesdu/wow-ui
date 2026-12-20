using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Result status and built-in HTTP error illustration presets for <see cref="AntResult"/>.</summary>
public enum AntResultStatus : byte
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3,
    Status403 = 4,
    Status404 = 5,
    Status500 = 6
}

/// <summary>
/// Ant Design v5 Result (<c>AntResult.wowui</c> + <c>AntResult.wowui.cs</c>)
/// supporting Success/Error/Info/Warning icons and built-in native GPU vector 403/404/500 illustrations.
/// </summary>
public partial class AntResult
{
    private static readonly VectorPath ShieldBgPath = VectorPath.ParseSvg("M90 14L150 38V82C150 112 122 128 90 136C58 128 30 112 30 82V38Z");
    private static readonly VectorPath LockBodyPath = VectorPath.ParseSvg("M68 68H112V104H68ZM76 68V56A14 14 0 0 1 104 56V68");
    private static readonly VectorPath SearchCloudPath = VectorPath.ParseSvg("M40 104H142A24 24 0 0 0 146 58A32 32 0 0 0 84 44A26 26 0 0 0 40 104Z");
    private static readonly VectorPath SearchLensPath = VectorPath.ParseSvg("M84 56A22 22 0 1 1 83.99 56ZM100 94L122 116");
    private static readonly VectorPath ServerBoxPath = VectorPath.ParseSvg("M40 30H140V64H40ZM40 76H140V110H40ZM54 47H76M54 93H76M118 42L128 52M128 42L118 52");

    private NodeId _illustrationNode = NodeId.None;

    /// <summary>Mounted native vector illustration node for 403/404/500 states.</summary>
    public NodeId IllustrationNode => _illustrationNode;

    private bool IsIllustrationStatus => Status is AntResultStatus.Status403 or AntResultStatus.Status404 or AntResultStatus.Status500;

    private AntIconName EffectiveIcon => Icon ?? Status switch
    {
        AntResultStatus.Success => AntIconName.CheckCircleFilled,
        AntResultStatus.Warning => AntIconName.WarningFilled,
        AntResultStatus.Error => AntIconName.CloseCircleFilled,
        _ => AntIconName.InfoCircleFilled
    };

    private ColorRgba EffectiveIconColor
    {
        get
        {
            var alias = CurrentTheme.Alias;
            return Status switch
            {
                AntResultStatus.Success => alias.ColorSuccess,
                AntResultStatus.Warning => alias.ColorWarning,
                AntResultStatus.Error => alias.ColorError,
                _ => alias.ColorInfo
            };
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_illustrationNode.IsNone)
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _illustrationNode);
            }
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Status;
            _ = Icon;
            SyncIllustration(arena);
        }, scheduler));

        disposables.Add(AntdFullThemeRegistry.SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncIllustration(arena);
        }));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = ResultToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        SyncIllustration(arena);
    }

    private void SyncIllustration(NodeArena arena)
    {
        if (!IsIllustrationStatus || _illustrationNode.IsNone || !arena.IsAlive(_illustrationNode)) return;
        var alias = CurrentTheme.Alias;
        var bg = alias.ColorFillQuaternary.Packed;
        var stroke = alias.ColorPrimary.Packed;
        var err = alias.ColorError.Packed;

        var layers = Status switch
        {
            AntResultStatus.Status403 => new[]
            {
                new VectorPathLayer(ShieldBgPath, 180f, 140f, FillRgba: bg, UseCurrentColorForFill: false, StrokeRgba: alias.ColorBorder.Packed, StrokeWidth: 2.5f),
                new VectorPathLayer(LockBodyPath, 180f, 140f, FillRgba: 0u, UseCurrentColorForFill: false, StrokeRgba: alias.ColorWarning.Packed, StrokeWidth: 4f, StrokeCap: VectorStrokeCap.Round, StrokeJoin: VectorStrokeJoin.Round)
            },
            AntResultStatus.Status500 => new[]
            {
                new VectorPathLayer(ServerBoxPath, 180f, 140f, FillRgba: bg, UseCurrentColorForFill: false, StrokeRgba: err, StrokeWidth: 3.5f, StrokeCap: VectorStrokeCap.Round, StrokeJoin: VectorStrokeJoin.Round)
            },
            _ => new[]
            {
                new VectorPathLayer(SearchCloudPath, 180f, 140f, FillRgba: bg, UseCurrentColorForFill: false, StrokeRgba: alias.ColorBorder.Packed, StrokeWidth: 2.5f),
                new VectorPathLayer(SearchLensPath, 180f, 140f, FillRgba: 0u, UseCurrentColorForFill: false, StrokeRgba: stroke, StrokeWidth: 4.5f, StrokeCap: VectorStrokeCap.Round)
            }
        };

        VectorPathTable.For(arena).Set(arena, _illustrationNode, new NodeVectorPathSpec(layers));
    }
}
