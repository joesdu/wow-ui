using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;

namespace WowUI.Platform.Browser;

/// <summary>
/// Loads web font bytes (via direct byte buffers or async browser <c>fetch()</c>) into SkiaSharp
/// (<see cref="SkiaFontManager"/>) and automatically invalidates <see cref="SkiaWasmRenderBackend"/> text caches.
/// </summary>
public sealed class BrowserFontLoader
{
    private readonly IBrowserJsHost _jsHost;
    private readonly HashSet<string> _loadedUrls = new(StringComparer.OrdinalIgnoreCase);
    private SkiaFontManager? _fontManager;
    private SkiaWasmRenderBackend? _backend;

    /// <summary>Creates a browser font loader bound to <paramref name="jsHost"/> and optional initial Skia backend.</summary>
    public BrowserFontLoader(IBrowserJsHost jsHost, SkiaWasmRenderBackend? backend = null)
    {
        ArgumentNullException.ThrowIfNull(jsHost);
        _jsHost = jsHost;
        if (backend is not null)
        {
            AttachBackend(backend);
        }
    }

    /// <summary>Raised whenever a web font is successfully registered into SkiaSharp.</summary>
    public event Action<string>? FontLoaded;

    /// <summary>Number of unique font URLs successfully fetched and loaded.</summary>
    public int LoadedUrlCount => _loadedUrls.Count;

    /// <summary>Binds this loader to <paramref name="backend"/> so registered fonts update its <see cref="SkiaFontManager"/> and invalidate text caches.</summary>
    public void AttachBackend(SkiaWasmRenderBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _fontManager = backend.FontManager;
    }

    /// <summary>Binds this loader directly to a standalone <see cref="SkiaFontManager"/>.</summary>
    public void AttachFontManager(SkiaFontManager fontManager)
    {
        ArgumentNullException.ThrowIfNull(fontManager);
        _fontManager = fontManager;
    }

    /// <summary>
    /// Registers raw web font bytes (TTF/OTF/TTC) under <paramref name="familyAlias"/> via <see cref="SkiaFontManager.RegisterFontBytes"/>
    /// and invalidates cached text metrics/paragraphs on the attached <see cref="SkiaWasmRenderBackend"/>.
    /// </summary>
    public bool RegisterFontBytes(
        string familyAlias,
        ReadOnlySpan<byte> fontBytes,
        int weight = 400,
        TextFontStyle style = TextFontStyle.Normal,
        FontScriptCoverage coverage = FontScriptCoverage.All)
    {
        if (string.IsNullOrWhiteSpace(familyAlias))
            throw new ArgumentException("Font family alias cannot be empty.", nameof(familyAlias));
        if (_fontManager is null || fontBytes.IsEmpty)
        {
            return false;
        }

        var loaded = _fontManager.RegisterFontBytes(familyAlias, fontBytes, weight, style, coverage);
        if (loaded)
        {
            _backend?.InvalidateTextCaches();
            FontLoaded?.Invoke(familyAlias);
        }
        return loaded;
    }

    /// <summary>
    /// Fetches web font bytes asynchronously from <paramref name="url"/> via <see cref="IBrowserJsHost.FetchFontBytesAsync"/>
    /// and registers them into SkiaSharp under <paramref name="familyAlias"/>.
    /// </summary>
    public async Task<bool> LoadFontFromUrlAsync(
        string familyAlias,
        string url,
        int weight = 400,
        TextFontStyle style = TextFontStyle.Normal,
        FontScriptCoverage coverage = FontScriptCoverage.All,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(familyAlias))
            throw new ArgumentException("Font family alias cannot be empty.", nameof(familyAlias));
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("Font URL cannot be empty.", nameof(url));

        if (_loadedUrls.Contains(url))
        {
            return true;
        }

        var bytes = await _jsHost.FetchFontBytesAsync(url, cancellationToken).ConfigureAwait(false);
        if (bytes is null || bytes.Length == 0)
        {
            return false;
        }

        var ok = RegisterFontBytes(familyAlias, bytes, weight, style, coverage);
        if (ok)
        {
            _loadedUrls.Add(url);
        }
        return ok;
    }
}
