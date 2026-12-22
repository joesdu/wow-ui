using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using WowUI.Core;

namespace WowUI.Style;

internal delegate void ApplyExpandedVarDelegate(
    string propertyName,
    string resolvedValue,
    ref ComputedStyle target,
    ref InheritedPropertyFlags explicitInherited,
    ref PendingLengthValues pending,
    ref TransitionSpec[]? transitions,
    ref Optional<AnimationSpec> animation,
    float parentFontSize,
    float rootFontSize,
    float viewportWidth,
    float viewportHeight);

/// <summary>
/// Runtime CSS Custom Properties (<c>--*</c>) &amp; <c>var(--name, fallback)</c> resolver with nested fallback
/// expansion and cycle detection covering all base visual/box/typography/motion CSS properties (zero reflection, Native AOT safe).
/// </summary>
internal static class CssVariableResolver
{
    private const int MaxExpansionDepth = 16;

    // Populated lazily by StyleDeclaration.AddVarBinding so Native AOT apps that never register any var()
    // bindings automatically trim ApplyExpandedDeclaration and all runtime CSS string parsers it invokes.
    internal static ApplyExpandedVarDelegate? s_applyExpandedHandler;

    /// <summary>
    /// Expands all <c>var(--name[, fallback])</c> references in <paramref name="rawValue"/> using
    /// <paramref name="customProps"/>. Returns <see langword="false"/> if a referenced variable is undefined
    /// with no fallback or participates in a cycle.
    /// </summary>
    public static bool TryExpand(
        string rawValue,
        IReadOnlyDictionary<string, string>? customProps,
        out string expanded)
    {
        expanded = rawValue;
        if (string.IsNullOrEmpty(rawValue) || !rawValue.Contains("var(", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var activeStack = new HashSet<string>(StringComparer.Ordinal);
        return TryExpandCore(rawValue, customProps, activeStack, depth: 0, out expanded);
    }

    private static bool TryExpandCore(
        string input,
        IReadOnlyDictionary<string, string>? customProps,
        HashSet<string> activeStack,
        int depth,
        out string output)
    {
        output = string.Empty;
        if (depth > MaxExpansionDepth) return false;

        var sb = new StringBuilder(input.Length);
        var i = 0;
        while (i < input.Length)
        {
            if (i + 4 <= input.Length
                && input[i] is 'v' or 'V'
                && input[i + 1] is 'a' or 'A'
                && input[i + 2] is 'r' or 'R'
                && input[i + 3] == '('
                && (i == 0 || (!char.IsLetterOrDigit(input[i - 1]) && input[i - 1] != '-' && input[i - 1] != '_')))
            {
                var close = FindMatchingParen(input, i + 3);
                if (close < 0) return false;

                var inner = input.Substring(i + 4, close - (i + 4));
                SplitVarArgs(inner, out var varName, out var fallback);
                varName = varName.Trim();
                if (!varName.StartsWith("--", StringComparison.Ordinal) || varName.Length <= 2)
                {
                    return false;
                }

                string? resolvedVal = null;
                if (customProps is not null && customProps.TryGetValue(varName, out var rawDefined) && !string.IsNullOrWhiteSpace(rawDefined))
                {
                    if (!activeStack.Add(varName))
                    {
                        resolvedVal = null;
                    }
                    else
                    {
                        try
                        {
                            if (TryExpandCore(rawDefined.Trim(), customProps, activeStack, depth + 1, out var expandedDef))
                            {
                                resolvedVal = expandedDef;
                            }
                        }
                        finally
                        {
                            activeStack.Remove(varName);
                        }
                    }
                }

                if (resolvedVal is null)
                {
                    if (fallback is null) return false;
                    if (!TryExpandCore(fallback.Trim(), customProps, activeStack, depth + 1, out var expandedFb))
                    {
                        return false;
                    }
                    resolvedVal = expandedFb;
                }

                sb.Append(resolvedVal);
                i = close + 1;
                continue;
            }

            sb.Append(input[i]);
            i++;
        }

        output = sb.ToString();
        return true;
    }

    /// <summary>Applies a runtime-expanded CSS declaration value (originally containing <c>var()</c>) to a node's cascade &amp; motion state.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ApplyExpandedDeclaration(
        string propertyName,
        string resolvedValue,
        ref ComputedStyle target,
        ref InheritedPropertyFlags explicitInherited,
        ref PendingLengthValues pending,
        ref TransitionSpec[]? transitions,
        ref Optional<AnimationSpec> animation,
        float parentFontSize,
        float rootFontSize,
        float viewportWidth = 0f,
        float viewportHeight = 0f)
    {
        var p = propertyName.Trim().ToLowerInvariant();
        var v = resolvedValue.Trim();
        if (v.Length == 0) return;

        switch (p)
        {
            // Colors & Backgrounds
            case "color":
                if (ColorRgba.TryParse(v, out var fg)) { target.TextColorRgba = fg.Packed; explicitInherited |= InheritedPropertyFlags.Color; }
                break;
            case "background":
                if (v.Equals("none", StringComparison.OrdinalIgnoreCase)) { target.BackgroundRgba = 0u; target.BackgroundGradientCss = null; target.CurrentColorMask &= unchecked((byte)~(1 << 0)); }
                else if (CssColorParser.IsCurrentColor(v)) { target.BackgroundGradientCss = null; target.CurrentColorMask |= 1 << 0; }
                else if (IsGradientCss(v)) { target.BackgroundGradientCss = v; target.CurrentColorMask &= unchecked((byte)~(1 << 0)); }
                else if (ColorRgba.TryParse(v, out var bg)) { target.BackgroundRgba = bg.Packed; target.BackgroundGradientCss = null; target.CurrentColorMask &= unchecked((byte)~(1 << 0)); }
                break;
            case "background-color":
                if (CssColorParser.IsCurrentColor(v)) { target.BackgroundGradientCss = null; target.CurrentColorMask |= 1 << 0; }
                else if (ColorRgba.TryParse(v, out var bgc)) { target.BackgroundRgba = bgc.Packed; target.BackgroundGradientCss = null; target.CurrentColorMask &= unchecked((byte)~(1 << 0)); }
                break;
            case "background-image":
                if (v.Equals("none", StringComparison.OrdinalIgnoreCase)) target.BackgroundGradientCss = null;
                else if (IsGradientCss(v)) target.BackgroundGradientCss = v;
                break;

            // Borders (shorthand, per-side, width, color, style)
            case "border":
                ApplyBorderShorthand(v, side: 0, ref target, ref pending);
                break;
            case "border-top": ApplyBorderShorthand(v, side: 1, ref target, ref pending); break;
            case "border-right": ApplyBorderShorthand(v, side: 2, ref target, ref pending); break;
            case "border-bottom": ApplyBorderShorthand(v, side: 3, ref target, ref pending); break;
            case "border-left": ApplyBorderShorthand(v, side: 4, ref target, ref pending); break;
            case "border-width":
                if (TryParseBorderWidthToken(v, out var bwSingle))
                {
                    pending.Border = CssEdgeInsets.All(bwSingle); pending.HasBorder = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(bwSingle);
                }
                else if (CssEdgeInsets.TryParse(v, out var bwi))
                {
                    pending.Border = bwi; pending.HasBorder = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(bwi);
                }
                break;
            case "border-top-width": ApplyPendingBorderSide(v, ref pending.BorderTop, ref pending.HasBorderTop, ref pending); break;
            case "border-right-width": ApplyPendingBorderSide(v, ref pending.BorderRight, ref pending.HasBorderRight, ref pending); break;
            case "border-bottom-width": ApplyPendingBorderSide(v, ref pending.BorderBottom, ref pending.HasBorderBottom, ref pending); break;
            case "border-left-width": ApplyPendingBorderSide(v, ref pending.BorderLeft, ref pending.HasBorderLeft, ref pending); break;
            case "border-color":
                if (CssColorParser.IsCurrentColor(v)) { target.SideBorderColors = default; target.CurrentColorMask |= 1 << 1; }
                else if (ColorRgba.TryParse(v, out var bc)) { target.BorderColorRgba = bc.Packed; target.SideBorderColors = default; target.CurrentColorMask &= unchecked((byte)~(1 << 1)); }
                break;
            case "border-top-color":
                if (CssColorParser.IsCurrentColor(v)) target.CurrentColorMask |= 1 << 2;
                else if (ColorRgba.TryParse(v, out var btc)) { target.SideBorderColors = target.SideBorderColors.WithTop(btc.Packed); target.CurrentColorMask &= unchecked((byte)~(1 << 2)); }
                break;
            case "border-right-color":
                if (CssColorParser.IsCurrentColor(v)) target.CurrentColorMask |= 1 << 3;
                else if (ColorRgba.TryParse(v, out var brc)) { target.SideBorderColors = target.SideBorderColors.WithRight(brc.Packed); target.CurrentColorMask &= unchecked((byte)~(1 << 3)); }
                break;
            case "border-bottom-color":
                if (CssColorParser.IsCurrentColor(v)) target.CurrentColorMask |= 1 << 4;
                else if (ColorRgba.TryParse(v, out var bbc)) { target.SideBorderColors = target.SideBorderColors.WithBottom(bbc.Packed); target.CurrentColorMask &= unchecked((byte)~(1 << 4)); }
                break;
            case "border-left-color":
                if (CssColorParser.IsCurrentColor(v)) target.CurrentColorMask |= 1 << 5;
                else if (ColorRgba.TryParse(v, out var blc)) { target.SideBorderColors = target.SideBorderColors.WithLeft(blc.Packed); target.CurrentColorMask &= unchecked((byte)~(1 << 5)); }
                break;
            case "border-style":
                if (TryParseBorderStyle(v, out var bsUniform)) { target.BorderStyle = bsUniform; target.SideBorderStyles = default; }
                break;
            case "border-top-style": if (TryParseBorderStyle(v, out var bts)) target.SideBorderStyles = target.SideBorderStyles.WithTop(bts); break;
            case "border-right-style": if (TryParseBorderStyle(v, out var brs)) target.SideBorderStyles = target.SideBorderStyles.WithRight(brs); break;
            case "border-bottom-style": if (TryParseBorderStyle(v, out var bbs)) target.SideBorderStyles = target.SideBorderStyles.WithBottom(bbs); break;
            case "border-left-style": if (TryParseBorderStyle(v, out var bls)) target.SideBorderStyles = target.SideBorderStyles.WithLeft(bls); break;

            // Core Layout dimensions & box model
            case "width":
                if (CssLength.TryParse(v, out var wl))
                {
                    if (wl.Unit == CssLengthUnit.Px) { target.HasExplicitWidth = true; target.Width = wl.PxValue; pending.HasWidth = false; }
                    else { pending.Width = wl; pending.HasWidth = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(wl); }
                }
                break;
            case "height":
                if (CssLength.TryParse(v, out var hl))
                {
                    if (hl.Unit == CssLengthUnit.Px) { target.HasExplicitHeight = true; target.Height = hl.PxValue; pending.HasHeight = false; }
                    else { pending.Height = hl; pending.HasHeight = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(hl); }
                }
                break;
            case "gap":
                {
                    var gTok = FirstWhitespaceToken(v);
                    if (CssLength.TryParse(gTok, out var gl) && !gl.IsAuto)
                    {
                        if (gl.Unit == CssLengthUnit.Px) { target.Gap = gl.PxValue; pending.HasGap = false; }
                        else { pending.Gap = gl; pending.HasGap = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(gl); }
                    }
                }
                break;
            case "flex-direction":
                if (v.Equals("row", StringComparison.OrdinalIgnoreCase)) target.IsFlexRow = true;
                else if (v.Equals("column", StringComparison.OrdinalIgnoreCase)) target.IsFlexRow = false;
                break;
            case "flex-flow":
                if (v.Contains("column", StringComparison.OrdinalIgnoreCase)) target.IsFlexRow = false;
                else if (v.Contains("row", StringComparison.OrdinalIgnoreCase)) target.IsFlexRow = true;
                break;
            case "flex":
                if (v.Equals("none", StringComparison.OrdinalIgnoreCase) || v.Equals("initial", StringComparison.OrdinalIgnoreCase)) target.FlexGrow = 0f;
                else if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) target.FlexGrow = 1f;
                else if (float.TryParse(FirstWhitespaceToken(v), NumberStyles.Float, CultureInfo.InvariantCulture, out var flg) && flg >= 0f) target.FlexGrow = flg;
                break;
            case "flex-grow":
                if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var fgv) && fgv >= 0f) target.FlexGrow = fgv;
                break;
            case "justify-content":
                if (TryMapJustifyByte(v, out var jcByte)) target.JustifyContent = jcByte;
                break;
            case "align-items":
                if (TryMapAlignByte(v, out var aiByte)) target.AlignItems = aiByte;
                break;
            case "direction":
                if (v.Equals("ltr", StringComparison.OrdinalIgnoreCase)) { target.Direction = LayoutDirection.Ltr; explicitInherited |= InheritedPropertyFlags.Direction; }
                else if (v.Equals("rtl", StringComparison.OrdinalIgnoreCase)) { target.Direction = LayoutDirection.Rtl; explicitInherited |= InheritedPropertyFlags.Direction; }
                break;
            case "padding":
                if (CssEdgeInsets.TryParse(v, out var padI))
                {
                    pending.Padding = padI; pending.HasPadding = true;
                    pending.HasPaddingTop = pending.HasPaddingRight = pending.HasPaddingBottom = pending.HasPaddingLeft = false;
                    pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(padI);
                }
                break;
            case "padding-top": ApplyPendingSingle(v, ref pending.PaddingTop, ref pending.HasPaddingTop, ref pending); break;
            case "padding-right": ApplyPendingSingle(v, ref pending.PaddingRight, ref pending.HasPaddingRight, ref pending); break;
            case "padding-bottom": ApplyPendingSingle(v, ref pending.PaddingBottom, ref pending.HasPaddingBottom, ref pending); break;
            case "padding-left": ApplyPendingSingle(v, ref pending.PaddingLeft, ref pending.HasPaddingLeft, ref pending); break;
            case "margin":
                if (CssEdgeInsets.TryParse(v, out var marI))
                {
                    pending.Margin = marI; pending.HasMargin = true;
                    pending.HasMarginTop = pending.HasMarginRight = pending.HasMarginBottom = pending.HasMarginLeft = false;
                    pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(marI);
                }
                break;
            case "margin-top": ApplyPendingSingle(v, ref pending.MarginTop, ref pending.HasMarginTop, ref pending); break;
            case "margin-right": ApplyPendingSingle(v, ref pending.MarginRight, ref pending.HasMarginRight, ref pending); break;
            case "margin-bottom": ApplyPendingSingle(v, ref pending.MarginBottom, ref pending.HasMarginBottom, ref pending); break;
            case "margin-left": ApplyPendingSingle(v, ref pending.MarginLeft, ref pending.HasMarginLeft, ref pending); break;

