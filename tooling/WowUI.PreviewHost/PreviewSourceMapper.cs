using System.Text;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Maps rendered <see cref="NodeId"/> instances in either Static AST mode or Live runtime mode
/// back to 1-based <c>.wowui</c> source spans, and supports reverse source-line-to-node lookup.
/// </summary>
internal sealed class PreviewSourceMapper
{
    private sealed record ComponentSourceBinding(
        WowComponent Component,
        string FilePath,
        WowUiDocument? Document,
        int FallbackLine);

    private readonly Dictionary<uint, PreviewSourceLocation> _directNodeSources = new();
    private readonly Dictionary<uint, ComponentSourceBinding> _componentRootBindings = new();

    public void Clear()
    {
        _directNodeSources.Clear();
        _componentRootBindings.Clear();
    }

    public void RegisterDirectNode(
        NodeId node,
        string filePath,
        WowSourceSpan span,
        string elementSummary)
    {
        if (node.IsNone) return;
        var line = Math.Max(1, span.StartLine);
        var col = Math.Max(1, span.StartColumn);
        var endLine = Math.Max(line, span.EndLine);
        var endCol = Math.Max(col, span.EndColumn);
        _directNodeSources[node.RawValue] = new PreviewSourceLocation(
            filePath,
            line,
            col,
            endLine,
            endCol,
            elementSummary);
    }

    public void IndexLiveComponentTree(
        WowComponent rootComponent,
        string rootFilePath,
        WowUiDocument? rootDocument,
        Func<Type, (string? FilePath, WowUiDocument? Document)>? resolveChildSource)
    {
        _componentRootBindings.Clear();
        IndexComponentRecursive(rootComponent, rootFilePath, rootDocument, resolveChildSource, depth: 0);
    }

