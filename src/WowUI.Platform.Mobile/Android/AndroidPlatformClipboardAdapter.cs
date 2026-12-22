#if ANDROID
using Android.Content;
using Android.Util;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IAndroidClipboardAdapter"/> backed by <see cref="ClipboardManager"/>
/// (<see cref="ClipData.NewPlainText(string, string)"/>, <see cref="ClipboardManager.PrimaryClip"/>, and
/// API 28+ <see cref="ClipboardManager.ClearPrimaryClip"/> with API 24–27 fallback).
/// </summary>
/// <param name="context">Android <see cref="Context"/> used to resolve <see cref="ClipboardManager"/> and coerce clip text.</param>
public sealed class AndroidPlatformClipboardAdapter(Context context) : IAndroidClipboardAdapter
{
    private const string LogTag = "WowUI.Clipboard";

    private readonly Context _context = (context ?? throw new ArgumentNullException(nameof(context))).ApplicationContext ?? context;
    private readonly ClipboardManager? _manager = context.GetSystemService(Context.ClipboardService) as ClipboardManager;

    /// <inheritdoc />
    public bool TryGetPrimaryPlainText(out string text)
    {
        text = string.Empty;
        if (_manager is null)
        {
            return false;
        }

        try
        {
            if (!_manager.HasPrimaryClip)
            {
                return false;
            }

            using var clip = _manager.PrimaryClip;
            if (clip is null || clip.ItemCount <= 0)
            {
                return false;
            }

            using var item = clip.GetItemAt(0);
            var coerced = item?.CoerceToText(_context);
            if (coerced is null)
            {
                return false;
            }

            text = coerced;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"TryGetPrimaryPlainText failed: {ex.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    public bool SetPrimaryPlainText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_manager is null)
        {
            return false;
        }

        try
        {
            using var clip = ClipData.NewPlainText("WowUI", text);
            if (clip is null)
            {
                return false;
            }

            _manager.PrimaryClip = clip;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"SetPrimaryPlainText failed: {ex.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    public bool ClearPrimaryClip()
    {
        if (_manager is null)
        {
            return false;
        }

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                _manager.ClearPrimaryClip();
                return true;
            }

            using var empty = ClipData.NewPlainText(string.Empty, string.Empty);
            if (empty is null)
            {
                return false;
            }

            _manager.PrimaryClip = empty;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"ClearPrimaryClip failed: {ex.Message}");
            return false;
        }
    }
}
#endif
