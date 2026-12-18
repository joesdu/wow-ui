using System.Text;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.HotReload;

/// <summary>Summary statistics of an in-place live template patch.</summary>
public readonly record struct HotReloadTemplateApplyStats(
    int TextUpdatedNodes,
    int ClassUpdatedNodes,
    int TotalUpdatedNodes);

/// <summary>Telemetry raised when the fast-path template watcher patches static text/classes in place.</summary>
public readonly record struct HotReloadTemplatePatchEvent(
    string FilePath,
    int PatchGeneration,
    double TotalEndToEndMs,
    int TextUpdatedNodes,
    int ClassUpdatedNodes,
    int TotalUpdatedNodes,
    bool AlsoSwappedStyles);

internal sealed class HotReloadNodePatch
{
    public required int[] ChildPath { get; init; }
    public required ElementTag ExpectedTag { get; init; }
    public bool HasNewText { get; init; }
    public string? NewText { get; init; }
    public string[]? RemovedClasses { get; init; }
    public string[]? AddedClasses { get; init; }
}

internal sealed class HotReloadTemplatePatchPlan
{
    public required IReadOnlyList<HotReloadNodePatch> Patches { get; init; }
    public required bool StyleChanged { get; init; }
}

/// <summary>
/// Zero-reflection AST-to-NodeArena fast-path patcher for safe &lt;template&gt; edits
/// (static text content and static <c>class</c> attributes) when element tree topology,
/// directives, &lt;script&gt;, and dynamic bindings remain unchanged.
/// </summary>
internal static class HotReloadTemplatePatcher
{
    private static readonly char[] SpaceSeparators = [' ', '\t', '\r', '\n'];

    public static HotReloadTemplatePatchPlan? TryBuildPatch(WowUiDocument previousDoc, WowUiDocument nextDoc)
    {
        if (previousDoc is null || nextDoc is null) return null;
        if (previousDoc.TemplateRoot is null || nextDoc.TemplateRoot is null) return null;

        for (var i = 0; i < nextDoc.Diagnostics.Count; i++)
        {
            if (nextDoc.Diagnostics[i].Severity == WowDiagnosticSeverity.Error)
            {
                return null;
            }
        }

        if (!HasSameNonTemplateSections(previousDoc, nextDoc))
        {
            return null;
        }

        var patches = new List<HotReloadNodePatch>();
        var pathStack = new List<int>(8);
        if (!DiffElement(previousDoc.TemplateRoot, nextDoc.TemplateRoot, pathStack, patches))
        {
            return null;
        }

        if (patches.Count == 0)
        {
            return null;
        }

        var styleChanged = !string.Equals(
            NormalizeText(previousDoc.StyleRaw),
            NormalizeText(nextDoc.StyleRaw),
            StringComparison.Ordinal);

        return new HotReloadTemplatePatchPlan
        {
            Patches = patches,
            StyleChanged = styleChanged
        };
    }

