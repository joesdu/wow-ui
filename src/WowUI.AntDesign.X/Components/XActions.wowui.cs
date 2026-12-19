using System.Globalization;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ant Design X message feedback action toolbar (<c>XActions.wowui</c> + <c>XActions.wowui.cs</c>)
/// providing built-in presets (<see cref="CopyKey"/>, <see cref="RegenerateKey"/>, <see cref="LikeKey"/>,
/// <see cref="DislikeKey"/>, <see cref="AudioKey"/>) as well as custom <see cref="XActionItem"/> lists.
/// </summary>
public partial class XActions
{
    /// <summary>Standard action key for copying assistant message content.</summary>
    public const string CopyKey = "copy";

    /// <summary>Standard action key for regenerating the assistant response.</summary>
    public const string RegenerateKey = "regenerate";

    /// <summary>Standard action key for positive feedback.</summary>
    public const string LikeKey = "like";

    /// <summary>Standard action key for negative feedback.</summary>
    public const string DislikeKey = "dislike";

    /// <summary>Standard action key for text-to-speech audio playback.</summary>
    public const string AudioKey = "audio";

    /// <summary>Creates the built-in Copy preset <see cref="XActionItem"/>.</summary>
    public static XActionItem CreateCopyAction(XLocale? locale = null, bool active = false)
        => new(CopyKey, (locale ?? XLocale.EnUS).CopyText, IconGlyph: "C", Active: active);

    /// <summary>Creates the built-in Regenerate preset <see cref="XActionItem"/>.</summary>
    public static XActionItem CreateRegenerateAction(XLocale? locale = null, bool disabled = false)
        => new(RegenerateKey, (locale ?? XLocale.EnUS).RegenerateText, IconGlyph: "R", Disabled: disabled);

    /// <summary>Creates the built-in Like preset <see cref="XActionItem"/>.</summary>
    public static XActionItem CreateLikeAction(XLocale? locale = null, bool active = false)
        => new(LikeKey, (locale ?? XLocale.EnUS).LikeText, IconGlyph: "+", Active: active);

    /// <summary>Creates the built-in Dislike preset <see cref="XActionItem"/>.</summary>
    public static XActionItem CreateDislikeAction(XLocale? locale = null, bool active = false)
        => new(DislikeKey, (locale ?? XLocale.EnUS).DislikeText, IconGlyph: "-", Active: active, Danger: active);

    /// <summary>Creates the built-in Audio preset <see cref="XActionItem"/>.</summary>
    public static XActionItem CreateAudioAction(XLocale? locale = null, bool active = false)
        => new(AudioKey, (locale ?? XLocale.EnUS).AudioText, IconGlyph: "A", Active: active);

    /// <summary>Creates the full standard set of Ant Design X feedback presets (<c>Copy</c>, <c>Regenerate</c>, <c>Like</c>, <c>Dislike</c>, <c>Audio</c>).</summary>
    public static IReadOnlyList<XActionItem> CreateDefaultPresets(XLocale? locale = null)
    {
        var loc = locale ?? XLocale.EnUS;
        return
        [
            CreateCopyAction(loc),
            CreateRegenerateAction(loc),
            CreateLikeAction(loc),
            CreateDislikeAction(loc),
            CreateAudioAction(loc)
        ];
    }

    private IReadOnlyList<XActionItem> EffectiveItems => Items ?? CreateDefaultPresets(AmbientLocale);

    private string VariantName => Variant switch
    {
        XActionVariant.Filled => "filled",
        XActionVariant.Borderless => "borderless",
        _ => "default"
    };

    /// <summary>Invokes <see cref="OnClick"/> for <paramref name="item"/> when enabled.</summary>
    public void TriggerAction(XActionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Disabled)
        {
            return;
        }
        OnClick?.Invoke(item.Key, item);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncSemantics(arena, rootNode);
        }, ReactiveScheduler.Current));
        BindXThemeIfPresent(arena, rootNode, ref disposables);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        var items = EffectiveItems;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Actions",
            value: items.Count.ToString(CultureInfo.InvariantCulture));
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = ResolveXToken(in theme, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
