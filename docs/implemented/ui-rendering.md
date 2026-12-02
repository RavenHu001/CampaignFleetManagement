# Mod 界面绘制与图片素材接入

大地图的舰队栏、左侧现役名册与命令页、右侧在建舰名册，都由 Mod 在运行时用 Unity UGUI 绘制。背景和按钮主要由纯色 `Image` 叠成，舰名、数量和状态由 TextMeshPro 即时排版。图片美化可从这些区域的底框、按钮和图标入手。舰队、潜艇原版页上的选港入口另有绘制路径，地图顶部页签、国情面板和回合按钮也属于原版界面。

## 绘制入口与对象生命周期

```mermaid
flowchart LR
    A[Mod OnUpdate] --> B[常备舰队控制器]
    A --> C[在建舰名册]
    A --> D[原版窗口选港]
    B --> E[舰队卡 命令页 现役名册]
    C --> F[在建舰入口与列表]
    E --> G[MapPanelSurface]
    F --> G
    D --> H[PortPickerUi]
    E --> I[MapPortMarkers]
    F --> I
    H --> I
```

`Mod.OnUpdate` 先处理右键回退，再更新在建舰、常备舰队和原版窗口选港。大地图的两个名册根据数据、指针和布局变化设置 `_dirty`，由 `Render()` 重排。切页、原版弹窗或战役状态变化会隐藏面板并释放地图输入。现役和在建的画布分别使用 `sortingOrder` 160 和 161。 [Mod 更新入口](../../src/Mod.cs) · [现役显示与重排](../../src/StandingFleets/UI/FleetPanel.cs) · [在建舰更新](../../src/Construction/ConstructionPanel.cs)

`MapPanelSurface` 使用 `ScreenSpaceOverlay` 和 **1920 × 1080 参考画布**，`CanvasScaler` 的屏幕宽高匹配权重为 `0.5`。`Place` 把左上角为原点的 `Rect` 转成归一化锚点，`FromScreen` 将屏幕指针换回同一坐标。所列尺寸都是参考画布单位，可随屏幕缩放。以宽高比和留边设计贴图，接入时以代码中的矩形为落点。 [通用画布与坐标转换](../../src/Map/MapPanelSurface.cs)

每次重排从 `Begin()` 开始，`Draw()` 按调用顺序复用 `Tile`。每个 `Tile` 有一个底图 `Image`，需要文字时才添加 TMP 标签及裁切。`End()` 隐藏剩余槽位。舰队卡专用视口由 `BeginClip()` 建立，横向滚动时保持卡片原始布局，只遮住越界部分。搜索框、名称框与拖动预览有独立且可复用的节点，保留焦点、输入法状态和拖动层级。 [绘制池与裁切](../../src/Map/MapPanelSurface.cs) · [现役画布与拖动预览](../../src/StandingFleets/UI/FleetPanelSurface.cs)

## 大地图各区块

