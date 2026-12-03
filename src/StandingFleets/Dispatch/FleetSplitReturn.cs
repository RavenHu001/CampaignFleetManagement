using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using MapPath = Il2CppSystem.Collections.Generic.List<UnityEngine.Vector3>;
using TaskForce = Il2Cpp.CampaignController.TaskForce;

namespace CampaignFleetManagement;

internal sealed record SplitReturnPort(FleetDestination Destination, SplitReturnAllocation.Port Load,
    DeparturePreview Departure, double AssignedTonnage, double Added, int Overflow,
    double Redirected = 0, double ReplacedReservations = 0)
{
    internal double RemainingInbound => Load.Inbound - Redirected;
    internal double RemainingReserved => Load.Reserved - ReplacedReservations;
    internal double ExpectedOccupancy => Load.Docked + RemainingInbound + RemainingReserved + Added;
    internal double Balance => Load.Capacity - ExpectedOccupancy;
    internal int Arriving => Departure.Batches.Where(batch => batch.Action != MovementAction.Docked)
        .Sum(batch => batch.Members.Length);
}

internal sealed record SplitReturnPreview(IReadOnlyList<SplitReturnPort> Ports, IReadOnlyDictionary<string, string> Rejected)
{
    internal int Count => Ports.Sum(port => port.Departure.Count);
    internal int Waiting => Ports.Sum(port => port.Departure.Waiting);
    internal bool StillMatches(SplitReturnPreview shown) => Ports.Count == shown.Ports.Count
        && Ports.Zip(shown.Ports).All(pair => pair.First.Destination == pair.Second.Destination
            && pair.First.Load == pair.Second.Load && pair.First.AssignedTonnage == pair.Second.AssignedTonnage
            && pair.First.Added == pair.Second.Added && pair.First.Redirected == pair.Second.Redirected
            && pair.First.ReplacedReservations == pair.Second.ReplacedReservations
            && pair.First.Overflow == pair.Second.Overflow && pair.First.Departure.SameDepartures(pair.Second.Departure)
            && pair.First.Departure.Batches.Select(b => b.Turns).SequenceEqual(pair.Second.Departure.Batches.Select(b => b.Turns)))
        && Rejected.Count == shown.Rejected.Count
        && Rejected.All(entry => shown.Rejected.GetValueOrDefault(entry.Key) == entry.Value);
}

internal sealed partial class StandingFleetController
{
    // 每次选定中心港建立一份会话缓存。航路按原版导航点和方向区分，分段随派令批次另算。
    internal sealed class SplitRouteCache
    {
        private readonly Dictionary<(Vector3 Start, Vector3 End), MapPath?> _paths = new();
        private readonly Dictionary<(Vector3 Start, Vector3 End), float> _kilometers = new();
        private string[]? _ports;
        private long _turn;

        internal void Bind(long turn, IEnumerable<string> portIds)
        {
            var ports = portIds.OrderBy(id => id, StringComparer.Ordinal).ToArray();
            if (_turn == turn && _ports != null && _ports.SequenceEqual(ports)) return;
            _turn = turn;
            _ports = ports;
            _paths.Clear();
            _kilometers.Clear();
        }

        internal bool Prime(Vector3 start, Vector3 end, Player player)
        {
            if (_paths.ContainsKey((start, end))) return false;
            _paths.Add((start, end), FindMovePath(start, end, player));
            return true;
        }

        internal MapPath? Find(Vector3 start, Vector3 end, Player player)
        {
            Prime(start, end, player);
            return _paths[(start, end)];
        }

        internal float Km(Vector3 start, Vector3 end, Player player)
        {
            if (_kilometers.TryGetValue((start, end), out float km)) return km;
            var full = Find(start, end, player);
            float length = full == null ? float.PositiveInfinity : 0;
            // 原版逐段累计长度，然后按航速切分。预览港间距离时只需一段，原版接缝处理照常生效。
            if (full is { Count: > 1 }) Pathfinding.SimplifiedPath(full, float.MaxValue, out _, out length);
            km = length * CampaignMap.UnityDistanceToWorldKmMultiplier;
            _kilometers.Add((start, end), km);
            return km;
        }
    }

