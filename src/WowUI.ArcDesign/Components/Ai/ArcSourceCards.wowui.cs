using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Horizontal wrapping grounding &amp; citation source cards (<c>ArcSourceCards.wowui</c> + <c>ArcSourceCards.wowui.cs</c>)
/// displaying indexed citation badges, source domains, titles, snippets, and click selection.
/// </summary>
public partial class ArcSourceCards
{
    internal readonly record struct SourceCardRow(
        string RowKey,
        int Index,
        string IndexLabel,
        ArcCitationSource Source,
        bool IsSelected);

    internal SourceCardRow[] SourceRows
    {
        get
        {
            var src = Sources;
            if (src is null || src.Count == 0) return Array.Empty<SourceCardRow>();

            var sel = SelectedIndex;
            var rows = new SourceCardRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var num = item.CitationIndex > 0 ? item.CitationIndex : i + 1;
                rows[i] = new SourceCardRow(
                    $"{i}:{item.Id}",
                    i,
                    string.Create(CultureInfo.InvariantCulture, $"[{num}]"),
                    item,
                    i == sel);
            }
            return rows;
        }
    }

    /// <summary>Selects and opens the source at <paramref name="index"/>, firing <see cref="OnOpenSource"/>.</summary>
    public bool OpenSource(int index)
    {
        var src = Sources;
        if (src is null || index < 0 || index >= src.Count) return false;
        SelectedIndex = index;
        OnOpenSource?.Invoke(src[index], index);
        return true;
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
            _ = Sources;
            _ = SelectedIndex;
            _ = Compact;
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
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = Sources?.Count ?? 0;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: !string.IsNullOrEmpty(Heading) ? Heading : "Citation sources",
            value: string.Create(CultureInfo.InvariantCulture, $"{count} sources"));
    }

    private void HandleSourceKeyDown(RoutedEvent evt, int index)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            _ = OpenSource(index);
        }
    }
}
