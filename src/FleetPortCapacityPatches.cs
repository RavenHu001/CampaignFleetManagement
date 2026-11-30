using System;
using HarmonyLib;
using Il2Cpp;
using Ports = Il2CppSystem.Collections.Generic.List<Il2Cpp.PortElement>;
using Provinces = Il2CppSystem.Collections.Generic.List<Il2Cpp.Province>;

namespace CampaignFleetManagement;

/// <summary>在舰队页生成单舰换港候选时，跳过原版的港口容量比较。</summary>
internal static class FleetPortCapacityPatches
{
    [ThreadStatic]
    private static CampaignFleetWindow? _refreshingFleet;

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var refresh = AccessTools.DeclaredMethod(typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.Refresh), new[] { typeof(bool) })
            ?? throw new MissingMethodException(nameof(CampaignFleetWindow), nameof(CampaignFleetWindow.Refresh));
        var capacityFilter = AccessTools.DeclaredMethod(typeof(CampaignController), nameof(CampaignController.GetAllPortsAvailableForWeight),
            new[] { typeof(Provinces), typeof(float) })
            ?? throw new MissingMethodException(nameof(CampaignController), nameof(CampaignController.GetAllPortsAvailableForWeight));

        harmony.Patch(refresh, prefix: new HarmonyMethod(typeof(FleetPortCapacityPatches), nameof(BeginFleetRefresh)),
            finalizer: new HarmonyMethod(typeof(FleetPortCapacityPatches), nameof(EndFleetRefresh)));
        harmony.Patch(capacityFilter, prefix: new HarmonyMethod(typeof(FleetPortCapacityPatches), nameof(BeforeCapacityFilter)));
    }

    private static void BeginFleetRefresh(CampaignFleetWindow __instance, bool __0, out CampaignFleetWindow? __state)
    {
        __state = _refreshingFleet;
        var game = GameManager.Instance;
        _refreshingFleet = !__0 && Mod.Instance?.ProbeOnly == false && game
            && game.CurrentState == GameManager.GameState.World && game.CurrentStateUI == GameManager.UIState.WorldFleet
            && G.ui?.FleetWindow == __instance ? __instance : null;
    }

    private static void EndFleetRefresh(CampaignFleetWindow? __state) => _refreshingFleet = __state;

    private static bool BeforeCapacityFilter(Provinces __0, ref Ports __result)
    {
        var fleet = _refreshingFleet;
        if (!fleet || __0 == null || fleet!.selectedElements.Count != 1)
            return true;

        // 在实际筛选点重新核对选择。原版 Refresh 可能已更新选中行。
        var row = fleet.selectedElements[0];
        var ship = row ? row.CurrentShip : null;
        if (!ship || ship!.isBuilding || ship.isRefit || ship.isCommissioning)
            return true;

        // 输入省份已经由原版按换港舰船所属国生成。沿用其省份、港口及遍历顺序，只省略
        // 「已驻舰吨位 + 调入吨位 <= 容量」比较。换港启用条件、港口归属和派令仍由原版处理。
        // 返回独立列表供原版回调持有，港口实际容量依然用于弹窗着色、其他页面和战役模拟。
        var ports = new Ports();
        for (var index = 0; index < __0.Count; index++)
        {
            var province = __0[index];
            var provincePorts = province?.Ports;
            if (provincePorts == null)
                continue;

            for (var portIndex = 0; portIndex < provincePorts.Count; portIndex++)
            {
                var port = provincePorts[portIndex];
                if (port)
                    ports.Add(port);
            }
        }
        __result = ports;
        return false;
    }
}
