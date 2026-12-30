using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>Bridges the drawable's presentation callback without retaining a managed closure in Metal.</summary>
internal static unsafe class MetalPresentation
{
    private static readonly ConcurrentDictionary<nint, TaskCompletionSource> Pending = new();
    private static readonly nint Handler = CreateHandler();

    internal static void Observe(nint drawable)
    {
        Pending[drawable] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjCRuntime.SendVoid(drawable, ObjCRuntime.Sel("addPresentedHandler:"), Handler);
    }

    internal static bool Wait(nint drawable)
        => Pending.TryGetValue(drawable, out var completion) && completion.Task.Wait(TimeSpan.FromSeconds(1));

    internal static void Forget(nint drawable) => Pending.TryRemove(drawable, out _);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Presented(nint block, nint drawable)
    {
        if (Pending.TryGetValue(drawable, out var completion)) completion.TrySetResult();
    }

    private static nint CreateHandler()
    {
        // Global, capture-free Objective-C block. The descriptor and literal must outlive every drawable.
        var data = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(MetalPresentation), 6 * sizeof(nint));
        var system = NativeLibrary.Load("/usr/lib/libSystem.B.dylib");
        data[0] = NativeLibrary.GetExport(system, "_NSConcreteGlobalBlock");
        data[1] = 1 << 28; // BLOCK_IS_GLOBAL, reserved = 0
        data[2] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&Presented;
        data[3] = (nint)(data + 4);
        data[4] = 0;
        data[5] = 4 * sizeof(nint);
        return (nint)data;
    }
}
