# WowUI 组件库与 Design Token 目录（Components & Tokens）

本文档汇总 WowUI 的两层控件体系：

1. **基础原语层（`WowUI.Controls`）**：滚动物理、虚拟化列表、弹层定位、Portal 浮层管理、文本编辑状态机与纯 C# 声明式构建 API。
2. **Ant Design v5 组件库（`WowUI.AntDesign`）**：涵盖 **Basic（6 类）**、**Form（7 类）**、**Feedback（6 类）**、**Data Display（6 类）** 共 25 套作用域样式表、**22 组 `[DesignToken]` 组件 Token** 及源生成 `*TokenPatch`。

---

## 1. 基础原语层（`WowUI.Controls`）

| 原语 | 核心类型 | 能力说明 |
| :--- | :--- | :--- |
| **惯性滚动** | `ScrollViewController`、`ScrollViewComponent`、`ScrollPhysicsProfile`、`ScrollPhysicsOptions`、`ScrollbarMetrics` | 支持三套滚动物理模型：`DesktopSmooth`（平滑滚轮）、`IosRubberBand`（橡皮筋过滚 + 临界阻尼弹簧回弹）、`AndroidClamped`（边界夹紧）；提供 `HandleWheel`、`BeginDrag`/`UpdateDrag`/`EndDrag`、零分配可控时钟 `Advance(deltaMs)`、`ScrollIntoView` 与滚动条拇指度量 `ComputeScrollbarMetrics` |
| **虚拟列表** | `VirtualListHost<TItem, TKey>`、`VirtualListOptions`、`VirtualListEngine`、`VirtualRange` | 直接接入 `NodeArena`、`FlexLayoutEngine`、`KeyedListReconciler` 与 `ScrollViewController`，通过顶/底占位节点与可见窗口±过扫保持恒定挂载节点数；支持定高 $O(1)$ 与变高 Fenwick 树（$O(N)$ 构建 / $O(\log N)$ 前缀查询）、`ObservableCollection<T>` 增量变更及 `ScrollToIndex` |
| **弹层定位** | `OverlayPositioner`、`OverlayPlacement`、`OverlayPlacementRequest`、`OverlayPlacementResult` | 零分配计算 12 方位弹层位置（`Top`/`TopLeft`/`TopRight`/`Bottom`/`BottomLeft`/`BottomRight`/`Left`/`LeftTop`/`LeftBottom`/`Right`/`RightTop`/`RightBottom`），支持 `AutoFlip` 自动翻转、`AutoShift` 视口边界偏移与箭头锚点计算 |
| **Portal 浮层栈** | `PortalOverlayManager`、`OverlayOptions`、`OverlayEntry`、`OverlayKind`、`OverlayDismissReason`、`OverlayPointerOutcome` | 基于 `RepaintBoundary` + `PositionType.Fixed` + 递增 `z-index` 管理多层弹窗/下拉/提示；提供遮罩、外部点击与内容命中精确分流（`ProcessPointerDown`）、`Esc` 顶层关闭以及焦点保存与恢复 |
| **文本编辑引擎** | `TextEditModel` | 基于 UAX #29 字素簇边界的光标/选区/词导航、单行与多行编辑、`MaxLength`、Undo/Redo 栈、剪贴板（`IClipboard`）、IMM32 IME 内联预编辑与提交（`IImeBridge`）及基于 `ITextMeasurer` 的光标/选区命中测试 |
| **纯 C# 声明式 UI** | `Ui`、`DeclarativeComponent`、`UiNode`、`UiElement`、`UiComponentNode<T>`、`NodeRef` | 与 `.wowui` 编译器能力对等的零反射 C# 链式声明式 API（支持 `Ui.If` / `Ui.Switch` / `Ui.For` / `Ui.Slot` / `Ui.Component<T>`） |
| **响应式槽绑定** | `ReactiveSlotBindings` | `BindConditional`、`BindKeyedList`、`BindObservableList`、`BindCommand`、`BindTextInputValue`，自动维护窗口 `ReactiveScheduler` 作用域与卸载清理 |

---

