using System;
using System.Collections.Generic;
using System.Text;

namespace WowUI.Compiler.Core;

/// <summary>Outcome of resolving a quoted relative <c>@import</c> path against declared project inputs.</summary>
public enum WowPathResolutionStatus
{
    /// <summary>The imported file was resolved with exact path casing inside the project root.</summary>
    Ok = 0,

    /// <summary>No declared project input matched the normalized import path.</summary>
    NotFound = 1,

    /// <summary>The import path was absolute or traversed outside the project root.</summary>
    EscapesProjectRoot = 2,

    /// <summary>A project input matched case-insensitively but differed in casing from the import path.</summary>
    CaseMismatch = 3,

    /// <summary>The import path used a remote URL or URI scheme (such as <c>http://</c>, <c>https://</c>, <c>data:</c>, or <c>file:</c>).</summary>
    RemoteOrAbsoluteUri = 4,

    /// <summary>The import path was empty or syntactically malformed.</summary>
    InvalidPath = 5
}

/// <summary>Result of resolving a quoted <c>@import</c> path without touching the filesystem.</summary>
public readonly struct WowPathResolutionResult : IEquatable<WowPathResolutionResult>
{
    /// <summary>Resolution status code.</summary>
    public WowPathResolutionStatus Status { get; }

    /// <summary>Canonical slash-normalized resolved path (empty when invalid or remote).</summary>
    public string NormalizedPath { get; }

    /// <summary>Original declared project path when matched (exact match for <see cref="WowPathResolutionStatus.Ok"/> or actual disk/input casing for <see cref="WowPathResolutionStatus.CaseMismatch"/>).</summary>
    public string? ActualPath { get; }

    /// <summary>Human-readable diagnostic message when <see cref="IsSuccess"/> is <c>false</c>.</summary>
    public string? ErrorMessage { get; }

    /// <summary>True when <see cref="Status"/> is <see cref="WowPathResolutionStatus.Ok"/>.</summary>
    public bool IsSuccess => Status == WowPathResolutionStatus.Ok;

    public WowPathResolutionResult(
        WowPathResolutionStatus status,
        string normalizedPath,
        string? actualPath = null,
        string? errorMessage = null)
    {
        Status = status;
        NormalizedPath = normalizedPath ?? string.Empty;
        ActualPath = actualPath;
        ErrorMessage = errorMessage;
    }

    public bool Equals(WowPathResolutionResult other)
        => Status == other.Status
           && string.Equals(NormalizedPath, other.NormalizedPath, StringComparison.Ordinal)
           && string.Equals(ActualPath, other.ActualPath, StringComparison.Ordinal)
           && string.Equals(ErrorMessage, other.ErrorMessage, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is WowPathResolutionResult other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = (int)Status;
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedPath);
            hash = (hash * 397) ^ (ActualPath is null ? 0 : StringComparer.Ordinal.GetHashCode(ActualPath));
            hash = (hash * 397) ^ (ErrorMessage is null ? 0 : StringComparer.Ordinal.GetHashCode(ErrorMessage));
            return hash;
        }
    }

    public static bool operator ==(WowPathResolutionResult left, WowPathResolutionResult right) => left.Equals(right);

    public static bool operator !=(WowPathResolutionResult left, WowPathResolutionResult right) => !left.Equals(right);

    public override string ToString()
        => ActualPath is null ? $"{Status}({NormalizedPath})" : $"{Status}({NormalizedPath} -> {ActualPath})";
}

/// <summary>
/// Abstraction over declared project inputs (Roslyn <c>AdditionalFiles</c>, LSP open buffers, or in-memory test workspaces)
/// used by <see cref="WowUiParser"/> to resolve external <c>.wowui</c>, <c>.css</c>, and <c>.less</c> imports without performing direct disk I/O.
/// </summary>
public interface IWowUiExternalFileResolver
{
    /// <summary>Optional project root directory path used to enforce containment boundaries.</summary>
    string? ProjectRoot { get; }

    /// <summary>Resolves <paramref name="relativeImportPath"/> relative to <paramref name="importingFilePath"/>.</summary>
    WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath);

    /// <summary>Retrieves the UTF-16 text of a previously resolved <paramref name="normalizedPath"/>.</summary>
    bool TryGetFileText(string normalizedPath, out string text);
}

