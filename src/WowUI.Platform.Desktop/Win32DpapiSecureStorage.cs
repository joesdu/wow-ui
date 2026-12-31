using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Pure Native-AOT Windows DPAPI (<c>crypt32.dll</c> <c>CryptProtectData</c> / <c>CryptUnprotectData</c>)
/// <see cref="ISecureStorage"/> implementation with per-application + per-user + per-namespace isolation,
/// SHA-256 envelope integrity checks, atomic temp-file swap concurrency protection, and zero external NuGet dependencies.
/// </summary>
public sealed unsafe partial class Win32DpapiSecureStorage : ISecureStorage, IDisposable
{
    private const uint CryptProtectUiForbidden = 0x1u;
    private const uint CryptProtectLocalMachine = 0x4u;
    private const byte EnvelopeVersion = 1;
    private const int HeaderLength = 14; // 4 magic + 1 ver + 1 scope + 4 keyTag + 4 cipherLen
    private const int DigestLength = 32; // trailing SHA-256 over (header + ciphertext)

    private static ReadOnlySpan<byte> EnvelopeMagic => "WSEC"u8;

    private readonly SemaphoreSlim _ioGate = new(1, 1);
    private readonly string _appId;
    private readonly string _appRootDir;
    private bool _disposed;

    /// <summary>
    /// Creates a Windows DPAPI secure credential store isolated by <paramref name="applicationId"/>.
    /// Defaults to <c>%LOCALAPPDATA%\WowUI\SecureStorage\&lt;AppHash&gt;</c>, surviving application version upgrades.
    /// </summary>
    public Win32DpapiSecureStorage(
        string? applicationId = null,
        string? rootDirectoryOverride = null,
        int maxPayloadBytes = SecureStorageDefaults.DefaultMaxPayloadBytes)
    {
        _appId = !string.IsNullOrWhiteSpace(applicationId)
            ? applicationId.Trim()
            : ResolveDefaultApplicationId();

        var appHash = ComputeShortSha256Hex(_appId);
        var baseRoot = !string.IsNullOrWhiteSpace(rootDirectoryOverride)
            ? rootDirectoryOverride!
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WowUI", "SecureStorage");
        _appRootDir = Path.Combine(baseRoot, appHash);

        Capabilities = OperatingSystem.IsWindows()
            ? new SecureStorageCapabilities(
                IsSupported: true,
                ProviderName: "Windows DPAPI (crypt32)",
                SupportsLocalMachineScope: true,
                MaxPayloadBytes: Math.Max(64, maxPayloadBytes))
            : UnsupportedSecureStorage.Instance.Capabilities;
    }

    public string ApplicationId => _appId;
    internal string StorageDirectory => _appRootDir;
    public bool IsSupported => Capabilities.IsSupported;
    public SecureStorageCapabilities Capabilities { get; }

    public async Task<SecureStorageWriteResult> SetAsync(
        string key,
        string value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (value is null)
        {
            return SecureStorageWriteResult.Fail(SecureStorageStatus.InvalidKey, "Secret value must not be null.");
        }

        var bytes = SecureStorageDefaults.StrictUtf8.GetBytes(value);
        try
        {
            return await SetBytesAsync(key, bytes, options, cancellationToken).ConfigureAwait(false);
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
            var decoded = SecureStorageDefaults.StrictUtf8.GetString(byteRes.Value);
            return SecureStorageReadResult.Ok(decoded);
        }
        catch (DecoderFallbackException)
        {
            return SecureStorageReadResult.Fail<string>(SecureStorageStatus.Corrupted, "Decrypted bytes are not valid UTF-8.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(byteRes.Value);
        }
    }

    public async Task<SecureStorageWriteResult> SetBytesAsync(
        string key,
        ReadOnlyMemory<byte> value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested)
        {
            return SecureStorageWriteResult.Fail(SecureStorageStatus.Cancelled, "Operation cancelled.");
        }
        if (!OperatingSystem.IsWindows())
        {
            return SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason ?? "Windows DPAPI requires Windows.");
        }
        if (!SecureStorageDefaults.IsValidKey(key))
        {
            return SecureStorageWriteResult.Fail(SecureStorageStatus.InvalidKey, "Credential key must be non-empty and <= 2048 characters.");
        }
        if (value.Length > Capabilities.MaxPayloadBytes)
        {
            return SecureStorageWriteResult.Fail(SecureStorageStatus.PayloadTooLarge, $"Secret exceeds MaxPayloadBytes ({Capabilities.MaxPayloadBytes}).");
        }

