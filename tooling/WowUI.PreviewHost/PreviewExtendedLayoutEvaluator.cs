using System.Globalization;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.HotReload;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Runtime evaluator for all 36 extended CSS Flexbox, Grid, Positioning, Sizing, Auto-Margin, and Overflow
/// properties stored in <see cref="LayoutStyleTable"/>. Brings Static AST and Hot-Patch preview rendering to
/// full visual parity with compiled <c>WowUiCodeEmitter.EmitExtendedLayoutSupport</c> output.
/// </summary>
internal static class PreviewExtendedLayoutEvaluator
{
    internal sealed class CompiledSheet
    {
        public required ushort ScopeId { get; init; }
        public required bool IsScoped { get; init; }
        public required List<CompiledRule> Rules { get; init; }
    }

    internal sealed class CompiledRule
    {
        public required StyleSelector Selector { get; init; }
        public required int SourceOrder { get; init; }
        public CssMediaQuery? MediaQuery { get; init; }
        public bool IsImportant { get; init; }
        public required Action<NodeArena, NodeId, ExtendedLayoutStyleBox> Apply { get; init; }
    }

    internal sealed class ExtendedLayoutStyleBox
    {
        public ExtendedLayoutStyle Value;
    }

    public static CompiledSheet? Compile(
        WowUiDocument doc,
        ushort scopeId,
        in ResolvedTheme theme,
        IHotReloadTokenResolver? tokenResolver)
    {
        if (doc.CssRules.Count == 0) return null;

        var effectiveScope = doc.StyleScoped ? scopeId : (ushort)0;
        var compiledRules = new List<CompiledRule>();
        var alias = theme.Alias;

        for (var i = 0; i < doc.CssRules.Count; i++)
        {
            var rule = doc.CssRules[i];
            if (rule.Declarations.Count == 0) continue;

            var normalDecls = new List<WowCssDeclaration>();
            List<WowCssDeclaration>? importantDecls = null;
            for (var d = 0; d < rule.Declarations.Count; d++)
            {
                var decl = rule.Declarations[d];
                if (decl.IsImportant) (importantDecls ??= new List<WowCssDeclaration>()).Add(decl);
                else normalDecls.Add(decl);
            }

            var normalOps = normalDecls.Count > 0 ? BuildRuleOperations(normalDecls, in alias, tokenResolver) : null;
            var importantOps = importantDecls is { Count: > 0 } ? BuildRuleOperations(importantDecls, in alias, tokenResolver) : null;
            if ((normalOps is null || normalOps.Count == 0) && (importantOps is null || importantOps.Count == 0)) continue;

            if (!StyleSelector.TryParseList(rule.Selector, out var selectors, out _) || selectors is null)
            {
                continue;
            }

            CssMediaQuery? parsedMq = null;
            if (!string.IsNullOrEmpty(rule.MediaQuery) && !CssMediaQuery.TryParse(rule.MediaQuery, out parsedMq))
            {
                parsedMq = null;
            }

            if (normalOps is { Count: > 0 })
            {
                var capturedNormal = normalOps;
                Action<NodeArena, NodeId, ExtendedLayoutStyleBox> applyNormal = (a, n, box) =>
                {
                    for (var k = 0; k < capturedNormal.Count; k++) capturedNormal[k](a, n, box);
                };
                for (var s = 0; s < selectors.Length; s++)
                {
                    compiledRules.Add(new CompiledRule
                    {
                        Selector = selectors[s],
                        SourceOrder = compiledRules.Count,
                        MediaQuery = parsedMq,
                        IsImportant = false,
                        Apply = applyNormal
                    });
                }
            }

            if (importantOps is { Count: > 0 })
            {
                var capturedImp = importantOps;
                Action<NodeArena, NodeId, ExtendedLayoutStyleBox> applyImp = (a, n, box) =>
                {
                    for (var k = 0; k < capturedImp.Count; k++) capturedImp[k](a, n, box);
                };
                for (var s = 0; s < selectors.Length; s++)
                {
                    compiledRules.Add(new CompiledRule
                    {
                        Selector = selectors[s],
                        SourceOrder = compiledRules.Count,
                        MediaQuery = parsedMq,
                        IsImportant = true,
                        Apply = applyImp
                    });
                }
            }
        }

        if (compiledRules.Count == 0) return null;

        // Sort by CSS cascade order: (IsImportant, Specificity, SourceOrder) ascending, matching WowUiCodeEmitter.
        compiledRules.Sort(static (a, b) =>
        {
            var cmp = a.IsImportant.CompareTo(b.IsImportant);
            if (cmp != 0) return cmp;
            cmp = a.Selector.Specificity.CompareTo(b.Selector.Specificity);
            return cmp != 0 ? cmp : a.SourceOrder.CompareTo(b.SourceOrder);
        });

        return new CompiledSheet
        {
            ScopeId = effectiveScope,
            IsScoped = doc.StyleScoped,
            Rules = compiledRules
        };
    }

