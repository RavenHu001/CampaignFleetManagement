# Mod 界面绘制与图片素材接入

大地图的舰队栏、左侧现役名册与命令页、右侧在建舰名册，都由 Mod 在运行时用 Unity UGUI 绘制。主题可替换指定的底纹、边框、按钮底和职责展开图标，未提供的素材使用内置绘制样式。舰名、数量和状态由 TextMeshPro 即时排版。舰队、潜艇原版页上的选港入口另有绘制路径，地图顶部页签、国情面板和回合按钮也属于原版界面。

## 绘制入口与对象生命周期

```mermaid
flowchart LR
    A[Mod OnUpdate] --> T[主题缓存]
    A --> M[标题主菜单主题选择器]
    M --> T
    A --> B[常备舰队控制器]
    A --> C[在建舰名册]
    A --> D[原版窗口选港]
    B --> E[舰队卡 命令页 现役名册]
    C --> F[在建舰入口与列表]
    E --> G[MapPanelSurface]
    F --> G
    G --> T
    D --> H[PortPickerUi]
    E --> I[MapPortMarkers]
    F --> I
    H --> I
```

`Mod.OnUpdate` 在帧开始时推进主题加载和选择器，再处理右键回退并更新在建舰、常备舰队和原版窗口选港。主题发布、数据、指针或布局变化会让名册设置 `_dirty`，由 `Render()` 重排。切页、原版弹窗或战役状态变化会隐藏面板并释放地图输入。现役和在建的画布分别使用 `sortingOrder` 160 和 161。 [Mod 更新入口](../../src/Mod.cs) · [现役显示与重排](../../src/StandingFleets/UI/FleetPanel.cs) · [在建舰更新](../../src/Construction/ConstructionPanel.cs)

`MapPanelSurface` 使用 `ScreenSpaceOverlay` 和 **1920 × 1080 参考画布**，`CanvasScaler` 的屏幕宽高匹配权重为 `0.5`。`Place` 把左上角为原点的 `Rect` 转成归一化锚点，`FromScreen` 将屏幕指针换回同一坐标。所列尺寸都是参考画布单位，可随屏幕缩放。以宽高比和留边设计贴图，接入时以代码中的矩形为落点。 [通用画布与坐标转换](../../src/Map/MapPanelSurface.cs)

每次重排从 `Begin()` 开始，`Draw()` 按调用顺序复用 `Tile`。每个 `Tile` 有一个底图 `Image`，需要文字时才添加 TMP 标签及裁切。`End()` 隐藏剩余槽位。舰队卡专用视口由 `BeginClip()` 建立，横向滚动时保持卡片原始布局，只遮住越界部分。搜索框、名称框与拖动预览有独立且可复用的节点，保留焦点、输入法状态和拖动层级。 [绘制池与裁切](../../src/Map/MapPanelSurface.cs) · [现役画布与拖动预览](../../src/StandingFleets/UI/FleetPanelSurface.cs)

## 大地图各区块