## 2. 主题系统与动效控制（`WowUI.Style` & `WowUI.AntDesign`）

### 2.1 三层 Design Token 派生链路

```text
SeedToken (+ SeedTokenPatch)
   └─► ThemeAlgorithm (Default / Dark / Compact)
          └─► MapToken (HSV 10 阶语义色板 / 字号与行高阶梯 / 阴影)
                 └─► AliasToken (语义背景 / 文本 / 边框 / 控件高度 / 动效时长)
                        └─► 22 组 ComponentToken (+ 源生成 *TokenPatch)
```

- **`ConfigProvider`**：支持嵌套主题作用域、`UpdateTheme(ThemeConfig, ...)` 实时切换 `ThemeAlgorithm.Default` / `ThemeAlgorithm.Dark` / `ThemeAlgorithm.Compact` 与主色种子，并共享 `StyleSheetCache`。
- **`ThemeSwitchCoordinator`**：仅重算已挂载组件类型的样式表（万节点暖切 `Light <-> Dark` 实测 `0 B / 0 GC`）。
  - 注册全部 25 套 AntD 样式表：
    - `AntdThemeRegistry.RegisterFoundationComponents(coordinator, config)`（6 Basic + 7 Form）
    - `DataDisplayThemeRegistry.RegisterDataDisplayComponents(coordinator)`（6 Data Display）
    - `FeedbackThemeRegistry.RegisterFeedbackComponents(coordinator)`（6 Feedback）
- **Wave 动效与全局 `Motion` 开关**：
  - `AntWaveEffect` 为按钮、复选框、单选框等提供零重排点击波纹环（`z-index: -1`，自动在 `Disabled` / `Loading` / `Text`·`Link` 按钮或 `SeedToken.Motion = false` 时抑制）。
  - 设置 `new SeedTokenPatch { Motion = false }` 并将主题同步至 `AnimationController.ApplyThemeMotion(in theme)`，可全局归零全部动效时长并瞬间落位。

---

## 3. Ant Design v5 组件全览（25 套样式表）

### 3.1 Basic 基础组件（6 类）

| 组件 | 命名空间 / 关键类型 | 核心能力 |
| :--- | :--- | :--- |
| **Button** | `AntButton`、`AntButtonType`、`AntButtonSize`、`AntButtonShape`、`ButtonStyles` | 5 种变体（`Default` / `Primary` / `Dashed` / `Text` / `Link`）、3 尺寸（`Small` / `Middle` / `Large`）、3 形状（`Default` / `Circle` / `Round`）、`Danger`、`Ghost`、`Block`、`Disabled`、`Loading`、MVVM `Command`、键盘 `Enter`/`Space` 激活与 `AntWaveEffect` |
| **Typography** | `AntTypography`、`AntTitle`、`AntText`、`AntParagraph`、`AntTypographyType` | 标题 `H1`–`H5`、语义文本（`Secondary` / `Success` / `Warning` / `Danger`）、代码样式、禁用态、段落间距与 `Ellipsis` / `MaxLines` 截断 |
| **Space** | `AntSpace`、`AntSpaceDirection`、`AntSpaceSize`、`AntSpaceAlign` | 水平/垂直间距容器，`Small` / `Middle` / `Large` 预设（对齐 `SpaceToken`）与自定义像素值、换行与对齐 |
| **Divider** | `AntDivider`、`AntDividerType`、`AntDividerOrientation` | 水平/垂直分割线、虚线模式、带文字标题（`Left` / `Center` / `Right`） |
| **Flex** | `AntFlex`、`AntFlexStyles` | 声明式弹性布局容器，集成 `SpaceToken` 间距预设、主轴/交叉轴对齐与换行 |
| **Grid** | `AntRow`、`AntCol`、`AntGridStyles` | 24 列百分比栅格系统，支持 `Span`、`Offset`、`Order`、`Push`、`Pull`、行列 `Gutter` 与自动换行 |

### 3.2 Form 表单组件（7 类）

