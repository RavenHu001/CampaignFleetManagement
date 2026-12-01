# CampaignFleetManagement

Ultimate Admiral: Dreadnoughts 战役 Mod。在大地图上管理常备舰队和在建舰艇，可调遣整队或所选成员、批量分配完工港。舰队页和潜艇页只激活可见行和少量缓冲行，保留原版滚动、排序和跨屏多选。

## 下载与安装

[v0.3.0 开发版 ZIP](release/v0.3.0/CampaignFleetManagement-v0.3.0.zip) · [v0.2.0-alpha.17 ZIP](release/v0.2.0-alpha.17/CampaignFleetManagement-v0.2.0-alpha.17.zip) · [v0.1.5 ZIP](release/v0.1.5/CampaignFleetManagement-v0.1.5.zip) · [更新日志](CHANGELOG.md)

1. 在 UAD 游戏目录中安装 MelonLoader，启动游戏一次以初始化 MelonLoader，再关闭游戏。
2. 下载 ZIP 并解压，将其中的 `CampaignFleetManagement.dll` 放入游戏根目录的 `Mods` 文件夹。也可以直接下载 DLL。更新时，关闭游戏并替换已有的同名 DLL。
3. 启动游戏。在游戏目录下的 `MelonLoader/Latest.log` 中确认 `Campaign Fleet Management v0.3.0`。选港和潜艇页优化加载后，日志分别会显示 `Fleet port selection hooks installed.` 和 `Submarine viewport hooks installed.`。

适用环境为 Windows x64、UAD 1.7.0.0（Steam build 20510515）和 MelonLoader 0.7.3。测试环境为 SMS 1.7.3b（r11-beta2）与 TAF 3.22.0-SMS.2-rc41。卸载时，关闭游戏并移除 `Mods/CampaignFleetManagement.dll`。

## 游戏内使用

1. 在战役的「舰队」或「潜艇」页，点尚未指定完工港的在建舰艇行的「Select Port」或港口按钮。批量指定时，先选中多艘，再点其中一艘待分配舰艇的港口按钮。给单艘已服役水面舰调港时，在「舰队」页选中该舰并点「更改港口」。
2. 在原版弹窗中点 **「在地图上选」**。带金色菱形的港口是本次可用目标，可以用滚轮缩放、按住左键拖动地图查找。
3. 点击目标港的**旗标**，游戏会回到发起操作的页面并通过原版流程提交。按 Esc 可取消并恢复原选择。也可以直接使用原版港口列表。

在建舰艇会记录完工港，已服役水面舰会收到调港命令。地图候选港沿用原版列表。潜艇完工港和已服役水面舰单舰换港均由原版按容量筛选，批量分配会保留已指定潜艇的完工港。滚动时可用 Ctrl 继续选中其他行，原来的选择会保留。

### 大地图常备舰队

