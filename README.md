# CampaignFleetManagement

Ultimate Admiral: Dreadnoughts 战役 Mod。在大地图上管理常备舰队和在建舰艇，可调遣舰艇、安排整队智能归港、设置舰艇职责并批量分配完工港。舰队页和潜艇页只激活可见行和少量缓冲行，保留原版滚动、排序和跨屏多选。

## 下载与安装

[下载 v1.0.0 ZIP](https://github.com/RavenHu001/CampaignFleetManagement/releases/download/v1.0.0/CampaignFleetManagement-v1.0.0.zip) · [从源码构建](#从源码构建) · [历史安装包](release/) · [更新日志](CHANGELOG.md)

1. 在 UAD 游戏目录中安装 MelonLoader，启动游戏一次以初始化 MelonLoader，再关闭游戏。
2. 将 ZIP 内的 `Mods` 文件夹合并到游戏根目录。升级时关闭游戏并替换同名 DLL。若从源码构建，将 DLL 放到 `Mods`，再按下文放入示例主题。
3. 启动游戏，在 `MelonLoader/Latest.log` 中核对 `Campaign Fleet Management v1.0.0`。选港和潜艇页优化加载后，日志分别显示 `Fleet port selection hooks installed.` 和 `Submarine viewport hooks installed.`。

适用环境为 Windows x64、UAD 1.7.0.0（Steam build 20510515）和 MelonLoader 0.7.3。测试环境为 SMS 1.7.3b（r11-beta2）与 TAF 3.22.0-SMS.2-rc41。卸载时，关闭游戏并移除 `Mods/CampaignFleetManagement.dll`。

## 游戏内使用

1. 在战役的「舰队」或「潜艇」页，点尚未指定完工港的在建舰艇行的「Select Port」或港口按钮。批量指定时，先选中多艘，再点其中一艘待分配舰艇的港口按钮。给单艘已服役水面舰调港时，在「舰队」页选中该舰并点「更改港口」。
2. 在原版弹窗中点 **「在地图上选」**。带金色菱形的港口是本次可用目标，可以用滚轮缩放、按住左键拖动地图查找。
3. 点击目标港的**旗标**，游戏会回到发起操作的页面并通过原版流程提交。按 Esc 可取消并恢复原选择。也可以直接使用原版港口列表。

在建舰艇会记录完工港，已服役水面舰会收到调港命令。地图候选港沿用原版列表。潜艇完工港和已服役水面舰单舰换港均由原版按容量筛选，批量分配会保留已指定潜艇的完工港。滚动时可用 Ctrl 继续选中其他行，原来的选择会保留。

### 舰队界面主题

安装包自带 `Brass and Indigo`。从源码构建时，将[示例主题文件夹](examples/Mods/CampaignFleetManagement/Themes/Brass%20and%20Indigo/)复制到游戏的 `Mods/CampaignFleetManagement/Themes/` 下，使主题目录直接包含 `theme.json`。在标题主菜单页面右下角打开「舰队界面主题」，选择 `Brass and Indigo` 后进入或继续战役，舰队栏与两侧名册即可使用靛蓝底纹和黄铜边框。选择会自动保存，在同一次游戏运行中生效。

Brass and Indigo 也提供详情窗、建队浮层、命令页、菜单、拖放反馈和选港界面的素材。缺图或坏图时，对应元素继续用内置样式。选择「默认外观」可恢复所有内置样式。制作贴图时可保存新的 PNG 后点「重新加载当前主题」。 [开发者素材接入说明](docs/implemented/ui-rendering.md#图片接入方案)

### 大地图常备舰队

可在大地图上调遣整队或所选成员，待令随战役保存，并可设置修后自动归队。单击舰队卡查看成员，双击定位旗舰或指挥艇，拖动卡片可排序。左端固定舰种筛选，右端固定「＋」和「未编组」，中间的舰队卡可横向滚动。点「＋」打开建队窗口，窗口打开时按钮高亮。将舰艇拖到「＋」可带着已选舰艇建队，拖到已有舰队卡可调整归属。右击舰队卡可重命名、撤销整队命令或解散。双击成员行可定位该舰，右击可打开舰艇菜单。[舰队栏操作说明](docs/implemented/fleet-dispatch-plan.md#大地图布局与选择)

竖式舰队卡显示舰数、按实际舰艇重量汇总的总吨位、海上与在港情况、舰种数量和编制占用。编成采用 `2 BC, 8 CA, 15 CL` 的格式，左侧名册表头在舰数旁显示完整统计。选中舰队或勾选未编组舰船后显示命令栏，依次为「移动」「智能归港」「职责」。三项都在左栏预览和确认。可直接切换命令，或用「取消」、Esc、再次点击当前命令退出。点击另一张舰队卡时，命令页跟随舰队切换，原预览清空。[舰队指挥区](docs/implemented/fleet-command-dock.md)

舰队带左端的「全部」「水面」「潜艇」同时筛选舰队卡、未编组、新建舰队候选和在建舰名册。水面使用青绿色，潜艇使用蓝紫色。切换模式会清掉被隐藏的勾选，选中的舰队仍匹配时保留选择。

左侧名册的「港口」菜单可直接选择「在港」「不在港」或某个驻港。每次选择替换原港口条件，点「全部」清除港口筛选。搜索框接受驻港名称或片段，「排序 → 驻港」可按港名升降序。切换筛选会保留勾选，底部「清选」可清除整个选区。

「移动」选点时，可点海面或本国港旗预览目的地。舰队和战斗标记的详情入口在选点期间暂停，退出后恢复。镜头平移、缩放和右键分层回退沿用现有操作。[移动选点](docs/implemented/fleet-command-dock.md#命令范围和选点流程)

底部「职责」打开整队总览，按海上特遣舰队、在港泊地和待确认位置分组。点箭头看成员，双击编队或泊地定位，可逐组调整或从「批量设置」按当前选区操作。海上职责须覆盖原版特遣舰队的全部成员。[职责操作与规则](docs/implemented/fleet-role-command.md)

选中整队后可使用「智能归港」。在地图上点中心港，选择公里范围及「集中驻泊」或「均衡港容」。系统按原版航程筛选港口，按有效港容、在港和在途吨位及已确认待令分配舰艇，在建吨位排除在外。舰艇继续留泊、驶往或等待驶往同一目的港时，沿用已有占用，新增吨位为零。放不下的舰艇由中心港接收，预计超载时仍可确认。地图和左侧预览只列有分配的港口。地图标签显示送入舰数、新增吨位、在港吨位和港容上限。点预览中的港口行可在左栏查看逐舰明细。[智能归港规则](docs/implemented/fleet-split-return.md)

舰队卡右键菜单或左侧「管理」可撤销整队命令，清空归队目标和相关待令，并让仍在执行该队命令的舰艇就地停驻。符合原版编队限制时，同一常备舰队中同位、同职责、同航程的特遣舰队可在整队下令或撤令后归并。出现「接令待核对」时，相关旧待令会随档挂起，可重新下令或清除待令。[舰队调度规则](docs/implemented/fleet-dispatch-plan.md#舰队命令)

### 大地图在建舰

战役大地图右侧国家概览下方的「在建舰」会向左打开名册。名册列出本国自用在建水面舰和潜艇的建造进度、暂停状态与完工港。每条首行显示舰级或艇型，次行显示舰名。缺少舰级时以舰名为标题，舰级与舰名相同时只显示一次。表头以 `2 BC, 8 CA, 15 CL` 的格式汇总当前舰队栏模式下的在建舰，搜索和名册筛选时保留这一汇总。可按舰种、建造状态筛选，也可从「港口」菜单直接选择「全部」「已分配」「未分配」或某个完工港。搜索框支持舰级、舰名、舰种和港名，「排序 → 完工港」可按港名升降序。切换港口筛选会清除被筛掉的勾选。为其他国家承建的外贸舰从该名册排除。

选中一艘或多艘同类舰艇，点「分配完工港」，再点高亮港旗预览并确认。Ctrl 增减单艘，Shift 按显示顺序选择连续区间。Esc 取消选港并保留选区。完工港随原版战役存档保存。

两侧名册都可通过右键操作舰艇。右键未选中的一行会切成单选。单选时可在浮动子窗重命名。左侧可批量封存、启用或报废当前筛选中已选的同类在港舰艇。启用会为缺员舰补满船员，预备船员不足时整批保留原配员。右侧按右键舰艇的状态显示「暂停建造」或「继续建造」，水面舰批量操作只处理选区中需要切换状态的舰艇，潜艇按单艇操作。两侧的「报废舰艇」在多选时显示可报废数量，确认前会列明舰名。

### 名册排序、选择与详情

- 两个名册都可从「排序」选择条件、调整升降序或恢复默认。排序保留舰艇选择，Shift 按当前显示顺序选取区间，Ctrl 加左键增减单艘。再次单击已选舰队卡或舰船行会保留选择，左侧舰队卡与成员行可双击定位。
- 右键空白海图、名册或命令页的留白每次只退一层，可依次返回上级命令页、清除舰船勾选和收起名册。[右键回退](docs/implemented/fleet-command-dock.md#右键回退)
- 鼠标停在舰队栏、名册或命令页上时仍可按键平移海图。界面接收自身的滚轮和拖动操作，搜索或重命名输入框聚焦时优先处理文字输入。[地图镜头输入](docs/implemented/fleet-command-dock.md#地图镜头输入)
- 舰船卡常驻显示月费，使用 `k` 或 `m` 缩写。两边可独立开启「详情」侧窗，单选时显示排水量、建成年或开工年和带费用类型的月费。详情千元以上统一使用 `k`，悬停可查看未缩写的金额。
- 清选或多选时侧窗暂时收起，再次单选时自动显示。可按底部「详情」切换，或点侧窗的「×」关闭。右侧「详情」与「清选」「分配完工港」在同一行。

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

构建产物为 `bin/Release/net6.0/CampaignFleetManagement.dll`。开发包按版本保存在 [release](release/) 目录。

## 目录归属

| 位置 | 内容 |
| --- | --- |
| [src/](src/) | `Mod.cs` 是 Mod 入口，`FleetList.cs` 提供共用的原版窗口和行访问。 |
| [src/PortSelection/](src/PortSelection/) | 地图选港、镜头输入和原版确认。 |
| [src/Construction/](src/Construction/) | 大地图在建舰名册与完工港分配。 |
| [src/Map/](src/Map/) | 共用地图输入、港旗标记和名册控件。 |
| [src/StandingFleets/](src/StandingFleets/) | 常备舰队编制、战役接入、现役舰艇目录和配套存档。 |
| [src/StandingFleets/UI/](src/StandingFleets/UI/) | 舰队卡、现役名册、舰队管理和命令交互。智能归港的选点与地图标记在 [FleetPanel.SplitReturn.cs](src/StandingFleets/UI/FleetPanel.SplitReturn.cs)，港口概况和明细在 [FleetPanel.SplitReturnPreview.cs](src/StandingFleets/UI/FleetPanel.SplitReturnPreview.cs)。 |
| [src/StandingFleets/Dispatch/](src/StandingFleets/Dispatch/) | 移动、待令、职责和修后归队。智能归港的港容与派令在 [FleetSplitReturn.cs](src/StandingFleets/Dispatch/FleetSplitReturn.cs)，分配策略在 [SplitReturnAllocation.cs](src/StandingFleets/Dispatch/SplitReturnAllocation.cs)。撤令和编队归并分别在 [FleetOrderCancellation.cs](src/StandingFleets/Dispatch/FleetOrderCancellation.cs) 与 [FleetGroupMerge.cs](src/StandingFleets/Dispatch/FleetGroupMerge.cs)。 |
| [src/Viewport/](src/Viewport/) | 舰队页和潜艇页的可见行优化。 |
| [src/Diagnostics/](src/Diagnostics/) | 可选的舰队刷新探针。 |
| [docs/implemented/](docs/implemented/) | 已实现功能的规则、源码入口和验收记录，包括[智能归港](docs/implemented/fleet-split-return.md)。 |
| [docs/planned/](docs/planned/) | 后续扩展规划与想法备忘。 |
| [release/](release/) | 按版本存放安装包。[v1.0.0 ZIP](release/v1.0.0/CampaignFleetManagement-v1.0.0.zip) 内含 DLL、示例主题与[使用说明](release/v1.0.0/使用说明.txt)。 |
| `bin/`、`obj/` | .NET 构建输出和中间文件，均由本机构建生成。 |
| `.local-tests/` | 本机隔离测试的日志、探针项目和测试数据。按验证任务分目录，已排除在 Git 和正式构建之外。 |

游戏实际加载的是游戏目录 `Mods/` 内的 DLL。原版调用取证使用上一级开发目录的共享 Cpp2IL 输出。

主题切换、素材回退与安装包校验见 [v1.0.0 验收记录](docs/implemented/fleet-page-performance.md#v100-舰队界面主题验证)。舰队移动选点的玩家复测见 [v0.8.2 验收记录](docs/implemented/fleet-page-performance.md#v082-舰队移动选点验证)。

[开发方案](docs/implemented/development-draft.md) · [界面绘制与图片素材接入](docs/implemented/ui-rendering.md) · [性能记录与本地验证索引](docs/implemented/fleet-page-performance.md)
