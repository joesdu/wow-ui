#if NETSTANDARD2_0
using System;

namespace WowUI.Compiler.Core;

/// <summary>
/// netstandard2.0 lacks the char-based <c>StartsWith</c>/<c>EndsWith</c>/<c>Contains</c> overloads and
/// <c>Contains(string, StringComparison)</c>. On net11.0 the BCL instance methods win overload resolution,
/// so these extensions are only compiled into the source-generator build and keep one code path for both targets.
/// </summary>
internal static class StringCompat
{
    public static bool StartsWith(this string s, char c) => s.Length > 0 && s[0] == c;

    public static bool EndsWith(this string s, char c) => s.Length > 0 && s[s.Length - 1] == c;

    public static bool Contains(this string s, char c) => s.IndexOf(c) >= 0;

    public static bool Contains(this string s, string value, StringComparison comparison) => s.IndexOf(value, comparison) >= 0;
}
#endif
