using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Smooth morphing status pill loader (<c>ArcMorphLoader.wowui</c> + <c>ArcMorphLoader.wowui.cs</c>)
/// cycling through progress <see cref="Messages"/> with animated spinner, completion checkmark, and step dots.
/// </summary>
public partial class ArcMorphLoader
{
    internal readonly record struct MorphStepDot(int Index, bool Current);

    /// <summary>Normalized active message index within <see cref="Messages"/>, or <c>-1</c> when empty.</summary>
    public int EffectiveActiveIndex
    {
        get
        {
            var msgs = Messages;
            if (msgs is null || msgs.Count == 0) return -1;
            var mod = ActiveIndex % msgs.Count;
            return mod < 0 ? mod + msgs.Count : mod;
        }
    }

    /// <summary>Currently displayed status message.</summary>
    public string ActiveMessage
    {
        get
        {
            var msgs = Messages;
            var idx = EffectiveActiveIndex;
            if (msgs is not null && (uint)idx < (uint)msgs.Count)
            {
                return msgs[idx] ?? string.Empty;
            }
            return Active ? "Working..." : "Done";
        }
    }

    internal MorphStepDot[] StepDots
    {
        get
        {
            var msgs = Messages;
            if (msgs is null || msgs.Count <= 1) return Array.Empty<MorphStepDot>();
            var activeIdx = EffectiveActiveIndex;
            var arr = new MorphStepDot[msgs.Count];
            for (var i = 0; i < msgs.Count; i++)
            {
                arr[i] = new MorphStepDot(i, i == activeIdx);
            }
            return arr;
        }
    }

    /// <summary>Advances <see cref="ActiveIndex"/> to the next message in <see cref="Messages"/> (wrapping around).</summary>
    public void NextMessage()
    {
        var msgs = Messages;
        if (msgs is null || msgs.Count == 0) return;
        ActiveIndex = (EffectiveActiveIndex + 1) % msgs.Count;
    }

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
            _ = Messages;
            _ = ActiveIndex;
            _ = Active;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Status Loader",
            value: ActiveMessage,
            isEnabled: true);
    }
}