| 组件 | 关键类型 | 核心能力 |
| :--- | :--- | :--- |
| **Input** | `AntInput`、`AntControlSize`、`AntFormStatus` | 复用 `TextEditModel`、原生剪贴板与 IMM32 IME 预编辑，支持 3 尺寸、错误/警告状态光环、`Prefix` / `Suffix`、`AllowClear`、`MaxLength`、`ReadOnly`、`Disabled` |
| **InputNumber** | `AntInputNumber` | 基于 `decimal` 精确步进（无浮点漂移），支持 `Min` / `Max` / `Step` / `Precision`、步进按钮、上下方向键与失焦范围夹紧回滚 |
| **Checkbox** | `AntCheckbox`、`AntCheckboxGroup`、`AntCheckboxOption` | 单选复选框（含 `Indeterminate` 半选态、`Space` 键切换与 `AntWaveEffect`）及多选组 |
| **Radio** | `AntRadio`、`AntRadioGroup<TValue>`、`AntRadioOption<TValue>`、`AntRadioOptionType`、`AntRadioButtonStyle` | 互斥单选与按钮模式（含 `Solid` 实心按钮变体），方向键导航自动跳过禁用项并联动 `FocusManager` |
| **Switch** | `AntSwitch`、`AntSwitchSize` | `CompositorOnly` `TranslateX` 滑块动画（零重排，遵循 `SeedToken.Motion=false` 瞬切）、`Small` 尺寸、开关文案、`Loading` 与 `Disabled` |
| **Select** | `AntSelect<TValue>`、`AntSelectOption<TValue>` | 接入 `PortalOverlayManager` + `OverlayPositioner` 自动翻转与偏移，支持 `ShowSearch` 实时过滤、`AllowClear`、键盘 `Up`/`Down`/`Enter`/`Escape` 与外部点击关闭 |
| **Form** | `AntForm`、`AntFormItem<TValue>`、`AntFormController`、`FormRules`、`FormRule<TValue>`、`AntValidationResult` | 零反射泛型校验规则（`Required` / `MinLength` / `MaxLength` / `Range` / `Predicate` / `Custom`）、自动同步 `AntFormStatus` 到 `IAntFormStatusTarget` 子控件、`Submit` 与 `ResetFields` |

### 3.3 Feedback 反馈组件（6 类）

| 组件 | 关键类型 | 核心能力 |
| :--- | :--- | :--- |
| **Modal** | `AntModal`、`ModalStyles` | 接入 `PortalOverlayManager` 居中遮罩弹层，`HeaderSlot` / `DefaultSlot` / `FooterSlot` 插槽、`Closable`、`MaskClosable`、`Keyboard`（Esc）、`ConfirmLoading` 与焦点保存恢复 |
| **Message** | `AntMessageHost`、`AntMessage`、`AntMessageType`、`AntMessageHandle` | 顶部居中轻量 Toast 队列（`Info` / `Success` / `Warning` / `Error` / `Loading`）、`MaxCount`、基于可控 `TimeProvider` 的自动消失与手动句柄关闭 |
| **Notification** | `AntNotificationHost`、`AntNotification`、`AntNotificationOptions`、`AntNotificationPlacement`、`AntNotificationHandle` | 四角通知卡片栈（`TopRight` / `TopLeft` / `BottomRight` / `BottomLeft`）、语义图标、关闭按钮与可控 `TimeProvider` 自动关闭 |
| **Tooltip** | `AntTooltip`、`TooltipStyles` | 包裹 `DefaultSlot` 触发目标，支持悬停与嵌套焦点捕获触发、12 方位自动翻转偏移与可控 `TimeProvider` 延迟 |
| **Popover** | `AntPopover`、`AntPopoverTrigger`、`PopoverStyles` | `Click` / `Hover` 双触发模式、`TitleSlot` 与 `ContentSlot`、12 方位定位、点击内容保持 vs 点击外部/Esc 关闭 |
| **Spin** | `AntSpin`、`AntSpinSize`、`SpinStyles` | 基于 `@keyframes` 与 `AnimationController` 的四点旋转加载指示器（遵循 `SeedToken.Motion=false`）、3 尺寸、`Tip` 提示与可选包裹内容遮罩层 |

