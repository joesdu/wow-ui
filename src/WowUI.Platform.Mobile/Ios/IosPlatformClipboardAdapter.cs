#if IOS
using Foundation;
using UIKit;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IIosClipboardAdapter"/> backed by <see cref="UIPasteboard.General"/>,
/// symmetric with <c>AndroidPlatformClipboardAdapter</c>. Clears the pasteboard safely via an empty
/// items array rather than assigning <see langword="null"/> to <see cref="UIPasteboard.String"/>.
/// </summary>
public sealed class IosPlatformClipboardAdapter : IIosClipboardAdapter
{
    /// <inheritdoc />
    public bool TryGetString(out string text)
    {
        text = string.Empty;
        try
        {
            var value = UIPasteboard.General.String;
            if (value is null)
            {
                return false;
            }

            text = value;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.WriteLine($"[WowUI.iOS] UIPasteboard.TryGetString failed: {ex.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    public bool SetString(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            UIPasteboard.General.String = text;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.WriteLine($"[WowUI.iOS] UIPasteboard.SetString failed: {ex.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    public bool Clear()
    {
        try
        {
            UIPasteboard.General.Items = [];
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.WriteLine($"[WowUI.iOS] UIPasteboard.Clear failed: {ex.Message}");
            return false;
        }
    }
}
#endif
