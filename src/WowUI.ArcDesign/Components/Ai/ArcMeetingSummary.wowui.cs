using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Structured AI meeting summary card (<c>ArcMeetingSummary.wowui</c> + <c>ArcMeetingSummary.wowui.cs</c>)
/// featuring an executive summary, key decisions list, and interactive checkable action items with owner/due pills.
/// </summary>
public partial class ArcMeetingSummary
{
    internal readonly record struct DecisionRow(string Key, string Text);

    internal readonly record struct ResolvedActionItemRow(
        string RowKey,
        ArcMeetingActionItem Item,
        bool IsCompleted);

    private readonly ArcScopedState<int> _toggleVersion = new(0);
    private readonly Dictionary<string, bool> _completionOverrides = new(StringComparer.Ordinal);

    /// <summary>Count of currently completed meeting action items.</summary>
    public int CompletedActionCount
    {
        get
        {
            _ = _toggleVersion.Value;
            var src = ActionItems;
            if (src is null || src.Count == 0) return 0;
            var done = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (IsItemCompleted(src[i])) done++;
            }
            return done;
        }
    }

    private string ActionSummaryLabel
    {
        get
        {
            var total = ActionItems?.Count ?? 0;
            return string.Create(CultureInfo.InvariantCulture, $"{CompletedActionCount}/{total} completed");
        }
    }

    internal DecisionRow[] DecisionRows
    {
        get
        {
            var src = KeyDecisions;
            if (src is null || src.Count == 0) return Array.Empty<DecisionRow>();
            var list = new List<DecisionRow>(src.Count);
            for (var i = 0; i < src.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(src[i]))
                {
                    list.Add(new DecisionRow($"{i}:{src[i]}", src[i]));
                }
            }
            return list.ToArray();
        }
    }

    internal ResolvedActionItemRow[] ResolvedActions
    {
        get
        {
            _ = _toggleVersion.Value;
            var src = ActionItems;
            if (src is null || src.Count == 0) return Array.Empty<ResolvedActionItemRow>();
            var rows = new ResolvedActionItemRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                rows[i] = new ResolvedActionItemRow($"{i}:{item.Id}", item, IsItemCompleted(item));
            }
            return rows;
        }
    }

    /// <summary>Toggles completion of the action item matching <paramref name="itemId"/> and raises <see cref="OnToggleActionItem"/>.</summary>
    public bool ToggleActionItem(string itemId)
    {
        var src = ActionItems;
        if (src is null || string.IsNullOrEmpty(itemId)) return false;
        for (var i = 0; i < src.Count; i++)
        {
            var item = src[i];
            if (string.Equals(item.Id, itemId, StringComparison.Ordinal))
            {
                var next = !IsItemCompleted(item);
                _completionOverrides[item.Id] = next;
                _toggleVersion.Value = _toggleVersion.Peek() + 1;
                OnToggleActionItem?.Invoke(item with { Completed = next }, next);
                return true;
            }
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _toggleVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = ActionItems;
            _ = _toggleVersion.Value;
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
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Meeting summary",
            value: ActionSummaryLabel);
    }

    private bool IsItemCompleted(ArcMeetingActionItem item)
        => _completionOverrides.TryGetValue(item.Id, out var ov) ? ov : item.Completed;

    private void HandleActionKeyDown(RoutedEvent evt, string itemId)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            _ = ToggleActionItem(itemId);
        }
    }
}
