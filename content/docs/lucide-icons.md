# WowUI.Lucide.Icons 使用指南（原生 GPU 矢量图标库）

`WowUI.Lucide.Icons` 是 WowUI 官方提供的 **Lucide Icons** 原生 GPU 矢量图标库，当前同步上游 **Lucide `v1.94.0`**，完整收录 **2,199 个规范矢量图标**与 **325 个官方别名**。

所有图标在构建期预编译为紧凑的 `24×24` SVG 路径描述符，运行时直接通过 WowUI 原生矢量管线（`ElementTag.Path` + `VectorPathTable`）渲染——桌面与移动端由 **NImpeller（Vulkan / Metal / GLES）** 硬件加速并缓存 `ImpellerPath`，WebAssembly 端通过 **Skwasm (`SKPath`) / WebGPU v2** 渲染。全程 **零运行时 XML 解析、零反射、Native AOT 零 `IL2xxx`/`IL3xxx` 警告**，并采用按需树摇（Tree-Shaking）架构确保未引用图标零字节占用。

---

## 1. 核心特性与许可证

| 维度 | 规格说明 |
| :--- | :--- |
| **上游版本** | Lucide Icons **`v1.94.0`**（<https://lucide.dev>） |
| **图标覆盖** | **2,199** 个规范图标类（`Icons/LucideIcons.{A..X,Z}.g.cs`）+ **304** 个无冲突别名类（`Icons/LucideAliases.g.cs` 零重复字面量复用 `TargetClass.Data`）+ **325** 个全量目录别名 |
| **双层着色保真** | 自动拆分 27 个含 `fill="currentColor"` 元素的图标（如 `LucidePalette`、`LucideBrainCircuit`、`LucideVault`），同时精确渲染描边层与填充点层 |
| **原生 GPU 渲染** | 惰性线程安全解析（每个图标每进程至多解析一次）；默认参数命中 `LucideIconData.DefaultSpec` 零堆分配快路径；支持 `currentColor` 自动继承、自定义 `Fill`、`AbsoluteStrokeWidth`、`Rotate` 与遵循 `Motion` 的 `Spin` 动画 |
| **架构解耦** | 仅依赖 `WowUI.Controls`，不耦合 `WowUI.AntDesign`，同时可通过 `IReadOnlySignal<ResolvedTheme>` 无缝接入 `ConfigProvider.Theme` |
| **自动 CSS 类** | 挂载后自动附加 `lucide` 与 `lucide-{name}` 原子类，支持响应式拼接 `ClassName` |
| **开源许可** | 遵循 Lucide **ISC License** 与 Feather 衍生图标 **MIT License**，详见 [`src/WowUI.Lucide.Icons/THIRD-PARTY-NOTICES.md`](../src/WowUI.Lucide.Icons/THIRD-PARTY-NOTICES.md)（已自动打包进 NuGet 包根目录） |

### 引入方式

在 `.csproj` 中添加项目引用或 NuGet 包引用（包版本统一在仓库根目录 `Directory.Packages.props` 中管理）：

```xml
<!-- 仓库内项目引用 -->
<ProjectReference Include="..\..\src\WowUI.Lucide.Icons\WowUI.Lucide.Icons.csproj" />

<!-- 或 NuGet 包引用 -->
<PackageReference Include="WowUI.Lucide.Icons" />
```

---

## 2. 在 `.wowui` 单文件组件中使用

所有 Lucide 图标类均继承自 `LucideIconBase : WowComponent`，拥有挂载期惰性 `Signal<T>` 响应式属性，可直接作为 `.wowui` 标签使用，兼容经典三段式与 C+D `@component` 语法，并受 `WowUiInteropAnalyzer`（含 `WOW029` 同步事件校验）保护。

### 2.1 引入整个命名空间（推荐批量使用）