| 区块 | 当前尺寸与绘制方式 | 绘制入口 |
| --- | --- | --- |
| 底部舰队栏 | 左上角 `(418, 893)`，高 `178`，默认右边界 `1560`。右边界按原版「下一回合」按钮的可用空间收窄。整体底框、舰种模式底色和顶线先绘制，之后叠加筛选、舰队卡、滚动条、建队与未编组。 | [DrawDock 和 MeasureDock](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 舰队卡、建队和舰种筛选 | 舰队卡与未编组均为 `110 × 160`，卡间距 `6`，建队按钮 `44 × 160`，筛选列宽 `66`。中间卡片横向滚动，两端固定。卡片从上往下绘制舰种、队名、舰数、吨位、海上与在港数、可选维修条目和容量条。队名最多两行。 | [DrawCard 和 DrawViewFilter](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 底部命令栏 | 与舰队栏同宽，起始 `y = 826`，高 `63`。有舰队或未编组舰艇选区才绘制。命令、选区、归队坐标、反馈和修后归队开关各有自己的动态文字及状态。 | [DrawCommandConsole 和 DrawCommandButton](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 左侧现役名册与建队面板 | 名册在 `(18, 332)`，尺寸 `496 × 418`，同屏四行，步距 `62`。每行有选中底色、旗舰或指挥艇标识、港口和职责列、舰况及月费。建队面板在名册右侧，宽 `317`，沿用名册高度。 | [DrawRoster、DrawRow 和 DrawCreation](../../src/StandingFleets/UI/FleetPanel.Layout.cs) |
| 左侧命令页 | 与现役名册共用矩形。`DrawCommandPage` 绘制标题、范围、信息栏和底部按钮，正文为 `476 × 266`。移动画批次表，智能归港画港口和分配详情，职责总览按特遣舰队或港口分组。职责展开箭头目前由两条细线拼出。 | [通用命令页](../../src/StandingFleets/UI/FleetPanel.Commands.cs) · [移动](../../src/StandingFleets/UI/FleetPanel.Movement.cs) · [归港结果](../../src/StandingFleets/UI/FleetPanel.SplitReturnPreview.cs) · [职责总览](../../src/StandingFleets/UI/FleetPanel.RoleOverview.cs) · [职责确认](../../src/StandingFleets/UI/FleetPanel.Roles.cs) |
| 右侧在建舰 | 入口随原版国情面板定位，高 `24–36`。名册位于国情面板左侧，宽 `300–458`，高 `500`。舰船行步距 `65`，另有搜索、筛选、状态、完工港和底部按钮。 | [Measure、Render 和 DrawRows](../../src/Construction/ConstructionPanel.Layout.cs) |
| 详情、管理窗口与拖动预览 | 双侧舰艇详情高 `130`、宽 `232–272`，位置取决于两侧剩余空间。弹出管理、重命名和报废复核页继续用面板底框和按钮。独立拖动预览尺寸 `300 × 64`，始终跟着鼠标并位于现役画布最上方。 | [舰艇详情](../../src/Map/RosterVesselDetails.cs) · [舰队管理](../../src/StandingFleets/UI/FleetPanel.Management.cs) · [在建舰操作](../../src/Construction/ConstructionPanel.Actions.cs) · [拖动预览](../../src/StandingFleets/UI/FleetPanelSurface.cs) |

## 绘制层、状态与输入

| 要替换的视觉元素 | 当前实现与适用范围 |
| --- | --- |
| 面板底框 | `Frame` 先画 `Line` 矩形，再画内缩一单位的 `Panel`。换这里会影响两边名册、命令页、详情和多种弹窗。舰队栏另叠有水面青绿、潜艇蓝紫的底色。 |
| 按钮 | 通用 `ButtonFace` 按 `active`、`enabled` 和 `danger` 选择描边与底色。底部三条命令由 `DrawCommandButton` 单独绘制主副标题。舰种筛选、建队、卡片拖放高亮也各有独立绘制分支。 |
| 字体与状态图标 | TMP 复用战役 HUD 或已加载的字库。舰种符号、`+`、`×` 等目前是文本，职责展开箭头与地图范围是线段。舰名、状态和数值继续由现有文本层处理，图标可单独使用 `Image`。 |
| 滚动条、容量条和插入线 | `PanelScroll` 根据内容范围计算滑块，名册绘制轨道与滑块。容量条和插入线由几何矩形绘制，长度或位置跟随数据与拖动。 |

通用绘制、舰队卡与命令栏的状态绘制、滚动几何分别由下列模块负责。 [MapPanelSurface](../../src/Map/MapPanelSurface.cs) · [FleetPanel.Dock](../../src/StandingFleets/UI/FleetPanel.Dock.cs) · [PanelScroll](../../src/Map/PanelScroll.cs)

两边名册的行、卡片和通用按钮通过 `_hits` 登记矩形及操作，输入框通过 Unity EventSystem 接收输入。图像美化时保留动作矩形、裁切以及命令栏按选区显示的条件。新增纯装饰层设 `raycastTarget = false`，让端口点击、地图拖拽和右键留白回退沿用现有命中规则。 [现役命中与拖动](../../src/StandingFleets/UI/FleetPanel.Gestures.cs) · [地图输入](../../src/Map/FleetPanelInput.cs) · [右键回退](../../src/Map/FleetPanelInput.RightBack.cs)

## 港旗和原版页面

- **地图候选港。** `MapPortMarkers.Show()` 将 `9 × 9` 的旋转色块及轮廓挂到原版旗标或港口按钮上，随地图定位、缩放。原版旗标接收点击。旧版选港入口、大地图在建舰选港和智能归港分配都调用它，改此处会一起影响三处标记。 [MapPortMarkers](../../src/Map/MapPortMarkers.cs)
- **智能归港与移动的地图信息。** `DrawSplitMap` 将世界坐标投影到现役画布，绘制范围虚线、中心港和分配标签。地图横向环绕时，标记还会检查相邻的地图副本。移动目标的指示由 `DrawMovePicker` 绘制。地图信息使用独立的非交互绘制，命令页和港旗承担实际操作。 [智能归港地图绘制](../../src/StandingFleets/UI/FleetPanel.SplitReturn.cs) · [移动目标标记](../../src/StandingFleets/UI/FleetPanel.Movement.cs)
- **原版舰队页、潜艇页的「在地图上选」。** `PortPickerUi.CreateEntry()` 创建 Unity `Button`，复制原版按钮的 `sprite`、`Image.type`、颜色和字体样式。选港提示是排序值 `1000` 的独立画布，提示背景与文字都放行射线。保留原版列表的选港模式用 `CanvasGroup` 切换透明度和交互，再恢复原值。 [PortPickerUi](../../src/PortSelection/PortPickerUi.cs) · [选港会话](../../src/PortSelection/MapPortPicker.cs)
- **原版舰队、潜艇列表。** `FleetViewport` 继续使用原版行和 `ScrollRect`，只控制可见范围及上下 `padding`。修改原版行美术时保持等高和原有父节点布局，方便视口继续按范围激活。 [FleetViewport](../../src/Viewport/FleetViewport.cs)

## 图片接入方案

首批素材按用途拆分，便于根据现有矩形复用。透明 PNG 可保留边缘留白，尺寸可提交两倍参考分辨率。背景由程序按目标面积缩放，名称、数值和按钮说明仍使用语言与状态数据。

| 素材 | 交付规格 | 第一处接入位置 |
| --- | --- | --- |
| 通用面板框与底纹 | 分别提供可九宫切片的边框和底纹。标明四边需要保留的像素宽度，长边和中心预留可拉伸区域。 | `MapPanelSurface.Frame`。舰队栏整条底框可以在 `DrawDock` 单独指定同系列素材。 |
| 舰队卡底与边框 | 按 `110 × 160` 参考比例。准备普通、选中、可接收拖放、拒绝拖放的可区分样式，或用一张通用底配状态描边。 | `DrawCard`。水面和潜艇可继续沿用青绿与蓝紫状态色。 |
| 按钮底与小图标 | 按钮底适配宽高变化，并标注普通、激活、禁用、警告配色。狭窄的建队按钮和小图标各自交付。 | `ButtonFace`、`DrawCommandButton`、`DrawViewFilter`、建队按钮和展开箭头。 |
| 轨道、滑块与容量填充 | 短轴保留清楚的轮廓，长轴支持延伸。容量条按占用动态改变长度。 | 左右名册的滚动条绘制与 `DrawCapacityFill`。 |
| 港旗附加标记 | 单独的高辨识度小图标。以 `9 × 9` 原版局部矩形预览缩放效果。 | `MapPortMarkers.Show`。挂点、缩放与原版港口按钮保持一致。 |

代码接入时可沿用 `Tile.Background` 的 `Image`，让绘制调用传入可选 `Sprite`。固定角部用带 `border` 的 Sprite 与 `Image.Type.Sliced`，图标按需要保留宽高比。现有颜色仍可给中性素材着色，已有完整配色的图片可使用白色着色以保持原色。每次复用 `Tile` 时按当次绘制重新设置 `sprite`、`type`、颜色和射线状态。这样同一槽位在舰队卡、线段和纯色背景之间切换时会回到正确的样式。

纹理解码和 Sprite 创建适合放在独立的共享缓存中，由主题首次加载或资源刷新触发。画布重排只取缓存引用，释放由 Mod 创建的资源时同步处理主题和画布生命周期。当前发行包提供 DLL 和说明，接入时可确定外部素材目录或内嵌资源，并让缺图的控件沿用现有纯色样式。本机开发用的 IL2CPP 互操作程序集包含 `ImageConversion.LoadImage` 和 `Sprite.Create`。采用 PNG 解码时，项目需要引用目标游戏构建的 `UnityEngine.ImageConversionModule` 并核对其签名。 [构建引用](../../CampaignFleetManagement.csproj) · [v0.6.0 安装包](../../release/v0.6.0/CampaignFleetManagement-v0.6.0.zip)

接入首套素材后可依次查看三种舰种模式、窄宽度卡片裁切、命令栏按需显示、左右详情窗并列和智能归港港旗。对照短中文名、长外文名、禁用与超额样式，再检查拖动编队、右键留白和缩放海图时的输入。
