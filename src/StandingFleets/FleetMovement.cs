using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using NativeVessels = Il2CppSystem.Collections.Generic.List<Il2Cpp.VesselEntity>;
using MapPath = Il2CppSystem.Collections.Generic.List<UnityEngine.Vector3>;
using Segments = Il2CppSystem.Collections.Generic.List<Il2CppSystem.Collections.Generic.List<UnityEngine.Vector3>>;
using TaskForce = Il2Cpp.CampaignController.TaskForce;

namespace CampaignFleetManagement;

// 预览跨帧只保留稳定 ID。原版对象、路径和编队成员在确认当帧重新解析。
internal enum MovementAction { Sail, Redirect, Split, Docked, SameCourse }
internal sealed record DepartureBatch(string Origin, MovementAction Action, string[] Members);
internal sealed record DeparturePreview(List<DepartureBatch> Batches, List<string> Lines)
{
    internal int Count => Batches.Sum(batch => batch.Members.Length);
    internal bool SameDepartures(DeparturePreview other) => Batches.Count == other.Batches.Count
        && Batches.Zip(other.Batches).All(pair => pair.First.Origin == pair.Second.Origin
            && pair.First.Action == pair.Second.Action && pair.First.Members.SequenceEqual(pair.Second.Members));
}

internal sealed partial class StandingFleetController
{
    private sealed record Origin(PortElement? Port, TaskForce? Group, List<VesselEntity> Ships)
    {
        public string Name => Port?.Name ?? $"海上 · {Ships[0].vesselName}";
    }

    private sealed record Route(Origin Source, NativeVessels Ships, Move To, MapPath Full, MapPath ByTurn,
        Segments Segments, bool Split);

    internal DeparturePreview PreviewDeparture(string? fleetId, string[] ids, FleetDestination destination) =>
        PlanDeparture(fleetId, ids, destination, new List<Route>());

    private DeparturePreview PlanDeparture(string? fleetId, string[] ids, FleetDestination destination, List<Route> routes)
    {
        var data = CampaignController.Instance?.CampaignData;
        if (!_ready || _pending.HasValue || !CanUsePanel() || data?.Pointer != _campaign)
            throw new InvalidOperationException("战役地图已切换，请重新选点。");
        if (fleetId != null && _roster.Find(fleetId) == null) throw new InvalidOperationException("该舰队已经解散。");
        if (ids.Length == 0 || ids.Distinct().Count() != ids.Length)
            throw new InvalidOperationException("舰艇选择已失效，请重新选择。");
        var player = G.ui.GetPlayer();
        if (player == null || !CampaignMap.CanMoveShips(player))
            throw new InvalidOperationException("当前玩家无法调遣舰船。");

        var end = new Vector3(destination.X, destination.Y, destination.Z);
        PortElement? target = null;
        if (destination.PortId is { } id)
        {
            if (!CampaignMap.PortsDb.PortById.TryGetValue(id, out target) || !target
                || target!.CurrentProvince?.ControllerPlayer is not { } owner || !CampaignMap.CanMoveShips(owner))
                throw new InvalidOperationException("该港口当前不可供本国舰船停靠。");
            end = target.NearestNavmeshPoint;
        }
        else if (!CampaignMap.Instance.IsOnMap(end) || CampaignMap.Instance.RaycastLand(end, end))
            throw new InvalidOperationException("请选择海面或港口。");

        var lines = new List<string>();
        var batches = new List<DepartureBatch>();
        var origins = new Dictionary<(string Key, bool Submarine), Origin>();
        foreach (var member in ids)
        {
            var vessel = Catalog.Resolve(member);
            if (OwnerOf(member) != fleetId || !vessel || vessel!.player?.Pointer != player.Pointer)
            {
                lines.Add("舰船归属或状态已变化 · 跳过");
                continue;
            }
            if (vessel.DelayedForBattle || vessel.status is not (VesselEntity.Status.Normal or VesselEntity.Status.InSea))
            {
                lines.Add($"{vessel.vesselName} · {(vessel.DelayedForBattle ? "等待战斗" : Ui.VesselStatusToString(vessel, true))}，暂缓");
                continue;
            }
            // 在途舰仍可保有以前的港口引用，实际出发点以当前海上编队为准。
            var group = vessel.IsInSea ? data!.GetTaskForce(vessel.SeaGroupId) : null;
            var port = VesselCatalog.IsInPort(vessel) ? vessel.PortLocation : null;
            if (group != null && (group.GroupMovingToBattle || group.GroupMovingFromBattle || group.IsConvoyMission
                || !group.BusyForEvent.Equals(Il2CppSystem.Guid.Empty)
                || group.Controller?.Pointer != player.Pointer || !group.Vessels.Contains(vessel)))
            {
                lines.Add($"{vessel.vesselName} · 当前海上编队不可调遣");
                continue;
            }
            if (group == null && (!port || vessel.IsSailing))
            {
                lines.Add($"{vessel.vesselName} · 无可用出发点");
                continue;
            }
            string key = group == null ? "port:" + port!.Id : "group:" + group.Id;
            // 未编组清单可同时选中水面舰和潜艇。同一港口也要按类别分别生成原版编队。
            var batch = (key, Catalog.Vessels[member].IsSubmarine);
            if (!origins.TryGetValue(batch, out var origin)) origins.Add(batch, origin = new(port, group, new()));
            origin.Ships.Add(vessel);
        }

        foreach (var (key, source) in origins)
        {
            string? failure = PrepareRoute(key.Submarine, source, player, target, end, routes, out var action);
            string detail = failure ?? action switch
            {
                MovementAction.Docked => "已在目的港", MovementAction.SameCourse => "已在执行此令",
                MovementAction.Split => "分舰改航", MovementAction.Redirect => "编队改航", _ => "出港"
            };
            lines.Add($"{source.Name} · {source.Ships.Count} 艘 · {detail}");
            if (failure == null)
                batches.Add(new(key.Key, action, source.Ships.Select(v => v.id.ToString()).ToArray()));
        }
        return new(batches, lines);
    }

