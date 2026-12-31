using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>
/// Native-AOT Linux freedesktop Secret Service (<c>libsecret</c> / <c>secret-tool</c> over D-Bus)
/// <see cref="ISecureStorage"/> implementation. Passes secret payloads strictly via stdin/stdout pipes
/// (never via process command-line arguments) and refuses plaintext file fallback when no keyring daemon is active.
/// </summary>
public sealed class LinuxSecretServiceSecureStorage : ISecureStorage, IDisposable
{
    private const string BinaryEnvelopePrefix = "WOWUI_B64_V1:";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _appId;
    private bool _disposed;

    public LinuxSecretServiceSecureStorage(string? applicationId = null)
    {
        _appId = string.IsNullOrWhiteSpace(applicationId) ? "dev.wowui.app" : applicationId.Trim();
        Capabilities = ProbeCapabilities();
    }

    public bool IsSupported => Capabilities.IsSupported;
    public SecureStorageCapabilities Capabilities { get; }

    /// <summary>Probes whether Linux <c>secret-tool</c> and an active D-Bus session bus are available.</summary>
    public static SecureStorageCapabilities ProbeCapabilities(
        Func<string, bool>? commandProbe = null,
        string? dbusAddressOverride = null)
    {
        if (!OperatingSystem.IsLinux() && commandProbe is null)
        {
            return UnsupportedSecureStorage.Instance.Capabilities;
        }

        var dbus = dbusAddressOverride ?? Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        if (string.IsNullOrWhiteSpace(dbus))
        {
            return new SecureStorageCapabilities(
                IsSupported: false,
                ProviderName: "Linux Secret Service",
                SupportsLocalMachineScope: false,
                MaxPayloadBytes: 0,
                UnavailableReason: "DBUS_SESSION_BUS_ADDRESS is unset; freedesktop Secret Service keyring is unavailable (plaintext fallback refused).");
        }

        var hasTool = commandProbe is not null ? commandProbe("secret-tool") : CommandExistsInPath("secret-tool");
        if (!hasTool)
        {
            return new SecureStorageCapabilities(
                IsSupported: false,
                ProviderName: "Linux Secret Service",
                SupportsLocalMachineScope: false,
                MaxPayloadBytes: 0,
                UnavailableReason: "'secret-tool' (libsecret-tools) is not installed on this Linux host (plaintext fallback refused).");
        }

        return new SecureStorageCapabilities(
            IsSupported: true,
            ProviderName: "Linux Secret Service (libsecret)",
            SupportsLocalMachineScope: false,
            MaxPayloadBytes: 256 * 1024);
    }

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
        var res = await GetBytesAsync(key, options, cancellationToken).ConfigureAwait(false);
        if (!res.Succeeded || res.Value is null)
        {
            return SecureStorageReadResult.Fail<string>(res.Status, res.DiagnosticMessage);
        }
        try
        {
            return SecureStorageReadResult.Ok(SecureStorageDefaults.StrictUtf8.GetString(res.Value));
        }
        catch (DecoderFallbackException)
        {
            return SecureStorageReadResult.Fail<string>(SecureStorageStatus.Corrupted, "Secret bytes are not valid UTF-8.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(res.Value);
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
            return SecureStorageWriteResult.Fail(SecureStorageStatus.Cancelled, "Cancelled.");
        if (!IsSupported)
            return SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason ?? "Unsupported.");
        if (!SecureStorageDefaults.IsValidKey(key))
            return SecureStorageWriteResult.Fail(SecureStorageStatus.InvalidKey, "Invalid key.");
        if (value.Length > Capabilities.MaxPayloadBytes)
            return SecureStorageWriteResult.Fail(SecureStorageStatus.PayloadTooLarge, "Payload exceeds Secret Service limit.");

        var opts = options ?? SecureStorageOptions.Default;
        if (opts.Scope == SecureStorageScope.LocalMachine)
        {
            return SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, "Linux Secret Service supports CurrentUser session keyring only.");
        }

