using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Structured page model displayed inside <see cref="ArcPdfViewer"/>.</summary>
public sealed record ArcPdfPageContent(
    int PageNumber,
    string Title,
    string Body,
    string? Section = null);

/// <summary>
/// Pure managed multi-page document &amp; PDF viewer (<c>ArcPdfViewer.wowui</c> + <c>ArcPdfViewer.wowui.cs</c>)
/// providing thumbnail navigation, document outline sidebar, zoom scaling (<c>25%-300%</c>),
/// full-text page search hit detection, and keyboard page turning.
/// </summary>
public partial class ArcPdfViewer
{
    private const int MinZoom = 25;
    private const int MaxZoom = 300;
    private const int ZoomStep = 25;

    internal sealed record PdfThumbItem(
        int PageNumber,
        string PageNumberText,
        string Title,
        string OutlineLabel,
        bool IsActive,
        bool IsSearchHit);

    internal sealed record PdfParagraph(int Index, string Text);

    /// <summary>Total number of pages in <see cref="Pages"/>.</summary>
    public int PageCount => Pages?.Count ?? 0;

    /// <summary>1-based active page clamped to <c>[1, PageCount]</c> (or <c>0</c> when no pages exist).</summary>
    public int NormalizedCurrentPage
        => PageCount == 0 ? 0 : Math.Clamp(CurrentPage, 1, PageCount);

    /// <summary>Currently active <see cref="ArcPdfPageContent"/>, or <see langword="null"/> when empty.</summary>
    public ArcPdfPageContent? ActivePage
    {
        get
        {
            var pages = Pages;
            if (pages is null || pages.Count == 0) return null;
            var idx = Math.Clamp(CurrentPage, 1, pages.Count) - 1;
            return pages[idx];
        }
    }

    /// <summary>1-based page numbers matching <see cref="SearchQuery"/> (case-insensitive across title, section, and body).</summary>
    public IReadOnlyList<int> SearchHitPages
    {
        get
        {
            var pages = Pages;
            var query = SearchQuery;
            if (pages is null || pages.Count == 0 || string.IsNullOrWhiteSpace(query))
            {
                return Array.Empty<int>();
            }

            var hits = new List<int>();
            for (var i = 0; i < pages.Count; i++)
            {
                if (MatchesSearch(pages[i], query))
                {
                    hits.Add(i + 1);
                }
            }
            return hits;
        }
    }

    internal bool CanPrev => NormalizedCurrentPage > 1;
    internal bool CanNext => PageCount > 0 && NormalizedCurrentPage < PageCount;
    internal bool CanZoomIn => ClampZoom(ZoomPercent) < MaxZoom;
    internal bool CanZoomOut => ClampZoom(ZoomPercent) > MinZoom;

    internal string PageIndicatorText
    {
        get
        {
            var inv = CultureInfo.InvariantCulture;
            return PageCount == 0
                ? "0 / 0"
                : string.Create(inv, $"{NormalizedCurrentPage} / {PageCount}");
        }
    }

    internal string ZoomLabelText
        => string.Create(CultureInfo.InvariantCulture, $"{ClampZoom(ZoomPercent)}%");

    internal string SearchHitSummary
    {
        get
        {
            var hits = SearchHitPages;
            var inv = CultureInfo.InvariantCulture;
            return hits.Count == 1
                ? "1 page match"
                : string.Create(inv, $"{hits.Count} page matches");
        }
    }

    internal string ActivePageTitle => ActivePage?.Title ?? string.Empty;
    internal string? ActivePageSection => ActivePage?.Section;

    internal float SheetWidthPx => MathF.Round(460f * (ClampZoom(ZoomPercent) / 100f));
    internal float TitleFontSizePx => MathF.Max(11f, MathF.Round(18f * (ClampZoom(ZoomPercent) / 100f), 1));
    internal float BodyFontSizePx => MathF.Max(9f, MathF.Round(13.5f * (ClampZoom(ZoomPercent) / 100f), 1));

