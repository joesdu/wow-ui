using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Pure Native-AOT macOS Keychain (<c>Security.framework</c> <c>SecItemAdd</c> / <c>SecItemCopyMatching</c> /
/// <c>SecItemUpdate</c> / <c>SecItemDelete</c>) <see cref="ISecureStorage"/> implementation using <c>[LibraryImport]</c>.
/// Never falls back to plaintext files when Keychain access is unavailable or denied.
/// </summary>
public sealed unsafe partial class MacOsKeychainSecureStorage : ISecureStorage
{
    private const string SecurityFramework = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundationFramework = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private const int ErrSecSuccess = 0;
    private const int ErrSecDuplicateItem = -25299;
    private const int ErrSecItemNotFound = -25300;
    private const int ErrSecAuthFailed = -25293;
    private const int ErrSecInteractionNotAllowed = -25308;

    private readonly Lock _gate = new();
    private readonly string _appId;

    public MacOsKeychainSecureStorage(string? applicationId = null)
    {
        _appId = string.IsNullOrWhiteSpace(applicationId) ? "dev.wowui.app" : applicationId.Trim();
        Capabilities = OperatingSystem.IsMacOS()
            ? new SecureStorageCapabilities(
                IsSupported: true,
                ProviderName: "macOS Keychain (Security.framework)",
                SupportsLocalMachineScope: false,
                MaxPayloadBytes: 64 * 1024)
            : UnsupportedSecureStorage.Instance.Capabilities;
    }

    public bool IsSupported => Capabilities.IsSupported;
    public SecureStorageCapabilities Capabilities { get; }

    public Task<SecureStorageWriteResult> SetAsync(
        string key,
        string value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (value is null)
        {
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.InvalidKey, "Value must not be null."));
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
        var res = await GetBytesAsync(key, options, cancellationToken).ConfigureAwait(false);
        if (!res.Succeeded || res.Value is null)
        {
            return SecureStorageReadResult.Fail<string>(res.Status, res.DiagnosticMessage);
        }
        try
        {
            return SecureStorageReadResult.Ok(SecureStorageDefaults.StrictUtf8.GetString(res.Value));
        }
        catch (System.Text.DecoderFallbackException)
        {
            return SecureStorageReadResult.Fail<string>(SecureStorageStatus.Corrupted, "Secret bytes are not valid UTF-8.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(res.Value);
        }
    }

    public Task<SecureStorageWriteResult> SetBytesAsync(
        string key,
        ReadOnlyMemory<byte> value,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.Cancelled, "Cancelled."));
        if (!OperatingSystem.IsMacOS())
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, "macOS Keychain requires macOS."));
        if (!SecureStorageDefaults.IsValidKey(key))
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.InvalidKey, "Invalid key."));
        if (value.Length > Capabilities.MaxPayloadBytes)
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.PayloadTooLarge, "Payload exceeds Keychain limit."));

        var opts = options ?? SecureStorageOptions.Default;
        if (opts.Scope == SecureStorageScope.LocalMachine)
        {
            return Task.FromResult(SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, "macOS Keychain service targets CurrentUser login keychain only."));
        }

        var serviceName = BuildServiceName(opts);
        var wrapped = SecureStorageDefaults.WrapWithOptionalEntropy(value.Span, opts.AdditionalEntropy, $"{serviceName}:{key}");
        try
        {
            lock (_gate)
            {
                return Task.FromResult(WriteKeychainItem(serviceName, key, wrapped));
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrapped);
        }
    }

    public Task<SecureStorageReadResult<byte[]>> GetBytesAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Cancelled));
        if (!OperatingSystem.IsMacOS())
            return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Unsupported, "macOS Keychain requires macOS."));
        if (!SecureStorageDefaults.IsValidKey(key))
            return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.InvalidKey));

        var opts = options ?? SecureStorageOptions.Default;
        var serviceName = BuildServiceName(opts);
        SecureStorageReadResult<byte[]> rawRes;
        lock (_gate)
        {
            rawRes = ReadKeychainItem(serviceName, key);
        }
        if (!rawRes.Succeeded || rawRes.Value is null)
        {
            return Task.FromResult(rawRes);
        }

        try
        {
            if (!SecureStorageDefaults.TryUnwrapOptionalEntropy(
                    rawRes.Value,
                    opts.AdditionalEntropy,
                    $"{serviceName}:{key}",
                    out var plain,
                    out var failStatus) || plain is null)
            {
                return Task.FromResult(SecureStorageReadResult.Fail<byte[]>(failStatus, "AdditionalEntropy verification failed."));
            }
            return Task.FromResult(SecureStorageReadResult.Ok(plain));
        }
        finally
        {
            if (!ReferenceEquals(rawRes.Value, null) && opts.AdditionalEntropy is { Length: > 0 })
            {
                CryptographicOperations.ZeroMemory(rawRes.Value);
            }
        }
    }

    public Task<bool> DeleteAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !OperatingSystem.IsMacOS() || !SecureStorageDefaults.IsValidKey(key))
            return Task.FromResult(false);

        var opts = options ?? SecureStorageOptions.Default;
        lock (_gate)
        {
            return Task.FromResult(DeleteKeychainItem(BuildServiceName(opts), key));
        }
    }

    public async Task<bool> ExistsAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var res = await GetBytesAsync(key, options, cancellationToken).ConfigureAwait(false);
        if (res.Value is not null) CryptographicOperations.ZeroMemory(res.Value);
        return res.Succeeded;
    }

    public Task<int> ClearAsync(
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !OperatingSystem.IsMacOS())
            return Task.FromResult(0);

        var opts = options ?? SecureStorageOptions.Default;
        lock (_gate)
        {
            return Task.FromResult(DeleteKeychainItem(BuildServiceName(opts), accountKey: null) ? 1 : 0);
        }
    }

    internal string BuildServiceName(SecureStorageOptions options)
        => $"{_appId}.{SecureStorageDefaults.NormalizeNamespace(options.ServiceNamespace)}";

    [SupportedOSPlatform("macos")]
    private static SecureStorageWriteResult WriteKeychainItem(string service, string account, ReadOnlySpan<byte> secret)
    {
        if (!TryResolveSecSymbols(out var symbols))
        {
            return SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, "Could not resolve Security.framework symbols.");
        }

        var cfService = CreateCfString(service);
        var cfAccount = CreateCfString(account);
        byte dummy = 0;
        nint cfData;
        fixed (byte* pBytes = secret.IsEmpty ? new ReadOnlySpan<byte>(&dummy, 1) : secret)
        {
            cfData = CFDataCreate(0, pBytes, secret.Length);
        }

        var query = CFDictionaryCreateMutable(0, 4, symbols.KeyCallBacksAddr, symbols.ValueCallBacksAddr);
        try
        {
            CFDictionarySetValue(query, symbols.KSecClass, symbols.KSecClassGenericPassword);
            CFDictionarySetValue(query, symbols.KSecAttrService, cfService);
            CFDictionarySetValue(query, symbols.KSecAttrAccount, cfAccount);
            CFDictionarySetValue(query, symbols.KSecValueData, cfData);

            var status = SecItemAdd(query, 0);
            if (status == ErrSecDuplicateItem)
            {
                var match = CFDictionaryCreateMutable(0, 3, symbols.KeyCallBacksAddr, symbols.ValueCallBacksAddr);
                var update = CFDictionaryCreateMutable(0, 1, symbols.KeyCallBacksAddr, symbols.ValueCallBacksAddr);
                try
                {
                    CFDictionarySetValue(match, symbols.KSecClass, symbols.KSecClassGenericPassword);
                    CFDictionarySetValue(match, symbols.KSecAttrService, cfService);
                    CFDictionarySetValue(match, symbols.KSecAttrAccount, cfAccount);
                    CFDictionarySetValue(update, symbols.KSecValueData, cfData);
                    status = SecItemUpdate(match, update);
                }
                finally
                {
                    CFRelease(update);
                    CFRelease(match);
                }
            }

            return status switch
            {
                ErrSecSuccess => SecureStorageWriteResult.Ok(),
                ErrSecAuthFailed or ErrSecInteractionNotAllowed => SecureStorageWriteResult.Fail(SecureStorageStatus.AccessDenied, $"Keychain denied access ({status})."),
                _ => SecureStorageWriteResult.Fail(SecureStorageStatus.DecryptionFailed, $"Keychain OSStatus={status}.")
            };
        }
        finally
        {
            CFRelease(query);
            if (cfData != 0) CFRelease(cfData);
            if (cfAccount != 0) CFRelease(cfAccount);
            if (cfService != 0) CFRelease(cfService);
        }
    }

    [SupportedOSPlatform("macos")]
    private static SecureStorageReadResult<byte[]> ReadKeychainItem(string service, string account)
    {
        if (!TryResolveSecSymbols(out var symbols))
        {
            return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Unsupported, "Could not resolve Security.framework symbols.");
        }

        var cfService = CreateCfString(service);
        var cfAccount = CreateCfString(account);
        var query = CFDictionaryCreateMutable(0, 5, symbols.KeyCallBacksAddr, symbols.ValueCallBacksAddr);
        nint resultData = 0;
        try
        {
            CFDictionarySetValue(query, symbols.KSecClass, symbols.KSecClassGenericPassword);
            CFDictionarySetValue(query, symbols.KSecAttrService, cfService);
            CFDictionarySetValue(query, symbols.KSecAttrAccount, cfAccount);
            CFDictionarySetValue(query, symbols.KSecReturnData, symbols.KCFBooleanTrue);
            CFDictionarySetValue(query, symbols.KSecMatchLimit, symbols.KSecMatchLimitOne);

            var status = SecItemCopyMatching(query, &resultData);
            if (status == ErrSecItemNotFound)
            {
                return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.NotFound);
            }
            if (status != ErrSecSuccess || resultData == 0)
            {
                var mapped = status is ErrSecAuthFailed or ErrSecInteractionNotAllowed
                    ? SecureStorageStatus.AccessDenied
                    : SecureStorageStatus.DecryptionFailed;
                return SecureStorageReadResult.Fail<byte[]>(mapped, $"Keychain OSStatus={status}.");
            }

            var len = (int)CFDataGetLength(resultData);
            var ptr = CFDataGetBytePtr(resultData);
            var bytes = new byte[Math.Max(0, len)];
            if (len > 0 && ptr != null)
            {
                new ReadOnlySpan<byte>(ptr, len).CopyTo(bytes);
            }
            return SecureStorageReadResult.Ok(bytes);
        }
        finally
        {
            if (resultData != 0) CFRelease(resultData);
            CFRelease(query);
            if (cfAccount != 0) CFRelease(cfAccount);
            if (cfService != 0) CFRelease(cfService);
        }
    }

    [SupportedOSPlatform("macos")]
    private static bool DeleteKeychainItem(string service, string? accountKey)
    {
        if (!TryResolveSecSymbols(out var symbols)) return false;

        var cfService = CreateCfString(service);
        var cfAccount = accountKey is not null ? CreateCfString(accountKey) : 0;
        var query = CFDictionaryCreateMutable(0, 4, symbols.KeyCallBacksAddr, symbols.ValueCallBacksAddr);
        try
        {
            CFDictionarySetValue(query, symbols.KSecClass, symbols.KSecClassGenericPassword);
            CFDictionarySetValue(query, symbols.KSecAttrService, cfService);
            if (cfAccount != 0)
            {
                CFDictionarySetValue(query, symbols.KSecAttrAccount, cfAccount);
            }
            else if (symbols.KSecMatchLimit != 0 && symbols.KSecMatchLimitAll != 0)
            {
                // On macOS, SecItemDelete deletes only the first match unless kSecMatchLimitAll is specified.
                CFDictionarySetValue(query, symbols.KSecMatchLimit, symbols.KSecMatchLimitAll);
            }
            return SecItemDelete(query) == ErrSecSuccess;
        }
        finally
        {
            CFRelease(query);
            if (cfAccount != 0) CFRelease(cfAccount);
            if (cfService != 0) CFRelease(cfService);
        }
    }

    [SupportedOSPlatform("macos")]
    private static nint CreateCfString(string text)
    {
        fixed (char* pChars = text)
        {
            return CFStringCreateWithCharacters(0, pChars, text.Length);
        }
    }

    private readonly record struct SecSymbols(
        nint KSecClass,
        nint KSecClassGenericPassword,
        nint KSecAttrService,
        nint KSecAttrAccount,
        nint KSecValueData,
        nint KSecReturnData,
        nint KSecMatchLimit,
        nint KSecMatchLimitOne,
        nint KSecMatchLimitAll,
        nint KCFBooleanTrue,
        nint KeyCallBacksAddr,
        nint ValueCallBacksAddr);

    [SupportedOSPlatform("macos")]
    private static bool TryResolveSecSymbols(out SecSymbols symbols)
    {
        symbols = default;
        if (!NativeLibrary.TryLoad(SecurityFramework, out var secLib)
            || !NativeLibrary.TryLoad(CoreFoundationFramework, out var cfLib))
        {
            return false;
        }

        static nint DerefGlobal(nint lib, string sym)
            => NativeLibrary.TryGetExport(lib, sym, out var addr) && addr != 0 ? *(nint*)addr : 0;

        static nint ExportAddr(nint lib, string sym)
            => NativeLibrary.TryGetExport(lib, sym, out var addr) ? addr : 0;

        symbols = new SecSymbols(
            DerefGlobal(secLib, "kSecClass"),
            DerefGlobal(secLib, "kSecClassGenericPassword"),
            DerefGlobal(secLib, "kSecAttrService"),
            DerefGlobal(secLib, "kSecAttrAccount"),
            DerefGlobal(secLib, "kSecValueData"),
            DerefGlobal(secLib, "kSecReturnData"),
            DerefGlobal(secLib, "kSecMatchLimit"),
            DerefGlobal(secLib, "kSecMatchLimitOne"),
            DerefGlobal(secLib, "kSecMatchLimitAll"),
            DerefGlobal(cfLib, "kCFBooleanTrue"),
            ExportAddr(cfLib, "kCFTypeDictionaryKeyCallBacks"),
            ExportAddr(cfLib, "kCFTypeDictionaryValueCallBacks"));

        return symbols.KSecClass != 0 && symbols.KSecClassGenericPassword != 0 && symbols.KSecValueData != 0;
    }

    [LibraryImport(SecurityFramework)]
    private static partial int SecItemAdd(nint attributes, nint result);

    [LibraryImport(SecurityFramework)]
    private static partial int SecItemCopyMatching(nint query, nint* result);

    [LibraryImport(SecurityFramework)]
    private static partial int SecItemUpdate(nint query, nint attributesToUpdate);

    [LibraryImport(SecurityFramework)]
    private static partial int SecItemDelete(nint query);

    [LibraryImport(CoreFoundationFramework)]
    private static partial nint CFDictionaryCreateMutable(nint allocator, nint capacity, nint keyCallBacks, nint valueCallBacks);

    [LibraryImport(CoreFoundationFramework)]
    private static partial void CFDictionarySetValue(nint theDict, nint key, nint value);

    [LibraryImport(CoreFoundationFramework)]
    private static partial nint CFStringCreateWithCharacters(nint alloc, char* chars, nint numChars);

    [LibraryImport(CoreFoundationFramework)]
    private static partial nint CFDataCreate(nint allocator, byte* bytes, nint length);

    [LibraryImport(CoreFoundationFramework)]
    private static partial nint CFDataGetLength(nint theData);

    [LibraryImport(CoreFoundationFramework)]
    private static partial byte* CFDataGetBytePtr(nint theData);

    [LibraryImport(CoreFoundationFramework)]
    private static partial void CFRelease(nint cf);
}