    internal static bool OwnsSplitPort(PortElement? port, Player player) => port && player != null
        && port!.CurrentProvince?.ControllerPlayer?.Pointer == player.Pointer;

    private static FleetDestination SplitDestination(PortElement port) =>
        new(port.WorldCoord.x, port.WorldCoord.y, port.WorldCoord.z, port.Id);

    private static PortElement? ActiveArrival(TaskForce group) => group.To && !group.PathInvalid
        && group.Path is { Count: > 0 } && group.IsMoving() ? group.To : null;

    private readonly Dictionary<string, string> _splitOverflowWarnings = new(StringComparer.Ordinal);
    internal string? SplitOverflowWarning(string fleetId) => _splitOverflowWarnings.GetValueOrDefault(fleetId);

    private void RefreshSplitOverflow(CampaignController.Data data, Player player)
    {
        var assigned = new Dictionary<string, (string Fleet, string Port)>(StringComparer.Ordinal);
        foreach (var fleet in Fleets)
            foreach (var (id, voyage) in fleet.Voyages)
                if (voyage.SplitCenterId != null && voyage.Destination.PortId is { } port)
                    assigned[id] = (fleet.Id, port);
        var arrivals = new List<(string Fleet, PortElement Port)>();
        if (assigned.Count > 0)
        {
            var groups = data.TaskForces;
            for (int index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                if (group?.Controller?.Pointer != player.Pointer || ActiveArrival(group) is not { } port
                    || !OwnsSplitPort(port, player)) continue;
                var members = group.Vessels;
                for (int i = 0; i < members.Count; i++)
                {
                    var ship = members[i];
                    if (ship && assigned.TryGetValue(ship.id.ToString(), out var voyage) && voyage.Port == port.Id)
                        arrivals.Add((voyage.Fleet, port));
                }
            }
        }
        var warnings = new Dictionary<string, string>(StringComparer.Ordinal);
        if (arrivals.Count > 0)
        {
            var loads = ReadSplitOccupancy(data, arrivals.Select(entry => entry.Port).DistinctBy(port => port.Id));
            foreach (var fleet in arrivals.ToLookup(entry => entry.Fleet, entry => entry.Port))
            {
                var risks = fleet.DistinctBy(port => port.Id)
                    .Select(port => (port.Name, Excess: loads[port.Id].Occupied - port.GetPortCapacity()))
                    .Where(port => port.Excess > 0).OrderByDescending(port => port.Excess).ToArray();
                if (risks.Length == 0) continue;
                var first = risks[0];
                warnings[fleet.Key] = $"{first.Name}预计超载 {first.Excess:N0} 吨"
                    + (risks.Length > 1 ? $" · 共 {risks.Length} 港" : "");
            }
        }
        if (_splitOverflowWarnings.Count == warnings.Count
            && warnings.All(entry => _splitOverflowWarnings.GetValueOrDefault(entry.Key) == entry.Value)) return;
        _splitOverflowWarnings.Clear();
        foreach (var entry in warnings) _splitOverflowWarnings.Add(entry.Key, entry.Value);
        Revision++;
    }

    private sealed class SplitPortOccupancy
    {
        internal readonly HashSet<string> DockedVessels = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, double> Arrivals = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, double> Reservations = new(StringComparer.Ordinal);
        internal double Docked, Inbound;
        internal double Occupied => Docked + Inbound + Reservations.Values.Sum();

        internal bool AlreadyCounted(string id) => AlreadyPresentOrArriving(id) || Reservations.ContainsKey(id);
        internal bool AlreadyPresentOrArriving(string id) => DockedVessels.Contains(id) || Arrivals.ContainsKey(id);

        internal (double Inbound, double Reserved) ReplacedBy(string port,
            IReadOnlyDictionary<string, (string Port, MovementAction Action)> assignments)
        {
            double inbound = 0, reserved = 0;
            foreach (var (id, tons) in Arrivals)
                if (assignments.TryGetValue(id, out var target) && target.Port != port
                    && target.Action is MovementAction.Redirect or MovementAction.Split or MovementAction.Sail)
                    inbound += tons;
            foreach (var (id, tons) in Reservations)
                if (assignments.TryGetValue(id, out var target) && target.Port != port)
                    reserved += tons;
            return (inbound, reserved);
        }
    }

