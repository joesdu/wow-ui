using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Layout;

/// <summary>
/// Unified zero-reflection runtime applier for all 54 extended CSS layout properties (Flexbox, Grid,
/// Positioning, Sizing, Auto-Margin, Overflow, Box-Sizing, Aspect-Ratio) — shared by compiled
/// <c>var(...)</c> extended layout rules and <c>WowUI.PreviewHost</c>.
/// </summary>
public static class ExtendedLayoutCssApplier
{
    /// <summary>
    /// Parses <paramref name="rawValue"/> and applies the extended CSS layout property <paramref name="propertyName"/>
    /// onto <paramref name="ext"/>, resolving all <see cref="CssLength"/> units against <paramref name="node"/>'s live
    /// font-size, root font-size, and viewport dimensions.
    /// </summary>
    public static bool TryApply(
        NodeArena arena,
        NodeId node,
        ref ExtendedLayoutStyle ext,
        string propertyName,
        string rawValue)
    {
        if (string.IsNullOrWhiteSpace(propertyName) || string.IsNullOrWhiteSpace(rawValue)) return false;
        var p = propertyName.Trim().ToLowerInvariant();
        var v = rawValue.Trim();

        switch (p)
        {
            case "display":
                if (v.Equals("flex", StringComparison.OrdinalIgnoreCase) || v.Equals("inline-flex", StringComparison.OrdinalIgnoreCase))
                { ext.Display = LayoutDisplayMode.Flex; return true; }
                if (v.Equals("grid", StringComparison.OrdinalIgnoreCase) || v.Equals("inline-grid", StringComparison.OrdinalIgnoreCase))
                { ext.Display = LayoutDisplayMode.Grid; return true; }
                if (v.Equals("none", StringComparison.OrdinalIgnoreCase))
                { ext.Display = LayoutDisplayMode.None; return true; }
                return false;

            case "box-sizing":
                if (v.Equals("content-box", StringComparison.OrdinalIgnoreCase)) { ext.BoxSizing = LayoutBoxSizing.ContentBox; return true; }
                if (v.Equals("border-box", StringComparison.OrdinalIgnoreCase)) { ext.BoxSizing = LayoutBoxSizing.BorderBox; return true; }
                return false;

            case "aspect-ratio":
                if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) { ext.AspectRatio = 0f; return true; }
                if (TryParseAspectRatio(v, out var ar)) { ext.AspectRatio = ar; return true; }
                return false;

            case "flex":
                return ApplyFlexShorthand(v, ref ext);

            case "flex-flow":
                return ApplyFlexFlow(v, ref ext);

            case "flex-direction":
                if (TryParseFlexDirection(v, out var dir)) { ext.HasFlexDirection = true; ext.FlexDirection = dir; return true; }
                return false;

            case "flex-wrap":
                if (TryParseFlexWrap(v, out var wrap)) { ext.FlexWrap = wrap; return true; }
                return false;

            case "flex-shrink":
                if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var fs) && float.IsFinite(fs) && fs >= 0f)
                { ext.HasFlexShrink = true; ext.FlexShrink = fs; return true; }
                return false;

            case "flex-basis":
                if (LayoutLength.TryParse(v.AsSpan(), out var fb, allowNoneAsAuto: false)) { ext.FlexBasis = fb; return true; }
                return false;

            case "justify-content":
                if (TryParseJustifyContent(v, out var jc)) { ext.HasJustifyContent = true; ext.JustifyContent = jc; return true; }
                return false;

            case "align-items":
                if (TryParseAlignItems(v, out var ai)) { ext.HasAlignItems = true; ext.AlignItems = ai; return true; }
                return false;

            case "align-self":
                if (TryParseAlignSelf(v, out var als)) { ext.AlignSelf = als; return true; }
                return false;

            case "align-content":
                if (TryParseAlignContent(v, out var ac)) { ext.AlignContent = ac; return true; }
                return false;

            case "justify-items":
                if (TryParseAlignItems(v, out var ji)) { ext.JustifyItems = ji; return true; }
                return false;

            case "justify-self":
                if (TryParseAlignSelf(v, out var js)) { ext.JustifySelf = js; return true; }
                return false;

            case "place-items":
                {
                    var parts = SplitTopLevelWhitespace(v);
                    if (parts.Count >= 1 && TryParseAlignItems(parts[0], out var piA))
                    {
                        var piJ = parts.Count >= 2 && TryParseAlignItems(parts[1], out var jv) ? jv : piA;
                        ext.HasAlignItems = true; ext.AlignItems = piA; ext.JustifyItems = piJ;
                        return true;
                    }
                    return false;
                }

            case "place-self":
                {
                    var parts = SplitTopLevelWhitespace(v);
                    if (parts.Count >= 1 && TryParseAlignSelf(parts[0], out var psA))
                    {
                        var psJ = parts.Count >= 2 && TryParseAlignSelf(parts[1], out var jv) ? jv : psA;
                        ext.AlignSelf = psA; ext.JustifySelf = psJ;
                        return true;
                    }
                    return false;
                }

            case "place-content":
                {
                    var parts = SplitTopLevelWhitespace(v);
                    if (parts.Count >= 1 && TryParseAlignContent(parts[0], out var pcA))
                    {
                        ext.AlignContent = pcA;
                        if (TryParseJustifyContent(parts.Count >= 2 ? parts[1] : parts[0], out var pcJ))
                        { ext.HasJustifyContent = true; ext.JustifyContent = pcJ; }
                        return true;
                    }
                    return false;
                }

            case "order":
                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ord)) { ext.Order = ord; return true; }
                return false;

            case "row-gap":
                if (CssLength.TryParse(v, out var rgl) && !rgl.IsAuto)
                { ext.HasRowGap = true; ext.RowGap = MathF.Max(0f, StyleResolver.ResolveLengthPx(arena, node, rgl)); return true; }
                return false;

            case "column-gap":
                if (CssLength.TryParse(v, out var cgl) && !cgl.IsAuto)
                { ext.HasColumnGap = true; ext.ColumnGap = MathF.Max(0f, StyleResolver.ResolveLengthPx(arena, node, cgl)); return true; }
                return false;

            case "gap":
                {
                    var parts = SplitTopLevelWhitespace(v);
                    if (parts.Count == 1 && CssLength.TryParse(parts[0], out var gBoth) && !gBoth.IsAuto)
                    { ext.SetGap(MathF.Max(0f, StyleResolver.ResolveLengthPx(arena, node, gBoth))); return true; }
                    if (parts.Count == 2 && CssLength.TryParse(parts[0], out var gR) && !gR.IsAuto && CssLength.TryParse(parts[1], out var gC) && !gC.IsAuto)
                    { ext.SetGap(MathF.Max(0f, StyleResolver.ResolveLengthPx(arena, node, gR)), MathF.Max(0f, StyleResolver.ResolveLengthPx(arena, node, gC))); return true; }
                    return false;
                }

            case "min-width":
                if (LayoutLength.TryParse(v.AsSpan(), out var minW, allowNoneAsAuto: false)) { ext.MinWidth = minW; return true; }
                return false;

            case "max-width":
                if (LayoutLength.TryParse(v.AsSpan(), out var maxW, allowNoneAsAuto: true)) { ext.MaxWidth = maxW; return true; }
                return false;

            case "min-height":
                if (LayoutLength.TryParse(v.AsSpan(), out var minH, allowNoneAsAuto: false)) { ext.MinHeight = minH; return true; }
                return false;

            case "max-height":
                if (LayoutLength.TryParse(v.AsSpan(), out var maxH, allowNoneAsAuto: true)) { ext.MaxHeight = maxH; return true; }
                return false;

            case "margin":
                {
                    var parts = SplitTopLevelWhitespace(v);
                    var edges = AutoMarginEdges.None;
                    bool IsAuto(string s) => s.Equals("auto", StringComparison.OrdinalIgnoreCase);
                    if (parts.Count == 1 && IsAuto(parts[0])) edges = AutoMarginEdges.All;
                    else if (parts.Count == 2) { if (IsAuto(parts[0])) edges |= AutoMarginEdges.Vertical; if (IsAuto(parts[1])) edges |= AutoMarginEdges.Horizontal; }
                    else if (parts.Count == 3) { if (IsAuto(parts[0])) edges |= AutoMarginEdges.Top; if (IsAuto(parts[1])) edges |= AutoMarginEdges.Horizontal; if (IsAuto(parts[2])) edges |= AutoMarginEdges.Bottom; }
                    else if (parts.Count == 4) { if (IsAuto(parts[0])) edges |= AutoMarginEdges.Top; if (IsAuto(parts[1])) edges |= AutoMarginEdges.Right; if (IsAuto(parts[2])) edges |= AutoMarginEdges.Bottom; if (IsAuto(parts[3])) edges |= AutoMarginEdges.Left; }
                    ext.AutoMargins = edges;
                    return true;
                }

            case "margin-top":
                ext.AutoMargins = v.Equals("auto", StringComparison.OrdinalIgnoreCase) ? (ext.AutoMargins | AutoMarginEdges.Top) : (ext.AutoMargins & ~AutoMarginEdges.Top); return true;
            case "margin-right":
                ext.AutoMargins = v.Equals("auto", StringComparison.OrdinalIgnoreCase) ? (ext.AutoMargins | AutoMarginEdges.Right) : (ext.AutoMargins & ~AutoMarginEdges.Right); return true;
            case "margin-bottom":
                ext.AutoMargins = v.Equals("auto", StringComparison.OrdinalIgnoreCase) ? (ext.AutoMargins | AutoMarginEdges.Bottom) : (ext.AutoMargins & ~AutoMarginEdges.Bottom); return true;
            case "margin-left":
                ext.AutoMargins = v.Equals("auto", StringComparison.OrdinalIgnoreCase) ? (ext.AutoMargins | AutoMarginEdges.Left) : (ext.AutoMargins & ~AutoMarginEdges.Left); return true;

            case "overflow":
                {
                    var parts = SplitTopLevelWhitespace(v);
                    if (parts.Count == 1 && TryParseOverflow(parts[0], out var ov)) { ext.SetOverflow(ov); return true; }
                    if (parts.Count == 2 && TryParseOverflow(parts[0], out var ox) && TryParseOverflow(parts[1], out var oy)) { ext.SetOverflow(ox, oy); return true; }
                    return false;
                }
            case "overflow-x":
                if (TryParseOverflow(v, out var ovx)) { ext.OverflowX = ovx; return true; }
                return false;
            case "overflow-y":
                if (TryParseOverflow(v, out var ovy)) { ext.OverflowY = ovy; return true; }
                return false;

            case "position":
                if (TryParsePosition(v, out var pos)) { ext.Position = pos; return true; }
                return false;

            case "top": if (LayoutLength.TryParse(v.AsSpan(), out var top)) { ext.InsetTop = top; return true; } return false;
            case "right": if (LayoutLength.TryParse(v.AsSpan(), out var right)) { ext.InsetRight = right; return true; } return false;
            case "bottom": if (LayoutLength.TryParse(v.AsSpan(), out var bottom)) { ext.InsetBottom = bottom; return true; } return false;
            case "left": if (LayoutLength.TryParse(v.AsSpan(), out var left)) { ext.InsetLeft = left; return true; } return false;
            case "inset":
                {
                    var parts = SplitTopLevelWhitespace(v);
                    if (parts.Count == 1 && LayoutLength.TryParse(parts[0].AsSpan(), out var i1)) { ext.SetInset(i1); return true; }
                    if (parts.Count == 2 && LayoutLength.TryParse(parts[0].AsSpan(), out var iv) && LayoutLength.TryParse(parts[1].AsSpan(), out var ih)) { ext.SetInset(iv, ih); return true; }
                    if (parts.Count == 3 && LayoutLength.TryParse(parts[0].AsSpan(), out var it) && LayoutLength.TryParse(parts[1].AsSpan(), out var i3h) && LayoutLength.TryParse(parts[2].AsSpan(), out var ib)) { ext.SetInset(it, i3h, ib, i3h); return true; }
                    if (parts.Count == 4 && LayoutLength.TryParse(parts[0].AsSpan(), out var t4) && LayoutLength.TryParse(parts[1].AsSpan(), out var r4) && LayoutLength.TryParse(parts[2].AsSpan(), out var b4) && LayoutLength.TryParse(parts[3].AsSpan(), out var l4)) { ext.SetInset(t4, r4, b4, l4); return true; }
                    return false;
                }

            case "z-index":
                if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) { ext.HasZIndex = false; ext.ZIndex = 0; return true; }
                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var zi)) { ext.SetZIndex(zi); return true; }
                return false;

            case "grid-template-columns":
                if (GridTemplateTracks.TryParseTrackList(v.AsSpan(), out var gtc)) { ext.GridTemplateColumns = gtc; return true; }
                return false;

            case "grid-template-rows":
                if (GridTemplateTracks.TryParseTrackList(v.AsSpan(), out var gtr)) { ext.GridTemplateRows = gtr; return true; }
                return false;

            case "grid-auto-rows":
                if (GridTemplateTracks.TryParseSingleTrack(v.AsSpan(), out var gar)) { ext.GridAutoRows = gar; return true; }
                return false;

            case "grid-auto-columns":
                if (GridTemplateTracks.TryParseSingleTrack(v.AsSpan(), out var gac)) { ext.GridAutoColumns = gac; return true; }
                return false;

            case "grid-auto-flow":
                {
                    var norm = v.ToLowerInvariant();
                    if (norm == "row") { ext.GridAutoFlow = GridAutoFlow.Row; return true; }
                    if (norm == "column") { ext.GridAutoFlow = GridAutoFlow.Column; return true; }
                    if (norm is "row dense" or "dense row" or "dense") { ext.GridAutoFlow = GridAutoFlow.RowDense; return true; }
                    if (norm is "column dense" or "dense column") { ext.GridAutoFlow = GridAutoFlow.ColumnDense; return true; }
                    return false;
                }

            case "grid-template-areas":
                if (v.Equals("none", StringComparison.OrdinalIgnoreCase)) { ext.GridTemplateAreas = null; return true; }
                if (GridTemplateAreas.TryParse(v, out var gta)) { ext.GridTemplateAreas = gta; return true; }
                return false;

            case "grid-area":
                if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) { ext.GridAreaName = null; return true; }
                if (!v.Contains('/', StringComparison.Ordinal)) { ext.GridAreaName = v; return true; }
                return false;

            case "grid-column":
                if (GridPlacement.TryParseAxisShorthand(v.AsSpan(), out var cs, out var ce)) { ext.GridPlacement.SetColumn(cs, ce); return true; }
                return false;

            case "grid-row":
                if (GridPlacement.TryParseAxisShorthand(v.AsSpan(), out var rs, out var re)) { ext.GridPlacement.SetRow(rs, re); return true; }
                return false;

            case "grid-column-start": if (GridLinePlacement.TryParse(v.AsSpan(), out var gcs)) { ext.GridPlacement.ColumnStart = gcs; return true; } return false;
            case "grid-column-end": if (GridLinePlacement.TryParse(v.AsSpan(), out var gce)) { ext.GridPlacement.ColumnEnd = gce; return true; } return false;
            case "grid-row-start": if (GridLinePlacement.TryParse(v.AsSpan(), out var grs)) { ext.GridPlacement.RowStart = grs; return true; } return false;
            case "grid-row-end": if (GridLinePlacement.TryParse(v.AsSpan(), out var gre)) { ext.GridPlacement.RowEnd = gre; return true; } return false;

            default:
                return false;
        }
    }

    private static bool ApplyFlexShorthand(string v, ref ExtendedLayoutStyle ext)
    {
        if (v.Equals("none", StringComparison.OrdinalIgnoreCase))
        { ext.HasFlexShrink = true; ext.FlexShrink = 0f; ext.FlexBasis = LayoutLength.Auto; return true; }
        if (v.Equals("auto", StringComparison.OrdinalIgnoreCase) || v.Equals("initial", StringComparison.OrdinalIgnoreCase))
        { ext.HasFlexShrink = true; ext.FlexShrink = 1f; ext.FlexBasis = LayoutLength.Auto; return true; }

        var parts = SplitTopLevelWhitespace(v);
        if (parts.Count == 1)
        {
            if (float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var g) && g >= 0f)
            { ext.HasFlexShrink = true; ext.FlexShrink = 1f; ext.FlexBasis = LayoutLength.Px(0f); return true; }
            if (LayoutLength.TryParse(parts[0].AsSpan(), out var b1))
            { ext.HasFlexShrink = true; ext.FlexShrink = 1f; ext.FlexBasis = b1; return true; }
            return false;
        }
        if (parts.Count == 2)
        {
            if (float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s2) && s2 >= 0f)
            { ext.HasFlexShrink = true; ext.FlexShrink = s2; ext.FlexBasis = LayoutLength.Px(0f); return true; }
            if (LayoutLength.TryParse(parts[1].AsSpan(), out var b2))
            { ext.HasFlexShrink = true; ext.FlexShrink = 1f; ext.FlexBasis = b2; return true; }
            return false;
        }
        if (parts.Count == 3
            && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s3) && s3 >= 0f
            && LayoutLength.TryParse(parts[2].AsSpan(), out var b3))
        {
            ext.HasFlexShrink = true; ext.FlexShrink = s3; ext.FlexBasis = b3; return true;
        }
        return false;
    }

    private static bool ApplyFlexFlow(string v, ref ExtendedLayoutStyle ext)
    {
        var parts = SplitTopLevelWhitespace(v);
        var applied = false;
        for (var i = 0; i < parts.Count; i++)
        {
            if (TryParseFlexDirection(parts[i], out var d)) { ext.HasFlexDirection = true; ext.FlexDirection = d; applied = true; }
            else if (TryParseFlexWrap(parts[i], out var w)) { ext.FlexWrap = w; applied = true; }
        }
        return applied;
    }

    private static bool TryParseAspectRatio(string v, out float ratio)
    {
        ratio = 0f;
        var slash = v.IndexOf('/');
        if (slash >= 0)
        {
            if (float.TryParse(v[..slash].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var num) &&
                float.TryParse(v[(slash + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var den) &&
                num > 0f && den > 0f && float.IsFinite(num / den))
            {
                ratio = num / den;
                return true;
            }
            return false;
        }
        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var single) && single > 0f && float.IsFinite(single))
        {
            ratio = single;
            return true;
        }
        return false;
    }

    private static bool TryParseFlexDirection(string raw, out FlexDirection dir)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "row": dir = FlexDirection.Row; return true;
            case "row-reverse": dir = FlexDirection.RowReverse; return true;
            case "column": dir = FlexDirection.Column; return true;
            case "column-reverse": dir = FlexDirection.ColumnReverse; return true;
            default: dir = FlexDirection.Row; return false;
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
            case "flex-start": case "start": jc = JustifyContent.Start; return true;
            case "center": jc = JustifyContent.Center; return true;
            case "flex-end": case "end": jc = JustifyContent.End; return true;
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
            case "flex-start": case "start": ai = AlignItems.Start; return true;
            case "center": ai = AlignItems.Center; return true;
            case "flex-end": case "end": ai = AlignItems.End; return true;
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
            case "flex-start": case "start": als = AlignSelf.Start; return true;
            case "center": als = AlignSelf.Center; return true;
            case "flex-end": case "end": als = AlignSelf.End; return true;
            case "baseline": als = AlignSelf.Baseline; return true;
            default: als = AlignSelf.Auto; return false;
        }
    }

    private static bool TryParseAlignContent(string raw, out AlignContent ac)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "stretch": ac = AlignContent.Stretch; return true;
            case "flex-start": case "start": ac = AlignContent.Start; return true;
            case "center": ac = AlignContent.Center; return true;
            case "flex-end": case "end": ac = AlignContent.End; return true;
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
            case "hidden": case "clip": mode = OverflowMode.Hidden; return true;
            case "scroll": case "auto": mode = OverflowMode.Scroll; return true;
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

    private static List<string> SplitTopLevelWhitespace(string s)
    {
        var list = new List<string>(4);
        var pos = 0;
        while (pos < s.Length)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
            if (pos >= s.Length) break;
            var start = pos;
            var depth = 0;
            while (pos < s.Length && (!char.IsWhiteSpace(s[pos]) || depth > 0))
            {
                if (s[pos] == '(') depth++;
                else if (s[pos] == ')' && depth > 0) depth--;
                pos++;
            }
            list.Add(s[start..pos]);
        }
        return list;
    }
}
