using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace CampaignFleetManagement;

/// <summary>当前战役的一行舰况。只有 Id 参与名册归属，其余字段每次从游戏重读。</summary>
internal sealed record FleetVessel(string Id, bool IsSubmarine, string Name, string Type, string Design,
    string Location, string Damage, string Ammo, string Fuel, string Crew, float Cost, bool Available, float Tonnage, bool InPort, bool CanMothball, bool CanActivate);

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
        var surfaceLimit = player.GetShipsMaxCrewForTaskForce();
        var subLimit = player.GetSubsMaxGroupSize();
        foreach (var ship in ReadNative(player.fleetAll))
        {
            if (!IsOwnedInService(ship, player) || ship.isDesign)
                continue;

            var total = ship.GetTotalCrew();
            // 原版特遣舰队合并对各舰满编人数求和。船员损失只改变舰况中的现员。
            var row = MakeRow(ship, false, ship.shipType?.nameUi, ship.design ? ship.design.vesselName : null,
                ReadAmmo(ship), ship.GetShipCrew(total), total, total);
            vessels.Add(row.Id, row);
        }

        foreach (var submarine in ReadNative(player.submarines))
        {
            if (!IsOwnedInService(submarine, player))
                continue;

            // 潜艇每艇占一个名额。原版没有已核实的逐艇剩余弹药读数，保持缺项。
            var row = MakeRow(submarine, true, "SS", submarine.Type?.nameUi, Unknown,
                submarine.GetCurrentCrew(), submarine.GetTotalCrew(), 1);
            vessels.Add(row.Id, row);
        }

        SurfaceLimit = surfaceLimit;
        SubLimit = subLimit;
        Vessels = vessels;
    }

    // IL2CPP 的泛型迭代器只在包装类上公开 Current；推进与释放需调用其原生基接口。
    // 统一在 finally 释放 LINQ 迭代器，即便读取一艘舰时失败，也不跨帧保留游戏对象。
    private static IEnumerable<T> ReadNative<T>(Il2CppSystem.Collections.Generic.IEnumerable<T> source)
        where T : VesselEntity
    {
        var enumerator = source.GetEnumerator();
        try
        {
            var cursor = enumerator.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (cursor.MoveNext())
                yield return enumerator.Current;
        }
        finally
        {
            enumerator.Cast<Il2CppSystem.IDisposable>().Dispose();
        }
    }

    private static bool IsOwnedInService(VesselEntity vessel, Player player)
    {
        // fleetAll 也可能包含已除籍的船；维修、封存和改装中的现役船仍占原编制。
        // Player 是 IL2CPP 托管对象，同一个原生对象可能经不同包装返回。
        return vessel && vessel.player?.Pointer == player.Pointer && !vessel.isTempForBattle
            && vessel.status is VesselEntity.Status.Normal or VesselEntity.Status.InSea
                or VesselEntity.Status.Repairing or VesselEntity.Status.Mothballed
                or VesselEntity.Status.LowCrew or VesselEntity.Status.Refit or VesselEntity.Status.Commissioning;
    }

    internal static bool IsInPort(VesselEntity vessel) => !vessel.IsInSea && vessel.PortLocation;

    private static FleetVessel MakeRow(VesselEntity vessel, bool submarine, string? type, string? design,
        string ammo, float currentCrew, float totalCrew, float cost)
    {
        var id = vessel.id.ToString();
        if (id == Guid.Empty.ToString() || !float.IsFinite(cost) || cost <= 0)
            throw new InvalidOperationException($"舰艇身份或编制占用尚未就绪（{id}）。");
        var location = vessel.IsInSea ? (vessel.location?.Name ?? "海上") : (vessel.PortLocation?.Name ?? Unknown);
        var available = vessel.status is VesselEntity.Status.Normal or VesselEntity.Status.InSea;
        if (!available)
            location += " · " + Ui.VesselStatusToString(vessel, true);
        // 原版 HP 用 0～100 表示，GetFuelText 自带百分比或本地化的低油提示。
        var damage = $"{Math.Clamp(100f - vessel.HP, 0f, 100f):F0}%";
        return new FleetVessel(id, submarine, vessel.vesselName, type ?? Unknown, design ?? Unknown, location,
            damage, ammo, vessel.GetFuelText(), $"{currentCrew:F0}/{totalCrew:F0}", cost, available,
            vessel.Tonnage(), IsInPort(vessel), currentCrew > 0,
            Mathf.RoundToInt(currentCrew) < Mathf.RoundToInt(totalCrew));
    }

    private static string ReadAmmo(Ship ship)
    {
        var ammo = ship.ammo;
        var capacities = ship.ammoTotal;
        if (ammo == null || capacities == null || ammo.Count == 0)
            return Unknown;

        // RefreshShipUI 按部件取 Ammo.All / ammoTotal[part]，对各部件余量比例取平均。
        // 不同武器弹库大小相差悬殊；用全舰总发数相除会改变原版舰队页的结果。
        var parts = ammo.GetEnumerator();
        double sum = 0;
        while (parts.MoveNext())
        {
            var part = parts.Current;
            if (part.Value == null || !capacities.TryGetValue(part.Key, out var capacity) || capacity <= 0)
                return Unknown;
            sum += (float)part.Value.All / capacity;
        }
        return $"{100f * (float)(sum / ammo.Count):F0}%";
    }

    // 点击时重新解析当前玩家的原生舰艇，避免同名或已除籍的船成为命令目标。
    internal VesselEntity? Resolve(string id)
    {
        if (!Vessels.ContainsKey(id) || !Il2CppSystem.Guid.TryParse(id, out var vesselId))
            return null;
        var player = G.ui?.GetPlayer();
        var data = CampaignController.Instance?.CampaignData;
        if (player?.data == null || data?.VesselsByPlayer == null ||
            !data.VesselsByPlayer.TryGetValue(player.data, out var owned) || owned == null)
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
