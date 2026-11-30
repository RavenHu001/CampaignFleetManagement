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

    internal static void InstallSubmarines(HarmonyLib.Harmony harmony)
    {
        var type = typeof(CampaignSubmarineWindow);
        var show = GetMethod(nameof(CampaignSubmarineWindow.Show), owner: type);
        var hide = GetMethod(nameof(CampaignSubmarineWindow.Hide), owner: type);
        var release = GetMethod(nameof(CampaignSubmarineWindow.OnRelease), owner: type);
        var refresh = GetMethod(nameof(CampaignSubmarineWindow.Refresh), owner: type);
        var refreshRow = GetMethod(nameof(CampaignSubmarineWindow.RefreshUI), owner: type);
        var sort = GetMethod(nameof(CampaignSubmarineWindow.BaseSort), owner: type);

        // Show Prefix 处理已有行。Show 内部重建列表时，Refresh Postfix 会在根节点激活前处理新行。
        harmony.Patch(show, prefix: new HarmonyMethod(typeof(FleetViewportPatches), nameof(BeforeSubmarinesShow)));
        var cleanup = new HarmonyMethod(typeof(FleetViewportPatches), nameof(ReleaseSubmarines));
        // 面板关闭后复原布局。释放流程则要在原版销毁行之前移除滚动监听并交还行状态。
        harmony.Patch(hide, postfix: cleanup);
        harmony.Patch(release, prefix: cleanup);
        harmony.Patch(refresh, postfix: new HarmonyMethod(typeof(FleetViewportPatches), nameof(SubmarinesRefreshed)));
        // 单行刷新和排序都由原版完成。等原版操作结束后标记布局待核对，跨屏选择仍使用原版行。
        var rowsChanged = new HarmonyMethod(typeof(FleetViewportPatches), nameof(SubmarineRowsChanged));
        harmony.Patch(refreshRow, postfix: rowsChanged);
        harmony.Patch(sort, postfix: rowsChanged);
    }

    private static MethodInfo GetMethod(string name, Type[]? parameters = null, Type? owner = null)
    {
        owner ??= typeof(CampaignFleetWindow);
        return AccessTools.DeclaredMethod(owner, name, parameters)
            ?? throw new MissingMethodException(owner.Name, name);
    }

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

    private static void BeforeSubmarinesShow(CampaignSubmarineWindow __instance) =>
        Mod.Instance?.SubmarineRows.BeforeShow(__instance);

    private static void ReleaseSubmarines(CampaignSubmarineWindow __instance) =>
        Mod.Instance?.SubmarineRows.Release(__instance);

    private static void SubmarinesRefreshed(CampaignSubmarineWindow __instance) =>
        Mod.Instance?.SubmarineRows.SubmarinesRefreshed(__instance);

    private static void SubmarineRowsChanged(CampaignSubmarineWindow __instance) =>
        Mod.Instance?.SubmarineRows.RowsChanged(__instance);
}