    private void IndexComponentRecursive(
        WowComponent component,
        string? knownFilePath,
        WowUiDocument? knownDoc,
        Func<Type, (string? FilePath, WowUiDocument? Document)>? resolveChildSource,
        int depth)
    {
        if (depth > 32) return;

        var filePath = knownFilePath;
        var doc = knownDoc;
        if (string.IsNullOrEmpty(filePath) && resolveChildSource is not null)
        {
            var resolved = resolveChildSource(component.GetType());
            filePath = resolved.FilePath;
            doc = resolved.Document;
        }

        if (!component.RootNode.IsNone && !string.IsNullOrEmpty(filePath))
        {
            var fallbackLine = doc?.TemplateRoot?.Span.StartLine
                ?? doc?.ComponentNameSpan.StartLine
                ?? 1;
            _componentRootBindings[component.RootNode.RawValue] = new ComponentSourceBinding(
                component,
                filePath,
                doc,
                Math.Max(1, fallbackLine));
        }

        var children = component.MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            IndexComponentRecursive(children[i], knownFilePath: null, knownDoc: null, resolveChildSource, depth + 1);
        }
    }

    public static PreviewBoxModel? BuildBoxModel(NodeArena arena, NodeId node)
    {
        if (node.IsNone || !arena.IsAlive(node)) return null;

        ref var box = ref arena.GetBoxModel(node);
        var tag = arena.GetTag(node).ToString().ToLowerInvariant();
        var classes = FormatClasses(arena, node);
        var text = arena.GetText(node);
        if (text is { Length: > 80 })
        {
            text = text[..77] + "...";
        }

        // Convert border-box into viewport-adjusted coordinates accounting for ancestor scroll offsets.
        var scrollX = 0f;
        var scrollY = 0f;
        if (LayoutStyleTable.TryGetTable(arena, out var layoutExt) && layoutExt is not null)
        {
            var cur = node;
            while (!cur.IsNone && arena.IsAlive(cur))
            {
                if (layoutExt.Get(arena, cur).Position == PositionType.Fixed)
                {
                    break;
                }

                var anc = arena.GetTopology(cur).Parent;
                if (anc.IsNone || !arena.IsAlive(anc)) break;
                if (layoutExt.TryGetOverflowAndScroll(anc, out _, out _, out var sx, out var sy, out _))
                {
                    scrollX += sx;
                    scrollY += sy;
                }
                cur = anc;
            }
        }

        var border = box.BorderBox;
        var content = box.ContentBox;
        var pad = box.Padding;
        var bw = box.Border;

        return new PreviewBoxModel(
            NodeId: node.RawValue,
            Tag: tag,
            Classes: classes,
            Text: text,
            X: border.X - scrollX,
            Y: border.Y - scrollY,
            Width: border.Width,
            Height: border.Height,
            ContentX: content.X - scrollX,
            ContentY: content.Y - scrollY,
            ContentWidth: content.Width,
            ContentHeight: content.Height,
            PaddingTop: pad.Top,
            PaddingRight: pad.Right,
            PaddingBottom: pad.Bottom,
            PaddingLeft: pad.Left,
            BorderTop: bw.Top,
            BorderRight: bw.Right,
            BorderBottom: bw.Bottom,
            BorderLeft: bw.Left);
    }

    public PreviewSourceLocation? ResolveNodeSource(NodeArena arena, NodeId node, string fallbackFilePath)
    {
        if (node.IsNone || !arena.IsAlive(node)) return null;
        var box = BuildBoxModel(arena, node);

        // 1. Direct AST registration (Static AST mode)
        if (_directNodeSources.TryGetValue(node.RawValue, out var direct))
        {
            return direct with { Box = box };
        }

        // 2. Live mode: walk ancestors to find the owning WowComponent root and compute child path
        var pathFromOwner = new List<int>(8);
        var cur = node;
        ComponentSourceBinding? owner = null;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (_componentRootBindings.TryGetValue(cur.RawValue, out owner))
            {
                break;
            }

            var parent = arena.GetTopology(cur).Parent;
            if (parent.IsNone || !arena.IsAlive(parent))
            {
                break;
            }

            pathFromOwner.Add(GetChildIndex(arena, parent, cur));
            cur = parent;
        }

        pathFromOwner.Reverse();

        if (owner is not null)
        {
            var matched = MatchTemplateElement(owner.Document?.TemplateRoot, arena, node, pathFromOwner);
            if (matched is not null)
            {
                var span = !matched.TagSpan.IsEmpty ? matched.TagSpan : matched.Span;
                var line = Math.Max(1, span.StartLine > 0 ? span.StartLine : matched.Line);
                var col = Math.Max(1, span.StartColumn);
                var endLine = Math.Max(line, span.EndLine);
                var endCol = Math.Max(col, span.EndColumn);
                return new PreviewSourceLocation(
                    owner.FilePath,
                    line,
                    col,
                    endLine,
                    endCol,
                    BuildElementSummary(matched.Tag, box?.Classes),
                    box);
            }

            return new PreviewSourceLocation(
                owner.FilePath,
                owner.FallbackLine,
                1,
                owner.FallbackLine,
                1,
                BuildElementSummary(box?.Tag ?? owner.Component.GetType().Name, box?.Classes),
                box);
        }

        if (!string.IsNullOrEmpty(fallbackFilePath))
        {
            return new PreviewSourceLocation(
                fallbackFilePath,
                1,
                1,
                1,
                1,
                BuildElementSummary(box?.Tag ?? "node", box?.Classes),
                box);
        }

        return null;
    }

    public PreviewSourceLocation? FindNodeForSourceLine(NodeArena arena, NodeId root, string filePath, int line)
    {
        if (root.IsNone || !arena.IsAlive(root) || line < 1 || string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        var normFile = OverlayExternalFileResolver.NormalizeKey(filePath);
        NodeId bestNode = NodeId.None;
        PreviewSourceLocation? bestLoc = null;
        var bestDistance = int.MaxValue;

        foreach (var kv in _directNodeSources)
        {
            var nodeId = new NodeId(kv.Key);
            if (!arena.IsAlive(nodeId)) continue;
            if (!string.Equals(OverlayExternalFileResolver.NormalizeKey(kv.Value.FilePath), normFile, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var dist = line >= kv.Value.Line && line <= kv.Value.EndLine
                ? (kv.Value.EndLine - kv.Value.Line) // prefer tightest enclosing span
                : Math.Abs(kv.Value.Line - line) + 1000;
            if (dist < bestDistance)
            {
                bestDistance = dist;
                bestNode = nodeId;
                bestLoc = kv.Value;
            }
        }

        if (!bestNode.IsNone && bestLoc is not null)
        {
            return bestLoc with { Box = BuildBoxModel(arena, bestNode) };
        }

        // In Live mode, walk the live component tree matching the file and search by AST element class/tag
        foreach (var kv in _componentRootBindings)
        {
            var binding = kv.Value;
            if (!string.Equals(OverlayExternalFileResolver.NormalizeKey(binding.FilePath), normFile, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (binding.Document?.TemplateRoot is null) continue;
            var targetAst = FindBestAstElementAtLine(binding.Document.TemplateRoot, line);
            if (targetAst is null) continue;

            var matchedNode = FindLiveNodeForAstElement(arena, binding.Component.RootNode, targetAst);
            if (!matchedNode.IsNone)
            {
                var span = !targetAst.TagSpan.IsEmpty ? targetAst.TagSpan : targetAst.Span;
                return new PreviewSourceLocation(
                    binding.FilePath,
                    Math.Max(1, span.StartLine),
                    Math.Max(1, span.StartColumn),
                    Math.Max(1, span.EndLine),
                    Math.Max(1, span.EndColumn),
                    BuildElementSummary(targetAst.Tag, targetAst.Attributes.TryGetValue("class", out var cls) ? cls : null),
                    BuildBoxModel(arena, matchedNode));
            }
        }

        return null;
    }

    private static WowTemplateElement? MatchTemplateElement(
        WowTemplateElement? templateRoot,
        NodeArena arena,
        NodeId targetNode,
        List<int> childPath)
    {
        if (templateRoot is null) return null;

        var targetTag = arena.GetTag(targetNode);
        var targetClasses = GetClassNameSet(arena, targetNode);
        var targetText = arena.GetText(targetNode);

        // First attempt: exact structural child path traversal (mirrors HotReloadTemplatePatcher)
        var byPath = TryWalkPath(templateRoot, childPath);
        if (byPath is not null && TagMatches(byPath.Tag, targetTag) && ClassesOverlapOrEmpty(byPath, targetClasses))
        {
            return byPath;
        }

        // Second attempt: best score match across the component's AST by tag + classes + literal text
        WowTemplateElement? best = null;
        var bestScore = -1;
        SearchBestElement(templateRoot, targetTag, targetClasses, targetText, ref best, ref bestScore);
        return best ?? byPath ?? templateRoot;
    }

    private static WowTemplateElement? TryWalkPath(WowTemplateElement root, List<int> path)
    {
        var cur = root;
        for (var i = 0; i < path.Count; i++)
        {
            var idx = path[i];
            if (idx < 0 || idx >= cur.Children.Count)
            {
                return null;
            }
            cur = cur.Children[idx];
        }
        return cur;
    }

    private static void SearchBestElement(
        WowTemplateElement element,
        ElementTag targetTag,
        HashSet<string> targetClasses,
        string? targetText,
        ref WowTemplateElement? best,
        ref int bestScore)
    {
        var score = 0;
        if (TagMatches(element.Tag, targetTag))
        {
            score += 10;
        }

        if (element.Attributes.TryGetValue("class", out var classAttr) && !string.IsNullOrWhiteSpace(classAttr))
        {
            var parts = classAttr.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                if (targetClasses.Contains(parts[i]))
                {
                    score += 25;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(targetText) &&
            !string.IsNullOrWhiteSpace(element.TextContent) &&
            string.Equals(element.TextContent.Trim(), targetText.Trim(), StringComparison.Ordinal))
        {
            score += 40;
        }

        if (score > bestScore && score >= 10)
        {
            bestScore = score;
            best = element;
        }

        for (var i = 0; i < element.ChildNodes.Count; i++)
        {
            SearchChildNode(element.ChildNodes[i], targetTag, targetClasses, targetText, ref best, ref bestScore);
        }
    }

    private static void SearchChildNode(
        WowTemplateNode node,
        ElementTag targetTag,
        HashSet<string> targetClasses,
        string? targetText,
        ref WowTemplateElement? best,
        ref int bestScore)
    {
        switch (node)
        {
            case WowTemplateElement el:
                SearchBestElement(el, targetTag, targetClasses, targetText, ref best, ref bestScore);
                break;
            case WowIfNode ifNode:
                for (var b = 0; b < ifNode.Branches.Count; b++)
                {
                    for (var j = 0; j < ifNode.Branches[b].Body.Count; j++)
                    {
                        SearchChildNode(ifNode.Branches[b].Body[j], targetTag, targetClasses, targetText, ref best, ref bestScore);
                    }
                }
                break;
            case WowForNode forNode:
                for (var j = 0; j < forNode.Body.Count; j++)
                {
                    SearchChildNode(forNode.Body[j], targetTag, targetClasses, targetText, ref best, ref bestScore);
                }
                break;
            case WowSwitchNode swNode:
                for (var c = 0; c < swNode.Cases.Count; c++)
                {
                    for (var j = 0; j < swNode.Cases[c].Body.Count; j++)
                    {
                        SearchChildNode(swNode.Cases[c].Body[j], targetTag, targetClasses, targetText, ref best, ref bestScore);
                    }
                }
                break;
            case WowSlotNode slotNode:
                for (var j = 0; j < slotNode.FallbackChildren.Count; j++)
                {
                    SearchChildNode(slotNode.FallbackChildren[j], targetTag, targetClasses, targetText, ref best, ref bestScore);
                }
                break;
        }
    }

    private static WowTemplateElement? FindBestAstElementAtLine(WowTemplateElement root, int line)
    {
        WowTemplateElement? best = null;
        var bestDist = int.MaxValue;
        Visit(root);
        return best;

        void Visit(WowTemplateElement el)
        {
            var start = el.Span.StartLine > 0 ? el.Span.StartLine : el.Line;
            var end = el.Span.EndLine >= start ? el.Span.EndLine : start;
            var dist = line >= start && line <= end ? (end - start) : Math.Abs(start - line) + 1000;
            if (dist < bestDist)
            {
                bestDist = dist;
                best = el;
            }

            for (var i = 0; i < el.ChildNodes.Count; i++)
            {
                VisitNode(el.ChildNodes[i]);
            }
        }

        void VisitNode(WowTemplateNode n)
        {
            switch (n)
            {
                case WowTemplateElement child: Visit(child); break;
                case WowIfNode ifn:
                    foreach (var br in ifn.Branches) foreach (var b in br.Body) VisitNode(b);
                    break;
                case WowForNode fn:
                    foreach (var b in fn.Body) VisitNode(b);
                    break;
                case WowSwitchNode swn:
                    foreach (var cs in swn.Cases) foreach (var b in cs.Body) VisitNode(b);
                    break;
                case WowSlotNode sn:
                    foreach (var b in sn.FallbackChildren) VisitNode(b);
                    break;
            }
        }
    }

    private static NodeId FindLiveNodeForAstElement(NodeArena arena, NodeId subtreeRoot, WowTemplateElement targetAst)
    {
        if (subtreeRoot.IsNone || !arena.IsAlive(subtreeRoot)) return NodeId.None;

        var expectedClasses = targetAst.Attributes.TryGetValue("class", out var cls) && !string.IsNullOrWhiteSpace(cls)
            ? cls.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : Array.Empty<string>();

        var bestNode = NodeId.None;
        var bestScore = -1;
        var stack = new Stack<NodeId>(16);
        stack.Push(subtreeRoot);

        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (!arena.IsAlive(cur)) continue;

            var score = 0;
            if (TagMatches(targetAst.Tag, arena.GetTag(cur))) score += 10;
            if (expectedClasses.Length > 0)
            {
                var actual = GetClassNameSet(arena, cur);
                for (var i = 0; i < expectedClasses.Length; i++)
                {
                    if (actual.Contains(expectedClasses[i])) score += 25;
                }
            }
            if (!string.IsNullOrWhiteSpace(targetAst.TextContent) &&
                string.Equals(arena.GetText(cur)?.Trim(), targetAst.TextContent.Trim(), StringComparison.Ordinal))
            {
                score += 40;
            }

            if (score > bestScore && score >= 10)
            {
                bestScore = score;
                bestNode = cur;
            }

            var child = arena.GetTopology(cur).FirstChild;
            while (!child.IsNone)
            {
                stack.Push(child);
                child = arena.GetTopology(child).NextSibling;
            }
        }

        return bestNode;
    }

    private static int GetChildIndex(NodeArena arena, NodeId parent, NodeId child)
    {
        var idx = 0;
        var cur = arena.GetTopology(parent).FirstChild;
        while (!cur.IsNone)
        {
            if (cur == child) return idx;
            idx++;
            cur = arena.GetTopology(cur).NextSibling;
        }
        return -1;
    }

    private static bool TagMatches(string astTag, ElementTag tag)
    {
        return astTag.ToLowerInvariant() switch
        {
            "div" or "section" or "header" or "footer" or "main" or "nav" or "article" => tag == ElementTag.Div,
            "span" or "label" => tag == ElementTag.Span || tag == ElementTag.Text,
            "text" or "p" or "h1" or "h2" or "h3" or "h4" => tag == ElementTag.Text,
            "button" => tag == ElementTag.Button,
            "input" or "textarea" => tag == ElementTag.Input,
            "img" or "image" => tag == ElementTag.Image,
            "scroll-view" or "scrollview" => tag == ElementTag.ScrollView,
            "virtual-list" or "virtuallist" => tag == ElementTag.VirtualList,
            "path" or "svg" => tag == ElementTag.Path || tag == ElementTag.Div,
            _ => true
        };
    }

    private static bool ClassesOverlapOrEmpty(WowTemplateElement el, HashSet<string> actual)
    {
        if (!el.Attributes.TryGetValue("class", out var cls) || string.IsNullOrWhiteSpace(cls))
        {
            return true;
        }
        var parts = cls.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (actual.Contains(parts[i])) return true;
        }
        return false;
    }

    private static HashSet<string> GetClassNameSet(NodeArena arena, NodeId node)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var atom in arena.GetClassAtoms(node))
        {
            var name = CssAtomRegistry.GetName(atom);
            if (!string.IsNullOrEmpty(name))
            {
                result.Add(name);
            }
        }
        return result;
    }

    private static string FormatClasses(NodeArena arena, NodeId node)
    {
        var sb = new StringBuilder();
        foreach (var atom in arena.GetClassAtoms(node))
        {
            var name = CssAtomRegistry.GetName(atom);
            if (string.IsNullOrEmpty(name)) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append('.').Append(name);
        }
        return sb.ToString();
    }

    public static string BuildElementSummary(string tag, string? classes)
    {
        if (string.IsNullOrWhiteSpace(classes))
        {
            return $"<{tag}>";
        }
        return $"<{tag} {classes.Trim()}>";
    }
}
