# 第 07 章：Design Token、Token-CSS 与动效换肤

为什么 WowUI 能够做到在 10,000 个活动节点上瞬间切换亮色/暗色主题且稳态零托管分配？答案就是对标 Ant Design v5 的 **三层 Design Token 派生体系 + 哈希缓存样式表 + 零反射 `TokenPatch` 源生成器**。

---

## 7.1 三层派生体系与局部嵌套换肤

```mermaid
flowchart LR
    SEED["SeedToken (设计基因: ColorPrimary / BorderRadius / FontSize / Motion)"] --> ALG["ThemeAlgorithm[] (Default / Dark / Compact / 自定义)"]
    ALG --> MAP["MapToken (5 组 10 阶语义色板 / 字号与行高阶梯 / 控件高度)"]
    MAP --> ALIAS["AliasToken (语义别名: ColorBgContainer / ColorText / BoxShadow)"]
    ALIAS --> COMP["ComponentToken (ButtonToken / CardToken / 自定义 NoteBadgeToken)"]
    COMP --> CACHE["StyleSheetCache (ThemeHash + StyleKey + PatchHash)"]
```

- **`SeedToken`**：只放最核心的设计基因（如 `ColorPrimary = #1677FF`、`Motion = true`）。
- **`ThemeAlgorithm`**：支持数组叠加，例如 `[ThemeAlgorithm.Dark, ThemeAlgorithm.Compact]` 会先应用暗色再叠加紧凑密度。
- **`MapToken` & `AliasToken`**：由 `FastColor`（移植 `@ant-design/colors` HSV 10 阶算法）自动推导出 `ColorPrimaryHover`、`ColorPrimaryActive`、`ColorBgContainer`、`ColorBgLayout`、`ColorBorderSecondary` 等语义值。
- **嵌套局部换肤**：在 Ant Design 应用里，可以用 `<AntConfigProvider>` 包裹子树，让主内容保持亮色、某块侧栏局部使用暗色/紧凑或不同 `ComponentSize` / `Direction` (LTR/RTL) / `Locale` (`AntLocale.ZhCN` / `EnUS`)，并且兄弟子树之间彼此隔离、互不覆盖：

```wowui
<AntConfigProvider Theme={SidebarDarkTheme} ComponentSize={AntControlSize.Small}>
  <!-- 此区域内自动使用暗色 + 紧凑小尺寸 -->
  <slot />
</AntConfigProvider>
```

---

## 7.2 实战：创建自定义 `[DesignToken]` 与自动 `*TokenPatch`

在传统 JS 里，覆盖几个字段只需写 `{ ...parentToken, pillHeight: 30 }`；在 C# Native AOT 下若用反射合并会触发裁剪错误。WowUI 的解法是给 Token 结构体标注 **`[DesignToken]`**，由 `WowUI.Compiler` 在编译期自动生成零反射 **`<Name>Patch`**（字段类型为零装箱 **`Optional<T>`**，精准区分「未设置」和「设为默认值」）。

在 `G:\work\NoteDesk` 下新建 `Theme\` 目录并创建 **`Theme\NoteBadgeToken.cs`**：

```powershell
New-Item -ItemType Directory -Force -Path G:\work\NoteDesk\Theme | Out-Null
```

写入以下代码：

```csharp
using WowUI.Style;

namespace NoteDesk.Theme;

