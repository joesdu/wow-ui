using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Reusable page header block (<c>ArcPageHeaderBlock.wowui</c> + <c>ArcPageHeaderBlock.wowui.cs</c>)
/// combining a parsed <see cref="ArcBreadcrumb"/> trail, title, optional status badge, subtitle,
/// right-aligned <c>actions</c> named slot, and bottom hairline divider.
/// </summary>
public partial class ArcPageHeaderBlock
{
    private static readonly char[] BreadcrumbSeparators = ['/', '>'];

    /// <summary>Structured breadcrumb entries parsed from <see cref="BreadcrumbPath"/>.</summary>
    public IReadOnlyList<ArcBreadcrumbItem> ParsedBreadcrumbs
    {
        get
        {
            var raw = BreadcrumbPath;
            if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<ArcBreadcrumbItem>();

            var parts = raw.Split(BreadcrumbSeparators, StringSplitOptions.RemoveEmptyEntries);
            var items = new List<ArcBreadcrumbItem>(parts.Length);
            for (var i = 0; i < parts.Length; i++)
            {
                var seg = parts[i].Trim();
                if (seg.Length == 0) continue;
                var key = string.Create(CultureInfo.InvariantCulture, $"crumb-{items.Count}");
                items.Add(new ArcBreadcrumbItem(key, seg));
            }
            return items;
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
            _ = Title;
            _ = Subtitle;
            _ = BadgeText;
            _ = BreadcrumbPath;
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
            name: string.IsNullOrWhiteSpace(Title) ? "Page Header" : Title,
            value: BadgeText,
            helpText: Subtitle);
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

    private void HandleBreadcrumbNavigate(ArcBreadcrumbItem item) => OnBreadcrumbClick?.Invoke(item);
}