    public static void ApplyTree(NodeArena arena, NodeId root, IReadOnlyList<CompiledSheet> sheets)
    {
        if (root.IsNone || !arena.IsAlive(root) || sheets.Count == 0) return;

        var stack = new Stack<NodeId>(32);
        var box = new ExtendedLayoutStyleBox();
        var mediaEnv = StyleResolver.GetMediaEnvironment(arena);
        stack.Push(root);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!arena.IsAlive(node)) continue;

            var nodeScope = StyleResolver.GetNodeScope(arena, node);
            box.Value = default;
            var matchedAny = false;
            var hadAnyApplicableSheet = false;

            for (var s = 0; s < sheets.Count; s++)
            {
                var sheet = sheets[s];
                if (sheet.IsScoped && sheet.ScopeId != nodeScope)
                {
                    continue;
                }

                hadAnyApplicableSheet = true;
                var rules = sheet.Rules;
                for (var r = 0; r < rules.Count; r++)
                {
                    var rule = rules[r];
                    if (rule.MediaQuery is not null && !rule.MediaQuery.Matches(in mediaEnv))
                    {
                        continue;
                    }
                    if (rule.Selector.Matches(arena, node, sheet.ScopeId))
                    {
                        rule.Apply(arena, node, box);
                        matchedAny = true;
                    }
                }
            }

            if (hadAnyApplicableSheet)
            {
                if (matchedAny)
                {
                    LayoutStyleTable.SetStyle(arena, node, in box.Value);
                }
                else if (LayoutStyleTable.TryGetTable(arena, out var table) && table is not null && table.HasStyle(arena, node))
                {
                    table.Clear(arena, node);
                }
            }

