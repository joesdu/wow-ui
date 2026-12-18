using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Visual fill variant for <see cref="ArcBadge"/>.</summary>
public enum ArcBadgeVariant : byte
{
    Subtle = 0,
    Solid = 1,
    Outline = 2
}

/// <summary>
/// Semantic status and count badge (<c>ArcBadge.wowui</c> + <c>ArcBadge.wowui.cs</c>) supporting
/// Subtle/Solid/Outline variants, 5 semantic tones, optional dot &amp; Lucide icon, numeric overflow capping,
/// crisp <c>RadiusSM</c> corners (or <c>RadiusPill</c> when <see cref="Pill"/> is true), and default slot content.
/// </summary>
public partial class ArcBadge
{
    /// <summary>Resolved display label prioritizing explicit <see cref="Text"/> over formatted <see cref="Count"/>.</summary>
    public string DisplayLabel
    {
        get
        {
            if (!string.IsNullOrEmpty(Text)) return Text!;
            if (Count.HasValue) return FormatCount(Count.Value, OverflowCount);
            return string.Empty;
        }
    }

    /// <summary>Formats <paramref name="count"/> capped by <paramref name="overflowCount"/> (e.g. <c>99+</c>).</summary>
    public static string FormatCount(int count, int overflowCount = 99)
    {
        var cap = Math.Max(0, overflowCount);
        return count > cap
            ? string.Create(CultureInfo.InvariantCulture, $"{cap}+")
            : count.ToString(CultureInfo.InvariantCulture);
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
            _ = Text;
            _ = Count;
            _ = OverflowCount;
            _ = Status;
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
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var label = !string.IsNullOrEmpty(DisplayLabel) ? DisplayLabel : Status.ToString();
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Text,
            name: label);
    }
}
