using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single emoji or icon reaction chip rendered inside <see cref="ArcReactions"/>.</summary>
public sealed record ArcReactionItem(
    string Key,
    string Label,
    int Count = 0,
    bool Active = false,
    ArcIconName Icon = ArcIconName.None);

/// <summary>
/// Interactive emoji/icon reaction bar (<c>ArcReactions.wowui</c> + <c>ArcReactions.wowui.cs</c>)
/// with live toggleable active chips, automatic count adjustments, and an optional add-reaction button.
/// </summary>
public partial class ArcReactions
{
    internal readonly record struct ResolvedReaction(
        ArcReactionItem Item,
        bool IsActive,
        int DisplayCount,
        string CountText);

    private readonly ArcScopedState<IReadOnlyList<ArcReactionItem>> _items = new(Array.Empty<ArcReactionItem>());
    private readonly ArcScopedState<int> _toggleVersion = new(0);
    private readonly Dictionary<string, bool> _activeOverrides = new(StringComparer.Ordinal);

    /// <summary>Reaction chips rendered in the bar.</summary>
    public IReadOnlyList<ArcReactionItem> Items
    {
        get => _items.Value;
        set
        {
            _activeOverrides.Clear();
            _items.Value = value ?? Array.Empty<ArcReactionItem>();
        }
    }

    internal IReadOnlyList<ResolvedReaction> ResolvedItems
    {
        get
        {
            _ = _toggleVersion.Value;
            var src = _items.Value;
            if (src.Count == 0) return Array.Empty<ResolvedReaction>();

            var res = new ResolvedReaction[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var active = _activeOverrides.TryGetValue(item.Key, out var overridden) ? overridden : item.Active;
                var delta = active == item.Active ? 0 : (active ? 1 : -1);
                var count = Math.Max(0, item.Count + delta);
                res[i] = new ResolvedReaction(item, active, count, count.ToString(CultureInfo.InvariantCulture));
            }
            return res;
        }
    }

    /// <summary>Toggles active state for the reaction matching <paramref name="key"/> and invokes <see cref="OnToggleReaction"/>.</summary>
    public void ToggleReaction(string key)
    {
        var src = _items.Peek();
        ArcReactionItem? found = null;
        for (var i = 0; i < src.Count; i++)
        {
            if (string.Equals(src[i].Key, key, StringComparison.Ordinal))
            {
                found = src[i];
                break;
            }
        }
        if (found is null) return;

        var current = _activeOverrides.TryGetValue(found.Key, out var overridden) ? overridden : found.Active;
        var next = !current;
        _activeOverrides[found.Key] = next;
        _toggleVersion.Value = _toggleVersion.Peek() + 1;

        var delta = next == found.Active ? 0 : (next ? 1 : -1);
        var updated = found with { Active = next, Count = Math.Max(0, found.Count + delta) };
        OnToggleReaction?.Invoke(updated, next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
        _toggleVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _items.Value;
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
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = _items.Peek().Count;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Reactions",
            value: string.Create(CultureInfo.InvariantCulture, $"{count} reactions"));
    }

    private void HandleChipKeyDown(RoutedEvent evt, string key)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk == VirtualKey.Enter || vk == VirtualKey.Space)
        {
            evt.PreventDefault();
            ToggleReaction(key);
        }
    }

    private void HandleAddClick() => OnAddReaction?.Invoke();

    private void HandleAddKeyDown(RoutedEvent evt)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk == VirtualKey.Enter || vk == VirtualKey.Space)
        {
            evt.PreventDefault();
            OnAddReaction?.Invoke();
        }
    }
}
