using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Browser;

/// <summary>
/// Browser <see cref="IClipboard"/> delegating to <see cref="IBrowserJsHost"/> (<c>navigator.clipboard</c>)
/// with a synchronous shadow buffer so keyboard shortcuts and unit tests remain deterministic.
/// </summary>
public sealed class BrowserClipboard : IClipboard
{
    private readonly IBrowserJsHost _jsHost;
    private string? _shadowText;

    /// <summary>Creates a browser clipboard bridge bound to <paramref name="jsHost"/>.</summary>
    public BrowserClipboard(IBrowserJsHost jsHost)
    {
        ArgumentNullException.ThrowIfNull(jsHost);
        _jsHost = jsHost;
    }

    /// <inheritdoc />
    public bool TryGetText(out string text)
    {
        if (_jsHost.TryReadClipboardText(out var hostText))
        {
            _shadowText = hostText;
            text = hostText;
            return true;
        }

        if (_shadowText is not null)
        {
            text = _shadowText;
            return true;
        }

        text = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _shadowText = text;
        return _jsHost.WriteClipboardText(text);
    }

    /// <inheritdoc />
    public bool Clear()
    {
        _shadowText = null;
        return _jsHost.ClearClipboard();
    }

    /// <inheritdoc />
    public async ValueTask<string?> GetTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hostText = await _jsHost.ReadClipboardTextAsync(cancellationToken).ConfigureAwait(false);
        if (hostText is not null)
        {
            _shadowText = hostText;
            return hostText;
        }
        return _shadowText;
    }

    /// <inheritdoc />
    public async ValueTask<bool> SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        _shadowText = text;
        return await _jsHost.WriteClipboardTextAsync(text, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<bool> ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _shadowText = null;
        return _jsHost.WriteClipboardTextAsync(string.Empty, cancellationToken);
    }
}
