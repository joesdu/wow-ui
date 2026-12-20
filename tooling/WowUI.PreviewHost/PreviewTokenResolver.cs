using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using WowUI.Compiler.Core;
using WowUI.HotReload;
using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Three-tier JIT custom Design Token resolver for <c>WowUI.PreviewHost</c> supporting all component-scoped
/// tokens (<c>ButtonToken</c>, <c>ArcButtonToken</c>, <c>AdmThemeToken</c>, <c>CardToken</c>, user <c>[DesignToken]</c> structs):
/// <list type="number">
/// <item>Exact runtime evaluation via reflection on shadow-loaded compiled assemblies (<c>TokenType.FromAlias(theme.Alias)</c>).</item>
/// <item>Zero-build source-level extraction from workspace <c>*Token*.cs</c> files before the project is compiled.</item>
/// <item>Semantic name-based fallback against <see cref="AliasToken"/> so stylesheets never abort on custom tokens.</item>
/// </list>
/// </summary>
internal sealed partial class PreviewTokenResolver : IHotReloadTokenResolver
{
    private readonly ResolvedTheme _theme;
    private readonly object? _tokenInstance;
    private readonly Dictionary<string, string>? _sourceDefaults;

    [GeneratedRegex(@"(?:public\s+)?(?:ColorRgba|float|int|double|BoxShadowToken)\s+([A-Za-z_][A-Za-z0-9_]*)\s*(?:\{\s*get;[^}]*\}\s*=\s*|=>\s*|=\s*)([^;,\r\n]+)", RegexOptions.CultureInvariant)]
    private static partial Regex TokenMemberRegex();

    [GeneratedRegex(@"\b([A-Za-z_][A-Za-z0-9_]*)\s*:\s*([^,\r\n)]+)", RegexOptions.CultureInvariant)]
    private static partial Regex NamedArgRegex();

    public PreviewTokenResolver(
        WowUiDocument doc,
        in ResolvedTheme theme,
        PreviewAssemblyLoader.LoadedPreviewBundle? bundle,
        OverlayExternalFileResolver? fileResolver)
    {
        _theme = theme;
        var tokenTypeName = doc.StyleTokenType?.Trim();
        if (string.IsNullOrWhiteSpace(tokenTypeName) ||
            string.Equals(tokenTypeName, "AliasToken", StringComparison.Ordinal) ||
            string.Equals(tokenTypeName, "MapToken", StringComparison.Ordinal) ||
            string.Equals(tokenTypeName, "SeedToken", StringComparison.Ordinal))
        {
            return;
        }

        if (bundle is not null)
        {
            var tokenType = PreviewAssemblyLoader.ResolveTypeByName(bundle, tokenTypeName, doc.Namespace, doc.Usings);
            if (tokenType is not null)
            {
                _tokenInstance = PreviewAssemblyLoader.TryConstructComponentTokenPublic(tokenType, in theme);
            }
        }

        if (_tokenInstance is null && fileResolver is not null)
        {
            _sourceDefaults = TryExtractSourceTokenDefaults(tokenTypeName, doc.FilePath, fileResolver);
        }
    }

    public bool SuppressFatalCustomTokenError => true;

    public bool HasExactRuntimeToken => _tokenInstance is not null;

    public bool TryResolveFloat(string expression, out float value)
    {
        if (TryWalkRuntimeMember(expression, out var rawObj))
        {
            if (TryConvertToFloat(rawObj, out value))
            {
                return true;
            }
        }

        if (TryExtractLeafProperty(expression, out var leaf))
        {
            if (_sourceDefaults is not null &&
                _sourceDefaults.TryGetValue(leaf, out var srcExpr) &&
                TryEvaluateSourceFloat(srcExpr, out value))
            {
                return true;
            }

            if (TrySemanticFallbackFloat(leaf, _theme.Alias, out value))
            {
                return true;
            }
        }

        value = 0f;
        return false;
    }

    public bool TryResolveColor(string expression, out ColorRgba color)
    {
        if (TryWalkRuntimeMember(expression, out var rawObj))
        {
            if (rawObj is ColorRgba c)
            {
                color = c;
                return true;
            }
        }

        if (TryExtractLeafProperty(expression, out var leaf))
        {
            if (_sourceDefaults is not null &&
                _sourceDefaults.TryGetValue(leaf, out var srcExpr) &&
                TryEvaluateSourceColor(srcExpr, out color))
            {
                return true;
            }

            if (TrySemanticFallbackColor(leaf, _theme.Alias, out color))
            {
                return true;
            }
        }

        color = default;
        return false;
    }

