using System.Collections.Concurrent;
using WowUI.Compiler.Core;

namespace WowUI.PreviewHost;

/// <summary>
/// Resolves external <c>.wowui</c>, <c>.css</c>, <c>.less</c>, and <c>.svg</c> imports by checking live
/// unsaved IDE text buffers first before falling back to the local filesystem.
/// </summary>
internal sealed class OverlayExternalFileResolver : IWowUiExternalFileResolver
{
    private readonly ConcurrentDictionary<string, string> _buffers = new(StringComparer.OrdinalIgnoreCase);

    public string? ProjectRoot { get; set; }

    public void SetBuffer(string filePath, string content)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        _buffers[NormalizeKey(filePath)] = content ?? string.Empty;
    }

    public void RemoveBuffer(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        _buffers.TryRemove(NormalizeKey(filePath), out _);
    }

    public bool TryGetBuffer(string filePath, out string content)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            content = string.Empty;
            return false;
        }
        return _buffers.TryGetValue(NormalizeKey(filePath), out content!);
    }

    public WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath)
    {
        if (string.IsNullOrWhiteSpace(relativeImportPath))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.InvalidPath,
                string.Empty,
                errorMessage: "Import path cannot be empty.");
        }

        var trimmed = relativeImportPath.Trim();
        if (WowUiPathResolver.IsRemoteOrSchemeUri(trimmed))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.RemoteOrAbsoluteUri,
                string.Empty,
                errorMessage: $"Remote or URI-scheme import '{trimmed}' is not supported.");
        }

        if (!WowUiPathResolver.TryCombineRelativePath(
                importingFilePath,
                trimmed,
                out var combinedNormalized,
                out var escapedRoot,
                ProjectRoot))
        {
            return new WowPathResolutionResult(
                escapedRoot ? WowPathResolutionStatus.EscapesProjectRoot : WowPathResolutionStatus.InvalidPath,
                string.Empty,
                errorMessage: escapedRoot
                    ? $"Imported path '{trimmed}' escapes the project root."
                    : $"Invalid import path '{trimmed}'.");
        }

        var key = NormalizeKey(combinedNormalized);
        if (_buffers.ContainsKey(key) || FileExistsSafe(combinedNormalized))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.Ok,
                combinedNormalized,
                actualPath: combinedNormalized);
        }

        return new WowPathResolutionResult(
            WowPathResolutionStatus.NotFound,
            combinedNormalized,
            errorMessage: $"Imported file '{trimmed}' was not found.");
    }

    public bool TryGetFileText(string normalizedPath, out string text)
    {
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            text = string.Empty;
            return false;
        }

        var key = NormalizeKey(normalizedPath);
        if (_buffers.TryGetValue(key, out var buffered))
        {
            text = buffered;
            return true;
        }

        try
        {
            var fsPath = normalizedPath.Replace('/', Path.DirectorySeparatorChar);
            if (File.Exists(fsPath))
            {
                text = File.ReadAllText(fsPath);
                return true;
            }
        }
        catch
        {
            // Ignore transient file read errors while the IDE writes atomically.
        }

        text = string.Empty;
        return false;
    }

    private static bool FileExistsSafe(string normalizedPath)
    {
        try
        {
            var fsPath = normalizedPath.Replace('/', Path.DirectorySeparatorChar);
            return File.Exists(fsPath);
        }
        catch
        {
            return false;
        }
    }

    public static string NormalizeKey(string path)
    {
        try
        {
            return WowUiPathResolver.NormalizePath(Path.GetFullPath(path));
        }
        catch
        {
            return WowUiPathResolver.NormalizePath(path);
        }
    }
}
