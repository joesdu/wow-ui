# WowUI 在线 Skwasm 交互 Playground

WowUI 通过 GitHub Pages 提供零安装在线体验入口（`/wow-ui/playground/`），直接基于 **单线程 `.NET 11` WebAssembly + `SkiaSharp` WASM（Skwasm，`D-01`）** 渲染真实 UI 场景，**无需 `COOP` / `COEP` 响应头** 即可在标准静态托管环境中运行。

- 在线主页：`https://joesdu.github.io/wow-ui/`
- 在线 Playground：`https://joesdu.github.io/wow-ui/playground/`
- 部署工作流：[`.github/workflows/pages.yml`](../../.github/workflows/pages.yml)

---

## 1. 架构与展示能力

Playground 复用与桌面端、移动端完全一致的响应式核心、Ant Design Token 样式系统、Flexbox/Grid 布局引擎与 17 类 `DisplayList` IR，仅在最底层切换至浏览器 Skwasm 后端：

```mermaid
flowchart LR
    HTML["index.html (44px 工具栏 + #wowui-stage)"] --> JS["wowui-skwasm.js (WebGL2/2D Blit, rAF, IME, ARIA, DnD)"]
    JS <--> INTEROP["[JSImport] / [JSExport] (WowUI.Platform.Browser)"]
    INTEROP --> HOST["BrowserShowcaseHost (WowUIBrowserApplication)"]
    HOST --> DS["UseAntDesign() + UseLocalization()"]
    HOST --> SCENE["ShowcaseApp + BrowserLucideCard (20 矢量图标)"]
    SCENE --> SKWASM["SkiaWasmRenderBackend (SkiaSharp WASM)"]
```

在线 Playground（浏览器 `#if BROWSER` 模式或桌面 CLI `--playground` 模式）完整展示以下能力：

- **Ant Design 亮/暗主题热切换**：基于 `ConfigProvider` 与 CSS-in-C# 样式缓存实时重绘。
- **细粒度 Signal 响应式状态**：点击按钮或按 `Space` 实时驱动计数更新与 `RepaintBoundary` `SKPicture` 缓存命中统计。
- **Lucide Icons v1.94.0 矢量图标**：按需挂载 20 个 GPU 矢量图标，支持 `currentColor` 亮/暗跟随、双层填充、`AbsoluteStrokeWidth` 与旋转。
- **统一零反射 i18n 与 RTL 布局切换**：通过 `UseLocalization()` 支持 `en-US` → `zh-CN` → `ar-SA`（自动同步 `LayoutDirection.Rtl` 到根节点与 Flexbox 布局树），并包含 Emoji 文本回退演示。
- **HTML5 外部文件与文本拖放（Drag & Drop）**：将本地文件或文本直接拖入画布即可触发 `EventKind.DragOver` / `EventKind.Drop` 并在界面中回显拖放摘要。
- **F12 盒模型调试覆盖层**：支持实时开关布局与盒模型检查器。

### 快捷操作

页面顶部 44px 工具栏提供一键触发按钮（同时支持直接按键操作）：

| 快捷键 | 功能 |
| :--- | :--- |
| `T` | 切换 Ant Design Light / Dark 主题 |
| `Space` | 递增 Signal 响应式计数器 |
| `L` | 轮换 `en-US` / `zh-CN` / `ar-SA`（RTL）语言与布局方向 |
| `F12` | 开关 BoxModel 检查器覆盖层 |

> [!NOTE]
> `build/check-visual-regression.ps1` 所使用的 `--deterministic` 桌面 Skia 回归模式以及默认无参数桌面模式均保持 `enablePlayground = false`，确保与 `tests/visual-baselines/showcase-{light,dark}.bmp.gz` 保持 `0` 像素偏差。

---

## 2. 本地构建与预览

### 2.1 WebAssembly 浏览器发布与静态预览

构建真实浏览器 `.wasm` 产物需要安装 `.NET 11` 的 `wasm-tools` 工作负载：

```powershell
# 1. 安装 wasm-tools 工作负载（首次执行）
dotnet workload install wasm-tools

# 2. 发布 Release browser-wasm 产物（0 警告）
dotnet publish samples/WowUI.Demo.Browser/WowUI.Demo.Browser.csproj `
  -c Release `
  -p:EnableWasmTarget=true `
  -o artifacts/wasm/publish `
  -warnaserror -nologo
```

发布完成后，使用任意静态 HTTP 服务器挂载 `artifacts/wasm/publish/wwwroot` 即可在浏览器中预览（单线程 WASM 无需额外配置 `Cross-Origin-Opener-Policy` / `Cross-Origin-Embedder-Policy`）：

```powershell
python -m http.server 8080 -d artifacts/wasm/publish/wwwroot
# 浏览器打开 http://localhost:8080/
```

### 2.2 桌面端无头验证（无需 `wasm-tools`）

在未安装 `wasm-tools` 的开发机上，可直接通过桌面 SkiaSharp 路径验证 Playground 逻辑与 i18n/RTL 切换：

```powershell
dotnet run --project samples/WowUI.Demo.Browser -- --playground
dotnet run --project samples/WowUI.Demo.Browser -- --playground --culture ar-SA
```

---

## 3. GitHub Pages 自动部署流程

[`.github/workflows/pages.yml`](../../.github/workflows/pages.yml) 负责把仓库根站点 `/` 与在线 Playground `/playground/` 统一打包并发布至 GitHub Pages：

1. **触发条件**：支持手动 `workflow_dispatch`，以及推送到 `main` 且命中以下路径时自动触发：
   - `samples/WowUI.Demo.Browser/**`
   - `src/WowUI.Platform.Browser/**`
   - `src/WowUI.Browser/**`
   - `src/WowUI.Rendering.Web/**`
   - `.github/workflows/pages.yml`
2. **WASM 编译**：在 `ubuntu-latest` 上安装 `.NET 11` 预览版 SDK 与 `wasm-tools`，以 `-c Release -p:EnableWasmTarget=true -warnaserror` 发布 `WowUI.Demo.Browser`。
3. **站点拼装（`_site/`）**：
   - 从 `origin/gh-pages` 拉取既有主页静态文件（`.nojekyll`、`index.html`、`site.css`、`layers.svg`）；若目标仓库尚无 `gh-pages` 分支，则自动生成简洁回退主页。
   - 向 `_site/index.html` 注入并校验指向 `./playground/` 的 `"Launch Skwasm Playground"` 入口按钮与导航链接。
   - 将 `artifacts/wasm/publish/wwwroot/*` 完整复制至 `_site/playground/`，生成 `_site/.nojekyll`。
   - 强校验 `_site/playground/index.html`、`_site/playground/wowui-skwasm.js`、`_site/playground/_framework/dotnet.js`、`_site/playground/fonts/CascadiaCode.ttf` 与 `dotnet.native*.wasm` 均存在且非空。
4. **发布**：使用原生 Node 24 Actions（`actions/configure-pages@v5`、`actions/upload-pages-artifact@v4`、`actions/deploy-pages@v4`）在 `pages` 并发组下发布至 `github-pages` 环境。