            var child = arena.GetTopology(node).FirstChild;
            while (!child.IsNone)
            {
                stack.Push(child);
                child = arena.GetTopology(child).NextSibling;
            }
        }
    }

    private static List<Action<NodeArena, NodeId, ExtendedLayoutStyleBox>> BuildRuleOperations(
        List<WowCssDeclaration> declarations,
        in AliasToken alias,
        IHotReloadTokenResolver? tokenResolver)
    {
        var rawOps = new List<Action<NodeArena, NodeId, ExtendedLayoutStyleBox>>();
        var ops = new List<Action<ExtendedLayoutStyleBox>>();

        for (var i = 0; i < declarations.Count; i++)
        {
            var d = declarations[i];
            var p = d.Property.Trim().ToLowerInvariant();
            var v = d.RawValue.Trim();

            if (CssPropertyCatalog.ContainsCssVarFunction(v))
            {
                var capProp = p;
                var capVal = v;
                rawOps.Add((a, n, b) =>
                {
                    if (StyleResolver.TryExpandCustomProperties(a, n, capVal, out var exp))
                    {
                        ExtendedLayoutCssApplier.TryApply(a, n, ref b.Value, capProp, exp);
                    }
                });
                continue;
            }

            if (!v.Contains('{', StringComparison.Ordinal) && CssPropertyCatalog.DeclarationAppliesInExtendedLayout(d))
            {
                var capProp = p;
                var capVal = v;
                rawOps.Add((a, n, b) => ExtendedLayoutCssApplier.TryApply(a, n, ref b.Value, capProp, capVal));
                continue;
            }

            switch (p)
            {
                case "display":
                    if (string.Equals(v, "flex", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(v, "inline-flex", StringComparison.OrdinalIgnoreCase))
                        ops.Add(static b => b.Value.Display = LayoutDisplayMode.Flex);
                    else if (string.Equals(v, "grid", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(v, "inline-grid", StringComparison.OrdinalIgnoreCase))
                        ops.Add(static b => b.Value.Display = LayoutDisplayMode.Grid);
                    else if (string.Equals(v, "none", StringComparison.OrdinalIgnoreCase))
                        ops.Add(static b => b.Value.Display = LayoutDisplayMode.None);
                    break;

                case "box-sizing":
                    if (string.Equals(v, "content-box", StringComparison.OrdinalIgnoreCase))
                        ops.Add(static b => b.Value.BoxSizing = LayoutBoxSizing.ContentBox);
                    else if (string.Equals(v, "border-box", StringComparison.OrdinalIgnoreCase))
                        ops.Add(static b => b.Value.BoxSizing = LayoutBoxSizing.BorderBox);
                    break;

                case "aspect-ratio":
                    if (CssPropertyCatalog.TryParseAspectRatio(v, out var arVal))
                    {
                        var capturedAr = arVal;
                        ops.Add(b => b.Value.AspectRatio = capturedAr);
                    }
                    break;

                case "flex":
                    if (CssPropertyCatalog.TryParseFlexShorthandTokens(v, out _, out var flexShrinkRaw, out var flexBasisRaw) &&
                        HotReloadStyleEvaluator.TryEvaluateFloat(flexShrinkRaw, in alias, tokenResolver, out var flexShrinkVal) &&
                        TryEvalLayoutLength(flexBasisRaw, allowNoneAsAuto: false, in alias, tokenResolver, out var flexBasisVal))
                    {
                        var capShrink = flexShrinkVal;
                        var capBasis = flexBasisVal;
                        ops.Add(b =>
                        {
                            b.Value.HasFlexShrink = true;
                            b.Value.FlexShrink = capShrink;
                            b.Value.FlexBasis = capBasis;
                        });
                    }
                    break;

                case "flex-flow":
                    if (CssPropertyCatalog.TryParseFlexFlowTokens(v, out var ffDirTok, out var ffWrapTok))
                    {
                        if (ffDirTok != null && TryParseFlexDirection(ffDirTok, out var ffDir))
                        {
                            var capDir = ffDir;
                            ops.Add(b => { b.Value.HasFlexDirection = true; b.Value.FlexDirection = capDir; });
                        }
                        if (ffWrapTok != null && TryParseFlexWrap(ffWrapTok, out var ffWrap))
                        {
                            var capWrap = ffWrap;
                            ops.Add(b => b.Value.FlexWrap = capWrap);
                        }
                    }
                    break;

                case "flex-direction":
                    if (TryParseFlexDirection(v, out var dir))
                    {
                        var captured = dir;
                        ops.Add(b => { b.Value.HasFlexDirection = true; b.Value.FlexDirection = captured; });
                    }
                    break;

                case "flex-wrap":
                    if (TryParseFlexWrap(v, out var wrap))
                    {
                        var captured = wrap;
                        ops.Add(b => b.Value.FlexWrap = captured);
                    }
                    break;

                case "flex-shrink":
                    if (HotReloadStyleEvaluator.TryEvaluateFloat(v, in alias, tokenResolver, out var shrink))
                    {
                        var captured = shrink;
                        ops.Add(b => { b.Value.HasFlexShrink = true; b.Value.FlexShrink = captured; });
                    }
                    break;

                case "flex-basis":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var basis))
                    {
                        var captured = basis;
                        ops.Add(b => b.Value.FlexBasis = captured);
                    }
                    break;

                case "justify-content":
                    if (TryParseJustifyContent(v, out var jc))
                    {
                        var captured = jc;
                        ops.Add(b => { b.Value.HasJustifyContent = true; b.Value.JustifyContent = captured; });
                    }
                    break;

                case "align-items":
                    if (TryParseAlignItems(v, out var ai))
                    {
                        var captured = ai;
                        ops.Add(b => { b.Value.HasAlignItems = true; b.Value.AlignItems = captured; });
                    }
                    break;

                case "align-self":
                    if (TryParseAlignSelf(v, out var als))
                    {
                        var captured = als;
                        ops.Add(b => b.Value.AlignSelf = captured);
                    }
                    break;

                case "align-content":
                    if (TryParseAlignContent(v, out var ac))
                    {
                        var captured = ac;
                        ops.Add(b => b.Value.AlignContent = captured);
                    }
                    break;

                case "order":
                    if (HotReloadStyleEvaluator.TryEvaluateFloat(v, in alias, tokenResolver, out var orderVal))
                    {
                        var captured = (int)MathF.Round(orderVal);
                        ops.Add(b => b.Value.Order = captured);
                    }
                    break;

                case "row-gap":
                    if (HotReloadStyleEvaluator.TryEvaluateFloat(v, in alias, tokenResolver, out var rg))
                    {
                        var captured = rg;
                        ops.Add(b => { b.Value.HasRowGap = true; b.Value.RowGap = captured; });
                    }
                    break;

                case "column-gap":
                    if (HotReloadStyleEvaluator.TryEvaluateFloat(v, in alias, tokenResolver, out var cg))
                    {
                        var captured = cg;
                        ops.Add(b => { b.Value.HasColumnGap = true; b.Value.ColumnGap = captured; });
                    }
                    break;

                case "gap":
                    {
                        var parts = CssPropertyCatalog.SplitTopLevelWhitespace(v);
                        if (parts.Count == 2 &&
                            HotReloadStyleEvaluator.TryEvaluateFloat(parts[0], in alias, tokenResolver, out var gRow) &&
                            HotReloadStyleEvaluator.TryEvaluateFloat(parts[1], in alias, tokenResolver, out var gCol))
                        {
                            var rCap = gRow;
                            var cCap = gCol;
                            ops.Add(b => b.Value.SetGap(rCap, cCap));
                        }
                        else if (parts.Count == 1 &&
                            HotReloadStyleEvaluator.TryEvaluateFloat(parts[0], in alias, tokenResolver, out var gBoth))
                        {
                            var bothCap = gBoth;
                            ops.Add(b => b.Value.SetGap(bothCap));
                        }
                    }
                    break;

                case "width":
                    if (v.EndsWith('%') && TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var wPct))
                    {
                        var captured = wPct;
                        ops.Add(b => b.Value.Width = captured);
                    }
                    break;

                case "height":
                    if (v.EndsWith('%') && TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var hPct))
                    {
                        var captured = hPct;
                        ops.Add(b => b.Value.Height = captured);
                    }
                    break;

                case "min-width":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var minW))
                    {
                        var captured = minW;
                        ops.Add(b => b.Value.MinWidth = captured);
                    }
                    break;

                case "max-width":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: true, in alias, tokenResolver, out var maxW))
                    {
                        var captured = maxW;
                        ops.Add(b => b.Value.MaxWidth = captured);
                    }
                    break;

                case "min-height":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var minH))
                    {
                        var captured = minH;
                        ops.Add(b => b.Value.MinHeight = captured);
                    }
                    break;

                case "max-height":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: true, in alias, tokenResolver, out var maxH))
                    {
                        var captured = maxH;
                        ops.Add(b => b.Value.MaxHeight = captured);
                    }
                    break;

                case "margin":
                    if (TryParseAutoMarginEdges(v, out var autoEdges))
                    {
                        var captured = autoEdges;
                        ops.Add(b => b.Value.AutoMargins = captured);
                    }
                    else
                    {
                        ops.Add(static b => b.Value.AutoMargins = AutoMarginEdges.None);
                    }
                    break;

                case "margin-top":
                case "margin-right":
                case "margin-bottom":
                case "margin-left":
                    {
                        var edge = p switch
                        {
                            "margin-top" => AutoMarginEdges.Top,
                            "margin-right" => AutoMarginEdges.Right,
                            "margin-bottom" => AutoMarginEdges.Bottom,
                            _ => AutoMarginEdges.Left
                        };
                        if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase))
                        {
                            ops.Add(b => b.Value.AutoMargins |= edge);
                        }
                        else
                        {
                            ops.Add(b => b.Value.AutoMargins &= ~edge);
                        }
                    }
                    break;

                case "overflow":
                    {
                        var parts = CssPropertyCatalog.SplitTopLevelWhitespace(v);
                        if (parts.Count == 1 && TryParseOverflow(parts[0], out var ov))
                        {
                            var captured = ov;
                            ops.Add(b => b.Value.SetOverflow(captured));
                        }
                        else if (parts.Count == 2 && TryParseOverflow(parts[0], out var ox) && TryParseOverflow(parts[1], out var oy))
                        {
                            var xCap = ox;
                            var yCap = oy;
                            ops.Add(b => b.Value.SetOverflow(xCap, yCap));
                        }
                    }
                    break;

                case "overflow-x":
                    if (TryParseOverflow(v, out var ovx))
                    {
                        var captured = ovx;
                        ops.Add(b => b.Value.OverflowX = captured);
                    }
                    break;

                case "overflow-y":
                    if (TryParseOverflow(v, out var ovy))
                    {
                        var captured = ovy;
                        ops.Add(b => b.Value.OverflowY = captured);
                    }
                    break;

                case "position":
                    if (TryParsePosition(v, out var pos))
                    {
                        var captured = pos;
                        ops.Add(b => b.Value.Position = captured);
                    }
                    break;

                case "top":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var top))
                    {
                        var captured = top;
                        ops.Add(b => b.Value.InsetTop = captured);
                    }
                    break;

                case "right":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var right))
                    {
                        var captured = right;
                        ops.Add(b => b.Value.InsetRight = captured);
                    }
                    break;

                case "bottom":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var bottom))
                    {
                        var captured = bottom;
                        ops.Add(b => b.Value.InsetBottom = captured);
                    }
                    break;

                case "left":
                    if (TryEvalLayoutLength(v, allowNoneAsAuto: false, in alias, tokenResolver, out var left))
                    {
                        var captured = left;
                        ops.Add(b => b.Value.InsetLeft = captured);
                    }
                    break;

                case "inset":
                    {
                        var parts = CssPropertyCatalog.SplitTopLevelWhitespace(v);
                        if (parts.Count == 1 && TryEvalLayoutLength(parts[0], false, in alias, tokenResolver, out var iAll))
                        {
                            var c = iAll;
                            ops.Add(b => b.Value.SetInset(c));
                        }
                        else if (parts.Count == 2 &&
                                 TryEvalLayoutLength(parts[0], false, in alias, tokenResolver, out var iV) &&
                                 TryEvalLayoutLength(parts[1], false, in alias, tokenResolver, out var iH))
                        {
                            var cv = iV; var ch = iH;
                            ops.Add(b => b.Value.SetInset(cv, ch));
                        }
                        else if (parts.Count == 3 &&
                                 TryEvalLayoutLength(parts[0], false, in alias, tokenResolver, out var i3T) &&
                                 TryEvalLayoutLength(parts[1], false, in alias, tokenResolver, out var i3H) &&
                                 TryEvalLayoutLength(parts[2], false, in alias, tokenResolver, out var i3B))
                        {
                            var ct = i3T; var ch = i3H; var cb = i3B;
                            ops.Add(b => b.Value.SetInset(ct, ch, cb, ch));
                        }
                        else if (parts.Count == 4 &&
                                 TryEvalLayoutLength(parts[0], false, in alias, tokenResolver, out var iT) &&
                                 TryEvalLayoutLength(parts[1], false, in alias, tokenResolver, out var iR) &&
                                 TryEvalLayoutLength(parts[2], false, in alias, tokenResolver, out var iB) &&
                                 TryEvalLayoutLength(parts[3], false, in alias, tokenResolver, out var iL))
                        {
                            var ct = iT; var cr = iR; var cb = iB; var cl = iL;
                            ops.Add(b => b.Value.SetInset(ct, cr, cb, cl));
                        }
                    }
                    break;

                case "z-index":
                    if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        ops.Add(static b => { b.Value.HasZIndex = false; b.Value.ZIndex = 0; });
                    }
                    else if (HotReloadStyleEvaluator.TryEvaluateFloat(v, in alias, tokenResolver, out var zi))
                    {
                        var captured = (int)MathF.Round(zi);
                        ops.Add(b => b.Value.SetZIndex(captured));
                    }
                    break;

                case "grid-template-columns":
                    if (GridTemplateTracks.TryParseTrackList(v.AsSpan(), out var gtc))
                    {
                        var captured = gtc;
                        ops.Add(b => b.Value.GridTemplateColumns = captured);
                    }
                    break;

                case "grid-template-rows":
                    if (GridTemplateTracks.TryParseTrackList(v.AsSpan(), out var gtr))
                    {
                        var captured = gtr;
                        ops.Add(b => b.Value.GridTemplateRows = captured);
                    }
                    break;

                case "grid-auto-rows":
                    if (GridTemplateTracks.TryParseSingleTrack(v.AsSpan(), out var gar))
                    {
                        var captured = gar;
                        ops.Add(b => b.Value.GridAutoRows = captured);
                    }
                    break;

                case "grid-auto-columns":
                    if (GridTemplateTracks.TryParseSingleTrack(v.AsSpan(), out var gac))
                    {
                        var captured = gac;
                        ops.Add(b => b.Value.GridAutoColumns = captured);
                    }
                    break;

                case "grid-template-areas":
                    if (string.Equals(v, "none", StringComparison.OrdinalIgnoreCase))
                    {
                        ops.Add(static b => b.Value.GridTemplateAreas = null);
                    }
                    else if (GridTemplateAreas.TryParse(v, out var gta))
                    {
                        var capturedGta = gta;
                        ops.Add(b => b.Value.GridTemplateAreas = capturedGta);
                    }
                    break;

                case "grid-area":
                    if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        ops.Add(static b => b.Value.GridAreaName = null);
                    }
                    else if (!v.Contains('/', StringComparison.Ordinal))
                    {
                        var capArea = v.Trim();
                        ops.Add(b => b.Value.GridAreaName = capArea);
                    }
                    break;

                case "place-items":
                    {
                        var piParts = CssPropertyCatalog.SplitTopLevelWhitespace(v);
                        if (piParts.Count >= 1 && TryParseAlignItems(piParts[0], out var piAlign))
                        {
                            var piJustify = piParts.Count >= 2 && TryParseAlignItems(piParts[1], out var jv) ? jv : piAlign;
                            var capA = piAlign; var capJ = piJustify;
                            ops.Add(b => { b.Value.HasAlignItems = true; b.Value.AlignItems = capA; b.Value.JustifyItems = capJ; });
                        }
                    }
                    break;

                case "place-content":
                    {
                        var pcParts = CssPropertyCatalog.SplitTopLevelWhitespace(v);
                        if (pcParts.Count >= 1 && TryParseAlignContent(pcParts[0], out var pcAlign))
                        {
                            var capA = pcAlign;
                            if (TryParseJustifyContent(pcParts.Count >= 2 ? pcParts[1] : pcParts[0], out var pcJust))
                            {
                                var capJ = pcJust;
                                ops.Add(b => { b.Value.AlignContent = capA; b.Value.HasJustifyContent = true; b.Value.JustifyContent = capJ; });
                            }
                            else
                            {
                                ops.Add(b => b.Value.AlignContent = capA);
                            }
                        }
                    }
                    break;

                case "place-self":
                    {
                        var psParts = CssPropertyCatalog.SplitTopLevelWhitespace(v);
                        if (psParts.Count >= 1 && TryParseAlignSelf(psParts[0], out var psAlign))
                        {
                            var psJust = psParts.Count >= 2 && TryParseAlignSelf(psParts[1], out var jv) ? jv : psAlign;
                            var capA = psAlign; var capJ = psJust;
                            ops.Add(b => { b.Value.AlignSelf = capA; b.Value.JustifySelf = capJ; });
                        }
                    }
                    break;

                case "grid-auto-flow":
                    {
                        var fNorm = v.Trim().ToLowerInvariant();
                        if (fNorm == "row") ops.Add(static b => b.Value.GridAutoFlow = GridAutoFlow.Row);
                        else if (fNorm == "column") ops.Add(static b => b.Value.GridAutoFlow = GridAutoFlow.Column);
                        else if (fNorm == "row dense" || fNorm == "dense row" || fNorm == "dense") ops.Add(static b => b.Value.GridAutoFlow = GridAutoFlow.RowDense);
                        else if (fNorm == "column dense" || fNorm == "dense column") ops.Add(static b => b.Value.GridAutoFlow = GridAutoFlow.ColumnDense);
                    }
                    break;

                case "grid-column":
                    if (GridPlacement.TryParseAxisShorthand(v.AsSpan(), out var cs, out var ce))
                    {
                        var cStart = cs; var cEnd = ce;
                        ops.Add(b => b.Value.GridPlacement.SetColumn(cStart, cEnd));
                    }
                    break;

                case "grid-row":
                    if (GridPlacement.TryParseAxisShorthand(v.AsSpan(), out var rs, out var re))
                    {
                        var rStart = rs; var rEnd = re;
                        ops.Add(b => b.Value.GridPlacement.SetRow(rStart, rEnd));
                    }
                    break;

                case "grid-column-start":
                    if (GridLinePlacement.TryParse(v.AsSpan(), out var gcs))
                    {
                        var c = gcs;
                        ops.Add(b => b.Value.GridPlacement.ColumnStart = c);
                    }
                    break;

                case "grid-column-end":
                    if (GridLinePlacement.TryParse(v.AsSpan(), out var gce))
                    {
                        var c = gce;
                        ops.Add(b => b.Value.GridPlacement.ColumnEnd = c);
                    }
                    break;

                case "grid-row-start":
                    if (GridLinePlacement.TryParse(v.AsSpan(), out var grs))
                    {
                        var c = grs;
                        ops.Add(b => b.Value.GridPlacement.RowStart = c);
                    }
                    break;

                case "grid-row-end":
                    if (GridLinePlacement.TryParse(v.AsSpan(), out var gre))
                    {
                        var c = gre;
                        ops.Add(b => b.Value.GridPlacement.RowEnd = c);
                    }
                    break;

                case "justify-items":
                    if (TryParseAlignItems(v, out var ji))
                    {
                        var c = ji;
                        ops.Add(b => b.Value.JustifyItems = c);
                    }
                    break;

                case "justify-self":
                    if (TryParseAlignSelf(v, out var js))
                    {
                        var c = js;
                        ops.Add(b => b.Value.JustifySelf = c);
                    }
                    break;
            }
        }

        for (var k = 0; k < ops.Count; k++)
        {
            var legacy = ops[k];
            rawOps.Add((_, _, box) => legacy(box));
        }

        return rawOps;
    }

    private static bool TryEvalLayoutLength(
        string raw,
        bool allowNoneAsAuto,
        in AliasToken alias,
        IHotReloadTokenResolver? tokenResolver,
        out LayoutLength length)
    {
        var t = raw.Trim();
        if (string.Equals(t, "auto", StringComparison.OrdinalIgnoreCase) ||
            (allowNoneAsAuto && string.Equals(t, "none", StringComparison.OrdinalIgnoreCase)))
        {
            length = LayoutLength.Auto;
            return true;
        }

        if (t.EndsWith('%') &&
            float.TryParse(t[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) &&
            float.IsFinite(pct))
        {
            length = LayoutLength.Percent(pct);
            return true;
        }

        if (HotReloadStyleEvaluator.TryEvaluateFloat(t, in alias, tokenResolver, out var px) && float.IsFinite(px))
        {
            length = LayoutLength.Px(px);
            return true;
        }

        length = LayoutLength.Auto;
        return false;
    }

    private static bool TryParseAutoMarginEdges(string raw, out AutoMarginEdges edges)
    {
        edges = AutoMarginEdges.None;
        var parts = CssPropertyCatalog.SplitTopLevelWhitespace(raw.Trim());
        if (parts.Count == 0 || parts.Count > 4) return false;

        bool IsAuto(string s) => string.Equals(s.Trim(), "auto", StringComparison.OrdinalIgnoreCase);

        if (parts.Count == 1)
        {
            if (IsAuto(parts[0])) { edges = AutoMarginEdges.All; return true; }
            return false;
        }
        if (parts.Count == 2)
        {
            if (IsAuto(parts[0])) edges |= AutoMarginEdges.Vertical;
            if (IsAuto(parts[1])) edges |= AutoMarginEdges.Horizontal;
            return edges != AutoMarginEdges.None;
        }
        if (parts.Count == 3)
        {
            if (IsAuto(parts[0])) edges |= AutoMarginEdges.Top;
            if (IsAuto(parts[1])) edges |= AutoMarginEdges.Horizontal;
            if (IsAuto(parts[2])) edges |= AutoMarginEdges.Bottom;
            return edges != AutoMarginEdges.None;
        }

        if (IsAuto(parts[0])) edges |= AutoMarginEdges.Top;
        if (IsAuto(parts[1])) edges |= AutoMarginEdges.Right;
        if (IsAuto(parts[2])) edges |= AutoMarginEdges.Bottom;
        if (IsAuto(parts[3])) edges |= AutoMarginEdges.Left;
        return edges != AutoMarginEdges.None;
    }

    private static bool TryParseFlexDirection(string raw, out FlexDirection dir)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "column": dir = FlexDirection.Column; return true;
            case "row": dir = FlexDirection.Row; return true;
            case "column-reverse": dir = FlexDirection.ColumnReverse; return true;
            case "row-reverse": dir = FlexDirection.RowReverse; return true;
            default: dir = FlexDirection.Column; return false;
        }
    }

    private static bool TryParseFlexWrap(string raw, out FlexWrap wrap)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "nowrap": wrap = FlexWrap.NoWrap; return true;
            case "wrap": wrap = FlexWrap.Wrap; return true;
            case "wrap-reverse": wrap = FlexWrap.WrapReverse; return true;
            default: wrap = FlexWrap.NoWrap; return false;
        }
    }

    private static bool TryParseJustifyContent(string raw, out JustifyContent jc)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "flex-start":
            case "start": jc = JustifyContent.Start; return true;
            case "center": jc = JustifyContent.Center; return true;
            case "flex-end":
            case "end": jc = JustifyContent.End; return true;
            case "space-between": jc = JustifyContent.SpaceBetween; return true;
            case "space-around": jc = JustifyContent.SpaceAround; return true;
            case "space-evenly": jc = JustifyContent.SpaceEvenly; return true;
            default: jc = JustifyContent.Start; return false;
        }
    }

    private static bool TryParseAlignItems(string raw, out AlignItems ai)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "stretch": ai = AlignItems.Stretch; return true;
            case "flex-start":
            case "start": ai = AlignItems.Start; return true;
            case "center": ai = AlignItems.Center; return true;
            case "flex-end":
            case "end": ai = AlignItems.End; return true;
            case "baseline": ai = AlignItems.Baseline; return true;
            default: ai = AlignItems.Stretch; return false;
        }
    }

    private static bool TryParseAlignSelf(string raw, out AlignSelf als)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "auto": als = AlignSelf.Auto; return true;
            case "stretch": als = AlignSelf.Stretch; return true;
            case "flex-start":
            case "start": als = AlignSelf.Start; return true;
            case "center": als = AlignSelf.Center; return true;
            case "flex-end":
            case "end": als = AlignSelf.End; return true;
            case "baseline": als = AlignSelf.Baseline; return true;
            default: als = AlignSelf.Auto; return false;
        }
    }

    private static bool TryParseAlignContent(string raw, out AlignContent ac)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "stretch": ac = AlignContent.Stretch; return true;
            case "flex-start":
            case "start": ac = AlignContent.Start; return true;
            case "center": ac = AlignContent.Center; return true;
            case "flex-end":
            case "end": ac = AlignContent.End; return true;
            case "space-between": ac = AlignContent.SpaceBetween; return true;
            case "space-around": ac = AlignContent.SpaceAround; return true;
            case "space-evenly": ac = AlignContent.SpaceEvenly; return true;
            default: ac = AlignContent.Stretch; return false;
        }
    }

    private static bool TryParseOverflow(string raw, out OverflowMode mode)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "visible": mode = OverflowMode.Visible; return true;
            case "hidden":
            case "clip": mode = OverflowMode.Hidden; return true;
            case "scroll":
            case "auto": mode = OverflowMode.Scroll; return true;
            default: mode = OverflowMode.Visible; return false;
        }
    }

    private static bool TryParsePosition(string raw, out PositionType pos)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "static": pos = PositionType.Static; return true;
            case "relative": pos = PositionType.Relative; return true;
            case "absolute": pos = PositionType.Absolute; return true;
            case "fixed": pos = PositionType.Fixed; return true;
            case "sticky": pos = PositionType.Sticky; return true;
            default: pos = PositionType.Static; return false;
        }
    }
}
