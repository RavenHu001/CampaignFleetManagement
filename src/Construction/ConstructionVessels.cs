using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;

namespace CampaignFleetManagement;

// 地图用于显示、检索和排序的托管快照。可以跨帧持有，确认动作仍需按 GUID 查战役对象。
internal sealed record ConstructionVessel(string Id, bool Submarine, string Name, string Type, string Design,
    float Progress, int? Months, bool Paused, string? PortId, string? PortName, bool CanAssign, bool CanScrap,
    float? RemainingMonths, float? ActualTonnage);

internal static class ConstructionVessels
{
    internal static List<ConstructionVessel> Read(Player player)
    {
        // 直接读取玩家舰艇集合，因此无需进入原版舰队页或潜艇页才能看到舰艇。
        // 暂停建造仍保留 Building 状态，完工进入海试后则退出这份名册。
        var rows = new List<ConstructionVessel>();
        foreach (var ship in CampaignVessels.ReadNative(player.fleetAll))
        {
            if (IsOwnedConstruction(ship, player))
                Add(rows, ship, false, ship.shipType?.nameUi, ship.design ? ship.design.vesselName : null,
                    ship.BuildingTime(true));
        }
        foreach (var sub in CampaignVessels.ReadNative(player.submarines))
        {
            if (IsOwnedConstruction(sub, player))
                Add(rows, sub, true, "SS", sub.Type?.nameUi, sub.BuildingTime(true));
        }
        return rows;
    }

    internal static VesselEntity[]? Resolve(CampaignController.Data data, Player player, IReadOnlyList<string> ids)
    {
        if (ids.Count == 0 || CampaignVessels.Owned(data, player) is not { } owned) return null;
        var wanted = new HashSet<string>(ids, StringComparer.Ordinal);
        var matches = new Dictionary<string, VesselEntity>(StringComparer.Ordinal);
        for (int index = 0; index < owned.Count && matches.Count < wanted.Count; index++)
        {
            var vessel = owned[index];
            if (!vessel || !vessel.isBuilding) continue;
            var id = vessel.id.ToString();
            if (wanted.Contains(id) && IsOwnedConstruction(vessel, player)) matches.TryAdd(id, vessel);
        }
        return matches.Count == wanted.Count ? ids.Select(id => matches[id]).ToArray() : null;
    }

    private static bool IsOwnedConstruction(VesselEntity vessel, Player player) =>
        CampaignVessels.IsOwned(vessel, player) && vessel.isBuilding
        && (vessel.TryCast<Ship>() is not { } ship || (!ship.isDesign && ship.ForSaleTo == null));

    // 原版水面舰拆解还检查可正常行动标记和出售状态。已指定完工港的在建舰依然按建造状态判断。
    internal static bool CanScrap(VesselEntity vessel) => vessel.isBuilding
        && (vessel.TryCast<Ship>() is { } ship ? !ship.NormalVessel() && ship.ForSaleTo == null : vessel.TryCast<Submarine>() != null);

    // PortLocation 是实际驻港，VesselBuildingSelectedLocation 是预定完工港。原版批量提交只写两者都空的舰艇。
    internal static bool CanAssign(VesselEntity vessel) =>
        vessel.isBuilding && !vessel.PortLocation && !vessel.VesselBuildingSelectedLocation;

    private static void Add(List<ConstructionVessel> rows, VesselEntity vessel, bool submarine, string? type,
        string? design, int buildTime)
    {
        if (vessel.id.Equals(Il2CppSystem.Guid.Empty))
            return;
        var port = vessel.VesselBuildingSelectedLocation;
        // 原版保存的是 0–100 的百分数。剩余月数采用包含建造惩罚的 BuildingTime(true)，
        // 并与原版状态文字一样向上取整。异常进度用内部占位值，让 UI 显示为未知。
        float progress = vessel.buildingProgress;
        progress = float.IsFinite(progress) ? Math.Clamp(progress, 0f, 100f) : -1f;
        float? remaining = progress < 0 || buildTime < 1 ? null : (1f - progress / 100f) * buildTime;
        int? months = remaining is { } value ? (int)MathF.Ceiling(value) : null;
        rows.Add(new ConstructionVessel(vessel.id.ToString(), submarine, vessel.vesselName ?? "", type ?? "",
            design ?? "", progress, months, vessel.isBuildingPaused, port ? port.Id : null,
            port ? port.Name : null, CanAssign(vessel), CanScrap(vessel), remaining,
            CampaignVessels.ActualTonnage(vessel, vessel.Tonnage())));
    }
}
