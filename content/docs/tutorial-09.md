# 第 09 章：UI 布局从基础到精通

如果你之前写过 Web CSS，先记住**两条与浏览器最容易混淆的规则**，能帮你立刻避开 80% 的布局困惑：

> [!IMPORTANT]
> 1. **默认 `flex-direction` 是 `column`（纵向）**，不是 Web 的 `row`（横向）！（见 `src/WowUI.Layout/FlexLayoutEngine.cs`：`spec.IsFlexRow ? FlexDirection.Row : FlexDirection.Column`）。想让子元素横着排，请显式写 `flex-direction: row;`。
> 2. **默认 `box-sizing` 是 `border-box`**（不支持传统 `float` / `clear` / HTML `table-layout`）。你写 `width: 360px; padding: 16px; border: 1px solid ...;`，最终边框盒总宽度就是 **360px**，不会像浏览器默认 `content-box` 那样撑到 394px。

---

## 9.1 布局工具箱：单位与四大布局原语

### ① 长度单位与计算

支持 `px`、`%`、`em`、`rem`、`auto` 以及线性 `calc()` 表达式（例如 `calc(100% - 24px)`、`calc(2rem + 8px)`）。颜色支持 `#RGB`/`#RRGGBB`/`#RRGGBBAA`、`rgb()`/`rgba()`、`hsl()`/`hsla()` 与标准命名色。

### ② 四大布局原语怎么选？

| 需求场景 | 首选方案 | 核心属性 / 组件 |
| :--- | :--- | :--- |
| **一维排列**（横向工具栏、纵向表单、居中） | **Flexbox L1** | `flex-direction`、`flex-wrap`、`flex-grow`/`shrink`/`basis`、`justify-content`、`align-items`、`align-self`、`align-content`、`order`、`gap`、`margin: auto` |
| **等距组件排布**（按钮组、标签组） | **AntD 间距容器** | `AntSpace`（`Size` / `Direction` / `Wrap`）、`AntSpaceCompact`、`AntFlex`（`Vertical` / `Justify` / `Align` / `Gap`） |
| **经典 24 列等分栅格**（KPI 行、表单列） | **AntD 24 栅格** | `AntRow`（`Gutter` / `Wrap` / `Justify` / `Align`）+ `AntCol`（`Span` / `Offset` / `Order` / `Push` / `Pull` / `Xs`–`Xxl`） |
| **二维矩阵 / 非对称主副栏**（工作台、卡片墙） | **CSS Grid L1** | `display: grid`、`grid-template-columns`/`rows`（`px`/`%`/`fr`/`auto`/`minmax()`/`repeat()`）、`grid-column`/`row` 跨轨、`row-gap`/`column-gap` |
| **悬浮角标、固定底栏、遮罩、滚动** | **定位与溢出** | `position: relative/absolute/fixed`、`top`/`right`/`bottom`/`left`/`inset`、`z-index`、`overflow: hidden | scroll`、`ScrollView` |
| **经典桌面应用骨架** | **AntD 壳组件** | `AntWindowTitleBar` + `AntLayout`（`HasSider`）+ `AntLayoutHeader` / `Sider` / `Content` / `Footer` + `AntSplitter` / `AntSplitterPanel` |

---

## 9.2 基础到复杂：`NoteDesk` 四阶段渐进布局重构

下面我们用同一套界面需求，一步步把布局从「能看」打磨到「精致专业」——每个阶段都给出**结构线框、布局代码、规则解析与调整后的效果**。

---

### 阶段 1：基础纵向堆叠（第 03 章的 `QuickNoteCard`）

```text
+-------------------------------+  width: 360px
| 今日待办             [ 置顶 ] |  <- .note-header (flex-direction: row, space-between)
| 已完成：0 项                  |
| [ 完成 +1 ]                   |  <- .note-actions (row, gap: 8px)
+-------------------------------+
```

**设计思路**：
- 外层 `.note-card` 沿纵向堆叠（`flex-direction: column; gap: 8px; padding: 16px;`），固定 `width: 360px;` 形成清晰的信息卡片。
- 顶部 `.note-header` 切换成 `row` + `justify-content: space-between; align-items: center;`，让标题靠左、按钮靠右且垂直居中。

**局限**：窗口拉宽到 `1280×800` 时，单列卡片左右大片留白，无法同时浏览列表、趋势图和 AI 助手。

---

### 阶段 2：弹性双栏工具区（Flexbox 权重分配）

```text
+-------------------------------------------------------------------+
| [输入框 (flex-grow: 1)                          ] [添加] [同步]  |  <- .add-row
+-------------------------------------------------------------------+
| [ 主栏 flex-grow: 2            ]  |  [ 副栏 flex-grow: 1        ] |  <- .split-body
|   任务列表...                     |    图表 / 状态摘要...          |
+-------------------------------------------------------------------+
```

