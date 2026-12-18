using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Card data item displayed in <see cref="ArcCardStack"/>.</summary>
public sealed record ArcStackCardItem(
    string Key,
    string Title,
    string? Description = null,
    string? Badge = null,
    ColorRgba AccentColor = default);

/// <summary>Projected stacked depth layer rendered back-to-front by <see cref="ArcCardStack"/>.</summary>
public readonly record struct ArcStackCardLayer(
    int DepthSlot,
    int SourceIndex,
    ArcStackCardItem Item,
    bool IsTop,
    bool HasAccent,
    float OffsetY,
    float Scale,
    float Opacity);

/// <summary>
/// Interactive stacked card deck (<c>ArcCardStack.wowui</c> + <c>ArcCardStack.wowui.cs</c>)
/// supporting layered depth rendering, cyclic <see cref="Next"/> / <see cref="Previous"/> navigation,
/// card dismissal (<see cref="DismissCurrent"/>), and keyboard arrow controls.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Matches official TKCode.Arc CardStack component name.")]
public partial class ArcCardStack
{
    private readonly HashSet<int> _dismissedIndices = new();
    private readonly ArcScopedState<int> _dismissRevision = new(0);

    /// <summary>Number of non-dismissed cards remaining in the deck.</summary>
    public int RemainingCount
    {
        get
        {
            _ = _dismissRevision.Value;
            var src = Cards;
            if (src is null || src.Count == 0) return 0;
            var count = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (!_dismissedIndices.Contains(i)) count++;
            }
            return count;
        }
    }

    /// <summary>Active index normalized within remaining cards.</summary>
    public int NormalizedActiveIndex
    {
        get
        {
            var remaining = RemainingCount;
            if (remaining == 0) return 0;
            return NormalizeIndex(ActiveIndex, remaining, Loop);
        }
    }

    /// <summary>Currently active top card, or <see langword="null"/> if the deck is empty.</summary>
    public ArcStackCardItem? ActiveCard
    {
        get
        {
            var activeList = BuildActiveList();
            if (activeList.Count == 0) return null;
            var idx = NormalizeIndex(ActiveIndex, activeList.Count, Loop);
            return activeList[idx].Item;
        }
    }

    /// <summary>Visible stacked layers ordered back-to-front so the top active card paints last on top.</summary>
    public IReadOnlyList<ArcStackCardLayer> VisibleLayers
    {
        get
        {
            var activeList = BuildActiveList();
            if (activeList.Count == 0)
            {
                return Array.Empty<ArcStackCardLayer>();
            }

            var start = NormalizeIndex(ActiveIndex, activeList.Count, Loop);
            var depth = Math.Min(Math.Clamp(MaxVisibleDepth, 1, 5), activeList.Count);
            var result = new ArcStackCardLayer[depth];

            // Emit back-to-front (highest depth offset first, depth 0 top card last)
            for (var pos = 0; pos < depth; pos++)
            {
                var d = depth - 1 - pos;
                var listIdx = (start + d) % activeList.Count;
                var entry = activeList[listIdx];
                result[pos] = new ArcStackCardLayer(
                    DepthSlot: d,
                    SourceIndex: entry.SourceIndex,
                    Item: entry.Item,
                    IsTop: d == 0,
                    HasAccent: entry.Item.AccentColor.A > 0,
                    OffsetY: d * 10f,
                    Scale: 1f - d * 0.045f,
                    Opacity: MathF.Max(0.45f, 1f - d * 0.22f));
            }
            return result;
        }
    }

    private string CounterText
    {
        get
        {
            var remaining = RemainingCount;
            return remaining == 0
                ? "0 / 0"
                : string.Create(CultureInfo.InvariantCulture, $"{NormalizedActiveIndex + 1} / {remaining}");
        }
    }

    /// <summary>Advances to the next card in the stack and invokes <see cref="OnIndexChange"/>.</summary>
    public void Next()
    {
        var remaining = RemainingCount;
        if (remaining <= 1) return;
        GoTo(NormalizedActiveIndex + 1);
    }

    /// <summary>Moves to the previous card in the stack and invokes <see cref="OnIndexChange"/>.</summary>
    public void Previous()
    {
        var remaining = RemainingCount;
        if (remaining <= 1) return;
        GoTo(NormalizedActiveIndex - 1);
    }

    /// <summary>Navigates directly to <paramref name="index"/> within the remaining cards.</summary>
    public void GoTo(int index)
    {
        var remaining = RemainingCount;
        if (remaining == 0) return;

        var previous = NormalizeIndex(ActiveIndex, remaining, Loop);
        var next = NormalizeIndex(index, remaining, Loop);
        ActiveIndex = next;
        if (next != previous)
        {
            OnIndexChange?.Invoke(next);
        }
    }

    /// <summary>Dismisses the currently active top card, advancing to the next card and raising <see cref="OnDismiss"/>.</summary>
    public void DismissCurrent()
    {
        var activeList = BuildActiveList();
        if (activeList.Count == 0) return;

        var idx = NormalizeIndex(ActiveIndex, activeList.Count, Loop);
        var target = activeList[idx];
        _dismissedIndices.Add(target.SourceIndex);
        _dismissRevision.Value = _dismissRevision.Peek() + 1;

        var nextRemaining = activeList.Count - 1;
        var nextIndex = nextRemaining == 0 ? 0 : Math.Min(idx, nextRemaining - 1);
        ActiveIndex = nextIndex;
        OnDismiss?.Invoke(target.Item, target.SourceIndex);
        OnIndexChange?.Invoke(nextIndex);
    }

    /// <summary>Restores all previously dismissed cards back into the deck.</summary>
    public void ResetDismissed()
    {
        if (_dismissedIndices.Count == 0) return;
        _dismissedIndices.Clear();
        _dismissRevision.Value = _dismissRevision.Peek() + 1;
        ActiveIndex = 0;
        OnIndexChange?.Invoke(0);
    }

    private List<(int SourceIndex, ArcStackCardItem Item)> BuildActiveList()
    {
        _ = _dismissRevision.Value;
        var src = Cards;
        var list = new List<(int, ArcStackCardItem)>();
        if (src is null) return list;

        for (var i = 0; i < src.Count; i++)
        {
            if (!_dismissedIndices.Contains(i))
            {
                list.Add((i, src[i]));
            }
        }
        return list;
    }

    private static int NormalizeIndex(int index, int count, bool loop)
    {
        if (count <= 0) return 0;
        if (!loop) return Math.Clamp(index, 0, count - 1);
        var mod = index % count;
        return mod < 0 ? mod + count : mod;
    }

    private void HandleKeyDown(RoutedEvent e)
    {
        var key = (VirtualKey)e.KeyCode;
        if (key == VirtualKey.Right)
        {
            e.PreventDefault();
            Next();
        }
        else if (key == VirtualKey.Left)
        {
            e.PreventDefault();
            Previous();
        }
        else if (key == VirtualKey.Delete)
        {
            e.PreventDefault();
            DismissCurrent();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _dismissRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Cards;
            _ = ActiveIndex;
            _ = _dismissRevision.Value;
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
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcMediaToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Card Stack", value: CounterText);
    }
}
