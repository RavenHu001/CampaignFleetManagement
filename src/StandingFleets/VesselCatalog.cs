using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace CampaignFleetManagement;

/// <summary>当前战役的一行舰况。只有 Id 参与名册归属，其余字段每次从游戏重读。</summary>
internal sealed record FleetVessel(string Id, bool IsSubmarine, string Name, string Type, string Design,
    string Location, string Damage, string Ammo, string Fuel, string Crew, float Cost, bool Available, float PortTonnage,
    float? ActualTonnage,
    bool InPort, bool AtSea, FleetRole? CurrentRole, bool CanMothball, bool CanActivate, FleetVesselSortData SortData);

internal readonly record struct FleetVesselSortData(RosterPort? Port, string? Area, VesselEntity.Status Status,
    float? Damage, float? Ammo, float? Fuel, float? Crew, (float? HullStrength, float? Stealth, float? Attack) Submarine);

internal sealed class VesselCatalog
{
    private const string Unknown = "—";

    internal IReadOnlyDictionary<string, FleetVessel> Vessels { get; private set; }
        = new Dictionary<string, FleetVessel>(StringComparer.Ordinal);
    internal float SurfaceLimit { get; private set; }
    internal int SubLimit { get; private set; }

    internal void Refresh(Player player)
    {
        // 直接枚举原版舰队页和潜艇页使用的玩家集合，从未打开过这两个页面也能在地图上建队。
        // 两类名册和科技额度全部读完后才发布。加载途中任何互操作调用失败时，
        // 调用方可稍后重试；部分读到的集合绝不能被当成沉没或永久离队的证明。
        var vessels = new Dictionary<string, FleetVessel>(StringComparer.Ordinal);
        var data = CampaignController.Instance?.CampaignData;
        var seaRoles = new Dictionary<string, (FleetRole Role, HashSet<IntPtr> Members)?>(StringComparer.Ordinal);
        var surfaceLimit = player.GetShipsMaxCrewForTaskForce();
        var subLimit = player.GetSubsMaxGroupSize();
        foreach (var ship in CampaignVessels.ReadNative(player.fleetAll))
        {
            if (!IsOwnedInService(ship, player) || ship.isDesign)
                continue;

            var total = ship.GetTotalCrew();
            // 原版特遣舰队合并对各舰满编人数求和。船员损失只改变舰况中的现员。
            var row = MakeRow(ship, false, ship.shipType?.nameUi, ship.design ? ship.design.vesselName : null,
                ReadAmmo(ship), ship.GetShipCrew(total), total, total, ReadRole(ship, false));
            vessels.Add(row.Id, row);
        }

        foreach (var submarine in CampaignVessels.ReadNative(player.submarines))
        {
            if (!IsOwnedInService(submarine, player))
                continue;

            // 潜艇每艇占一个名额。原版没有已核实的逐艇剩余弹药读数，保持缺项。
            var row = MakeRow(submarine, true, "SS", submarine.Type?.nameUi, null,
                submarine.GetCurrentCrew(), submarine.GetTotalCrew(), 1, ReadRole(submarine, true));
            vessels.Add(row.Id, row);
        }

        SurfaceLimit = surfaceLimit;
        SubLimit = subLimit;
        Vessels = vessels;

        FleetRole? ReadRole(VesselEntity vessel, bool submarine)
        {
            if (!vessel.IsInSea)
                return IsInPort(vessel) ? new FleetRole(submarine, vessel.GetRoleIndex()) : null;

            // 海上按原版编队职责显示。每次刷新只读一次各编队及其成员身份，避免逐行查询原版编队。
            var groupId = vessel.SeaGroupId;
            string key = groupId.ToString();
            if (!seaRoles.TryGetValue(key, out var entry))
            {
                var group = data?.GetTaskForce(groupId);
                if (group != null && group.Controller?.Pointer == player.Pointer
                    && group.Id.Equals(groupId) && group.Vessels is { Count: > 0 } members)
                {
                    var type = group.GetVesselType();
                    if (type is VesselEntity.VesselType.Ship or VesselEntity.VesselType.Submarine)
                    {
                        var pointers = new HashSet<IntPtr>();
                        for (int i = 0; i < members.Count; i++)
                        {
                            var member = members[i];
                            if (member) pointers.Add(member.Pointer);
                        }
                        entry = (new FleetRole(type == VesselEntity.VesselType.Submarine, group.RoleIndex), pointers);
                    }
                }
                seaRoles.Add(key, entry);
            }
            return entry is { } found && found.Role.Submarine == submarine && found.Members.Contains(vessel.Pointer)
                ? found.Role : null;
        }
    }

    internal static bool IsOwnedInService(VesselEntity vessel, Player player)
    {
        // fleetAll 也可能包含已除籍的船；维修、封存和改装中的现役船仍占原编制。
        // Player 是 IL2CPP 托管对象，同一个原生对象可能经不同包装返回。
        return CampaignVessels.IsOwned(vessel, player)
            && vessel.status is VesselEntity.Status.Normal or VesselEntity.Status.InSea
                or VesselEntity.Status.Repairing or VesselEntity.Status.Mothballed
                or VesselEntity.Status.LowCrew or VesselEntity.Status.Refit or VesselEntity.Status.Commissioning;
    }