| 区块 | 当前尺寸与绘制方式 | 绘制入口 |
| --- | --- | --- |
| 底部舰队栏 | 左上角 `(418, 893)`，高 `178`，默认右边界 `1560`。右边界按原版「下一回合」按钮的可用空间收窄。整体底框、舰种模式底色和顶线先绘制，之后叠加筛选、舰队卡、滚动条、建队与未编组。 | [DrawDock 和 MeasureDock](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 舰队卡、建队和舰种筛选 | 舰队卡与未编组均为 `110 × 160`，卡间距 `6`，建队按钮 `44 × 160`，筛选列宽 `66`。中间卡片横向滚动，两端固定。卡片从上往下绘制舰种、队名、舰数、吨位、海上与在港数、可选维修条目和容量条。队名最多两行。 | [DrawCard 和 DrawViewFilter](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 底部命令栏 | 与舰队栏同宽，起始 `y = 826`，高 `63`。有舰队或未编组舰艇选区才绘制。命令、选区、归队坐标、反馈和修后归队开关各有自己的动态文字及状态。 | [DrawCommandConsole 和 DrawCommandButton](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 左侧现役名册与建队面板 | 名册在 `(18, 332)`，尺寸 `496 × 418`，同屏四行，步距 `62`。每行有选中底色、旗舰或指挥艇标识、港口和职责列、舰况及月费。建队面板在名册右侧，宽 `317`，沿用名册高度。 | [DrawRoster、DrawRow 和 DrawCreation](../../src/StandingFleets/UI/FleetPanel.Layout.cs) |
| 左侧命令页 | 与现役名册共用矩形。`DrawCommandPage` 绘制标题、范围、信息栏和底部按钮，正文为 `476 × 266`。移动画批次表，智能归港画港口和分配详情，职责总览按特遣舰队或港口分组。职责展开箭头支持主题图标，默认由两条细线拼出。 | [通用命令页](../../src/StandingFleets/UI/FleetPanel.Commands.cs) · [移动](../../src/StandingFleets/UI/FleetPanel.Movement.cs) · [归港结果](../../src/StandingFleets/UI/FleetPanel.SplitReturnPreview.cs) · [职责总览](../../src/StandingFleets/UI/FleetPanel.RoleOverview.cs) · [职责确认](../../src/StandingFleets/UI/FleetPanel.Roles.cs) |
| 右侧在建舰 | 入口随原版国情面板定位，高 `24–36`。名册位于国情面板左侧，宽 `300–458`，高 `500`。舰船行步距 `65`，另有搜索、筛选、状态、完工港和底部按钮。 | [Measure、Render 和 DrawRows](../../src/Construction/ConstructionPanel.Layout.cs) |
| 详情、管理窗口与拖动预览 | 双侧舰艇详情高 `130`、宽 `232–272`，位置取决于两侧剩余空间。弹出管理、重命名和报废复核页继续用面板底框和按钮。独立拖动预览尺寸 `300 × 64`，始终跟着鼠标并位于现役画布最上方。 | [舰艇详情](../../src/Map/RosterVesselDetails.cs) · [舰队管理](../../src/StandingFleets/UI/FleetPanel.Management.cs) · [在建舰操作](../../src/Construction/ConstructionPanel.Actions.cs) · [拖动预览](../../src/StandingFleets/UI/FleetPanelSurface.cs) |

## 绘制层、状态与输入

| 要替换的视觉元素 | 当前实现与适用范围 |
| --- | --- |
| 面板底框 | 通用 `Frame` 按调用方指定的 ID 分别查找底纹和边框。默认绘制由外层描边与内缩一单位的填充组成，自定义边框叠在填充上方。舰队栏另画舰种模式色条。 |
| 按钮 | 通用 `ButtonFace` 按 `active`、`enabled` 和 `danger` 选择状态，底部命令按钮由 `DrawCommandButton` 单独绘制。舰种筛选、建队和卡片拖放反馈有独立的绘制分支。 |
| 字体与状态图标 | TMP 复用战役 HUD 或已加载的字库，绘制舰名、状态、数值和按钮文字。职责展开箭头在有对应贴图时使用等比 `Image`，地图范围和默认箭头用线段绘制。 |
| 滚动条、容量条和插入线 | `PanelScroll` 根据内容范围计算滑块，名册绘制轨道与滑块。容量条和插入线由几何矩形绘制，长度或位置跟随数据与拖动。 |

通用绘制、舰队卡与命令栏的状态绘制、滚动几何分别由下列模块负责。 [MapPanelSurface](../../src/Map/MapPanelSurface.cs) · [FleetPanel.Dock](../../src/StandingFleets/UI/FleetPanel.Dock.cs) · [PanelScroll](../../src/Map/PanelScroll.cs)

两边名册的行、卡片和通用按钮通过 `_hits` 登记矩形及操作，输入框通过 Unity EventSystem 接收输入。图像美化时保留动作矩形、裁切以及命令栏按选区显示的条件。新增纯装饰层设 `raycastTarget = false`，让端口点击、地图拖拽和右键留白回退沿用现有命中规则。 [现役命中与拖动](../../src/StandingFleets/UI/FleetPanel.Gestures.cs) · [地图输入](../../src/Map/FleetPanelInput.cs) · [右键回退](../../src/Map/FleetPanelInput.RightBack.cs)

## 港旗和原版页面

- **地图候选港。** `MapPortMarkers.Show()` 将 `9 × 9` 的图标挂到原版旗标或港口按钮上，随地图定位、缩放。缺少图标时使用内置的旋转色块及轮廓。原版旗标接收点击。原版舰队页选港、在建舰选港和智能归港分配共用这个槽位。 [MapPortMarkers](../../src/Map/MapPortMarkers.cs)
- **智能归港与移动的地图信息。** `DrawSplitMap` 将世界坐标投影到现役画布，绘制范围虚线、中心港和分配标签。地图横向环绕时，标记还会检查相邻的地图副本。移动目标的指示由 `DrawMovePicker` 绘制。地图信息使用独立的非交互绘制，命令页和港旗承担实际操作。 [智能归港地图绘制](../../src/StandingFleets/UI/FleetPanel.SplitReturn.cs) · [移动目标标记](../../src/StandingFleets/UI/FleetPanel.Movement.cs)
- **原版舰队页、潜艇页的「在地图上选」。** `PortPickerUi.CreateEntry()` 创建 Unity `Button` 并复用原版字体和交互颜色。若主题未提供按钮底，复制原版按钮的 `sprite`、`Image.type` 和颜色。选港提示是排序值 `1000` 的独立画布，提示背景与文字都放行射线。保留原版列表的选港模式用 `CanvasGroup` 切换透明度和交互，再恢复原值。 [PortPickerUi](../../src/PortSelection/PortPickerUi.cs) · [选港会话](../../src/PortSelection/MapPortPicker.cs)
- **原版舰队、潜艇列表。** `FleetViewport` 继续使用原版行和 `ScrollRect`，只控制可见范围及上下 `padding`。修改原版行美术时保持等高和原有父节点布局，方便视口继续按范围激活。 [FleetViewport](../../src/Viewport/FleetViewport.cs)

## 图片接入方案

### 安装和试用素材

1. 复制示例主题文件夹到游戏的 `Mods/CampaignFleetManagement/Themes/`，保留 `<主题名>/theme.json` 和 PNG。文件夹名就是标题页面显示和保存的主题标识。 [示例主题清单](../../examples/Mods/CampaignFleetManagement/Themes/Brass%20and%20Indigo/theme.json)
2. 在标题主菜单页面右下角打开「舰队界面主题」，选择主题并等状态显示「已应用」，再进入或继续战役。打开选择器时会重新扫描含 `theme.json` 的主题目录。
3. 调整 PNG 或清单后，从战役返回标题页面，打开选择器并点「重新加载当前主题」，再在同一游戏进程中继续战役。选「默认外观」可以对照程序色块和线条。

### 清单和导出规格

把 PNG 导出到主题目录内，可以放在子目录。使用透明通道处理边角和图标轮廓，按最终显示颜色出图。程序仍绘制文字、数值和状态提示，给这些内容留出对比清晰的区域。

| 字段 | 约定 |
| --- | --- |
| `schemaVersion` | 当前为整数 `1`。 |
| `assets` | 对象，键用下表中的完整 ID，区分大小写。只填写需要替换的项。未知 ID 会被忽略。 |
| `file` | 主题目录内 PNG 的相对路径，例如 `frames/brass-frame.png`。使用普通文件和目录。 |
| `scale` | 整数 `1` 或 `2`，默认 `1`。用于换算九宫边距。 |
| `borderPx` | 四边的源图像素数，键为 `left`、`right`、`top`、`bottom`。填写时四项均为非负整数，两侧之和须小于源图对应尺寸。 |

外框和按钮底需要非零九宫边距。外框只绘制周边，按钮底同时绘制中心。背景有非零边距时用九宫拉伸，其他背景铺满目标矩形。图标和徽章省略 `borderPx` 即可等比居中。在两倍素材上填入 `16` 像素的左边距，对应参考画布上的 `8` 单位。

单张 PNG 的宽高各为 `1–4096` 像素，文件上限 `16 MiB`。单套主题的贴图像素预算为 `16,777,216`，每个加载成功的 ID 分别计入预算。清单文件上限为 `256 KiB`。 [清单与尺寸校验](../../src/Themes/ThemeAsset.cs) · [贴图像素预算](../../src/Themes/ThemeLibrary.cs)

下面的清单使用示例主题里的 `brass-frame.png`，单独替换舰队卡的普通边框。

```json
{
  "schemaVersion": 1,
  "assets": {
    "fleet.card.border.normal": {
      "file": "brass-frame.png",
      "scale": 2,
      "borderPx": { "left": 16, "right": 16, "top": 16, "bottom": 16 }
    }
  }
}
```

### 贴图 ID 与绘制位置

花括号内每个值代表独立 ID。例如 `button.command.{normal,disabled}` 表示 `button.command.normal` 和 `button.command.disabled`。尺寸以 `1920 × 1080` 参考画布为准。

| 用途 | ID | 参考尺寸与绘制位置 |
| --- | --- | --- |
| 舰队卡和未编组卡 | `fleet.card.background`、`fleet.card.border.{normal,selected,drop-allowed,drop-denied}` | 完整卡面 `110 × 160`。两类卡共用背景，拖放反馈优先于选中。 [DrawCard](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 现役名册 | `roster.in-service.{background,border}` | 名册外框 `496 × 418`。 [DrawRoster](../../src/StandingFleets/UI/FleetPanel.Layout.cs) |
| 在建名册 | `roster.construction.{background,border}` | 名册外框宽 `300–458`、高 `500`。 [Render](../../src/Construction/ConstructionPanel.Layout.cs) |
| 舰队栏与命令栏 | `fleet.dock.{background,border}`、`command.bar.{background,border}` | 宽度随底部可用空间变化，高度分别为 `178` 和 `63`。 [DrawDock 和 DrawCommandConsole](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 通用按钮 | `button.common.{normal,active,disabled,danger}` | 尺寸由调用方决定。状态优先级为激活、禁用、危险、普通。 [ButtonFace](../../src/Map/MapPanelSurface.cs) |
| 底部命令按钮 | `button.command.{normal,active,disabled,warning}` | 高 `53`、宽度可变。状态优先级为激活、禁用、警告、普通，主副标题单独绘制。 [DrawCommandButton](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 职责展开图标 | `icon.role.{collapsed,expanded}` | `12 × 12`，沿用现有展开按钮的命中范围。 [DrawRoleChevron](../../src/StandingFleets/UI/FleetPanel.RoleOverview.cs) |

### 开发版新增素材槽位

以下槽位由当前源码构建提供。仓库中的 Brass and Indigo 示例主题已包含这一轮素材，清单继续使用 `schemaVersion: 1`。

| 用途 | ID | 放置和缩放 |
| --- | --- | --- |
| 命令信息格 | `command.info.background.{normal,warning}` | 底栏的归队点、范围和反馈，以及左侧命令页的紧凑字段。高约 `24–26`、宽度可变。 |
| 现役与在建的详情窗 | `roster.detail.{background,border,portrait}` | 框体宽 `232–272`、高 `130`。立绘位于右侧，等比放入 `86 × 91` 的区域。 |
| 建队浮层 | `fleet.creation.{background,border,portrait}` | 框体为 `317 × 418`，立绘在列表区右侧，等比放入 `128 × 190` 的区域。 |
| 卡片贴角立绘 | `fleet.card.portrait` | 两类卡片共用，在卡片右侧等比放入 `62 × 82` 的区域，随舰队卡视口裁切。 |
| 加号卡 | `button.create-fleet.{normal,active,drop-allowed,drop-denied}`、`icon.create-fleet` | `44 × 160`，九宫按钮底。拖放接受或拒绝优先于打开建队窗的激活态。`+` 可以单独换成 `24 × 24` 等比图标。 |
| 舰艇行 | `roster.row.background.{normal,selected}` | 现役行高 `59`，在建行高 `61`，宽度可变。两侧共用素材，分别沿用选中提示与状态色块。 |
| 目的地徽章 | `icon.map.destination` | 移动目标和智能归港中心共用 `22 × 22` 的等比图标，没有贴图时显示内置 `+` 标记。 |

三处立绘和目的地徽章使用透明 PNG，省略 `borderPx`。立绘叠在底纹上方和文字下方，可单独安装。信息格和舰艇行的背景可以用九宫切片适配不同宽度。缺少当前状态的贴图时使用该状态的内置样式，例如普通行素材与内置选中行可以同时显示。 [新增槽位的规划与绘制入口](../planned/ui-texture-themes.md#下一轮拟新增的素材槽位) · [示例清单](../../examples/Mods/CampaignFleetManagement/Themes/Brass%20and%20Indigo/theme.json)

### 命令页、辅助控件与选港素材

| 用途 | ID | 参考尺寸与绘制位置 |
| --- | --- | --- |
| 命令页框体与空状态 | `command.page.{background,border}`、`command.empty.background` | 命令页共用左侧名册的 `496 × 418`。空状态通栏高 `87`，标题和提示由 TMP 叠加。 |
| 统计卡 | `command.metric.background.{normal,active,warning}` | 卡高 `42`，宽随统计项数量变化。警告素材优先于激活素材，缺图时沿用统计项原有的文字和外框颜色。 |
| 命令结果与表格 | `command.result.{background,border}`、`command.table.{header,row}` | 框体用于智能归港港口列表和逐舰详情。表头和行底在移动批次、港口列表和逐舰详情共用，行高随列表变化。 |
| 职责总览 | `command.roles.{group,member}` | 分组和成员的行底，各自适配其缩进。展开按钮仍用通用按钮及展开图标。 |
| 舰队栏筛选 | `button.fleet-filter.{normal,active}`、`icon.fleet.{surface,submarine,pool}` | 三个筛选按钮宽 `66`。等比图标放在 `14 × 14` 内，舰队卡共用水面与潜艇图标，未编组卡使用 `pool`。 |
| 弹层与提示 | `panel.menu.{background,border}`、`panel.dialog.{background,border}`、`panel.tooltip.{background,border}` | 菜单框体适用于舰种、港口、排序与舰艇或舰队操作。对话框适用于重命名、报废复核与确认。悬停提示使用独立框体。菜单选项继续复用通用按钮。 |
| 输入框 | `input.{search,rename,creation}.background` | 两侧搜索、舰艇和舰队重命名、建队名称各按用途取图。贴图直接更新现有 TMP 输入框的底图。 |
| 小按钮、徽章与状态 | `icon.control.{close,remove}`、`icon.roster.{flagship,commander}`、`icon.fleet.repair`、`roster.status.{port,sea}`、`roster.summary.background` | 关闭和移除图标为 `14 × 14`。旗舰与指挥艇徽章分别为 `41 × 18`、`54 × 18`，维修角章为 `37 × 19`，保留程序绘制的文字。状态列高 `18`，`sea` 用于所有非在港状态。汇总贴图同时用于现役、建队和在建名册。 |
| 滚动与容量 | `scroll.{horizontal,vertical}.{track,thumb}`、`bar.capacity.track`、`bar.capacity.fill.{normal,warning}` | 横竖轨道各有材质，滑块长度由内容计算。舰队编制和港容条共用容量素材，条高 `3–4`。 |
| 拖放 | `drag.insertion.{line,cap}`、`drag.preview.{background,stripe}` | 插入线宽 `4`、端帽为 `10 × 4`，预览为 `300 × 64`，状态条宽约 `5.4`。状态条会乘上程序的拖放颜色，推荐使用中性灰白素材。 |
| 归港与选港地图 | `icon.map.port-candidate`、`map.split.allocation.{background,warning}`、`map.split.hover.background`、`map.split.range` | 港旗旁的候选标记使用 `9 × 9` 等比图标。分配标签为 `255 × 22`，悬停底为 `295 × 26`，范围纹样按虚线段单独拉伸，线段高 `2`。 |
| 原版窗口内的选港入口 | `button.port-picker.normal`、`map.port-picker.banner` | 入口沿用原版按钮的矩形和颜色切换。提示条为独立画布的 `540 × 43`。 |

Brass and Indigo 的清单给出了上述全部 ID 的示例。每个图标、背景、边框和按钮状态分别回退。同一个 PNG 可以复用于多个 ID。 [示例清单](../../examples/Mods/CampaignFleetManagement/Themes/Brass%20and%20Indigo/theme.json) · [全部 ID 与类型](../../src/Themes/ThemeAsset.cs)

### 回退和检查

- 缺少某个 ID 时使用该状态的内置样式。仅提供普通按钮贴图时，禁用状态仍使用内置样式。已声明的文件无法读取、PNG 损坏或边距无效时，日志会以 `skipped '<ID>'` 标明原因，其余可用的素材继续应用。
- 清单无法读取、JSON 无效、版本不受支持或已知 ID 重复时，本次切换失败并保留当前主题。启动时已保存的主题加载失败则使用默认外观。应用成功后可在 `MelonLoader/Latest.log` 找到 `Fleet theme applied`，记录包含加载与跳过数量。
- 在窄画面检查九宫边角、舰队卡半张可见时的裁切、两侧名册标题的可读性和命令栏的长短按钮。用完整主题和只包含一个 ID 的主题检查普通、选中、禁用、拖放接受与拒绝的反馈。
- 在隔离战役验证主题选择后无须重启即可显示，检查拖动排序、名册勾选、右键留白回退和港旗点击。实机已用 Brass and Indigo 验证标题页切换、重载、恢复默认和旧 Sprite 回收，并在同一进程载入战役确认舰队栏、命令栏和两侧名册的渲染。
- 在隔离战役移除选中行 PNG 后，两侧保持内置选中高亮。损坏目的地徽章 PNG 后，移动目标和智能归港中心恢复内置 `+`。卡片背景省略时，独立立绘仍可显示。
- 命令页和辅助素材的回退用例覆盖了省略建队输入框底、菜单 PNG 丢失和滚动滑块、候选港图标、选港提示图损坏。输入框和选港控件保留原有节点，恢复默认外观时释放旧 Sprite。

### 接入代码

`ThemeAsset` 定义可用的 ID 及其类型。`ThemeLibrary` 在 Unity 主线程每帧最多解码一张 PNG，整套候选资源就绪后才替换旧主题，并通过 MelonPreferences 保存选择。缓存由 Mod 持有，主题纹理与 Sprite 在原版载入战役时跨越 `UnloadUnusedAssets`。`Mod.UpdateThemes` 发布后清除两侧绘制池中旧贴图的引用，同步更新输入框、拖动预览、候选港图标和选港入口与提示，再释放旧资源。 [清单与 ID](../../src/Themes/ThemeAsset.cs) · [主题缓存](../../src/Themes/ThemeLibrary.cs) · [发布与画布清理](../../src/Mod.cs)

新增 ID 时同步设置资产类型和绘制调用。面板底纹与边框通过 `Frame` 选择，单个图标可用 `Theme` 查找后交给 `Draw`。绘制池复用 `Tile.Background`，按素材应用 `Image.Type.Sliced` 或 `Simple`，切换到纯色时移除旧 Sprite。文字铺在主题底纹上时使用透明文字底，保留具有独立状态含义的色块。装饰贴图关闭射线，原有布局和命中逻辑继续决定互动范围。 [画布、贴图层与复用](../../src/Map/MapPanelSurface.cs) · [构建引用](../../CampaignFleetManagement.csproj)
