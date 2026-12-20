# WowUI 性能基准、零分配回归与 Native AOT 预算（Benchmarks & AOT Budgets）

本文档汇总 WowUI 在 `.NET 11.0.1`（`win-x64`，RyuJIT AVX2 / Native AOT）上的实测性能基线、稳态零托管分配回归套件以及全应用 Native AOT 体积与冷启动门禁预算。所有数字均为仓库实测数据，详见 [ROADMAP.md](ROADMAP.md) 与 [`build/aot-budgets.json`](../build/aot-budgets.json)。

---

## 1. BenchmarkDotNet 核心微基准（`benchmarks/WowUI.Benchmarks`）

测量环境：`BenchmarkDotNet v0.14.0`、`.NET 11.0.1 (11.0.126.57004) X64 RyuJIT AVX2`、`--job short --filter *`（`[MemoryDiagnoser]`）：

| 基准套件 | 基准项目 | 均值（Mean） | 标准差（StdDev） | 托管分配（Allocated） |
| :--- | :--- | ---: | ---: | ---: |
| `Layout10kBenchmarks` | Flex 全量布局（10,000 节点） | **1,614.00 μs** | 35.66 μs | **0 B** |
| `Layout10kBenchmarks` | Flex `RelayoutBoundary` 增量重排（10,000 节点） | **10.11 μs** | 2.81 μs | **0 B** |
| `Layout10kBenchmarks` | CSS Grid 布局（1,000 单元格，`10×100` 混合轨道） | **140.30 μs** | 15.49 μs | **0 B** |
| `StyleRecalc10kBenchmarks` | 全量 `StyleResolver.ResolveTree`（10,000 节点） | **1,336.30 μs** | 95.20 μs | **0 B** |
| `StyleRecalc10kBenchmarks` | 增量 `StyleResolver.ResolveDirtyTree`（1 脏节点 / 10,000） | **2.935 μs** | 0.232 μs | **0 B** |
| `ThemeSwitch10kBenchmarks` | 暖切 `Light <-> Dark` `PaintOnly`（10,000 节点） | **1.153 ms** | 0.011 ms | **0 B** |
| `ThemeSwitch10kBenchmarks` | 暖切 `Light <-> Dark+Compact` `LayoutAffecting`（10,000 节点） | **1.216 ms** | 0.079 ms | **0 B** |
| `VirtualListScrollBenchmarks` | 100,000 项 `VirtualListHost` 定高滚动步进（120 px） | **6.769 μs** | 0.297 μs | **2.14 KB** |
| `VirtualListScrollBenchmarks` | 100,000 项 `VirtualListHost` 变高 Fenwick 树滚动步进（120 px） | **6.588 μs** | 0.513 μs | **1.81 KB** |

### 本地复现运行命令

```powershell
# 快速验证全部 9 项基准（dry run）
dotnet run -c Release --project benchmarks/WowUI.Benchmarks -- --job dry --filter *

# 短轮实测（报告输出至 artifacts/benchmarks/）
dotnet run -c Release --project benchmarks/WowUI.Benchmarks -- --job short --filter *
```

---

## 2. 稳态帧零托管分配回归门禁（`ZeroAlloc`）

`tests/WowUI.Tests` 包含 **12 项非并行 Release 零分配回归测试**（通过 `FrameMetrics.ManagedAllocatedBytesDelta`、`GC.GetAllocatedBytesForCurrentThread()` 与 `GC.CollectionCount(0/1/2)` 三重校验，均要求严格 **`0 B / 0 GC`**）：

- 空闲 `TickFrame`、静态重绘 `TickFrame`、`Signal` + `FlushFrame`、干净树样式/布局（`PerfZeroAllocTests`）
- 滚动与 `RepaintBoundary` 固定定位（`LayoutOverflowZeroAllocTests`）
- 动态脏重排 CSS Grid（`LayoutGridZeroAllocTests`）
- 阴影与线性/径向渐变稳态重绘（`RenderShadowGradientZeroAllocTests`）
- 图片纹理稳态绘制（`RenderImageTextureZeroAllocTests`）
- 合成器与绘制动画 200 帧插值（`StyleAnimationZeroAllocTests`）
- `ScrollView` / `VirtualList` / `OverlayPositioner` 稳态推进（`ControlsPrimitivesZeroAllocTests`）
- `MemoryTrendRingBuffer` 与关闭态 `InAppDevToolsPanel` 200 帧稳态渲染（`DevToolsV2Tests`）

```powershell
dotnet test WowUI.slnx -c Release --filter "FullyQualifiedName~ZeroAlloc"
```

---

## 3. Native AOT 可部署体积与冷启动预算（`build/aot-budgets.json`）