/// <summary>
/// Pure, zero-I/O, <c>netstandard2.0</c>-compatible path normalization and project-input resolution helpers
/// shared by <c>WowUI.Compiler</c>, <c>WowUI.LanguageServer</c>, and <c>WowUI.HotReload</c>.
/// </summary>
public static class WowUiPathResolver
{
    /// <summary>
    /// Normalizes directory separators to <c>'/'</c>, collapses <c>'.'</c> and <c>'..'</c> segments,
    /// and preserves Windows drive prefixes (<c>G:/...</c>) or Unix leading <c>'/'</c>.
    /// </summary>
    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var replaced = path.Trim().Replace('\\', '/');
        ExtractPrefix(replaced, out var prefix, out var bodyStart);
        var stack = new List<string>(8);
        var pos = bodyStart;
        var len = replaced.Length;

        while (pos < len)
        {
            while (pos < len && replaced[pos] == '/') pos++;
            if (pos >= len) break;

            var segStart = pos;
            while (pos < len && replaced[pos] != '/') pos++;
            var seg = replaced.Substring(segStart, pos - segStart);

            if (string.Equals(seg, ".", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(seg, "..", StringComparison.Ordinal))
            {
                if (stack.Count > 0 && !string.Equals(stack[stack.Count - 1], "..", StringComparison.Ordinal))
                {
                    stack.RemoveAt(stack.Count - 1);
                }
                else if (prefix.Length == 0)
                {
                    stack.Add("..");
                }
                continue;
            }

            stack.Add(seg);
        }

        return BuildPath(prefix, stack);
    }

    /// <summary>
    /// Returns true when <paramref name="path"/> is a remote URL or URI scheme such as
    /// <c>http://</c>, <c>https://</c>, <c>data:</c>, <c>file:</c>, <c>ftp://</c>, or protocol-relative <c>//host</c>.
    /// Windows drive prefixes (single letter followed by <c>':'</c>) return <c>false</c>.
    /// </summary>
    public static bool IsRemoteOrSchemeUri(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var trimmed = path.Trim();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        var colon = trimmed.IndexOf(':');
        if (colon < 2)
        {
            return false;
        }

        if (!IsAsciiLetter(trimmed[0]))
        {
            return false;
        }

        for (var i = 1; i < colon; i++)
        {
            var c = trimmed[i];
            if (!(IsAsciiLetter(c) || (c >= '0' && c <= '9') || c == '+' || c == '-' || c == '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns true when <paramref name="path"/> starts with a root slash (<c>'/'</c> or <c>'\\'</c>)
    /// or a Windows drive letter prefix (<c>C:</c>).
    /// </summary>
    public static bool IsRootedOrAbsolutePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var trimmed = path.Trim();
        if (trimmed[0] == '/' || trimmed[0] == '\\')
        {
            return true;
        }

        return trimmed.Length >= 2 && IsAsciiLetter(trimmed[0]) && trimmed[1] == ':';
    }

    /// <summary>
    /// Combines <paramref name="relativePath"/> against the directory of <paramref name="importingFilePath"/>,
    /// normalizing separators and checking whether the result escapes the root or <paramref name="projectRoot"/>.
    /// </summary>
    public static bool TryCombineRelativePath(
        string importingFilePath,
        string relativePath,
        out string combinedNormalized,
        out bool escapedRoot,
        string? projectRoot = null)
    {
        combinedNormalized = string.Empty;
        escapedRoot = false;

        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        var trimmedRel = relativePath.Trim();
        if (ContainsInvalidPathChars(trimmedRel) || IsRemoteOrSchemeUri(trimmedRel))
        {
            return false;
        }

        if (IsRootedOrAbsolutePath(trimmedRel))
        {
            escapedRoot = true;
            return false;
        }

        var relSlash = trimmedRel.Replace('\\', '/');
        if (relSlash.EndsWith('/'))
        {
            return false;
        }

        var normImporter = NormalizePath(importingFilePath ?? string.Empty);
        ExtractPrefix(normImporter, out var prefix, out var importerBodyStart);

        var stack = new List<string>(8);
        var lastSlash = normImporter.LastIndexOf('/');
        var dirEnd = lastSlash >= importerBodyStart ? lastSlash : importerBodyStart;
        if (dirEnd > importerBodyStart)
        {
            var pos = importerBodyStart;
            while (pos < dirEnd)
            {
                while (pos < dirEnd && normImporter[pos] == '/') pos++;
                if (pos >= dirEnd) break;
                var segStart = pos;
                while (pos < dirEnd && normImporter[pos] != '/') pos++;
                stack.Add(normImporter.Substring(segStart, pos - segStart));
            }
        }

        var rPos = 0;
        var rLen = relSlash.Length;
        while (rPos < rLen)
        {
            while (rPos < rLen && relSlash[rPos] == '/') rPos++;
            if (rPos >= rLen) break;

            var segStart = rPos;
            while (rPos < rLen && relSlash[rPos] != '/') rPos++;
            var seg = relSlash.Substring(segStart, rPos - segStart);

            if (string.Equals(seg, ".", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(seg, "..", StringComparison.Ordinal))
            {
                if (stack.Count > 0 && !string.Equals(stack[stack.Count - 1], "..", StringComparison.Ordinal))
                {
                    stack.RemoveAt(stack.Count - 1);
                }
                else
                {
                    escapedRoot = true;
                    return false;
                }
                continue;
            }

            stack.Add(seg);
        }

        if (stack.Count == 0)
        {
            return false;
        }

        var combined = BuildPath(prefix, stack);

        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            var normRoot = NormalizePath(projectRoot!);
            if (normRoot.Length > 0 && !IsWithinProjectRoot(combined, normRoot))
            {
                escapedRoot = true;
                return false;
            }
        }

        combinedNormalized = combined;
        return true;
    }

    /// <summary>
    /// Resolves <paramref name="relativeImportPath"/> relative to <paramref name="importingFilePath"/>
    /// against the declared set of <paramref name="knownOriginalPaths"/> without performing any disk I/O.
    /// Enforces remote URI rejection, project-root containment, exact-case matching, and case-mismatch detection.
    /// </summary>
    public static WowPathResolutionResult ResolveAgainstKnownFiles(
        string importingFilePath,
        string relativeImportPath,
        string? projectRoot,
        IReadOnlyCollection<string> knownOriginalPaths)
    {
        if (string.IsNullOrWhiteSpace(relativeImportPath))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.InvalidPath,
                string.Empty,
                errorMessage: "Import path cannot be empty.");
        }

        var trimmed = relativeImportPath.Trim();
        if (IsRemoteOrSchemeUri(trimmed))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.RemoteOrAbsoluteUri,
                string.Empty,
                errorMessage: $"Remote or URI-scheme import '{trimmed}' is not supported. Use a project-relative file path.");
        }