```wowui
@namespace MyApp.Views;
@using WowUI.Lucide.Icons;
@using WowUI.Style;

@component ActionToolbar(AnimationController Animations, IReadOnlySignal<ResolvedTheme> Theme) {
    private void HandleRefresh() { /* 同步事件回调 */ }

    return (
        <div class="toolbar">
            <!-- 继承父级 CSS color（自动适配 Light / Dark 主题） -->
            <LucideHouse Size={20} />
            <LucideHome Size={20} /> <!-- 官方别名，共享 LucideHouse.Data -->

            <!-- 自定义描边色与内部填充色（双色风格） -->
            <LucideHeart
                Size={22}
                Color={ColorRgba.FromHex("#EB2F96")}
                Fill={ColorRgba.FromHex("#FFADD2")} />

            <!-- fill="currentColor" 双层图标（描边与填充圆点均跟随 currentColor） -->
            <LucidePalette Size={22} />

            <!-- AbsoluteStrokeWidth：大尺寸下保持 2px 视觉恒定线宽 -->
            <LucideCompass Size={32} StrokeWidth={2f} AbsoluteStrokeWidth={true} />

            <!-- 旋转角度与遵循 SeedToken.Motion 的连续旋转动画 -->
            <LucideArrowRight Size={20} Rotate={45f} />
            <LucideRefreshCw
                Size={20}
                Spin={true}
                Animations={Animations}
                Theme={Theme}
                OnClick={HandleRefresh} />
        </div>
    );
}
```

### 2.2 单图标按需别名导入（极简局部作用域）

若仅需在当前组件中引入个别图标并希望使用短标签名，可直接使用 C# 类型别名形式的 `@using`：

```wowui
@namespace MyApp.Views;
@using House = WowUI.Lucide.Icons.LucideHouse;
@using Search = WowUI.Lucide.Icons.LucideSearch;
@using Sparkles = WowUI.Lucide.Icons.LucideSparkles;

@component QuickHeader(Action OnHomeClick) {
    return (
        <div class="header">
            <House Size={18} OnClick={OnHomeClick} />
            <Search Size={18} StrokeWidth={1.75f} />
            <Sparkles Size={18} ClassName="accent-icon" />
        </div>
    );
}
```

> 无论采用全命名空间 `@using WowUI.Lucide.Icons;` 还是单图标 `@using House = ...;`，只有模板里实际用到的图标类会被引用，其余未引用的 2,190+ 个图标在 Native AOT / ILLink 发布阶段都会被自动裁剪。

---

## 3. 在纯 C# `DeclarativeUi` 中使用

`WowUI.Lucide.Icons` 提供与 `Ui.Svg` / `Ui.FontIcon` 一致的静态工厂 `Lucide.Icon(...)` 与 `UiChildrenBuilder` 链式扩展 `b.Lucide(...)`：

```csharp
using WowUI.Controls;
using WowUI.Lucide.Icons;
using WowUI.Reactive;
using WowUI.Style;

public sealed class ToolbarView : DeclarativeComponent
{
    private readonly Signal<bool> _liked = new(false);
    private readonly Signal<string> _activeNav = new("house");

    // 按需注册少量动态图标（不影响 Tree-Shaking）
    private static readonly LucideIconRegistry NavIcons = LucideIconRegistry.Create(
        LucideHouse.Data,
        LucideSearch.Data,
        LucideSettings.Data);

    protected override UiNode Render() =>
        Ui.Div(className: "toolbar", b =>
        {
            // 1. 强类型泛型组件（UiChildrenBuilder 扩展）
            b.Lucide<LucideSearch>(size: 20f, strokeWidth: 1.75f);

            // 2. 独立静态工厂写法（适合放进数组/子元素列表）
            b.Add(Lucide.Icon<LucideRocket>(size: 20f, rotate: -15f));

            // 3. 直接传入不可变 LucideIconData 描述符（自定义颜色与填充）
            b.Lucide(
                LucideHeart.Data,
                size: 22f,
                color: ColorRgba.FromHex("#EB2F96"),
                fill: ColorRgba.FromHex("#FFADD2"),
                onClick: () => _liked.Value = !_liked.Value);

            // 4. 响应式动态图标描述符
            b.Lucide(
                () => _liked.Value ? LucideSparkles.Data : LucideStar.Data,
                size: 20f);

            // 5. 配合子集注册表按名称响应式切换
            b.Lucide(NavIcons, () => _activeNav.Value, size: 20f);
        });
}
```

