using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Desktop;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for <see cref="ISecureStorage"/> across Windows DPAPI, headless memory store,
/// cross-platform capability probes, and zero-plaintext-fallback security invariants (GitHub Issue #54 / <c>FEAT-54</c>).
/// </summary>
public sealed class SecureStorageTests
{
    [Fact]
    public async Task HeadlessAndDiIntegration_NamespaceIsolation_Redaction_EdgeCases_AndCorruption_BehaveDeterministically()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        using var app = builder.Build();
        using var session = app.CreateSession();
        SynchronizationContext.SetSynchronizationContext(null);

        var storage = app.Services.GetRequiredService<ISecureStorage>();
        Assert.Same(session.SecureStorage, storage);
        Assert.Same(storage, SecureStorageAmbient.TryGet(session.Arena));
        Assert.True(storage.IsSupported);

        var nsA = new SecureStorageOptions(ServiceNamespace: "module.auth");
        var nsB = new SecureStorageOptions(ServiceNamespace: "module.billing");

        // 1. Save, read, redaction check, namespace isolation
        Assert.True((await storage.SetAsync("api_token", "sk-secret-token-12345", nsA).ConfigureAwait(true)).Succeeded);
        Assert.True((await storage.SetAsync("api_token", "billing-key-99999", nsB).ConfigureAwait(true)).Succeeded);

        var readA = await storage.GetAsync("api_token", nsA).ConfigureAwait(true);
        var readB = await storage.GetAsync("api_token", nsB).ConfigureAwait(true);
        Assert.True(readA.Succeeded);
        Assert.Equal("sk-secret-token-12345", readA.Value);
        Assert.Equal("billing-key-99999", readB.Value);

        // Security invariant: ToString() must NEVER leak the secret plaintext!
        Assert.DoesNotContain("sk-secret-token-12345", readA.ToString(), StringComparison.Ordinal);
        Assert.Contains("REDACTED", readA.ToString(), StringComparison.Ordinal);

        // 2. Empty values, special characters / CJK / path separators in keys, missing key deletion
        const string trickyKey = "oauth://user@corp.local/../token?k=中文🔑*<>|";
        Assert.True((await storage.SetAsync(trickyKey, string.Empty, nsA).ConfigureAwait(true)).Succeeded);
        var emptyRead = await storage.GetAsync(trickyKey, nsA).ConfigureAwait(true);
        Assert.True(emptyRead.Succeeded);
        Assert.Equal(string.Empty, emptyRead.Value);

        Assert.False(await storage.DeleteAsync("non_existent_key_xyz", nsA).ConfigureAwait(true));
        Assert.Equal(SecureStorageStatus.NotFound, (await storage.GetAsync("non_existent_key_xyz", nsA).ConfigureAwait(true)).Status);

        // 3. Large binary payload (128 KiB) & payload limit enforcement
        var smallCapStore = new InMemorySecureStorage(maxPayloadBytes: 1024);
        var tooBig = new byte[2048];
        Assert.Equal(SecureStorageStatus.PayloadTooLarge, (await smallCapStore.SetBytesAsync("big", tooBig).ConfigureAwait(true)).Status);

        var payload128K = RandomNumberGenerator.GetBytes(128 * 1024);
        Assert.True((await storage.SetBytesAsync("cert_blob", payload128K, nsA).ConfigureAwait(true)).Succeeded);
        var readBlob = await storage.GetBytesAsync("cert_blob", nsA).ConfigureAwait(true);
        Assert.True(readBlob.Succeeded);
        Assert.Equal(payload128K, readBlob.Value);

        // 4. Corruption & entropy mismatch detection
        var mem = Assert.IsType<InMemorySecureStorage>(storage);
        Assert.True(mem.CorruptEntryForTesting("cert_blob", nsA));
        Assert.Equal(SecureStorageStatus.Corrupted, (await storage.GetBytesAsync("cert_blob", nsA).ConfigureAwait(true)).Status);

        var withEntropy = new SecureStorageOptions(ServiceNamespace: "rot", AdditionalEntropy: [1, 2, 3, 4]);
        var wrongEntropy = new SecureStorageOptions(ServiceNamespace: "rot", AdditionalEntropy: [9, 9, 9, 9]);
        Assert.True((await storage.SetAsync("k1", "v1", withEntropy).ConfigureAwait(true)).Succeeded);
        Assert.Equal(SecureStorageStatus.DecryptionFailed, (await storage.GetAsync("k1", wrongEntropy).ConfigureAwait(true)).Status);