```less
.add-row {
  flex-direction: row;
  align-items: center;
  gap: 8px;
}

.add-input {
  flex-grow: 1;       /* 吃掉所有剩余横向空间 */
  min-width: 120px;   /* 防止极窄窗口下塌陷 */
}

.add-btn {
  flex-shrink: 0;     /* 按钮绝不被挤压折行 */
  height: 36px;
  padding: 0px 16px;
}

.split-body {
  flex-direction: row;
  flex-grow: 1;
  gap: 16px;
}

.main-col { flex-grow: 2; flex-basis: 0px; flex-direction: column; }
.side-col { flex-grow: 1; flex-basis: 0px; flex-direction: column; }
```

**规则解析与效果**：
- **`flex-basis: 0px` + `flex-grow: 2 / 1`**：保证主栏和副栏严格按 **2 : 1** 瓜分剩余宽度，而不是先各自按内容宽度占位再分剩余空间。
- **按钮必加 `flex-shrink: 0`**：在窄窗口缩放时防止「添加」「同步」文字被压扁。
- 如果你想快速做横向/纵向等距排列而不想手写 `.add-row`，也可以直接用 **`AntSpace` / `AntFlex`**：
  ```csharp
  var toolbar = new AntFlex
  {
      Justify = JustifyContent.SpaceBetween,
      Align = AlignItems.Center,
      Gap = AntSpaceSize.Middle,
      Children = [/* ... */]
  };
  ```

---

### 阶段 3：24 列栅格 KPI 条 + CSS Grid 二维内容区

当仪表盘既需要「等分 4 张 KPI 卡片（宽屏一行 4 张、窄屏自动折成两行）」又需要「主副内容区有明确最小宽度约束」时，**`AntRow`+`AntCol` 与 CSS Grid 组合**最清晰：

#### ① 顶部 KPI 条（`AntRow` + `AntCol`，24 栅格自动换行）

```csharp
var kpiRow = new AntRow
{
    Gutter = (16f, 12f),  // 水平 16px（自动向每列分摊 ±8px），垂直行距 12px
    Wrap = true,
    Children =
    [
        new AntCol { Span = 6, Xs = 24, Md = 12, Lg = 6, Children = [/* 待办总数 */] },
        new AntCol { Span = 6, Xs = 24, Md = 12, Lg = 6, Children = [/* 今日完成 */] },
        new AntCol { Span = 6, Xs = 24, Md = 12, Lg = 6, Children = [/* 本周效率 */] },
        new AntCol { Span = 6, Xs = 24, Md = 12, Lg = 6, Children = [/* AI 建议 */] }
    ]
};
```

> `AntCol` 内置 `Offset`、`Order`、`Push`、`Pull` 以及 `Xs`、`Sm`、`Md`、`Lg`、`Xl`、`Xxl` 断点；当列宽之和超过 24 且 `Wrap = true` 时自动折到下一行。

#### ② 主体工作区（CSS Grid L1 + 跨行/跨列参考）

在第 08 章的 `NoteDeskWorkspace.wowui` 中，`.content-grid` 使用了 CSS Grid：

```less
.content-grid {
  display: grid;
  grid-template-columns: minmax(320px, 1.4fr) minmax(280px, 1fr);
  gap: 16px;
  padding: 16px;
  position: relative;
  flex-grow: 1;
}
```

如果要像看板一样让顶部 Hero 卡片横跨 2 列、高度跨 2 行，参考仓库真实示例 **`samples/WowUI.Demo.Shared/LayoutShowcaseDemo.wowui`**：

```less
.grid-board {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  grid-template-rows: 40px minmax(60px, 1fr);
  row-gap: 8px;
  column-gap: 12px;
}

.hero-cell {
  grid-column: 1 / span 2;
  grid-row: 1 / 3;
}

.side-cell {
  grid-column: 3;
  grid-row: 1;
}
```

**调整后的效果**：主区和侧区比例保持优雅的 `1.4 : 1`，且在 `minmax(320px, ...)` 与 `minmax(280px, ...)` 保护下不会因内容较长或窗口缩小而严重变形。

---

### 阶段 4：完整桌面工作台壳（无边框标题栏 + 可折叠侧栏 + 拖拽分栏 + 滚动 + 悬浮角标）