        var ns = SecureStorageDefaults.NormalizeNamespace(opts.ServiceNamespace);
        var wrapped = SecureStorageDefaults.WrapWithOptionalEntropy(value.Span, opts.AdditionalEntropy, $"{_appId}:{ns}:{key}");
        string encoded;
        try
        {
            encoded = BinaryEnvelopePrefix + Convert.ToBase64String(wrapped);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrapped);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var psi = CreateSecretToolStartInfo(["store", $"--label={_appId}:{ns}", "wowui_app", _appId, "wowui_ns", ns, "wowui_key", key]);
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return SecureStorageWriteResult.Fail(SecureStorageStatus.Unsupported, "Failed to launch secret-tool.");
            }
            try
            {
                await proc.StandardInput.WriteAsync(encoded.AsMemory(), cancellationToken).ConfigureAwait(false);
                proc.StandardInput.Close();
                await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                KillQuietly(proc);
                throw;
            }
            return proc.ExitCode == 0
                ? SecureStorageWriteResult.Ok()
                : SecureStorageWriteResult.Fail(SecureStorageStatus.AccessDenied, $"secret-tool exited with code {proc.ExitCode}.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<SecureStorageReadResult<byte[]>> GetBytesAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested)
            return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Cancelled);
        if (!IsSupported)
            return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Unsupported, Capabilities.UnavailableReason);
        if (!SecureStorageDefaults.IsValidKey(key))
            return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.InvalidKey);

        var opts = options ?? SecureStorageOptions.Default;
        var ns = SecureStorageDefaults.NormalizeNamespace(opts.ServiceNamespace);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var psi = CreateSecretToolStartInfo(["lookup", "wowui_app", _appId, "wowui_ns", ns, "wowui_key", key]);
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Unsupported);
            }
            string output;
            try
            {
                output = await proc.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                KillQuietly(proc);
                throw;
            }
            if (proc.ExitCode != 0 || string.IsNullOrEmpty(output))
            {
                return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.NotFound);
            }

            var trimmed = output.TrimEnd('\r', '\n');
            byte[] rawBytes;
            if (!trimmed.StartsWith(BinaryEnvelopePrefix, StringComparison.Ordinal))
            {
                rawBytes = SecureStorageDefaults.StrictUtf8.GetBytes(trimmed);
            }
            else
            {
                try
                {
                    rawBytes = Convert.FromBase64String(trimmed[BinaryEnvelopePrefix.Length..]);
                }
                catch (FormatException)
                {
                    return SecureStorageReadResult.Fail<byte[]>(SecureStorageStatus.Corrupted, "Stored base64 envelope is corrupted.");
                }
            }

            try
            {
                if (!SecureStorageDefaults.TryUnwrapOptionalEntropy(
                        rawBytes,
                        opts.AdditionalEntropy,
                        $"{_appId}:{ns}:{key}",
                        out var plain,
                        out var failStatus) || plain is null)
                {
                    return SecureStorageReadResult.Fail<byte[]>(failStatus, "AdditionalEntropy verification failed.");
                }
                return SecureStorageReadResult.Ok(plain);
            }
            finally
            {
                if (opts.AdditionalEntropy is { Length: > 0 })
                {
                    CryptographicOperations.ZeroMemory(rawBytes);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested || !IsSupported || !SecureStorageDefaults.IsValidKey(key))
            return false;

        var exists = await ExistsAsync(key, options, cancellationToken).ConfigureAwait(false);
        if (!exists) return false;

        var ns = SecureStorageDefaults.NormalizeNamespace((options ?? SecureStorageOptions.Default).ServiceNamespace);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var psi = CreateSecretToolStartInfo(["clear", "wowui_app", _appId, "wowui_ns", ns, "wowui_key", key]);
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            try
            {
                await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                KillQuietly(proc);
                throw;
            }
            return proc.ExitCode == 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> ExistsAsync(
        string key,
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var res = await GetBytesAsync(key, options, cancellationToken).ConfigureAwait(false);
        if (res.Value is not null) CryptographicOperations.ZeroMemory(res.Value);
        return res.Succeeded;
    }

    public async Task<int> ClearAsync(
        SecureStorageOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested || !IsSupported) return 0;
        var ns = SecureStorageDefaults.NormalizeNamespace((options ?? SecureStorageOptions.Default).ServiceNamespace);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var psi = CreateSecretToolStartInfo(["clear", "wowui_app", _appId, "wowui_ns", ns]);
            using var proc = Process.Start(psi);
            if (proc is null) return 0;
            try
            {
                await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                KillQuietly(proc);
                throw;
            }
            return proc.ExitCode == 0 ? 1 : 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _gate.Dispose();
    }

    private static void KillQuietly(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore race if process exited concurrently.
        }
    }

    private static ProcessStartInfo CreateSecretToolStartInfo(ReadOnlySpan<string> args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "secret-tool",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = false
        };
        for (var i = 0; i < args.Length; i++) psi.ArgumentList.Add(args[i]);
        return psi;
    }

    private static bool CommandExistsInPath(string executableName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return false;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, executableName);
            if (File.Exists(candidate)) return true;
        }
        return false;
    }
}