    internal static bool IsInPort(VesselEntity vessel) => !vessel.IsInSea && vessel.PortLocation;

    private static FleetVessel MakeRow(VesselEntity vessel, bool submarine, string? type, string? design,
        float? ammo, float currentCrew, float totalCrew, float cost, FleetRole? role)
    {
        var id = vessel.id.ToString();
        if (id == Guid.Empty.ToString() || !float.IsFinite(cost) || cost <= 0)
            throw new InvalidOperationException($"舰艇身份或编制占用尚未就绪（{id}）。");
        bool atSea = vessel.IsInSea;
        var dock = atSea ? null : vessel.PortLocation;
        bool inPort = dock;
        var portName = inPort ? dock!.Name : null;
        RosterPort? port = inPort && !string.IsNullOrEmpty(dock!.Id) ? new(dock.Id, portName) : null;
        string? area = atSea ? vessel.location?.Name : null;
        var status = vessel.status;
        var location = atSea ? area ?? "海上" : portName ?? Unknown;
        var available = status is VesselEntity.Status.Normal or VesselEntity.Status.InSea;
        if (!available)
            location += " · " + Ui.VesselStatusToString(vessel, true);
        // 原版 HP 用 0～100 表示，GetFuelText 自带百分比或本地化的低油提示。
        var damage = RosterSort.Finite(100f - vessel.HP);
        var submarineStats = submarine && vessel.TryCast<Submarine>() is { } sub
            ? (RosterSort.Finite(sub.HullStrength()), RosterSort.Finite(sub.Stealth()), RosterSort.Finite(sub.Attack())) : default;
        var sortData = new FleetVesselSortData(port, area, status, damage, ammo, RosterSort.Finite(vessel.Fuel),
            RosterSort.Finite(currentCrew), submarineStats);
        string damageText = damage is { } d ? $"{Math.Clamp(d, 0f, 100f):F0}%" : Unknown;
        float portTonnage = vessel.Tonnage();
        return new FleetVessel(id, submarine, vessel.vesselName, type ?? Unknown, design ?? Unknown, location,
            damageText, ammo is { } percent ? $"{percent:F0}%" : Unknown, vessel.GetFuelText(),
            $"{currentCrew:F0}/{totalCrew:F0}", cost, available, portTonnage, CampaignVessels.ActualTonnage(vessel, portTonnage),
            inPort, atSea, role,
            currentCrew > 0, Mathf.RoundToInt(currentCrew) < Mathf.RoundToInt(totalCrew), sortData);
    }

    private static float? ReadAmmo(Ship ship)
    {
        var ammo = ship.ammo;
        var capacities = ship.ammoTotal;
        if (ammo == null || capacities == null || ammo.Count == 0)
            return null;

        // RefreshShipUI 按部件取 Ammo.All / ammoTotal[part]，对各部件余量比例取平均。
        // 不同武器弹库大小相差悬殊；用全舰总发数相除会改变原版舰队页的结果。
        var parts = ammo.GetEnumerator();
        double sum = 0;
        while (parts.MoveNext())
        {
            var part = parts.Current;
            if (part.Value == null || !capacities.TryGetValue(part.Key, out var capacity) || capacity <= 0)
                return null;
            sum += (float)part.Value.All / capacity;
        }
        return RosterSort.Finite(100f * (float)(sum / ammo.Count));
    }

    // 点击时重新解析当前玩家的原生舰艇，避免同名或已除籍的船成为命令目标。
    internal VesselEntity? Resolve(string id)
    {
        if (!Vessels.ContainsKey(id) || !Il2CppSystem.Guid.TryParse(id, out var vesselId))
            return null;
        var player = G.ui?.GetPlayer();
        var data = CampaignController.Instance?.CampaignData;
        if (player == null || data == null || CampaignVessels.Owned(data, player) is not { } owned)
            return null;
        for (int i = 0; i < owned.Count; i++)
        {
            var vessel = owned[i];
            if (vessel && vessel.id.Equals(vesselId) && IsOwnedInService(vessel, player))
                return vessel;
        }
        return null;
    }

    internal bool Locate(string id)
    {
        var vessel = Resolve(id);
        var camera = G.cam;
        if (!vessel || !camera) return false;
        Vector3 position;
        if (vessel!.IsInSea)
        {
            var group = CampaignController.Instance.CampaignData.GetTaskForce(vessel.SeaGroupId);
            if (group == null)
                return false;
            position = group.CurrentPosition();
        }
        else
        {
            var port = vessel.PortLocation;
            if (!port)
                return false;
            position = port.WorldCoord;
        }
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z))
            return false;
        camera.LookAtPointEx(position, true, false);
        return true;
    }

    internal void Clear()
    {
        Vessels = new Dictionary<string, FleetVessel>(StringComparer.Ordinal);
        SurfaceLimit = 0;
        SubLimit = 0;
    }
}