    public static HotReloadTemplateApplyStats Apply(
        NodeArena arena,
        NodeId rootNode,
        HotReloadTemplatePatchPlan plan)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode) || plan.Patches.Count == 0)
        {
            return default;
        }

        var textUpdated = 0;
        var classUpdated = 0;
        var totalUpdated = 0;

        for (var i = 0; i < plan.Patches.Count; i++)
        {
            var patch = plan.Patches[i];
            var target = ResolveNodeByPath(arena, rootNode, patch.ChildPath);
            if (target.IsNone || !arena.IsAlive(target) || arena.GetTag(target) != patch.ExpectedTag)
            {
                continue;
            }

            var nodeChanged = false;
            if (patch.HasNewText)
            {
                var nextText = patch.NewText ?? string.Empty;
                if (!string.Equals(arena.GetText(target), nextText, StringComparison.Ordinal))
                {
                    arena.SetText(target, nextText);
                    textUpdated++;
                    nodeChanged = true;
                }
            }

            var classesTouched = false;
            if (patch.RemovedClasses is { Length: > 0 })
            {
                for (var r = 0; r < patch.RemovedClasses.Length; r++)
                {
                    arena.ToggleClass(target, CssAtomRegistry.Intern(patch.RemovedClasses[r]), false);
                    classesTouched = true;
                }
            }

            if (patch.AddedClasses is { Length: > 0 })
            {
                for (var a = 0; a < patch.AddedClasses.Length; a++)
                {
                    arena.ToggleClass(target, CssAtomRegistry.Intern(patch.AddedClasses[a]), true);
                    classesTouched = true;
                }
            }

            if (classesTouched)
            {
                StyleResolver.ResolveNode(arena, target);
                arena.MarkDirty(target, DirtyFlags.Layout | DirtyFlags.Paint);
                classUpdated++;
                nodeChanged = true;
            }

            if (nodeChanged)
            {
                totalUpdated++;
            }
        }

        if (totalUpdated > 0)
        {
            arena.MarkDirty(rootNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        return new HotReloadTemplateApplyStats(textUpdated, classUpdated, totalUpdated);
    }

    private static NodeId ResolveNodeByPath(NodeArena arena, NodeId root, int[] path)
    {
        var current = root;
        for (var i = 0; i < path.Length; i++)
        {
            if (current.IsNone || !arena.IsAlive(current)) return NodeId.None;
            var child = arena.GetTopology(current).FirstChild;
            var targetIndex = path[i];
            for (var step = 0; step < targetIndex && !child.IsNone; step++)
            {
                child = arena.GetTopology(child).NextSibling;
            }
            if (child.IsNone) return NodeId.None;
            current = child;
        }
        return current;
    }

    private static bool DiffElement(
        WowTemplateElement prev,
        WowTemplateElement next,
        List<int> pathStack,
        List<HotReloadNodePatch> patches)
    {
        if (prev.IsCustomComponent || next.IsCustomComponent || prev.IsSlotOutlet || next.IsSlotOutlet)
        {
            return false;
        }

        if (!string.Equals(prev.Tag, next.Tag, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // All non-'class' attributes (events, reactive bindings, style:*, bind:*, ref, data-*) must match identically.
        if (!HaveSameNonClassAttributes(prev, next, out var dynamicBoundClasses))
        {
            return false;
        }

        // Diff static 'class' attribute tokens (ignoring any class controlled by class:<name>={expr}).
        ComputeStaticClassDiff(prev, next, dynamicBoundClasses, out var removedClasses, out var addedClasses);

        // Separate structural child nodes from inline text/interpolation parts.
        var prevStruct = CollectStructuralChildren(prev);
        var nextStruct = CollectStructuralChildren(next);
        if (prevStruct.Count != nextStruct.Count)
        {
            return false;
        }

        var hasNewText = false;
        string? newText = null;

        if (prevStruct.Count == 0)
        {
            if (!TryDiffStaticText(prev, next, out hasNewText, out newText))
            {
                return false;
            }
        }
        else
        {
            // Element has child elements/control flow: verify inline text parts didn't change and recurse on static elements.
            if (!HaveSameTextParts(prev, next))
            {
                return false;
            }

            for (var i = 0; i < prevStruct.Count; i++)
            {
                if (prevStruct[i] is WowTemplateElement pe && nextStruct[i] is WowTemplateElement ne
                    && !pe.IsCustomComponent && !ne.IsCustomComponent && !pe.IsSlotOutlet && !ne.IsSlotOutlet)
                {
                    pathStack.Add(i);
                    var ok = DiffElement(pe, ne, pathStack, patches);
                    pathStack.RemoveAt(pathStack.Count - 1);
                    if (!ok) return false;
                }
                else
                {
                    // Dynamic control flow (@if/@for/@switch), <slot>, or custom component shifts runtime child indices.
                    return false;
                }
            }
        }

        if (hasNewText || removedClasses is { Length: > 0 } || addedClasses is { Length: > 0 })
        {
            patches.Add(new HotReloadNodePatch
            {
                ChildPath = pathStack.ToArray(),
                ExpectedTag = MapElementTag(next.Tag),
                HasNewText = hasNewText,
                NewText = newText,
                RemovedClasses = removedClasses,
                AddedClasses = addedClasses
            });
        }

        return true;
    }

    private static bool HaveSameNonClassAttributes(
        WowTemplateElement prev,
        WowTemplateElement next,
        out HashSet<string>? dynamicBoundClasses)
    {
        dynamicBoundClasses = null;

        var prevCount = 0;
        foreach (var kv in prev.Attributes)
        {
            if (kv.Key == "class") continue;
            prevCount++;
            if (!next.Attributes.TryGetValue(kv.Key, out var nextVal)
                || !string.Equals(kv.Value.Trim(), nextVal.Trim(), StringComparison.Ordinal))
            {
                return false;
            }

            if (kv.Key.StartsWith("class:", StringComparison.Ordinal))
            {
                dynamicBoundClasses ??= new HashSet<string>(StringComparer.Ordinal);
                dynamicBoundClasses.Add(kv.Key["class:".Length..]);
            }
        }

        var nextCount = 0;
        foreach (var kv in next.Attributes)
        {
            if (kv.Key == "class") continue;
            nextCount++;
        }

        return prevCount == nextCount;
    }

    private static void ComputeStaticClassDiff(
        WowTemplateElement prev,
        WowTemplateElement next,
        HashSet<string>? dynamicBoundClasses,
        out string[]? removed,
        out string[]? added)
    {
        prev.Attributes.TryGetValue("class", out var prevRaw);
        next.Attributes.TryGetValue("class", out var nextRaw);

        var prevSet = ParseClassSet(prevRaw, dynamicBoundClasses);
        var nextSet = ParseClassSet(nextRaw, dynamicBoundClasses);

        List<string>? removedList = null;
        foreach (var cls in prevSet)
        {
            if (!nextSet.Contains(cls))
            {
                removedList ??= [];
                removedList.Add(cls);
            }
        }

        List<string>? addedList = null;
        foreach (var cls in nextSet)
        {
            if (!prevSet.Contains(cls))
            {
                addedList ??= [];
                addedList.Add(cls);
            }
        }

        removed = removedList?.ToArray();
        added = addedList?.ToArray();
    }

    private static HashSet<string> ParseClassSet(string? raw, HashSet<string>? excluded)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(raw)) return set;

        var parts = raw.Split(SpaceSeparators, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (excluded is null || !excluded.Contains(parts[i]))
            {
                set.Add(parts[i]);
            }
        }
        return set;
    }

    private static List<WowTemplateNode> CollectStructuralChildren(WowTemplateElement elem)
    {
        var list = new List<WowTemplateNode>();
        if (elem.ChildNodes.Count > 0)
        {
            for (var i = 0; i < elem.ChildNodes.Count; i++)
            {
                var node = elem.ChildNodes[i];
                if (node.Kind != WowTemplateNodeKind.Text && node.Kind != WowTemplateNodeKind.Interpolation)
                {
                    list.Add(node);
                }
            }
            return list;
        }

        for (var i = 0; i < elem.Children.Count; i++)
        {
            list.Add(elem.Children[i]);
        }
        return list;
    }

    private static bool TryDiffStaticText(
        WowTemplateElement prev,
        WowTemplateElement next,
        out bool hasNewText,
        out string? newText)
    {
        hasNewText = false;
        newText = null;

        var prevHasDynamic = TryExtractStaticText(prev, out var prevStatic, out var prevDynamicSig);
        var nextHasDynamic = TryExtractStaticText(next, out var nextStatic, out var nextDynamicSig);

        if (prevHasDynamic || nextHasDynamic)
        {
            // Dynamic interpolation ({expr}): only allow if identical (unchanged).
            return prevHasDynamic && nextHasDynamic
                && string.Equals(prevDynamicSig, nextDynamicSig, StringComparison.Ordinal);
        }

        if (!string.Equals(prevStatic, nextStatic, StringComparison.Ordinal))
        {
            hasNewText = true;
            newText = nextStatic;
        }
        return true;
    }

    /// <summary>
    /// Returns true if the element contains any dynamic {expr} interpolation;
    /// otherwise returns false and outputs the resolved static text matching WowUiCodeEmitter.
    /// </summary>
    private static bool TryExtractStaticText(
        WowTemplateElement elem,
        out string staticText,
        out string dynamicSignature)
    {
        var textParts = new List<WowTemplateNode>();
        for (var i = 0; i < elem.ChildNodes.Count; i++)
        {
            var child = elem.ChildNodes[i];
            if (child.Kind == WowTemplateNodeKind.Text || child.Kind == WowTemplateNodeKind.Interpolation)
            {
                textParts.Add(child);
            }
        }

        if (textParts.Count == 0)
        {
            var raw = (elem.TextContent ?? string.Empty).Trim();
            if (IsSingleBraceExpression(raw))
            {
                staticText = string.Empty;
                dynamicSignature = raw;
                return true;
            }
            staticText = raw;
            dynamicSignature = string.Empty;
            return false;
        }

        var hasInterp = false;
        for (var i = 0; i < textParts.Count; i++)
        {
            if (textParts[i] is WowTemplateInterpolationNode)
            {
                hasInterp = true;
                break;
            }
        }

        if (hasInterp)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < textParts.Count; i++)
            {
                if (textParts[i] is WowTemplateInterpolationNode interp)
                {
                    sb.Append('{').Append(interp.Expression.Trim()).Append('}');
                }
                else if (textParts[i] is WowTemplateTextNode txt)
                {
                    sb.Append(txt.Text);
                }
            }
            staticText = string.Empty;
            dynamicSignature = sb.ToString();
            return true;
        }

        var combined = new StringBuilder();
        for (var i = 0; i < textParts.Count; i++)
        {
            combined.Append(((WowTemplateTextNode)textParts[i]).Text);
        }
        staticText = combined.ToString().Trim();
        dynamicSignature = string.Empty;
        return false;
    }

    private static bool HaveSameTextParts(WowTemplateElement prev, WowTemplateElement next)
    {
        var prevDyn = TryExtractStaticText(prev, out var prevStatic, out var prevSig);
        var nextDyn = TryExtractStaticText(next, out var nextStatic, out var nextSig);
        if (prevDyn != nextDyn) return false;
        return prevDyn
            ? string.Equals(prevSig, nextSig, StringComparison.Ordinal)
            : string.Equals(prevStatic, nextStatic, StringComparison.Ordinal);
    }

    private static bool IsSingleBraceExpression(string text)
    {
        if (text.Length < 2 || text[0] != '{' || text[^1] != '}') return false;
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}')
            {
                depth--;
                if (depth == 0 && i < text.Length - 1) return false;
            }
        }
        return depth == 0;
    }

    private static bool HasSameNonTemplateSections(WowUiDocument a, WowUiDocument b)
    {
        if (!string.Equals(a.Namespace, b.Namespace, StringComparison.Ordinal)
            || !string.Equals(a.ComponentName, b.ComponentName, StringComparison.Ordinal)
            || a.StyleScoped != b.StyleScoped
            || !string.Equals(a.StyleTokenType, b.StyleTokenType, StringComparison.Ordinal)
            || !string.Equals(a.StyleLang, b.StyleLang, StringComparison.Ordinal)
            || !string.Equals(a.BaseType, b.BaseType, StringComparison.Ordinal)
            || !string.Equals(a.StyleKeyName, b.StyleKeyName, StringComparison.Ordinal)
            || a.CodeBehindHooks != b.CodeBehindHooks
            || !string.Equals(NormalizeText(a.ScriptCode), NormalizeText(b.ScriptCode), StringComparison.Ordinal))
        {
            return false;
        }

        if (a.Usings.Count != b.Usings.Count || a.Imports.Count != b.Imports.Count || a.Params.Count != b.Params.Count || a.TypeParams.Count != b.TypeParams.Count)
        {
            return false;
        }

        for (var i = 0; i < a.TypeParams.Count; i++)
        {
            if (!string.Equals(a.TypeParams[i].Name, b.TypeParams[i].Name, StringComparison.Ordinal)
                || !string.Equals(a.TypeParams[i].ConstraintClause, b.TypeParams[i].ConstraintClause, StringComparison.Ordinal))
            {
                return false;
            }
        }

        for (var i = 0; i < a.Usings.Count; i++)
        {
            if (!string.Equals(a.Usings[i], b.Usings[i], StringComparison.Ordinal)) return false;
        }

        for (var i = 0; i < a.Imports.Count; i++)
        {
            if (!string.Equals(a.Imports[i].Alias, b.Imports[i].Alias, StringComparison.Ordinal)
                || !string.Equals(a.Imports[i].Target, b.Imports[i].Target, StringComparison.Ordinal))
            {
                return false;
            }
        }

        for (var i = 0; i < a.Params.Count; i++)
        {
            if (!string.Equals(a.Params[i].TypeName, b.Params[i].TypeName, StringComparison.Ordinal)
                || !string.Equals(a.Params[i].PropertyName, b.Params[i].PropertyName, StringComparison.Ordinal)
                || !string.Equals(a.Params[i].DefaultExpression, b.Params[i].DefaultExpression, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeText(string? s)
        => string.IsNullOrEmpty(s) ? string.Empty : s.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static ElementTag MapElementTag(string tag) => tag.ToLowerInvariant() switch
    {
        "root" => ElementTag.Root,
        "div" => ElementTag.Div,
        "span" => ElementTag.Span,
        "text" => ElementTag.Text,
        "button" => ElementTag.Button,
        "input" => ElementTag.Input,
        "img" => ElementTag.Image,
        "path" => ElementTag.Path,
        "scroll-view" => ElementTag.ScrollView,
        "virtual-list" => ElementTag.VirtualList,
        "portal" => ElementTag.Portal,
        "overlay" => ElementTag.Overlay,
        _ => ElementTag.Div
    };
}