### 3.4 Data Display 数据展示组件（6 类）

| 组件 | 关键类型 | 核心能力 |
| :--- | :--- | :--- |
| **Card** | `AntCard`、`AntCardSize`、`CardStyles` | `Title` / `Extra` 插槽与 `DefaultSlot` 内容区、`Bordered`、`Hoverable`（悬停 `HoverShadow` 阴影）与尺寸变体 |
| **Tag** | `AntTag`、`AntCheckableTag`、`AntTagColor`、`TagStyles` | 6 组语义色预设与 `CustomColor` 自动对比度、`Bordered`、`Closable`（支持取消关闭）与可选中标签 |
| **Badge** | `AntBadge`、`AntBadgeStatus`、`BadgeStyles` | 数字计数、`OverflowCount`（如 `99+`）、`ShowZero`、小红点 `Dot`、独立状态点（`Success` / `Processing` / `Default` / `Error` / `Warning`）与右上角锚定 |
| **Tabs** | `AntTabs`、`AntTabItem`、`AntTabType`、`TabsStyles` | `Line` 与 `Card` 风格、弹性铺满的活跃指示条（`.ant-tabs-ink-bar`）、键盘左右/`Home`/`End` 导航、`DestroyInactiveTabPane` 惰性销毁与保活双模式 |
| **List** | `AntList<TItem, TKey>`、`AntListSize`、`AntListItemRenderer<TItem>` | `Header` / `Footer` 插槽、`Bordered` / `Split` / `Size` / `EmptyText`，基于键值 LIS 与 `ObservableCollection<T>` 增量更新 |
| **Table** | `AntTable<TRow, TKey>`、`AntTableColumn<TRow>`、`AntTableSortOrder`、`AntTableSize` | 零反射强类型列定义、固定表头、三态排序（`None` / `Ascend` / `Descend`）、列级与表级过滤、斑马纹/悬停/选中行、空态，内置 `VirtualListHost<TRow, TKey>` 支持万行真虚拟化恒定节点数 |

---

## 4. 全部 22 组 AntD v5 `[DesignToken]` 组件 Token 对照表

所有 22 组组件 Token 均实现 `IComponentToken<TSelf>` 并标注 `[DesignToken]`，由 `DesignTokenSourceGenerator` 在编译期自动生成对应的零反射 `*TokenPatch` 覆写结构（无运行时反射）。

