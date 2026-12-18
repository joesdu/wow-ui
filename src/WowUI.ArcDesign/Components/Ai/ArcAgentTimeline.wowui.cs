using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Chronological AI agent trace timeline (<c>ArcAgentTimeline.wowui</c> + <c>ArcAgentTimeline.wowui.cs</c>)
/// rendering thoughts, tool calls, tool results, handoffs, and errors with selectable trace cards.
/// </summary>
public partial class ArcAgentTimeline
{
    internal readonly record struct TraceEventRow(
        string RowKey,
        ArcAgentTraceEvent Event,
        bool IsLast,
        bool IsSelected,
        string? DurationLabel);

    internal TraceEventRow[] EventRows
    {
        get
        {
            var src = Events;
            if (src is null || src.Count == 0) return Array.Empty<TraceEventRow>();

            var sel = SelectedEventId;
            var rows = new TraceEventRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var dur = item.DurationMs.HasValue && item.DurationMs.Value > 0
                    ? ArcAiHelper.FormatDurationMs(item.DurationMs.Value)
                    : null;
                var isSelected = !string.IsNullOrEmpty(sel) && string.Equals(item.Id, sel, StringComparison.Ordinal);
                rows[i] = new TraceEventRow($"{i}:{item.Id}", item, i == src.Count - 1, isSelected, dur);
            }
            return rows;
        }
    }

    /// <summary>Selects <paramref name="traceEvent"/>, updates <see cref="SelectedEventId"/>, and invokes <see cref="OnSelectEvent"/>.</summary>
    public void SelectEvent(ArcAgentTraceEvent traceEvent)
    {
        ArgumentNullException.ThrowIfNull(traceEvent);
        SelectedEventId = traceEvent.Id;
        OnSelectEvent?.Invoke(traceEvent);
    }

    /// <summary>Selects the trace event matching <paramref name="eventId"/> if present.</summary>
    public bool SelectEventById(string eventId)
    {
        var src = Events;
        if (src is null || string.IsNullOrEmpty(eventId)) return false;
        for (var i = 0; i < src.Count; i++)
        {
            if (string.Equals(src[i].Id, eventId, StringComparison.Ordinal))
            {
                SelectEvent(src[i]);
                return true;
            }
        }
        return false;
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
            _ = Events;
            _ = SelectedEventId;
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
        var count = Events?.Count ?? 0;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Agent trace timeline",
            value: string.Create(CultureInfo.InvariantCulture, $"{count} events"));
    }

    private void HandleEventKeyDown(RoutedEvent evt, ArcAgentTraceEvent traceEvent)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            SelectEvent(traceEvent);
        }
    }
}