    private static Dictionary<string, (string Port, MovementAction Action)> SplitAssignments(IEnumerable<SplitReturnPort> ports) =>
        ports.SelectMany(port => port.Departure.Batches.SelectMany(batch =>
            batch.Members.Select(id => (Id: id, Target: (port.Load.Id, batch.Action)))))
            .ToDictionary(entry => entry.Id, entry => entry.Target, StringComparer.Ordinal);

    private static Dictionary<string, PortElement> SplitPorts(Player player)
    {
        var result = new Dictionary<string, PortElement>(StringComparer.Ordinal);
        var provinces = player.provincesWithPort;
        for (int index = 0; index < provinces.Count; index++)
        {
            var ports = provinces[index]?.Ports;
            if (ports == null) continue;
            for (int offset = 0; offset < ports.Count; offset++)
            {
                var port = ports[offset];
                if (OwnsSplitPort(port, player)) result.TryAdd(port.Id, port);
            }
        }
        return result;
    }

    private Dictionary<string, SplitPortOccupancy> ReadSplitOccupancy(CampaignController.Data data,
        IEnumerable<PortElement> ports)
    {
        var result = new Dictionary<string, SplitPortOccupancy>(StringComparer.Ordinal);
        var counted = new HashSet<string>(StringComparer.Ordinal);
        var campaign = CampaignController.Instance;
        foreach (var port in ports)
        {
            var load = new SplitPortOccupancy { Docked = campaign.GetPortVesselsWeight(port) };
            // 原版重量读取同一份 VesselsInPort 字典。预定完工港只写在船上，和实际登记分开。
            if (data.VesselsInPort.TryGetValue(port, out var docked))
                for (int i = 0; i < docked.Count; i++)
                {
                    var ship = docked[i];
                    if (!ship) continue;
                    var id = ship.id.ToString();
                    if (ship.isBuilding || !load.DockedVessels.Add(id)) load.Docked -= ship.Tonnage();
                    else counted.Add(id);
                }
            load.Docked = Math.Max(0, load.Docked);
            result.Add(port.Id, load);
        }

        var groups = data.TaskForces;
        for (int i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            var port = group == null ? null : ActiveArrival(group);
            if (!port || !result.TryGetValue(port!.Id, out var load)) continue;
            var members = group!.Vessels;
            for (int s = 0; s < members.Count; s++)
            {
                var vessel = members[s];
                if (!vessel || !vessel.IsInSea || !vessel.SeaGroupId.Equals(group.Id) || vessel.isBuilding) continue;
                var id = vessel.id.ToString();
                if (!counted.Add(id)) continue;
                double tons = vessel.Tonnage();
                load.Arrivals.Add(id, tons);
                load.Inbound += tons;
            }
        }

        foreach (var (id, order) in _orders)
        {
            if (order.SplitCenterId == null || order.NeedsNewOrder || order.ReceiptUnverified || order.FleetId != OwnerOf(id)
                || order.Destination.PortId is not { } target || !result.TryGetValue(target, out var load)
                || !Catalog.Vessels.TryGetValue(id, out var ship) || load.AlreadyCounted(id)) continue;
            // 已有异港在途的舰在旧港维持占用，直到实际改航。若同时有确认待令，新港也要保留其泊位。
            load.Reservations.Add(id, ship.PortTonnage);
        }
        return result;
    }

    private (CampaignController.Data Data, Player Player) RequireSplitFleet(string fleetId, string[] ids)
    {
        var context = RequireCommandContext();
        if (_roster.Find(fleetId) is not { } fleet || !ids.SequenceEqual(fleet.Members))
            throw new InvalidOperationException("舰队成员已变化，请重新选择整队。");
        if (!CampaignMap.CanMoveShips(context.Player)) throw new InvalidOperationException("当前玩家无法调遣舰船。");
        return context;
    }