    private static string? PrepareRoute(bool submarine, Origin source, Player player, PortElement? target,
        Vector3 end, List<Route> routes, out MovementAction action)
    {
        var group = source.Group;
        bool split = group != null && group.Vessels.Count != source.Ships.Count;
        action = group == null ? MovementAction.Sail : split ? MovementAction.Split : MovementAction.Redirect;
        if (target && source.Port?.Id == target!.Id) { action = MovementAction.Docked; return null; }
        // 重发已在执行的航令无须再次拆队。海点和同处的港口必须区分，后者要执行入港。
        if (group != null && (target ? group.To?.Id == target!.Id : !group.To && group.Path is { Count: > 0 }
            && (group.IsMoving() ? group.ToPosition : group.CurrentPosition()) == end))
        {
            action = MovementAction.SameCourse;
            return null;
        }

        if (submarine)
        {
            if (source.Ships.Count > player.GetSubsMaxGroupSize()) return "超过潜艇编队上限";
            // 原版对海面目的地按出发港/海上编队的原始基地判定活动半径。连续改令不能延伸半径。
            var home = source.Port ?? group?.OriginPort;
            if (!target && home)
            {
                var delta = end - home!.WorldCoord;
                delta.x = WrappedX(delta.x);
                float limit = CampaignController.Instance.GetSubmarinesMoveDistanceLimit(true, source.Ships.Average(v => v.Range()));
                if (!(delta.magnitude <= limit)) return "超出潜艇航程";
            }
        }
        else if (source.Ships.Sum(v => v.GetTotalCrew()) > player.GetShipsMaxCrewForTaskForce())
            return "超过特遣舰队船员上限";

        var ships = new NativeVessels();
        foreach (var ship in source.Ships) ships.Add(ship);
        float speed = CampaignShipsMovementManager.DistancePerTurn(ships);
        if (!(speed > 0) || !float.IsFinite(speed)) return "无法计算航速";
        // 该构建的托管 RequestPath(out PathResult) 无法封送含多个引用的值类型。
        // 沿用原版的导航网格入口、完整航路和每回合分段，不移动原版地图当前选区。
        var start = group?.CurrentPosition() ?? source.Port!.NearestNavmeshPoint;
        var full = Pathfinding.Find(start, end, out bool reachable, player, false);
        if (!reachable || full == null || full.Count == 0) return "无可用航路";
        MapPath byTurn;
        Segments segments;
        if (full.Count == 1)
        {
            // 刚离港即召回时，原版寻路可能确认可达但只返回一个导航点。
            // 用同一位置标明起止，下一次原版移动结算即可入港；确认前仍能再次改航。
            var atEntrance = full[0];
            byTurn = new MapPath();
            byTurn.Add(atEntrance);
            byTurn.Add(atEntrance);
            segments = new Segments();
            segments.Add(full);
            full = byTurn;
        }
        else byTurn = Pathfinding.SimplifiedPath(full, speed, out segments, out _);
        if (byTurn == null || byTurn.Count < 2 || segments == null) return "无可用航段";
        routes.Add(new(source, ships, target ? Move.Port(target!) : Move.Position(end), full, byTurn, segments, split));
        return null;
    }

