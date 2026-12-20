using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Built-in illustration style for <see cref="AntEmpty"/>.</summary>
public enum AntEmptyImagePreset : byte
{
    Default = 0,
    Simple = 1
}

/// <summary>
/// Ant Design v5 Empty (<c>AntEmpty.wowui</c> + <c>AntEmpty.wowui.cs</c>)
/// rendering native GPU vector Default/Simple empty-box illustrations and localized description.
/// </summary>
public partial class AntEmpty
{
    private static readonly VectorPath SimpleTrayBase = VectorPath.ParseSvg("M10 26L20 12H44L54 26V36H10Z");
    private static readonly VectorPath SimpleTrayLip = VectorPath.ParseSvg("M10 26H22L25 30H39L42 26H54");
    private static readonly VectorPath DefaultBoxOuter = VectorPath.ParseSvg("M22 34L36 16H84L98 34V74H22Z");
    private static readonly VectorPath DefaultBoxInner = VectorPath.ParseSvg("M22 34H44L50 44H70L76 34H98M36 16L44 34M84 16L76 34");

    private NodeId _imageNode = NodeId.None;

    /// <summary>Mounted native vector illustration node.</summary>
    public NodeId ImageNode => _imageNode;

    private float ImageWidth => ImagePreset == AntEmptyImagePreset.Simple ? 64f : 120f;
    private float ImageHeight => ImagePreset == AntEmptyImagePreset.Simple ? 40f : 84f;
    private string EffectiveDescription => Description ?? AntConfigContext.GetLocale(MountedArena).EmptyDescription;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_imageNode.IsNone)
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _imageNode);
            }
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = ImagePreset;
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
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);
        SyncIllustration(arena);
    }

    private void SyncIllustration(NodeArena arena)
    {
        if (_imageNode.IsNone || !arena.IsAlive(_imageNode)) return;
        var alias = CurrentTheme.Alias;
        var fill = alias.ColorFillQuaternary.Packed;
        var stroke = alias.ColorBorder.Packed;

        var layers = ImagePreset == AntEmptyImagePreset.Simple
            ? new[]
            {
                new VectorPathLayer(SimpleTrayBase, 64f, 40f, FillRgba: fill, UseCurrentColorForFill: false, StrokeRgba: stroke, StrokeWidth: 1.5f),
                new VectorPathLayer(SimpleTrayLip, 64f, 40f, FillRgba: 0u, UseCurrentColorForFill: false, StrokeRgba: stroke, StrokeWidth: 1.5f)
            }
            : new[]
            {
                new VectorPathLayer(DefaultBoxOuter, 120f, 84f, FillRgba: fill, UseCurrentColorForFill: false, StrokeRgba: stroke, StrokeWidth: 2f),
                new VectorPathLayer(DefaultBoxInner, 120f, 84f, FillRgba: 0u, UseCurrentColorForFill: false, StrokeRgba: stroke, StrokeWidth: 2f)
            };

        VectorPathTable.For(arena).Set(arena, _imageNode, new NodeVectorPathSpec(layers));
    }
}