    // null 表示查询进度。界面按帧推进，整轮预览生成前不执行任何移动或预留。
    internal IEnumerable<SplitReturnPreview?> PreviewSplitReturn(string fleetId, string[] ids, string centerId, int kilometers,
        SplitReturnStrategy strategy, SplitRouteCache cache)
    {
        var (data, player) = RequireSplitFleet(fleetId, ids);
        var ports = SplitPorts(player);
        if (!ports.TryGetValue(centerId, out var center)) throw new InvalidOperationException("请选择当前由本国控制的港口。");
        var scale = CampaignMap.UnityDistanceToWorldKmMultiplier;
        if (kilometers > 0 && (!(scale > 0) || !float.IsFinite(scale)))
            throw new InvalidOperationException("原版航程换算系数尚未就绪。");
        cache.Bind(_turn, ports.Keys);

        var candidates = new Dictionary<string, (PortElement Port, float Km)>(StringComparer.Ordinal) { [centerId] = (center, 0) };
        if (kilometers > 0)
            foreach (var (id, port) in ports)
            {
                if (id == centerId) continue;
                var from = center.NearestNavmeshPoint;
                var to = port.NearestNavmeshPoint;
                bool queried = cache.Prime(from, to, player);
                float distance = cache.Km(from, to, player);
                if (distance <= kilometers && float.IsFinite(distance)) candidates.Add(id, (port, distance));
                if (queried) yield return null;
            }

        var members = new Dictionary<string, VesselEntity>(StringComparer.Ordinal);
        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        if (CampaignVessels.Owned(data, player) is { } owned)
            for (int i = 0; i < owned.Count && members.Count < wanted.Count; i++)
            {
                var ship = owned[i];
                if (!VesselCatalog.IsOwnedInService(ship, player)) continue;
                var id = ship.id.ToString();
                if (wanted.Contains(id)) members[id] = ship;
            }

        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        var starts = new HashSet<Vector3>();
        foreach (var (id, ship) in members)
        {
            if (VesselCatalog.IsInPort(ship))
            {
                var port = ship.PortLocation;
                if (candidates.ContainsKey(port.Id)) kept.Add(id, port.Id);
                else starts.Add(port.NearestNavmeshPoint);
            }
            else if (ship.IsInSea && data.GetTaskForce(ship.SeaGroupId) is { } group) starts.Add(group.CurrentPosition());
        }

        var moved = ids.Where(id => !kept.ContainsKey(id)).ToArray();
        var options = moved.ToDictionary(id => id, _ => new List<string>());
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        if (moved.Length > 0)
            foreach (var (id, (port, _)) in candidates)
            {
                foreach (var start in starts)
                    if (cache.Prime(start, port.NearestNavmeshPoint, player)) yield return null;
                var screen = PlanDeparture(fleetId, moved, SplitDestination(port), new(), split: cache,
                    screenOnly: true, vessels: members);
                foreach (var batch in screen.Batches)
                    foreach (var ship in batch.Members) options[ship].Add(id);
                if (id == centerId)
                    foreach (var entry in screen.Rejected) reasons[entry.Key] = entry.Value;
                yield return null;
            }

        var load = ReadSplitOccupancy(data, candidates.Values.Select(entry => entry.Port));
        var stats = candidates.Values.Select(entry =>
        {
            var port = entry.Port;
            var used = load[port.Id];
            return new SplitReturnAllocation.Port(port.Id, entry.Km, port.GetPortCapacity(), used.Docked, used.Inbound, used.Reservations.Values.Sum());
        }).ToDictionary(port => port.Id, StringComparer.Ordinal);
        var eligible = moved.Where(id => options[id].Count != 0).Select(id =>
        {
            double tons = members[id].Tonnage();
            return new SplitReturnAllocation.Ship(id, tons, options[id].Select(port =>
                new SplitReturnAllocation.Option(stats[port], load[port].AlreadyCounted(id) ? 0 : tons)).ToArray());
        });
        var placement = SplitReturnAllocation.Distribute(eligible, centerId, strategy);
        var placementsByPort = placement.ToLookup(p => p.Option.Port.Id, StringComparer.Ordinal);
        var assigned = placement.ToDictionary(p => p.Ship.Id, p => p.Option.Port.Id, StringComparer.Ordinal);
        foreach (var (id, port) in kept) assigned.Add(id, port);
        var byPort = ids.Where(assigned.ContainsKey).ToLookup(id => assigned[id]);
        var rejected = ids.Where(id => !assigned.ContainsKey(id)).ToDictionary(id => id,
            id => reasons.GetValueOrDefault(id) ?? "周边港余量不足，且无法到达中心港", StringComparer.Ordinal);

        var review = new List<SplitReturnPort>();
        foreach (var port in stats.Values.OrderBy(p => p.Id != centerId).ThenBy(p => p.Km).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            var destination = SplitDestination(candidates[port.Id].Port);
            var ships = byPort[port.Id].ToArray();
            var departure = ships.Length == 0 ? new(new(), new(), new()) : PlanDeparture(fleetId, ships, destination,
                new(), split: cache, vessels: members);
            foreach (var entry in departure.Rejected) rejected[entry.Key] = entry.Value;
            var valid = placementsByPort[port.Id].Where(p => !departure.Rejected.ContainsKey(p.Ship.Id)).ToArray();
            double assignedTonnage = departure.Batches.SelectMany(batch => batch.Members)
                .Distinct(StringComparer.Ordinal).Sum(id => (double)members[id].Tonnage());
            review.Add(new(destination, port, departure, assignedTonnage, valid.Sum(p => p.Option.Added), valid.Count(p => p.Overflow)));
            if (ships.Length > 0) yield return null;
        }
        // 分配时仍用当前可用港容。预计结果只替换本次确实安排上的舰艇旧占用。
        // 待执行舰若仍沿旧航路行驶，旧在途保留。真正接令后由原版航程和待令记录更新。
        var assignments = SplitAssignments(review);
        for (int i = 0; i < review.Count; i++)
        {
            var port = review[i];
            var (inbound, reserved) = load[port.Load.Id].ReplacedBy(port.Load.Id, assignments);
            review[i] = port with { Redirected = inbound, ReplacedReservations = reserved };
        }
        yield return new SplitReturnPreview(review, rejected);
    }

