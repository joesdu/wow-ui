# WowUI 跨平台架构与六端构建指南（Cross-Platform Guide）

本文档说明 WowUI 面向 **Windows、macOS、Linux、Android、iOS、WebAssembly** 六大目标平台的渲染后端、窗口与生命周期宿主、原生互操作约束、条件构建方式以及当前如实核验边界。

- 总体架构与设计原理：[ARCHITECTURE.md](ARCHITECTURE.md)
- 快速上手与 NuGet 安装：[GETTING_STARTED.md](GETTING_STARTED.md)
- SemVer 2.0 版本策略与 39 个 NuGet 包分层：[VERSIONING.md](VERSIONING.md)
- 性能基准与 Native AOT 预算：[BENCHMARKS_AND_AOT.md](BENCHMARKS_AND_AOT.md)
- 唯一执行计划与任务状态：[ROADMAP.md](ROADMAP.md)

---

## 1. 已确认的跨平台架构决策（`D-01` / `D-02` / `D-05`）

在 M9 跨平台后端落地前，项目已正式确认以下三项核心技术决策：

| 决策编号 | 主题 | 已确认结论 | 核心工程原因 |
| :--- | :--- | :--- | :--- |
| **`D-01`** | WebAssembly 渲染后端 | **Skwasm / Skia WASM**（`SkiaSharp 3.119.4` + `SkiaSharp.NativeAssets.WebAssembly 3.119.4`），落地为 `WowUI.Rendering.Web` 中的 `SkiaWasmRenderBackend`；保留既有 `WebGpuRenderBackend`（`WOW2` 二进制编解码）向后兼容 | 一次性覆盖全部 17 类 `DisplayList` 指令（高斯模糊阴影、线性/径向渐变、`ClipOperation.Difference`、`SaveLayer`、`RepaintBoundary` `SKPicture` 缓存、`SimdCodecs` 图像与富文本），实现桌面级视觉一致性；`SkiaSharp` 依赖严格隔离在 Web 后端，**零增加**桌面 Native AOT 体积 |
| **`D-02`** | 响应式流生态主轴 | **`WowUI.Reactive.R3` 为官方首选推荐适配器**；**`WowUI.Reactive.Rx` 保留为官方兼容包**（零编译警告、100% 完整 API） | R3 以零分配、`FrameProvider` + `TimeProvider` 驱动，无 `ThreadPool` 依赖，天然适配桌面 Native AOT 与单线程 WebAssembly；`WowUI.Reactive.Rx` 保障已有 `System.Reactive` / ReactiveUI 业务代码平滑迁移 |
| **`D-05`** | macOS / Linux 桌面窗口层 | **纯原生 `[LibraryImport]`**（macOS Cocoa/ObjC + `CAMetalLayer` + Metal；Linux Wayland + X11/Xlib + Vulkan），不引入 SDL3 等外部原生封装库 | 与 Win32 后端保持完全一致的零反射 Native AOT 互操作形态，无额外第三方动态库分发负担，精确掌控 Retina/HiDPI 缩放、IME 与原生无障碍树 |
| **`D-13` / `D-14`** | 全六端统一可插拔 GPU 渲染引擎 | **三大统一宿主（`WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`）默认搭载零第三方原生库依赖的 `WowUI.Rendering.Gpu`（`builder.UseGpuRenderer()`）**；`WowUI.Rendering.Impeller`（`builder.UseImpeller()`）与 `WowUI.Rendering.Web`（`builder.UseSkiaWasm()`，`D-01`）均为独立按需包 | 彻底消除桌面核显 4x MSAA 显存膨胀（桌面常态 `30–65 MB`）、移动端 `libimpeller.so` 包体（Android NativeAOT APK 降至 `5.70 MB`）及浏览器 `libSkiaSharp.a` 与中文字体下载（WebGL 2.0 + `Canvas2D` 原生系统字体图集实现 `0 KB` 字体下载），同时 100% 保留 Impeller 与 SkiaWasm 按需切换能力 |

---

## 2. 六端总览与诚实验证矩阵

> [!IMPORTANT]
> 遵循 `AGENTS.md §2.6` 与 `ROADMAP.md` 规则 6：**无法在当前 Windows x64 开发机上实机验证的平台必须明确标注「未验证」**。下表严格区分「本机已验证」与「待目标设备/工作负载实测」范围。

