using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design pagination bar (<c>ArcPagination.wowui</c> + <c>ArcPagination.wowui.cs</c>)
/// with previous/next arrows, configurable <see cref="SiblingCount"/> page window, jump-by-5 ellipsis buttons,
/// compact mode, and range/page-size summary text.
/// </summary>
public partial class ArcPagination
{
    internal readonly record struct PageToken(string Key, int PageNumber, bool IsJumpPrev, bool IsJumpNext);

    private readonly ArcScopedState<int> _uncontrolledPage = new(1);

    /// <summary>Effective page size (<c>&gt;= 1</c>).</summary>
    public int EffectivePageSize => Math.Max(1, PageSize);

    /// <summary>Total number of pages (<c>&gt;= 1</c>).</summary>
    public int TotalPages => (int)Math.Max(1L, ((long)Math.Max(0, TotalItems) + EffectivePageSize - 1L) / EffectivePageSize);

    /// <summary>Effective 1-based active page clamped to <c>[1, TotalPages]</c>.</summary>
    public int ActivePage => Math.Clamp(CurrentPage ?? _uncontrolledPage.Value, 1, TotalPages);

    /// <summary>Formatted summary describing the visible item range and page size.</summary>
    public string PageSummaryText
    {
        get
        {
            var total = Math.Max(0, TotalItems);
            if (total == 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"0 items ({EffectivePageSize} / page)");
            }
            var start = (int)Math.Min(total, (((long)ActivePage - 1L) * EffectivePageSize) + 1L);
            var end = (int)Math.Min(total, (long)ActivePage * EffectivePageSize);
            return string.Create(CultureInfo.InvariantCulture, $"{start}-{end} of {total} ({EffectivePageSize} / page)");
        }
    }

    internal IReadOnlyList<PageToken> PageTokens
    {
        get
        {
            var total = TotalPages;
            var cur = ActivePage;
            var siblings = (long)Math.Max(0, SiblingCount);
            var fullSlots = (siblings * 2L) + 5L;

            var initialCap = (int)Math.Min(total, Math.Min(64L, fullSlots + 2L));
            var list = new List<PageToken>(Math.Max(4, initialCap));
            if (total <= fullSlots)
            {
                for (var p = 1; p <= total; p++)
                {
                    list.Add(new PageToken($"p-{p}", p, false, false));
                }
                return list;
            }

            list.Add(new PageToken("p-1", 1, false, false));

            var left = Math.Max(2L, cur - siblings);
            var right = Math.Min((long)total - 1L, cur + siblings);

            var windowSize = (siblings * 2L) + 1L;
            if (cur <= siblings + 2L)
            {
                right = Math.Min((long)total - 1L, Math.Max(right, windowSize + 1L));
            }
            if (cur >= total - siblings - 1L)
            {
                left = Math.Max(2L, Math.Min(left, total - windowSize));
            }

            if (left > 2L)
            {
                list.Add(new PageToken("jump-prev", 0, true, false));
            }

            for (var p = left; p <= right; p++)
            {
                list.Add(new PageToken(string.Create(CultureInfo.InvariantCulture, $"p-{p}"), (int)p, false, false));
            }

            if (right < total - 1L)
            {
                list.Add(new PageToken("jump-next", 0, false, true));
            }

            list.Add(new PageToken($"p-{total}", total, false, false));
            return list;
        }
    }

    /// <summary>Navigates to 1-based <paramref name="page"/> (clamped to <c>[1, TotalPages]</c>) and invokes <see cref="OnPageChange"/>.</summary>
    public void GoToPage(int page)
    {
        if (Disabled) return;
        var clamped = Math.Clamp(page, 1, TotalPages);
        if (clamped == ActivePage) return;

        if (!CurrentPage.HasValue)
        {
            _uncontrolledPage.Value = clamped;
        }
        else
        {
            CurrentPage = clamped;
        }

        OnPageChange?.Invoke(clamped);
    }

    /// <summary>Navigates to the previous page.</summary>
    public void GoPrev() => GoToPage((int)Math.Max(1L, (long)ActivePage - 1L));

    /// <summary>Navigates to the next page.</summary>
    public void GoNext() => GoToPage((int)Math.Min(TotalPages, (long)ActivePage + 1L));

    /// <summary>Jumps backward by 5 pages.</summary>
    public void JumpPrev() => GoToPage((int)Math.Max(1L, (long)ActivePage - 5L));

    /// <summary>Jumps forward by 5 pages.</summary>
    public void JumpNext() => GoToPage((int)Math.Min(TotalPages, (long)ActivePage + 5L));

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledPage.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var value = string.Create(CultureInfo.InvariantCulture, $"{ActivePage}/{TotalPages}");
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Pagination",
                value: value,
                isEnabled: !Disabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcNavigationToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
