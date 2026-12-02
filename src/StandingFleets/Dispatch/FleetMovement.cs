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

// 派令预览只保存稳定 ID。确认时用实际舰艇重新组批，分港选点期间另行缓存原版航路。
internal enum MovementAction { Sail, Redirect, Split, Docked, SameCourse, Wait }
internal sealed record DepartureBatch(string Origin, MovementAction Action, string[] Members, string? Reason = null, int? Turns = null);
// 界面按三列显示来源、舰数与结果。派令复核使用批次和拒绝记录，字段文案独立于判定。
internal sealed record DepartureLine(string Source, int Count, string Result, bool Rejected = false);
internal sealed record DeparturePreview(List<DepartureBatch> Batches, List<DepartureLine> Lines, Dictionary<string, string> Rejected)
{
    internal int Count => Batches.Sum(batch => batch.Members.Length);
    internal int Waiting => Batches.Where(b => b.Action == MovementAction.Wait).Sum(b => b.Members.Length);
    internal bool SameDepartures(DeparturePreview other) => Batches.Count == other.Batches.Count
        && Batches.Zip(other.Batches).All(pair => pair.First.Origin == pair.Second.Origin
            && pair.First.Action == pair.Second.Action && pair.First.Reason == pair.Second.Reason && pair.First.Members.SequenceEqual(pair.Second.Members));
}

internal sealed partial class StandingFleetController
{
    private sealed record Origin(PortElement? Port, TaskForce? Group, List<VesselEntity> Ships)
    {
        public string Name => Port?.Name ?? $"海上 · {Ships[0].vesselName}";
    }

    private sealed record Route(Origin Source, NativeVessels Ships, Move To, MapPath Full, MapPath ByTurn,
        Segments Segments);
    private sealed record RouteExecution(List<string> Accepted, List<string> Unverified, List<string> Errors);
    private readonly record struct RouteReceipt(bool Known, HashSet<IntPtr>? Members = null);

    internal DeparturePreview PreviewDeparture(string? fleetId, string[] ids, FleetDestination destination) =>
        PlanDeparture(fleetId, ids, destination, new List<Route>());

