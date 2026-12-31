using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using WowUI.Core;

namespace WowUI.Platform.Abstractions;

/// <summary>Protection boundary scope for encrypted <see cref="ISecureStorage"/> entries.</summary>
public enum SecureStorageScope : byte
{
    /// <summary>Bound to the currently logged-in OS user account (default).</summary>
    CurrentUser = 0,

    /// <summary>Bound to the local machine when supported by the OS provider (e.g. Windows DPAPI <c>CRYPTPROTECT_LOCAL_MACHINE</c>).</summary>
    LocalMachine = 1
}

/// <summary>Deterministic outcome classification for <see cref="ISecureStorage"/> operations (never logs plaintext).</summary>
public enum SecureStorageStatus : byte
{
    Success = 0,
    NotFound = 1,
    Corrupted = 2,
    DecryptionFailed = 3,
    AccessDenied = 4,
    Unsupported = 5,
    Cancelled = 6,
    InvalidKey = 7,
    PayloadTooLarge = 8
}

/// <summary>Runtime capability descriptor reported by an <see cref="ISecureStorage"/> implementation.</summary>
public sealed record SecureStorageCapabilities(
    bool IsSupported,
    string ProviderName,
    bool SupportsLocalMachineScope = false,
    int MaxPayloadBytes = SecureStorageDefaults.DefaultMaxPayloadBytes,
    string? UnavailableReason = null);

/// <summary>Shared limits and normalization helpers for <see cref="ISecureStorage"/>.</summary>
public static class SecureStorageDefaults
{
    /// <summary>Default maximum secret payload size (4 MiB).</summary>
    public const int DefaultMaxPayloadBytes = 4 * 1024 * 1024;

    /// <summary>Default service namespace when none is specified.</summary>
    public const string DefaultNamespace = "default";

    /// <summary>Strict UTF-8 encoding without BOM used for string credential serialization.</summary>
    public static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static string NormalizeNamespace(string? serviceNamespace)
        => string.IsNullOrWhiteSpace(serviceNamespace) ? DefaultNamespace : serviceNamespace.Trim();

    public static bool IsValidKey(string? key)
        => !string.IsNullOrWhiteSpace(key) && key.Length <= 2048;
}

/// <summary>Per-call namespace, scope, and optional entropy/rotation configuration for <see cref="ISecureStorage"/>.</summary>
public sealed record SecureStorageOptions(
    string? ServiceNamespace = null,
    SecureStorageScope Scope = SecureStorageScope.CurrentUser,
    byte[]? AdditionalEntropy = null)
{
    public static readonly SecureStorageOptions Default = new();
}

/// <summary>Result of writing a secret to <see cref="ISecureStorage"/>.</summary>
public readonly record struct SecureStorageWriteResult(
    SecureStorageStatus Status,
    string? DiagnosticMessage = null)
{
    public bool Succeeded => Status == SecureStorageStatus.Success;

    public static SecureStorageWriteResult Ok() => new(SecureStorageStatus.Success);

    public static SecureStorageWriteResult Fail(SecureStorageStatus status, string message)
        => new(status, message);

    public override string ToString()
        => DiagnosticMessage is null ? Status.ToString() : $"{Status}: {DiagnosticMessage}";
}

/// <summary>
/// Result of reading a secret from <see cref="ISecureStorage"/>.
/// <see cref="ToString"/> intentionally redacts <see cref="Value"/> so logging a result never leaks plaintext credentials.
/// </summary>
public readonly record struct SecureStorageReadResult<T>(
    SecureStorageStatus Status,
    T? Value = default,
    string? DiagnosticMessage = null)
{
    public bool Succeeded => Status == SecureStorageStatus.Success;

    public override string ToString()
        => Succeeded
            ? "Success ([REDACTED])"
            : (DiagnosticMessage is null ? Status.ToString() : $"{Status}: {DiagnosticMessage}");
}

/// <summary>Non-generic factory helpers for <see cref="SecureStorageReadResult{T}"/>.</summary>
public static class SecureStorageReadResult
{
    public static SecureStorageReadResult<T> Ok<T>(T value) => new(SecureStorageStatus.Success, value);

    public static SecureStorageReadResult<T> Fail<T>(SecureStorageStatus status, string? message = null)
        => new(status, default, message);
}

/// <summary>
/// Cross-platform OS-backed encrypted credential storage contract (Windows DPAPI, macOS Keychain,
/// Linux Secret Service, or deterministic <see cref="InMemorySecureStorage"/> in headless tests).
/// Implementations MUST NEVER silently fall back to plaintext files when OS encryption is unavailable.
/// </summary>
public interface ISecureStorage
{
    /// <summary>True when OS-backed encrypted credential storage is available on the current runtime.</summary>
    bool IsSupported { get; }

    /// <summary>Detailed capability probe for the active platform provider.</summary>
    SecureStorageCapabilities Capabilities { get; }

