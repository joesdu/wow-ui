using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Resolves preview theme presets (<c>light</c>, <c>dark</c>, <c>compact</c>, <c>dark-compact</c>)
/// and optional hex primary color overrides into <see cref="ThemeConfig"/> and <see cref="ResolvedTheme"/>.
/// </summary>
internal static class PreviewThemeHelper
{
    public static string NormalizeThemeName(string? theme)
    {
        if (string.IsNullOrWhiteSpace(theme))
        {
            return "light";
        }

        return theme.Trim().ToLowerInvariant() switch
        {
            "dark" => "dark",
            "compact" => "compact",
            "dark-compact" or "darkcompact" or "compact-dark" => "dark-compact",
            _ => "light"
        };
    }

    public static ThemeConfig BuildThemeConfig(string? themeName, string? primaryColorHex)
    {
        var normalized = NormalizeThemeName(themeName);
        IReadOnlyList<IThemeAlgorithm> algorithms = normalized switch
        {
            "dark" => [ThemeAlgorithm.Dark],
            "compact" => [ThemeAlgorithm.Default, ThemeAlgorithm.Compact],
            "dark-compact" => [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            _ => [ThemeAlgorithm.Default]
        };

        var patch = default(SeedTokenPatch);
        if (!string.IsNullOrWhiteSpace(primaryColorHex) && ColorRgba.TryParse(primaryColorHex.Trim(), out var parsed))
        {
            patch.ColorPrimary = parsed;
        }

        return new ThemeConfig
        {
            Algorithms = algorithms,
            Token = patch
        };
    }

    public static ResolvedTheme ResolveTheme(string? themeName, string? primaryColorHex)
        => ThemeEngine.Resolve(BuildThemeConfig(themeName, primaryColorHex));

    public static bool IsDarkTheme(string? themeName)
    {
        var normalized = NormalizeThemeName(themeName);
        return string.Equals(normalized, "dark", StringComparison.Ordinal)
            || string.Equals(normalized, "dark-compact", StringComparison.Ordinal);
    }

    public static bool IsCompactTheme(string? themeName)
    {
        var normalized = NormalizeThemeName(themeName);
        return string.Equals(normalized, "compact", StringComparison.Ordinal)
            || string.Equals(normalized, "dark-compact", StringComparison.Ordinal);
    }
}