| 目标平台 | 任务编号 | 窗口 / Surface 与原生互操作 | 图形渲染后端 | .NET 11 运行时与 AOT | 帧调度模式 | 当前验证状态 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Windows** (`win-x64`) | `M0-02` / `M4` / `M5` | `Win32NativeWindow`（Win32 `HWND` + `VkSurfaceKHR`、IMM32 IME、Win32 剪贴板、源生成 COM UI Automation） | `Avalonia.NImpeller` (**Vulkan**) | CoreCLR + **Native AOT**（4 目标均 0 IL 警告并纳入预算门禁） | `DualThreadPipelined` | **已实机验证**：Vulkan GPU 45/45 帧、Native AOT 冒烟、Gallery / DevTools 截屏人工验收全部通过 |
| **macOS** (`osx-arm64` / `osx-x64`) | `M9-01`（`D-05`） | 纯原生 `[LibraryImport("/usr/lib/libobjc.A.dylib")]`：`MacOsNativeWindow`（Cocoa `NSApplication`/`NSWindow`/`NSView`/`CAMetalLayer`，先 `setLayer:` 后 `setWantsLayer:YES`）、`MTLBlitCommandEncoder` 截屏回读、`NSPasteboard`、`NSTextInputClient`、`NSAccessibility` | `Avalonia.NImpeller` (**Metal**：`CreateMetalNew` + `SurfaceCreateWrappedMetalDrawableNew`) | CoreCLR + **Native AOT**（`Demo.Desktop` 2.9 MB + `libimpeller.dylib` 7.9 MB，0 IL 警告） | `DualThreadPipelined` | **已云端 Apple Silicon 验收（`[x]`）**：GitHub Actions `macos-latest`（Run `49969914204`）完成 `osx-arm64` Native AOT 发布、Cocoa `CAMetalLayer` Metal 双线程 30/30 帧呈现（`Fonts=4`、`Clicks=3`）与 Light/Dark 双主题 Metal GPU 帧缓冲回读截屏目检（物理 Mac Retina 2x 交互式手测可在实体 Mac 复核） |
| **Linux** (`linux-x64` / `linux-arm64`) | `M9-02`（`D-05`） | 纯原生 `[LibraryImport]`：`LinuxSessionDetector` 自动选择 Wayland（`libwayland-client.so.0` + `xdg_wm_base`）或 X11（`libX11.so.6`），支持 `WOWUI_LINUX_BACKEND=wayland\|x11`、XIM/`zwp_text_input_v3`、AT-SPI2 | `Avalonia.NImpeller` (**Vulkan** `libvulkan.so.1` 主路径 + **OpenGL ES** `libEGL.so.1` 回退) | CoreCLR + **Native AOT**（`Demo.Desktop` 3.1 MB + `libimpeller.so` 8.8 MB、`wowui-lsp` 3.9 MB，0 IL 警告） | `DualThreadPipelined` | **已实机验证（`[x]`）**：Ubuntu 26.04 全仓 30 项目 0 警告、832/832 单测 + 12/12 ZeroAlloc、`linux-x64` Native AOT、Xvfb X11+Vulkan 30/30 截屏目检与 Weston 14.0.2 Wayland+Vulkan 30/30（73.4 ms 首帧）全过（Mesa Lavapipe Vulkan 1.4.341） |
| **Android** (`android-arm64` / `android-x64`) | `M9-03` | `AndroidSurfaceHost`（`SurfaceView`/`ANativeWindow` 生命周期状态机、`AndroidChoreographerPacer`、`InputConnection` IME + 软键盘高度、`AccessibilityNodeInfo`、`TouchInputRouter`） | `Avalonia.NImpeller` (**Vulkan** `vkCreateAndroidSurfaceKHR` 主路径 + **OpenGL ES 3.0** `EGLSurface`/`SurfaceCreateWrappedFBONew` 回退，均已实测) | .NET 11 Android（Mono/CoreCLR，`dev.wowui.demo.mobile-Signed.apk` 16 MB 含 `libimpeller.so` 6.23 MB） | `DualThreadPipelined` / `SingleThreaded` | **已实机验证（`[x]`）**：`net11.0-android` 签名 APK 0 警告构建，Android 16 WHPX 硬件 GPU 模拟器实机触控计数 `0→3`、亮/暗换肤、`SurfaceDestroyed→SurfaceRecreated`（67–69 ms）与亮/暗截屏目检全过（真机默认 Vulkan，模拟器自动走 OpenGL ES 3.0） |
| **iOS** (`ios-arm64` / `iossimulator-arm64`) | `M9-04` | `IosSurfaceHost`（纯原生 `[LibraryImport("/usr/lib/libobjc.A.dylib")]` `UIView`/`CAMetalLayer`、`SceneDelegate : UIWindowSceneDelegate` 适配 iOS 27 `UIApplicationSceneManifest`、`CADisplayLink` ProMotion 60/120Hz、`IosSafeAreaObserver`、`UITextInput`、`UIPasteboard`、`UIAccessibility`） | `Avalonia.NImpeller` (**Metal** + 内嵌 Mach-O `MH_DYLIB` `Frameworks/impeller.framework`） | .NET 11 **强制 Native AOT**（禁止 JIT，真机 `ios-arm64` 无签名 AOT 与 `iossimulator-arm64` 均 0 警告构建） | `DualThreadPipelined` / `SingleThreaded` | **已云端模拟器验收（`[x]`）**：GitHub Actions `xcode-27`（`Xcode 27.2` + `ios 27.2.11039`，Run `49965800931`）双目标 `impeller.framework` Mach-O 校验通过，真实 `iPhone Air (iOS 27.2)` 模拟器 Metal 双线程渲染、触控计数 `0→3`、暗色切换、`SafeAreaTop=68`、后台暂停/恢复 `OutstandingDrawables=0` 与截屏目检全过（物理 iPhone 真机签名运行仍需 Apple Developer 证书） |
| **WebAssembly** (`browser-wasm`) | `M9-05`（`D-01`） | `BrowserPlatformHost` + `wwwroot/wowui-skwasm.js`（`[JSImport]`/`[JSExport]` + 可测 `IBrowserJsHost`、`<canvas>` DPR、隐藏 `<input>` CJK IME、`BrowserFontLoader`、`BrowserAriaBridge` 语义镜像） | `SkiaWasmRenderBackend`（`SkiaSharp 3.119.4` + `SkiaSharp.NativeAssets.WebAssembly 3.119.4` + SIMD `libSkiaSharp.a`：RGBA8888 → WebGL2 全屏四边形 / 2D Blit 与原生 WebGL2 `GRContext`；保留 `WebGpuRenderBackend` `WOW2` 兼容） | Mono WASM（SIMD + Wasm EH） | **`SingleThreaded`**（`requestAnimationFrame`） | **已实机验证（`[x]`）**：`wasm-tools 11.0.101` 发布 `dotnet.native.wasm`（7.63 MB / `.br` 2.21 MB，0 警告），真浏览器加载 `CascadiaCode.ttf`、WebGL2 Blit 渲染、点击计数 `0→3`、Light↔Dark 换肤、0 控制台错误与截屏目检全过 |

---

## 3. 统一渲染抽象与多平台 Surface 架构

六个目标平台共用同一套上游管线（`NodeArena` → `WowUI.Reactive` → `WowUI.Style` → `WowUI.Layout` → `RenderFramePipeline` → 不可变 `DisplayList` IR），仅在最底层的 `IRenderBackend` 与 `IPlatformHost` 分叉：

```mermaid
flowchart TD
    CORE["共享核心: NodeArena + Reactive + Style + Flex/Grid Layout + DisplayList IR (17 类指令)"]

    CORE --> IMP["WowUI.Rendering.Impeller (ImpellerRenderBackend)"]
    CORE --> WEB["WowUI.Rendering.Web (SkiaWasmRenderBackend, D-01)"]

    IMP --> VK["IVulkanSurfaceProvider\nAttachVulkanSurface / DetachSurfaceKeepContext / ReattachVulkanSurface"]
    IMP --> MTL["IMetalDrawableSource\nAttachMetalDrawableSource"]
    IMP --> GL["IOpenGlesFramebufferProvider\nAttachOpenGlesFramebuffer"]

    VK --> WIN["Windows: Win32 HWND + vulkan-1.dll"]
    VK --> LIN["Linux: Wayland / X11 + libvulkan.so.1"]
    VK --> ANDVK["Android: ANativeWindow + vkCreateAndroidSurfaceKHR"]
    GL --> ANDGL["Android / Linux 回退: libEGL.so + FBO"]
    MTL --> MAC["macOS: Cocoa NSView + CAMetalLayer"]
    MTL --> IOS["iOS: UIView + CAMetalLayer + 内嵌 impeller.framework"]

    WEB --> SKGL["Browser WASM GPU: Skwasm WebGL2 GRContext"]
    WEB --> SKCPU["CPU 光栅回退 / 本地截屏验证: SKSurface RGBA8888"]
    WEB --> JSHOST["wwwroot/wowui-skwasm.js (rAF / IME / Font / ARIA / Pointer)"]
```

### 关键底层契约与安全不变量

1. **`VkSurfaceKHR` 所有权移交（Impeller 规则）**：调用 `ImpellerContext.VulkanSwapchainCreateNew(surface)` 成功后，`VkSurfaceKHR` 的所有权即转移给 Impeller，宿主机绝不再调用 `vkDestroySurfaceKHR`（仅在创建失败路径释放）。该规则统一覆盖 Windows、Linux（Wayland/X11）与 Android。
2. **`ImpellerTypographyContext` 进程级单例**：由于上游 `Avalonia.NImpeller 3.50.0.7` 存在 `TD-10`（释放触发 `UnmanagedCallersOnly` 致命错误），字体注册上下文保持进程级单例不调用 `Dispose()`，并在 `ImpellerFontRegistry` 中分别提供 Windows、macOS（`/System/Library/Fonts/SFNS.ttf`、`HelveticaNeue.ttc`、`PingFang.ttc`）、Linux（`DejaVuSans.ttf`、`NotoSans-Regular.ttf`、`NotoSansCJK-Regular.ttc`）、Android（`/system/fonts/Roboto*.ttf`、`DroidSansMono.ttf`、`NotoSansCJK-Regular.ttc`）与 iOS（真机 `CoreUI/SFUI.ttf` + 模拟器宿主 `/System/Library/Fonts/SFNS.ttf`、`Menlo.ttc`、`PingFang.ttc`）的系统字体发现路径，同时保留按需 CJK 字体加载行为。
3. **无 Desktop Native AOT 体积污染**：桌面应用（`samples/WowUI.Demo.Desktop`、`samples/WowUI.Demo.Gallery`、`samples/WowUI.Demo.HotReload`、`src/WowUI.LanguageServer`）绝不引用 `WowUI.Rendering.Web` 或 `SkiaSharp`，确保桌面 AOT 产物保持 0 个 `IL2xxx`/`IL3xxx` 警告且满足 `build/aot-budgets.json` 体积与冷启动预算。

---

## 4. 分平台实现与构建细节

### 4.1 Windows（`win-x64`，已实机验证）

- **窗口与渲染**：`Win32NativeWindow` + `DesktopPlatformHost` + `ImpellerRenderBackend.AttachWin32VulkanWindow`（Vulkan `vulkan-1.dll`）。
- **系统集成**：`Win32ImeBridge`（IMM32 组合输入与候选窗跟随）、`Win32Clipboard`、源生成 `[GeneratedComInterface]` `Win32UiaProvider`（Windows UI Automation 无障碍树）。
- **验证与 Native AOT 发布**：
  ```powershell
  # 一键本地完整校验（全量重建 -warnaserror + 单测 + 无头 + Vulkan GPU 冒烟 + Native AOT）
  .\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp

  # 全 4 个 Native AOT 目标体积与冷启动门禁
  .\build\check-aot-budget.ps1
  ```

### 4.2 macOS（`M9-01`，`D-05` 纯原生 Cocoa + Metal，已云端 Apple Silicon 验收）

- **原生互操作（零第三方封装）**：在 `src/WowUI.Platform.Desktop/MacOs/` 中直接通过 `[LibraryImport("/usr/lib/libobjc.A.dylib")]` 调用 Objective-C 运行时（`objc_getClass`、`sel_registerName` 及强类型 `EntryPoint = "objc_msgSend"` 重载；x64 结构体返回遵循 `objc_msgSend_stret` ABI 差异说明，arm64 统一走 `objc_msgSend`）。
- **窗口与 Metal 管线**：`MacOsNativeWindow : INativeDesktopWindow` 驱动 `NSApplication` / `NSWindow` / `NSView` 与 `CAMetalLayer`（严格先 `setLayer:` 后 `setWantsLayer:YES`，`contentsScale` 与 `drawableSize` 对齐 Retina `backingScaleFactor`）；`MacOsMetalDrawableSource : IMetalDrawableSource` 通过 `ImpellerRenderBackend.AttachMetalDrawableSource` 在每帧执行 `TryAcquireNextDrawable` → `SurfaceCreateWrappedMetalDrawableNew` → `DrawDisplayList` → `Present` → `Dispose` + `ReleaseDrawable`，并支持在开启 `SetFramebufferReadbackEnabled(true)` 时通过 `MTLBlitCommandEncoder.copyFromTexture:toBuffer:` 回读真实 Metal 纹理帧缓冲用于截屏验收。
- **系统集成**：`MacOsClipboard`（`NSPasteboard`）、`MacOsImeBridge`（`NSTextInputClient`）、`MacOsAccessibilityBridge`（`NSAccessibility` 语义投影）及 macOS 虚拟键码到 `WowKey` 映射。
- **在 macOS 上构建、发布与 Metal 截屏冒烟**（已纳入 `.github/workflows/ci.yml` `cross-platform (macos-arm64)` 自动验收）：
  ```bash
  # 构建与跨平台单元测试
  dotnet build WowUI.slnx -c Release --no-incremental -warnaserror
  dotnet test WowUI.slnx -c Release --no-build --filter "FullyQualifiedName~CrossPlatformDesktopTests"

  # macOS ARM64 Native AOT 发布（0 IL 警告；Demo.Desktop 2.9 MB + libimpeller.dylib 7.9 MB）
  dotnet publish samples/WowUI.Demo.Desktop -c Release -r osx-arm64 -o artifacts/aot-desktop/osx-arm64 -warnaserror
  dotnet publish src/WowUI.LanguageServer -c Release -r osx-arm64 -o artifacts/aot-lsp/osx-arm64 -warnaserror

  # 运行原生 Metal 窗口 30/30 帧冒烟并同时捕获 Light/Dark 双主题 Metal 帧缓冲截屏
  ./artifacts/aot-desktop/osx-arm64/WowUI.Demo.Desktop --smoke-test 30 --screenshot artifacts/macos/macos-metal.bmp
  ```

### 4.3 Linux（`M9-02`，`D-05` 纯原生 Wayland / X11 + Vulkan）

- **会话自动探测与强制覆盖**：`LinuxSessionDetector` 依据 `WAYLAND_DISPLAY` / `DISPLAY` 自动选择后端，并支持环境变量 `WOWUI_LINUX_BACKEND=wayland|x11` 显式覆盖：
  - **Wayland 主路径**：`LinuxWaylandWindow` 通过 `[LibraryImport]` 直连 `libwayland-client.so.0`（`xdg_wm_base` / `wl_surface`）、`wl_output` HiDPI 缩放与 `vkCreateWaylandSurfaceKHR`（`VkWaylandSurfaceCreateInfoKHR`）。
  - **X11 兼容路径**：`LinuxX11Window` 通过 `[LibraryImport]` 直连 `libX11.so.6`（`XCreateSimpleWindow`、`WM_DELETE_WINDOW`、`Xft.dpi` 缩放）与 `vkCreateXlibSurfaceKHR`（`VkXlibSurfaceCreateInfoKHR`）。
- **图形与系统集成**：`UnixVulkanLoader` 加载 `libvulkan.so.1` / `libvulkan.so` 提供 Vulkan 函数指针，`OpenGlesProcLoader`（`libEGL.so.1` / `eglGetProcAddress`）提供 OpenGL ES 回退；配套 X11 KeySym / Wayland Linux evdev 键码映射、`LinuxClipboard`、`LinuxImeBridge`（XIM / `zwp_text_input_v3`）与 `LinuxAccessibilityBridge`（AT-SPI2 语义投影）。
- **在 Linux 上构建与发布**：
  ```bash
  # 安装 Native AOT 链接依赖（Debian/Ubuntu）
  sudo apt-get update && sudo apt-get install -y clang zlib1g-dev

  # 构建与测试
  dotnet build WowUI.slnx -c Release --no-incremental -warnaserror
  dotnet test WowUI.slnx -c Release --no-build --filter "FullyQualifiedName~CrossPlatformDesktopTests"

  # Linux x64 Native AOT 发布（运行 GPU 窗口需 Vulkan ICD 与 Wayland/X11 会话）
  dotnet publish samples/WowUI.Demo.Desktop -c Release -r linux-x64 -o artifacts/aot/linux-x64 -warnaserror
  dotnet publish src/WowUI.LanguageServer -c Release -r linux-x64 -o artifacts/aot-lsp/linux-x64 -warnaserror

  # 显式指定窗口后端
  WOWUI_LINUX_BACKEND=x11 ./artifacts/aot/linux-x64/WowUI.Demo.Desktop
  ```

### 4.4 Android（`M9-03`，`SurfaceView` + Vulkan/GLES + 生命周期恢复）

- **表面生命周期与无状态丢失恢复**：Android 切后台、锁屏或旋转屏幕会销毁 `SurfaceView` 对应的 `ANativeWindow`。`AndroidSurfaceHost` 实现完整 `ISurfaceLifecycleHost` 状态机（`SurfaceCreated` → `SurfaceChanged(w, h, density)` → `SurfaceDestroyed` → `SurfaceRecreated`）：
  - 在 `SurfaceDestroyed` 时调用 `ImpellerRenderBackend.DetachSurfaceKeepContext()` 安全卸载 Swapchain 并暂停 `AndroidChoreographerPacer`，**完整保留 `NodeArena` 节点树、Signal 状态、滚动位置与字体注册表**；
  - 在 `SurfaceRecreated` 收到新 `ANativeWindow` 时调用 `ReattachVulkanSurface(...)`（或重建 EGLSurface）并请求重绘，避免崩溃或显存泄漏。
- **Vulkan 主路径与 OpenGL ES 3.0 自动回退**：优先通过 `libvulkan.so` 的 `vkCreateAndroidSurfaceKHR` 绑定 Vulkan；在不支持 Vulkan 或配置 `PreferOpenGles = true` 时自动回退到 `libEGL.so` + `SurfaceCreateWrappedFBONew`。
- **触控与系统集成**：`TouchInputRouter` 统一将多点 `TouchPoint` 转换为 `PointerDown`/`Move`/`Up`/`Cancel`、惯性滚动与双指缩放手势，并在 `TouchPhase.Cancelled` 或 `SurfaceDestroyed` 时自动取消活跃手势；`AndroidImeBridge`（`InputConnection` + `IVirtualKeyboardController` 同步 `SafeAreaInsets.KeyboardHeight`）、`AndroidClipboard`、`AndroidAccessibilityBridge`（`AccessibilityNodeInfo`）、`AndroidMobileSensorService`（`SensorManager` 陀螺仪/加速度计/磁力计/旋转四元数/气压计）、`AndroidMobileBiometricService`（原生 `BiometricPrompt`）、`AndroidMobileLocationService`（`LocationManager` GNSS/Fused）、`AndroidMobileCameraPreviewService`（`Camera2` `YUV_420_888` → 零分配 `VideoFrameBuffer` 驱动 `<AdmCameraView />`）及 `AndroidMobileLiveActivityService`（Android 16+ 状态栏实时胶囊 Live Updates 与常驻进度卡）。
- **本机无头验证与条件目标构建命令**（默认 `net11.0` 构建不依赖移动端工作负载）：
  ```powershell
  # 无需 android/ios 工作负载，直接在桌面 net11.0 运行移动端无头 Showcase 冒烟（同时覆盖 Android 与 iOS 宿主）
  dotnet run -c Release --project samples/WowUI.Demo.Mobile

  # 安装 Android 工作负载后独立编译签名 net11.0-android APK（无需 iOS 工作负载）
  dotnet workload install android
  dotnet publish samples/WowUI.Demo.Mobile/WowUI.Demo.Mobile.csproj -p:EnableAndroidTarget=true -f net11.0-android -p:RuntimeIdentifier=android-x64 -p:AndroidPackageFormat=apk -c Release -warnaserror
  ```

### 4.5 iOS（`M9-04`，`UIView`/`CAMetalLayer` + Metal + `impeller.framework`，已云端模拟器验收）

- **纯原生 Objective-C 与强制 Native AOT**：`IosSurfaceHost` 直接使用 `[LibraryImport("/usr/lib/libobjc.A.dylib")]` 绑定 `UIView` / `CAMetalLayer`（支持 2x/3x Retina `contentScaleFactor`）与 `CADisplayLink`（ProMotion 60/120Hz 与后台暂停+排空 Raster 帧防 iOS 后台 Metal 强杀），完全满足 iOS 禁止 JIT 的强制 Native AOT 要求；`samples/WowUI.Demo.Mobile` 提供标准 `Platforms/iOS/Info.plist`（含 iOS 27 强制要求的 `UIApplicationSceneManifest`）与 `AppDelegate` / `SceneDelegate : UIWindowSceneDelegate` 生命周期。
- **内嵌 `impeller.framework`**：上游 `Avalonia.NImpeller.Native.ios 3.50.0.7` 随包提供 `runtimes/{ios,iossimulator}/native/impeller.framework/impeller`（Mach-O `MH_DYLIB` 动态 Framework），`.NET iOS` SDK 自动将其嵌入 `.app/Frameworks/impeller.framework`（并在 `WowUI.Platform.Mobile.csproj` 保留 `WowUiManualImpellerNativeRef=true` 的 opt-in `<NativeReference>` 覆盖项）。
- **字体探测与沙箱安全**：`ImpellerFontRegistry`（`SystemFontPlatform.IOS`）同时覆盖真机路径（`/System/Library/Fonts/{CoreUI,Core,LanguageSupport}`）与模拟器共享宿主路径（`/System/Library/Fonts/{SFNS.ttf,HelveticaNeue.ttc,SFNSMono.ttf,Menlo.ttc,PingFang.ttc}`），并使用 `File.OpenHandle` + `RandomAccess.GetLength` 避免 iOS 模拟器沙箱下 `FileInfo.Length` 的 `IsMemberOfGroup` 异常。
- **安全区、灵动岛 `.wowui` 双目标编译与系统集成**：`IosSafeAreaObserver` 实时监听刘海屏、灵动岛、底部指示条及 `UIKeyboardWillShow/Hide` 键盘高度并注入 `WindowMetrics.SafeArea`；对于标注 `@liveActivity` 的 `.wowui` 组件，`WowUI.Compiler` 在编译期同时产出标准 C# `WowComponent` 与原生 SwiftUI `ActivityConfiguration` + `ActivityAttributes` + `@_cdecl` C-ABI 桥接源码（支持 App Group 共享目录纯 CPU 离屏 PNG 快照槽绕开 `ActivityKit` `4 KB` 载荷上限），由 `IosMobileLiveActivityService` 与 `<AdmDynamicIsland />` 驱动；配套 `IosImeBridge`（`UITextInput`）、`IosClipboard`（`UIPasteboard`）、`IosAccessibilityBridge`（`UIAccessibility`）、`IosMobileSensorService`（`CoreMotion` / `CMAltimeter`）、`IosMobileBiometricService`（`LAContext` Face ID / Touch ID）、`IosMobileLocationService`（`CLLocationManager`）与 `IosMobileCameraPreviewService`（`AVCaptureVideoDataOutput` `CV32BGRA` → `VideoFrameBuffer`）。
- **条件目标与构建命令**（需 macOS + 匹配版本 Xcode + `ios` 工作负载；已纳入 `.github/workflows/ci.yml` `ios-simulator` 作业自动验收）：
  ```bash
  dotnet workload install ios
  # iOS 真机架构（ios-arm64）无签名 AOT 与 impeller.framework Mach-O 链接校验
  dotnet build samples/WowUI.Demo.Mobile/WowUI.Demo.Mobile.csproj -c Release -f net11.0-ios -r ios-arm64 -p:EnableIosTarget=true -p:EnableCodeSigning=false -p:_RequireCodeSigning=false -p:CodesignKey="" -warnaserror
  # iOS 模拟器（iossimulator-arm64）构建与自动化 Metal 冒烟
  dotnet build samples/WowUI.Demo.Mobile/WowUI.Demo.Mobile.csproj -c Release -f net11.0-ios -r iossimulator-arm64 -p:EnableIosTarget=true -warnaserror
  xcrun simctl install booted samples/WowUI.Demo.Mobile/bin/Release/net11.0-ios/iossimulator-arm64/WowUI.Demo.Mobile.app
  xcrun simctl launch booted dev.wowui.demo.mobile --ios-smoke
  ```

### 4.6 WebAssembly（`M9-05`，`D-01` Skwasm / Skia WASM）

- **统一 `DisplayList` 的 Skia / Skwasm 渲染后端**：`SkiaWasmRenderBackend` 同时实现 `IRenderBackend` 与 `IRichTextMeasurer`，基于 `SkiaSharp 3.119.4` 消费全部 17 类 `DisplayListCommandKind` 指令（矩形、圆角、抗锯齿边框、富文本与多色 `TextSpanRun`、交集/差集裁剪、`SaveLayer`、`Matrix3x2` 变换、`RepaintBoundary` `SKPicture` 缓存、内外阴影模糊、线性/径向渐变以及接入 `Sdcb.SimdCodecs` 的 `SkiaTextureCache` LRU 图像缓存）。非浏览器目标（`WowUI.Tests` 与 `samples/WowUI.Demo.Browser` 的 `net11.0` 目标）条件引用 `SkiaSharp.NativeAssets.Linux 3.119.4`，确保 Windows、macOS 与 Linux CI 均可运行真实 Skia 光栅化测试。
  - 浏览器 WASM 环境下对接 **Skwasm WebGL2 GPU 表面**（`GRContext.CreateGl` + `SKSurface`）；
  - 无 WebGL2 或本机无头校验模式下自动走 **CPU 光栅 `SKSurface`**（支持零拷贝像素缓冲与 PNG/BMP 导出）。
  - 既有 `WebGpuRenderBackend`（`WOW2` 二进制编解码）保留不破坏，确保全部 `M4-08` 协议测试持续通过。
- **浏览器宿主与零业务 DOM 渲染**：`src/WowUI.Platform.Browser/` 通过 `#if BROWSER` `[JSImport]`/`[JSExport]` 及可测 `IBrowserJsHost` 接口与独立 ES 模块 `wwwroot/wowui-skwasm.js` 通信，负责：
  - `<canvas>` `devicePixelRatio` 缩放、WebGL2 / 2D RGBA 像素提交与 `requestAnimationFrame` 单线程帧循环；
  - 指针 / 滚轮 / 键盘事件归一化（`BrowserEventBridge`）；
  - 透明隐藏 `<input>` / `<textarea>` 定位至 `CaretRect`，代理 `compositionstart` / `compositionupdate` / `compositionend` 实现完整 CJK 中文输入法支持（`BrowserImeBridge`）；
  - 异步 Web 字体拉取并注册至 `SKTypeface.FromData` 后刷新文本度量缓存（`BrowserFontLoader`）；
  - 将 `SemanticsTree` 增量差量投影为极简隐藏 ARIA 镜像 DOM（`BrowserAriaBridge`，仅用于屏幕阅读器无障碍访问，不承载任何 UI 布局或绘制）。
- **本机验证与完整 WASM 打包命令**：
  ```powershell
  # 1. 本机 SkiaSharp 真实光栅化渲染 Showcase 并保存 PNG 截屏（无需 wasm-tools）
  dotnet run -c Release --project samples/WowUI.Demo.Browser -- --render-skia-snapshot artifacts/verify/browser-showcase.png

  # 2. 本机 Bun 验证浏览器 JS 宿主（Canvas / DPR / rAF / 指针键鼠 / CJK IME / ARIA 差量）
  bun test samples/WowUI.Demo.Browser/test/skwasm-host.test.js

  # 3. 安装 wasm-tools 工作负载后编译真实 browser-wasm .wasm 产物（0 警告，自动链接 SIMD libSkiaSharp.a 与 emscripten_sjlj_compat.c）
  dotnet workload install wasm-tools
  dotnet publish samples/WowUI.Demo.Browser/WowUI.Demo.Browser.csproj -c Release -p:EnableWasmTarget=true -o artifacts/wasm/demo-browser -warnaserror
  ```

---

## 5. 跨六端单线程与响应式调度约束（`D-02`）

浏览器默认环境（未启用 COOP/COEP `SharedArrayBuffer` 时）为严格单线程且无真实 OS `ThreadPool`。WowUI 在全六端遵循统一的调度原则：

1. **执行模式自适应**：桌面与旗舰移动端默认 `RenderExecutionMode.DualThreadPipelined`（UI 线程录制不可变 `DisplayList` + Raster 线程提交 Impeller）；WebAssembly 与低端设备默认 `RenderExecutionMode.SingleThreaded`（在单帧 `requestAnimationFrame` 内顺序完成 Input → Reactive Flush → Style → Layout → Paint → Present）。
2. **首选 `WowUI.Reactive.R3`（`D-02`）**：
   - 将每个窗口/宿主的帧循环暴露为独立的 `WowUiR3FrameProvider`（绑定到该窗口的 `ReactiveScheduler`），无需全局单例，也不依赖后台线程池；
   - 配合 `WowUiR3Extensions` 提供的 `DebounceFrame` / `ThrottleFirstFrame` / `ThrottleLastFrame`、`ToSignal`、`BindToSignal` 与组件生命周期绑定的 `SubscribeWith`，一套流式代码在 Windows、macOS、Linux、Android、iOS 与单线程 WebAssembly 上行为完全一致且卸载零泄漏。
3. **官方兼容 `WowUI.Reactive.Rx`（`D-02`）**：
   - 已有 `System.Reactive`（Rx.NET）/ ReactiveUI 代码库可直接引用 `WowUI.Reactive.Rx`，使用可注入 `TimeProvider` 的 `WowUiRxFrameScheduler` 与 `ToSignal`，零编译警告并严格遵循单窗口线程亲和与卸载清理。

---

## 6. 本机校验与目标设备待验收清单

在当前 Windows x64 开发环境中，以下校验已纳入本地脚本与 `.github/workflows/ci.yml`：

- **已在本机实测通过**：
  - 全解决方案 Debug/Release 完整重建（`--no-incremental -warnaserror`，0 警告 0 错误）；
  - 全量 xUnit 测试（含 `CrossPlatformDesktopTests`、`MobilePlatformTests`、`SkiaWasmBackendTests`、`ReactiveAdaptersTests`、`PackagingVerificationTests` 与 12 项 Release `ZeroAlloc` `0 B / 0 GC` 回归）；
  - Windows x64 实机 Vulkan GPU 冒烟与全 4 目标 Native AOT 发布（0 个 `IL2xxx`/`IL3xxx` 警告，`build/check-aot-budget.ps1` 门禁通过）；
  - macOS（`M9-01` `[x]`）：GitHub Actions Apple Silicon `macos-latest`（Run `49969914204`）完成全仓 30 项目 0 警告构建、835/835 单测、`osx-arm64` Native AOT（`WowUI.Demo.Desktop` 2.9 MB + `libimpeller.dylib` 7.9 MB，0 IL 警告）、原生 `Cocoa/CAMetalLayer` `NImpeller (Metal Live GPU, DualThread)` 30/30 帧呈现（`Fonts=4`、`Clicks=3`）与 Light/Dark 双主题 Metal GPU 帧缓冲回读截屏目检；
  - Linux（`M9-02` `[x]`）：Ubuntu 26.04 `x86_64` 全仓 30 项目 `-warnaserror` 构建、832/832 单测 + 12/12 Release `ZeroAlloc`、`linux-x64` Native AOT（`wowui-lsp` 3.9 MB、`Demo.Desktop` 3.1 MB + `libimpeller.so` 8.8 MB，0 IL 警告）、Xvfb X11+Vulkan 30/30 截屏目检与 Weston 14.0.2 Wayland+Vulkan 30/30 实跑（Mesa Lavapipe Vulkan 1.4.341）；
  - Android（`M9-03` `[x]`）：`net11.0-android` 签名 Release APK（16 MB 含 `libimpeller.so` 6.23 MB，0 警告），Android 16（API 36 WHPX Intel Iris Xe）实机触控 `0→3`、亮/暗主题切换、后台 `SurfaceDestroyed→SurfaceRecreated`（67–69 ms 状态零丢失）、Vulkan 与 OpenGL ES 3.0 双路径验证及亮/暗截屏目检；
  - iOS（`M9-04` `[x]`）：GitHub Actions `xcode-27` 云端（`Xcode 27.2 Build 27B52` + `.NET 11.0.101` + `ios 27.2.11039`，Run `49965800931`）完成 `ios-arm64` 真机 AOT 与 `iossimulator-arm64` 0 警告构建及 `Frameworks/impeller.framework/impeller` Mach-O `arm64` 校验，并在真实 `iPhone Air (iOS 27.2)` 模拟器完成 `NImpeller (Metal Live GPU, DualThread)` 渲染（`Presented=7`、`Fonts=4`、`SafeAreaTop=68`）、触控计数 `0→3`、暗色切换、后台暂停恢复 `OutstandingDrawables=0` 与截屏目检；
  - WebAssembly 后端（`M9-05` `[x]`）：本机 `SkiaSharp` 真实光栅化渲染 Showcase PNG 截屏、Bun `skwasm-host.test.js` 宿主单测、`wasm-tools` `browser-wasm` `.wasm` 发布（`dotnet.native.wasm` 7.63 MB / Brotli 2.21 MB，0 警告）以及真实浏览器实机点击、换肤、字体加载、0 控制台错误与截屏验收；
  - 全部 38 个 NuGet 包打包与仓库外独立消费者、5 套模板及 SDK 烟雾测试（`build/pack.ps1`）；
  - `.github/workflows/ci.yml` 云端 GitHub Actions 全 6 作业持续实跑（`Commit Attribution Guard`、`Windows x64`、`linux-x64`、`macos-arm64` 含 Metal 截屏、`VS Code Extension` 与 `xcode-27` `iOS` 含模拟器 Metal 截屏）。
- **实体物理设备可选复核边界（诚实标注）**：
  - `M9-01` 物理 Mac 硬件 Retina 2x 显示与交互式鼠键/中文 IME/VoiceOver 手工体验（云端 Apple Silicon 已完成 `osx-arm64` AOT + Cocoa/Metal 30/30 与 Light/Dark 双截屏验收）；
  - `M9-04` 物理 iPhone 真机签名（Apple Developer Provisioning Profile）装机运行（云端已完成 `ios-arm64` 无签名 AOT 链接与 `iPhone Air` 模拟器 Metal 实跑验收）。
