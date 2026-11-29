# UAD 战役地图舰队管理开发草案

在战役「舰队」页加入地图选港和常设舰队。地图选港减少在长列表中查找港口的操作。常设舰队记录一批舰船的编制归属，让玩家从同一处管理它们的出航、转港和返港。两个功能共用地图选港交互，舰船状态、港口容量、导航和回合推进由游戏处理。

开发基线为本机 UAD 1.7.0.0（Steam build 20510515，revision 17931）、MelonLoader 0.7.3、FoF 1.1.0 和 TAF 3.21.1。计划实现为独立的 C# MelonLoader Mod，使用本机 IL2CPP 互操作程序集和 Harmony。以下方法入口已完成静态核对，实机验收见文末。[本机运行日志](<E:/steamLibrary/steamapps/common/Ultimate Admiral Dreadnoughts/MelonLoader/Latest.log:195>) · [游戏构建版本](<E:/steamLibrary/steamapps/common/Ultimate Admiral Dreadnoughts/version.xml:3>)

## 地图选港

### 玩家交互

1. 在舰队页打开原版选港列表，点「在地图上选」进入战役地图。
2. 地图标出该次操作可选的港口，保留平移和缩放。点中候选港后执行命令并回到舰队页。点不可用港口时保留当前选择模式。
3. 按 Esc 返回原舰队页及原有舰船选择。原版港口列表仍可用于选港。

| 选港入口 | 地图确认后的行为 |
| --- | --- |
| 在建舰的「选择母港」 | 更新完工后入驻的港口，沿用原版建造港口分派。 |
| 已服役舰的「更换港口」 | 对本次选择的舰船提交换港，沿用原版按出发港分组的航行命令。 |

### 实现入口

- 两种选港都经过 `ListSelectionPopupUI.Show`，使用相同的标题。通过明确的舰队页动作来源识别弹窗，从 `Show` 参数取得原版选项、港口对象与 `Action<int>` 回调。
- 切换前保留候选索引、运行时港口标识、原版回调和发起选择。`GameManager.ChangeStateUI(WorldMap)` 可沿用 `CampaignFleetWindow.LookAtShip` 的切图方式。离开舰队页会关闭弹窗并销毁选项行，因此将选港上下文保存在 Mod 侧。
- 接入 `MapUI.InitPortsUI` 注册的港口图标点击，在选港模式中按 `PortElement` 对象或其运行时标识匹配候选。提交前检查目标仍有效，且原操作上下文仍属于同一战役。一次有效点击只提交一次，并消费该次输入，以免同时打开港口详情或触发地图派令。
- 正常提交后沿用原版刷新及选择处理。取消、离开战役或切换存档时释放回调和高亮。回到舰队页需要恢复选择时，按舰船 GUID 重新解析可见行。

原版换港回调按出发港调用 `CampaignShipsMovementManager.MoveVessels`。在建舰回调写入 `VesselEntity.VesselBuildingSelectedLocation`。两条路径各自使用原版给出的索引。[换港回调](<E:/Games/UAD/modDelopment/.uad-cpp2il-bundle/isil/IsilDump/Assembly-CSharp/CampaignFleetWindow_NestedType___c__DisplayClass59_3.txt:468>) · [在建舰选港回调](<E:/Games/UAD/modDelopment/.uad-cpp2il-bundle/isil/IsilDump/Assembly-CSharp/CampaignFleetWindow_NestedType___c__DisplayClass62_3.txt>) · [地图港口点击](<E:/Games/UAD/modDelopment/.uad-cpp2il-bundle/isil/IsilDump/Assembly-CSharp/MapUI_NestedType___c__DisplayClass65_0.txt:14>)

## 常设舰队

### 编制与舰队页

在舰队页提供可展开的舰队列表。玩家可从现有舰船多选创建舰队，随后重命名、增减成员或解散编制。舰队行显示成员数及主要位置或状态，展开后可以定位和管理单舰。首版拟覆盖玩家的现役水面舰，每艘舰最多归属一支常设舰队。

