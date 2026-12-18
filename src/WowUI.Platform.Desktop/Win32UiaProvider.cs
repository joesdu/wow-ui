using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>Windows UI Automation navigation directions matching <c>UIAutomationCore.h</c> <c>NavigateDirection</c>.</summary>
public enum UiaNavigateDirection
{
    Parent = 0,
    NextSibling = 1,
    PreviousSibling = 2,
    FirstChild = 3,
    LastChild = 4
}

/// <summary>Windows UI Automation provider options matching <c>UIAutomationCore.h</c> <c>ProviderOptions</c>.</summary>
[Flags]
public enum UiaProviderOptions
{
    ClientSideProvider = 0x1,
    ServerSideProvider = 0x2,
    NonClientAreaProvider = 0x4,
    OverrideProvider = 0x8,
    ProviderOwnsSetFocus = 0x10,
    UseComThreading = 0x20
}

/// <summary>Windows UI Automation structure-change notification types matching <c>UIAutomationCore.h</c>.</summary>
public enum UiaStructureChangeType
{
    ChildAdded = 0,
    ChildRemoved = 1,
    ChildrenInvalidated = 2,
    ChildrenBulkAdded = 3,
    ChildrenBulkRemoved = 4,
    ChildrenReordered = 5
}

/// <summary>Blittable <c>UiaRect</c> structure (32 bytes) matching <c>UIAutomationCore.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct UiaRect(double left, double top, double width, double height)
{
    public double Left = left;
    public double Top = top;
    public double Width = width;
    public double Height = height;

    /// <summary>Right edge (<c>Left + Width</c>) in physical screen coordinates.</summary>
    public readonly double Right => Left + Width;

    /// <summary>Bottom edge (<c>Top + Height</c>) in physical screen coordinates.</summary>
    public readonly double Bottom => Top + Height;

    /// <summary>True when width and height are strictly positive.</summary>
    public readonly bool IsNonEmpty => Width > 0.0 && Height > 0.0;

    /// <summary>True when screen point <c>(x, y)</c> lies inside this rectangle.</summary>
    public readonly bool Contains(double x, double y)
        => IsNonEmpty && x >= Left && x <= Right && y >= Top && y <= Bottom;
}

/// <summary>Blittable Win32 <c>POINT</c> structure (8 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32UiaPoint
{
    public int X;
    public int Y;
}

/// <summary>Blittable Win32 <c>RECT</c> structure (16 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32UiaRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