> **提示**：若调用代码本身位于 `namespace WowUI.*`（例如框架内部示例或 `WowUI.Tests`）内，直接写 `Lucide.Icon<T>(...)` 会因 C# 命名空间遮蔽解析到 `WowUI.Lucide` 命名空间，可改用 `b.Lucide<T>(...)` 扩展方法、`global::WowUI.Lucide.Icons.Lucide.Icon<T>(...)` 或类型别名（如 `using LucideUi = WowUI.Lucide.Icons.Lucide;`）。在外部应用命名空间（如 `MyApp.*`）中可直接使用 `Lucide.Icon<T>(...)`。

在底层组件或页面装配中，也可直接实例化任意图标类并调用 `.Mount(arena, parent)`：

```csharp
var icon = new LucideBrainCircuit
{
    Size = 24f,
    Theme = configProvider.Theme,
    OnClick = () => Console.WriteLine("Clicked BrainCircuit")
};
icon.Mount(arena, parentNode);
```

---

## 4. 三层按需导入与 Native AOT Tree-Shaking 架构

为了兼顾「强类型零开销」「配置驱动按名加载」与「全量图标选择器」三类真实场景，`WowUI.Lucide.Icons` 采用严格隔离的三层架构：

```text
Tier 1 (默认推荐):  LucideHouse / LucideSearch / ...   ──▶ 仅保留实际引用的图标，未用图标 0 字节
Tier 2 (数据驱动):  LucideIconRegistry + <LucideIcon>  ──▶ 仅保留应用显式注册的图标子集，其余 0 字节
Tier 3 (显式全量):  WowUI.Lucide.Icons.Catalog         ──▶ 仅在显式调用 LucideIconCatalog 时打包全部 2,199 图标
```

### Tier 1：独立图标类（100% 自动 Tree-Shaking）

- 每个规范图标都是独立的 `public sealed class LucideXxx : LucideIconBase`，持有自己的 `public static readonly LucideIconData Data`；别名类（如 `LucideHome`）直接复用 `LucideHouse.Data`，不产生重复路径字符串。
- **`LucideIconBase`、`LucideIcon`、`LucideIconData`、`LucideIconRegistry` 与全部图标类均不引用 `LucideIconCatalog`**。
- 发布 Native AOT 或裁剪自包含应用时，ILLink 会完整移除所有未被引用的图标类型及其路径常量，体积增量接近零（例如 `WowUI.Demo.Gallery` 按需引入 20 个 Lucide 图标且未引用 `LucideIconCatalog`，实测可部署 Native AOT 体积为 14.33 MB，保持在 15.0 MB 预算内）。

### Tier 2：`LucideIconRegistry` 子集动态查找（菜单 / 路由 / 后端配置）

当导航菜单或工具栏项来自 JSON 配置或视图模型字符串时，使用 `LucideIconRegistry` 显式声明应用允许用到的图标子集，既支持运行时按 kebab-case 名称解析，又完全保留 Native AOT Tree-Shaking：

```csharp
// 应用启动时显式注册所需子集（其余 2,190+ 个图标仍会被 AOT 完全裁剪）
var appIcons = LucideIconRegistry
    .Create(LucideHouse.Data, LucideSearch.Data, LucideSettings.Data, LucideBell.Data)
    .Register("home", LucideHouse.Data)          // 注册自定义或兼容别名
    .Register("preferences", LucideSettings.Data);

// 动态按名称渲染（名称变更时自动更新路径与 lucide-{name} 类；未知名称清空路径）
var dynamicIcon = new LucideIcon
{
    Registry = appIcons,
    Name = "preferences",
    Size = 20f
};
```