[DesignToken]
public readonly record struct NoteBadgeToken(
    AliasToken Alias,
    float PillHeight,
    ColorRgba HighlightBg) : IComponentToken<NoteBadgeToken>
{
    static NoteBadgeToken IComponentToken<NoteBadgeToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    public static NoteBadgeToken FromAlias(in AliasToken alias, in NoteBadgeTokenPatch patch = default)
    {
        var defaults = new NoteBadgeToken(
            alias,
            PillHeight: alias.ControlHeightSM,
            HighlightBg: alias.ColorPrimaryBg);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
```

### 使用生成的 `NoteBadgeTokenPatch`

```csharp
var patch = new NoteBadgeTokenPatch { PillHeight = 30f };
var resolved = NoteBadgeToken.FromAlias(config.Theme.Value.Alias, in patch);
Console.WriteLine($"[Token] PillHeight={resolved.PillHeight}, HighlightBg={resolved.HighlightBg.ToHex()}");
```

- `PillHeight` 被精准覆写为 `30f`。
- 未设置的 `HighlightBg` 自动保留 `alias.ColorPrimaryBg`（并随亮/暗主题动态变化）。
- 也可以在 `.wowui` 的 `<style scoped token="NoteBadgeToken">` 中直接写 `{token.PillHeight}` 与 `{token.HighlightBg}`（引用父层成员时写 `{token.Alias.ColorText}`）。

> [!NOTE]
> `[DesignToken]` 必须标记在非泛型顶层 `struct` / `class` 上，并具备匹配构造或无参构造，否则编译期会报 **`WOW020`**。仓库 `WowUI.AntDesign` 中全部 **57 组**组件 Token（如 `ButtonToken`、`CardToken`、`InputToken`、`LayoutToken`、`WindowTitleBarToken`）均采用这套完全相同的机制。

---

## 7.3 `<style scoped lang="less">` 常用技巧速查

```less
<style scoped lang="less" token="AliasToken">
@pad: 8px;
@brand: {token.ColorPrimary};

// 1. 带默认值的 Mixin（内置循环调用检测 WOW014）
.pill(@h: 28px) {
  height: @h;
  border-radius: @h / 2;
}

.action-btn {
  .pill(34px);
  padding: (@pad / 2) (@pad * 2);
  background: @brand;
  color: #FFFFFF;

  // 2. 颜色函数：静态色在编译期折叠；动态 Token 色编译为 FastColor 运算
  &:hover {
    background: lighten(@brand, 15%);
  }

  &:active {
    background: darken(@brand, 15%);
  }

  // 3. 全部 7 种 [data-*] 属性选择器 + 8 种伪类（:hover/:active/:focus/:focus-visible/:disabled/:checked/:selected/:loading）
  &[data-variant="ghost"] {
    background: fade(@brand, 15%);
    color: @brand;
  }
}
</style>
```

- **支持的 CSS 属性检查**：未识别的属性或非法静态值会触发带精确行列号的 **`WOW011`** 警告，不会静默忽略。
- **多源样式层叠**：一个组件可同时 `@import` 多份 `.css`/`.less` 再加本地 `<style>`，按「外部声明顺序 → 本地 `<style>` 最后」以正常 CSS 特异性合并。
- **纯 C# CSS-in-C# 样式工厂**：适合变体矩阵庞大的组件库（参考 `src/WowUI.AntDesign/Components/DataDisplay/AntCard.wowui.cs` 中的 `CardStyles.Generate`）。

---

## 7.4 性能感知的主题切换与帧驱动动效

### ① 为什么切换主题极快？

`StyleResolver` 对每个 CSS 属性维护变更影响掩码：

- **`CompositorOnly`**（`transform`、`opacity`）：跳过布局与 `DisplayList` 重录。
- **`PaintOnly`**（`color`、`background`、`border-color`、`box-shadow`）：**零重排**，只重录受影响的 `RepaintBoundary`。
- **`LayoutAffecting`**（`width`、`padding`、`font-size`、`gap`，例如切到 `CompactAlgorithm`）：只重排受影响子树并止步于 `RelayoutBoundary`。

仓库实测（`docs/BENCHMARKS_AND_AOT.md`，10,000 节点，BenchmarkDotNet Release）：暖切 `Light ↔ Dark`（`PaintOnly`）均值 **1.153 ms / 0 B**，暖切 `Light ↔ Dark+Compact`（`LayoutAffecting`）均值 **1.216 ms / 0 B**。

### ② 协调多组件换肤：`ThemeSwitchCoordinator`

当你使用 `AntdFullThemeRegistry.RegisterAllComponents(coordinator, config)` 时，`ThemeSwitchCoordinator` 会只重算**当前已挂载的组件种类**样式表，完全跳过未挂载的类型。

### ③ 可选色彩过渡（`D-04`）与全局 `Motion` 开关

WowUI 默认主题切换是**瞬时零开销**的；如果你希望 `Light ↔ Dark` 切换时带平滑的 `PaintOnly` 色彩渐变，只要把 `AnimationController` 挂到 `RenderFramePipeline`（第 04 章已完成），并在主题配置中传入 `ThemeTransitionOptions`：

```csharp
var options = new ThemeTransitionOptions
{
    DurationMs = 200f,
    Easing = CssEasing.MotionEaseInOut
};
```

当用户或测试把 `SeedTokenPatch { Motion = false }` 传入 `ConfigProvider` 时，`animations.ApplyThemeMotion(in theme)` 会自动关闭所有 `transition`、`@keyframes` 以及 `AntIcon` / `LucideIcon` 的 `Spin` 动画，做到 **0 帧瞬切**（非常适合无障碍「减少动态效果」设置和确定性截图测试）。

---

## 下一章

现在你已经掌握了组件、响应式和视觉 Token。接下来进入最激动人心的 [第 08 章：各类组件库选型、使用与组合实战](08-component-libraries-and-composition.md)，一次性理清仓库里全部 8 个 UI 与图标库，并把它们组合进 `NoteDesk` 工作台！
