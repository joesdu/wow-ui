using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Viewport fit mode for <see cref="ArcPageViewer"/>.</summary>
public enum ArcPageFitMode : byte
{
    FitWidth = 0,
    FitPage = 1,
    ActualSize = 2
}

/// <summary>
/// Multi-page document and slide viewer (<c>ArcPageViewer.wowui</c> + <c>ArcPageViewer.wowui.cs</c>)
/// providing page navigation (<see cref="GoToPage"/>, <see cref="PreviousPage"/>, <see cref="NextPage"/>),
/// bounded zoom controls (<see cref="ZoomIn"/>, <see cref="ZoomOut"/>, <see cref="ResetZoom"/>),
/// fit-mode switching, keyboard navigation, and default <c>&lt;slot /&gt;</c> hosting.
/// </summary>
public partial class ArcPageViewer
{
    /// <summary>Effective total page count (at least 1).</summary>
    public int EffectiveTotalPages => Math.Max(1, TotalPages);

    /// <summary>Current 1-based page clamped to <c>[1, EffectiveTotalPages]</c>.</summary>
    public int EffectiveCurrentPage => Math.Clamp(CurrentPage, 1, EffectiveTotalPages);

    /// <summary>Clamped zoom percentage within <c>[MinZoomPercent, MaxZoomPercent]</c>.</summary>
    public int ClampedZoomPercent
    {
        get
        {
            var min = Math.Max(10, MinZoomPercent);
            var max = Math.Max(min, MaxZoomPercent);
            return Math.Clamp(ZoomPercent, min, max);
        }
    }

    /// <summary>Normalized compositor scale factor derived from <see cref="ClampedZoomPercent"/>.</summary>
    public float ZoomScale => ClampedZoomPercent * 0.01f;

    /// <summary>True when navigating to a previous page is possible.</summary>
    public bool CanGoPrevious => EffectiveCurrentPage > 1;

    /// <summary>True when navigating to a next page is possible.</summary>
    public bool CanGoNext => EffectiveCurrentPage < EffectiveTotalPages;

    private string PageCounterText => string.Create(CultureInfo.InvariantCulture, $"{EffectiveCurrentPage} / {EffectiveTotalPages}");
    private string ZoomText => string.Create(CultureInfo.InvariantCulture, $"{ClampedZoomPercent}%");

    private string FitModeLabel => FitMode switch
    {
        ArcPageFitMode.FitPage => "Fit Page",
        ArcPageFitMode.ActualSize => "1:1",
        _ => "Fit Width"
    };

    private string FitModeAttr => FitMode switch
    {
        ArcPageFitMode.FitPage => "page",
        ArcPageFitMode.ActualSize => "actual",
        _ => "width"
    };

    /// <summary>Navigates to 1-based page <paramref name="page"/> clamped to valid bounds and invokes <see cref="OnPageChange"/>.</summary>
    public void GoToPage(int page)
    {
        var prev = EffectiveCurrentPage;
        var next = Math.Clamp(page, 1, EffectiveTotalPages);
        CurrentPage = next;
        if (next != prev)
        {
            OnPageChange?.Invoke(next);
        }
    }

    /// <summary>Moves to the previous page if not already on page 1.</summary>
    public void PreviousPage() => GoToPage(EffectiveCurrentPage - 1);

    /// <summary>Moves to the next page if not already on the last page.</summary>
    public void NextPage() => GoToPage(EffectiveCurrentPage + 1);

    /// <summary>Increases zoom by <see cref="ZoomStepPercent"/> up to <see cref="MaxZoomPercent"/>.</summary>
    public void ZoomIn() => SetZoomPercent(ClampedZoomPercent + Math.Max(5, ZoomStepPercent));

    /// <summary>Decreases zoom by <see cref="ZoomStepPercent"/> down to <see cref="MinZoomPercent"/>.</summary>
    public void ZoomOut() => SetZoomPercent(ClampedZoomPercent - Math.Max(5, ZoomStepPercent));

    /// <summary>Resets zoom back to 100%.</summary>
    public void ResetZoom() => SetZoomPercent(100);

    /// <summary>Sets <see cref="ZoomPercent"/> clamped within valid limits and invokes <see cref="OnZoomChange"/> when changed.</summary>
    public void SetZoomPercent(int percent)
    {
        var min = Math.Max(10, MinZoomPercent);
        var max = Math.Max(min, MaxZoomPercent);
        var prev = ClampedZoomPercent;
        var next = Math.Clamp(percent, min, max);
        ZoomPercent = next;
        if (next != prev)
        {
            OnZoomChange?.Invoke(next);
        }
    }

    /// <summary>Cycles <see cref="FitMode"/> across <c>FitWidth -&gt; FitPage -&gt; ActualSize</c>.</summary>
    public void CycleFitMode()
    {
        FitMode = FitMode switch
        {
            ArcPageFitMode.FitWidth => ArcPageFitMode.FitPage,
            ArcPageFitMode.FitPage => ArcPageFitMode.ActualSize,
            _ => ArcPageFitMode.FitWidth
        };
        if (FitMode == ArcPageFitMode.ActualSize)
        {
            ResetZoom();
        }
    }

    private void HandleKeyDown(RoutedEvent e)
    {
        var key = (VirtualKey)e.KeyCode;
        if (key is VirtualKey.PageDown or VirtualKey.Right)
        {
            e.PreventDefault();
            NextPage();
        }
        else if (key is VirtualKey.PageUp or VirtualKey.Left)
        {
            e.PreventDefault();
            PreviousPage();
        }
        else if (key == VirtualKey.Home)
        {
            e.PreventDefault();
            GoToPage(1);
        }
        else if (key == VirtualKey.End)
        {
            e.PreventDefault();
            GoToPage(EffectiveTotalPages);
        }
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
            _ = CurrentPage;
            _ = TotalPages;
            _ = ZoomPercent;
            _ = PageTitle;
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
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcMediaToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        var name = !string.IsNullOrEmpty(PageTitle) ? PageTitle : "Page Viewer";
        var value = string.Create(CultureInfo.InvariantCulture, $"Page {EffectiveCurrentPage} of {EffectiveTotalPages}, {ClampedZoomPercent}%");
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: value);
    }
}