    internal bool DispatchSplitReturn(string fleetId, string[] ids, string centerId, SplitReturnPreview plan, SplitRouteCache cache)
    {
        var (data, player) = RequireSplitFleet(fleetId, ids);
        var fleet = _roster.Find(fleetId)!;
        var currentPorts = SplitPorts(player);
        if (plan.Ports.Any(port => !currentPorts.ContainsKey(port.Load.Id))) return false;
        var currentLoads = ReadSplitOccupancy(data, plan.Ports.Select(port => currentPorts[port.Load.Id]));
        var assignments = SplitAssignments(plan.Ports);
        // 分帧复核显示完成后，再确认港容与预留仍是同一份数据，随后才开始写入。
        foreach (var port in plan.Ports)
        {
            var shown = port.Load;
            var current = currentLoads[shown.Id];
            var (inbound, reserved) = current.ReplacedBy(shown.Id, assignments);
            if (shown.Capacity != currentPorts[shown.Id].GetPortCapacity() || shown.Docked != current.Docked
                || shown.Inbound != current.Inbound || shown.Reserved != current.Reservations.Values.Sum()
                || inbound != port.Redirected || reserved != port.ReplacedReservations) return false;
        }
        int sent = 0, waiting = 0, unverified = 0;
        var errors = new List<string>();
        var routed = new List<(FleetDestination Destination, List<string> Ships)>();
        foreach (var port in plan.Ports.Where(port => port.Departure.Count > 0))
        {
            if (!CampaignMap.PortsDb.PortById.TryGetValue(port.Load.Id, out var currentPort) || !OwnsSplitPort(currentPort, player))
            {
                errors.Add($"{port.Load.Id} 已不可用");
                continue;
            }

            try
            {
                // 前一个港的派令可能已经拆分原海上编队。此处用实际剩余成员重新组批。
                var ships = port.Departure.Batches.SelectMany(batch => batch.Members).ToArray();
                var routes = new List<Route>();
                var live = PlanDeparture(fleetId, ships, port.Destination, routes, split: cache);
                var execution = ExecuteRoutes(live, routes, port.Destination);
                RecordExecution(fleet, port.Destination, true, execution, centerId);
                errors.AddRange(execution.Errors);
                errors.AddRange(live.Rejected.Select(entry => $"{Catalog.Vessels.GetValueOrDefault(entry.Key)?.Name ?? entry.Key} · {entry.Value}"));
                sent += execution.Accepted.Count;
                unverified += execution.Unverified.Count;
                if (execution.Accepted.Count > 0) routed.Add((port.Destination, execution.Accepted));
                foreach (var batch in live.Batches.Where(batch => batch.Action == MovementAction.Wait))
                    foreach (var id in batch.Members)
                    {
                        _orders[id] = new(port.Destination, fleetId, true, batch.Reason!, SplitCenterId: centerId);
                        waiting++;
                        if (Catalog.Resolve(id) is { isRepairing: true } ship)
                            ship.ReturnAfterRepairToGroup = Il2CppSystem.Guid.Empty;
                    }
            }
            catch (Exception error)
            {
                errors.Add($"{currentPort.Name} · {error.Message}");
                _mod.LoggerInstance.Warning($"[Fleet] Split return to {port.Load.Id}: {error}");
            }
        }
        // 先让所有异港批次完成拆分，再按各目的港归并此时完整可合的编队。
        int merged = routed.Sum(batch => MergeCoincidentGroups(batch.Ships, batch.Destination));
        if (sent + waiting > 0) fleet.ReturnTarget = null;
        _nextRefresh = 0;
        Report($"「{fleet.Name}」智能归港 · 已接令 {sent} 艘 · 待执行 {waiting} 艘 · 未接令 {ids.Length - sent - waiting - unverified} 艘。"
            + ReceiptNotice(unverified) + (merged > 0 ? $" 已归并 {merged} 支同航程编队。" : "") + string.Join(" · ", errors));
        return true;
    }