> `LucideIconRegistry.TryGet` 内部使用 .NET `Dictionary.GetAlternateLookup<ReadOnlySpan<char>>()` 与 `Lock` 保护，大小写不敏感、自动忽略首尾空白且查找路径零堆分配。

### Tier 3：显式全量目录 `WowUI.Lucide.Icons.Catalog.LucideIconCatalog`

仅在构建「图标浏览器 / 图标选择器 / 低代码设计器」等需要运行时访问全部 2,199 个图标的场景下，显式引入独立命名空间 `WowUI.Lucide.Icons.Catalog`：

```csharp
using WowUI.Lucide.Icons;
using WowUI.Lucide.Icons.Catalog;

// 零反射编译期 switch 查找，支持全部 2,199 个规范名与全部 325 个官方别名
if (LucideIconCatalog.TryGet("alert-circle", out var iconData))
{
    var icon = new LucideIcon { Icon = iconData, Size = 24f };
}

// 遍历全部 2,199 个按字典序排列的规范图标名
IReadOnlyList<string> allNames = LucideIconCatalog.AllIconNames;
Console.WriteLine($"Lucide v{LucideIconCatalog.LucideVersion}: {LucideIconCatalog.IconCount} icons, {LucideIconCatalog.AliasCount} aliases");
```

> **提示**：21 个与规范名存在大小写/命名碰撞的旧别名（如 `arrow-up-01`、`rotate-3-d`、`grid-3-x-3`）未生成独立 C# 别名类，但全部可在 `LucideIconCatalog.TryGet(...)` 中正常解析。

---

## 5. 组件属性参考（Props Reference）

### 5.1 `LucideIconBase` 公共响应式属性（全部图标类与 `LucideIcon` 共用）

| 属性 | 类型 | 默认值 | 说明 |
| :--- | :--- | :--- | :--- |
| `Size` | `float?` | `null`（回落 `24f`） | 图标正方形逻辑尺寸（px）；为 `null` 时按 Token/全局默认链解析 |
| `Width` | `float?` | `null` | 显式宽度（px）；仅设 `Width` 时高度等比取 `Width` |
| `Height` | `float?` | `null` | 显式高度（px）；仅设 `Height` 时宽度等比取 `Height` |
| `Color` | `ColorRgba?` | `null` | 描边/前景色覆写；为 `null` 时继承祖先 CSS `color`（`currentColor`），自动适配 Light/Dark 主题 |
| `Fill` | `ColorRgba?` | `null` | 主描边层的内部填充色（`null` 等价于 SVG `fill="none"`）；可用于心形、星标等双色效果 |
| `StrokeWidth` | `float?` | `null`（回落 `2f`） | 24×24 viewBox 坐标系下的线宽（启用 `AbsoluteStrokeWidth` 时为视觉逻辑像素线宽） |
| `AbsoluteStrokeWidth` | `bool?` | `null`（回落 `false`） | 为 `true` 时按 `baseStrokeWidth × 24 / max(1, min(width, height))` 归一化线宽，使不同尺寸下描边粗细保持一致 |
| `StrokeCap` | `VectorStrokeCap?` | `null`（回落 `Round`） | 描边端点样式（`Butt` / `Round` / `Square`） |
| `StrokeJoin` | `VectorStrokeJoin?` | `null`（回落 `Round`） | 描边转角连接样式（`Miter` / `Round` / `Bevel`） |
| `Rotate` | `float` | `0f` | 顺时针静态旋转角度（度） |
| `Spin` | `bool` | `false` | 启用 360° / 1000ms 线性无限旋转动画；若绑定了 `Theme` 或 `Config` 且 `SeedToken.Motion == false`，自动停止动画 |
| `Animations` | `AnimationController?` | `null` | 驱动 `Spin` 的动画控制器；为 `null` 时自动从当前 `NodeArena` 关联的控制器解析 |
| `Config` | `LucideIconConfig?` | `null` | 轻量级响应式配置对象，提供共享 `Theme` 信号与响应式 `LucideIconTokenPatch` |
| `Theme` | `IReadOnlySignal<ResolvedTheme>?` | `null` | 直接绑定主题信号（例如 AntD 的 `configProvider.Theme`），用于派生 `LucideIconToken` 与感知 `SeedToken.Motion`；优先级高于 `Config.Theme` |
| `TokenPatch` | `LucideIconTokenPatch?` | `null` | 单组件级 Token 局部覆写，优先级高于 `Config.Patch` 与 `Theme` |
| `ClassName` | `string?` | `null` | 附加空格分隔的自定义 CSS 类名，与自动附加的 `lucide`、`lucide-{name}` 共同维护 |
| `OnClick` | `Action?` | `null` | 同步点击事件回调（响应 `EventKind.Click`）；卸载或置空时自动解绑 |