        var opts = options ?? SecureStorageOptions.Default;
        var entropy = BuildBoundEntropy(key, opts, out var keyTag);
        byte[] ciphertext;
        try
        {
            if (!TryDpapiProtect(value.Span, entropy, opts.Scope, out ciphertext, out var win32Err))
            {
                var status = win32Err == 5 ? SecureStorageStatus.AccessDenied : SecureStorageStatus.DecryptionFailed;
                return SecureStorageWriteResult.Fail(status, $"Windows DPAPI CryptProtectData failed (Win32Error={win32Err}).");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(entropy);
        }

        var envelope = PackEnvelope(opts.Scope, keyTag, ciphertext);
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var targetPath = ResolveEntryFilePath(key, opts, ensureDirectory: true);
            var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(tempPath, envelope, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch (IOException) { }
                }
            }
            return SecureStorageWriteResult.Ok();
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task<SecureStorageReadResult<byte[]>> GetBytesAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested)
        {
            return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Cancelled, "Operation cancelled.");
        }
        if (!OperatingSystem.IsWindows())
        {
            return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason);
        }
        if (!SecureStorageDefaults.IsValidKey(key))
        {
            return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.InvalidKey, "Invalid credential key.");
        }

        var opts = options ?? SecureStorageOptions.Default;
        var targetPath = ResolveEntryFilePath(key, opts, ensureDirectory: false);

        byte[] rawEnvelope;
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(targetPath))
            {
                return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.NotFound);
            }
            rawEnvelope = await File.ReadAllBytesAsync(targetPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ioGate.Release();
        }

        var entropy = BuildBoundEntropy(key, opts, out var expectedKeyTag);
        try
        {
            if (!TryUnpackEnvelope(rawEnvelope, opts.Scope, expectedKeyTag, Capabilities.MaxPayloadBytes + 4096, out var ciphertext, out var corruptReason))
            {
                return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Corrupted, corruptReason);
            }

            if (!TryDpapiUnprotect(ciphertext, entropy, out var plaintext, out var win32Err))
            {
                return SecureStorageReadResult.Fail<byte[]>(
                    SecureStorageStatus.DecryptionFailed,
                    $"Windows DPAPI CryptUnprotectData rejected ciphertext (Win32Error={win32Err}).");
            }

            return SecureStorageReadResult.Ok(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(entropy);
        }
    }

    public async Task<bool> DeleteAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested || !OperatingSystem.IsWindows() || !SecureStorageDefaults.IsValidKey(key))
        {
            return false;
        }

        var targetPath = ResolveEntryFilePath(key, options ?? SecureStorageOptions.Default, ensureDirectory: false);
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(targetPath)) return false;
            File.Delete(targetPath);
            return true;
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task<bool> ExistsAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested || !OperatingSystem.IsWindows() || !SecureStorageDefaults.IsValidKey(key))
        {
            return false;
        }

        var targetPath = ResolveEntryFilePath(key, options ?? SecureStorageOptions.Default, ensureDirectory: false);
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return File.Exists(targetPath);
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task<int> ClearAsync(
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested || !OperatingSystem.IsWindows())
        {
            return 0;
        }

        var nsDir = ResolveNamespaceDirectory(options ?? SecureStorageOptions.Default);
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(nsDir)) return 0;
            var files = Directory.GetFiles(nsDir, "*.wsec", SearchOption.TopDirectoryOnly);
            for (var i = 0; i < files.Length; i++)
            {
                File.Delete(files[i]);
            }
            return files.Length;
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ioGate.Dispose();
    }

    internal string ResolveEntryFilePath(string key, SecureStorageOptions options, bool ensureDirectory)
    {
        var nsDir = ResolveNamespaceDirectory(options);
        if (ensureDirectory) Directory.CreateDirectory(nsDir);
        var keyHash = ComputeFullSha256Hex(key);
        return Path.Combine(nsDir, $"{keyHash}.wsec");
    }

    private string ResolveNamespaceDirectory(SecureStorageOptions options)
    {
        var normNs = SecureStorageDefaults.NormalizeNamespace(options.ServiceNamespace);
        var scopePrefix = options.Scope == SecureStorageScope.LocalMachine ? "machine" : "user";
        return Path.Combine(_appRootDir, $"{scopePrefix}_{ComputeShortSha256Hex(normNs)}");
    }

    private byte[] BuildBoundEntropy(string key, SecureStorageOptions options, out uint keyTag)
    {
        var normNs = SecureStorageDefaults.NormalizeNamespace(options.ServiceNamespace);
        var contextText = $"WowUI.SecureStorage.v1|{_appId}|{(byte)options.Scope}|{normNs}|{key}";
        var baseHash = SHA256.HashData(Encoding.UTF8.GetBytes(contextText));
        keyTag = BinaryPrimitives.ReadUInt32LittleEndian(baseHash.AsSpan(0, 4));

        if (options.AdditionalEntropy is not { Length: > 0 } extra)
        {
            return baseHash;
        }

        var combined = new byte[baseHash.Length + extra.Length];
        Buffer.BlockCopy(baseHash, 0, combined, 0, baseHash.Length);
        Buffer.BlockCopy(extra, 0, combined, baseHash.Length, extra.Length);
        var derived = SHA256.HashData(combined);
        CryptographicOperations.ZeroMemory(combined);
        CryptographicOperations.ZeroMemory(baseHash);
        return derived;
    }

    private static byte[] PackEnvelope(SecureStorageScope scope, uint keyTag, ReadOnlySpan<byte> ciphertext)
    {
        var total = HeaderLength + ciphertext.Length + DigestLength;
        var buf = new byte[total];
        EnvelopeMagic.CopyTo(buf);
        buf[4] = EnvelopeVersion;
        buf[5] = (byte)scope;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(6, 4), keyTag);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(10, 4), ciphertext.Length);
        ciphertext.CopyTo(buf.AsSpan(HeaderLength));

        Span<byte> digest = stackalloc byte[DigestLength];
        _ = SHA256.HashData(buf.AsSpan(0, HeaderLength + ciphertext.Length), digest);
        digest.CopyTo(buf.AsSpan(HeaderLength + ciphertext.Length));
        return buf;
    }

    private static bool TryUnpackEnvelope(
        ReadOnlySpan<byte> raw,
        SecureStorageScope expectedScope,
        uint expectedKeyTag,
        int maxCipherBytes,
        out ReadOnlySpan<byte> ciphertext,
        out string? error)
    {
        ciphertext = default;
        if (raw.Length < HeaderLength + DigestLength)
        {
            error = "Encrypted credential envelope is truncated.";
            return false;
        }
        if (!raw[..4].SequenceEqual(EnvelopeMagic) || raw[4] != EnvelopeVersion)
        {
            error = "Invalid encrypted credential envelope header or version.";
            return false;
        }
        if (raw[5] != (byte)expectedScope)
        {
            error = "Credential scope mismatch.";
            return false;
        }

        var storedKeyTag = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(6, 4));
        if (storedKeyTag != expectedKeyTag)
        {
            error = "Credential key binding tag mismatch.";
            return false;
        }

        var cipherLen = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(10, 4));
        if (cipherLen < 0 || cipherLen > maxCipherBytes || raw.Length != HeaderLength + cipherLen + DigestLength)
        {
            error = "Encrypted credential length header is corrupted.";
            return false;
        }

        Span<byte> actualDigest = stackalloc byte[DigestLength];
        _ = SHA256.HashData(raw[..(HeaderLength + cipherLen)], actualDigest);
        var expectedDigest = raw.Slice(HeaderLength + cipherLen, DigestLength);
        if (!CryptographicOperations.FixedTimeEquals(actualDigest, expectedDigest))
        {
            error = "Encrypted credential SHA-256 integrity check failed (tampered or corrupted file).";
            return false;
        }

        ciphertext = raw.Slice(HeaderLength, cipherLen);
        error = null;
        return true;
    }

    [SupportedOSPlatform("windows")]
    private static bool TryDpapiProtect(
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> entropy,
        SecureStorageScope scope,
        out byte[] ciphertext,
        out int win32Error)
    {
        ciphertext = [];
        // DPAPI requires a non-null pbData pointer even for 0-length payloads
        byte dummy = 0;
        fixed (byte* pPlain = plaintext.IsEmpty ? new ReadOnlySpan<byte>(&dummy, 1) : plaintext)
        fixed (byte* pEntropy = entropy)
        {
            var inBlob = new DataBlob
            {
                CbData = (uint)plaintext.Length,
                PbData = pPlain
            };
            var entropyBlob = new DataBlob
            {
                CbData = (uint)entropy.Length,
                PbData = pEntropy
            };
            var outBlob = default(DataBlob);
            var flags = CryptProtectUiForbidden | (scope == SecureStorageScope.LocalMachine ? CryptProtectLocalMachine : 0u);

            if (!CryptProtectData(&inBlob, null, &entropyBlob, 0, 0, flags, &outBlob))
            {
                win32Error = Marshal.GetLastPInvokeError();
                return false;
            }

            try
            {
                ciphertext = new byte[outBlob.CbData];
                if (outBlob.CbData > 0 && outBlob.PbData != null)
                {
                    new ReadOnlySpan<byte>(outBlob.PbData, (int)outBlob.CbData).CopyTo(ciphertext);
                }
                win32Error = 0;
                return true;
            }
            finally
            {
                if (outBlob.PbData != null)
                {
                    _ = LocalFree((nint)outBlob.PbData);
                }
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryDpapiUnprotect(
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> entropy,
        out byte[] plaintext,
        out int win32Error)
    {
        plaintext = [];
        if (ciphertext.IsEmpty)
        {
            win32Error = 87; // ERROR_INVALID_PARAMETER
            return false;
        }

        fixed (byte* pCipher = ciphertext)
        fixed (byte* pEntropy = entropy)
        {
            var inBlob = new DataBlob
            {
                CbData = (uint)ciphertext.Length,
                PbData = pCipher
            };
            var entropyBlob = new DataBlob
            {
                CbData = (uint)entropy.Length,
                PbData = pEntropy
            };
            var outBlob = default(DataBlob);

            if (!CryptUnprotectData(&inBlob, 0, &entropyBlob, 0, 0, CryptProtectUiForbidden, &outBlob))
            {
                win32Error = Marshal.GetLastPInvokeError();
                return false;
            }

            try
            {
                plaintext = new byte[outBlob.CbData];
                if (outBlob.CbData > 0 && outBlob.PbData != null)
                {
                    var span = new Span<byte>(outBlob.PbData, (int)outBlob.CbData);
                    span.CopyTo(plaintext);
                    CryptographicOperations.ZeroMemory(span);
                }
                win32Error = 0;
                return true;
            }
            finally
            {
                if (outBlob.PbData != null)
                {
                    _ = LocalFree((nint)outBlob.PbData);
                }
            }
        }
    }

    private static string ResolveDefaultApplicationId()
    {
        var procPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(procPath))
        {
            return Path.GetFileNameWithoutExtension(procPath);
        }
        return AppDomain.CurrentDomain.FriendlyName ?? "WowUIApp";
    }

    private static string ComputeShortSha256Hex(string input)
    {
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(Encoding.UTF8.GetBytes(input), hash);
        return Convert.ToHexStringLower(hash[..12]);
    }

    private static string ComputeFullSha256Hex(string input)
    {
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(Encoding.UTF8.GetBytes(input), hash);
        return Convert.ToHexStringLower(hash);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public uint CbData;
        public byte* PbData;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(
        DataBlob* pDataIn,
        char* szDataDescr,
        DataBlob* pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        DataBlob* pDataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(
        DataBlob* pDataIn,
        nint ppszDataDescr,
        DataBlob* pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        DataBlob* pDataOut);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint hMem);
}