可在大地图上调遣整队或所选成员，待令随战役保存，并可设置修后自动归队。单击舰队卡查看成员，再单击所选卡收起名册。双击定位旗舰，拖动卡片可排序。底栏滑条可连续浏览舰队卡，两端的「+」和「未编组」固定。右击舰队卡可在卡片上方重命名、撤销整队命令或解散。将一艘或多艘舰艇拖到「+」可建队，拖到已有舰队卡可调整归属。双击成员行可定位该舰，右击可打开舰艇菜单。[舰队栏操作说明](docs/implemented/fleet-dispatch-plan.md#大地图布局与选择)

左侧名册的「港口状态」依次切换全部、在港和不在港。切换筛选会保留勾选，底部「清选」可清除整个选区。

### 大地图在建舰

战役大地图右侧国家概览下方的「在建舰」会向左打开名册。可查看本国在建水面舰和潜艇的进度、暂停状态及完工港，按舰种、建造状态和港口分配状态筛选，或搜索舰名、舰级、舰种和港名。

选中一艘或多艘同类舰艇，点「分配完工港」，再点高亮港旗预览并确认。Ctrl 增减单艘，Shift 按显示顺序选择连续区间。Esc 取消选港并保留选区。完工港随原版战役存档保存。

两侧名册都可通过右键操作舰艇。右键未选中的一行会切成单选。单选时可在浮动子窗重命名。左侧可批量封存、启用或报废当前筛选中已选的同类在港舰艇。启用会为缺员舰补满船员，预备船员不足时整批保留原配员。右侧按右键舰艇的状态显示「暂停建造」或「继续建造」，水面舰批量操作只处理选区中需要切换状态的舰艇，潜艇按单艇操作。两侧的「报废舰艇」在多选时显示可报废数量，确认前会列明舰名。

### 舰队编制的保存与备份

在 Windows 文件资源管理器的地址栏输入 `%USERPROFILE%\AppData\LocalLow\Game Labs\Ultimate Admiral Dreadnoughts` 可打开默认战役存档目录。舰队文件与对应战役存档放在一起，文件名在完整战役文件名后追加 `.fleets.json`。例如，`save_4.bin` 保存战役进度，`save_4.bin.fleets.json` 保存该次存档的舰队名称、顺序、成员和旗舰。

- **备份当前进度**：在游戏中保存战役，等保存完成后，将同一槽位的 `.bin` 和 `.bin.fleets.json` 一起复制到同一个备份文件夹。
- **还原备份**：退出游戏，将同一份备份中的两个文件按原名复制回存档目录，再启动游戏加载该槽位。Mod 会用战役文件的 SHA-256 校验名册是否配套。
- 同目录的 `save_4.bin.fleets.json.history` 保存该槽位此前被覆盖的名册。需要保留名册历史时，可一并复制这个目录。还原当前进度只需上述两个配套文件。

## 从源码构建

需要 .NET SDK，以及一份已由 MelonLoader 生成 IL2CPP 互操作程序集的 UAD 安装。在仓库根目录打开 PowerShell，将示例路径替换为自己的游戏目录。

```powershell
$env:UAD_GAME_DIR = 'D:\SteamLibrary\steamapps\common\Ultimate Admiral Dreadnoughts'
dotnet build -c Release
```

构建产物为 `bin/Release/net6.0/CampaignFleetManagement.dll`。用于安装的版本统一放在 [release](release/) 目录。

## 目录归属

| 位置 | 内容 |
| --- | --- |
| [src/](src/) | `Mod.cs` 是 Mod 入口，`FleetList.cs` 提供共用的原版窗口和行访问。 |
| [src/PortSelection/](src/PortSelection/) | 地图选港、镜头输入和原版确认。 |
| [src/Construction/](src/Construction/) | 大地图在建舰名册与完工港分配。 |
| [src/Map/](src/Map/) | 共用地图输入、港旗标记和名册控件。 |
| [src/StandingFleets/](src/StandingFleets/) | 常备舰队编制、战役接入及存读档。界面与输入归入 [UI](src/StandingFleets/UI/)，移动、待令及修后归队归入 [Dispatch](src/StandingFleets/Dispatch/)。 |
| [src/Viewport/](src/Viewport/) | 舰队页和潜艇页的可见行优化。 |
| [src/Diagnostics/](src/Diagnostics/) | 可选的舰队刷新探针。 |
| [docs/](docs/) | 开发总览、性能记录与本地验证索引。[已实现功能与验收记录](docs/implemented/)和[未实现的扩展规划](docs/planned/)分目录保存。 |
| [release/](release/) | 按版本存放安装包。v0.1.5 的独立 DLL 和使用说明与该版 ZIP 放在同一目录。 |
| `bin/`、`obj/` | .NET 构建输出和中间文件，均由本机构建生成。 |
| `.local-tests/` | 本机隔离测试的日志、探针项目和测试数据。按验证任务分目录，已排除在 Git 和正式构建之外。 |

游戏实际加载的是游戏目录 `Mods/` 内的 DLL。原版调用取证使用上一级开发目录的共享 Cpp2IL 输出。

v0.3.0 开发包使用游戏副本和隔离战役存档验证。存档来源、运行目录和验证范围见[开发版隔离验证](docs/implemented/fleet-page-performance.md#开发版隔离验证)。

[开发方案](docs/implemented/development-draft.md) · [性能记录与本地验证索引](docs/implemented/fleet-page-performance.md)