    public bool TryResolveBoxShadow(string expression, out BoxShadowToken shadow)
    {
        if (TryWalkRuntimeMember(expression, out var rawObj))
        {
            if (rawObj is BoxShadowToken bs)
            {
                shadow = bs;
                return true;
            }
            if (rawObj is BoxShadowLayer layer)
            {
                shadow = new BoxShadowToken(layer, LayerCount: 1);
                return true;
            }
        }

        if (TryExtractLeafProperty(expression, out var leaf))
        {
            var lower = leaf.ToLowerInvariant();
            if (lower.Contains("shadow") || lower.Contains("elevation"))
            {
                shadow = lower.Contains("focus")
                    ? new BoxShadowToken(new BoxShadowLayer(0f, 0f, 0f, 2f, _theme.Alias.ControlOutline), LayerCount: 1)
                    : lower.Contains("resting") || lower.Contains("tertiary") || lower.Contains("sm")
                        ? _theme.Alias.BoxShadowTertiary
                        : _theme.Alias.BoxShadow;
                return true;
            }
        }

        shadow = BoxShadowToken.None;
        return false;
    }

    private bool TryWalkRuntimeMember(string expression, out object? value)
    {
        value = null;
        if (_tokenInstance is null || string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }

        var trimmed = expression.Trim();
        if (!trimmed.StartsWith("token.", StringComparison.Ordinal))
        {
            return false;
        }

        var path = trimmed["token.".Length..];
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
        {
            return false;
        }

        object? current = _tokenInstance;
        for (var i = 0; i < segments.Length; i++)
        {
            if (current is null)
            {
                return false;
            }

            var seg = segments[i];
            if (seg.Contains('('))
            {
                return false;
            }

            var type = current.GetType();
            var prop = type.GetProperty(seg, BindingFlags.Public | BindingFlags.Instance);
            if (prop is not null && prop.GetIndexParameters().Length == 0)
            {
                try
                {
                    current = prop.GetValue(current);
                    continue;
                }
                catch
                {
                    return false;
                }
            }

            var field = type.GetField(seg, BindingFlags.Public | BindingFlags.Instance);
            if (field is not null)
            {
                try
                {
                    current = field.GetValue(current);
                    continue;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        value = current;
        return current is not null;
    }

    private static bool TryConvertToFloat(object? obj, out float value)
    {
        switch (obj)
        {
            case float f when float.IsFinite(f): value = f; return true;
            case double d when double.IsFinite(d): value = (float)d; return true;
            case int i: value = i; return true;
            case uint u: value = u; return true;
            case short s: value = s; return true;
            case byte b: value = b; return true;
            case long l: value = l; return true;
            case decimal m: value = (float)m; return true;
            default:
                value = 0f;
                return false;
        }
    }

    private static bool TryExtractLeafProperty(string expression, out string leaf)
    {
        leaf = string.Empty;
        var trimmed = expression.Trim();
        if (!trimmed.StartsWith("token.", StringComparison.Ordinal))
        {
            return false;
        }

        var path = trimmed["token.".Length..];
        if (path.Contains('(') || path.Contains(' '))
        {
            return false;
        }

        var lastDot = path.LastIndexOf('.');
        leaf = lastDot >= 0 ? path[(lastDot + 1)..] : path;
        return leaf.Length > 0;
    }

    private bool TryEvaluateSourceFloat(string rawExpr, out float value)
    {
        var normalized = NormalizeAliasRefs(rawExpr);
        var alias = _theme.Alias;
        return HotReloadStyleEvaluator.TryEvaluateFloat("{" + normalized + "}", in alias, out value)
            || HotReloadStyleEvaluator.TryEvaluateFloat(normalized, in alias, out value);
    }

    private bool TryEvaluateSourceColor(string rawExpr, out ColorRgba color)
    {
        var normalized = NormalizeAliasRefs(rawExpr);
        var alias = _theme.Alias;
        return HotReloadStyleEvaluator.TryEvaluateColor("{" + normalized + "}", in alias, out color)
            || HotReloadStyleEvaluator.TryEvaluateColor(normalized, in alias, out color);
    }

    private static string NormalizeAliasRefs(string expr)
    {
        var s = expr.Trim();
        if (s.StartsWith("alias.", StringComparison.Ordinal))
        {
            return "token." + s["alias.".Length..];
        }
        return s.Replace("alias.", "token.", StringComparison.Ordinal);
    }

    private static Dictionary<string, string>? TryExtractSourceTokenDefaults(
        string tokenTypeName,
        string docFilePath,
        OverlayExternalFileResolver resolver)
    {
        var simpleName = tokenTypeName.Contains('.')
            ? tokenTypeName[(tokenTypeName.LastIndexOf('.') + 1)..]
            : tokenTypeName;

        var searchRoot = resolver.ProjectRoot ?? Path.GetDirectoryName(docFilePath);
        if (string.IsNullOrWhiteSpace(searchRoot) || !Directory.Exists(searchRoot))
        {
            return null;
        }

        try
        {
            var candidates = new List<string>(4);
            var exactFiles = Directory.GetFiles(searchRoot, simpleName + ".cs", SearchOption.AllDirectories);
            candidates.AddRange(exactFiles);
            if (candidates.Count == 0)
            {
                foreach (var f in Directory.GetFiles(searchRoot, "*Token*.cs", SearchOption.AllDirectories))
                {
                    if (f.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase) || f.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase))
                        continue;
                    candidates.Add(f);
                    if (candidates.Count >= 16) break;
                }
            }

            foreach (var file in candidates)
            {
                if (!resolver.TryGetFileText(OverlayExternalFileResolver.NormalizeKey(file), out var text))
                {
                    continue;
                }
                if (!text.Contains(simpleName, StringComparison.Ordinal))
                {
                    continue;
                }

                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (Match m in TokenMemberRegex().Matches(text))
                {
                    var key = m.Groups[1].Value;
                    var val = m.Groups[2].Value.Trim();
                    if (!map.ContainsKey(key)) map[key] = val;
                }

                var fromAliasIdx = text.IndexOf("FromAlias", StringComparison.Ordinal);
                if (fromAliasIdx >= 0)
                {
                    var slice = text.Substring(fromAliasIdx, Math.Min(4000, text.Length - fromAliasIdx));
                    foreach (Match m in NamedArgRegex().Matches(slice))
                    {
                        var key = m.Groups[1].Value;
                        var val = m.Groups[2].Value.Trim();
                        if (!map.ContainsKey(key)) map[key] = val;
                    }
                }

                if (map.Count > 0)
                {
                    return map;
                }
            }
        }
        catch
        {
            // Ignore IO/scan failures; Tier 3 semantic fallback remains active.
        }

        return null;
    }

    private static bool TrySemanticFallbackFloat(string name, in AliasToken alias, out float value)
    {
        var lower = name.ToLowerInvariant();

        if (lower.Contains("fontsize"))
        {
            if (lower.Contains("sm") || lower.Contains("xs") || lower.Contains("mini")) { value = alias.FontSizeSM; return true; }
            if (lower.Contains("lg") || lower.Contains("title")) { value = alias.FontSizeLG; return true; }
            if (lower.Contains("xl") || lower.Contains("heading")) { value = alias.FontSizeXL; return true; }
            value = alias.FontSize;
            return true;
        }

        if (lower.Contains("fontweight"))
        {
            value = lower.Contains("strong") || lower.Contains("bold") || lower.Contains("semi") ? 600f : 500f;
            return true;
        }

        if (lower.Contains("lineheight"))
        {
            value = alias.LineHeight;
            return true;
        }

        if (lower.Contains("radius"))
        {
            if (lower.Contains("pill") || lower.Contains("round") || lower.Contains("full")) { value = 999f; return true; }
            if (lower.Contains("lg")) { value = alias.BorderRadiusLG; return true; }
            if (lower.Contains("sm") || lower.Contains("xs") || lower.EndsWith('s')) { value = alias.BorderRadiusSM; return true; }
            value = alias.BorderRadius;
            return true;
        }

        if (lower.Contains("height"))
        {
            if (lower.Contains("mini") || lower.Contains("xs")) { value = alias.ControlHeightXS; return true; }
            if (lower.Contains("sm")) { value = alias.ControlHeightSM; return true; }
            if (lower.Contains("lg")) { value = alias.ControlHeightLG; return true; }
            value = alias.ControlHeight;
            return true;
        }

        if (lower.Contains("paddinginline") || lower.Contains("paddingx"))
        {
            if (lower.Contains("sm") || lower.Contains("xs")) { value = 10f; return true; }
            if (lower.Contains("lg")) { value = 18f; return true; }
            value = 15f;
            return true;
        }

        if (lower.Contains("padding"))
        {
            if (lower.Contains("xxs")) { value = alias.PaddingXXS; return true; }
            if (lower.Contains("xs")) { value = alias.PaddingXS; return true; }
            if (lower.Contains("sm")) { value = alias.PaddingSM; return true; }
            if (lower.Contains("lg")) { value = alias.PaddingLG; return true; }
            if (lower.Contains("xl")) { value = alias.PaddingXL; return true; }
            value = alias.PaddingMD;
            return true;
        }

        if (lower.Contains("margin"))
        {
            if (lower.Contains("xxs")) { value = alias.MarginXXS; return true; }
            if (lower.Contains("xs")) { value = alias.MarginXS; return true; }
            if (lower.Contains("sm")) { value = alias.MarginSM; return true; }
            if (lower.Contains("lg")) { value = alias.MarginLG; return true; }
            value = alias.MarginMD;
            return true;
        }

        if (lower.Contains("gap"))
        {
            value = alias.PaddingXS;
            return true;
        }

        if (lower.Contains("opacity"))
        {
            value = lower.Contains("disabled") ? 0.45f : alias.OpacityLoading;
            return true;
        }

        if (lower.Contains("edgewidth") || lower.Contains("hairline") || lower.Contains("linewidth") || lower.Contains("borderwidth"))
        {
            value = alias.LineWidth;
            return true;
        }

        if (lower.Contains("touchtarget"))
        {
            value = 44f;
            return true;
        }

        if (lower.Contains("size") || lower.Contains("width"))
        {
            if (lower.Contains("sm")) { value = alias.SizeSM; return true; }
            if (lower.Contains("lg")) { value = alias.SizeLG; return true; }
            value = alias.SizeMD;
            return true;
        }

        value = 0f;
        return false;
    }

    private static bool TrySemanticFallbackColor(string name, in AliasToken alias, out ColorRgba color)
    {
        var lower = name.ToLowerInvariant();

        if (lower.Contains("white") || lower.Contains("primarycolor") || lower.Contains("dangercolor") ||
            lower.Contains("accentforeground") || lower.Contains("solidtext"))
        {
            color = alias.ColorWhite;
            return true;
        }

        if (lower.Contains("transparent"))
        {
            color = new ColorRgba(0, 0, 0, 0);
            return true;
        }

        if (lower.Contains("danger") || lower.Contains("error"))
        {
            if (lower.Contains("hover")) { color = alias.ColorErrorHover; return true; }
            if (lower.Contains("active")) { color = alias.ColorErrorActive; return true; }
            if (lower.Contains("border")) { color = alias.ColorErrorBorder; return true; }
            color = alias.ColorError;
            return true;
        }

        if (lower.Contains("success"))
        {
            if (lower.Contains("hover")) { color = alias.ColorSuccessHover; return true; }
            if (lower.Contains("border")) { color = alias.ColorSuccessBorder; return true; }
            color = alias.ColorSuccess;
            return true;
        }

        if (lower.Contains("warning"))
        {
            if (lower.Contains("hover")) { color = alias.ColorWarningHover; return true; }
            if (lower.Contains("border")) { color = alias.ColorWarningBorder; return true; }
            color = alias.ColorWarning;
            return true;
        }

        if (lower.Contains("primary") || lower.Contains("accent") || lower.Contains("link"))
        {
            if (lower.Contains("hover")) { color = alias.ColorPrimaryHover; return true; }
            if (lower.Contains("active")) { color = alias.ColorPrimaryActive; return true; }
            if (lower.Contains("subtle") || lower.Contains("soft")) { color = alias.ColorPrimaryBg; return true; }
            color = alias.ColorPrimary;
            return true;
        }

        if (lower.Contains("border") || lower.Contains("divider") || lower.Contains("split") || lower.Contains("outline"))
        {
            if (lower.Contains("hover")) { color = alias.ColorPrimaryHover; return true; }
            if (lower.Contains("secondary")) { color = alias.ColorBorderSecondary; return true; }
            color = alias.ColorBorder;
            return true;
        }

        if (lower.Contains("bg") || lower.Contains("background") || lower.Contains("surface") || lower.Contains("fill"))
        {
            if (lower.Contains("disabled")) { color = alias.ColorBgContainerDisabled; return true; }
            if (lower.Contains("hover")) { color = alias.ColorFillTertiary; return true; }
            if (lower.Contains("active")) { color = alias.ColorFillSecondary; return true; }
            if (lower.Contains("secondary")) { color = alias.ColorFillQuaternary; return true; }
            if (lower.Contains("elevated")) { color = alias.ColorBgElevated; return true; }
            if (lower.Contains("layout")) { color = alias.ColorBgLayout; return true; }
            color = alias.ColorBgContainer;
            return true;
        }

        if (lower.Contains("text") || lower.Contains("color") || lower.Contains("foreground") || lower.Contains("heading"))
        {
            if (lower.Contains("disabled")) { color = alias.ColorTextDisabled; return true; }
            if (lower.Contains("secondary") || lower.Contains("muted")) { color = alias.ColorTextSecondary; return true; }
            if (lower.Contains("tertiary") || lower.Contains("placeholder")) { color = alias.ColorTextTertiary; return true; }
            color = alias.ColorText;
            return true;
        }

        color = default;
        return false;
    }
}
