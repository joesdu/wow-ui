using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Clamped multi-line text component (<c>ArcExpandableText.wowui</c> + <c>ArcExpandableText.wowui.cs</c>)
/// with word-boundary truncation and an interactive "Show more / Show less" toggle.
/// </summary>
public partial class ArcExpandableText
{
    private readonly ArcScopedState<bool> _localExpanded = new(false);
    private bool _lastSyncedExpanded;

    /// <summary>Current expanded state.</summary>
    public bool IsExpanded => _localExpanded.Value;

    /// <summary>True when <see cref="Text"/> exceeds <see cref="CollapsedCharLimit"/> and can be expanded.</summary>
    public bool CanExpand
    {
        get
        {
            var limit = Math.Max(1, CollapsedCharLimit);
            return !string.IsNullOrEmpty(Text) && Text.Length > limit;
        }
    }

    /// <summary>Formatted text currently displayed (full or clamped with ellipsis).</summary>
    public string DisplayText
    {
        get
        {
            var src = Text ?? string.Empty;
            var limit = Math.Max(1, CollapsedCharLimit);
            if (_localExpanded.Value || src.Length <= limit)
            {
                return src;
            }

            var cut = limit;
            // Backtrack slightly to a word boundary if one exists near the limit
            var minWordCut = Math.Max(1, limit - 24);
            for (var i = limit; i >= minWordCut; i--)
            {
                if (char.IsWhiteSpace(src[i]))
                {
                    cut = i;
                    break;
                }
            }
            return src[..cut].TrimEnd() + "...";
        }
    }

    /// <summary>Toggles expanded state and raises <see cref="OnExpandedChange"/>.</summary>
    public void Toggle() => SetExpanded(!_localExpanded.Peek());

    /// <summary>Sets expanded state explicitly.</summary>
    public void SetExpanded(bool next)
    {
        if (_localExpanded.Peek() == next) return;
        _localExpanded.Value = next;
        OnExpandedChange?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedExpanded = Expanded;
        _localExpanded.Value = Expanded;
        _localExpanded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Expanded;
            if (next != _lastSyncedExpanded)
            {
                _lastSyncedExpanded = next;
                _localExpanded.Value = next;
            }
        }, scheduler));

        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Text, name: "Expandable Text");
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