    private static TaskForce? ApplyRoute(Route route)
    {
        var source = route.Source;
        var old = source.Group;
        if (old != null && !route.Split)
        {
            // 原版海到海、海到港的确认按钮都会先置此标志。MoveTaskForce 内部刷新地图时，
            // MapUI 才会替换该编队已有的航线与终点标记，随后自行清除标志。
            old.RebuildRoute = true;
            CampaignShipsMovementManager.MoveTaskForce(old, route.To, route.Full, route.ByTurn, MoveSettings.Empty, true);
            old.CheckFullPath = route.Segments;
            return old;
        }

        var ships = route.Ships;
        var from = old == null ? Move.Port(source.Port!) : Move.Position(old.CurrentPosition());
        // 原版拆队先从旧编队名单移出所选成员，再以其当前位置创建新编队。
        // 保留原索引，以便原版拒绝创建时把未转出的舰船恢复到原位。
        var removed = new List<(int Index, VesselEntity Ship)>();
        try
        {
            if (old != null)
                for (int i = old.Vessels.Count - 1; i >= 0; i--)
                    if (ships.Contains(old.Vessels[i]))
                    {
                        removed.Add((i, old.Vessels[i]));
                        old.Vessels.RemoveAt(i);
                    }
            var group = CampaignShipsMovementManager.MoveVessels(ships, from, route.To, route.Full, route.ByTurn, MoveSettings.Empty, true);
            if (group != null)
            {
                group.CheckFullPath = route.Segments;
                if (old != null && !group.OriginPort) group.OriginPort = old.OriginPort;
            }
            return group;
        }
        finally
        {
            for (int i = removed.Count - 1; i >= 0; i--)
            {
                var (index, ship) = removed[i];
                if (ship.SeaGroupId.Equals(old!.Id) && !old.Vessels.Contains(ship))
                    old.Vessels.Insert(Math.Min(index, old.Vessels.Count), ship);
            }
        }
    }

    internal bool Dispatch(string? fleetId, string[] ids, bool wholeFleet, FleetDestination destination,
        DeparturePreview shown, out DeparturePreview current)
    {
        var fleet = fleetId == null ? null : _roster.Find(fleetId);
        if (wholeFleet && (fleet == null || !ids.SequenceEqual(fleet.Members)))
            throw new InvalidOperationException("舰队成员已变化，请取消并重新选择整队。");
        var routes = new List<Route>();
        current = PlanDeparture(fleetId, ids, destination, routes);
        if (!shown.SameDepartures(current) || current.Count == 0) return false;


        var order = new FleetVoyage(destination, wholeFleet);
        var accepted = current.Batches.Where(b => b.Action is MovementAction.Docked or MovementAction.SameCourse)
            .SelectMany(b => b.Members).ToList();
        var errors = new List<string>();
        foreach (var route in routes)
        {
            try
            {
                var group = ApplyRoute(route);
                if (group == null) { errors.Add(route.Source.Name + "未接受"); continue; }
                foreach (var vessel in route.Source.Ships)
                    if (vessel.SeaGroupId.Equals(group.Id)) accepted.Add(vessel.id.ToString());
            }
            catch (Exception ex)
            {
                errors.Add(route.Source.Name + "派令异常");
                _mod.LoggerInstance.Warning($"[Fleet] {route.Source.Name}: {ex}");
            }
        }
        if (fleet != null)
        {
            foreach (var member in accepted) fleet.Voyages[member] = order;
            if (wholeFleet && accepted.Count > 0) fleet.ReturnTarget = destination;
        }
        _nextRefresh = 0;
        Report($"「{fleet?.Name ?? "未编组"}」{accepted.Count}/{ids.Length} 艘接令。" + string.Join(" · ", errors));
        return true;
    }

    private static float WrappedX(float dx) => Mathf.Min(Mathf.Abs(dx), Mathf.Abs(CampaignMap.mapWidth - Mathf.Abs(dx)));

    private static bool Near(Vector3 point, Vector3 goal)
    {
        float dx = WrappedX(point.x - goal.x);
        float tolerance = CampaignMap.mapWidth / 2048f;
        return dx * dx + (point.z - goal.z) * (point.z - goal.z) <= tolerance * tolerance;
    }

    internal string VoyageStatus(string id, FleetVoyage voyage)
    {
        var vessel = Catalog.Resolve(id);
        if (!vessel) return "航程待核对";
        var goal = voyage.Destination;
        if (!vessel!.IsInSea)
            return goal.PortId != null && vessel.PortLocation?.Id == goal.PortId ? "已到达" : "已离开航程";
        var group = CampaignController.Instance.CampaignData.GetTaskForce(vessel.SeaGroupId);
        if (group == null) return "航程待核对";
        bool moving = group.Path != null && group.Path.Count > 0 && group.IsMoving();
        if (goal.PortId != null && group.To?.Id == goal.PortId) return "在途";
        var point = moving ? group.DestinationPosition() : group.CurrentPosition();
        bool matches = goal.PortId == null && !group.To && Near(point, new(goal.X, goal.Y, goal.Z));
        return matches ? (moving ? "在途" : "已到达") : (moving ? "已改航" : "停驻他处");
    }
}
