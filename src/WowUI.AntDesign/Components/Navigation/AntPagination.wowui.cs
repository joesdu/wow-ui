using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Size preset for <see cref="AntPagination"/>.</summary>
public enum AntPaginationSize : byte
{
    Default = 0,
    Small = 1
}

/// <summary>
/// Ant Design v5 Pagination (<c>AntPagination.wowui</c> + <c>AntPagination.wowui.cs</c>)
/// featuring smart page-window ellipsis (<c>1 ... 4 5 [6] 7 8 ... 20</c>), ±5 jump buttons,
/// page-size changer, quick jumper, simple mode, and <see cref="ShowTotal"/> formatter.
/// </summary>
public partial class AntPagination
{
    internal readonly record struct PagerToken(string Key, int PageNumber, bool IsJumpPrev, bool IsJumpNext);

    private readonly ScopedState<int> _uncontrolledCurrent = new(1);
    private readonly ScopedState<int> _uncontrolledPageSize = new(10);
    private readonly ScopedState<string> _jumpInput = new(string.Empty);

    /// <summary>Selectable page-size presets cycled by the size changer.</summary>
    public IReadOnlyList<int> PageSizeOptions { get; set; } = [10, 20, 50, 100];

    /// <summary>Two-way text backing the quick-jumper input box.</summary>
    public string JumpInput
    {
        get => _jumpInput.Value;
        set => _jumpInput.Value = value ?? string.Empty;
    }

    /// <summary>Effective page size (>= 1).</summary>
    public int ActivePageSize => Math.Max(1, PageSize ?? _uncontrolledPageSize.Value);

    /// <summary>Total number of pages (>= 1).</summary>
    public int TotalPages => ComputeTotalPages(Total, ActivePageSize);

    /// <summary>Effective clamped current 1-based page number.</summary>
    public int ActiveCurrent => Math.Clamp(Current ?? _uncontrolledCurrent.Value, 1, TotalPages);

    private bool ShouldHide => HideOnSinglePage && TotalPages <= 1;

    private string? ShowTotalText
    {
        get
        {
            if (ShowTotal is null) return null;
            var safeTotal = Math.Max(0, Total);
            var start = safeTotal == 0
                ? 0
                : (int)Math.Min(safeTotal, (((long)ActiveCurrent - 1L) * ActivePageSize) + 1L);
            var end = safeTotal == 0
                ? 0
                : (int)Math.Min(safeTotal, (long)ActiveCurrent * ActivePageSize);
            return ShowTotal(Total, (start, end));
        }
    }

    internal IReadOnlyList<PagerToken> PagerTokens
    {
        get
        {
            var total = TotalPages;
            var cur = ActiveCurrent;
            var list = new List<PagerToken>(9);

            if (total <= 7)
            {
                for (var p = 1; p <= total; p++)
                {
                    list.Add(new PagerToken($"p-{p}", p, false, false));
                }
                return list;
            }

            list.Add(new PagerToken("p-1", 1, false, false));

            var left = (int)Math.Max(2L, (long)cur - 2L);
            var right = (int)Math.Min((long)total - 1L, (long)cur + 2L);
            if (cur <= 4) right = (int)Math.Min((long)total - 1L, 5L);
            if (cur >= total - 3) left = Math.Max(2, total - 4);

            if (left > 2) list.Add(new PagerToken("jump-prev", 0, true, false));
            for (var p = (long)left; p <= right; p++)
            {
                list.Add(new PagerToken(string.Create(CultureInfo.InvariantCulture, $"p-{p}"), (int)p, false, false));
            }
            if (right < total - 1) list.Add(new PagerToken("jump-next", 0, false, true));

            list.Add(new PagerToken($"p-{total}", total, false, false));
            return list;
        }
    }

    /// <summary>Navigates to 1-based <paramref name="page"/> (clamped to <c>[1, TotalPages]</c>).</summary>
    public void GoToPage(int page)
    {
        if (Disabled) return;
        var clamped = Math.Clamp(page, 1, TotalPages);
        if (clamped == ActiveCurrent) return;
        if (!Current.HasValue)
        {
            _uncontrolledCurrent.Value = clamped;
        }
        OnChange?.Invoke(clamped, ActivePageSize);
    }

    /// <summary>Updates the page size and adjusts the current page if out of range.</summary>
    public void ChangePageSize(int nextPageSize)
    {
        if (Disabled || nextPageSize <= 0) return;
        if (!PageSize.HasValue)
        {
            _uncontrolledPageSize.Value = nextPageSize;
        }
        var nextTotal = ComputeTotalPages(Total, nextPageSize);
        var nextPage = Math.Clamp(ActiveCurrent, 1, nextTotal);
        if (!Current.HasValue)
        {
            _uncontrolledCurrent.Value = nextPage;
        }
        OnShowSizeChange?.Invoke(nextPage, nextPageSize);
        OnChange?.Invoke(nextPage, nextPageSize);
    }

    public void GoPrev() => GoToPage((int)Math.Max(1L, (long)ActiveCurrent - 1L));
    public void GoNext() => GoToPage((int)Math.Min(TotalPages, (long)ActiveCurrent + 1L));
    public void JumpPrev() => GoToPage((int)Math.Max(1L, (long)ActiveCurrent - 5L));
    public void JumpNext() => GoToPage((int)Math.Min(TotalPages, (long)ActiveCurrent + 5L));

    private static int ComputeTotalPages(int total, int pageSize)
    {
        var safeTotal = (long)Math.Max(0, total);
        var safeSize = (long)Math.Max(1, pageSize);
        return (int)Math.Max(1L, (safeTotal + safeSize - 1L) / safeSize);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledCurrent.Value = Math.Max(1, DefaultCurrent);
        _uncontrolledPageSize.Value = Math.Max(1, DefaultPageSize);
        _uncontrolledCurrent.Attach(ref disposables);
        _uncontrolledPageSize.Attach(ref disposables);
        _jumpInput.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            var val = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}/{1}", ActiveCurrent, TotalPages);
            ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Pagination", value: val, isEnabled: !Disabled);
        }, scheduler));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = PaginationToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void CyclePageSize()
    {
        if (PageSizeOptions.Count == 0) return;
        var cur = ActivePageSize;
        var idx = -1;
        for (var i = 0; i < PageSizeOptions.Count; i++)
        {
            if (PageSizeOptions[i] == cur) { idx = i; break; }
        }
        var next = PageSizeOptions[(idx + 1) % PageSizeOptions.Count];
        ChangePageSize(next);
    }

    private void HandleJumpKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode == VirtualKey.Enter &&
            int.TryParse(_jumpInput.Peek(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var target))
        {
            GoToPage(target);
            _jumpInput.Value = string.Empty;
        }
    }
}
