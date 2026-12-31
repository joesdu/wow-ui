# WowUI 安全凭据存储指南（`ISecureStorage`）

`ISecureStorage`（定义于 `WowUI.Platform.Abstractions`）为桌面与跨平台宿主提供统一的操作系统级加密凭据存储契约，用于保存登录令牌、API 密钥与会话刷新凭据，杜绝将敏感数据明文写入本地 JSON / 配置文件。

---

## 1. 各平台实现与能力矩阵

| 平台 | 默认实现 | 底层机制 | 作用域与持久化位置 | 不支持/无守护进程时行为 |
| :--- | :--- | :--- | :--- | :--- |
| **Windows** | `Win32DpapiSecureStorage` | `crypt32.dll` `CryptProtectData` / `CryptUnprotectData`（`[LibraryImport]`） | 默认 `CurrentUser`（可选 `LocalMachine`），加密信封按 `<AppHash>/<Scope>_<NamespaceHash>/<KeyHash>.wsec` 存于 `%LOCALAPPDATA%\WowUI\SecureStorage`，不随应用版本升级丢失 | 返回 `AccessDenied` / `DecryptionFailed`，**绝不回退明文** |
| **macOS** | `MacOsKeychainSecureStorage` | `Security.framework` `SecItemAdd` / `SecItemCopyMatching` / `SecItemUpdate` / `SecItemDelete` | 登录钥匙串 `kSecClassGenericPassword`（`kSecAttrService = <AppId>.<ServiceNamespace>`） | 返回 `Unsupported` / `AccessDenied`，**绝不回退明文** |
| **Linux** | `LinuxSecretServiceSecureStorage` | freedesktop Secret Service（`libsecret` / `secret-tool` + D-Bus 会话总线，通过标准输入/输出管道传输，绝不写入命令行参数 `argv`） | 当前用户会话 Keyring（按 `wowui_app` + `wowui_ns` + `wowui_key` 属性隔离） | 无 D-Bus 会话或未安装 `secret-tool` 时 `IsSupported = false` 并返回 `Unsupported`，**绝不回退明文** |
| **WebAssembly** | `UnsupportedSecureStorage` | 禁用（浏览器 `localStorage` 为明文且暴露于同源脚本） | 无本地持久化 | 明确报告 `IsSupported = false` / `Unsupported` |
| **Headless 测试** | `InMemorySecureStorage` | 线程安全进程内内存隔离槽（支持损坏注入测试） | 仅当前测试会话内存 | 可在单测中切换模拟 `Unsupported` / `Corrupted` |

---

## 2. 基本用法

在 `WowUIDesktopApplication` 中可直接通过构造函数依赖注入获取 `ISecureStorage`（或通过 `session.SecureStorage`、`SecureStorageAmbient.TryGet(arena)` 访问）：

```csharp
using WowUI.Platform.Abstractions;

public sealed class AuthTokenStore(ISecureStorage secureStorage)
{
    private static readonly SecureStorageOptions AuthOptions = new(
        ServiceNamespace: "auth.oauth",
        Scope: SecureStorageScope.CurrentUser);

    public async Task<bool> SaveRefreshTokenAsync(string token, CancellationToken ct = default)
    {
        if (!secureStorage.IsSupported)
        {
            // 明确提示用户或仅保留当前内存会话，绝不回退写入明文 JSON
            return false;
        }

        var res = await secureStorage.SetAsync("refresh_token", token, AuthOptions, ct);
        return res.Succeeded;
    }

    public async Task<string?> LoadRefreshTokenAsync(CancellationToken ct = default)
    {
        var res = await secureStorage.GetAsync("refresh_token", AuthOptions, ct);
        return res.Status switch
        {
            SecureStorageStatus.Success => res.Value,
            SecureStorageStatus.NotFound => null,
            SecureStorageStatus.Corrupted or SecureStorageStatus.DecryptionFailed => null,
            _ => null
        };
    }

    public Task<bool> LogoutAsync(CancellationToken ct = default)
        => secureStorage.DeleteAsync("refresh_token", AuthOptions, ct);
}
```

---

## 3. 安全注意事项

1. **禁止日志记录明文**：`SecureStorageReadResult<T>.ToString()` 已默认脱敏输出 `Success ([REDACTED])`；业务侧读取 `res.Value` 后不得将其写入日志、遥测或异常消息。
2. **命名空间隔离**：多模块或插件共存于同一宿主进程时，应始终传入独立的 `SecureStorageOptions.ServiceNamespace`（如 `"billing.stripe"`、`"git.pat"`），防止键名冲突或 `ClearAsync` 误删其他模块凭据。
3. **额外熵与密钥轮换**：Windows DPAPI 与无头实现支持 `SecureStorageOptions.AdditionalEntropy`；轮换应用附加熵时，可用旧熵读取成功后立即以新熵调用 `SetAsync`/`SetBytesAsync` 原子覆盖。
4. **大小限制**：`SecureStorage` 面向令牌、密码与对称密钥设计（Windows DPAPI 默认上限 `4 MiB`，macOS Keychain `64 KiB`，Linux Secret Service `256 KiB`）；大体积业务文件请使用受该密钥保护的独立加密文件，而非直接塞入系统钥匙串。
