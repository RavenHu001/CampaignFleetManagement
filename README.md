# CampaignFleetManagement

Ultimate Admiral: Dreadnoughts 战役 Mod。它在舰队的港口选择列表中加入「在地图上选」，支持为单艘或多艘在建舰指定完工港，以及给单艘已服役舰调港。

## 下载与安装

[v0.1.4 ZIP](release/CampaignFleetManagement-v0.1.4.zip) · [v0.1.4 DLL](release/CampaignFleetManagement.dll) · [使用说明](release/使用说明.txt)

1. 在 UAD 游戏目录中安装 MelonLoader，启动游戏一次以初始化 MelonLoader，再关闭游戏。
2. 下载 ZIP 并解压，将其中的 `CampaignFleetManagement.dll` 放入游戏根目录的 `Mods` 文件夹。也可以直接下载 DLL。更新时，关闭游戏并替换已有的同名 DLL。
3. 启动游戏。游戏目录下的 `MelonLoader/Latest.log` 出现 `Fleet port selection hooks installed.` 即表示补丁已加载。

v0.1.4 基于 Windows x64 的 UAD 1.7.0.0（Steam build 20510515）和 MelonLoader 0.7.3，在 SMS 1.7.3b（r11-beta2）与 TAF 3.22.0-SMS.2-rc41 环境通过验证。卸载时，关闭游戏并移除 `Mods/CampaignFleetManagement.dll`。

## 游戏内使用

1. 进入战役的「舰队」页。单艘在建舰可直接点该行的「Select Port」。批量指定完工港时，先选中在建舰，再点其中一行的港口按钮。已服役舰选择一艘，再点「更改港口」。
2. 在原版弹窗中点 **「在地图上选」**。地图上带金色菱形的港口是本次可用目标，可以用滚轮缩放、按住左键拖动地图查找。
3. 点击目标港的**旗标**，游戏会回到舰队页并通过原版流程提交。按 Esc 可取消并恢复原来的舰船选择。原版港口列表也可以继续使用。

在建舰会将目标港记为完工港，已服役舰会收到调港命令。已服役舰多选时沿用游戏原有界面。地图候选港沿用原版列表，已服役舰单舰换港仍由游戏按港口容量筛选。

## 从源码构建

需要 .NET SDK，以及一份已由 MelonLoader 生成 IL2CPP 互操作程序集的 UAD 安装。在仓库根目录打开 PowerShell，将示例路径替换为自己的游戏目录。

```powershell
$env:UAD_GAME_DIR = 'D:\SteamLibrary\steamapps\common\Ultimate Admiral Dreadnoughts'
dotnet build -c Release
```

构建产物为 `bin/Release/net6.0/CampaignFleetManagement.dll`。用于安装的版本统一放在 [release](release/) 目录。

[开发文档](docs/development-draft.md)记录了原版操作入口、实机验证和常设舰队的后续设计。