        if (!TryCombineRelativePath(importingFilePath, trimmed, out var combinedNormalized, out var escapedRoot, projectRoot))
        {
            if (escapedRoot)
            {
                return new WowPathResolutionResult(
                    WowPathResolutionStatus.EscapesProjectRoot,
                    string.Empty,
                    errorMessage: $"Imported path '{trimmed}' escapes the project root or uses an absolute path.");
            }

            return new WowPathResolutionResult(
                WowPathResolutionStatus.InvalidPath,
                string.Empty,
                errorMessage: $"Invalid import path '{trimmed}'.");
        }

        var normRoot = string.IsNullOrWhiteSpace(projectRoot) ? string.Empty : NormalizePath(projectRoot!);
        string? caseMismatchOriginal = null;
        string? caseMismatchNormalized = null;

        if (knownOriginalPaths != null)
        {
            foreach (var orig in knownOriginalPaths)
            {
                if (string.IsNullOrWhiteSpace(orig)) continue;
                var normKnown = NormalizePath(orig);
                if (normKnown.Length == 0) continue;

                if (PathsMatchExactCaseIgnoringDriveLetter(combinedNormalized, normKnown))
                {
                    return new WowPathResolutionResult(
                        WowPathResolutionStatus.Ok,
                        normKnown,
                        actualPath: orig);
                }

                if (caseMismatchOriginal is null && string.Equals(combinedNormalized, normKnown, StringComparison.OrdinalIgnoreCase))
                {
                    caseMismatchOriginal = orig;
                    caseMismatchNormalized = normKnown;
                }

                // Also allow matching when known paths are project-relative while importingFilePath is rooted under projectRoot
                if (normRoot.Length > 0 && !IsRootedOrAbsolutePath(normKnown) && IsRootedOrAbsolutePath(combinedNormalized))
                {
                    var rootedKnown = CombineRootAndRelative(normRoot, normKnown);
                    if (PathsMatchExactCaseIgnoringDriveLetter(combinedNormalized, rootedKnown))
                    {
                        return new WowPathResolutionResult(
                            WowPathResolutionStatus.Ok,
                            rootedKnown,
                            actualPath: orig);
                    }

                    if (caseMismatchOriginal is null && string.Equals(combinedNormalized, rootedKnown, StringComparison.OrdinalIgnoreCase))
                    {
                        caseMismatchOriginal = orig;
                        caseMismatchNormalized = rootedKnown;
                    }
                }
            }
        }

