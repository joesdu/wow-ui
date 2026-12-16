using System.Runtime.InteropServices;
using System.Text;

namespace WowUI.Rendering.Impeller;

/// <summary>
/// Zero-dependency Native AOT OpenGL ES / EGL procedure loader binding <c>libEGL.so.1</c> / <c>libEGL.so</c>
/// (<c>eglGetProcAddress</c>) with optional core-symbol fallback to <c>libGLESv2.so.2</c> / <c>libGLESv2.so</c>.
/// </summary>
public sealed unsafe class OpenGlesProcLoader : IDisposable
{
    private static readonly string[] s_defaultEglLibraryNames = ["libEGL.so.1", "libEGL.so"];
    private static readonly string[] s_defaultGlesLibraryNames = ["libGLESv2.so.2", "libGLESv2.so", "libGLESv3.so"];

    private readonly nint _eglModule;
    private readonly nint _glesModule;
    private readonly bool _ownsModules;
    private readonly delegate* unmanaged[Cdecl]<byte*, nint> _eglGetProcAddress;
    private readonly Func<string, nint>? _managedResolver;
    private bool _disposed;

    /// <summary>Ordered shared-library names probed when loading EGL.</summary>
    public static IReadOnlyList<string> DefaultEglLibraryNames => s_defaultEglLibraryNames;

    /// <summary>Ordered shared-library names probed as a fallback for core OpenGL ES exports.</summary>
    public static IReadOnlyList<string> DefaultGlesLibraryNames => s_defaultGlesLibraryNames;

    /// <summary>Name of the loaded EGL library, or <c>"custom"</c> when created from a custom resolver.</summary>
    public string LoadedEglLibraryName { get; }

    /// <summary>Loads <c>libEGL.so.1</c> (or <c>libEGL.so</c>) and binds <c>eglGetProcAddress</c>.</summary>
    public OpenGlesProcLoader()
    {
        if (!TryLoadAny(s_defaultEglLibraryNames, out var eglModule, out var loadedName))
        {
            throw new DllNotFoundException(
                "Unable to load libEGL.so.1 or libEGL.so. Ensure EGL / OpenGL ES drivers are installed.");
        }

        try
        {
            var procPtr = NativeLibrary.GetExport(eglModule, "eglGetProcAddress");
            _eglModule = eglModule;
            _ownsModules = true;
            _eglGetProcAddress = (delegate* unmanaged[Cdecl]<byte*, nint>)procPtr;
            LoadedEglLibraryName = loadedName;

            // Optional fallback handle for core GLES exports on EGL implementations that only resolve extensions via eglGetProcAddress.
            _ = TryLoadAny(s_defaultGlesLibraryNames, out _glesModule, out _);
        }
        catch
        {
            NativeLibrary.Free(eglModule);
            throw;
        }
    }

    private OpenGlesProcLoader(nint eglModule, nint glesModule, bool ownsModules, nint eglGetProcAddressPtr, string loadedName)
    {
        _eglModule = eglModule;
        _glesModule = glesModule;
        _ownsModules = ownsModules;
        _eglGetProcAddress = (delegate* unmanaged[Cdecl]<byte*, nint>)eglGetProcAddressPtr;
        LoadedEglLibraryName = loadedName;
    }

    private OpenGlesProcLoader(Func<string, nint> managedResolver, string label)
    {
        _managedResolver = managedResolver;
        LoadedEglLibraryName = label;
    }

    /// <summary>Attempts to load EGL and bind <c>eglGetProcAddress</c> without throwing when unavailable.</summary>
    public static bool TryCreate(out OpenGlesProcLoader? loader)
    {
        if (!TryLoadAny(s_defaultEglLibraryNames, out var eglModule, out var loadedName))
        {
            loader = null;
            return false;
        }

        if (!NativeLibrary.TryGetExport(eglModule, "eglGetProcAddress", out var procPtr) || procPtr == 0)
        {
            NativeLibrary.Free(eglModule);
            loader = null;
            return false;
        }

        _ = TryLoadAny(s_defaultGlesLibraryNames, out var glesModule, out _);
        loader = new OpenGlesProcLoader(eglModule, glesModule, ownsModules: true, procPtr, loadedName);
        return true;
    }

    /// <summary>Creates a loader backed by an externally supplied procedure resolver (for tests or platform hosts).</summary>
    public static OpenGlesProcLoader FromProcResolver(Func<string, nint> procResolver, string label = "custom")
    {
        ArgumentNullException.ThrowIfNull(procResolver);
        return new OpenGlesProcLoader(procResolver, string.IsNullOrWhiteSpace(label) ? "custom" : label);
    }

    /// <summary>Resolves an OpenGL ES entry point by ASCII procedure name via <c>eglGetProcAddress</c> (with GLES export fallback).</summary>
    public nint GetProcAddress(string procName)
    {
        ArgumentException.ThrowIfNullOrEmpty(procName);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_managedResolver is not null)
        {
            return _managedResolver(procName);
        }

        nint result;
        var maxBytes = Encoding.ASCII.GetByteCount(procName) + 1;
        if (maxBytes <= 128)
        {
            Span<byte> buf = stackalloc byte[maxBytes];
            var written = Encoding.ASCII.GetBytes(procName.AsSpan(), buf);
            buf[written] = 0;
            fixed (byte* p = buf)
            {
                result = _eglGetProcAddress(p);
            }
        }
        else
        {
            var heap = new byte[maxBytes];
            var len = Encoding.ASCII.GetBytes(procName, 0, procName.Length, heap, 0);
            heap[len] = 0;
            fixed (byte* p = heap)
            {
                result = _eglGetProcAddress(p);
            }
        }

        if (result == 0 && _glesModule != 0 && NativeLibrary.TryGetExport(_glesModule, procName, out var fallback))
        {
            return fallback;
        }

        return result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsModules)
        {
            if (_glesModule != 0)
            {
                NativeLibrary.Free(_glesModule);
            }
            if (_eglModule != 0)
            {
                NativeLibrary.Free(_eglModule);
            }
        }
    }

    private static bool TryLoadAny(string[] candidates, out nint handle, out string loadedName)
    {
        for (var i = 0; i < candidates.Length; i++)
        {
            var candidate = candidates[i];
            if (NativeLibrary.TryLoad(candidate, out handle))
            {
                loadedName = candidate;
                return true;
            }
        }

        handle = 0;
        loadedName = string.Empty;
        return false;
    }
}
