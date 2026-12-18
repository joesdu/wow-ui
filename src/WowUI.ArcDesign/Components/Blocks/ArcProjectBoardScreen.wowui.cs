using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Kanban multi-column project board screen (<c>ArcProjectBoardScreen.wowui</c> + <c>ArcProjectBoardScreen.wowui.cs</c>)
/// rendering stage lanes with accent headers, card count badges, clickable task cards, and per-lane add actions.
/// </summary>
public partial class ArcProjectBoardScreen
{
    internal sealed record IndexedCard(ArcKanbanCard Card, bool IsSelected);
    internal sealed record IndexedColumn(ArcKanbanColumn Column, IndexedCard[] Cards);

    private readonly ArcScopedState<string?> _selectedCardId = new(null);

    /// <summary>Identifier of the most recently clicked card, if any.</summary>
    public string? SelectedCardId => _selectedCardId.Value;

    private IReadOnlyList<ArcKanbanColumn> SafeColumns => Columns ?? Array.Empty<ArcKanbanColumn>();

    private string BoardSummaryLabel
    {
        get
        {
            var cols = SafeColumns;
            var totalCards = 0;
            for (var i = 0; i < cols.Count; i++)
            {
                totalCards += cols[i].Cards?.Count ?? 0;
            }
            return string.Create(CultureInfo.InvariantCulture, $"{cols.Count} stages · {totalCards} tasks");
        }
    }

    internal IndexedColumn[] IndexedColumns
    {
        get
        {
            var cols = SafeColumns;
            var sel = _selectedCardId.Value;
            var result = new IndexedColumn[cols.Count];
            for (var i = 0; i < cols.Count; i++)
            {
                var col = cols[i];
                var srcCards = col.Cards;
                if (srcCards is null || srcCards.Count == 0)
                {
                    result[i] = new IndexedColumn(col, Array.Empty<IndexedCard>());
                }
                else
                {
                    var cards = new IndexedCard[srcCards.Count];
                    for (var j = 0; j < srcCards.Count; j++)
                    {
                        var c = srcCards[j];
                        cards[j] = new IndexedCard(c, string.Equals(c.Id, sel, StringComparison.Ordinal));
                    }
                    result[i] = new IndexedColumn(col, cards);
                }
            }
            return result;
        }
    }

    /// <summary>Selects <paramref name="card"/> and invokes <see cref="OnCardClick"/>.</summary>
    public void SelectCard(ArcKanbanCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        _selectedCardId.Value = card.Id;
        OnCardClick?.Invoke(card);
    }

    /// <summary>Requests adding a card to column <paramref name="columnId"/> via <see cref="OnAddCard"/>.</summary>
    public void AddCard(string columnId)
    {
        if (string.IsNullOrEmpty(columnId)) return;
        OnAddCard?.Invoke(columnId);
    }

    private static string FormatPriority(ArcStatus priority) => priority switch
    {
        ArcStatus.Danger => "Urgent",
        ArcStatus.Warning => "High",
        ArcStatus.Info => "Normal",
        ArcStatus.Success => "Low",
        _ => "Task"
    };

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedCardId.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = BoardSummaryLabel;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(Title) ? "Project Board" : Title,
            value: BoardSummaryLabel);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
