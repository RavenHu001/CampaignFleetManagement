# CampaignFleetManagement

Ultimate Admiral: Dreadnoughts 战役 Mod。可在大地图上为单艘或多艘在建舰艇指定完工港，也可为单艘已服役水面舰调港。舰队页和潜艇页只激活可见行和少量缓冲行，保留原版滚动、排序和跨屏多选。

## 下载与安装

[v0.1.5 ZIP](release/CampaignFleetManagement-v0.1.5.zip) · [v0.1.5 DLL](release/CampaignFleetManagement.dll) · [使用说明](release/使用说明.txt)

1. 在 UAD 游戏目录中安装 MelonLoader，启动游戏一次以初始化 MelonLoader，再关闭游戏。
2. 下载 ZIP 并解压，将其中的 `CampaignFleetManagement.dll` 放入游戏根目录的 `Mods` 文件夹。也可以直接下载 DLL。更新时，关闭游戏并替换已有的同名 DLL。
3. 启动游戏。在游戏目录下的 `MelonLoader/Latest.log` 中确认 `Campaign Fleet Management v0.1.5`。选港和潜艇页优化加载后，日志分别会显示 `Fleet port selection hooks installed.` 和 `Submarine viewport hooks installed.`。

v0.1.5 基于 Windows x64 的 UAD 1.7.0.0（Steam build 20510515）和 MelonLoader 0.7.3，在 SMS 1.7.3b（r11-beta2）与 TAF 3.22.0-SMS.2-rc41 环境通过验证。卸载时，关闭游戏并移除 `Mods/CampaignFleetManagement.dll`。

## 游戏内使用

1. 在战役的「舰队」或「潜艇」页，点尚未指定完工港的在建舰艇行的「Select Port」或港口按钮。批量指定时，先选中多艘，再点其中一艘待分配舰艇的港口按钮。给单艘已服役水面舰调港时，在「舰队」页选中该舰并点「更改港口」。
2. 在原版弹窗中点 **「在地图上选」**。带金色菱形的港口是本次可用目标，可以用滚轮缩放、按住左键拖动地图查找。
3. 点击目标港的**旗标**，游戏会回到发起操作的页面并通过原版流程提交。按 Esc 可取消并恢复原选择。也可以直接使用原版港口列表。

在建舰艇会记录完工港，已服役水面舰会收到调港命令。地图候选港沿用原版列表。潜艇完工港和已服役水面舰单舰换港均由原版按容量筛选，批量分配会保留已指定潜艇的完工港。滚动时可用 Ctrl 继续选中其他行，原来的选择会保留。

## 从源码构建

需要 .NET SDK，以及一份已由 MelonLoader 生成 IL2CPP 互操作程序集的 UAD 安装。在仓库根目录打开 PowerShell，将示例路径替换为自己的游戏目录。

```powershell
$env:UAD_GAME_DIR = 'D:\SteamLibrary\steamapps\common\Ultimate Admiral Dreadnoughts'
dotnet build -c Release
```

构建产物为 `bin/Release/net6.0/CampaignFleetManagement.dll`。用于安装的版本统一放在 [release](release/) 目录。

[开发文档](docs/development-draft.md)记录了原版操作入口、实机验证和常设舰队的后续设计。
