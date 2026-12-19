using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Component that can (re)apply a resolved theme to its own mounted subtree.
/// </summary>
/// <remarks>
/// Implemented by every <c>.wowui</c> component compiled without <c>@inherits</c>, so application hosts can theme an
/// arbitrary root component without knowing its concrete type or relying on reflection.
/// </remarks>
public interface IThemeableComponent
{
    /// <summary>Applies <paramref name="theme"/> using <paramref name="cache"/> to this component's mounted subtree.</summary>
    void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache);
}
