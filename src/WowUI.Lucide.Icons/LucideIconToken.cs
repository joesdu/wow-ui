using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Lucide.Icons;

/// <summary>
/// Component-level Design Token for Lucide vector icons (<see cref="LucideIconBase"/> and generated icon classes).
/// Annotated with <see cref="DesignTokenAttribute"/> so <c>WowUI.Compiler</c> generates a zero-reflection,
/// Native AOT compatible <c>LucideIconTokenPatch</c> partial override struct at compile time.
/// </summary>
[DesignToken]
public readonly record struct LucideIconToken(
    AliasToken Alias,
    float Size,
    float StrokeWidth,
    bool AbsoluteStrokeWidth) : IComponentToken<LucideIconToken>
{
    static LucideIconToken IComponentToken<LucideIconToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>
    /// Derives canonical Lucide icon defaults (<c>Size = 24</c>, <c>StrokeWidth = 2</c>,
    /// <c>AbsoluteStrokeWidth = false</c>) from <paramref name="alias"/> and applies optional <paramref name="patch"/> overrides.
    /// </summary>
    public static LucideIconToken FromAlias(in AliasToken alias, in LucideIconTokenPatch patch = default)
    {
        var defaults = new LucideIconToken(
            Alias: alias,
            Size: LucideIconData.ViewBoxSize,
            StrokeWidth: LucideIconData.DefaultStrokeWidth,
            AbsoluteStrokeWidth: false);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

// LucideIconTokenPatch is auto-generated at compile time by DesignTokenSourceGenerator from [DesignToken] LucideIconToken.

/// <summary>
/// Thread-safe process-wide fallback defaults applied to Lucide icons when neither component properties,
/// per-component <see cref="LucideIconTokenPatch"/>, nor <see cref="LucideIconConfig"/> / theme tokens override them.
/// </summary>
public static class LucideIconDefaults
{
    /// <summary>Bundled upstream Lucide Icons release version.</summary>
    public const string LucideVersion = "1.94.0";

    private static float s_size = LucideIconData.ViewBoxSize;
    private static float s_strokeWidth = LucideIconData.DefaultStrokeWidth;
    private static bool s_absoluteStrokeWidth;
    private static byte s_strokeCap = (byte)VectorStrokeCap.Round;
    private static byte s_strokeJoin = (byte)VectorStrokeJoin.Round;

    /// <summary>Global default icon bounding size in logical pixels (default <c>24</c>).</summary>
    public static float Size
    {
        get => Volatile.Read(ref s_size);
        set => Volatile.Write(ref s_size, float.IsFinite(value) && value >= 0f ? value : LucideIconData.ViewBoxSize);
    }

    /// <summary>Global default SVG stroke width in 24x24 viewBox units (default <c>2</c>).</summary>
    public static float StrokeWidth
    {
        get => Volatile.Read(ref s_strokeWidth);
        set => Volatile.Write(ref s_strokeWidth, float.IsFinite(value) && value >= 0f ? value : LucideIconData.DefaultStrokeWidth);
    }

    /// <summary>
    /// Global default for absolute stroke width scaling (default <see langword="false"/>).
    /// When <see langword="true"/>, stroke thickness stays visually constant regardless of rendered icon size.
    /// </summary>
    public static bool AbsoluteStrokeWidth
    {
        get => Volatile.Read(ref s_absoluteStrokeWidth);
        set => Volatile.Write(ref s_absoluteStrokeWidth, value);
    }

    /// <summary>Global default SVG stroke line cap (default <see cref="VectorStrokeCap.Round"/>).</summary>
    public static VectorStrokeCap StrokeCap
    {
        get => (VectorStrokeCap)Volatile.Read(ref s_strokeCap);
        set => Volatile.Write(ref s_strokeCap, (byte)value);
    }

    /// <summary>Global default SVG stroke line join (default <see cref="VectorStrokeJoin.Round"/>).</summary>
    public static VectorStrokeJoin StrokeJoin
    {
        get => (VectorStrokeJoin)Volatile.Read(ref s_strokeJoin);
        set => Volatile.Write(ref s_strokeJoin, (byte)value);
    }

    /// <summary>Restores all global defaults to canonical Lucide values (<c>24</c>, <c>2</c>, <c>false</c>, <c>Round</c>/<c>Round</c>).</summary>
    public static void Reset()
    {
        Volatile.Write(ref s_size, LucideIconData.ViewBoxSize);
        Volatile.Write(ref s_strokeWidth, LucideIconData.DefaultStrokeWidth);
        Volatile.Write(ref s_absoluteStrokeWidth, false);
        Volatile.Write(ref s_strokeCap, (byte)VectorStrokeCap.Round);
        Volatile.Write(ref s_strokeJoin, (byte)VectorStrokeJoin.Round);
    }
}

/// <summary>
/// Lightweight reactive theme and <see cref="LucideIconTokenPatch"/> configuration provider for Lucide icons.
/// Decoupled from <c>WowUI.AntDesign</c>, while integrating directly with Ant Design's
/// <c>ConfigProvider.Theme</c> (<see cref="IReadOnlySignal{T}"/> of <see cref="ResolvedTheme"/>)
/// or any standalone reactive theme signal.
/// </summary>
public sealed class LucideIconConfig
{
    private readonly Signal<LucideIconTokenPatch> _patch;

    /// <summary>Creates a new Lucide icon configuration with optional reactive theme signal and token patch.</summary>
    public LucideIconConfig(
        IReadOnlySignal<ResolvedTheme>? theme = null,
        LucideIconTokenPatch patch = default,
        ReactiveScheduler? scheduler = null)
    {
        Theme = theme;
        _patch = new Signal<LucideIconTokenPatch>(patch, scheduler);
    }

    /// <summary>Creates a configuration bound to <paramref name="theme"/> with an optional <see cref="LucideIconTokenPatch"/>.</summary>
    public static LucideIconConfig ForTheme(
        IReadOnlySignal<ResolvedTheme> theme,
        LucideIconTokenPatch patch = default,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return new LucideIconConfig(theme, patch, scheduler);
    }

    /// <summary>Optional reactive resolved theme signal (for example <c>configProvider.Theme</c>).</summary>
    public IReadOnlySignal<ResolvedTheme>? Theme { get; }

    /// <summary>Reactive <see cref="LucideIconTokenPatch"/> signal observed by subscribed Lucide icon components.</summary>
    public Signal<LucideIconTokenPatch> Patch => _patch;

    /// <summary>Returns <see langword="true"/> when motion is enabled by <see cref="Theme"/> (defaults to <see langword="true"/> when unset).</summary>
    public bool IsMotionEnabled => Theme is null || Theme.Value.Alias.Map.Seed.Motion;

    /// <summary>Replaces the active <see cref="LucideIconTokenPatch"/> and notifies subscribed icon components.</summary>
    public void UpdatePatch(LucideIconTokenPatch patch) => _patch.Value = patch;

    /// <summary>Resolves the effective <see cref="LucideIconToken"/> for the current <see cref="Theme"/> and <see cref="Patch"/>.</summary>
    public LucideIconToken ResolveToken()
    {
        var alias = Theme is not null
            ? Theme.Value.Alias
            : ThemeEngine.Resolve().Alias;
        var patch = _patch.Value;
        return LucideIconToken.FromAlias(in alias, in patch);
    }
}