    // null 表示可以沿用原批次。仅在周边港容量变小、且确有舰艇要发出时拆出可执行子集。
    private string[]? CheckSplitWaitingPorts(string center, FleetDestination destination, DeparturePreview preview, List<Route> routes)
    {
        if (destination.PortId is not { } target || !CampaignMap.PortsDb.PortById.TryGetValue(target, out var port)
            || !OwnsSplitPort(port, G.ui.GetPlayer()))
            throw new InvalidOperationException("该分港目的港已不可用，请重新下令。");
        if (routes.Count == 0 || target == center) return null;
        var load = ReadSplitOccupancy(CampaignController.Instance.CampaignData, new[] { port })[target];
        double free = port.GetPortCapacity() - load.Occupied;
        var ready = routes.SelectMany(route => route.Source.Ships)
            .DistinctBy(vessel => vessel.id.ToString(), StringComparer.Ordinal)
            .Select(vessel => (Id: vessel.id.ToString(), Tons: (double)vessel.Tonnage())).ToArray();
        if (free >= ready.Where(ship => !load.AlreadyCounted(ship.Id)).Sum(ship => ship.Tons)) return null;
        foreach (var ship in ready) free += load.Reservations.GetValueOrDefault(ship.Id);
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ship in ready)
        {
            double added = load.AlreadyPresentOrArriving(ship.Id) ? 0 : ship.Tons;
            if (added == 0 || added <= free)
            {
                free -= added;
                allowed.Add(ship.Id);
            }
            else SetWaiting(ship.Id, "等待目的港腾出容量", false);
        }
        // 同一预览中的已在港或已在途舰也要正常结清原待令。
        return preview.Batches.SelectMany(batch => batch.Action is MovementAction.Docked or MovementAction.SameCourse
            ? batch.Members : batch.Members.Where(allowed.Contains)).ToArray();
    }
}
