using System;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;

namespace CampaignFleetManagement;

internal static class FleetViewportPatches
{
    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var show = GetMethod(nameof(CampaignFleetWindow.Show));
        var hide = GetMethod(nameof(CampaignFleetWindow.Hide));
        var release = GetMethod(nameof(CampaignFleetWindow.OnRelease));
        var refresh = GetMethod(nameof(CampaignFleetWindow.Refresh), new[] { typeof(bool) });
        var refreshRows = GetMethod(nameof(CampaignFleetWindow.RefreshAllShipsUi));
        var refreshRow = GetMethod(nameof(CampaignFleetWindow.RefreshShipUI));
        var sort = GetMethod(nameof(CampaignFleetWindow.BaseSort));

        // Show 激活根节点之前停用离屏行。Hide 在原版关闭根节点后复原，OnRelease 在对象销毁前复原。
        harmony.Patch(show, prefix: new HarmonyMethod(typeof(FleetViewportPatches), nameof(BeforeShow)));
        harmony.Patch(hide, postfix: new HarmonyMethod(typeof(FleetViewportPatches), nameof(Release)));
        harmony.Patch(release, prefix: new HarmonyMethod(typeof(FleetViewportPatches), nameof(Release)));
        var rowsChanged = new HarmonyMethod(typeof(FleetViewportPatches), nameof(RowsChanged));
        harmony.Patch(refresh, postfix: rowsChanged);
        harmony.Patch(refreshRows, postfix: rowsChanged);
        harmony.Patch(refreshRow, postfix: new HarmonyMethod(typeof(FleetViewportPatches), nameof(RowChanged)));
        harmony.Patch(sort, postfix: rowsChanged);
    }

    private static MethodInfo GetMethod(string name, Type[]? parameters = null) =>
        AccessTools.DeclaredMethod(typeof(CampaignFleetWindow), name, parameters)
        ?? throw new MissingMethodException(nameof(CampaignFleetWindow), name);

    private static void BeforeShow(CampaignFleetWindow __instance) => Mod.Instance?.FleetRows.BeforeShow(__instance);

    private static void Release(CampaignFleetWindow __instance) => Mod.Instance?.FleetRows.Release(__instance);

    // 这些原版入口的首个参数都表示设计列表。只重新读取舰队列表的顺序和成员。
    private static void RowsChanged(CampaignFleetWindow __instance, bool __0)
    {
        if (!__0)
            Mod.Instance?.FleetRows.RowsChanged(__instance);
    }

    private static void RowChanged(CampaignFleetWindow __instance, bool __2)
    {
        if (!__2)
            Mod.Instance?.FleetRows.RowsChanged(__instance);
    }
}
