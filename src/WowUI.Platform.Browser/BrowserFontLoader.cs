using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Browser;

/// <summary>
/// Delegate registering raw TTF/OTF/TTC font bytes under a family alias without coupling <see cref="BrowserFontLoader"/>
/// to a specific rendering engine package.
/// </summary>
public delegate bool CustomFontBytesRegistrar(
    string familyAlias,
    ReadOnlySpan<byte> fontBytes,
    int weight,
    TextFontStyle style,
    FontScriptCoverage coverage);

/// <summary>
/// Loads web font bytes (via direct byte buffers or async browser <c>fetch()</c>) into the active
/// <see cref="IRenderBackend"/> (or a custom font registrar) and automatically invalidates text caches.
/// </summary>
public sealed class BrowserFontLoader
{
    private readonly IBrowserJsHost _jsHost;
    private readonly HashSet<string> _loadedUrls = new(StringComparer.OrdinalIgnoreCase);
    private IRenderBackend? _backend;
    private CustomFontBytesRegistrar? _customRegistrar;
    private Action? _customInvalidate;

    /// <summary>Creates a browser font loader bound to <paramref name="jsHost"/> and optional initial <see cref="IRenderBackend"/>.</summary>
    public BrowserFontLoader(IBrowserJsHost jsHost, IRenderBackend? backend = null)
    {
        ArgumentNullException.ThrowIfNull(jsHost);
        _jsHost = jsHost;
        if (backend is not null)
        {
            AttachBackend(backend);
        }
    }

    /// <summary>Raised whenever a web font is successfully registered.</summary>
    public event Action<string>? FontLoaded;

    /// <summary>Number of unique font URLs successfully fetched and loaded.</summary>
    public int LoadedUrlCount => _loadedUrls.Count;

    /// <summary>Binds this loader to <paramref name="backend"/> so registered fonts call <see cref="IRenderBackend.RegisterFontBytes"/> and <see cref="IRenderBackend.InvalidateTextCaches"/>.</summary>
    public void AttachBackend(IRenderBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _customRegistrar = null;
        _customInvalidate = null;
    }

    /// <summary>Binds this loader directly to a custom standalone font registrar delegate.</summary>
    public void AttachFontRegistrar(CustomFontBytesRegistrar registrar, Action? invalidateCaches = null)
    {
        ArgumentNullException.ThrowIfNull(registrar);
        _customRegistrar = registrar;
        _customInvalidate = invalidateCaches;
    }

    /// <summary>
    /// Registers raw web font bytes (TTF/OTF/TTC) under <paramref name="familyAlias"/> into the attached
    /// <see cref="IRenderBackend"/> and invalidates cached text metrics and shaped paragraphs.
    /// </summary>
    public bool RegisterFontBytes(
        string familyAlias,
        ReadOnlySpan<byte> fontBytes,
        int weight = 400,
        TextFontStyle style = TextFontStyle.Normal,
        FontScriptCoverage coverage = FontScriptCoverage.All)
    {
        if (string.IsNullOrWhiteSpace(familyAlias))
        {
            throw new ArgumentException("Font family alias cannot be empty.", nameof(familyAlias));
        }

        if (fontBytes.IsEmpty)
        {
            return false;
        }

        bool loaded;
        if (_customRegistrar is not null)
        {
            loaded = _customRegistrar(familyAlias, fontBytes, weight, style, coverage);
        }
        else if (_backend is not null)
        {
            loaded = _backend.RegisterFontBytes(familyAlias, fontBytes, weight, style, coverage);
        }
        else
        {
            return false;
        }

        if (loaded)
        {
            _customInvalidate?.Invoke();
            _backend?.InvalidateTextCaches();
            FontLoaded?.Invoke(familyAlias);
        }
        return loaded;
    }

    /// <summary>
    /// Fetches web font bytes asynchronously from <paramref name="url"/> via <see cref="IBrowserJsHost.FetchFontBytesAsync"/>
    /// and registers them into the attached backend under <paramref name="familyAlias"/>.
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
        {
            throw new ArgumentException("Font family alias cannot be empty.", nameof(familyAlias));
        }
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("Font URL cannot be empty.", nameof(url));
        }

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
