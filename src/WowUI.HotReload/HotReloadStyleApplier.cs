using WowUI.Core;
using WowUI.Style;

namespace WowUI.HotReload;

/// <summary>Summary of applying a hot-swapped <see cref="ResolvedStyleSheet"/> across a live component subtree.</summary>
public readonly record struct HotReloadStyleApplyStats(StyleChangeImpact Impact, int UpdatedNodes);

/// <summary>
/// Applies hot-swapped <see cref="ResolvedStyleSheet"/> instances across an existing <see cref="NodeArena"/> subtree
/// without destroying nodes, detaching reactive effects, or losing component state.
/// </summary>
public static class HotReloadStyleApplier
{
    /// <summary>
    /// Resolves <paramref name="sheet"/> across <paramref name="root"/> and all live descendants in top-down order.
    /// Scoped sheets are registered via <see cref="StyleResolver.RegisterScopedStyleSheet"/> and resolved with
    /// <see cref="StyleResolver.ResolveTree"/> (preserving strict component scope isolation); unscoped sheets replace
    /// any prior global hot-swapped sheet cleanly via <see cref="StyleResolver.AddGlobalStyleSheet"/> or direct tree application.
    /// </summary>
    public static HotReloadStyleApplyStats ApplySubtree(
        NodeArena arena,
        NodeId root,
        ResolvedStyleSheet sheet,
        ResolvedStyleSheet? previousGlobalSheet = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(sheet);

        if (root.IsNone || !arena.IsAlive(root))
        {
            return default;
        }

        if (previousGlobalSheet is not null && !previousGlobalSheet.IsScoped)
        {
            StyleResolver.RemoveGlobalStyleSheet(arena, previousGlobalSheet);
        }

        StyleChangeImpact impact;
        if (sheet.IsScoped)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            impact = StyleResolver.ResolveTree(arena, root);
        }
        else if (StyleResolver.GetNodeScope(arena, root) != 0)
        {
            StyleResolver.AddGlobalStyleSheet(arena, sheet);
            impact = StyleResolver.ResolveTree(arena, root);
        }
        else
        {
            impact = StyleResolver.ApplyStyleTree(arena, root, sheet);
        }

        var updatedNodes = CountSubtreeNodes(arena, root);
        return new HotReloadStyleApplyStats(impact, updatedNodes);
    }

    private static int CountSubtreeNodes(NodeArena arena, NodeId root)
    {
        var count = 0;
        var stack = new Stack<NodeId>(16);
        stack.Push(root);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!arena.IsAlive(node)) continue;
            count++;

            var child = arena.GetTopology(node).FirstChild;
            while (!child.IsNone)
            {
                stack.Push(child);
                child = arena.GetTopology(child).NextSibling;
            }
        }

        return count;
    }
}
