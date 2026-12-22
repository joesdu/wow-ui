using System.Globalization;
using System.Text;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Runtime CSS Custom Properties (<c>--*</c>) &amp; <c>var(--name, fallback)</c> resolver with nested fallback
/// expansion and cycle detection (zero reflection, Native AOT safe).
/// </summary>
internal static class CssVariableResolver
{
    private const int MaxExpansionDepth = 16;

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
                        // Cycle detected -> invalid at computed-value time; try fallback if any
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

    /// <summary>Applies a runtime-expanded CSS declaration value (originally containing <c>var()</c>) to a node's cascade state.</summary>
    public static void ApplyExpandedDeclaration(
        string propertyName,
        string resolvedValue,
        ref ComputedStyle target,
        ref InheritedPropertyFlags explicitInherited,
        ref PendingLengthValues pending,
        float parentFontSize,
        float rootFontSize)
    {
        var p = propertyName.Trim().ToLowerInvariant();
        var v = resolvedValue.Trim();
        if (v.Length == 0) return;

        switch (p)
        {
            case "color":
                if (ColorRgba.TryParse(v, out var fg)) { target.TextColorRgba = fg.Packed; explicitInherited |= InheritedPropertyFlags.Color; }
                break;
            case "background":
                if (v.Equals("none", StringComparison.OrdinalIgnoreCase)) { target.BackgroundRgba = 0u; target.BackgroundGradientCss = null; }
                else if (CssColorParser.IsCurrentColor(v)) { target.BackgroundGradientCss = null; target.CurrentColorMask |= 1 << 0; }
                else if (v.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase) || v.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase))
                    target.BackgroundGradientCss = v;
                else if (ColorRgba.TryParse(v, out var bg)) { target.BackgroundRgba = bg.Packed; target.BackgroundGradientCss = null; }
                break;
            case "background-color":
                if (CssColorParser.IsCurrentColor(v)) { target.BackgroundGradientCss = null; target.CurrentColorMask |= 1 << 0; }
                else if (ColorRgba.TryParse(v, out var bgc)) { target.BackgroundRgba = bgc.Packed; target.BackgroundGradientCss = null; }
                break;
            case "border-color":
                if (CssColorParser.IsCurrentColor(v)) { target.SideBorderColors = default; target.CurrentColorMask |= 1 << 1; }
                else if (ColorRgba.TryParse(v, out var bc)) { target.BorderColorRgba = bc.Packed; target.SideBorderColors = default; }
                break;
            case "border-top-color":
                if (ColorRgba.TryParse(v, out var btc)) target.SideBorderColors = target.SideBorderColors.WithTop(btc.Packed);
                break;
            case "border-right-color":
                if (ColorRgba.TryParse(v, out var brc)) target.SideBorderColors = target.SideBorderColors.WithRight(brc.Packed);
                break;
            case "border-bottom-color":
                if (ColorRgba.TryParse(v, out var bbc)) target.SideBorderColors = target.SideBorderColors.WithBottom(bbc.Packed);
                break;
            case "border-left-color":
                if (ColorRgba.TryParse(v, out var blc)) target.SideBorderColors = target.SideBorderColors.WithLeft(blc.Packed);
                break;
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
                if (CssLength.TryParse(v, out var gl) && !gl.IsAuto)
                {
                    if (gl.Unit == CssLengthUnit.Px) { target.Gap = gl.PxValue; pending.HasGap = false; }
                    else { pending.Gap = gl; pending.HasGap = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(gl); }
                }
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
            case "border-radius":
                if (CssLength.TryParse(v, out var brl) && !brl.IsAuto)
                {
                    if (brl.Unit == CssLengthUnit.Px) { target.BorderRadius = brl.PxValue; target.CornerRadii = default; pending.HasBorderRadius = false; }
                    else { pending.BorderRadius = brl; pending.HasBorderRadius = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(brl); }
                }
                break;
            case "font-size":
                if (CssLength.TryParse(v, out var fsl) && !fsl.IsAuto)
                {
                    var fsCtx = new CssLengthContext(parentFontSize, parentFontSize, parentFontSize, rootFontSize);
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
            case "opacity":
                if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var op) && float.IsFinite(op))
                    target.Opacity = Math.Clamp(op, 0f, 1f);
                break;
            case "border-width":
                if (CssEdgeInsets.TryParse(v, out var bwi))
                {
                    pending.Border = bwi; pending.HasBorder = true; pending.HasAny = true; pending.Deps |= PendingLengthValues.TrackDeps(bwi);
                }
                break;
            case "font-family":
                var atom = FontFamilyAtomRegistry.Intern(v.Trim('"', '\''));
                if (atom != 0) { target.FontFamilyAtom = atom; explicitInherited |= InheritedPropertyFlags.FontFamily; }
                break;
            case "transform":
                if (CssTransformParser.TryParse(v, out var tr))
                {
                    target.TranslateX = tr.TranslateX; target.TranslateY = tr.TranslateY;
                    target.ScaleX = tr.ScaleX; target.ScaleY = tr.ScaleY;
                    target.RotationDeg = tr.RotationDeg; target.SkewXDeg = tr.SkewXDeg; target.SkewYDeg = tr.SkewYDeg;
                }
                break;
            case "letter-spacing":
                if (v.Equals("normal", StringComparison.OrdinalIgnoreCase)) { target.LetterSpacing = 0f; explicitInherited |= InheritedPropertyFlags.LetterSpacing; }
                else if (CssLength.TryParse(v, out var ls) && ls.Unit == CssLengthUnit.Px) { target.LetterSpacing = ls.PxValue; explicitInherited |= InheritedPropertyFlags.LetterSpacing; }
                break;
            case "outline-color":
                if (ColorRgba.TryParse(v, out var oc)) target.Outline = target.Outline with { ColorRgba = oc.Packed };
                break;
            case "outline-width":
                if (CssLength.TryParse(v, out var ow) && ow.Unit == CssLengthUnit.Px) target.Outline = target.Outline with { Width = ow.PxValue };
                break;
        }
    }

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