### 5.2 `LucideIcon` 动态组件专有属性

| 属性 | 类型 | 说明 |
| :--- | :--- | :--- |
| `Icon` | `LucideIconData?` | 直接指定图标几何描述符；非空时优先级高于 `Registry` + `Name` |
| `Registry` | `LucideIconRegistry?` | 应用自管子集注册表，用于在 `Icon` 为 `null` 时解析 `Name` |
| `Name` | `string?` | kebab-case 图标名或注册表别名（大小写不敏感） |

### 5.3 双层 `fill="currentColor"` 图标行为说明

上游 Lucide 中共有 27 个图标包含 `fill="currentColor"` 实心点或小图形（如 `palette`、`brain-circuit`、`vault`、`chart-scatter`、`key-round` 等）。`LucideIconData` 会将它们存为双层 `NodeVectorPathSpec`：

- **Layer 1（主描边层）**：描边色跟随 `Color` / `currentColor`，填充色由 `Fill` 控制（默认透明 `none`）。
- **Layer 2（填充描边层）**：填充色与描边色同时跟随 `Color` / `currentColor`，确保调色盘色点、电路节点、金库圆心在 Light / Dark 模式下都清晰还原 Lucide 原稿效果。

---

## 6. Design Token、`LucideIconTokenPatch` 与主题集成

`WowUI.Lucide.Icons` 内置基于 `[DesignToken]` 源生成器的组件级 Token 体系，同时与 `WowUI.AntDesign` 保持零耦合：

```csharp
[DesignToken]
public readonly record struct LucideIconToken(
    AliasToken Alias,
    float Size,
    float StrokeWidth,
    bool AbsoluteStrokeWidth) : IComponentToken<LucideIconToken>
```

编译期 `WowUI.Compiler`（`DesignTokenSourceGenerator`）会自动生成零反射 `LucideIconTokenPatch`（基于 `Optional<T>`），可按以下优先级链灵活覆写：

```text
显式组件属性 (Size / StrokeWidth / AbsoluteStrokeWidth)
  > 组件级 TokenPatch
    > Config.Patch (LucideIconConfig 响应式补丁)
      > Theme 派生 LucideIconToken (LucideIconToken.FromAlias)
        > LucideIconDefaults (进程级线程安全兜底: 24f / 2f / false / Round / Round)
```

### 与 Ant Design `ConfigProvider.Theme` 对接示例