    private DeparturePreview PlanDeparture(string? fleetId, string[] ids, FleetDestination destination, List<Route> routes,
        bool automatic = false, SplitRouteCache? split = null, bool screenOnly = false,
        IReadOnlyDictionary<string, VesselEntity>? vessels = null)
    {
        var data = CampaignController.Instance?.CampaignData;
        if (!_ready || _pending.HasValue || (!automatic && !CanUsePanel()) || data?.Pointer != _campaign)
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

        var lines = new List<DepartureLine>();
        var batches = new List<DepartureBatch>();
        var rejected = new Dictionary<string, string>();
        var origins = new Dictionary<(string Key, bool Submarine), Origin>();
        foreach (var member in ids)
        {
            var vessel = vessels == null ? Catalog.Resolve(member) : vessels.GetValueOrDefault(member);
            if (OwnerOf(member) != fleetId || !vessel || vessel!.player?.Pointer != player.Pointer)
            {
                rejected[member] = "舰船归属或状态已变化";
                lines.Add(new(Catalog.Vessels.GetValueOrDefault(member)?.Name ?? "舰况待核对", 1, rejected[member], true));
                continue;
            }
            // 在途舰仍可保有母港引用，派令以当前特遣舰队为准。
            var group = vessel.IsInSea ? data!.GetTaskForce(vessel.SeaGroupId) : null;
            // 原版 IsSailing 只检查 SailingTo 海区，返修或入港后仍可能保留旧值。
            // 已确认在港时，普通移动和待令一律使用当前 PortLocation。
            var port = VesselCatalog.IsInPort(vessel) ? vessel.PortLocation : null;
            string? reason = null;
            string? wait = null;
            if (target && port?.Id == target!.Id)
            {
                batches.Add(new(port.Id, MovementAction.Docked, new[] { member }));
                lines.Add(new(vessel.vesselName, 1, "已在目的港"));
                continue;
            }
            if (group != null && (group.Controller?.Pointer != player.Pointer || !group.Vessels.Contains(vessel)))
                reason = "海上编队归属已变化";
            else
            {
                wait = MovementWaitReason(vessel, group);
                if (wait == null && group == null && !port)
                {
                    // 原版刚解除维修或战斗锁定时，编队和港口引用可能稍晚才就绪。
                    // 对已有待令继续等待，下一次检查从实际位置规划。
                    if (automatic) wait = "等待出发位置就绪";
                    else reason = "无可用出发点";
                }
            }
            if (wait != null && Catalog.Vessels[member].IsSubmarine && !target && BeyondSubRange(port ?? group?.OriginPort, end, vessel.Range()))
                reason = "超出潜艇航程";
            // 分港预览只为已有可用出发点的待令承诺泊位，锁定解除后仍从实际位置复核。
            if (wait != null && screenOnly && reason == null && split != null)
            {
                var start = group?.CurrentPosition() ?? (port ? port!.NearestNavmeshPoint : (Vector3?)null);
                if (start == null) reason = "无可用出发点";
                else if (split.Find(start.Value, end, player) == null) reason = "无可用航路";
            }
            if (reason != null)
            {
                rejected[member] = reason;
                lines.Add(new(vessel.vesselName, 1, reason, true));
                continue;
            }
            if (wait != null)
            {
                batches.Add(new(member, MovementAction.Wait, new[] { member }, wait));
                lines.Add(new(vessel.vesselName, 1, $"待执行（{wait}）"));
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
            var failure = PrepareRoute(key.Submarine, source, player, target, end, routes, out var action, out var turns, split, screenOnly);
            if ((automatic || split != null) && failure != null && source.Ships.Count > 1)
            {
                // 待令恢复或分港时，来自同一位置的舰艇可能合批超额。
                // 不能让本可单独行动的舰艇连带失败；仅在合批不成立时逐舰复核。
                foreach (var ship in source.Ships)
                {
                    var single = new Origin(source.Port, source.Group, new() { ship });
                    var singleFailure = PrepareRoute(key.Submarine, single, player, target, end, routes, out var singleAction, out var singleTurns, split, screenOnly);
                    AddResult(key.Key, single, singleFailure, singleAction, singleTurns);
                }
            }
            else AddResult(key.Key, source, failure, action, turns);
        }
        return new(batches, lines, rejected);

        void AddResult(string originKey, Origin source, string? failure, MovementAction action, int? turns)
        {
            string detail = failure ?? action switch
            {
                MovementAction.Docked => "已在目的港", MovementAction.SameCourse => "已在执行此令",
                MovementAction.Split => "分舰改航", MovementAction.Redirect => "编队改航", _ => "出港"
            };
            lines.Add(new(source.Name, source.Ships.Count, detail, failure != null));
            if (failure == null)
                batches.Add(new(originKey, action, source.Ships.Select(v => v.id.ToString()).ToArray(), Turns: turns));
            else foreach (var vessel in source.Ships) rejected[vessel.id.ToString()] = failure;
        }
    }

    private static string? MovementWaitReason(VesselEntity vessel, TaskForce? group)
    {
        if (vessel.DelayedForBattle || group?.GroupMovingToBattle == true || group?.GroupMovingFromBattle == true)
            return "等待战斗结束";
        if (group != null && (group.IsConvoyMission || !group.BusyForEvent.Equals(Il2CppSystem.Guid.Empty)))
            return "等待编队任务结束";
        return vessel.status switch
        {
            VesselEntity.Status.Normal or VesselEntity.Status.InSea => null,
            VesselEntity.Status.Mothballed => "待启用",
            _ => Ui.VesselStatusToString(vessel, true)
        };
    }

    private static string? PrepareRoute(bool submarine, Origin source, Player player, PortElement? target,
        Vector3 end, List<Route> routes, out MovementAction action, out int? turns, SplitRouteCache? cache, bool screenOnly,
        bool replan = false)
    {
        turns = null;
        var group = source.Group;
        bool split = group != null && group.Vessels.Count != source.Ships.Count;
        action = group == null ? MovementAction.Sail : split ? MovementAction.Split : MovementAction.Redirect;
        // 重发已在执行的航令无须再次拆队。海点和同处的港口必须区分，后者要执行入港。
        if (!replan && group != null && AlreadyOnCourse(group, target, end, splitReturn: cache != null))
        {
            action = MovementAction.SameCourse;
            if (cache != null) turns = Math.Max(1, group.Path.Count - group.CurrentPositionIndex - 1);
            return null;
        }

        if (submarine)
        {
            if (source.Ships.Count > player.GetSubsMaxGroupSize()) return "超过潜艇编队上限";
            // 原版对海面目的地按出发港/海上编队的原始基地判定活动半径。连续改令不能延伸半径。
            var home = source.Port ?? group?.OriginPort;
            if (!target && BeyondSubRange(home, end, source.Ships.Average(v => v.Range()))) return "超出潜艇航程";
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
        var full = cache == null ? FindMovePath(start, end, player) : cache.Find(start, end, player);
        if (full == null) return "无可用航路";
        if (screenOnly) return null;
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
        else
        {
            // 每个原版编队单独持有可变航路。缓存只在预览里公用这段原始几何。
            if (cache != null)
            {
                var copy = new MapPath(full.Count);
                for (int i = 0; i < full.Count; i++) copy.Add(full[i]);
                full = copy;
            }
            byTurn = Pathfinding.SimplifiedPath(full, speed, out segments, out _);
        }
        if (byTurn == null || byTurn.Count < 2 || segments == null) return "无可用航段";
        turns = segments.Count;
        routes.Add(new(source, ships, target ? Move.Port(target!) : Move.Position(end), full, byTurn, segments));
        return null;
    }

    private static MapPath? FindMovePath(Vector3 start, Vector3 end, Player player)
    {
        var full = Pathfinding.Find(start, end, out bool reachable, player, false);
        return reachable && full is { Count: > 0 } ? full : null;
    }

    private static bool AlreadyOnCourse(TaskForce group, PortElement? target, Vector3 end, bool splitReturn)
    {
        if (group.PathInvalid) return false;
        bool hasPath = group.Path is { Count: > 0 };
        // 原版可能只写完目标字段就出错。已有航程的实际终点也要能到达目标导航点。
        if (target)
            return hasPath && (splitReturn ? ActiveArrival(group) : group.To)?.Id == target!.Id
                && Near(group.DestinationPosition(), end);
        if (group.To) return false;
        return hasPath && group.IsMoving()
            ? SameRoutePoint(group.ToPosition, end) && Near(group.DestinationPosition(), end)
            : Near(group.CurrentPosition(), end);
    }

    private static bool BeyondSubRange(PortElement? home, Vector3 end, float range)
    {
        if (!home) return false;
        var delta = end - home!.WorldCoord;
        delta.x = WrappedX(delta.x);
        return !(delta.magnitude <= CampaignController.Instance.GetSubmarinesMoveDistanceLimit(true, range));
    }

    private static TaskForce? ApplyRoute(Route route)
    {
        var source = route.Source;
        var old = source.Group;
        // 同一编队的其他待令可能刚刚拆走一批舰。按执行当刻的成员数决定是否沿用原队。
        if (old != null && old.Vessels.Count == route.Ships.Count)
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

        // 确认前不写待令。原版已接受的舰移除旧令，仍需等待的舰用新目标覆盖旧目标。
        // 已知不可执行的舰在预览中单列，本次确认不会替它接受新令。
        var execution = ExecuteRoutes(current, routes, destination);
        RecordExecution(fleet, destination, wholeFleet, execution);
        foreach (var batch in current.Batches.Where(b => b.Action == MovementAction.Wait))
            foreach (var member in batch.Members)
            {
                _orders[member] = new(destination, fleetId, wholeFleet, batch.Reason!);
                // 玩家也可以在送修后才显式改令，此时原版旧队标记可能还在。
                if (Catalog.Resolve(member) is { isRepairing: true } ship)
                    ship.ReturnAfterRepairToGroup = Il2CppSystem.Guid.Empty;
            }
        int sent = execution.Accepted.Count, unverified = execution.Unverified.Count;
        int merged = wholeFleet ? MergeCoincidentGroups(execution.Accepted, destination) : 0;
        if (wholeFleet && sent + current.Waiting > 0) fleet!.ReturnTarget = destination;
        _nextRefresh = 0;
        Report($"「{fleet?.Name ?? "未编组"}」{sent} 艘已执行，{current.Waiting} 艘待执行，{ids.Length - sent - current.Waiting - unverified} 艘未接令。"
            + ReceiptNotice(unverified) + (merged > 0 ? $" 已归并 {merged} 支同航程编队。" : "")
            + string.Join(" · ", execution.Errors));
        return true;
    }

    private RouteExecution ExecuteRoutes(DeparturePreview current, List<Route> routes, FleetDestination destination)
    {
        var result = new RouteExecution(current.Batches.Where(b => b.Action is MovementAction.Docked or MovementAction.SameCourse)
            .SelectMany(b => b.Members).ToList(), new(), new());
        if (routes.Count == 0) return result;
        var data = CampaignController.Instance.CampaignData;
        var player = G.ui.GetPlayer();
        // 先保存所有批次的 GUID 和名称。原版开始写入后，后续批次仍可用这份快照对账。
        var batches = routes.Select(route => (Route: route, Name: route.Source.Name,
            Ships: route.Source.Ships.Select(vessel => (Id: vessel.id.ToString(), Vessel: vessel)).ToArray())).ToArray();
        foreach (var (route, name, ships) in batches)
        {
            string? returnedGroup = null;
            try
            {
                returnedGroup = ApplyRoute(route)?.Id.ToString();
            }
            catch (Exception ex)
            {
                _mod.LoggerInstance.Warning($"[Fleet] Apply route from {name}: {ex}");
            }

            // 原版先写入编队与航程，再刷新地图。调用中途异常时仍按已生效的逐舰结果记账。
            var groups = new Dictionary<string, RouteReceipt>(StringComparer.Ordinal);
            int rejected = 0;
            foreach (var (id, vessel) in ships)
            {
                try
                {
                    if (!vessel || vessel.player is not { } owner)
                        result.Unverified.Add(id);
                    else if (owner.Pointer != player.Pointer)
                        rejected++;
                    else if (!vessel.IsInSea)
                    {
                        var actualPort = vessel.PortLocation;
                        if (!actualPort) result.Unverified.Add(id);
                        else if (destination.PortId is { } port && actualPort!.Id == port) result.Accepted.Add(id);
                        else rejected++;
                    }
                    else
                    {
                        var groupId = vessel.SeaGroupId;
                        string key = groupId.ToString();
                        if (!groups.TryGetValue(key, out var receipt))
                        {
                            receipt = ReadRouteReceipt(data, player, groupId, route.ByTurn, destination, key != returnedGroup);
                            groups.Add(key, receipt);
                        }
                        if (!receipt.Known) result.Unverified.Add(id);
                        else if (receipt.Members?.Contains(vessel.Pointer) == true) result.Accepted.Add(id);
                        else rejected++;
                    }
                }
                catch (Exception ex)
                {
                    result.Unverified.Add(id);
                    _mod.LoggerInstance.Warning($"[Fleet] Verify receipt for {id}: {ex}");
                }
            }
            if (rejected > 0) result.Errors.Add($"{name} · {rejected} 艘未接令");
        }
        return result;
    }

    private RouteReceipt ReadRouteReceipt(CampaignController.Data data, Player player, Il2CppSystem.Guid groupId,
        MapPath planned, FleetDestination destination, bool verifyAllPoints)
    {
        try
        {
            if (data.GetTaskForce(groupId) is not { } group || group.Controller is not { } owner
                || group.Vessels is not { } members) return default;
            if (owner.Pointer != player.Pointer || group.PathInvalid || group.Path is not { Count: > 0 } actual)
                return new(true);
            bool targetMatches = destination.PortId is { } port ? group.To?.Id == port
                : !group.To && SameRoutePoint(group.ToPosition, new(destination.X, destination.Y, destination.Z));
            if (!targetMatches || actual.Count != planned.Count || !SameRoutePoint(actual[actual.Count - 1], planned[planned.Count - 1]))
                return new(true);
            // BaseMoveShips 复制每回合航段。异常或返回编队不一致时逐点回查，排除仍在执行的旧航程。
            if (verifyAllPoints)
                for (int i = 0; i < actual.Count - 1; i++)
                    if (!SameRoutePoint(actual[i], planned[i])) return new(true);

            var pointers = new HashSet<IntPtr>();
            for (int i = 0; i < members.Count; i++)
                if (members[i] is { } member && member) pointers.Add(member.Pointer);
            return new(true, pointers);
        }
        catch (Exception ex)
        {
            _mod.LoggerInstance.Warning($"[Fleet] Verify route for task force {groupId}: {ex}");
            return default;
        }
    }

    private static string ReceiptNotice(int unverified) => unverified > 0 ? $" {unverified} 艘接令待核对。" : "";

    private void RecordExecution(StandingFleet? fleet, FleetDestination destination, bool whole, RouteExecution execution,
        string? splitCenterId = null)
    {
        foreach (var member in execution.Accepted)
        {
            _orders.Remove(member);
            if (fleet != null) fleet.Voyages[member] = new(destination, whole, splitCenterId);
        }
        foreach (var member in execution.Unverified)
            if (_orders.TryGetValue(member, out var order) && !order.ReceiptUnverified)
            {
                // 可能已有新航程。保留旧令供玩家核对，挂起自动执行，避免旧目标覆盖新航程。
                _orders[member] = order with { NeedsNewOrder = true, ReceiptUnverified = true, Reason = "原版接令状态待核对" };
                Revision++;
            }
    }

    private static float WrappedX(float dx) => Mathf.Min(Mathf.Abs(dx), Mathf.Abs(CampaignMap.mapWidth - Mathf.Abs(dx)));

    private static bool SameRoutePoint(Vector3 point, Vector3 goal)
    {
        const float tolerance = .0001f;
        return WrappedX(point.x - goal.x) <= tolerance && Mathf.Abs(point.y - goal.y) <= tolerance
            && Mathf.Abs(point.z - goal.z) <= tolerance;
    }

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