    internal IReadOnlyList<PdfThumbItem> ThumbnailItems
    {
        get
        {
            var pages = Pages;
            if (pages is null || pages.Count == 0)
            {
                return Array.Empty<PdfThumbItem>();
            }

            var active = NormalizedCurrentPage;
            var query = SearchQuery;
            var hasQuery = !string.IsNullOrWhiteSpace(query);
            var inv = CultureInfo.InvariantCulture;
            var items = new PdfThumbItem[pages.Count];
            for (var i = 0; i < pages.Count; i++)
            {
                var p = pages[i];
                var pageNum = i + 1;
                var title = string.IsNullOrWhiteSpace(p.Title)
                    ? string.Create(inv, $"Page {pageNum}")
                    : p.Title;
                var outline = !string.IsNullOrWhiteSpace(p.Section)
                    ? $"{p.Section} · {title}"
                    : title;
                items[i] = new PdfThumbItem(
                    pageNum,
                    pageNum.ToString(inv),
                    title,
                    outline,
                    pageNum == active,
                    hasQuery && MatchesSearch(p, query));
            }
            return items;
        }
    }

    internal IReadOnlyList<PdfParagraph> ActiveParagraphs
    {
        get
        {
            var body = ActivePage?.Body;
            if (string.IsNullOrEmpty(body))
            {
                return Array.Empty<PdfParagraph>();
            }

            var normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            var parts = normalized.Split('\n');
            var list = new List<PdfParagraph>(parts.Length);
            for (var i = 0; i < parts.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(parts[i]))
                {
                    list.Add(new PdfParagraph(i, parts[i]));
                }
            }
            return list;
        }
    }

    /// <summary>Advances to the next page (clamped at <see cref="PageCount"/>) and invokes <see cref="OnPageChange"/>.</summary>
    public void NextPage()
    {
        if (PageCount == 0) return;
        GoToPage(NormalizedCurrentPage + 1);
    }

    /// <summary>Moves to the previous page (clamped at <c>1</c>) and invokes <see cref="OnPageChange"/>.</summary>
    public void PrevPage()
    {
        if (PageCount == 0) return;
        GoToPage(NormalizedCurrentPage - 1);
    }

    /// <summary>Navigates to 1-based page <paramref name="pageNumber"/> (clamped to valid range) and invokes <see cref="OnPageChange"/> when changed.</summary>
    public void GoToPage(int pageNumber)
    {
        var count = PageCount;
        if (count == 0)
        {
            CurrentPage = 1;
            return;
        }

        var prev = Math.Clamp(CurrentPage, 1, count);
        var next = Math.Clamp(pageNumber, 1, count);
        CurrentPage = next;
        if (next != prev)
        {
            OnPageChange?.Invoke(next);
        }
    }

    /// <summary>Increases <see cref="ZoomPercent"/> by 25% up to 300%.</summary>
    public void ZoomIn() => ZoomPercent = ClampZoom(ClampZoom(ZoomPercent) + ZoomStep);

    /// <summary>Decreases <see cref="ZoomPercent"/> by 25% down to 25%.</summary>
    public void ZoomOut() => ZoomPercent = ClampZoom(ClampZoom(ZoomPercent) - ZoomStep);

    /// <summary>Resets <see cref="ZoomPercent"/> to 100%.</summary>
    public void ResetZoom() => ZoomPercent = 100;

    /// <summary>Toggles visibility of the left thumbnail strip.</summary>
    public void ToggleThumbnails() => ShowThumbnails = !ShowThumbnails;

    /// <summary>Toggles visibility of the document outline panel.</summary>
    public void ToggleOutline() => ShowOutline = !ShowOutline;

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
            _ = DocumentTitle;
            _ = Pages;
            _ = CurrentPage;
            _ = ZoomPercent;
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
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(DocumentTitle) ? "Document Viewer" : DocumentTitle,
            value: $"Page {PageIndicatorText}, {ZoomLabelText}",
            isFocusable: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Right or VirtualKey.PageDown)
        {
            evt.PreventDefault();
            NextPage();
        }
        else if (key is VirtualKey.Left or VirtualKey.PageUp)
        {
            evt.PreventDefault();
            PrevPage();
        }
        else if (key == VirtualKey.Home && PageCount > 0)
        {
            evt.PreventDefault();
            GoToPage(1);
        }
        else if (key == VirtualKey.End && PageCount > 0)
        {
            evt.PreventDefault();
            GoToPage(PageCount);
        }
    }

    private static int ClampZoom(int zoom) => Math.Clamp(zoom, MinZoom, MaxZoom);

    private static bool MatchesSearch(ArcPdfPageContent page, string query)
        => (!string.IsNullOrEmpty(page.Title) && page.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
           || (!string.IsNullOrEmpty(page.Body) && page.Body.Contains(query, StringComparison.OrdinalIgnoreCase))
           || (!string.IsNullOrEmpty(page.Section) && page.Section.Contains(query, StringComparison.OrdinalIgnoreCase));
}