全部 4 个 Native AOT 可执行目标在 `win-x64`（`-warnaserror`）下均实现 **0 个 `IL2xxx` / `IL3xxx` 警告**，并受 [`build/check-aot-budget.ps1`](../build/check-aot-budget.ps1) 自动门禁守护：

| Target ID | 项目 | `.exe` 体积 | `impeller.dll` | 实测可部署体积 | 体积预算上限 | 冷启动探针 | 5 轮中位冷启动 | 启动预算上限 |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- | ---: | ---: |
| `demo-desktop` | `samples/WowUI.Demo.Desktop` | 9.20 MB | 6.56 MB | **15.75 MB** | **16.00 MB** | `--smoke-test 15` TTFF | **192–208 ms** | **300 ms** |
| `demo-gallery` | `samples/WowUI.Demo.Gallery` | 11.18 MB | 6.56 MB | **17.73 MB** | **18.50 MB** | `--gallery-smoke` TTFF | **257.0 ms** | **300 ms** |
| `demo-hotreload` | `samples/WowUI.Demo.HotReload` | 4.75 MB | 6.56 MB | **11.30 MB** | **11.50 MB** | `--smoke-test 15` TTFF | **176–179 ms** | **300 ms** |
| `wowui-lsp` | `src/WowUI.LanguageServer` | 5.28 MB | — | **5.28 MB** | **5.50 MB** | `--stdio` `initialize` RTT | **23.5–24.4 ms** | **80 ms** |

> 2026-12-20（`GAL-01`）：`samples/WowUI.Demo.Gallery` 接入完整 Ant Design 生态展示（在既有 102 个核心 `.wowui` 组件基础上，新增 `WowUI.AntDesign.Charts` 全部 42 个图表类 + `ChartContainer`、`WowUI.AntDesign.Web3` 全部 12 个组件 + `Web3ConfigProvider`、`WowUI.AntDesign.X` 全部 16 个 AI 组件 + `XProvider`），Native AOT 仍保持 0 个 `IL2xxx`/`IL3xxx` 警告，可部署体积由 15.44 MB 增至 17.73 MB（仅 +2.29 MB），门禁上限相应调整为 18.50 MB；5 轮中位冷启动 257.0 ms（预算 ≤ 300 ms）。
>
> 2026-12-19（`M23`）：三个演示改用 `WowUIDesktopApplication.CreateSlimBuilder`（`Microsoft.Extensions.Hosting` 空主机，仅 DI + 命令行配置 + 生命周期），可部署体积增加 0.7–1.6 MB（迁移前后实测：Desktop 15.03→15.75、Gallery 14.33→15.44、HotReload 9.69→11.30 MB）；`demo-gallery` 体积上限经用户确认由 15.0 MB 上调至 16.0 MB。需要 appsettings / 环境变量 / 控制台日志的应用可改用 `CreateBuilder`（实测空控制台程序额外约 +2.1 MB）。

### 冷启动阶段拆分（`Demo.Desktop` 实测）

开启按需延迟加载 CJK 字体（`LazyLoadCjkFonts=true`）后，`Demo.Desktop` 首帧前各阶段耗时：

```text
ProcessToMain=11.5ms | Window=20.4ms | VkLoader=2.0ms | VkContext=97.1ms |
Swapchain=24.9ms | FontRead=1.5ms (3.3MB) | FontReg=8.0ms | MountTheme=7.4ms | Frame1=6.92ms
```

### `OptimizationPreference`：`Speed` vs `Size` 评估

以 `samples/WowUI.Demo.Gallery`（`win-x64`）实测对比：

| 模式 | `.exe` 体积 | 可部署体积（含 `impeller.dll`） | 5 轮中位 TTFF | 结论 |
| :--- | ---: | ---: | ---: | :--- |
| 默认 `Speed` | 3.98 MB | **10.54 MB** | 176.0 ms | 默认保留，保障布局/样式/响应式热路径吞吐 |
| `-p:OptimizationPreference=Size` | 3.54 MB | **10.10 MB**（`-0.44 MB` / `-10.9%` exe） | 173.0 ms | 对安装包体积敏感的场景可按需开启 |

### 运行自动化预算门禁

```powershell
# 本机完整门禁（AOT 发布 + 体积预算 + 无头校验 + GPU/LSP 5 轮冷启动中位数）
.\build\check-aot-budget.ps1

# CI 无 GPU 模式（仍校验全部 4 个目标的 AOT 发布、体积预算、无头冒烟与 wowui-lsp 冷启动）
.\build\check-aot-budget.ps1 -SkipGpu

# 反向探针自测（验证超预算严格返回退出码 1）
.\build\check-aot-budget.ps1 -NoPublish -SkipGpu -ProbeFail
```

详见 [GETTING_STARTED.md](GETTING_STARTED.md) 与 [VERSIONING.md](VERSIONING.md)。