```text
+----------------------------------------------------------------------+
| [图标] NoteDesk 工作台              [扩展槽]            [_] [□] [×]  | <- AntWindowTitleBar
+--------------+-------------------------------------------------------+
|              | +-------------------------------------------+  [BETA] | <- position: absolute
| 全部笔记  *  | | 新建任务 & 列表        | 本周完成趋势图   |         |    (right:8 top:8 z:10)
| 工作任务     | |  [输入框] [添加]       |  ~~~~折线~~~~    |         |
| UI 设计      | |  · 整理架构笔记        +------------------+         |
|              | |  · 验证 Native AOT     | AI 助手 (X)      |         |
|  [  <<  ]    | |  · 设计工作台布局      |  气泡 + 输入框   |         |
+--------------+-------------------------------------------------------+
  AntLayoutSider          AntLayoutContent (.content-grid)
  (200px ↔ 64px)          (可嵌套 AntSplitter / overflow-y: scroll)
```

**第 08 章的 `NoteDeskWorkspace.wowui` 已经实现了这套壳层骨架！** 若你还要让左右主副栏支持**鼠标拖拽调整宽度**，只需要把 `.content-grid` 换成 `AntSplitter` + `AntSplitterPanel`：

```wowui
<AntSplitter Layout={AntSplitterLayout.Horizontal} ContainerSize={1080f}>
  <AntSplitterPanel DefaultSize={620f} Min={320f} Collapsible={true}>
    <!-- 主栏：任务面板 -->
  </AntSplitterPanel>
  <AntSplitterPanel Min={280f} Collapsible={true}>
    <!-- 副栏：图表 + AI 助手 -->
  </AntSplitterPanel>
</AntSplitter>
```

**关键定位与滚动规则**：

1. **想让 `position: absolute` 的 `BETA` 角标贴在内容区右上角，而不是跑去窗口右上角**：父容器 `.content-grid` 必须设置 `position: relative;`（它成为绝对定位包含块）。
2. **`z-index` 层叠与命中一致**：`RenderFramePipeline` 按 CSS 层叠桶零分配排序绘制（负 `z-index` → 正常流 → 定位/`z-index: 0` → 正 `z-index`），只要 `Program.cs` 中使用 **`LayoutStacking.HitTest`**，点击判定就会严格与视觉前后顺序一致。
3. **滚动容器**：给需要纵向滚动的区域设置固定或受约束高度，并加 `overflow-x: hidden; overflow-y: scroll;`（或直接使用 `WowUI.Controls.ScrollViewComponent` 接入惯性滚动物理）。
4. **无边框窗口选项**：启用 `AntWindowTitleBar` 的完整无边框体验（拖动、双击最大化、Win11 贴靠面板、macOS 红绿灯/Linux 圆形样式切换），只需在 `DesktopPlatformHost.CreateNativeWindow` 传入 `WindowCreateOptions` 并参考 `samples/WowUI.Demo.Gallery/Program.cs`。

---

## 9.3 布局性能心法：`RelayoutBoundary`、`RepaintBoundary` 与缓存

在复杂桌面界面中，掌握三个属性可以让帧率稳稳跑在 120fps（8.33ms 帧预算内）：

1. **`boundary="relayout"`（重排边界）**：固定宽高的独立面板/侧栏/卡片加上后，内部文本变更或列表增删**不会**向上冒泡触发整窗重新布局。仓库实测（10,000 节点）：全量 Flex 布局 `1,614 μs`，命中 `RelayoutBoundary` 增量重排仅 **`10.11 μs / 0 B`**！
2. **`boundary="repaint"`（重绘边界）**：静态卡片、滚动容器或独立浮层开启后，会缓存自己的不可变 `DisplayList`；其它区域刷新时直接复用。
3. **动画尽量只动合成器属性**：拖动滑块、抽屉位移、淡入淡出优先绑定 `style:translateX` / `style:translateY` / `style:opacity`，避开频繁改 `width` / `padding` / `margin`。

---

## 9.4 布局排查 4 步法

遇到元素「看不见 / 挤成一行 / 宽度为 0 / 点不到」时，按以下顺序快速定位：

1. **查 `flex-direction`**：是不是忘了容器默认是 `column`？横向排列要写 `flex-direction: row;`。
2. **查尺寸约束**：外层 `root` 有没有通过内联样式设置窗口 `Width`/`Height`？空 `<input>` 或 `flex-grow: 1` 子项的祖先有没有明确高度？
3. **查 `overflow` 与 `position`**：`absolute` 子元素是不是忘了给父容器加 `position: relative;`？弹层是不是被父容器 `overflow: hidden;` 裁掉了？
4. **按 F12 开盒模型叠加层**：下一章带你用 `InAppDevToolsPanel` 直接在 GPU 窗口里高亮查看任意节点的四层盒模型、计算样式和规则来源！

---

## 下一章

布局与视觉都已经成型！最后一章 [第 10 章：调试、热重载、测试、跨平台与 Native AOT 发布](10-devtools-hotreload-aot-and-crossplatform.md) 将帮你把 `NoteDesk` 打造成可调试、可测试、可秒级迭代并能零警告发布原生二进制的工程级应用。