```csharp
using WowUI.AntDesign;
using WowUI.Lucide.Icons;
using WowUI.Style;

// 1. 创建与 Ant Design 共享主题信号的响应式 LucideIconConfig
var lucideConfig = LucideIconConfig.ForTheme(
    configProvider.Theme,
    new LucideIconTokenPatch
    {
        Size = 20f,
        StrokeWidth = 1.75f,
        AbsoluteStrokeWidth = true
    });

// 2. 传给任意 Lucide 图标（自动响应主题切换、Motion 开关与 Patch 热更新）
var icon = new LucideRefreshCw
{
    Config = lucideConfig,
    Spin = true,
    Animations = animations
};

// 3. 运行时热更新全局图标风格，所有订阅图标立即零分配原地刷新
lucideConfig.UpdatePatch(new LucideIconTokenPatch { Size = 24f, StrokeWidth = 2f });

// 4. 如无需共享 Patch，也可直接绑定 Theme 信号（如 Gallery 中的做法）
var simpleIcon = new LucideSparkles { Theme = configProvider.Theme };
```

若仅需调整无主题场景的进程级默认值，可直接设置线程安全的 `LucideIconDefaults`（测试后调用 `LucideIconDefaults.Reset()` 复位）：

```csharp
LucideIconDefaults.Size = 20f;
LucideIconDefaults.StrokeWidth = 1.75f;
LucideIconDefaults.AbsoluteStrokeWidth = true;
```

---

## 7. 更新上游 Lucide 版本（`tools/Sync-LucideIcons.ps1`）

仓库内置纯 ASCII、兼容 Windows PowerShell 5.1 的确定性代码生成脚本 [`tools/Sync-LucideIcons.ps1`](../tools/Sync-LucideIcons.ps1)，可将任意上游 Lucide 版本一键同步为 `WowUI.Lucide.Icons` 的全部生成文件。

### 7.1 运行方式

```powershell
# 方式 A：直接从 Lucide 官方 GitHub Releases 与 unpkg/jsDelivr 自动下载并生成
.\tools\Sync-LucideIcons.ps1 -Version 1.94.0

# 方式 B：离线使用本地已下载的 icon-nodes.json 与 lucide-icons-<version>.zip
.\tools\Sync-LucideIcons.ps1 `
    -Version 1.94.0 `
    -IconNodesPath .\icon-nodes.json `
    -IconsZipPath .\lucide-icons-1.94.0.zip `
    -OutputDir .\src\WowUI.Lucide.Icons
```

### 7.2 脚本执行内容与保障

1. **全量 SVG 原语精确转换**：将 Lucide 使用的全部 6 类原语（`path`、`circle`、`ellipse`、`line`、`polyline`、`rect` 含圆角 `rx`/`ry` 夹紧规则）精确转换为 `WowUI.Style.SvgPathParser` 兼容的 `24×24` SVG 路径命令，并自动归一化独立 `<path>` 开头相对命令 `m` 以保证多元素合并坐标锚定在 `(0, 0)`。
2. **严格白名单校验（Fail-Fast）**：遇到未知 SVG 标签、未支持属性或非预期 `fill` 值立即终止报错，杜绝静默漏绘。
3. **自动拆分双层与去重别名**：自动分离 `fill="currentColor"` 到 `FilledStrokePathData`；按 `StringComparer.Ordinal` 排序输出 UTF-8（无 BOM）+ LF 文件（`Icons/LucideIcons.<Letter>.g.cs`、`Icons/LucideAliases.g.cs`、`Catalog/LucideIconCatalog.g.cs`），重复运行产生零无意义 diff。

### 7.3 升级上游版本后的核对清单

1. 若上游版本号变化，同步更新 `LucideIconDefaults.LucideVersion`（`src/WowUI.Lucide.Icons/LucideIconToken.cs`）与 `src/WowUI.Lucide.Icons/THIRD-PARTY-NOTICES.md` 中的版本号及许可证文本。
2. 运行全量验证与图标单元测试：

```powershell
dotnet test tests/WowUI.Tests/WowUI.Tests.csproj --filter "FullyQualifiedName~LucideIconsTests"
.\build\verify.ps1 -Gpu -Aot
```
