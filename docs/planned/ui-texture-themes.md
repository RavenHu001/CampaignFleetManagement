# 界面贴图主题规划

v0.9.0 支持舰队卡、舰队栏、现役与在建名册的框体、命令栏、按钮和职责展开图标。v1.0.0 补齐信息格、两类浮窗、卡片贴角、加号卡、舰艇行和目的地徽章，并接入本页列出的命令页、辅助控件和选港素材。主题可以只替换一个视觉元素，其余各项使用内置样式。文字、状态判定、布局和点击区域继续由程序控制。 [实装接口与素材规格](../implemented/ui-rendering.md#图片接入方案)

## 标题主菜单页面

1. 在游戏标题主菜单页面打开「舰队界面主题」。列表在每次打开时扫描主题目录，显示「默认外观」、已安装的主题和当前选中项。
2. 点选主题后加载并应用。成功后由 Mod 自动保存选择，在同一次游戏运行中进入或继续战役即可看到新外观。战役中的玩家可以先按原版流程保存，再返回标题主菜单切换并载入战役。
3. 制作或调整贴图时，可在游戏运行中保存 PNG，再通过「重新加载当前主题」应用。要恢复内置样式，选择「默认外观」。

入口显示在游戏标题主菜单页面，离开该页面时收起。选择器使用内置样式，可在页面上使用独立画布，也可利用已有画布。具体摆放位置和挂载方式以实机版面为准。大地图沿用原有控件布局和输入规则。

## 主题目录与安装更新

主题放在游戏目录的 `Mods/CampaignFleetManagement/Themes/<主题名>/`，加载器以 MelonLoader 的 `ModsDirectory` 定位。每份主题有一份 `theme.json` 和所需的 PNG，清单路径以主题目录为基准。

```text
Mods/
├── CampaignFleetManagement.dll
└── CampaignFleetManagement/
    └── Themes/
        └── Example/
            ├── theme.json
            └── fleet-card-border.png
```

- 安装主题时，将整个主题文件夹放入 `Themes/`。多个主题可以同时安装，文件夹名作为保存选择时使用的标识。
- 更新 Mod 本体时只替换 `Mods/CampaignFleetManagement.dll`。更新主题时替换对应的主题文件，修改过的主题可复制为另一个目录。
- 制作主题时可复制已有主题并改名，然后替换 PNG。文件名、相对路径、素材倍率或切片边距变动时，更新 `theme.json`。

## 贴图 ID 与规格

下表为 v0.9.0 已实装的槽位。尺寸以现有 `1920 × 1080` 参考画布为基准，宽高可随运行时布局变化。花括号表示一组独立 ID，例如 `button.common.normal` 和 `button.common.disabled`。每个 ID 可独立提供或省略。

| 用途 | 贴图 ID | 规格 |
| --- | --- | --- |
| 舰队卡与未编组卡 | `fleet.card.background`、`fleet.card.border.{normal,selected,drop-allowed,drop-denied}` | 完整卡面参考 `110 × 160`。两类卡共用底纹，边框按状态九宫切片。 |
| 现役与在建名册 | `roster.in-service.{background,border}`、`roster.construction.{background,border}` | 现役 `496 × 418`，在建宽 `300–458`、高 `500`，两者的边框均九宫切片。 |
| 舰队栏与命令栏 | `fleet.dock.{background,border}`、`command.bar.{background,border}` | 宽度可变，高度分别为 `178` 和 `63`。长边和中心可拉伸，四角九宫切片。 |
| 通用按钮 | `button.common.{normal,active,disabled,danger}` | 宽高随调用方变化，按钮底九宫切片。 |
| 命令按钮 | `button.command.{normal,active,disabled,warning}` | 宽度可变，高 `53`，按钮底九宫切片，主副标题沿用文字层。 |
| 职责展开图标 | `icon.role.{collapsed,expanded}` | 参考 `12 × 12`，等比居中，缺图时画现有线条箭头。 |

素材采用带透明通道的 PNG。清单的 `schemaVersion` 首版为 `1`，`assets` 按 ID 指定相对路径 `file`、素材倍率 `scale` 和需要时的四边尺寸 `borderPx`。倍率可用 `1` 或 `2`，省略时为 `1`。边距以源图片像素填写。九宫切片时，同一轴的两侧边距之和须小于源图该轴的尺寸。背景可直接拉伸，也可用 `borderPx` 限定切片，边框只绘制四周，按钮底绘制四周和中心。

单张 PNG 最大为 `4096 × 4096` 像素、`16 MiB`，单套主题的贴图总量上限为 `16,777,216` 像素，清单上限为 `256 KiB`。

这份清单只替换舰队卡的普通边框。左右边各 `16` 源像素，在两倍素材上对应参考画布的 `8` 单位。

```json
{
  "schemaVersion": 1,
  "assets": {
    "fleet.card.border.normal": {
      "file": "fleet-card-border.png",
      "scale": 2,
      "borderPx": { "left": 16, "right": 16, "top": 12, "bottom": 12 }
    }
  }
}
```

未提供的 ID、无效路径、坏图和非法切片边距按项回退。例如禁用贴图缺失时，禁用按钮仍显示内置样式。玩家主动切换时，如果目录或清单无法读取，或者清单版本无法识别，保留当前主题并在列表显示原因。启动时已保存的主题无法加载则使用默认外观。

## 绘制与资源生命周期

- 在 `MapPanelSurface.Draw` 复用 `Tile.Background`，按本次绘制重新设置 Sprite、绘制类型、等比和中心填充参数、颜色与射线状态。纯色绘制清除旧 Sprite。共用的 `Frame` 由调用方指定贴图用途。
- 舰队卡和命令按钮的实色文字底会盖住整张贴图。接入时先画底纹再叠边框，跟随底纹的文字层用透明底，维修、港口状态和警告等有独立含义的色块继续单独绘制。状态分支沿用原绘制逻辑，卡片拖放反馈优先于选中，命令按钮沿用原来的可点击条件。
- 新增装饰图层关闭射线。横向滚动仍按完整卡片矩形绘制，由现有视口裁切，命中只登记露出的部分。水面和潜艇的程序状态色与舰队栏主题底纹一同检查，区分模式的色条仍由程序绘制。
- 标题页打开主题列表时扫描含 `theme.json` 的目录。选中后才解析清单并准备候选缓存，主线程每帧最多解码一张 PNG。项目引用游戏对应的 `UnityEngine.ImageConversionModule`。九宫边距用带 `border` 的 `Sprite.Create`，像素密度按素材倍率和画布参考像素密度换算。
- 候选主题准备完成后统一发布给两侧面板，再通过 MelonPreferences 保存选择。缓存由 Mod 持有，可随主菜单进入战役。重绘只读取缓存，隐藏和复用槽也清除旧引用后才销毁旧 Sprite 与纹理。主题加载失败时继续使用原缓存。

[现有图片接入方案](../implemented/ui-rendering.md#图片接入方案) · [画布与绘制池](../../src/Map/MapPanelSurface.cs) · [舰队栏与命令按钮](../../src/StandingFleets/UI/FleetPanel.Dock.cs) · [Mod 更新与卸载](../../src/Mod.cs)

## 七类补充素材槽位

| 素材 | 拟新增 ID | 接入位置与规格 |
| --- | --- | --- |
| 信息格 `info_bg` | `command.info.background.{normal,warning}` | 共用于底栏的归队点、范围、反馈和左侧命令页的紧凑字段。格高约 `24–26`，宽度可变。覆盖 `DrawStatus` 和 `DrawReturnTarget` 两条路径，标题、地名、坐标和点击定位由程序处理。 [底部命令栏](../../src/StandingFleets/UI/FleetPanel.Dock.cs) · [左侧命令页](../../src/StandingFleets/UI/FleetPanel.Commands.cs) |
| 详情窗 B `detail_bg` | `roster.detail.{background,border,portrait}` | 两侧共用 `RosterVesselDetails.Draw`。窗口宽 `232–272`、高 `130`，底纹、边框和立绘可分开提供。保留双窗避让、关闭按钮和费用提示的位置。 [详情窗](../../src/Map/RosterVesselDetails.cs) |
| 建队浮层 F `creation_bg` | `fleet.creation.{background,border,portrait}` | 参考 `317 × 418`，在 `DrawCreation` 中画底纹及等比立绘。名称输入框、已选舰艇列表及确认按钮使用现有位置。 [建队浮层](../../src/StandingFleets/UI/FleetPanel.Layout.cs) |
| 卡片贴角立绘 C | `fleet.card.portrait` | 在 `110 × 160` 的舰队卡及未编组卡内等比叠图，按完整卡片矩形定位并跟随现有滚动视口裁切。依据实机效果确定贴角和最大显示尺寸，给队名、维修提示和容量信息留出清晰区域。 [舰队卡](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 加号卡 `add_card` | `button.create-fleet.{normal,active,drop-allowed,drop-denied}` | 参考 `44 × 160`。底图九宫切片，拖放状态优先于建队打开状态，由程序绘制 `+`。沿用现有加号卡的点击与拖放条件。 [加号卡](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 舰艇行 `row_bg` | `roster.row.background.{normal,selected}` | 两侧名册共用，现役行高 `59`、在建行高 `61`，宽度随面板及滚动条变化。整行铺底后再画状态条、舰名、港口和进度。 [现役行](../../src/StandingFleets/UI/FleetPanel.Layout.cs) · [在建行](../../src/Construction/ConstructionPanel.Layout.cs) |
| 目的地徽章 `marker_badge` | `icon.map.destination` | 移动目标与智能归港中心共用 `22 × 22` 的等比徽章。沿用两条路径的投影和环绕规则。缺图时显示现有 `+` 标记。 [移动目标](../../src/StandingFleets/UI/FleetPanel.Movement.cs) · [归港中心](../../src/StandingFleets/UI/FleetPanel.SplitReturn.cs) |

### 分层与回退

- 继续用 `schemaVersion: 1` 和现有 PNG 规格登记可选 ID，示例主题随实现更新。底纹可拉伸或九宫切片，边框与加号卡底采用九宫切片，立绘和徽章采用等比显示的透明 PNG。
- 绘制顺序为底纹、立绘、边框及状态提示、文字。B 和 F 可以使用独立立绘，也可以把立绘预合成到背景里。只有对应底纹或立绘实际加载时，随底纹的标签才改用透明底。维修、旗舰、港口和警告等状态色块继续单独绘制。新增装饰层关闭射线。
- 缺图或坏图时，按槽位及当前状态分别回退。只有普通舰艇行贴图时，选中行仍显示内置高亮。只有卡片立绘时，卡底和边框独立选择主题或内置样式。底栏归队点从空值变为实际坐标时，共用同一套信息格底纹。

### 开发与验收

1. 先接信息格、详情窗与建队浮层的底纹和外框，再接舰艇行与加号卡的状态，最后核定立绘和徽章的实际位置。各行、各窗继续复用现有绘制入口。
2. 用默认外观、只提供部分素材、七项齐全和单张坏图四种组合对照。检查有无归队点、普通与警告格、两侧详情并列、普通与选中行，以及加号卡拖放接受和拒绝状态。
3. 在隔离战役测试横向裁掉半张舰队卡、长舰名、左右侧窗空间不足、输入名称和退回弹窗。徽章随海图缩放及定位更新，覆盖港旗时港旗仍可点击。
4. 从标题页重载主题并在同一进程继续战役，核对默认外观恢复、旧贴图释放和画布重绘期间的资源复用。

## 可继续接入美化素材的部件

下表列出的部件已接入主题。完整的贴图 ID、参考尺寸和状态规则见开发者素材文档，示例主题包含这一节的全部槽位。 [命令页、辅助控件与选港素材](../implemented/ui-rendering.md#命令页辅助控件与选港素材)

| 区域 | 可接入的素材与绘制入口 |
| --- | --- |
| 左侧命令页及结果区 | `DrawCommandPage` 的底纹、边框和空状态提示，`DrawCommandMetric` 的统计卡底，以及移动批次、归港港口和逐舰明细的表头和行底。职责总览的分组标题及成员行也有独立色块。统计卡的选中与警告可单独设计。 [命令页和统计卡](../../src/StandingFleets/UI/FleetPanel.Commands.cs) · [移动批次](../../src/StandingFleets/UI/FleetPanel.Movement.cs) · [归港表格](../../src/StandingFleets/UI/FleetPanel.SplitReturnPreview.cs) · [职责总览](../../src/StandingFleets/UI/FleetPanel.RoleOverview.cs) |
| 筛选、菜单和提示框 | 舰队栏「全部／水面／潜艇」筛选的普通与激活底图，舰种、港口和排序菜单的底纹与边框，舰艇／舰队右键菜单、重命名、报废复核与悬停提示的框体。多处可共享九宫边框，菜单条目可继续用通用按钮。 [舰种筛选和悬停提示](../../src/StandingFleets/UI/FleetPanel.Dock.cs) · [港口菜单](../../src/Map/RosterPortFilter.cs) · [舰队管理](../../src/StandingFleets/UI/FleetPanel.Management.cs) · [重命名框](../../src/Map/MapPanelSurface.cs) |
| 输入和辅助图标 | 搜索框、重命名框和建队名称框的底图，舰种符号、关闭与移除符号、加号卡的独立 `+` 图标。旗舰／指挥艇的徽记、维修角章、在港／海上状态底和名册汇总条也可独立美化，舰名、数量和状态文字由程序继续提供。 [输入控件](../../src/Map/MapPanelSurface.cs) · [舰艇行徽记](../../src/StandingFleets/UI/FleetPanel.Layout.cs) · [舰队卡和名册汇总](../../src/StandingFleets/UI/FleetPanel.Dock.cs) |
| 滚动、占用和拖放反馈 | 横竖滚动条轨道与滑块、舰队编制和归港港容的占用轨道与填充、舰队排序插入线，以及跟随鼠标的 `300 × 64` 拖动预览及状态条。程序按数据计算长度和插入位置，素材只改变外观。 [现役与舰队栏滚动](../../src/StandingFleets/UI/FleetPanel.Scroll.cs) · [在建滚动](../../src/Construction/ConstructionPanel.Layout.cs) · [港容条](../../src/StandingFleets/UI/FleetPanel.SplitReturnPreview.cs) · [拖动预览](../../src/StandingFleets/UI/FleetPanelSurface.cs) |
| 地图标记和原版窗口选港 | 港旗旁的候选港菱形、归港的分配标签与悬停提示底、选港提示条，以及原版窗口内由 Mod 创建的「在地图上选」按钮。范围环可使用线段纹样，圆形投影和地图环绕继续由程序计算。候选菱形挂在港旗或港口按钮上，点击仍交给下方原版控件。 [候选港标记](../../src/Map/MapPortMarkers.cs) · [归港地图叠层](../../src/StandingFleets/UI/FleetPanel.SplitReturn.cs) · [选港按钮和提示](../../src/PortSelection/PortPickerUi.cs) |

输入框、拖动预览、候选港和原版窗口选港入口使用独立的 `Image` 节点。接入这些部件时应在各自的生命周期恢复默认图形并清除 Sprite 引用，再释放主题资源。输入框外观随现有节点更新，输入焦点与光标由原控件维护。标题主菜单的主题选择器使用内置样式，提供固定的主题切换和恢复入口。 [输入和绘制池](../../src/Map/MapPanelSurface.cs) · [主题选择器](../../src/Themes/ThemeMenu.cs)
