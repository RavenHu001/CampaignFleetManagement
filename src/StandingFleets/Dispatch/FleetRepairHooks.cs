using HarmonyLib;
using Il2Cpp;

namespace CampaignFleetManagement;

/// <summary>只观察原版伤损处理选定修理港及实际入港。普通回港、改装或仅有舰损不构成自动送修。</summary>
internal static class FleetRepairHooks
{
    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var type = typeof(FleetRepairHooks);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(BattleManager), nameof(BattleManager.DamageShip)),
            prefix: new HarmonyMethod(type, nameof(BeforeDamage)), postfix: new HarmonyMethod(type, nameof(AfterDamage)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(VesselEntity), nameof(VesselEntity.SetPortLocation)),
            postfix: new HarmonyMethod(type, nameof(AfterDock)));
    }

    // 两个 CalculateDamage 重载都以 DamageShip 返回的港口组织送修。读取损伤结算前的
    // 航程，因为结算会把战役舰从原编队移除，之后再查询就无法区分在途和历史命令。
    private static void BeforeDamage(Ship __0, out (bool AtSea, FleetVoyage? Voyage) __state)
    {
        // 港内受袭的舰艇也可能返回其当前港口，只有从海上被送回来的才归队。
        bool atSea = __0 && __0.IsInSea;
        __state = (atSea, atSea ? Mod.Instance?.StandingFleets?.InterruptedMove(__0) : null);
    }

    private static void AfterDamage(Ship __0, PortElement? __result, (bool AtSea, FleetVoyage? Voyage) __state)
    {
        if (__state.AtSea && __result) Mod.Instance?.StandingFleets?.RegisterRepair(__0, __state.Voyage);
    }

    private static void AfterDock(VesselEntity __instance, PortElement? __0)
    {
        // 部分战损分支在 DamageShip 返回后才写入旧队 GUID。待实际入港时处理该标记，
        // 让原版和 Mod 不会在修竣时各派一次。没有 Mod 待令时仍由游戏处理旧队。
        if (__0 && __instance.PortLocation?.Id == __0!.Id && __instance.isRepairing
            && !__instance.ReturnAfterRepairToGroup.Equals(Il2CppSystem.Guid.Empty))
            Mod.Instance?.StandingFleets?.ObserveRepairMarker(__instance);
    }
}

internal sealed partial class StandingFleetController
{
    private bool RepairCampaignReady => _ready && !_pending.HasValue &&
        CampaignController.Instance?.CampaignData?.Pointer == _campaign;

    internal FleetVoyage? InterruptedMove(VesselEntity vessel)
    {
        if (!RepairCampaignReady || !vessel || !vessel.IsInSea) return null;
        var id = vessel.id.ToString();
        var owner = OwnerOf(id);
        if (owner == null || _roster.Find(owner) is not { } fleet
            || !fleet.Voyages.TryGetValue(id, out var voyage)
            || (voyage.WholeFleet && (voyage.SplitCenterId == null || !fleet.ReturnAfterRepair))) return null;
        return VoyageStatus(id, voyage) == "在途" ? voyage : null;
    }

    internal void RegisterRepair(VesselEntity vessel, FleetVoyage? interrupted)
    {
        if (!RepairCampaignReady || !vessel) return;
        var id = vessel.id.ToString();
        var owner = OwnerOf(id);
        if (owner == null || _roster.Find(owner) is not { } fleet
            || _orders.ContainsKey(id) || (!fleet.ReturnAfterRepair && interrupted == null)) return;
        var destination = interrupted?.Destination ?? fleet.ReturnTarget;
        if (destination == null) return;
        // 被送修打断的单舰令仍是显式命令。分港和普通归队令都受修后归队开关控制。
        var splitCenter = interrupted?.SplitCenterId;
        _orders[id] = new(destination, owner, splitCenter != null, "等待修竣",
            RepairReturn: interrupted == null || splitCenter != null, SplitCenterId: splitCenter);
        Revision++;
    }

    internal void ObserveRepairMarker(VesselEntity vessel)
    {
        if (!RepairCampaignReady) return;
        RegisterRepair(vessel, null);
        if (_orders.ContainsKey(vessel.id.ToString()))
            vessel.ReturnAfterRepairToGroup = Il2CppSystem.Guid.Empty;
    }
}