每支常设舰队保存独立 GUID、名称和成员的 `VesselEntity.id`。归属在出航、靠港和维修期间保留，沉没、拆解、出售或易主后按当前战役数据核销。编制视图从现有舰船数据读取状态。同一支常设舰队可能对应多个港口和海上行动。原版 `TaskForce` 用于执行海上行动，其成员可在靠港时退出，整支行动编队也可能在清空或合并后被移除。[靠港处理](<E:/Games/UAD/modDelopment/.uad-cpp2il-bundle/isil/IsilDump/Assembly-CSharp/CampaignController_NestedType__ProcessTaskForces_d__173.txt:1410>) · [清理空编队](<E:/Games/UAD/modDelopment/.uad-cpp2il-bundle/isil/IsilDump/Assembly-CSharp/CampaignController_NestedType_Data.txt:4226>)

### 批量命令

| 成员情况 | 命令处理 |
| --- | --- |
| 同港且可行动 | 按原版 `MoveVessels` 提交一批舰船。 |
| 分驻多个港口 | 按出发港分批。每批使用原版的舰船资格、路径和编队船员限制。 |
| 与一支海上 `TaskForce` 的成员完全匹配 | 使用原版 `MoveGroup` 执行改航或返港。 |
| 与其他编制的舰船混在同一支海上 `TaskForce` | 仅在确认原版支持该子集的指令后执行。其余情况向玩家显示暂缓原因。 |
| 正在维修、改装、服役准备或行动受限 | 按该命令的原版资格检查处理，并显示暂缓或拒绝的舰船及原因。 |

首轮实现出航、转港和返港，转港和返港共用地图选港。批量操作在提交前显示各出发点与可执行成员，提交后反馈实际接受的批次和失败原因。舰船角色设置作为后续批量命令，沿用原有 `Set Role` 行为。海上 `TaskForce` 的角色仍按原生编队操作。

### 存档和恢复

编制元数据使用独立 JSON 文件，记录格式版本、存档快照标识和舰队名册。首版优先考虑以原版存档字节的 SHA-256 绑定快照，再按实际加载的存档恢复。这样同一槽位开启新战役时能从空编制开始，回读旧档时也能找到对应的名册。编制与原版战役存档同步保存。

- 写入候选入口为 `GameManager.SaveInternal` 内成功返回的 `Storage.WriteByte`，并核对写入者和实际路径，避免把设置或战斗存档当成战役快照。附属文件先写临时文件，再通过同目录原子更名或替换提交。
- 读档时从实际使用的存档内容获取快照标识，等舰船和原版海上编队重建后，再按当前玩家舰船 GUID 恢复名册。缺失或损坏的附属文件按空编制处理，同时保留旧版本文件以供回读。
- 改装场景需要验证舰船 GUID 的延续。只有原版流程能提供明确的旧舰与新舰对应关系时，才迁移成员身份。

原版 `SaveInternal` 通过 `Storage.WriteByte` 写出战役快照，加载协程随后重建舰船与 `TaskForce`。TAF 也参与战役保存和加载，需验证保存是否真实完成与读档后哪些成员仍可解析。[写入战役存档](<E:/Games/UAD/modDelopment/.uad-cpp2il-bundle/isil/IsilDump/Assembly-CSharp/GameManager.txt:15880>) · [重建原版海上编队](<E:/Games/UAD/modDelopment/.uad-cpp2il-bundle/isil/IsilDump/Assembly-CSharp/GameManager_NestedType__LoadCampaign_d__98.txt:10909>)

## 开发顺序与实机验收

| 阶段 | 可交付能力 | 验收场景 |
| --- | --- | --- |
| 1 地图选港 | 舰队页的两种原版选港入口均可走地图。 | 在建舰完工后进入指定港。已服役舰单选和多选都产生正确航线。FoF 新增港可选。覆盖港口易主、容量不足、拖拽缩放、重复点击、Esc 和中途切档。 |
| 2 常设编制与持久化 | 建立和编辑编制，跨回合、靠港和读档保留成员。 | 覆盖同名舰、维修、改装、沉没、出售、自动保存、回读旧档、同槽位重开及附属文件损坏。 |
| 3 舰队批量命令 | 从一支舰队统一下达出航、转港和返港命令。 | 覆盖同港、异港和海上混编，以及维修中成员、船员上限、不可达目标和部分批次成功。比对原版操作的航线与状态。 |

优先在当前 FoF 和 TAF 组合中验证。TAF 已参与 `CampaignFleetWindow.Refresh` 和 `CampaignMap.CanMove`，界面接入应与其按钮更新共存，航行调用应经过当前运行时的导航规则。先用第一阶段验证输入、选港回调和面板恢复，再将同一套地图交互接到舰队命令。