        // 5. ClearAsync only clears target namespace, leaving nsB untouched
        var cleared = await storage.ClearAsync(nsA).ConfigureAwait(true);
        Assert.True(cleared >= 2);
        Assert.False(await storage.ExistsAsync("api_token", nsA).ConfigureAwait(true));
        Assert.True(await storage.ExistsAsync("api_token", nsB).ConfigureAwait(true));
    }

    [Fact]
    public async Task UnsupportedAndCrossPlatformProbes_NeverFallbackToPlaintextFiles()
    {
        var unsupported = UnsupportedSecureStorage.Instance;
        Assert.False(unsupported.IsSupported);
        Assert.Equal(SecureStorageStatus.Unsupported, (await unsupported.SetAsync("k", "secret").ConfigureAwait(true)).Status);
        Assert.Equal(SecureStorageStatus.Unsupported, (await unsupported.GetAsync("k").ConfigureAwait(true)).Status);

        // Browser WASM host explicitly refuses plaintext localStorage fallback
        using var browserHost = new BrowserPlatformHost();
        Assert.False(browserHost.SecureStorage.IsSupported);
        var browserWrite = await browserHost.SecureStorage.SetAsync("jwt", "super-secret").ConfigureAwait(true);
        Assert.Equal(SecureStorageStatus.Unsupported, browserWrite.Status);

        // Linux Secret Service deterministic capability probing (missing D-Bus or missing secret-tool -> Unsupported, no plaintext)
        var noDbus = LinuxSecretServiceSecureStorage.ProbeCapabilities(_ => true, dbusAddressOverride: "");
        Assert.False(noDbus.IsSupported);

        var noTool = LinuxSecretServiceSecureStorage.ProbeCapabilities(_ => false, dbusAddressOverride: "unix:path=/run/user/1000/bus");
        Assert.False(noTool.IsSupported);

        var readyLinux = LinuxSecretServiceSecureStorage.ProbeCapabilities(cmd => cmd == "secret-tool", dbusAddressOverride: "unix:path=/run/user/1000/bus");
        Assert.True(readyLinux.IsSupported);

        // macOS Keychain service name isolation helper
        var macStore = new MacOsKeychainSecureStorage("com.acme.erp");
        Assert.Equal("com.acme.erp.oauth", macStore.BuildServiceName(new SecureStorageOptions("oauth")));
        if (!OperatingSystem.IsMacOS())
        {
            Assert.False(macStore.IsSupported);
            Assert.Equal(SecureStorageStatus.Unsupported, (await macStore.SetAsync("k", "v").ConfigureAwait(true)).Status);
        }
    }

    [Fact]
    public async Task WindowsDpapi_LiveEncryption_SimulatedRestartPersistence_NoPlaintextOnDisk_Concurrency_AndTamperDetection()
    {
        if (!OperatingSystem.IsWindows())
        {
            using var nonWin = new Win32DpapiSecureStorage("WowUI.TestApp");
            Assert.False(nonWin.IsSupported);
            return;
        }

        var isolatedRoot = Path.Combine(Path.GetTempPath(), "WowUI.SecureStorageTests", Guid.NewGuid().ToString("N"));
        try
        {
            const string appId = "WowUI.DpapiVerificationApp";
            const string secretToken = "TOP_SECRET_BEARER_TOKEN_987654321_机密凭据";
            const string specialKey = "https://erp.example.com:8443/api?user=alice/admin*<>|";
            var opts = new SecureStorageOptions(ServiceNamespace: "erp.session", Scope: SecureStorageScope.CurrentUser);

            string encryptedFilePath;

            // Phase 1: Write credentials in "Process Instance #1" (including 0-byte empty string & 64 KB binary)
            using (var storeInstance1 = new Win32DpapiSecureStorage(appId, rootDirectoryOverride: isolatedRoot))
            {
                Assert.True(storeInstance1.IsSupported);
                Assert.True((await storeInstance1.SetAsync(specialKey, secretToken, opts).ConfigureAwait(true)).Succeeded);
                Assert.True((await storeInstance1.SetAsync("empty_secret", string.Empty, opts).ConfigureAwait(true)).Succeeded);

                encryptedFilePath = storeInstance1.ResolveEntryFilePath(specialKey, opts, ensureDirectory: false);
                Assert.True(File.Exists(encryptedFilePath));

                // Verify on-disk file is strictly DPAPI-encrypted binary envelope with ZERO plaintext leakage
                var rawDiskBytes = await File.ReadAllBytesAsync(encryptedFilePath).ConfigureAwait(true);
                var rawAsUtf8 = Encoding.UTF8.GetString(rawDiskBytes);
                var rawAsUtf16 = Encoding.Unicode.GetString(rawDiskBytes);
                Assert.DoesNotContain("TOP_SECRET_BEARER_TOKEN", rawAsUtf8, StringComparison.Ordinal);
                Assert.DoesNotContain("TOP_SECRET_BEARER_TOKEN", rawAsUtf16, StringComparison.Ordinal);
                Assert.DoesNotContain("alice/admin", Path.GetFileName(encryptedFilePath), StringComparison.Ordinal);
            }

            // Phase 2: "Process Restart" — create brand-new Win32DpapiSecureStorage instance over the same root
            using (var storeInstance2 = new Win32DpapiSecureStorage(appId, rootDirectoryOverride: isolatedRoot))
            {
                Assert.True(await storeInstance2.ExistsAsync(specialKey, opts).ConfigureAwait(true));
                var restored = await storeInstance2.GetAsync(specialKey, opts).ConfigureAwait(true);
                Assert.True(restored.Succeeded);
                Assert.Equal(secretToken, restored.Value);

                var restoredEmpty = await storeInstance2.GetAsync("empty_secret", opts).ConfigureAwait(true);
                Assert.True(restoredEmpty.Succeeded);
                Assert.Equal(string.Empty, restoredEmpty.Value);

                // Different applicationId cannot decrypt storeInstance1's credentials even if pointed at the file
                using var otherAppStore = new Win32DpapiSecureStorage("OtherAppId", rootDirectoryOverride: isolatedRoot);
                Assert.False(await otherAppStore.ExistsAsync(specialKey, opts).ConfigureAwait(true));

                // LocalMachine scope round-trip
                var machineOpts = new SecureStorageOptions(ServiceNamespace: "erp.machine", Scope: SecureStorageScope.LocalMachine);
                Assert.True((await storeInstance2.SetAsync("node_key", "machine-bound-secret", machineOpts).ConfigureAwait(true)).Succeeded);
                Assert.Equal("machine-bound-secret", (await storeInstance2.GetAsync("node_key", machineOpts).ConfigureAwait(true)).Value);

                // 24 concurrent writers & readers pounding the same key and sibling keys simultaneously
                var tasks = new Task[24];
                for (var i = 0; i < tasks.Length; i++)
                {
                    var captured = i;
                    tasks[i] = Task.Run(async () =>
                    {
                        var sharedWrite = await storeInstance2.SetAsync("contended_key", $"val-{captured}", opts).ConfigureAwait(false);
                        Assert.True(sharedWrite.Succeeded);
                        var ownKey = $"worker_{captured}";
                        Assert.True((await storeInstance2.SetAsync(ownKey, $"payload-{captured}", opts).ConfigureAwait(false)).Succeeded);
                        var ownRead = await storeInstance2.GetAsync(ownKey, opts).ConfigureAwait(false);
                        Assert.Equal($"payload-{captured}", ownRead.Value);
                    });
                }
                await Task.WhenAll(tasks).ConfigureAwait(true);
                Assert.True((await storeInstance2.GetAsync("contended_key", opts).ConfigureAwait(true)).Succeeded);

                // Tamper / corrupt on-disk .wsec bytes -> deterministic Corrupted status without crash
                var tampered = await File.ReadAllBytesAsync(encryptedFilePath).ConfigureAwait(true);
                tampered[20] ^= 0xFF;
                await File.WriteAllBytesAsync(encryptedFilePath, tampered).ConfigureAwait(true);

                var corruptedRead = await storeInstance2.GetAsync(specialKey, opts).ConfigureAwait(true);
                Assert.Equal(SecureStorageStatus.Corrupted, corruptedRead.Status);

                // Delete corrupted file & verify absent delete returns false
                Assert.True(await storeInstance2.DeleteAsync(specialKey, opts).ConfigureAwait(true));
                Assert.False(await storeInstance2.DeleteAsync(specialKey, opts).ConfigureAwait(true));
            }
        }
        finally
        {
            if (Directory.Exists(isolatedRoot))
            {
                Directory.Delete(isolatedRoot, recursive: true);
            }
        }
    }
}
