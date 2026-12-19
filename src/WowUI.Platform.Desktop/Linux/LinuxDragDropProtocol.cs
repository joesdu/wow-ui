using System.Text;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>
/// Pure C# Wayland <c>wl_data_device</c> (v1..v3) and X11 <c>XDND</c> (v5) protocol helpers
/// (unit-testable headless on Windows, macOS, and Linux).
/// </summary>
public static class LinuxDragDropProtocol
{
    // Wayland wl_data_device_manager / wl_data_device / wl_data_offer constants
    public const uint MaxSupportedWlDataDeviceManagerVersion = 3u;
    public const int WlDataDeviceListenerSlotCount = 6; // data_offer, enter, leave, motion, drop, selection
    public const int WlDataOfferListenerSlotCount = 3;  // offer, source_actions, action

    public const uint WlDataDeviceManagerGetDataDeviceOpcode = 1u;
    public const uint WlDataDeviceReleaseOpcode = 2u;
    public const uint WlDataOfferAcceptOpcode = 0u;
    public const uint WlDataOfferReceiveOpcode = 1u;
    public const uint WlDataOfferDestroyOpcode = 2u;
    public const uint WlDataOfferFinishOpcode = 3u;
    public const uint WlDataOfferSetActionsOpcode = 4u;

    // wl_data_device_manager_dnd_action bitmask
    public const uint WlDndActionNone = 0u;
    public const uint WlDndActionCopy = 1u;
    public const uint WlDndActionMove = 2u;
    public const uint WlDndActionAsk = 4u;

    // Preferred MIME types
    public const string MimeUriList = "text/uri-list";
    public const string MimeTextUtf8 = "text/plain;charset=utf-8";
    public const string MimeTextPlain = "text/plain";

    // X11 XDND protocol constants
    public const int XdndProtocolVersion = 5;

    /// <summary>Converts Wayland <c>wl_data_device_manager_dnd_action</c> flags into <see cref="DragDropEffect"/>.</summary>
    public static DragDropEffect FromWaylandDndActions(uint wlActions)
    {
        var effect = DragDropEffect.None;
        if ((wlActions & WlDndActionCopy) != 0) effect |= DragDropEffect.Copy;
        if ((wlActions & WlDndActionMove) != 0) effect |= DragDropEffect.Move;
        if ((wlActions & WlDndActionAsk) != 0 && effect == DragDropEffect.None) effect |= DragDropEffect.Copy;
        return effect;
    }

    /// <summary>Converts a <see cref="DragDropEffect"/> into Wayland <c>wl_data_device_manager_dnd_action</c> flags.</summary>
    public static uint ToWaylandDndAction(DragDropEffect effect)
    {
        if ((effect & DragDropEffect.Copy) != 0) return WlDndActionCopy;
        if ((effect & DragDropEffect.Move) != 0) return WlDndActionMove;
        if ((effect & DragDropEffect.Link) != 0) return WlDndActionCopy;
        return WlDndActionNone;
    }

    /// <summary>Selects the highest-priority supported MIME type from an offered list (prefers <c>text/uri-list</c>, then UTF-8 plain text).</summary>
    public static string? SelectPreferredMimeType(IReadOnlyList<string>? offeredMimes)
    {
        if (offeredMimes is null || offeredMimes.Count == 0) return null;

        for (var i = 0; i < offeredMimes.Count; i++)
        {
            if (string.Equals(offeredMimes[i], MimeUriList, StringComparison.OrdinalIgnoreCase))
            {
                return offeredMimes[i];
            }
        }
        for (var i = 0; i < offeredMimes.Count; i++)
        {
            if (string.Equals(offeredMimes[i], MimeTextUtf8, StringComparison.OrdinalIgnoreCase))
            {
                return offeredMimes[i];
            }
        }
        for (var i = 0; i < offeredMimes.Count; i++)
        {
            if (string.Equals(offeredMimes[i], MimeTextPlain, StringComparison.OrdinalIgnoreCase))
            {
                return offeredMimes[i];
            }
        }
        return null;
    }

    /// <summary>Decodes raw UTF-8 bytes received from a Wayland/X11 drag offer pipe into a <see cref="DragDataTransfer"/>.</summary>
    public static DragDataTransfer DecodePayload(string? mimeType, ReadOnlySpan<byte> payloadBytes, DragDropEffect allowedEffects)
    {
        if (payloadBytes.IsEmpty)
        {
            return new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowedEffects);
        }

        // Trim trailing NUL terminator if present.
        var len = payloadBytes.Length;
        while (len > 0 && payloadBytes[len - 1] == 0) len--;
        var text = Encoding.UTF8.GetString(payloadBytes[..len]);

        if (string.Equals(mimeType, MimeUriList, StringComparison.OrdinalIgnoreCase))
        {
            var files = UriListParser.ParseDroppedFiles(text);
            var dt = DragDataTransfer.CreateExternalFiles(files, allowedEffects);
            dt.SetData(DragDataTransfer.UriListFormat, text);
            return dt;
        }

        return DragDataTransfer.CreateExternalText(text, allowedEffects);
    }

    /// <summary>Unpacks X11 <c>XdndPosition</c> <c>data.l[2]</c> packed root coordinates <c>(x &lt;&lt; 16) | y</c>.</summary>
    public static (int RootX, int RootY) UnpackXdndPosition(nint packed)
    {
        var raw = unchecked((uint)packed);
        var x = unchecked((short)((raw >> 16) & 0xFFFF));
        var y = unchecked((short)(raw & 0xFFFF));
        return (x, y);
    }

    /// <summary>Packs root coordinates into X11 <c>XdndPosition</c> <c>data.l[2]</c> format.</summary>
    public static nint PackXdndPosition(int rootX, int rootY)
        => unchecked((nint)(((uint)(ushort)(short)rootX << 16) | (ushort)(short)rootY));
}
