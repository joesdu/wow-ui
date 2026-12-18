using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace WowUI.Core;

/// <summary>Effective compilation and runtime execution mode selected by the host application's <c>.csproj</c>.</summary>
public enum WowCompilationMode : byte
{
    /// <summary>Standard .NET JIT execution (full dynamic code &amp; reflection support; no Native AOT / trimmer).</summary>
    Jit = 0,

    /// <summary>Self-contained trimmed JIT execution (<c>PublishTrimmed=true</c>, <c>PublishAot=false</c>).</summary>
    TrimmedJit = 1,

    /// <summary>Native AOT ahead-of-time compilation (<c>PublishAot=true</c>, zero JIT/reflection).</summary>
    Aot = 2
}

/// <summary>
/// Trimmer- and Native AOT-aware runtime capability switches populated automatically by
/// <c>WowUI.Core.targets</c> from the user's <c>&lt;WowUICompilationMode&gt;</c> / <c>&lt;PublishAot&gt;</c>
/// MSBuild properties. Under Native AOT, <see cref="IsAotCompiled"/> and <see cref="IsTrimmed"/> are
/// constant-folded by ILC so unreachable JIT-only branches are stripped with zero IL warnings.
/// </summary>
public static class WowRuntimeFeatures
{
    /// <summary>RuntimeHostConfigurationOption switch indicating Native AOT compilation.</summary>
    public const string IsAotSwitchName = "WowUI.Compilation.IsAot";

    /// <summary>RuntimeHostConfigurationOption switch indicating IL trimming is active.</summary>
    public const string IsTrimmedSwitchName = "WowUI.Compilation.IsTrimmed";

    /// <summary>
    /// True when the application is compiled with Native AOT (<c>PublishAot=true</c> or
    /// <c>WowUICompilationMode=Aot</c>). Falls back to <c>!RuntimeFeature.IsDynamicCodeCompiled</c>
    /// when MSBuild switches are not explicitly configured.
    /// </summary>
    [FeatureSwitchDefinition(IsAotSwitchName)]
    public static bool IsAotCompiled =>
        AppContext.TryGetSwitch(IsAotSwitchName, out var enabled)
            ? enabled
            : !RuntimeFeature.IsDynamicCodeCompiled;

    /// <summary>
    /// True when IL trimming is active (either <see cref="WowCompilationMode.Aot"/> or
    /// <see cref="WowCompilationMode.TrimmedJit"/>).
    /// </summary>
    [FeatureSwitchDefinition(IsTrimmedSwitchName)]
    public static bool IsTrimmed =>
        AppContext.TryGetSwitch(IsTrimmedSwitchName, out var enabled)
            ? enabled
            : IsAotCompiled;

    /// <summary>
    /// True when JIT / dynamic code generation and reflection-heavy third-party libraries are supported
    /// in the current runtime configuration (false under Native AOT).
    /// </summary>
    public static bool IsDynamicCodeSupported => !IsAotCompiled && RuntimeFeature.IsDynamicCodeSupported;

    /// <summary>Resolved effective <see cref="WowCompilationMode"/> of the running application.</summary>
    public static WowCompilationMode Mode =>
        IsAotCompiled
            ? WowCompilationMode.Aot
            : (IsTrimmed ? WowCompilationMode.TrimmedJit : WowCompilationMode.Jit);

    /// <summary>
    /// Pure helper mirroring <c>WowUI.Core.targets</c> MSBuild resolution logic:
    /// explicit <c>Aot</c> / <c>TrimmedJit</c> / <c>Jit</c> overrides take precedence, while
    /// <c>Auto</c> (default) follows standard <paramref name="publishAot"/> and <paramref name="publishTrimmed"/> flags.
    /// </summary>
    public static WowCompilationMode ResolveCompilationMode(
        string? configuredMode,
        bool publishAot,
        bool publishTrimmed)
    {
        if (!string.IsNullOrWhiteSpace(configuredMode))
        {
            var trimmed = configuredMode.Trim();
            if (trimmed.Equals("Aot", StringComparison.OrdinalIgnoreCase))
            {
                return WowCompilationMode.Aot;
            }
            if (trimmed.Equals("TrimmedJit", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Trimmed", StringComparison.OrdinalIgnoreCase))
            {
                return WowCompilationMode.TrimmedJit;
            }
            if (trimmed.Equals("Jit", StringComparison.OrdinalIgnoreCase))
            {
                return WowCompilationMode.Jit;
            }
        }

        if (publishAot) return WowCompilationMode.Aot;
        if (publishTrimmed) return WowCompilationMode.TrimmedJit;
        return WowCompilationMode.Jit;
    }
}