            // Corner radii
            case "border-radius":
                {
                    var parts = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 1 && CssLength.TryParse(parts[0], out var brl) && !brl.IsAuto)
                    {
                        if (brl.Unit == CssLengthUnit.Px) { target.BorderRadius = brl.PxValue; target.CornerRadii = default; pending.HasBorderRadius = false; }
                        else { pending.BorderRadius = brl; pending.HasBorderRadius = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(brl); }
                    }
                    else if (parts.Length is >= 2 and <= 4)
                    {
                        var ctx = new CssLengthContext(viewportWidth, target.FontSize > 0f ? target.FontSize : parentFontSize, parentFontSize, rootFontSize, viewportWidth, viewportHeight);
                        if (TryResolvePx(parts[0], in ctx, out var tl) && TryResolvePx(parts[1], in ctx, out var trCorner))
                        {
                            var br = parts.Length >= 3 && TryResolvePx(parts[2], in ctx, out var r2) ? r2 : tl;
                            var bl = parts.Length == 4 && TryResolvePx(parts[3], in ctx, out var r3) ? r3 : trCorner;
                            target.BorderRadius = tl;
                            target.CornerRadii = CornerRadii.AllFour(tl, trCorner, br, bl);
                            pending.HasBorderRadius = false;
                        }
                    }
                }
                break;
            case "border-top-left-radius":
                if (TryResolveLength(v, target.FontSize > 0f ? target.FontSize : parentFontSize, rootFontSize, viewportWidth, viewportHeight, out var crTl))
                    target.CornerRadii = target.CornerRadii.WithTopLeft(MathF.Max(0f, crTl));
                break;
            case "border-top-right-radius":
                if (TryResolveLength(v, target.FontSize > 0f ? target.FontSize : parentFontSize, rootFontSize, viewportWidth, viewportHeight, out var crTr))
                    target.CornerRadii = target.CornerRadii.WithTopRight(MathF.Max(0f, crTr));
                break;
            case "border-bottom-right-radius":
                if (TryResolveLength(v, target.FontSize > 0f ? target.FontSize : parentFontSize, rootFontSize, viewportWidth, viewportHeight, out var crBr))
                    target.CornerRadii = target.CornerRadii.WithBottomRight(MathF.Max(0f, crBr));
                break;
            case "border-bottom-left-radius":
                if (TryResolveLength(v, target.FontSize > 0f ? target.FontSize : parentFontSize, rootFontSize, viewportWidth, viewportHeight, out var crBl))
                    target.CornerRadii = target.CornerRadii.WithBottomLeft(MathF.Max(0f, crBl));
                break;

            // Typography & Text
            case "font-size":
                if (CssLength.TryParse(v, out var fsl) && !fsl.IsAuto)
                {
                    var fsCtx = new CssLengthContext(parentFontSize, parentFontSize, parentFontSize, rootFontSize, viewportWidth, viewportHeight);
                    if (fsl.TryResolve(in fsCtx, out var fsPx, forFontSize: true))
                    {
                        target.FontSize = fsPx;
                        explicitInherited |= InheritedPropertyFlags.FontSize;
                    }
                }
                break;
            case "font-weight":
                if (v.Equals("bold", StringComparison.OrdinalIgnoreCase) || v.Equals("bolder", StringComparison.OrdinalIgnoreCase)) { target.FontWeight = 700; explicitInherited |= InheritedPropertyFlags.FontWeight; }
                else if (v.Equals("normal", StringComparison.OrdinalIgnoreCase)) { target.FontWeight = 400; explicitInherited |= InheritedPropertyFlags.FontWeight; }
                else if (v.Equals("lighter", StringComparison.OrdinalIgnoreCase)) { target.FontWeight = 300; explicitInherited |= InheritedPropertyFlags.FontWeight; }
                else if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fw)) { target.FontWeight = fw; explicitInherited |= InheritedPropertyFlags.FontWeight; }
                break;
            case "line-height":
                if (v.Equals("normal", StringComparison.OrdinalIgnoreCase)) { target.LineHeight = ComputedStyle.DefaultLineHeight; explicitInherited |= InheritedPropertyFlags.LineHeight; }
                else if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var lhNum) && lhNum > 0f) { target.LineHeight = lhNum; explicitInherited |= InheritedPropertyFlags.LineHeight; }
                else if (TryResolveLength(v, target.FontSize > 0f ? target.FontSize : parentFontSize, rootFontSize, viewportWidth, viewportHeight, out var lhPx) && lhPx > 0f)
                {
                    var baseFs = target.FontSize > 0f ? target.FontSize : parentFontSize;
                    target.LineHeight = baseFs > 0f ? lhPx / baseFs : lhPx;
                    explicitInherited |= InheritedPropertyFlags.LineHeight;
                }
                break;
            case "font-family":
                var atom = FontFamilyAtomRegistry.Intern(v.Trim('"', '\''));
                if (atom != 0) { target.FontFamilyAtom = atom; explicitInherited |= InheritedPropertyFlags.FontFamily; }
                break;
            case "font-style":
                if (v.Equals("italic", StringComparison.OrdinalIgnoreCase) || v.Equals("oblique", StringComparison.OrdinalIgnoreCase))
                { target.FontStyle = CssFontStyle.Italic; explicitInherited |= InheritedPropertyFlags.FontStyle; }
                else if (v.Equals("normal", StringComparison.OrdinalIgnoreCase))
                { target.FontStyle = CssFontStyle.Normal; explicitInherited |= InheritedPropertyFlags.FontStyle; }
                break;
            case "text-align":
                if (TryMapTextAlign(v, out var ta)) { target.TextAlign = ta; explicitInherited |= InheritedPropertyFlags.TextAlign; }
                break;
            case "white-space":
                if (TryMapWhiteSpace(v, out var ws)) { target.WhiteSpace = ws; explicitInherited |= InheritedPropertyFlags.WhiteSpace; }
                break;
            case "text-overflow":
                if (v.Equals("ellipsis", StringComparison.OrdinalIgnoreCase)) target.TextOverflow = CssTextOverflow.Ellipsis;
                else if (v.Equals("clip", StringComparison.OrdinalIgnoreCase)) target.TextOverflow = CssTextOverflow.Clip;
                break;
            case "text-decoration":
            case "text-decoration-line":
                {
                    var lineMask = CssTextDecorationLine.None;
                    var tdParts = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    for (var i = 0; i < tdParts.Length; i++)
                    {
                        var tk = tdParts[i].ToLowerInvariant();
                        if (tk == "underline") lineMask |= CssTextDecorationLine.Underline;
                        else if (tk == "overline") lineMask |= CssTextDecorationLine.Overline;
                        else if (tk == "line-through") lineMask |= CssTextDecorationLine.LineThrough;
                        else if (p == "text-decoration" && ColorRgba.TryParse(tdParts[i], out var tdC)) target.TextDecorationColorRgba = tdC.Packed;
                    }
                    target.TextDecorationLine = lineMask;
                }
                break;
            case "text-decoration-color":
                if (ColorRgba.TryParse(v, out var tdc)) target.TextDecorationColorRgba = tdc.Packed;
                break;
            case "text-transform":
                switch (v.ToLowerInvariant())
                {
                    case "none": target.TextTransform = CssTextTransform.None; explicitInherited |= InheritedPropertyFlags.TextTransform; break;
                    case "uppercase": target.TextTransform = CssTextTransform.Uppercase; explicitInherited |= InheritedPropertyFlags.TextTransform; break;
                    case "lowercase": target.TextTransform = CssTextTransform.Lowercase; explicitInherited |= InheritedPropertyFlags.TextTransform; break;
                    case "capitalize": target.TextTransform = CssTextTransform.Capitalize; explicitInherited |= InheritedPropertyFlags.TextTransform; break;
                }
                break;
            case "letter-spacing":
                if (v.Equals("normal", StringComparison.OrdinalIgnoreCase)) { target.LetterSpacing = 0f; pending.HasLetterSpacing = false; explicitInherited |= InheritedPropertyFlags.LetterSpacing; }
                else if (CssLength.TryParse(v, out var lsLen) && !lsLen.IsAuto)
                {
                    if (lsLen.Unit == CssLengthUnit.Px) { target.LetterSpacing = lsLen.PxValue; pending.HasLetterSpacing = false; }
                    else { pending.LetterSpacing = lsLen; pending.HasLetterSpacing = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(lsLen); }
                    explicitInherited |= InheritedPropertyFlags.LetterSpacing;
                }
                break;
            case "word-break":
                switch (v.ToLowerInvariant())
                {
                    case "normal": target.WordBreak = CssWordBreak.Normal; explicitInherited |= InheritedPropertyFlags.WordBreak; break;
                    case "break-all":
                    case "break-word": target.WordBreak = CssWordBreak.BreakAll; explicitInherited |= InheritedPropertyFlags.WordBreak; break;
                    case "keep-all": target.WordBreak = CssWordBreak.KeepAll; explicitInherited |= InheritedPropertyFlags.WordBreak; break;
                }
                break;
            case "overflow-wrap":
            case "word-wrap":
                switch (v.ToLowerInvariant())
                {
                    case "normal": target.OverflowWrap = CssOverflowWrap.Normal; explicitInherited |= InheritedPropertyFlags.OverflowWrap; break;
                    case "break-word": target.OverflowWrap = CssOverflowWrap.BreakWord; explicitInherited |= InheritedPropertyFlags.OverflowWrap; break;
                    case "anywhere": target.OverflowWrap = CssOverflowWrap.Anywhere; explicitInherited |= InheritedPropertyFlags.OverflowWrap; break;
                }
                break;
            case "text-shadow":
                if (TextShadowToken.TryParse(v, out var ts)) target.TextShadow = ts;
                break;

            // Visuals, Outline, Cursor, Visibility, Pointer-Events
            case "opacity":
                if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var op) && float.IsFinite(op))
                    target.Opacity = Math.Clamp(op, 0f, 1f);
                break;
            case "box-shadow":
                if (TryParseBoxShadowSimple(v, out var bsh)) target.BoxShadow = bsh;
                break;
            case "visibility":
                if (v.Equals("hidden", StringComparison.OrdinalIgnoreCase) || v.Equals("collapse", StringComparison.OrdinalIgnoreCase))
                { target.Visibility = CssVisibility.Hidden; explicitInherited |= InheritedPropertyFlags.Visibility; }
                else if (v.Equals("visible", StringComparison.OrdinalIgnoreCase))
                { target.Visibility = CssVisibility.Visible; explicitInherited |= InheritedPropertyFlags.Visibility; }
                break;
            case "pointer-events":
                if (v.Equals("none", StringComparison.OrdinalIgnoreCase)) { target.PointerEvents = CssPointerEvents.None; explicitInherited |= InheritedPropertyFlags.PointerEvents; }
                else if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) { target.PointerEvents = CssPointerEvents.Auto; explicitInherited |= InheritedPropertyFlags.PointerEvents; }
                break;
            case "cursor":
                if (TryParseCursor(v, out var curVal))
                { target.Cursor = curVal; explicitInherited |= InheritedPropertyFlags.Cursor; }
                break;
            case "outline":
                ApplyOutlineShorthand(v, ref target, target.FontSize > 0f ? target.FontSize : parentFontSize, rootFontSize, viewportWidth, viewportHeight);
                break;
            case "outline-color":
                if (ColorRgba.TryParse(v, out var oc)) target.Outline = target.Outline with { ColorRgba = oc.Packed };
                break;
            case "outline-width":
                if (TryParseBorderWidthToken(v, out var owLen) && TryResolveLength(owLen, target.FontSize > 0f ? target.FontSize : parentFontSize, rootFontSize, viewportWidth, viewportHeight, out var owPx))
                    target.Outline = target.Outline with { Width = MathF.Max(0f, owPx) };
                break;
            case "outline-style":
                if (TryParseBorderStyle(v, out var os)) target.Outline = target.Outline with { Style = os };
                break;
            case "outline-offset":
                if (CssLength.TryParse(v, out var ooLen) && !ooLen.IsAuto)
                {
                    if (ooLen.Unit == CssLengthUnit.Px) { target.Outline = target.Outline with { Offset = ooLen.PxValue }; pending.HasOutlineOffset = false; }
                    else { pending.OutlineOffset = ooLen; pending.HasOutlineOffset = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(ooLen); }
                }
                break;

            // Transforms, Transitions & Keyframe Animations
            case "transform":
                if (CssTransformParser.TryParse(v, out var tr))
                {
                    target.TranslateX = tr.TranslateX; target.TranslateY = tr.TranslateY;
                    target.ScaleX = tr.ScaleX; target.ScaleY = tr.ScaleY;
                    target.RotationDeg = tr.RotationDeg; target.SkewXDeg = tr.SkewXDeg; target.SkewYDeg = tr.SkewYDeg;
                    target.HasTransformMatrix = tr.HasCustomMatrix;
                    target.TransformM11 = tr.M11; target.TransformM12 = tr.M12; target.TransformM21 = tr.M21; target.TransformM22 = tr.M22;
                }
                break;
            case "transform-origin":
                if (CssTransformParser.TryParseOrigin(v, out var ox, out var oy)) { target.OriginXRatio = ox; target.OriginYRatio = oy; }
                break;
            case "transition":
                if (CssTransitionParser.TryParseList(v, out var trSpecs)) transitions = trSpecs;
                break;
            case "transition-property":
                if (AnimatableProperties.TryParse(v, out var tp))
                    transitions = tp == AnimatableProperty.None ? Array.Empty<TransitionSpec>() : UpdateTransitions(transitions, prop: tp);
                break;
            case "transition-duration":
                if (CssTransitionParser.TryParseTimeMs(v, out var tdMs) && tdMs >= 0f)
                    transitions = UpdateTransitions(transitions, durationMs: tdMs);
                break;
            case "transition-timing-function":
                if (CssEasing.TryParse(v, out var te))
                    transitions = UpdateTransitions(transitions, easing: te);
                break;
            case "transition-delay":
                if (CssTransitionParser.TryParseTimeMs(v, out var tdelMs))
                    transitions = UpdateTransitions(transitions, delayMs: tdelMs);
                break;
            case "animation":
                if (CssAnimationParser.TryParse(v, out var animSpec)) animation = animSpec;
                break;
            case "animation-name":
                if (v.Equals("none", StringComparison.OrdinalIgnoreCase)) animation = Optional<AnimationSpec>.None;
                else animation = animation.HasValue ? animation.Value with { Name = v } : new AnimationSpec(v, 0f);
                break;
            case "animation-duration":
                if (CssTransitionParser.TryParseTimeMs(v, out var adMs) && adMs >= 0f && animation.HasValue)
                    animation = animation.Value with { DurationMs = adMs };
                break;
            case "animation-timing-function":
                if (CssEasing.TryParse(v, out var ae) && animation.HasValue)
                    animation = animation.Value with { Easing = ae };
                break;
            case "animation-delay":
                if (CssTransitionParser.TryParseTimeMs(v, out var adelMs) && animation.HasValue)
                    animation = animation.Value with { DelayMs = adelMs };
                break;
            case "animation-iteration-count":
                if (CssAnimationParser.TryParseIterationCount(v, out var aic) && animation.HasValue)
                    animation = animation.Value with { IterationCount = aic };
                break;
            case "animation-direction":
                if (CssAnimationParser.TryParseDirection(v, out var adir) && animation.HasValue)
                    animation = animation.Value with { Direction = adir };
                break;
            case "animation-fill-mode":
                if (CssAnimationParser.TryParseFillMode(v, out var afm) && animation.HasValue)
                    animation = animation.Value with { FillMode = afm };
                break;
            case "animation-play-state":
                if (CssAnimationParser.TryParsePlayState(v, out var aps) && animation.HasValue)
                    animation = animation.Value with { PlayState = aps };
                break;
        }
    }

    private static TransitionSpec[] UpdateTransitions(
        TransitionSpec[]? existing,
        AnimatableProperty? prop = null,
        float? durationMs = null,
        float? delayMs = null,
        CssEasing? easing = null)
    {
        if (existing is { Length: > 0 })
        {
            var merged = new TransitionSpec[existing.Length];
            for (var i = 0; i < existing.Length; i++)
            {
                var t = existing[i];
                merged[i] = new TransitionSpec(
                    prop ?? t.Property,
                    durationMs ?? t.DurationMs,
                    delayMs ?? t.DelayMs,
                    easing ?? t.Easing);
            }
            return merged;
        }
        return [new TransitionSpec(prop ?? AnimatableProperty.All, durationMs ?? 0f, delayMs ?? 0f, easing ?? CssEasing.Ease)];
    }

    private static bool IsGradientCss(string v)
        => v.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase)
           || v.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase);

    private static string FirstWhitespaceToken(string v)
    {
        var i = 0;
        var depth = 0;
        while (i < v.Length)
        {
            if (v[i] == '(') depth++;
            else if (v[i] == ')' && depth > 0) depth--;
            else if (char.IsWhiteSpace(v[i]) && depth == 0) return v[..i];
            i++;
        }
        return v;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyBorderShorthand(string v, int side, ref ComputedStyle target, ref PendingLengthValues pending)
    {
        if (v.Equals("none", StringComparison.OrdinalIgnoreCase) || v == "0")
        {
            if (side == 0) { target.Border = EdgeInsets.Zero; pending.HasBorder = false; target.BorderStyle = CssBorderStyle.None; target.SideBorderStyles = default; }
            else if (side == 1) { target.Border = target.Border with { Top = 0f }; pending.HasBorderTop = false; target.SideBorderStyles = target.SideBorderStyles.WithTop(CssBorderStyle.None); }
            else if (side == 2) { target.Border = target.Border with { Right = 0f }; pending.HasBorderRight = false; target.SideBorderStyles = target.SideBorderStyles.WithRight(CssBorderStyle.None); }
            else if (side == 3) { target.Border = target.Border with { Bottom = 0f }; pending.HasBorderBottom = false; target.SideBorderStyles = target.SideBorderStyles.WithBottom(CssBorderStyle.None); }
            else { target.Border = target.Border with { Left = 0f }; pending.HasBorderLeft = false; target.SideBorderStyles = target.SideBorderStyles.WithLeft(CssBorderStyle.None); }
            return;
        }

        var pos = 0;
        while (pos < v.Length)
        {
            while (pos < v.Length && char.IsWhiteSpace(v[pos])) pos++;
            if (pos >= v.Length) break;
            var start = pos;
            var depth = 0;
            while (pos < v.Length && (!char.IsWhiteSpace(v[pos]) || depth > 0))
            {
                if (v[pos] == '(') depth++;
                else if (v[pos] == ')' && depth > 0) depth--;
                pos++;
            }
            var tok = v[start..pos];
            if (TryParseBorderStyle(tok, out var bs))
            {
                if (side == 0) { target.BorderStyle = bs; target.SideBorderStyles = default; }
                else if (side == 1) target.SideBorderStyles = target.SideBorderStyles.WithTop(bs);
                else if (side == 2) target.SideBorderStyles = target.SideBorderStyles.WithRight(bs);
                else if (side == 3) target.SideBorderStyles = target.SideBorderStyles.WithBottom(bs);
                else target.SideBorderStyles = target.SideBorderStyles.WithLeft(bs);
            }
            else if (TryParseBorderWidthToken(tok, out var bw))
            {
                if (side == 0) { pending.Border = CssEdgeInsets.All(bw); pending.HasBorder = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(bw); }
                else if (side == 1) { pending.BorderTop = bw; pending.HasBorderTop = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(bw); }
                else if (side == 2) { pending.BorderRight = bw; pending.HasBorderRight = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(bw); }
                else if (side == 3) { pending.BorderBottom = bw; pending.HasBorderBottom = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(bw); }
                else { pending.BorderLeft = bw; pending.HasBorderLeft = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(bw); }
            }
            else if (CssColorParser.IsCurrentColor(tok))
            {
                target.CurrentColorMask |= (byte)(1 << (side + 1));
            }
            else if (ColorRgba.TryParse(tok, out var col))
            {
                if (side == 0) { target.BorderColorRgba = col.Packed; target.SideBorderColors = default; }
                else if (side == 1) target.SideBorderColors = target.SideBorderColors.WithTop(col.Packed);
                else if (side == 2) target.SideBorderColors = target.SideBorderColors.WithRight(col.Packed);
                else if (side == 3) target.SideBorderColors = target.SideBorderColors.WithBottom(col.Packed);
                else target.SideBorderColors = target.SideBorderColors.WithLeft(col.Packed);
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyOutlineShorthand(string v, ref ComputedStyle target, float fontSize, float rootFontSize, float vpW, float vpH)
    {
        if (v.Equals("none", StringComparison.OrdinalIgnoreCase) || v == "0")
        {
            target.Outline = target.Outline with { Width = 0f, Style = CssBorderStyle.None };
            return;
        }
        var pos = 0;
        while (pos < v.Length)
        {
            while (pos < v.Length && char.IsWhiteSpace(v[pos])) pos++;
            if (pos >= v.Length) break;
            var start = pos;
            var depth = 0;
            while (pos < v.Length && (!char.IsWhiteSpace(v[pos]) || depth > 0))
            {
                if (v[pos] == '(') depth++;
                else if (v[pos] == ')' && depth > 0) depth--;
                pos++;
            }
            var tok = v[start..pos];
            if (TryParseBorderStyle(tok, out var os)) target.Outline = target.Outline with { Style = os };
            else if (TryParseBorderWidthToken(tok, out var ow) && TryResolveLength(ow, fontSize, rootFontSize, vpW, vpH, out var owPx))
                target.Outline = target.Outline with { Width = MathF.Max(0f, owPx) };
            else if (ColorRgba.TryParse(tok, out var oc)) target.Outline = target.Outline with { ColorRgba = oc.Packed };
        }
    }

    private static bool TryParseBorderWidthToken(string tok, out CssLength len)
    {
        if (tok.Equals("thin", StringComparison.OrdinalIgnoreCase)) { len = CssLength.Px(1f); return true; }
        if (tok.Equals("medium", StringComparison.OrdinalIgnoreCase)) { len = CssLength.Px(2f); return true; }
        if (tok.Equals("thick", StringComparison.OrdinalIgnoreCase)) { len = CssLength.Px(4f); return true; }
        return CssLength.TryParse(tok, out len) && !len.IsAuto;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryParseBorderStyle(string raw, out CssBorderStyle style)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "none":
            case "hidden": style = CssBorderStyle.None; return true;
            case "solid": style = CssBorderStyle.Solid; return true;
            case "dashed": style = CssBorderStyle.Dashed; return true;
            case "dotted": style = CssBorderStyle.Dotted; return true;
            case "double": style = CssBorderStyle.Double; return true;
            default: style = CssBorderStyle.Solid; return false;
        }
    }

    private static bool TryMapJustifyByte(string v, out byte jc)
    {
        switch (v.ToLowerInvariant())
        {
            case "flex-start": case "start": jc = 0; return true;
            case "center": jc = 1; return true;
            case "flex-end": case "end": jc = 2; return true;
            case "space-between": jc = 3; return true;
            case "space-around": jc = 4; return true;
            case "space-evenly": jc = 5; return true;
            default: jc = 0; return false;
        }
    }

    private static bool TryMapAlignByte(string v, out byte ai)
    {
        switch (v.ToLowerInvariant())
        {
            case "stretch": ai = 0; return true;
            case "flex-start": case "start": ai = 1; return true;
            case "center": ai = 2; return true;
            case "flex-end": case "end": ai = 3; return true;
            case "baseline": ai = 4; return true;
            default: ai = 0; return false;
        }
    }

    private static bool TryMapTextAlign(string v, out CssTextAlign ta)
    {
        switch (v.ToLowerInvariant())
        {
            case "left": ta = CssTextAlign.Left; return true;
            case "center": ta = CssTextAlign.Center; return true;
            case "right": ta = CssTextAlign.Right; return true;
            case "start": ta = CssTextAlign.Start; return true;
            case "end": ta = CssTextAlign.End; return true;
            case "justify": ta = CssTextAlign.Justify; return true;
            default: ta = CssTextAlign.Unset; return false;
        }
    }

    private static bool TryMapWhiteSpace(string v, out CssWhiteSpace ws)
    {
        switch (v.ToLowerInvariant())
        {
            case "normal": ws = CssWhiteSpace.Normal; return true;
            case "nowrap": ws = CssWhiteSpace.NoWrap; return true;
            case "pre": ws = CssWhiteSpace.Pre; return true;
            case "pre-wrap": ws = CssWhiteSpace.PreWrap; return true;
            case "pre-line": ws = CssWhiteSpace.PreLine; return true;
            default: ws = CssWhiteSpace.Normal; return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryParseCursor(string raw, out CssCursor cursor)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "auto": cursor = CssCursor.Auto; return true;
            case "default": cursor = CssCursor.Default; return true;
            case "pointer": cursor = CssCursor.Pointer; return true;
            case "text": cursor = CssCursor.Text; return true;
            case "move": cursor = CssCursor.Move; return true;
            case "not-allowed": cursor = CssCursor.NotAllowed; return true;
            case "grab": cursor = CssCursor.Grab; return true;
            case "grabbing": cursor = CssCursor.Grabbing; return true;
            case "crosshair": cursor = CssCursor.Crosshair; return true;
            case "help": cursor = CssCursor.Help; return true;
            case "wait": cursor = CssCursor.Wait; return true;
            case "progress": cursor = CssCursor.Progress; return true;
            case "ew-resize": cursor = CssCursor.EwResize; return true;
            case "ns-resize": cursor = CssCursor.NsResize; return true;
            case "nwse-resize": cursor = CssCursor.NwseResize; return true;
            case "nesw-resize": cursor = CssCursor.NeswResize; return true;
            case "col-resize": cursor = CssCursor.ColResize; return true;
            case "row-resize": cursor = CssCursor.RowResize; return true;
            case "zoom-in": cursor = CssCursor.ZoomIn; return true;
            case "zoom-out": cursor = CssCursor.ZoomOut; return true;
            case "none": cursor = CssCursor.None; return true;
            default: cursor = CssCursor.Auto; return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryParseBoxShadowSimple(string raw, out BoxShadowToken shadow)
    {
        shadow = BoxShadowToken.None;
        if (raw.Equals("none", StringComparison.OrdinalIgnoreCase)) return true;
        // Parse single or comma-separated layers up to 3
        var layers = new BoxShadowLayer[3];
        var layerCount = 0;
        var start = 0;
        var depth = 0;
        Span<float> nums = stackalloc float[4];
        for (var i = 0; i <= raw.Length; i++)
        {
            var isEnd = i == raw.Length;
            if (!isEnd)
            {
                if (raw[i] == '(') depth++;
                else if (raw[i] == ')' && depth > 0) depth--;
            }
            if ((isEnd || (raw[i] == ',' && depth == 0)) && layerCount < 3)
            {
                var part = raw[start..i].Trim();
                start = i + 1;
                if (part.Length == 0) continue;
                nums.Clear();
                var nc = 0;
                var col = new ColorRgba(0, 0, 0, 64);
                var inset = false;
                var pPos = 0;
                while (pPos < part.Length)
                {
                    while (pPos < part.Length && char.IsWhiteSpace(part[pPos])) pPos++;
                    if (pPos >= part.Length) break;
                    var ts = pPos;
                    var pd = 0;
                    while (pPos < part.Length && (!char.IsWhiteSpace(part[pPos]) || pd > 0))
                    {
                        if (part[pPos] == '(') pd++;
                        else if (part[pPos] == ')' && pd > 0) pd--;
                        pPos++;
                    }
                    var tok = part[ts..pPos];
                    if (tok.Equals("inset", StringComparison.OrdinalIgnoreCase)) inset = true;
                    else if (CssLength.TryParse(tok, out var l) && l.Unit == CssLengthUnit.Px && nc < 4) nums[nc++] = l.PxValue;
                    else if (ColorRgba.TryParse(tok, out var c)) col = c;
                    else return false;
                }
                if (nc < 2) return false;
                layers[layerCount++] = new BoxShadowLayer(nums[0], nums[1], nc >= 3 ? MathF.Max(0f, nums[2]) : 0f, nc >= 4 ? nums[3] : 0f, col, inset);
            }
        }
        if (layerCount == 0) return false;
        shadow = layerCount switch
        {
            1 => new BoxShadowToken(layers[0]),
            2 => new BoxShadowToken(layers[0], layers[1]),
            _ => new BoxShadowToken(layers[0], layers[1], layers[2])
        };
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryResolvePx(string tok, in CssLengthContext ctx, out float px)
    {
        px = 0f;
        return CssLength.TryParse(tok, out var len) && !len.IsAuto && len.TryResolve(in ctx, out px);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryResolveLength(string raw, float fontSize, float rootFontSize, float vpW, float vpH, out float px)
    {
        px = 0f;
        if (!CssLength.TryParse(raw, out var len) || len.IsAuto) return false;
        return TryResolveLength(len, fontSize, rootFontSize, vpW, vpH, out px);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryResolveLength(CssLength len, float fontSize, float rootFontSize, float vpW, float vpH, out float px)
    {
        var ctx = new CssLengthContext(vpW, fontSize, fontSize, rootFontSize, vpW, vpH);
        return len.TryResolve(in ctx, out px);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyPendingSingle(string v, ref CssLength slot, ref bool hasSlot, ref PendingLengthValues pending)
    {
        if (CssLength.TryParse(v, out var len) && !len.IsAuto)
        {
            slot = len;
            hasSlot = true;
            pending.HasAny = true;
            pending.Deps |= PendingLengthValues.TrackDeps(len);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyPendingBorderSide(string v, ref CssLength slot, ref bool hasSlot, ref PendingLengthValues pending)
    {
        if (TryParseBorderWidthToken(v, out var len))
        {
            slot = len;
            hasSlot = true;
            pending.HasAny = true;
            pending.Deps |= PendingLengthValues.TrackDeps(len);
        }
    }

    private static int FindMatchingParen(string s, int openIdx)
    {
        var depth = 0;
        for (var i = openIdx; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static void SplitVarArgs(string inner, out string name, out string? fallback)
    {
        var depth = 0;
        for (var i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '(') depth++;
            else if (inner[i] == ')' && depth > 0) depth--;
            else if (inner[i] == ',' && depth == 0)
            {
                name = inner[..i];
                fallback = inner[(i + 1)..];
                return;
            }
        }
        name = inner;
        fallback = null;
    }
}