| # | 分组 | ComponentToken | 源生成 Patch | Light 默认关键值 | Dark+Compact 关键值 |
| :-: | :--- | :--- | :--- | :--- | :--- |
| 1 | Basic | `ButtonToken` | `ButtonTokenPatch` | `ControlHeight=32`, `SM=24`, `LG=40`, `PaddingInline=15`, `BorderRadius=6` | `ControlHeight=28`, `PaddingInline=11` |
| 2 | Basic | `TypographyToken` | `TypographyTokenPatch` | `TitleFontWeight=600`, `TitleMarginTopEm=1.2`, `TitleMarginBottomEm=0.5` | 继承暗色标题与语义色板 |
| 3 | Basic | `DividerToken` | `DividerTokenPatch` | `LineWidth=1`, `HorizontalMarginBlock=24` | `HorizontalMarginBlock=16` |
| 4 | Basic | `SpaceToken` | `SpaceTokenPatch` | `GapSmall=8`, `GapMiddle=16`, `GapLarge=24` | `GapSmall=4`, `GapMiddle=12`, `GapLarge=20` |
| 5 | Form | `InputToken` | `InputTokenPatch` | `ControlHeight=32`, `PaddingInline=11` | `ControlHeight=28`, `PaddingInline=7` |
| 6 | Form | `CheckboxToken` | `CheckboxTokenPatch` | `CheckboxSize=16`, `BorderRadius=4` | `CheckboxSize=14` |
| 7 | Form | `RadioToken` | `RadioTokenPatch` | `RadioSize=16`, `DotSize=6` | `RadioSize=14` |
| 8 | Form | `SwitchToken` | `SwitchTokenPatch` | `TrackHeight=22`, `TrackMinWidth=44`, `HandleSize=18`, `MotionDurationMs=200` | `TrackHeightSM=14` |
| 9 | Form | `SelectToken` | `SelectTokenPatch` | `OptionHeight=32`, `DropdownMaxHeight=256`, `ZIndexPopup=1050` | `OptionHeight=28` |
| 10 | Form | `FormToken` | `FormTokenPatch` | `ItemMarginBottom=24`, `LabelHeight=32` | `ItemMarginBottom=16` |
| 11 | Data Display | `CardToken` | `CardTokenPatch` | `HeaderHeight=56`, `HeaderHeightSM=38`, `BodyPadding=24`, `BodyPaddingSM=12` | `HeaderHeight=48`, `BodyPadding=16` |
| 12 | Data Display | `TagToken` | `TagTokenPatch` | `FontSize=12`, `PaddingInline=7`, `BorderRadius=4` | `PaddingInline=4` |
| 13 | Data Display | `BadgeToken` | `BadgeTokenPatch` | `IndicatorHeight=20`, `IndicatorHeightSM=14`, `DotSize=6`, `StatusSize=6` | 继承暗色错误色与反白字色 |
| 14 | Data Display | `TabsToken` | `TabsTokenPatch` | `CardHeight=40`, `HorizontalItemGutter=32`, `InkBarThickness=2` | `CardHeight=36` |
| 15 | Data Display | `ListToken` | `ListTokenPatch` | `ContentWidth=220`, `ItemPaddingVertical=12`, `ItemPaddingHorizontal=24` | `ItemPaddingVertical=8`, `ItemPaddingHorizontal=16` |
| 16 | Data Display | `TableToken` | `TableTokenPatch` | `RowHeight=48`, `CellPaddingInline=16` | `RowHeight=40`, `CellPaddingInline=12` |
| 17 | Feedback | `ModalToken` | `ModalTokenPatch` | `DefaultWidth=520`, `HeaderPaddingHorizontal=24` | `HeaderPaddingHorizontal=16` |
| 18 | Feedback | `MessageToken` | `MessageTokenPatch` | `ContentPaddingVertical=9`, `ContentPaddingHorizontal=12`, `TopOffset=8`, `ZIndexPopup=1010` | `ContentPaddingVertical=5` |
| 19 | Feedback | `NotificationToken` | `NotificationTokenPatch` | `Width=384`, `PaddingVertical=20`, `PaddingHorizontal=24`, `ZIndexPopup=1050` | `PaddingVertical=16`, `EdgeMargin=16` |
| 20 | Feedback | `TooltipToken` | `TooltipTokenPatch` | `MaxWidth=250`, `PaddingVertical=6`, `PaddingHorizontal=8`, `ZIndexPopup=1070` | 继承 `ColorBgSpotlight` |
| 21 | Feedback | `PopoverToken` | `PopoverTokenPatch` | `TitleMinWidth=177`, `InnerPadding=12`, `ZIndexPopup=1030` | `InnerPadding=8` |
| 22 | Feedback | `SpinToken` | `SpinTokenPatch` | `DotSizeSM=14`, `DotSize=20`, `DotSizeLG=32`, `ContentHeight=400`, `SpinDurationMs=1200` | 继承主题主色与半透明遮罩 |

---

## 5. 运行交互式 Component Gallery

仓库内置 `samples/WowUI.Demo.Gallery`，同屏展示上述全部组件并提供实时主题编辑器（切换 Light / Dark / Dark+Compact、主色与 Motion 开关）：

```powershell
# 启动交互式 Vulkan GPU 窗口
dotnet run --project samples/WowUI.Demo.Gallery

# 指定暗色紧凑 + 紫色主色并截屏
dotnet run --project samples/WowUI.Demo.Gallery -- --theme compact --primary #722ED1 --screenshot artifacts\gallery.bmp

# 无头自动化校验（10,000 行虚拟 Table 仅挂载 11 行可见节点）
dotnet run --project samples/WowUI.Demo.Gallery -- --headless
```