    /// <summary>Encrypts and persists UTF-8 <paramref name="value"/> under <paramref name="key"/>.</summary>
    Task<SecureStorageWriteResult> SetAsync(
        string key,
        string value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Reads and decrypts the UTF-8 string stored under <paramref name="key"/>.</summary>
    Task<SecureStorageReadResult<string>> GetAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Encrypts and persists raw binary <paramref name="value"/> under <paramref name="key"/>.</summary>
    Task<SecureStorageWriteResult> SetBytesAsync(
        string key,
        ReadOnlyMemory<byte> value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Reads and decrypts a defensive copy of the byte array stored under <paramref name="key"/>.</summary>
    Task<SecureStorageReadResult<byte[]>> GetBytesAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes <paramref name="key"/> if present; returns <see langword="false"/> without throwing when absent.</summary>
    Task<bool> DeleteAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Returns <see langword="true"/> when an encrypted entry exists for <paramref name="key"/>.</summary>
    Task<bool> ExistsAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Removes all entries belonging to <paramref name="options"/>'s <see cref="SecureStorageOptions.ServiceNamespace"/>.</summary>
    Task<int> ClearAsync(
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Explicit non-plaintext fallback <see cref="ISecureStorage"/> for environments without an OS credential store.
/// Always reports <see cref="IsSupported"/> = <see langword="false"/> and returns <see cref="SecureStorageStatus.Unsupported"/>.
/// </summary>
public sealed class UnsupportedSecureStorage(string? reason = null) : ISecureStorage
{
    public static readonly UnsupportedSecureStorage Instance = new();

    public bool IsSupported => false;

    public SecureStorageCapabilities Capabilities { get; } = new(
        IsSupported: false,
        ProviderName: "None",
        SupportsLocalMachineScope: false,
        MaxPayloadBytes: 0,
        UnavailableReason: reason ?? "OS-backed encrypted credential storage is not available on this platform/environment; plaintext fallback is refused.");

    public Task<SecureStorageWriteResult> SetAsync(
        string key,
        string value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason!));

    public Task<SecureStorageReadResult<string>> GetAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(SecureStorageReadResult.Fail<string>(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason));

    public Task<SecureStorageWriteResult> SetBytesAsync(
        string key,
        ReadOnlyMemory<byte> value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason!));

    public Task<SecureStorageReadResult<byte[]>> GetBytesAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason));

