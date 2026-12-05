# 界面贴图主题规划

为 CampaignFleetManagement 的舰队卡、舰队栏、现役与在建名册、命令栏和按钮提供稳定的贴图接口。主题可以只替换一个视觉元素，其余各项使用游戏当前的 Mod 默认样式。文字、状态判定、布局和点击区域继续由现有界面控制。

## 标题主菜单

1. 在游戏标题主菜单打开「舰队界面主题」。列表在每次打开时扫描主题目录，显示「默认外观」、已安装的主题和当前选中项。
2. 点选主题后加载并应用。成功后由 Mod 自动保存选择，在同一次游戏运行中进入或继续战役即可看到新外观。战役中的玩家可以先按原版流程保存，再返回标题主菜单切换并载入战役。
3. 制作或调整贴图时，可在游戏运行中保存 PNG，再通过「重新加载当前主题」应用。要恢复内置样式，选择「默认外观」。

选择器挂在 `Ui.mainMenuUi` 下，参考 `Ui.mainMenuButtons` 定位。仅在 `GameManager.IsMainMenu` 为真且主菜单根节点可见时显示。选择器使用内置样式，随主菜单创建、隐藏或销毁。大地图沿用原有控件布局和输入规则。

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

尺寸以现有 `1920 × 1080` 参考画布为基准，宽高可随运行时布局变化。花括号表示一组独立 ID，例如 `button.common.normal` 和 `button.common.disabled`。每个 ID 可独立提供或省略。

| 用途 | 贴图 ID | 规格 |
| --- | --- | --- |
| 舰队卡与未编组卡 | `fleet.card.background`、`fleet.card.border.{normal,selected,drop-allowed,drop-denied}` | 完整卡面参考 `110 × 160`。两类卡共用底纹，边框按状态九宫切片。 |
| 现役与在建名册 | `roster.in-service.{background,border}`、`roster.construction.{background,border}` | 现役 `496 × 418`，在建宽 `300–458`、高 `500`，两者的边框均九宫切片。 |
| 舰队栏与命令栏 | `fleet.dock.{background,border}`、`command.bar.{background,border}` | 宽度可变，高度分别为 `178` 和 `63`。长边和中心可拉伸，四角九宫切片。 |
| 通用按钮 | `button.common.{normal,active,disabled,danger}` | 宽高随调用方变化，按钮底九宫切片。 |
| 命令按钮 | `button.command.{normal,active,disabled,warning}` | 宽度可变，高 `53`，按钮底九宫切片，主副标题沿用文字层。 |
| 职责展开图标 | `icon.role.{collapsed,expanded}` | 参考 `12 × 12`，等比居中，缺图时画现有线条箭头。 |

素材采用带透明通道的 PNG。清单的 `schemaVersion` 首版为 `1`，`assets` 按 ID 指定相对路径 `file`、素材倍率 `scale` 和需要时的四边尺寸 `borderPx`。倍率可用 `1` 或 `2`，省略时为 `1`。边距以源图片像素填写。九宫切片时，同一轴的两侧边距之和须小于源图该轴的尺寸。背景可直接拉伸，也可用 `borderPx` 限定切片，边框只绘制四周，按钮底绘制四周和中心。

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
- 主题列表只读取目录和清单。加载时先在独立缓存中准备候选主题，文件读取和清单解析可在后台进行，Unity 纹理解码、Sprite 创建和销毁在主线程执行。项目需要引用游戏对应的 `UnityEngine.ImageConversionModule`。九宫边距用带 `border` 的 `Sprite.Create`，像素密度按素材倍率和画布参考像素密度换算。
- 候选主题准备完成后统一发布给两侧面板，再通过 MelonPreferences 保存选择。缓存由 Mod 持有，可随主菜单进入战役。重绘只读取缓存，隐藏和复用槽也清除旧引用后才销毁旧 Sprite 与纹理。主题加载失败时继续使用原缓存。

[现有图片接入方案](../implemented/ui-rendering.md#图片接入方案) · [画布与绘制池](../../src/Map/MapPanelSurface.cs) · [舰队栏与命令按钮](../../src/StandingFleets/UI/FleetPanel.Dock.cs) · [Mod 更新与卸载](../../src/Mod.cs)

## 开发顺序与验收

1. 用一张边框和一张图标验证 PNG 加载、切片、逐项回退和共享缓存，再接入表中的贴图 ID。
2. 在标题主菜单验证安装后重新扫描、切换、恢复默认、覆盖 PNG 后重新加载和跨次启动记住选择。反复进入和退出战役后，主菜单入口仍只有一个，从主菜单返回战役时，两侧画布使用同一主题。
3. 在隔离战役中对照默认、部分、完整和含坏图的主题。检查窄窗口下的卡片裁切、长舰名、舰种模式和命令按钮状态。回归拖动排序、转编、名册勾选、搜索框输入、右键回退和港旗点击。
4. 连续切换并重载主题，核对未使用的纹理和 Sprite 能够回收。长时间滚动与切页时，解码和创建计数不随画布重绘增加。