        if (caseMismatchOriginal != null)
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.CaseMismatch,
                caseMismatchNormalized ?? combinedNormalized,
                actualPath: caseMismatchOriginal,
                errorMessage: $"Imported file path '{trimmed}' has a casing mismatch. Exact path is '{caseMismatchOriginal}'.");
        }

        return new WowPathResolutionResult(
            WowPathResolutionStatus.NotFound,
            combinedNormalized,
            errorMessage: $"Imported file '{trimmed}' was not found or is not declared in project inputs.");
    }

    private static void ExtractPrefix(string slashPath, out string prefix, out int bodyStart)
    {
        if (slashPath.StartsWith("//", StringComparison.Ordinal))
        {
            prefix = "//";
            bodyStart = 2;
            return;
        }

        if (slashPath.Length >= 2 && IsAsciiLetter(slashPath[0]) && slashPath[1] == ':')
        {
            if (slashPath.Length >= 3 && slashPath[2] == '/')
            {
                prefix = slashPath.Substring(0, 3);
                bodyStart = 3;
                return;
            }

            prefix = slashPath.Substring(0, 2);
            bodyStart = 2;
            return;
        }

        if (slashPath.Length > 0 && slashPath[0] == '/')
        {
            prefix = "/";
            bodyStart = 1;
            return;
        }

        prefix = string.Empty;
        bodyStart = 0;
    }

    private static string BuildPath(string prefix, List<string> segments)
    {
        if (segments.Count == 0)
        {
            return prefix;
        }

        var sb = new StringBuilder(prefix.Length + segments.Count * 12);
        sb.Append(prefix);
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0) sb.Append('/');
            sb.Append(segments[i]);
        }
        return sb.ToString();
    }

    private static bool IsWithinProjectRoot(string normalizedPath, string normalizedRoot)
    {
        var rootTrimmed = TrimTrailingSlash(normalizedRoot);
        if (string.Equals(rootTrimmed, "/", StringComparison.Ordinal))
        {
            return normalizedPath.StartsWith('/');
        }

        if (rootTrimmed.Length == 3 && IsAsciiLetter(rootTrimmed[0]) && rootTrimmed[1] == ':' && rootTrimmed[2] == '/')
        {
            return normalizedPath.StartsWith(rootTrimmed, StringComparison.OrdinalIgnoreCase);
        }

        if (normalizedPath.Length <= rootTrimmed.Length)
        {
            return false;
        }

        return normalizedPath.StartsWith(rootTrimmed, StringComparison.OrdinalIgnoreCase)
               && normalizedPath[rootTrimmed.Length] == '/';
    }

    private static string CombineRootAndRelative(string normalizedRoot, string normalizedRelative)
    {
        var root = TrimTrailingSlash(normalizedRoot);
        if (root.EndsWith('/'))
        {
            return root + normalizedRelative;
        }
        return root + "/" + normalizedRelative;
    }

    private static string TrimTrailingSlash(string path)
    {
        if (path.Length <= 1) return path;
        if (path.Length == 3 && IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '/') return path;
        var end = path.Length;
        while (end > 1 && path[end - 1] == '/')
        {
            if (end == 3 && IsAsciiLetter(path[0]) && path[1] == ':') break;
            end--;
        }
        return end == path.Length ? path : path.Substring(0, end);
    }

    private static bool PathsMatchExactCaseIgnoringDriveLetter(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return true;
        }

        if (left.Length == right.Length &&
            left.Length >= 2 &&
            IsAsciiLetter(left[0]) && left[1] == ':' &&
            IsAsciiLetter(right[0]) && right[1] == ':' &&
            char.ToUpperInvariant(left[0]) == char.ToUpperInvariant(right[0]))
        {
            return string.Compare(left, 1, right, 1, left.Length - 1, StringComparison.Ordinal) == 0;
        }

        return false;
    }

    private static bool ContainsInvalidPathChars(string path)
    {
        for (var i = 0; i < path.Length; i++)
        {
            var c = path[i];
            if (c == '\0' || c == '\r' || c == '\n' || c == '"' || c == '<' || c == '>' || c == '|')
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsAsciiLetter(char c)
        => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
}