    public Task<bool> DeleteAsync(string key, SecureStorageOptions? options = null, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public Task<bool> ExistsAsync(string key, SecureStorageOptions? options = null, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public Task<int> ClearAsync(SecureStorageOptions? options = null, CancellationToken cancellationToken = default)
        => Task.FromResult(0);
}

/// <summary>
/// Thread-safe in-memory <see cref="ISecureStorage"/> for deterministic headless unit tests.
/// Stores defensive AES-GCM-like / entropy-tagged copies in RAM and supports corruption injection for resilience tests.
/// </summary>
public sealed class InMemorySecureStorage : ISecureStorage
{
    private sealed record StoredSlot(byte[] PayloadCopy, byte[] EntropyHash, bool IsCorrupted);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, StoredSlot> _entries = new(StringComparer.Ordinal);

    public InMemorySecureStorage(int maxPayloadBytes = SecureStorageDefaults.DefaultMaxPayloadBytes)
    {
        Capabilities = new SecureStorageCapabilities(
            IsSupported: true,
            ProviderName: "HeadlessMemory",
            SupportsLocalMachineScope: true,
            MaxPayloadBytes: Math.Max(64, maxPayloadBytes));
    }

    public bool IsSupported => Capabilities.IsSupported;
    public SecureStorageCapabilities Capabilities { get; set; }

    public Task<SecureStorageWriteResult> SetAsync(
        string key,
        string value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (value is null)
        {
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.InvalidKey, "Secret value must not be null (use empty string or DeleteAsync)."));
        }

        var bytes = SecureStorageDefaults.StrictUtf8.GetBytes(value);
        try
        {
            return SetBytesAsync(key, bytes, options, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public async Task<SecureStorageReadResult<string>> GetAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var byteRes = await GetBytesAsync(key, options, cancellationToken).ConfigureAwait(false);
        if (!byteRes.Succeeded || byteRes.Value is null)
        {
            return SecureStorageReadResult.Fail<string>(byteRes.Status, byteRes.DiagnosticMessage);
        }

        try
        {
            var str = SecureStorageDefaults.StrictUtf8.GetString(byteRes.Value);
            return SecureStorageReadResult.Ok(str);
        }
        catch (DecoderFallbackException)
        {
            return SecureStorageReadResult.Fail<string>(SecureStorageStatus.Corrupted, "Stored secret bytes are not valid UTF-8.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(byteRes.Value);
        }
    }

    public Task<SecureStorageWriteResult> SetBytesAsync(
        string key,
        ReadOnlyMemory<byte> value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.Cancelled, "Operation cancelled."));
        }
        if (!IsSupported)
        {
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason ?? "Unsupported."));
        }
        if (!SecureStorageDefaults.IsValidKey(key))
        {
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.InvalidKey, "Credential key must be non-empty and <= 2048 characters."));
        }
        if (value.Length > Capabilities.MaxPayloadBytes)
        {
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.PayloadTooLarge, $"Secret exceeds MaxPayloadBytes ({Capabilities.MaxPayloadBytes})."));
        }

        var opts = options ?? SecureStorageOptions.Default;
        var compositeKey = BuildCompositeKey(key, opts);
        var entropyHash = ComputeEntropyTag(opts);

        lock (_gate)
        {
            _entries[compositeKey] = new StoredSlot(value.ToArray(), entropyHash, IsCorrupted: false);
        }
        return Task.FromResult(SecureStorageWriteResult.Ok());
    }

    public Task<SecureStorageReadResult<byte[]>> GetBytesAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Cancelled, "Operation cancelled."));
        }
        if (!IsSupported)
        {
            return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason));
        }
        if (!SecureStorageDefaults.IsValidKey(key))
        {
            return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.InvalidKey, "Invalid credential key."));
        }

        var opts = options ?? SecureStorageOptions.Default;
        var compositeKey = BuildCompositeKey(key, opts);
        var expectedEntropy = ComputeEntropyTag(opts);

        lock (_gate)
        {
            if (!_entries.TryGetValue(compositeKey, out var slot))
            {
                return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.NotFound));
            }
            if (slot.IsCorrupted)
            {
                return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Corrupted, "Stored credential entry is corrupted."));
            }
            if (!CryptographicOperations.FixedTimeEquals(slot.EntropyHash, expectedEntropy))
            {
                return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.DecryptionFailed, "AdditionalEntropy mismatch during decryption."));
            }

            return Task.FromResult(SecureStorageReadResult.Ok(slot.PayloadCopy.ToArray()));
        }
    }

    public Task<bool> DeleteAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !IsSupported || !SecureStorageDefaults.IsValidKey(key))
        {
            return Task.FromResult(false);
        }

        var compositeKey = BuildCompositeKey(key, options ?? SecureStorageOptions.Default);
        lock (_gate)
        {
            if (_entries.Remove(compositeKey, out var removed))
            {
                CryptographicOperations.ZeroMemory(removed.PayloadCopy);
                return Task.FromResult(true);
            }
            return Task.FromResult(false);
        }
    }

    public Task<bool> ExistsAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !IsSupported || !SecureStorageDefaults.IsValidKey(key))
        {
            return Task.FromResult(false);
        }

        var compositeKey = BuildCompositeKey(key, options ?? SecureStorageOptions.Default);
        lock (_gate)
        {
            return Task.FromResult(_entries.ContainsKey(compositeKey));
        }
    }

    public Task<int> ClearAsync(
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !IsSupported)
        {
            return Task.FromResult(0);
        }

        var opts = options ?? SecureStorageOptions.Default;
        var prefix = $"{(byte)opts.Scope}|{SecureStorageDefaults.NormalizeNamespace(opts.ServiceNamespace)}|";
        var removedCount = 0;

        lock (_gate)
        {
            var keysToRemove = new List<string>();
            foreach (var k in _entries.Keys)
            {
                if (k.StartsWith(prefix, StringComparison.Ordinal)) keysToRemove.Add(k);
            }
            for (var i = 0; i < keysToRemove.Count; i++)
            {
                if (_entries.Remove(keysToRemove[i], out var slot))
                {
                    CryptographicOperations.ZeroMemory(slot.PayloadCopy);
                    removedCount++;
                }
            }
        }
        return Task.FromResult(removedCount);
    }

    /// <summary>Marks an existing entry as corrupted to deterministically test corruption handling.</summary>
    public bool CorruptEntryForTesting(string key, SecureStorageOptions? options = null)
    {
        var compositeKey = BuildCompositeKey(key, options ?? SecureStorageOptions.Default);
        lock (_gate)
        {
            if (!_entries.TryGetValue(compositeKey, out var slot)) return false;
            _entries[compositeKey] = slot with { IsCorrupted = true };
            return true;
        }
    }

    private static string BuildCompositeKey(string key, SecureStorageOptions options)
        => $"{(byte)options.Scope}|{SecureStorageDefaults.NormalizeNamespace(options.ServiceNamespace)}|{key}";

    private static byte[] ComputeEntropyTag(SecureStorageOptions options)
        => SHA256.HashData(options.AdditionalEntropy ?? []);
}

/// <summary>Arena-scoped ambient registry for <see cref="ISecureStorage"/>.</summary>
public static class SecureStorageAmbient
{
    private static readonly ConditionalWeakTable<NodeArena, ISecureStorage> Stores = [];

    public static IDisposable Register(NodeArena arena, ISecureStorage storage)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(storage);
        Stores.AddOrUpdate(arena, storage);
        return new ActionDisposable(() =>
        {
            if (Stores.TryGetValue(arena, out var cur) && ReferenceEquals(cur, storage))
            {
                Stores.Remove(arena);
            }
        });
    }

    public static ISecureStorage? TryGet(NodeArena? arena)
        => arena is not null && Stores.TryGetValue(arena, out var s) ? s : null;
}
