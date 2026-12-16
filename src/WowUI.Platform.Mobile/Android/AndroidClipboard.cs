using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Platform adapter bridging <see cref="AndroidClipboard"/> to Android <c>ClipboardManager</c>
/// (<c>ClipData.newPlainText</c> / <c>getPrimaryClip</c>).
/// </summary>
public interface IAndroidClipboardAdapter
{
    bool TryGetPrimaryPlainText(out string text);
    bool SetPrimaryPlainText(string text);
    bool ClearPrimaryClip();
}

/// <summary>
/// Android <c>ClipboardManager</c> implementation of <see cref="IClipboard"/>.
/// Delegates to a live Android adapter when running on Android, and falls back to an isolated in-memory
/// buffer on headless/non-Android hosts for deterministic testing.
/// </summary>
public sealed class AndroidClipboard : IClipboard
{
    private readonly IAndroidClipboardAdapter? _adapter;
    private readonly InMemoryClipboard _fallback = new();

    public AndroidClipboard(IAndroidClipboardAdapter? adapter = null)
    {
        _adapter = adapter;
    }

    /// <summary>True when a native Android <c>ClipboardManager</c> adapter is active.</summary>
    public bool UsesNativeAdapter => _adapter is not null && OperatingSystem.IsAndroid();

    /// <inheritdoc />
    public bool TryGetText(out string text)
    {
        if (_adapter is not null)
        {
            return _adapter.TryGetPrimaryPlainText(out text);
        }

        return _fallback.TryGetText(out text);
    }

    /// <inheritdoc />
    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_adapter is not null)
        {
            return _adapter.SetPrimaryPlainText(text);
        }

        return _fallback.SetText(text);
    }

    /// <inheritdoc />
    public bool Clear()
    {
        if (_adapter is not null)
        {
            return _adapter.ClearPrimaryClip();
        }

        return _fallback.Clear();
    }
}
