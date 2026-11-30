using System;
using HarmonyLib;
using Il2Cpp;
using Ships = Il2CppSystem.Collections.Generic.List<Il2Cpp.Ship>;

namespace CampaignFleetManagement;

internal static class FleetRefreshProbePatches
{
    private static FleetRefreshProbe? Probe => Mod.Instance?.RefreshProbe;

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        // Ui.Refresh 多数时候只排队。把请求计数交给后续实际执行的 RefreshCampaignUI，
        // 并将它调用的舰队页、批量行、单行和费用查询聚合为一条记录。
        Patch(harmony, typeof(Ui), nameof(Ui.Refresh), prefix: nameof(BeforeRequest));
        Patch(harmony, typeof(Ui), nameof(Ui.RefreshCampaignUI), prefix: nameof(BeforeDispatch), finalizer: nameof(EndBatch));
        Patch(harmony, typeof(Ui), nameof(Ui.UnloadCampaignUI), prefix: nameof(BeforeUnload));
        Patch(harmony, typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.Show), postfix: nameof(AfterShow));
        Patch(harmony, typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.Hide), postfix: nameof(AfterHide));
        Patch(harmony, typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.OnRelease), prefix: nameof(BeforeRelease));
        Patch(harmony, typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.BaseSort), postfix: nameof(AfterSort));
        Patch(harmony, typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.Refresh), prefix: nameof(BeforeFleet),
            finalizer: nameof(EndBatch), parameters: new[] { typeof(bool) });
        Patch(harmony, typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.RefreshAllShipsUi),
            prefix: nameof(BeforeRows), finalizer: nameof(EndBatch));
        Patch(harmony, typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.RefreshShipUI),
            prefix: nameof(BeforeRow), finalizer: nameof(AfterRow));
        Patch(harmony, typeof(CampaignFleetWindow), nameof(CampaignFleetWindow.GetShipCost),
            prefix: nameof(BeforeCost), postfix: nameof(AfterCost));
    }

    private static void Patch(HarmonyLib.Harmony harmony, Type type, string name, string? prefix = null,
        string? postfix = null, string? finalizer = null, Type[]? parameters = null)
    {
        var method = AccessTools.DeclaredMethod(type, name, parameters) ?? throw new MissingMethodException(type.Name, name);
        harmony.Patch(method, prefix: Hook(prefix), postfix: Hook(postfix), finalizer: Hook(finalizer));
    }

    private static HarmonyMethod? Hook(string? name) =>
        name == null ? null : new HarmonyMethod(typeof(FleetRefreshProbePatches), name);

    private static void BeforeRequest(bool __0) => Probe?.Request(__0);
    private static void BeforeDispatch(out FleetRefreshProbe.Batch? __state) => __state = Probe?.Dispatch();
    private static void BeforeUnload() => Probe?.Reset("campaign-unload");
    private static void BeforeRelease() => Probe?.Reset("window-release");
    private static void AfterShow(CampaignFleetWindow __instance) => Probe?.WindowEvent(__instance, "show");
    private static void AfterHide(CampaignFleetWindow __instance) => Probe?.WindowEvent(__instance, "hide");

    private static void AfterSort(CampaignFleetWindow __instance, bool __0)
    {
        if (!__0)
            Probe?.WindowEvent(__instance, "sort");
    }

    private static void BeforeFleet(CampaignFleetWindow __instance, bool __0, out FleetRefreshProbe.Batch? __state) =>
        __state = __0 ? null : Probe?.FleetRefresh(__instance);

    private static void BeforeRows(CampaignFleetWindow __instance, bool __0, Ships __1, out FleetRefreshProbe.Batch? __state) =>
        __state = __0 ? null : Probe?.RowsRefresh(__instance, __1?.Count == __instance.fleetUiByShip?.Count);

    private static void EndBatch(FleetRefreshProbe.Batch? __state) => Probe?.End(__state);

    private static void BeforeRow(CampaignFleetWindow __instance, Ship __0, bool __1, bool __2, out FleetRefreshProbe.RowCall? __state) =>
        __state = __2 ? null : Probe?.BeforeRow(__instance, __0, __1);

    private static void AfterRow(FleetRefreshProbe.RowCall? __state, Exception? __exception) =>
        Probe?.AfterRow(__state, __exception == null);

    private static void BeforeCost(bool __1, out long __state) => __state = __1 ? 0 : Probe?.CostStart() ?? 0;
    private static void AfterCost(long __state) => Probe?.CostEnd(__state);
}