/// <summary>
/// Native AOT-safe blittable COM <c>VARIANT</c> layout (24 bytes on 64-bit, 16 bytes on 32-bit) matching <c>oaidl.h</c>.
/// Avoids legacy built-in COM <c>Variant</c> marshaling so zero reflection or IL warnings occur under Native AOT.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct UiaVariant
{
    public const ushort VtEmpty = 0;
    public const ushort VtI4 = 3;
    public const ushort VtR8 = 5;
    public const ushort VtBstr = 8;
    public const ushort VtBool = 11;

    public ushort Vt;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public nint Data1;
    public nint Data2;

    /// <summary>Empty <c>VT_EMPTY</c> variant.</summary>
    public static UiaVariant Empty => default;

    /// <summary>Creates a <c>VT_I4</c> 32-bit integer variant.</summary>
    public static UiaVariant FromInt32(int value)
        => new() { Vt = VtI4, Data1 = unchecked((nint)(uint)value) };

    /// <summary>Creates a <c>VT_BOOL</c> variant (<c>VARIANT_TRUE = -1</c>, <c>VARIANT_FALSE = 0</c>).</summary>
    public static UiaVariant FromBool(bool value)
        => new() { Vt = VtBool, Data1 = value ? (nint)0xFFFF : 0 };

    /// <summary>Creates a <c>VT_BSTR</c> variant allocated via <c>oleaut32!SysAllocString</c> on Windows.</summary>
    public static UiaVariant FromBstr(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!OperatingSystem.IsWindows())
        {
            return Empty;
        }

        var bstr = Win32UiaNative.AllocBstr(value);
        return bstr != 0 ? new UiaVariant { Vt = VtBstr, Data1 = bstr } : Empty;
    }

    /// <summary>Attempts to decode a <c>VT_I4</c> payload.</summary>
    public readonly bool TryGetInt32(out int value)
    {
        if (Vt == VtI4)
        {
            value = unchecked((int)Data1);
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>Attempts to decode a <c>VT_BOOL</c> payload.</summary>
    public readonly bool TryGetBool(out bool value)
    {
        if (Vt == VtBool)
        {
            value = unchecked((short)(Data1 & 0xFFFF)) != 0;
            return true;
        }

        value = false;
        return false;
    }

    /// <summary>Attempts to read a <c>VT_BSTR</c> payload without freeing it.</summary>
    public readonly bool TryGetBstr(out string? value)
    {
        if (Vt == VtBstr)
        {
            value = Data1 != 0 ? Marshal.PtrToStringBSTR(Data1) : string.Empty;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>Frees any owned native <c>BSTR</c> inside <paramref name="variant"/> and resets it to <see cref="Empty"/>.</summary>
    public static void Clear(ref UiaVariant variant)
    {
        if (variant.Vt == VtBstr && variant.Data1 != 0 && OperatingSystem.IsWindows())
        {
            Win32UiaNative.FreeBstr(variant.Data1);
        }

        variant = default;
    }
}

/// <summary>Windows UI Automation identifiers, HRESULTs, and pure mapping helpers matching Windows SDK headers.</summary>
public static class Win32UiaConstants
{
    public const uint WmGetObject = 0x003Du;
    public const int UiaRootObjectId = -25;
    public const int UiaAppendRuntimeId = 3;

    public const int SOk = 0;
    public const int SFalse = 1;
    public const int EInvalidArg = unchecked((int)0x80070057);
    public const int EOutOfMemory = unchecked((int)0x8007000E);
    public const int EFail = unchecked((int)0x80004005);
    public const int RpcEChangedMode = unchecked((int)0x80010106);
    public const int RpcEWrongThread = unchecked((int)0x8001010E);

    public const int UiaEElementNotEnabled = unchecked((int)0x80040200);
    public const int UiaEElementNotAvailable = unchecked((int)0x80040201);
    public const int UiaENotSupported = unchecked((int)0x80040204);

    // Property IDs (UIAutomationClient.h)
    public const int ControlTypePropertyId = 30003;
    public const int NamePropertyId = 30005;
    public const int HasKeyboardFocusPropertyId = 30008;
    public const int IsKeyboardFocusablePropertyId = 30009;
    public const int IsEnabledPropertyId = 30010;
    public const int HelpTextPropertyId = 30013;
    public const int IsControlElementPropertyId = 30016;
    public const int IsContentElementPropertyId = 30017;
    public const int FrameworkIdPropertyId = 30024;
    public const int ValueValuePropertyId = 30045;
    public const int ToggleToggleStatePropertyId = 30086;
    public const int IsDialogPropertyId = 30174;

    // Control Type IDs (UIAutomationClient.h)
    public const int ButtonControlTypeId = 50000;
    public const int CheckBoxControlTypeId = 50002;
    public const int EditControlTypeId = 50004;
    public const int ListItemControlTypeId = 50007;
    public const int ListControlTypeId = 50008;
    public const int RadioButtonControlTypeId = 50013;
    public const int TabControlTypeId = 50018;
    public const int TabItemControlTypeId = 50019;
    public const int TextControlTypeId = 50020;
    public const int GroupControlTypeId = 50026;
    public const int WindowControlTypeId = 50032;

    // Pattern & Event IDs (UIAutomationClient.h)
    public const int InvokePatternId = 10000;
    public const int AutomationFocusChangedEventId = 20005;
    public const int InvokeInvokedEventId = 20009;

    // TreeScope flags (UIAutomationClient.h)
    public const int TreeScopeElement = 0x1;
    public const int TreeScopeChildren = 0x2;
    public const int TreeScopeDescendants = 0x4;
    public const int TreeScopeSubtree = TreeScopeElement | TreeScopeChildren | TreeScopeDescendants;

    /// <summary>Framework identifier reported via <c>UIA_FrameworkIdPropertyId</c>.</summary>
    public const string FrameworkId = "WowUI";

    /// <summary>Returns true when a <c>WM_GETOBJECT</c> <c>lParam</c> requests the UIA root provider (<c>UiaRootObjectId = -25</c>).</summary>
    public static bool IsUiaRootObjectRequest(nint lParam)
        => unchecked((int)lParam) == UiaRootObjectId;

    /// <summary>Maps a platform-neutral <see cref="SemanticsRole"/> to its Windows UI Automation control type ID.</summary>
    public static int MapControlType(SemanticsRole role) => role switch
    {
        SemanticsRole.Window => WindowControlTypeId,
        SemanticsRole.Group => GroupControlTypeId,
        SemanticsRole.Button => ButtonControlTypeId,
        SemanticsRole.Text => TextControlTypeId,
        SemanticsRole.TextBox => EditControlTypeId,
        SemanticsRole.CheckBox => CheckBoxControlTypeId,
        SemanticsRole.RadioButton => RadioButtonControlTypeId,
        SemanticsRole.Tab => TabControlTypeId,
        SemanticsRole.TabItem => TabItemControlTypeId,
        SemanticsRole.List => ListControlTypeId,
        SemanticsRole.ListItem => ListItemControlTypeId,
        SemanticsRole.Dialog => WindowControlTypeId,
        _ => GroupControlTypeId
    };

    /// <summary>Maps a platform-neutral <see cref="AccessibilityPropertyKind"/> to its UIA property identifier.</summary>
    public static int MapPropertyId(AccessibilityPropertyKind kind) => kind switch
    {
        AccessibilityPropertyKind.Name => NamePropertyId,
        AccessibilityPropertyKind.Value => ValueValuePropertyId,
        AccessibilityPropertyKind.IsEnabled => IsEnabledPropertyId,
        AccessibilityPropertyKind.HasKeyboardFocus => HasKeyboardFocusPropertyId,
        AccessibilityPropertyKind.IsChecked => ToggleToggleStatePropertyId,
        AccessibilityPropertyKind.HelpText => HelpTextPropertyId,
        _ => 0
    };
}

/// <summary>Pure coordinate transformation helpers mapping logical WowUI bounds to physical Win32 screen <see cref="UiaRect"/>.</summary>
public static class Win32UiaGeometry
{
    /// <summary>
    /// Converts a logical client-area <see cref="LayoutRect"/> into physical Win32 screen coordinates
    /// using the window client origin <c>(clientOriginScreenX, clientOriginScreenY)</c> and DPI <paramref name="scaleFactor"/>.
    /// </summary>
    public static UiaRect LogicalClientToPhysicalScreen(
        LayoutRect logicalClientRect,
        int clientOriginScreenX,
        int clientOriginScreenY,
        float scaleFactor)
    {
        var scale = MathF.Max(0.5f, scaleFactor);
        return new UiaRect(
            clientOriginScreenX + (double)logicalClientRect.X * scale,
            clientOriginScreenY + (double)logicalClientRect.Y * scale,
            Math.Max(0.0, (double)logicalClientRect.Width * scale),
            Math.Max(0.0, (double)logicalClientRect.Height * scale));
    }

    /// <summary>Converts a <see cref="LayoutRect"/> already expressed in physical screen coordinates into a <see cref="UiaRect"/>.</summary>
    public static UiaRect FromScreenLayoutRect(LayoutRect screenRect)
        => new(screenRect.X, screenRect.Y, Math.Max(0.0, screenRect.Width), Math.Max(0.0, screenRect.Height));
}

// =================================================================================================
// Source-generated COM Provider Interfaces (Zero reflection, 100% Native AOT compatible)
// =================================================================================================

[GeneratedComInterface]
[Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IRawElementProviderSimple
{
    [PreserveSig]
    int get_ProviderOptions(out UiaProviderOptions pRetVal);

    [PreserveSig]
    int GetPatternProvider(int patternId, out nint pRetVal);

    [PreserveSig]
    int GetPropertyValue(int propertyId, out UiaVariant pRetVal);

    [PreserveSig]
    int get_HostRawElementProvider(out nint pRetVal);
}

[GeneratedComInterface]
[Guid("f7063da8-8359-439c-9297-bbc5299a7d87")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IRawElementProviderFragment
{
    [PreserveSig]
    int Navigate(UiaNavigateDirection direction, out nint pRetVal);

    [PreserveSig]
    int GetRuntimeId(out nint pRetVal);

    [PreserveSig]
    int get_BoundingRectangle(out UiaRect pRetVal);

    [PreserveSig]
    int GetEmbeddedFragmentRoots(out nint pRetVal);

    [PreserveSig]
    int SetFocus();

    [PreserveSig]
    int get_FragmentRoot(out nint pRetVal);
}

[GeneratedComInterface]
[Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IRawElementProviderFragmentRoot
{
    [PreserveSig]
    int ElementProviderFromPoint(double x, double y, out nint pRetVal);

    [PreserveSig]
    int GetFocus(out nint pRetVal);
}

[GeneratedComInterface]
[Guid("54fcb24b-e18e-47a2-b4d3-eccbe77599a2")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IInvokeProvider
{
    [PreserveSig]
    int Invoke();
}

// =================================================================================================
// Source-generated COM Client Interfaces for Live Win32 UIA Verification (UIAutomationClient.h)
// =================================================================================================

[GeneratedComInterface]
[Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IUIAutomation
{
    [PreserveSig]
    int CompareElements(nint el1, nint el2, out int areSame);

    [PreserveSig]
    int CompareRuntimeIds(nint runtimeId1, nint runtimeId2, out int areSame);

    [PreserveSig]
    int GetRootElement(out nint root);

    [PreserveSig]
    int ElementFromHandle(nint hwnd, out nint element);

    [PreserveSig]
    int ElementFromPoint(Win32UiaPoint pt, out nint element);

    [PreserveSig]
    int GetFocusedElement(out nint element);

    [PreserveSig]
    int GetRootElementBuildCache(nint cacheRequest, out nint root);

    [PreserveSig]
    int ElementFromHandleBuildCache(nint hwnd, nint cacheRequest, out nint element);

    [PreserveSig]
    int ElementFromPointBuildCache(Win32UiaPoint pt, nint cacheRequest, out nint element);

    [PreserveSig]
    int GetFocusedElementBuildCache(nint cacheRequest, out nint element);

    [PreserveSig]
    int CreateTreeWalker(nint condition, out nint walker);

    [PreserveSig]
    int get_ControlViewWalker(out nint walker);

    [PreserveSig]
    int get_ContentViewWalker(out nint walker);

    [PreserveSig]
    int get_RawViewWalker(out nint walker);

    [PreserveSig]
    int get_RawViewCondition(out nint condition);

    [PreserveSig]
    int get_ControlViewCondition(out nint condition);

    [PreserveSig]
    int get_ContentViewCondition(out nint condition);

    [PreserveSig]
    int CreateCacheRequest(out nint cacheRequest);

    [PreserveSig]
    int CreateTrueCondition(out nint newCondition);
}

[GeneratedComInterface]
[Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IUIAutomationElement
{
    [PreserveSig]
    int SetFocus();

    [PreserveSig]
    int GetRuntimeId(out nint runtimeId);

    [PreserveSig]
    int FindFirst(int scope, nint condition, out nint found);

    [PreserveSig]
    int FindAll(int scope, nint condition, out nint found);

    [PreserveSig]
    int FindFirstBuildCache(int scope, nint condition, nint cacheRequest, out nint found);

    [PreserveSig]
    int FindAllBuildCache(int scope, nint condition, nint cacheRequest, out nint found);

    [PreserveSig]
    int BuildUpdatedCache(nint cacheRequest, out nint updatedElement);

    [PreserveSig]
    int GetCurrentPropertyValue(int propertyId, out UiaVariant retVal);

    [PreserveSig]
    int GetCurrentPropertyValueEx(int propertyId, int ignoreDefaultValue, out UiaVariant retVal);

    [PreserveSig]
    int GetCachedPropertyValue(int propertyId, out UiaVariant retVal);

    [PreserveSig]
    int GetCachedPropertyValueEx(int propertyId, int ignoreDefaultValue, out UiaVariant retVal);

    [PreserveSig]
    int GetCurrentPatternAs(int patternId, in Guid riid, out nint patternObject);

    [PreserveSig]
    int GetCachedPatternAs(int patternId, in Guid riid, out nint patternObject);

    [PreserveSig]
    int GetCurrentPattern(int patternId, out nint patternObject);

    [PreserveSig]
    int GetCachedPattern(int patternId, out nint patternObject);

    [PreserveSig]
    int GetCachedParent(out nint parent);

    [PreserveSig]
    int GetCachedChildren(out nint children);

    [PreserveSig]
    int get_CurrentProcessId(out int retVal);

    [PreserveSig]
    int get_CurrentControlType(out int retVal);

    [PreserveSig]
    int get_CurrentLocalizedControlType(out nint retVal);

    [PreserveSig]
    int get_CurrentName(out nint retVal);

    [PreserveSig]
    int get_CurrentAcceleratorKey(out nint retVal);

    [PreserveSig]
    int get_CurrentAccessKey(out nint retVal);

    [PreserveSig]
    int get_CurrentHasKeyboardFocus(out int retVal);

    [PreserveSig]
    int get_CurrentIsKeyboardFocusable(out int retVal);

    [PreserveSig]
    int get_CurrentIsEnabled(out int retVal);

    [PreserveSig]
    int get_CurrentAutomationId(out nint retVal);

    [PreserveSig]
    int get_CurrentClassName(out nint retVal);

    [PreserveSig]
    int get_CurrentHelpText(out nint retVal);

    [PreserveSig]
    int get_CurrentCulture(out int retVal);

    [PreserveSig]
    int get_CurrentIsControlElement(out int retVal);

    [PreserveSig]
    int get_CurrentIsContentElement(out int retVal);

    [PreserveSig]
    int get_CurrentIsPassword(out int retVal);

    [PreserveSig]
    int get_CurrentNativeWindowHandle(out nint retVal);

    [PreserveSig]
    int get_CurrentItemType(out nint retVal);

    [PreserveSig]
    int get_CurrentIsOffscreen(out int retVal);

    [PreserveSig]
    int get_CurrentOrientation(out int retVal);

    [PreserveSig]
    int get_CurrentFrameworkId(out nint retVal);

    [PreserveSig]
    int get_CurrentIsRequiredForForm(out int retVal);

    [PreserveSig]
    int get_CurrentItemStatus(out nint retVal);

    [PreserveSig]
    int get_CurrentBoundingRectangle(out Win32UiaRect retVal);
}

[GeneratedComInterface]
[Guid("14314595-b4bc-4055-95f2-58f2e42c9855")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IUIAutomationElementArray
{
    [PreserveSig]
    int get_Length(out int length);

    [PreserveSig]
    int GetElement(int index, out nint element);
}

[GeneratedComInterface]
[Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IUIAutomationInvokePattern
{
    [PreserveSig]
    int Invoke();
}

[GeneratedComInterface]
[Guid("4042c624-389c-4afc-a630-9df854a541fc")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal partial interface IUIAutomationTreeWalker
{
    [PreserveSig]
    int GetParentElement(nint element, out nint parent);

    [PreserveSig]
    int GetFirstChildElement(nint element, out nint first);

    [PreserveSig]
    int GetLastChildElement(nint element, out nint last);

    [PreserveSig]
    int GetNextSiblingElement(nint element, out nint next);

    [PreserveSig]
    int GetPreviousSiblingElement(nint element, out nint previous);
}

// =================================================================================================
// Native P/Invoke Bindings (100% [LibraryImport], zero [DllImport])
// =================================================================================================

internal static unsafe partial class Win32UiaNative
{
    public static readonly Guid IidIRawElementProviderSimple = new("d6dd68d1-86fd-4332-8666-9abedea2d24c");
    public static readonly Guid IidIRawElementProviderFragment = new("f7063da8-8359-439c-9297-bbc5299a7d87");
    public static readonly Guid IidIRawElementProviderFragmentRoot = new("620ce2a5-ab8f-40a9-86cb-de3c75599b58");
    public static readonly Guid IidIInvokeProvider = new("54fcb24b-e18e-47a2-b4d3-eccbe77599a2");

    public static readonly Guid ClsidCUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    public static readonly Guid IidIUIAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
    public static readonly Guid IidIUIAutomationInvokePattern = new("fb377fbe-8ea6-46d5-9c73-6499642d3059");

    public const uint CoinitMultithreaded = 0x0;
    public const uint ClsctxInprocServer = 0x1;

    private static readonly StrategyBasedComWrappers s_comWrappers = new();

    public static nint GetComInterfacePointer(object managedProvider, Guid iid)
    {
        var unk = s_comWrappers.GetOrCreateComInterfaceForObject(managedProvider, CreateComInterfaceFlags.None);
        try
        {
            var hr = Marshal.QueryInterface(unk, in iid, out var ifacePtr);
            return hr >= 0 ? ifacePtr : 0;
        }
        finally
        {
            _ = Marshal.Release(unk);
        }
    }

    public static T WrapComInterface<T>(nint comPtr) where T : class
        => (T)s_comWrappers.GetOrCreateObjectForComInstance(comPtr, CreateObjectFlags.UniqueInstance);

    public static void ReleaseWrapper(object? rcw)
    {
        if (rcw is ComObject comObj)
        {
            comObj.FinalRelease();
        }
    }

    public static nint AllocBstr(string value)
    {
        fixed (char* pStr = value)
        {
            return SysAllocString(pStr);
        }
    }

    public static void FreeBstr(nint bstr)
    {
        if (bstr != 0)
        {
            SysFreeString(bstr);
        }
    }

    public static string ConsumeBstr(nint bstr)
    {
        if (bstr == 0)
        {
            return string.Empty;
        }

        try
        {
            return Marshal.PtrToStringBSTR(bstr);
        }
        finally
        {
            SysFreeString(bstr);
        }
    }

    public static int CreateRuntimeIdSafeArray(NodeId nodeId, out nint safeArrayPtr)
    {
        safeArrayPtr = 0;
        if (!OperatingSystem.IsWindows())
        {
            return Win32UiaConstants.SOk;
        }

        var psa = SafeArrayCreateVector(UiaVariant.VtI4, 0, 2);
        if (psa == 0)
        {
            return Win32UiaConstants.EOutOfMemory;
        }

        void* pData = null;
        var hr = SafeArrayAccessData(psa, &pData);
        if (hr < 0 || pData == null)
        {
            _ = SafeArrayDestroy(psa);
            return hr < 0 ? hr : Win32UiaConstants.EFail;
        }

        try
        {
            var ints = (int*)pData;
            ints[0] = Win32UiaConstants.UiaAppendRuntimeId;
            ints[1] = unchecked((int)nodeId.RawValue);
        }
        finally
        {
            _ = SafeArrayUnaccessData(psa);
        }

        safeArrayPtr = psa;
        return Win32UiaConstants.SOk;
    }

    public static int[]? ReadAndDestroyIntSafeArray(nint safeArrayPtr)
    {
        if (safeArrayPtr == 0 || !OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var hrLb = SafeArrayGetLBound(safeArrayPtr, 1, out var lbound);
            var hrUb = SafeArrayGetUBound(safeArrayPtr, 1, out var ubound);
            if (hrLb < 0 || hrUb < 0 || ubound < lbound)
            {
                return [];
            }

            var len = ubound - lbound + 1;
            void* pData = null;
            if (SafeArrayAccessData(safeArrayPtr, &pData) < 0 || pData == null)
            {
                return [];
            }

            try
            {
                var result = new int[len];
                var ints = (int*)pData;
                for (var i = 0; i < len; i++)
                {
                    result[i] = ints[i];
                }
                return result;
            }
            finally
            {
                _ = SafeArrayUnaccessData(safeArrayPtr);
            }
        }
        finally
        {
            _ = SafeArrayDestroy(safeArrayPtr);
        }
    }

    public static string? ReadWindowTitle(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
        {
            return null;
        }

        var len = GetWindowTextLengthW(hwnd);
        if (len <= 0 || len > 4096)
        {
            return null;
        }

        var buffer = new char[len + 1];
        fixed (char* pBuf = buffer)
        {
            var written = GetWindowTextW(hwnd, pBuf, buffer.Length);
            return written > 0 ? new string(buffer, 0, written) : null;
        }
    }

    public static bool TryGetClientOriginAndSize(nint hwnd, out int originX, out int originY, out int width, out int height)
    {
        originX = 0;
        originY = 0;
        width = 0;
        height = 0;
        if (!OperatingSystem.IsWindows() || hwnd == 0)
        {
            return false;
        }

        var pt = new Win32UiaPoint { X = 0, Y = 0 };
        if (ClientToScreen(hwnd, &pt) == 0)
        {
            return false;
        }

        originX = pt.X;
        originY = pt.Y;

        Win32UiaRect client;
        if (GetClientRect(hwnd, &client) != 0)
        {
            width = Math.Max(0, client.Right - client.Left);
            height = Math.Max(0, client.Bottom - client.Top);
        }

        return true;
    }

    [LibraryImport("uiautomationcore.dll")]
    public static partial nint UiaReturnRawElementProvider(nint hwnd, nuint wParam, nint lParam, nint el);

    [LibraryImport("uiautomationcore.dll")]
    public static partial int UiaHostProviderFromHwnd(nint hwnd, out nint ppProvider);

    [LibraryImport("uiautomationcore.dll")]
    public static partial int UiaRaiseAutomationEvent(nint pProvider, int id);

    [LibraryImport("uiautomationcore.dll")]
    public static partial int UiaRaiseAutomationPropertyChangedEvent(nint pProvider, int propertyId, UiaVariant oldValue, UiaVariant newValue);

    [LibraryImport("uiautomationcore.dll")]
    public static partial int UiaRaiseStructureChangedEvent(nint pProvider, UiaStructureChangeType structureChangeType, int* pRuntimeId, int cRuntimeIdLen);

    [LibraryImport("uiautomationcore.dll")]
    public static partial int UiaDisconnectProvider(nint pProvider);

    [LibraryImport("uiautomationcore.dll")]
    public static partial int UiaDisconnectAllProviders();

    [LibraryImport("uiautomationcore.dll")]
    public static partial int UiaClientsAreListening();

    [LibraryImport("oleaut32.dll")]
    private static partial nint SysAllocString(char* psz);

    [LibraryImport("oleaut32.dll")]
    private static partial void SysFreeString(nint bstrString);

    [LibraryImport("oleaut32.dll")]
    private static partial nint SafeArrayCreateVector(ushort vt, int lLbound, uint cElements);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayAccessData(nint psa, void** ppvData);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayUnaccessData(nint psa);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayDestroy(nint psa);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetLBound(nint psa, uint nDim, out int plLbound);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetUBound(nint psa, uint nDim, out int plUbound);

    [LibraryImport("ole32.dll")]
    public static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    public static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(in Guid rclsid, nint pUnkOuter, uint dwClsContext, in Guid riid, out nint ppv);

    [LibraryImport("user32.dll")]
    private static partial int ClientToScreen(nint hWnd, Win32UiaPoint* lpPoint);

    [LibraryImport("user32.dll")]
    private static partial int GetClientRect(nint hWnd, Win32UiaRect* lpRect);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextLengthW(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextW(nint hWnd, char* lpString, int nMaxCount);
}

// =================================================================================================
// Source-generated COM Server Providers ([GeneratedComClass])
// =================================================================================================

[GeneratedComClass]
internal sealed partial class Win32UiaInvokePatternProvider : IInvokeProvider
{
    private readonly Win32UiaAccessibilityBridge _bridge;
    private readonly NodeId _nodeId;
    private readonly long _attachmentGeneration;

    public Win32UiaInvokePatternProvider(Win32UiaAccessibilityBridge bridge, NodeId nodeId, long attachmentGeneration)
    {
        _bridge = bridge;
        _nodeId = nodeId;
        _attachmentGeneration = attachmentGeneration;
    }

    public int Invoke() => _bridge.InvokeNode(_nodeId, _attachmentGeneration);
}

[GeneratedComClass]
internal sealed partial class Win32UiaFragmentProvider : IRawElementProviderSimple, IRawElementProviderFragment
{
    private readonly Win32UiaAccessibilityBridge _bridge;
    private readonly NodeId _nodeId;
    private readonly long _attachmentGeneration;
    private Win32UiaInvokePatternProvider? _invokePattern;

    public Win32UiaFragmentProvider(Win32UiaAccessibilityBridge bridge, NodeId nodeId, long attachmentGeneration)
    {
        _bridge = bridge;
        _nodeId = nodeId;
        _attachmentGeneration = attachmentGeneration;
    }

    public NodeId NodeId => _nodeId;
    public long AttachmentGeneration => _attachmentGeneration;

    public int get_ProviderOptions(out UiaProviderOptions pRetVal)
    {
        pRetVal = UiaProviderOptions.ServerSideProvider;
        return Win32UiaConstants.SOk;
    }

    public int GetPatternProvider(int patternId, out nint pRetVal)
        => _bridge.GetPatternProvider(_nodeId, _attachmentGeneration, patternId, ref _invokePattern, out pRetVal);

    public int GetPropertyValue(int propertyId, out UiaVariant pRetVal)
        => _bridge.GetPropertyValue(_nodeId, _attachmentGeneration, propertyId, out pRetVal);

    public int get_HostRawElementProvider(out nint pRetVal)
    {
        // Windowless fragment inside the HWND root provider.
        pRetVal = 0;
        return Win32UiaConstants.SOk;
    }

    public int Navigate(UiaNavigateDirection direction, out nint pRetVal)
        => _bridge.Navigate(_nodeId, _attachmentGeneration, direction, out pRetVal);

    public int GetRuntimeId(out nint pRetVal)
        => Win32UiaNative.CreateRuntimeIdSafeArray(_nodeId, out pRetVal);

    public int get_BoundingRectangle(out UiaRect pRetVal)
        => _bridge.GetBoundingRectangle(_nodeId, _attachmentGeneration, out pRetVal);

    public int GetEmbeddedFragmentRoots(out nint pRetVal)
    {
        pRetVal = 0;
        return Win32UiaConstants.SOk;
    }

    public int SetFocus() => _bridge.SetFocusOnNode(_nodeId, _attachmentGeneration);

    public int get_FragmentRoot(out nint pRetVal)
        => _bridge.GetFragmentRootComPointer(_attachmentGeneration, out pRetVal);
}

[GeneratedComClass]
internal sealed partial class Win32UiaRootProvider :
    IRawElementProviderSimple,
    IRawElementProviderFragment,
    IRawElementProviderFragmentRoot
{
    private readonly Win32UiaAccessibilityBridge _bridge;
    private readonly long _disconnectGeneration;

    public Win32UiaRootProvider(Win32UiaAccessibilityBridge bridge, long disconnectGeneration)
    {
        _bridge = bridge;
        _disconnectGeneration = disconnectGeneration;
    }

    public int get_ProviderOptions(out UiaProviderOptions pRetVal)
    {
        pRetVal = UiaProviderOptions.ServerSideProvider;
        return Win32UiaConstants.SOk;
    }

    public int GetPatternProvider(int patternId, out nint pRetVal)
    {
        pRetVal = 0;
        return _bridge.IsRootAlive(_disconnectGeneration)
            ? Win32UiaConstants.SOk
            : Win32UiaConstants.UiaEElementNotAvailable;
    }

    public int GetPropertyValue(int propertyId, out UiaVariant pRetVal)
        => _bridge.GetRootPropertyValue(_disconnectGeneration, propertyId, out pRetVal);

    public int get_HostRawElementProvider(out nint pRetVal)
        => _bridge.GetHostRawElementProvider(_disconnectGeneration, out pRetVal);

    public int Navigate(UiaNavigateDirection direction, out nint pRetVal)
        => _bridge.NavigateRoot(_disconnectGeneration, direction, out pRetVal);

    public int GetRuntimeId(out nint pRetVal)
    {
        // Per UIA spec, the HWND-hosted fragment root returns NULL so UIA assigns the HWND runtime ID.
        pRetVal = 0;
        return Win32UiaConstants.SOk;
    }

    public int get_BoundingRectangle(out UiaRect pRetVal)
        => _bridge.GetRootBoundingRectangle(_disconnectGeneration, out pRetVal);

    public int GetEmbeddedFragmentRoots(out nint pRetVal)
    {
        pRetVal = 0;
        return Win32UiaConstants.SOk;
    }

    public int SetFocus()
        => _bridge.IsRootAlive(_disconnectGeneration)
            ? Win32UiaConstants.SOk
            : Win32UiaConstants.UiaEElementNotAvailable;

    public int get_FragmentRoot(out nint pRetVal)
        => _bridge.GetRootSelfFragmentRootComPointer(_disconnectGeneration, out pRetVal);

    public int ElementProviderFromPoint(double x, double y, out nint pRetVal)
        => _bridge.ElementProviderFromPoint(_disconnectGeneration, x, y, out pRetVal);

    public int GetFocus(out nint pRetVal)
        => _bridge.GetFocusedFragmentComPointer(_disconnectGeneration, out pRetVal);
}

// =================================================================================================
// Win32 UIA Accessibility Bridge (IAccessibilityBridge)
// =================================================================================================

/// <summary>
/// Native AOT-safe Windows UI Automation <see cref="IAccessibilityBridge"/> backed by source-generated COM
/// (<see cref="GeneratedComInterfaceAttribute"/> + <see cref="StrategyBasedComWrappers"/>) and <c>uiautomationcore.dll</c>.
/// Remains completely lazy (zero per-frame snapshot allocations) until an assistive client queries <c>WM_GETOBJECT</c>.
/// </summary>
public sealed unsafe class Win32UiaAccessibilityBridge : IAccessibilityBridge
{
    private readonly Lock _syncLock = new();
    private readonly Dictionary<NodeId, Win32UiaFragmentProvider> _fragmentProviders = new();
    private readonly Win32NativeWindow? _window;
    private readonly Func<float>? _scaleFactorProvider;
    private readonly Func<Func<int>, int>? _uiThreadDispatcher;
    private readonly FocusManager? _focusManager;
    private readonly string? _explicitWindowName;
    private readonly int _uiThreadId;

    private nint _hwnd;
    private NodeArena? _arena;
    private NodeId _rootNode = NodeId.None;
    private Func<NodeId, LayoutRect>? _screenBoundsMapper;
    private PublishedSnapshot _publishedSnapshot = PublishedSnapshot.Empty;
    private bool _snapshotDirty = true;
    private long _attachmentGeneration;
    private long _disconnectGeneration;
    private Win32UiaRootProvider? _rootProvider;
    private bool _clientActive;
    private bool _disconnected;
    private bool _disposed;

    /// <summary>Creates a live Win32 UIA bridge wired directly into <paramref name="window"/>'s <c>WM_GETOBJECT</c> and <c>WM_DESTROY</c> hooks.</summary>
    public Win32UiaAccessibilityBridge(
        Win32NativeWindow window,
        FocusManager? focusManager = null,
        string? windowName = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
        _hwnd = window.Hwnd;
        _uiThreadId = window.UiThreadId;
        _focusManager = focusManager;
        _explicitWindowName = windowName;

        _window.GetObjectHandler = HandleWmGetObject;
        _window.Destroying += OnWindowDestroying;
    }

    /// <summary>
    /// Creates a standalone UIA bridge for an existing HWND or headless unit tests (<paramref name="hwnd"/> = 0).
    /// When <paramref name="uiThreadDispatcher"/> is omitted, off-UI-thread mutating calls (<c>Invoke</c>/<c>SetFocus</c>)
    /// are cleanly rejected with <see cref="Win32UiaConstants.RpcEWrongThread"/>.
    /// </summary>
    public Win32UiaAccessibilityBridge(
        nint hwnd = 0,
        Func<float>? scaleFactorProvider = null,
        FocusManager? focusManager = null,
        string? windowName = null,
        Func<Func<int>, int>? uiThreadDispatcher = null)
    {
        _hwnd = hwnd;
        _scaleFactorProvider = scaleFactorProvider;
        _focusManager = focusManager;
        _explicitWindowName = windowName;
        _uiThreadDispatcher = uiThreadDispatcher;
        _uiThreadId = Environment.CurrentManagedThreadId;
    }

    /// <inheritdoc />
    public bool IsClientActive
    {
        get
        {
            if (Volatile.Read(ref _clientActive))
            {
                return true;
            }

            return OperatingSystem.IsWindows() && Volatile.Read(ref _hwnd) != 0 && Win32UiaNative.UiaClientsAreListening() != 0;
        }
    }

    /// <summary>True once the bridge has been detached, disposed, or disconnected on <c>WM_DESTROY</c>.</summary>
    public bool IsDisconnected => Volatile.Read(ref _disconnected);

    /// <summary>Monotonically incremented generation token bumped on every <see cref="Attach"/> and <see cref="Detach"/>.</summary>
    public long AttachmentGeneration => Volatile.Read(ref _attachmentGeneration);

    /// <summary>Number of currently cached child fragment providers (diagnostic / leak verification metric).</summary>
    public int ActiveFragmentProviderCount
    {
        get
        {
            lock (_syncLock)
            {
                return _fragmentProviders.Count;
            }
        }
    }

    /// <inheritdoc />
    public void Attach(NodeArena arena, NodeId root, Func<NodeId, LayoutRect>? screenBoundsMapper = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ObjectDisposedException.ThrowIf(_disposed, this);

        Win32UiaFragmentProvider[] retiredFragments;
        nint hwndForDisconnect;

        lock (_syncLock)
        {
            hwndForDisconnect = _hwnd;
            retiredFragments = DrainFragmentProvidersLocked();
            _attachmentGeneration++;
            _arena = arena;
            _rootNode = root;
            _screenBoundsMapper = screenBoundsMapper;
            _publishedSnapshot = PublishedSnapshot.Empty;
            _snapshotDirty = true;
            _disconnected = false;
        }

        // Always disconnect retired UIA providers outside _syncLock.
        DisconnectFragmentProviders(retiredFragments, hwndForDisconnect);

        if (IsClientActive)
        {
            _ = EnsureFreshSnapshot(forceRebuildOnUiThread: true);
            RaiseRootStructureInvalidated(hwndForDisconnect);
        }
    }

    /// <inheritdoc />
    public void Detach()
    {
        DisconnectProviders();

        lock (_syncLock)
        {
            _arena = null;
            _rootNode = NodeId.None;
            _screenBoundsMapper = null;
            _publishedSnapshot = PublishedSnapshot.Empty;
            _snapshotDirty = true;
        }
    }

    /// <inheritdoc />
    public void NotifyTreeChanged()
    {
        if (_disposed || Volatile.Read(ref _disconnected))
        {
            return;
        }

        lock (_syncLock)
        {
            _snapshotDirty = true;
        }

        if (!IsClientActive)
        {
            return;
        }

        var published = EnsureFreshSnapshot();
        PruneStaleFragmentProviders(published);
        RaiseRootStructureInvalidated(Volatile.Read(ref _hwnd));
    }

    /// <inheritdoc />
    public void NotifyFocusChanged(NodeId focusedNode)
    {
        if (_disposed || Volatile.Read(ref _disconnected))
        {
            return;
        }

        lock (_syncLock)
        {
            _snapshotDirty = true;
        }

        var hwnd = Volatile.Read(ref _hwnd);
        if (!IsClientActive || !OperatingSystem.IsWindows() || hwnd == 0)
        {
            return;
        }

        var published = EnsureFreshSnapshot();
        if (focusedNode.IsNone || !published.Snapshot.TryFindIndex(focusedNode, out _))
        {
            return;
        }

        var providerPtr = GetSimpleComPointerForNode(focusedNode, published.AttachmentGeneration);
        if (providerPtr != 0)
        {
            try
            {
                _ = Win32UiaNative.UiaRaiseAutomationEvent(providerPtr, Win32UiaConstants.AutomationFocusChangedEventId);
            }
            finally
            {
                _ = Marshal.Release(providerPtr);
            }
        }
    }

    /// <inheritdoc />
    public void NotifyPropertyChanged(
        NodeId node,
        AccessibilityPropertyKind property,
        string? oldValue = null,
        string? newValue = null)
    {
        if (_disposed || Volatile.Read(ref _disconnected))
        {
            return;
        }

        lock (_syncLock)
        {
            _snapshotDirty = true;
        }

        var hwnd = Volatile.Read(ref _hwnd);
        if (!IsClientActive || !OperatingSystem.IsWindows() || hwnd == 0)
        {
            return;
        }

        var propId = Win32UiaConstants.MapPropertyId(property);
        if (propId == 0)
        {
            return;
        }

        var published = EnsureFreshSnapshot();
        if (!published.Snapshot.TryFindIndex(node, out _))
        {
            return;
        }

        var providerPtr = GetSimpleComPointerForNode(node, published.AttachmentGeneration);
        if (providerPtr == 0)
        {
            return;
        }

        var oldVar = EncodePropertyVariant(property, oldValue);
        var newVar = EncodePropertyVariant(property, newValue);
        try
        {
            _ = Win32UiaNative.UiaRaiseAutomationPropertyChangedEvent(providerPtr, propId, oldVar, newVar);
        }
        finally
        {
            UiaVariant.Clear(ref oldVar);
            UiaVariant.Clear(ref newVar);
            _ = Marshal.Release(providerPtr);
        }
    }

    /// <summary>
    /// Handles Win32 <c>WM_GETOBJECT</c> messages for this bridge's window. Returns a non-null <c>LRESULT</c> when
    /// <paramref name="lParam"/> equals <c>UiaRootObjectId (-25)</c>, or <see langword="null"/> otherwise.
    /// </summary>
    public nint? HandleWmGetObject(nint hwnd, nuint wParam, nint lParam)
    {
        if (!OperatingSystem.IsWindows()
            || _disposed
            || Volatile.Read(ref _disconnected)
            || !Win32UiaConstants.IsUiaRootObjectRequest(lParam))
        {
            return null;
        }

        if (hwnd != 0)
        {
            Volatile.Write(ref _hwnd, hwnd);
        }

        Volatile.Write(ref _clientActive, true);
        _ = EnsureFreshSnapshot(forceRebuildOnUiThread: true);

        var rootSimplePtr = GetOrCreateRootSimpleComPointer();
        if (rootSimplePtr == 0)
        {
            return null;
        }

        try
        {
            return Win32UiaNative.UiaReturnRawElementProvider(hwnd, wParam, lParam, rootSimplePtr);
        }
        finally
        {
            _ = Marshal.Release(rootSimplePtr);
        }
    }

    /// <summary>
    /// Creates an AddRef'd COM <c>IRawElementProviderSimple*</c> pointer for the fragment root via
    /// <see cref="StrategyBasedComWrappers"/> (caller must release with <see cref="Marshal.Release(nint)"/>).
    /// </summary>
    public nint CreateRootProviderComPointer()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Volatile.Write(ref _clientActive, true);
        _ = EnsureFreshSnapshot(forceRebuildOnUiThread: true);
        return GetOrCreateRootSimpleComPointer();
    }

    /// <summary>
    /// Refreshes the cached semantic snapshot on the UI thread only when an assistive client has already
    /// connected via <c>WM_GETOBJECT</c> (incurs a single volatile read and zero allocations while inactive).
    /// </summary>
    public void SyncSnapshotIfClientActive()
    {
        if (_disposed || Volatile.Read(ref _disconnected) || !Volatile.Read(ref _clientActive))
        {
            return;
        }

        var published = EnsureFreshSnapshot(forceRebuildOnUiThread: true);
        PruneStaleFragmentProviders(published);
    }

    /// <summary>Disconnects all Win32 UI Automation providers in the current process (for full process shutdown).</summary>
    public static void DisconnectAllProcessProviders()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = Win32UiaNative.UiaDisconnectAllProviders();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_window is not null)
        {
            if (_window.GetObjectHandler == HandleWmGetObject)
            {
                _window.GetObjectHandler = null;
            }
            _window.Destroying -= OnWindowDestroying;
        }

        Detach();
    }

    // ---------------------------------------------------------------------------------------------
    // Internal COM provider callbacks
    // ---------------------------------------------------------------------------------------------

    internal bool IsRootAlive(long disconnectGeneration)
        => !_disposed
           && !Volatile.Read(ref _disconnected)
           && Volatile.Read(ref _disconnectGeneration) == disconnectGeneration;

    internal int GetHostRawElementProvider(long disconnectGeneration, out nint pRetVal)
    {
        pRetVal = 0;
        var hwnd = Volatile.Read(ref _hwnd);
        if (!OperatingSystem.IsWindows() || hwnd == 0 || !IsRootAlive(disconnectGeneration))
        {
            return Win32UiaConstants.SOk;
        }

        return Win32UiaNative.UiaHostProviderFromHwnd(hwnd, out pRetVal);
    }

    internal int GetRootPropertyValue(long disconnectGeneration, int propertyId, out UiaVariant pRetVal)
    {
        pRetVal = UiaVariant.Empty;
        if (!IsRootAlive(disconnectGeneration))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var published = EnsureFreshSnapshot();
        if (published.Snapshot.Count == 0)
        {
            return GetPropertyValueFromData(
                new SemanticsNodeData(SemanticsRole.Window, published.WindowName, null, null, true, false, false, null, false),
                propertyId,
                out pRetVal);
        }

        return GetPropertyValueFromData(published.Snapshot[0].Data, propertyId, out pRetVal);
    }

    internal int GetPropertyValue(NodeId nodeId, long attachmentGeneration, int propertyId, out UiaVariant pRetVal)
    {
        pRetVal = UiaVariant.Empty;
        if (!TryGetValidatedSnapshot(attachmentGeneration, out var published))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        if (!published.Snapshot.TryGetNode(nodeId, out var entry))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        return GetPropertyValueFromData(entry.Data, propertyId, out pRetVal);
    }

    internal int GetPatternProvider(
        NodeId nodeId,
        long attachmentGeneration,
        int patternId,
        ref Win32UiaInvokePatternProvider? cachedInvokePattern,
        out nint pRetVal)
    {
        pRetVal = 0;
        if (!TryGetValidatedSnapshot(attachmentGeneration, out var published))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        if (!published.Snapshot.TryGetNode(nodeId, out var entry))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        if (patternId == Win32UiaConstants.InvokePatternId && entry.Data.Role == SemanticsRole.Button)
        {
            cachedInvokePattern ??= new Win32UiaInvokePatternProvider(this, nodeId, attachmentGeneration);
            pRetVal = Win32UiaNative.GetComInterfacePointer(cachedInvokePattern, Win32UiaNative.IidIInvokeProvider);
        }

        return Win32UiaConstants.SOk;
    }

    internal int NavigateRoot(long disconnectGeneration, UiaNavigateDirection direction, out nint pRetVal)
    {
        pRetVal = 0;
        if (!IsRootAlive(disconnectGeneration))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        if (direction is UiaNavigateDirection.Parent or UiaNavigateDirection.NextSibling or UiaNavigateDirection.PreviousSibling)
        {
            // Fragment root delegates top-level navigation to HostRawElementProvider.
            return Win32UiaConstants.SOk;
        }

        var published = EnsureFreshSnapshot();
        var snapshot = published.Snapshot;
        if (snapshot.Count == 0)
        {
            return Win32UiaConstants.SOk;
        }

        var rootNode = snapshot[0].NodeId;
        var target = direction == UiaNavigateDirection.FirstChild
            ? snapshot.GetFirstChild(rootNode)
            : snapshot.GetLastChild(rootNode);

        if (target.IsNone)
        {
            return Win32UiaConstants.SOk;
        }

        pRetVal = GetFragmentComPointer(target, published.AttachmentGeneration);
        return Win32UiaConstants.SOk;
    }

    internal int Navigate(NodeId nodeId, long attachmentGeneration, UiaNavigateDirection direction, out nint pRetVal)
    {
        pRetVal = 0;
        if (!TryGetValidatedSnapshot(attachmentGeneration, out var published))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var snapshot = published.Snapshot;
        if (!snapshot.TryFindIndex(nodeId, out _))
        {
            return Win32UiaConstants.SOk;
        }

        var target = direction switch
        {
            UiaNavigateDirection.Parent => snapshot.GetParent(nodeId),
            UiaNavigateDirection.FirstChild => snapshot.GetFirstChild(nodeId),
            UiaNavigateDirection.LastChild => snapshot.GetLastChild(nodeId),
            UiaNavigateDirection.NextSibling => snapshot.GetNextSibling(nodeId),
            UiaNavigateDirection.PreviousSibling => snapshot.GetPreviousSibling(nodeId),
            _ => NodeId.None
        };

        if (target.IsNone)
        {
            return Win32UiaConstants.SOk;
        }

        if (target == snapshot.RootNodeId)
        {
            var root = TryGetOrCreateRootProvider();
            pRetVal = root is not null
                ? Win32UiaNative.GetComInterfacePointer(root, Win32UiaNative.IidIRawElementProviderFragment)
                : 0;
            return Win32UiaConstants.SOk;
        }

        pRetVal = GetFragmentComPointer(target, published.AttachmentGeneration);
        return Win32UiaConstants.SOk;
    }

    internal int GetRootBoundingRectangle(long disconnectGeneration, out UiaRect pRetVal)
    {
        pRetVal = default;
        if (!IsRootAlive(disconnectGeneration))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var published = EnsureFreshSnapshot();
        if (published.Snapshot.Count > 0)
        {
            var rect = ComputeScreenRect(published, index: 0);
            if (rect.IsNonEmpty)
            {
                pRetVal = rect;
                return Win32UiaConstants.SOk;
            }
        }

        var hwnd = Volatile.Read(ref _hwnd);
        if (Win32UiaNative.TryGetClientOriginAndSize(hwnd, out var ox, out var oy, out var cw, out var ch))
        {
            pRetVal = new UiaRect(ox, oy, cw, ch);
            return Win32UiaConstants.SOk;
        }

        pRetVal = default;
        return Win32UiaConstants.SOk;
    }

    internal int GetBoundingRectangle(NodeId nodeId, long attachmentGeneration, out UiaRect pRetVal)
    {
        pRetVal = default;
        if (!TryGetValidatedSnapshot(attachmentGeneration, out var published))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        if (!published.Snapshot.TryFindIndex(nodeId, out var index))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        pRetVal = ComputeScreenRect(published, index);
        return Win32UiaConstants.SOk;
    }

    internal int GetFragmentRootComPointer(long attachmentGeneration, out nint pRetVal)
    {
        pRetVal = 0;
        if (_disposed
            || Volatile.Read(ref _disconnected)
            || Volatile.Read(ref _attachmentGeneration) != attachmentGeneration)
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var root = TryGetOrCreateRootProvider();
        if (root is null)
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        pRetVal = Win32UiaNative.GetComInterfacePointer(root, Win32UiaNative.IidIRawElementProviderFragmentRoot);
        return Win32UiaConstants.SOk;
    }

    internal int GetRootSelfFragmentRootComPointer(long disconnectGeneration, out nint pRetVal)
    {
        pRetVal = 0;
        if (!IsRootAlive(disconnectGeneration))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var root = TryGetOrCreateRootProvider();
        if (root is null)
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        pRetVal = Win32UiaNative.GetComInterfacePointer(root, Win32UiaNative.IidIRawElementProviderFragmentRoot);
        return Win32UiaConstants.SOk;
    }

    internal int ElementProviderFromPoint(long disconnectGeneration, double x, double y, out nint pRetVal)
    {
        pRetVal = 0;
        if (!IsRootAlive(disconnectGeneration))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var published = EnsureFreshSnapshot();
        var snapshot = published.Snapshot;
        // Reverse pre-order hits deepest / last-painted descendants before ancestors.
        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            var rect = ComputeScreenRect(published, i);
            if (rect.Contains(x, y))
            {
                if (i == 0)
                {
                    var root = TryGetOrCreateRootProvider();
                    pRetVal = root is not null
                        ? Win32UiaNative.GetComInterfacePointer(root, Win32UiaNative.IidIRawElementProviderFragment)
                        : 0;
                }
                else
                {
                    pRetVal = GetFragmentComPointer(snapshot[i].NodeId, published.AttachmentGeneration);
                }
                return Win32UiaConstants.SOk;
            }
        }

        return Win32UiaConstants.SOk;
    }

    internal int GetFocusedFragmentComPointer(long disconnectGeneration, out nint pRetVal)
    {
        pRetVal = 0;
        if (!IsRootAlive(disconnectGeneration))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var published = EnsureFreshSnapshot();
        var snapshot = published.Snapshot;
        var focused = snapshot.FindFocusedNode();
        if (focused.IsNone)
        {
            return Win32UiaConstants.SOk;
        }

        if (focused == snapshot.RootNodeId)
        {
            var root = TryGetOrCreateRootProvider();
            pRetVal = root is not null
                ? Win32UiaNative.GetComInterfacePointer(root, Win32UiaNative.IidIRawElementProviderFragment)
                : 0;
        }
        else
        {
            pRetVal = GetFragmentComPointer(focused, published.AttachmentGeneration);
        }

        return Win32UiaConstants.SOk;
    }

    internal int InvokeNode(NodeId nodeId, long attachmentGeneration)
    {
        if (_disposed
            || Volatile.Read(ref _disconnected)
            || Volatile.Read(ref _attachmentGeneration) != attachmentGeneration)
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        return DispatchMutatingUiAction(() => ExecuteInvokeOnUiThread(nodeId, attachmentGeneration));
    }

    internal int SetFocusOnNode(NodeId nodeId, long attachmentGeneration)
    {
        if (_disposed
            || Volatile.Read(ref _disconnected)
            || Volatile.Read(ref _attachmentGeneration) != attachmentGeneration)
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        return DispatchMutatingUiAction(() => ExecuteSetFocusOnUiThread(nodeId, attachmentGeneration));
    }

    private int DispatchMutatingUiAction(Func<int> uiAction)
    {
        if (Environment.CurrentManagedThreadId == _uiThreadId)
        {
            return uiAction();
        }

        if (_window is not null)
        {
            return _window.TryInvokeOnUiThread(uiAction, out var hr)
                ? hr
                : Win32UiaConstants.UiaEElementNotAvailable;
        }

        if (_uiThreadDispatcher is not null)
        {
            return _uiThreadDispatcher(uiAction);
        }

        // Standalone bridge without a window pump or custom dispatcher rejects off-UI mutations cleanly
        // rather than racing on UI-thread-owned NodeArena / ReactiveScheduler state.
        return Win32UiaConstants.RpcEWrongThread;
    }

    private int ExecuteInvokeOnUiThread(NodeId nodeId, long attachmentGeneration)
    {
        NodeArena? arena;
        lock (_syncLock)
        {
            if (_disposed || _disconnected || _arena is null || _attachmentGeneration != attachmentGeneration)
            {
                return Win32UiaConstants.UiaEElementNotAvailable;
            }
            arena = _arena;
        }

        if (!arena.IsAlive(nodeId))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var data = SemanticsTree.ResolveNode(arena, nodeId);
        if (data.IsHidden || data.Role != SemanticsRole.Button)
        {
            return Win32UiaConstants.UiaENotSupported;
        }

        if (!data.IsEnabled)
        {
            return Win32UiaConstants.UiaEElementNotEnabled;
        }

        _ = arena.DispatchEvent(nodeId, EventKind.Click);

        // Re-validate attachment generation & node liveness after reentrant click handler execution.
        if (_disposed || Volatile.Read(ref _disconnected) || Volatile.Read(ref _attachmentGeneration) != attachmentGeneration)
        {
            return Win32UiaConstants.SOk;
        }

        var refreshed = EnsureFreshSnapshot(forceRebuildOnUiThread: true);
        PruneStaleFragmentProviders(refreshed);
        _window?.PostWakeUp();

        var hwnd = Volatile.Read(ref _hwnd);
        if (OperatingSystem.IsWindows()
            && hwnd != 0
            && IsClientActive
            && refreshed.AttachmentGeneration == attachmentGeneration
            && refreshed.Snapshot.TryFindIndex(nodeId, out _))
        {
            var providerPtr = GetSimpleComPointerForNode(nodeId, attachmentGeneration);
            if (providerPtr != 0)
            {
                try
                {
                    _ = Win32UiaNative.UiaRaiseAutomationEvent(providerPtr, Win32UiaConstants.InvokeInvokedEventId);
                }
                finally
                {
                    _ = Marshal.Release(providerPtr);
                }
            }
        }

        return Win32UiaConstants.SOk;
    }

    private int ExecuteSetFocusOnUiThread(NodeId nodeId, long attachmentGeneration)
    {
        NodeArena? arena;
        NodeId root;
        lock (_syncLock)
        {
            if (_disposed || _disconnected || _arena is null || _attachmentGeneration != attachmentGeneration)
            {
                return Win32UiaConstants.UiaEElementNotAvailable;
            }
            arena = _arena;
            root = _rootNode;
        }

        if (!arena.IsAlive(nodeId))
        {
            return Win32UiaConstants.UiaEElementNotAvailable;
        }

        var data = SemanticsTree.ResolveNode(arena, nodeId);
        if (!data.IsEnabled)
        {
            return Win32UiaConstants.UiaEElementNotEnabled;
        }

        if (!data.IsFocusable)
        {
            return Win32UiaConstants.SOk;
        }

        if (_focusManager is not null)
        {
            _ = _focusManager.Focus(nodeId, FocusOrigin.Programmatic);
        }
        else
        {
            ClearFocusFlagsInSubtree(arena, root, exceptNode: nodeId);
            arena.SetStateFlag(nodeId, ElementStateFlags.Focus, true);
            _ = arena.DispatchEvent(new RoutedEvent(EventKind.Focus, nodeId, bubbles: false, cancelable: false));
        }

        if (_disposed || Volatile.Read(ref _disconnected) || Volatile.Read(ref _attachmentGeneration) != attachmentGeneration)
        {
            return Win32UiaConstants.SOk;
        }

        var refreshed = EnsureFreshSnapshot(forceRebuildOnUiThread: true);
        PruneStaleFragmentProviders(refreshed);
        if (refreshed.AttachmentGeneration == attachmentGeneration && refreshed.Snapshot.TryFindIndex(nodeId, out _))
        {
            NotifyFocusChanged(nodeId);
        }
        _window?.PostWakeUp();
        return Win32UiaConstants.SOk;
    }

    private static void ClearFocusFlagsInSubtree(NodeArena arena, NodeId current, NodeId exceptNode)
    {
        if (!arena.IsAlive(current))
        {
            return;
        }

        if (current != exceptNode && (arena.GetState(current) & ElementStateFlags.Focus) != 0)
        {
            arena.SetStateFlag(current, ElementStateFlags.Focus | ElementStateFlags.FocusVisible, false);
        }

        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                ClearFocusFlagsInSubtree(arena, child, exceptNode);
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private static int GetPropertyValueFromData(SemanticsNodeData data, int propertyId, out UiaVariant pRetVal)
    {
        switch (propertyId)
        {
            case Win32UiaConstants.NamePropertyId:
                pRetVal = UiaVariant.FromBstr(data.Name ?? string.Empty);
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.ControlTypePropertyId:
                pRetVal = UiaVariant.FromInt32(Win32UiaConstants.MapControlType(data.Role));
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.IsEnabledPropertyId:
                pRetVal = UiaVariant.FromBool(data.IsEnabled);
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.IsKeyboardFocusablePropertyId:
                pRetVal = UiaVariant.FromBool(data.IsFocusable);
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.HasKeyboardFocusPropertyId:
                pRetVal = UiaVariant.FromBool(data.IsFocused);
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.IsContentElementPropertyId:
                pRetVal = UiaVariant.FromBool(data.Role != SemanticsRole.None);
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.IsControlElementPropertyId:
                pRetVal = UiaVariant.FromBool(data.Role != SemanticsRole.None);
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.FrameworkIdPropertyId:
                pRetVal = UiaVariant.FromBstr(Win32UiaConstants.FrameworkId);
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.HelpTextPropertyId:
                pRetVal = !string.IsNullOrEmpty(data.HelpText)
                    ? UiaVariant.FromBstr(data.HelpText)
                    : UiaVariant.Empty;
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.ValueValuePropertyId:
                pRetVal = data.Value is not null
                    ? UiaVariant.FromBstr(data.Value)
                    : UiaVariant.Empty;
                return Win32UiaConstants.SOk;

            case Win32UiaConstants.IsDialogPropertyId:
                pRetVal = data.Role == SemanticsRole.Dialog
                    ? UiaVariant.FromBool(true)
                    : UiaVariant.Empty;
                return Win32UiaConstants.SOk;

            default:
                pRetVal = UiaVariant.Empty;
                return Win32UiaConstants.SOk;
        }
    }

    private static UiaVariant EncodePropertyVariant(AccessibilityPropertyKind property, string? value)
    {
        if (value is null)
        {
            return UiaVariant.Empty;
        }

        if (property is AccessibilityPropertyKind.IsEnabled or AccessibilityPropertyKind.HasKeyboardFocus or AccessibilityPropertyKind.IsChecked)
        {
            return bool.TryParse(value, out var parsed) ? UiaVariant.FromBool(parsed) : UiaVariant.Empty;
        }

        return UiaVariant.FromBstr(value);
    }

    private UiaRect ComputeScreenRect(PublishedSnapshot published, int index)
    {
        // When a custom screenBoundsMapper was supplied, its bounds were pre-computed on the UI thread into
        // the immutable PublishedSnapshot so off-UI UIA MTA threads never invoke caller delegates or touch NodeArena.
        if (published.PrecomputedScreenBounds is { } precomputed)
        {
            return (uint)index < (uint)precomputed.Length ? precomputed[index] : default;
        }

        var originX = 0;
        var originY = 0;
        var hwnd = Volatile.Read(ref _hwnd);
        if (_window is not null)
        {
            _ = _window.TryGetClientScreenOrigin(out originX, out originY);
        }
        else if (hwnd != 0)
        {
            _ = Win32UiaNative.TryGetClientOriginAndSize(hwnd, out originX, out originY, out _, out _);
        }

        var scale = _window?.ScaleFactor ?? published.ScaleFactor;
        return Win32UiaGeometry.LogicalClientToPhysicalScreen(published.Snapshot[index].LocalBounds, originX, originY, scale);
    }

    private bool TryGetValidatedSnapshot(long attachmentGeneration, out PublishedSnapshot published)
    {
        if (_disposed
            || Volatile.Read(ref _disconnected)
            || Volatile.Read(ref _attachmentGeneration) != attachmentGeneration)
        {
            published = PublishedSnapshot.Empty;
            return false;
        }

        published = EnsureFreshSnapshot();
        return published.AttachmentGeneration == attachmentGeneration
            && !_disposed
            && !Volatile.Read(ref _disconnected);
    }

    private PublishedSnapshot EnsureFreshSnapshot(bool forceRebuildOnUiThread = false)
    {
        NodeArena? arena;
        NodeId root;
        Func<NodeId, LayoutRect>? mapper;
        nint hwnd;
        long generation;
        PublishedSnapshot current;
        bool needRebuild;

        lock (_syncLock)
        {
            if (_disposed || _disconnected || _arena is null || _rootNode.IsNone)
            {
                return PublishedSnapshot.Empty;
            }

            current = _publishedSnapshot;
            // Only the owning UI thread may read NodeArena, invoke caller mappers, or call GetWindowTextW.
            var isUiThread = Environment.CurrentManagedThreadId == _uiThreadId;
            needRebuild = isUiThread && (forceRebuildOnUiThread || _snapshotDirty || current.AttachmentGeneration != _attachmentGeneration || current.Snapshot.Count == 0);
            if (!needRebuild)
            {
                return current;
            }

            arena = _arena;
            root = _rootNode;
            mapper = _screenBoundsMapper;
            hwnd = _hwnd;
            generation = _attachmentGeneration;
        }

        // Build immutable snapshot and pre-compute mapped screen bounds completely OUTSIDE _syncLock on the UI thread.
        var windowName = ResolveWindowName(hwnd);
        var scale = _window?.ScaleFactor ?? _scaleFactorProvider?.Invoke() ?? 1f;
        var snapshot = SemanticsTree.BuildSnapshot(arena, root, windowName);

        UiaRect[]? precomputedBounds = null;
        if (mapper is not null && snapshot.Count > 0)
        {
            precomputedBounds = new UiaRect[snapshot.Count];
            for (var i = 0; i < snapshot.Count; i++)
            {
                precomputedBounds[i] = Win32UiaGeometry.FromScreenLayoutRect(mapper(snapshot[i].NodeId));
            }
        }

        var next = new PublishedSnapshot(snapshot, precomputedBounds, scale, windowName, generation);

        lock (_syncLock)
        {
            if (!_disposed && !_disconnected && _attachmentGeneration == generation)
            {
                _publishedSnapshot = next;
                _snapshotDirty = false;
                return next;
            }

            return _disconnected || _disposed ? PublishedSnapshot.Empty : _publishedSnapshot;
        }
    }

    private string ResolveWindowName(nint hwnd)
    {
        if (!string.IsNullOrEmpty(_explicitWindowName))
        {
            return _explicitWindowName;
        }

        return Win32UiaNative.ReadWindowTitle(hwnd) ?? "WowUI Window";
    }

    private Win32UiaRootProvider? TryGetOrCreateRootProvider()
    {
        lock (_syncLock)
        {
            if (_disposed || _disconnected)
            {
                return null;
            }

            _rootProvider ??= new Win32UiaRootProvider(this, _disconnectGeneration);
            return _rootProvider;
        }
    }

    private nint GetOrCreateRootSimpleComPointer()
    {
        var root = TryGetOrCreateRootProvider();
        return root is not null
            ? Win32UiaNative.GetComInterfacePointer(root, Win32UiaNative.IidIRawElementProviderSimple)
            : 0;
    }

    private nint GetFragmentComPointer(NodeId nodeId, long attachmentGeneration)
    {
        Win32UiaFragmentProvider? provider;
        lock (_syncLock)
        {
            if (_disposed || _disconnected || _attachmentGeneration != attachmentGeneration)
            {
                return 0;
            }

            if (!_fragmentProviders.TryGetValue(nodeId, out provider) || provider.AttachmentGeneration != attachmentGeneration)
            {
                provider = new Win32UiaFragmentProvider(this, nodeId, attachmentGeneration);
                _fragmentProviders[nodeId] = provider;
            }
        }

        return Win32UiaNative.GetComInterfacePointer(provider, Win32UiaNative.IidIRawElementProviderFragment);
    }

    private nint GetSimpleComPointerForNode(NodeId nodeId, long attachmentGeneration)
    {
        object? provider;
        lock (_syncLock)
        {
            if (_disposed || _disconnected || _attachmentGeneration != attachmentGeneration)
            {
                return 0;
            }

            if (nodeId == _rootNode)
            {
                _rootProvider ??= new Win32UiaRootProvider(this, _disconnectGeneration);
                provider = _rootProvider;
            }
            else
            {
                if (!_fragmentProviders.TryGetValue(nodeId, out var frag) || frag.AttachmentGeneration != attachmentGeneration)
                {
                    frag = new Win32UiaFragmentProvider(this, nodeId, attachmentGeneration);
                    _fragmentProviders[nodeId] = frag;
                }
                provider = frag;
            }
        }

        // Always create COM wrapper pointers outside _syncLock.
        return Win32UiaNative.GetComInterfacePointer(provider, Win32UiaNative.IidIRawElementProviderSimple);
    }

    private void RaiseRootStructureInvalidated(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0 || _disposed || Volatile.Read(ref _disconnected))
        {
            return;
        }

        var rootPtr = GetOrCreateRootSimpleComPointer();
        if (rootPtr != 0)
        {
            try
            {
                _ = Win32UiaNative.UiaRaiseStructureChangedEvent(rootPtr, UiaStructureChangeType.ChildrenInvalidated, null, 0);
            }
            finally
            {
                _ = Marshal.Release(rootPtr);
            }
        }
    }

    private void PruneStaleFragmentProviders(PublishedSnapshot published)
    {
        List<Win32UiaFragmentProvider>? removed = null;
        nint hwnd;

        lock (_syncLock)
        {
            if (_attachmentGeneration != published.AttachmentGeneration)
            {
                return;
            }

            hwnd = _hwnd;
            foreach (var kv in _fragmentProviders)
            {
                if (kv.Value.AttachmentGeneration != published.AttachmentGeneration
                    || !published.Snapshot.TryFindIndex(kv.Key, out _))
                {
                    removed ??= new List<Win32UiaFragmentProvider>();
                    removed.Add(kv.Value);
                }
            }

            if (removed is not null)
            {
                for (var i = 0; i < removed.Count; i++)
                {
                    _fragmentProviders.Remove(removed[i].NodeId);
                }
            }
        }

        if (removed is not null && OperatingSystem.IsWindows() && hwnd != 0)
        {
            for (var i = 0; i < removed.Count; i++)
            {
                DisconnectSingleProvider(removed[i]);
            }
        }
    }

    private void OnWindowDestroying()
    {
        DisconnectProviders();
        Volatile.Write(ref _hwnd, 0);
    }

    private void DisconnectProviders()
    {
        Win32UiaRootProvider? rootToDisconnect;
        Win32UiaFragmentProvider[] fragmentsToDisconnect;
        nint hwndForDisconnect;

        lock (_syncLock)
        {
            hwndForDisconnect = _hwnd;
            _disconnected = true;
            _clientActive = false;
            _attachmentGeneration++;
            _disconnectGeneration++;
            _publishedSnapshot = PublishedSnapshot.Empty;
            rootToDisconnect = _rootProvider;
            _rootProvider = null;
            fragmentsToDisconnect = DrainFragmentProvidersLocked();
        }

        DisconnectFragmentProviders(fragmentsToDisconnect, hwndForDisconnect);

        if (rootToDisconnect is not null && OperatingSystem.IsWindows() && hwndForDisconnect != 0)
        {
            DisconnectSingleProvider(rootToDisconnect);
        }
    }

    private Win32UiaFragmentProvider[] DrainFragmentProvidersLocked()
    {
        if (_fragmentProviders.Count == 0)
        {
            return [];
        }

        var array = new Win32UiaFragmentProvider[_fragmentProviders.Count];
        _fragmentProviders.Values.CopyTo(array, 0);
        _fragmentProviders.Clear();
        return array;
    }

    private static void DisconnectFragmentProviders(Win32UiaFragmentProvider[] fragments, nint hwnd)
    {
        if (fragments.Length == 0 || !OperatingSystem.IsWindows() || hwnd == 0)
        {
            return;
        }

        for (var i = 0; i < fragments.Length; i++)
        {
            DisconnectSingleProvider(fragments[i]);
        }
    }

    private static void DisconnectSingleProvider(object provider)
    {
        var simplePtr = Win32UiaNative.GetComInterfacePointer(provider, Win32UiaNative.IidIRawElementProviderSimple);
        if (simplePtr != 0)
        {
            try
            {
                _ = Win32UiaNative.UiaDisconnectProvider(simplePtr);
            }
            finally
            {
                _ = Marshal.Release(simplePtr);
            }
        }
    }

    private sealed class PublishedSnapshot(
        SemanticsSnapshot snapshot,
        UiaRect[]? precomputedScreenBounds,
        float scaleFactor,
        string windowName,
        long attachmentGeneration)
    {
        public static readonly PublishedSnapshot Empty = new(SemanticsSnapshot.Empty, null, 1f, "WowUI Window", 0);

        public SemanticsSnapshot Snapshot { get; } = snapshot;
        public UiaRect[]? PrecomputedScreenBounds { get; } = precomputedScreenBounds;
        public float ScaleFactor { get; } = scaleFactor;
        public string WindowName { get; } = windowName;
        public long AttachmentGeneration { get; } = attachmentGeneration;
    }
}

// =================================================================================================
// Native AOT-Safe UIA Client & Local COM Inspection Probes
// =================================================================================================

/// <summary>Snapshot of a single element read through Windows UI Automation (<c>IUIAutomationElement</c>).</summary>
public readonly record struct Win32UiaElementInfo(
    string Name,
    int ControlTypeId,
    string FrameworkId,
    bool IsEnabled,
    bool IsKeyboardFocusable,
    bool HasKeyboardFocus,
    Win32UiaRect BoundingRectangle,
    bool SupportsInvokePattern);

/// <summary>Result of a live Windows UI Automation <c>CUIAutomation</c> client inspection and optional button invocation.</summary>
public sealed record Win32UiaProbeReport(
    bool Succeeded,
    string? Error,
    Win32UiaElementInfo Root,
    IReadOnlyList<Win32UiaElementInfo> Descendants,
    bool InvokedTarget,
    int InvokeHResult,
    bool DisabledRejectVerified,
    int DisabledInvokeHResult);

/// <summary>
/// Native AOT-safe Windows UI Automation client probe (using <see cref="GeneratedComInterfaceAttribute"/> +
/// <see cref="StrategyBasedComWrappers"/> + <c>CoCreateInstance(CLSID_CUIAutomation)</c>) and headless local
/// COM provider inspection helpers for deterministic testing.
/// </summary>
public static class Win32UiaClientProbe
{
    /// <summary>
    /// Runs a live Windows UI Automation client inspection against <paramref name="hwnd"/> on the calling thread
    /// (must be a non-UI MTA thread while the window's UI thread pumps Win32 messages!).
    /// Discovers the window root via <c>IUIAutomation::ElementFromHandle</c>, enumerates all descendants,
    /// reads properties and screen bounding rectangles, optionally invokes <paramref name="buttonNameToInvoke"/>,
    /// and optionally verifies that invoking <paramref name="disabledButtonName"/> returns <c>UIA_E_ELEMENTNOTENABLED</c>.
    /// </summary>
    public static Win32UiaProbeReport InspectLiveWindow(
        nint hwnd,
        string? buttonNameToInvoke = null,
        string? disabledButtonName = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new Win32UiaProbeReport(false, "Windows is required for live UIA client inspection.", default, [], false, 0, false, 0);
        }

        if (hwnd == 0)
        {
            return new Win32UiaProbeReport(false, "HWND is zero.", default, [], false, 0, false, 0);
        }

        var coInitHr = Win32UiaNative.CoInitializeEx(0, Win32UiaNative.CoinitMultithreaded);
        var needCoUninit = coInitHr is Win32UiaConstants.SOk or Win32UiaConstants.SFalse;
        if (coInitHr < 0 && coInitHr != Win32UiaConstants.RpcEChangedMode)
        {
            return new Win32UiaProbeReport(false, $"CoInitializeEx failed: 0x{coInitHr:X8}", default, [], false, 0, false, 0);
        }

        IUIAutomation? automation = null;
        IUIAutomationElement? rootElem = null;
        IUIAutomationElementArray? elemArray = null;
        nint condPtr = 0;

        try
        {
            var hrCreate = Win32UiaNative.CoCreateInstance(
                in Win32UiaNative.ClsidCUIAutomation,
                0,
                Win32UiaNative.ClsctxInprocServer,
                in Win32UiaNative.IidIUIAutomation,
                out var autoPtr);

            if (hrCreate < 0 || autoPtr == 0)
            {
                return new Win32UiaProbeReport(false, $"CoCreateInstance(CUIAutomation) failed: 0x{hrCreate:X8}", default, [], false, 0, false, 0);
            }

            try
            {
                automation = Win32UiaNative.WrapComInterface<IUIAutomation>(autoPtr);
            }
            finally
            {
                _ = Marshal.Release(autoPtr);
            }

            var hrRoot = automation.ElementFromHandle(hwnd, out var rootPtr);
            if (hrRoot < 0 || rootPtr == 0)
            {
                return new Win32UiaProbeReport(false, $"ElementFromHandle failed: 0x{hrRoot:X8}", default, [], false, 0, false, 0);
            }

            try
            {
                rootElem = Win32UiaNative.WrapComInterface<IUIAutomationElement>(rootPtr);
            }
            finally
            {
                _ = Marshal.Release(rootPtr);
            }

            var rootInfo = ReadElementInfo(rootElem);

            var hrCond = automation.CreateTrueCondition(out condPtr);
            if (hrCond < 0 || condPtr == 0)
            {
                return new Win32UiaProbeReport(false, $"CreateTrueCondition failed: 0x{hrCond:X8}", rootInfo, [], false, 0, false, 0);
            }

            var hrFind = rootElem.FindAll(Win32UiaConstants.TreeScopeDescendants, condPtr, out var arrayPtr);
            if (hrFind < 0 || arrayPtr == 0)
            {
                return new Win32UiaProbeReport(false, $"FindAll(Descendants) failed: 0x{hrFind:X8}", rootInfo, [], false, 0, false, 0);
            }

            try
            {
                elemArray = Win32UiaNative.WrapComInterface<IUIAutomationElementArray>(arrayPtr);
            }
            finally
            {
                _ = Marshal.Release(arrayPtr);
            }

            var hrLen = elemArray.get_Length(out var count);
            if (hrLen < 0)
            {
                return new Win32UiaProbeReport(false, $"IUIAutomationElementArray.get_Length failed: 0x{hrLen:X8}", rootInfo, [], false, 0, false, 0);
            }

            var descendants = new List<Win32UiaElementInfo>(count);
            var invokedTarget = false;
            var invokeHr = Win32UiaConstants.SOk;
            var disabledRejectVerified = false;
            var disabledInvokeHr = Win32UiaConstants.SOk;

            for (var i = 0; i < count; i++)
            {
                if (elemArray.GetElement(i, out var childPtr) < 0 || childPtr == 0)
                {
                    continue;
                }

                IUIAutomationElement? childElem = null;
                try
                {
                    try
                    {
                        childElem = Win32UiaNative.WrapComInterface<IUIAutomationElement>(childPtr);
                    }
                    finally
                    {
                        _ = Marshal.Release(childPtr);
                    }

                    var info = ReadElementInfo(childElem);
                    descendants.Add(info);

                    if (!invokedTarget
                        && !string.IsNullOrEmpty(buttonNameToInvoke)
                        && info.ControlTypeId == Win32UiaConstants.ButtonControlTypeId
                        && string.Equals(info.Name, buttonNameToInvoke, StringComparison.Ordinal))
                    {
                        invokeHr = TryInvokeElement(childElem);
                        invokedTarget = invokeHr >= 0;
                    }

                    if (!disabledRejectVerified
                        && !string.IsNullOrEmpty(disabledButtonName)
                        && info.ControlTypeId == Win32UiaConstants.ButtonControlTypeId
                        && string.Equals(info.Name, disabledButtonName, StringComparison.Ordinal))
                    {
                        disabledInvokeHr = TryInvokeElement(childElem);
                        disabledRejectVerified = disabledInvokeHr == Win32UiaConstants.UiaEElementNotEnabled;
                    }
                }
                finally
                {
                    Win32UiaNative.ReleaseWrapper(childElem);
                }
            }

            return new Win32UiaProbeReport(
                Succeeded: true,
                Error: null,
                Root: rootInfo,
                Descendants: descendants,
                InvokedTarget: invokedTarget,
                InvokeHResult: invokeHr,
                DisabledRejectVerified: disabledRejectVerified,
                DisabledInvokeHResult: disabledInvokeHr);
        }
        finally
        {
            if (condPtr != 0)
            {
                _ = Marshal.Release(condPtr);
            }
            Win32UiaNative.ReleaseWrapper(elemArray);
            Win32UiaNative.ReleaseWrapper(rootElem);
            Win32UiaNative.ReleaseWrapper(automation);
            if (needCoUninit)
            {
                Win32UiaNative.CoUninitialize();
            }
        }
    }

    /// <summary>
    /// Headless in-process COM inspection of a <see cref="Win32UiaAccessibilityBridge"/> directly through its
    /// source-generated <c>IRawElementProviderSimple</c> / <c>IRawElementProviderFragment</c> /
    /// <c>IRawElementProviderFragmentRoot</c> / <c>IInvokeProvider</c> COM vtables (no OS window required).
    /// </summary>
    public static Win32UiaLocalProviderSession OpenLocalProviderSession(Win32UiaAccessibilityBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        return new Win32UiaLocalProviderSession(bridge);
    }

    private static Win32UiaElementInfo ReadElementInfo(IUIAutomationElement element)
    {
        _ = element.get_CurrentName(out var nameBstr);
        var name = Win32UiaNative.ConsumeBstr(nameBstr);

        _ = element.get_CurrentControlType(out var controlType);

        _ = element.get_CurrentFrameworkId(out var frameworkBstr);
        var frameworkId = Win32UiaNative.ConsumeBstr(frameworkBstr);

        _ = element.get_CurrentIsEnabled(out var isEnabled);
        _ = element.get_CurrentIsKeyboardFocusable(out var isFocusable);
        _ = element.get_CurrentHasKeyboardFocus(out var hasFocus);
        _ = element.get_CurrentBoundingRectangle(out var rect);

        var supportsInvoke = false;
        if (element.GetCurrentPattern(Win32UiaConstants.InvokePatternId, out var patPtr) >= 0 && patPtr != 0)
        {
            supportsInvoke = true;
            _ = Marshal.Release(patPtr);
        }

        return new Win32UiaElementInfo(
            name,
            controlType,
            frameworkId,
            isEnabled != 0,
            isFocusable != 0,
            hasFocus != 0,
            rect,
            supportsInvoke);
    }

    private static int TryInvokeElement(IUIAutomationElement element)
    {
        var hrPat = element.GetCurrentPattern(Win32UiaConstants.InvokePatternId, out var unkPtr);
        if (hrPat < 0 || unkPtr == 0)
        {
            return hrPat < 0 ? hrPat : Win32UiaConstants.UiaENotSupported;
        }

        nint invokePtr = 0;
        IUIAutomationInvokePattern? invokePattern = null;
        try
        {
            var hrQi = Marshal.QueryInterface(unkPtr, in Win32UiaNative.IidIUIAutomationInvokePattern, out invokePtr);
            if (hrQi < 0 || invokePtr == 0)
            {
                return hrQi < 0 ? hrQi : Win32UiaConstants.UiaENotSupported;
            }

            invokePattern = Win32UiaNative.WrapComInterface<IUIAutomationInvokePattern>(invokePtr);
            return invokePattern.Invoke();
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(invokePattern);
            if (invokePtr != 0) _ = Marshal.Release(invokePtr);
            _ = Marshal.Release(unkPtr);
        }
    }
}

/// <summary>
/// Headless COM vtable driver allowing unit tests to exercise the exact source-generated
/// <c>IRawElementProviderSimple</c> / <c>IRawElementProviderFragment</c> / <c>IRawElementProviderFragmentRoot</c> /
/// <c>IInvokeProvider</c> CCW/RCW round-trip without creating a Win32 HWND.
/// </summary>
public sealed class Win32UiaLocalProviderSession : IDisposable
{
    private nint _rootSimplePtr;
    private IRawElementProviderSimple? _rootSimple;
    private IRawElementProviderFragment? _rootFragment;
    private IRawElementProviderFragmentRoot? _rootFragmentRoot;
    private bool _disposed;

    internal Win32UiaLocalProviderSession(Win32UiaAccessibilityBridge bridge)
    {
        _rootSimplePtr = bridge.CreateRootProviderComPointer();
        _rootSimple = Win32UiaNative.WrapComInterface<IRawElementProviderSimple>(_rootSimplePtr);
        _rootFragment = (IRawElementProviderFragment)_rootSimple;
        _rootFragmentRoot = (IRawElementProviderFragmentRoot)_rootSimple;
    }

    /// <summary>Raw COM pointer for the fragment root (<c>IRawElementProviderSimple*</c>).</summary>
    public nint RootSimplePointer => _rootSimplePtr;

    /// <summary>Navigates from a fragment COM pointer (pass <c>0</c> for root) in <paramref name="direction"/>, returning both HRESULT and target pointer.</summary>
    public int NavigateWithResult(nint fragmentPtr, UiaNavigateDirection direction, out nint targetPtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (fragmentPtr == 0)
        {
            return _rootFragment!.Navigate(direction, out targetPtr);
        }

        var frag = Win32UiaNative.WrapComInterface<IRawElementProviderFragment>(fragmentPtr);
        try
        {
            return frag.Navigate(direction, out targetPtr);
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(frag);
        }
    }

    /// <summary>Navigates from a fragment COM pointer (pass <c>0</c> for root) in <paramref name="direction"/>.</summary>
    public nint Navigate(nint fragmentPtr, UiaNavigateDirection direction)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (fragmentPtr == 0)
        {
            _ = _rootFragment!.Navigate(direction, out var childPtr);
            return childPtr;
        }

        var frag = Win32UiaNative.WrapComInterface<IRawElementProviderFragment>(fragmentPtr);
        try
        {
            _ = frag.Navigate(direction, out var targetPtr);
            return targetPtr;
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(frag);
        }
    }

    /// <summary>Reads a property value via <c>IRawElementProviderSimple.GetPropertyValue</c> (pass <c>0</c> for root).</summary>
    public int GetPropertyValue(nint providerPtr, int propertyId, out UiaVariant variant)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (providerPtr == 0)
        {
            return _rootSimple!.GetPropertyValue(propertyId, out variant);
        }

        var hrQi = Marshal.QueryInterface(providerPtr, in Win32UiaNative.IidIRawElementProviderSimple, out var simplePtr);
        if (hrQi < 0 || simplePtr == 0)
        {
            variant = default;
            return hrQi;
        }

        IRawElementProviderSimple? simple = null;
        try
        {
            simple = Win32UiaNative.WrapComInterface<IRawElementProviderSimple>(simplePtr);
            return simple.GetPropertyValue(propertyId, out variant);
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(simple);
            _ = Marshal.Release(simplePtr);
        }
    }

    /// <summary>Reads <c>get_BoundingRectangle</c> on a fragment COM pointer (pass <c>0</c> for root).</summary>
    public int GetBoundingRectangle(nint fragmentPtr, out UiaRect rect)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (fragmentPtr == 0)
        {
            return _rootFragment!.get_BoundingRectangle(out rect);
        }

        var frag = Win32UiaNative.WrapComInterface<IRawElementProviderFragment>(fragmentPtr);
        try
        {
            return frag.get_BoundingRectangle(out rect);
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(frag);
        }
    }

    /// <summary>Reads and frees the <c>SAFEARRAY</c> returned by <c>GetRuntimeId</c> (pass <c>0</c> for root).</summary>
    public int[]? GetRuntimeId(nint fragmentPtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        nint psa;
        if (fragmentPtr == 0)
        {
            _ = _rootFragment!.GetRuntimeId(out psa);
        }
        else
        {
            var frag = Win32UiaNative.WrapComInterface<IRawElementProviderFragment>(fragmentPtr);
            try
            {
                _ = frag.GetRuntimeId(out psa);
            }
            finally
            {
                Win32UiaNative.ReleaseWrapper(frag);
            }
        }

        return Win32UiaNative.ReadAndDestroyIntSafeArray(psa);
    }

    /// <summary>Queries <c>UIA_InvokePatternId</c> on <paramref name="fragmentPtr"/> and returns its raw <c>IInvokeProvider*</c> COM pointer.</summary>
    public int AcquireInvokePatternPointer(nint fragmentPtr, out nint invokePtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        invokePtr = 0;
        if (fragmentPtr == 0)
        {
            return Win32UiaConstants.UiaENotSupported;
        }

        var hrQiSimple = Marshal.QueryInterface(fragmentPtr, in Win32UiaNative.IidIRawElementProviderSimple, out var simplePtr);
        if (hrQiSimple < 0 || simplePtr == 0)
        {
            return hrQiSimple;
        }

        IRawElementProviderSimple? simple = null;
        try
        {
            simple = Win32UiaNative.WrapComInterface<IRawElementProviderSimple>(simplePtr);
            return simple.GetPatternProvider(Win32UiaConstants.InvokePatternId, out invokePtr);
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(simple);
            _ = Marshal.Release(simplePtr);
        }
    }

    /// <summary>Invokes a previously acquired <c>IInvokeProvider*</c> COM pointer and returns its exact HRESULT.</summary>
    public int InvokePatternPointer(nint invokePtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (invokePtr == 0)
        {
            return Win32UiaConstants.UiaENotSupported;
        }

        var invoke = Win32UiaNative.WrapComInterface<IInvokeProvider>(invokePtr);
        try
        {
            return invoke.Invoke();
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(invoke);
        }
    }

    /// <summary>Queries <c>UIA_InvokePatternId</c> and calls <c>IInvokeProvider.Invoke()</c>, returning its exact HRESULT.</summary>
    public int InvokeFragment(nint fragmentPtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (fragmentPtr == 0)
        {
            return Win32UiaConstants.UiaENotSupported;
        }

        var hrQiSimple = Marshal.QueryInterface(fragmentPtr, in Win32UiaNative.IidIRawElementProviderSimple, out var simplePtr);
        if (hrQiSimple < 0 || simplePtr == 0)
        {
            return hrQiSimple;
        }

        IRawElementProviderSimple? simple = null;
        nint invokePtr = 0;
        IInvokeProvider? invoke = null;
        try
        {
            simple = Win32UiaNative.WrapComInterface<IRawElementProviderSimple>(simplePtr);
            var hrPat = simple.GetPatternProvider(Win32UiaConstants.InvokePatternId, out invokePtr);
            if (hrPat < 0)
            {
                return hrPat;
            }
            if (invokePtr == 0)
            {
                return Win32UiaConstants.UiaENotSupported;
            }

            invoke = Win32UiaNative.WrapComInterface<IInvokeProvider>(invokePtr);
            return invoke.Invoke();
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(invoke);
            if (invokePtr != 0) _ = Marshal.Release(invokePtr);
            Win32UiaNative.ReleaseWrapper(simple);
            _ = Marshal.Release(simplePtr);
        }
    }

    /// <summary>Calls <c>IRawElementProviderFragment.SetFocus()</c> on <paramref name="fragmentPtr"/>.</summary>
    public int SetFocus(nint fragmentPtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var frag = Win32UiaNative.WrapComInterface<IRawElementProviderFragment>(fragmentPtr);
        try
        {
            return frag.SetFocus();
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(frag);
        }
    }

    /// <summary>Calls <c>IRawElementProviderFragmentRoot.ElementProviderFromPoint(x, y)</c>.</summary>
    public nint ElementProviderFromPoint(double x, double y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = _rootFragmentRoot!.ElementProviderFromPoint(x, y, out var hitPtr);
        return hitPtr;
    }

    /// <summary>Calls <c>IRawElementProviderFragmentRoot.GetFocus()</c>.</summary>
    public nint GetFocus()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = _rootFragmentRoot!.GetFocus(out var focusPtr);
        return focusPtr;
    }

    /// <summary>Calls <c>IRawElementProviderFragment.get_FragmentRoot()</c> on <paramref name="fragmentPtr"/>.</summary>
    public nint GetFragmentRoot(nint fragmentPtr)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var frag = Win32UiaNative.WrapComInterface<IRawElementProviderFragment>(fragmentPtr);
        try
        {
            _ = frag.get_FragmentRoot(out var rootPtr);
            return rootPtr;
        }
        finally
        {
            Win32UiaNative.ReleaseWrapper(frag);
        }
    }

    /// <summary>Releases a raw COM pointer returned by navigation/query helpers.</summary>
    public static void ReleaseComPointer(nint comPtr)
    {
        if (comPtr != 0)
        {
            _ = Marshal.Release(comPtr);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Win32UiaNative.ReleaseWrapper(_rootSimple);
        _rootSimple = null;
        _rootFragment = null;
        _rootFragmentRoot = null;
        if (_rootSimplePtr != 0)
        {
            _ = Marshal.Release(_rootSimplePtr);
            _rootSimplePtr = 0;
        }
    }
}
