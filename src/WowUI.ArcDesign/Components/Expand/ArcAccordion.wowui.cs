using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single collapsible panel descriptor for <see cref="ArcAccordion"/>.</summary>
public sealed record ArcAccordionItem(
    string Key,
    string Title,
    string Content = "",
    string? Subtitle = null,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Collapsible accordion panel stack (<c>ArcAccordion.wowui</c> + <c>ArcAccordion.wowui.cs</c>)
/// supporting single-open or multi-open modes, subtitles, icons, compact density, and reactive key control.
/// </summary>
public partial class ArcAccordion
{
    internal sealed record AccordionPanelState(ArcAccordionItem Item, bool IsExpanded);

    private readonly ArcScopedState<string[]> _localExpanded = new(Array.Empty<string>());
    private IReadOnlyList<string>? _lastSyncedExpanded;

    /// <summary>Currently expanded item keys.</summary>
    public IReadOnlyList<string> ActiveExpandedKeys => _localExpanded.Value;

    internal IReadOnlyList<AccordionPanelState> Panels
    {
        get
        {
            var src = Items ?? Array.Empty<ArcAccordionItem>();
            var active = _localExpanded.Value;
            var res = new AccordionPanelState[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                res[i] = new AccordionPanelState(src[i], Array.IndexOf(active, src[i].Key) >= 0);
            }
            return res;
        }
    }

    /// <summary>Returns whether the item matching <paramref name="key"/> is currently expanded.</summary>
    public bool IsExpanded(string key)
        => !string.IsNullOrEmpty(key) && Array.IndexOf(_localExpanded.Value, key) >= 0;

    /// <summary>Toggles expansion of item <paramref name="key"/> respecting <see cref="AllowMultiple"/> and disabled state.</summary>
    public void ToggleItem(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var src = Items ?? Array.Empty<ArcAccordionItem>();
        for (var i = 0; i < src.Count; i++)
        {
            if (string.Equals(src[i].Key, key, StringComparison.Ordinal) && src[i].Disabled)
            {
                return;
            }
        }

        var current = _localExpanded.Peek();
        var isOpen = Array.IndexOf(current, key) >= 0;
        string[] next;
        if (!AllowMultiple)
        {
            next = isOpen ? Array.Empty<string>() : [key];
        }
        else
        {
            var list = new List<string>(current);
            if (isOpen) list.Remove(key);
            else list.Add(key);
            next = list.ToArray();
        }

        _localExpanded.Value = next;
        OnChange?.Invoke(next);
    }

    /// <summary>Expands all non-disabled items (or the first item if <see cref="AllowMultiple"/> is false).</summary>
    public void ExpandAll()
    {
        var src = Items ?? Array.Empty<ArcAccordionItem>();
        var list = new List<string>(src.Count);
        for (var i = 0; i < src.Count; i++)
        {
            if (src[i].Disabled) continue;
            list.Add(src[i].Key);
            if (!AllowMultiple) break;
        }
        var next = list.ToArray();
        _localExpanded.Value = next;
        OnChange?.Invoke(next);
    }

    /// <summary>Collapses all expanded panels.</summary>
    public void CollapseAll()
    {
        if (_localExpanded.Peek().Length == 0) return;
        _localExpanded.Value = Array.Empty<string>();
        OnChange?.Invoke(Array.Empty<string>());
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedExpanded = ExpandedKeys;
        _localExpanded.Value = ExpandedKeys is not null ? [.. ExpandedKeys] : Array.Empty<string>();
        _localExpanded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var next = ExpandedKeys;
            if (!ReferenceEquals(next, _lastSyncedExpanded))
            {
                _lastSyncedExpanded = next;
                _localExpanded.Value = next is not null ? [.. next] : Array.Empty<string>();
            }
        }, scheduler));

        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Group, name: "Accordion");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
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
}
