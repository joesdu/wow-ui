using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Browser;

/// <summary>
/// WebAssembly browser implementation of <see cref="IFileDialogService"/> backed by HTML
/// <c>&lt;input type="file"&gt;</c> (with <c>webkitdirectory</c> for folder selection) and
/// <c>&lt;a download&gt;</c> save triggers via <see cref="IBrowserJsHost"/>.
/// </summary>
public sealed class BrowserFileDialogService : IFileDialogService
{
    private readonly IBrowserJsHost _jsHost;

    /// <summary>Creates a browser file dialog service backed by <paramref name="jsHost"/>.</summary>
    public BrowserFileDialogService(IBrowserJsHost jsHost)
    {
        ArgumentNullException.ThrowIfNull(jsHost);
        _jsHost = jsHost;
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var opts = options ?? new OpenFileDialogOptions();
        var accept = BuildAcceptAttribute(opts.Filters);
        return _jsHost.OpenFilePickerAsync(accept, opts.AllowMultiple, selectDirectory: false, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var opts = options ?? new SaveFileDialogOptions();
        var fileName = ResolveSuggestedFileName(opts.SuggestedFileName, opts.DefaultExtension);
        if (!_jsHost.SaveFileDownload(fileName, contentType: null, contentBytes: opts.BrowserDownloadContent))
        {
            return ValueTask.FromResult<SelectedFileInfo?>(null);
        }

        return ValueTask.FromResult<SelectedFileInfo?>(new SelectedFileInfo(fileName, fileName, opts.BrowserDownloadContent?.LongLength ?? 0, opts.BrowserDownloadContent));
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var opts = options ?? new OpenFolderDialogOptions();
        var picked = await _jsHost.OpenFilePickerAsync(string.Empty, opts.AllowMultiple, selectDirectory: true, cancellationToken)
            .ConfigureAwait(false);
        if (picked.Count == 0)
        {
            return Array.Empty<string>();
        }

        var folders = new List<string>(picked.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < picked.Count; i++)
        {
            var raw = string.IsNullOrWhiteSpace(picked[i].Path) ? picked[i].Name : picked[i].Path;
            var slash = raw.IndexOf('/');
            var folder = slash > 0 ? raw[..slash] : raw;
            if (!string.IsNullOrWhiteSpace(folder) && seen.Add(folder))
            {
                folders.Add(folder);
            }
        }
        return folders;
    }

    /// <summary>Builds a comma-separated HTML <c>accept</c> attribute string from <paramref name="filters"/>.</summary>
    public static string BuildAcceptAttribute(IReadOnlyList<FileDialogFilter>? filters)
    {
        if (filters is not { Count: > 0 })
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < filters.Count; i++)
        {
            var exts = filters[i].Extensions;
            for (var k = 0; k < exts.Count; k++)
            {
                var token = exts[k]?.Trim();
                if (string.IsNullOrEmpty(token)) continue;
                if (token is "*" or "*.*") continue;

                string normalized;
                if (token.Contains('/', StringComparison.Ordinal))
                {
                    normalized = token;
                }
                else
                {
                    var clean = token.TrimStart('*', '.');
                    if (string.IsNullOrEmpty(clean)) continue;
                    normalized = "." + clean;
                }

                if (seen.Add(normalized))
                {
                    if (sb.Length > 0) sb.Append(',');
                    sb.Append(normalized);
                }
            }
        }
        return sb.ToString();
    }

    /// <summary>Resolves the download filename using <paramref name="suggestedFileName"/> and optional <paramref name="defaultExtension"/>.</summary>
    public static string ResolveSuggestedFileName(string? suggestedFileName, string? defaultExtension)
    {
        var name = string.IsNullOrWhiteSpace(suggestedFileName) ? "download" : suggestedFileName.Trim();
        var ext = defaultExtension?.Trim().TrimStart('*', '.');
        if (!string.IsNullOrEmpty(ext) && !name.Contains('.', StringComparison.Ordinal))
        {
            return $"{name}.{ext}";
        }
        return name;
    }
}
