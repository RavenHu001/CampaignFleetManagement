using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;

namespace CampaignFleetManagement;

internal sealed partial class StandingFleetController
{
    private Dictionary<string, DeferredMove> _orders = new();
    internal DeferredMove? OrderFor(string id) => _orders.GetValueOrDefault(id);

    internal bool ToggleRepairReturn(string fleetId) => Change(() =>
    {
        var fleet = _roster.Find(fleetId) ?? throw new InvalidOperationException("舰队已解散。");
        fleet.ReturnAfterRepair = !fleet.ReturnAfterRepair;
        if (!fleet.ReturnAfterRepair)
            foreach (var (id, order) in _orders.ToArray())
                if (order.RepairReturn && order.FleetId == fleetId) CancelRepairOrder(id);
        return fleet.ReturnAfterRepair ? "已开启修后自动归队。" : "已关闭修后自动归队。";
    });

    private void CancelRepairOrder(string id)
    {
        _orders.Remove(id);
        Revision++;
    }

    internal bool CancelOrder(string id) => Change(() =>
        _orders.Remove(id) ? "已撤销该舰待令。" : "该舰已没有待令。");

    internal bool HasFleetOrder(StandingFleet fleet) =>
        fleet.ReturnTarget != null || fleet.Voyages.Values.Any(voyage => voyage.SplitCenterId != null)
        || _orders.Values.Any(order => IsFleetOrder(order, fleet.Id)) || ActiveFleetVoyages(fleet).Any();

    private static bool IsFleetOrder(DeferredMove order, string fleetId) =>
        (order.WholeFleet || order.RepairReturn) && order.FleetId == fleetId;

    internal bool CancelFleetOrder(string fleetId) => Change(() =>
    {
        var fleet = _roster.Find(fleetId) ?? throw new InvalidOperationException("舰队已解散。");
        var (stopped, remaining, reason) = StopFleetVoyages(fleet);
        fleet.ReturnTarget = null;
        foreach (var (id, voyage) in fleet.Voyages.ToArray())
            if (voyage.SplitCenterId != null) fleet.Voyages[id] = voyage with { SplitCenterId = null };
        var waiting = _orders.Where(entry => IsFleetOrder(entry.Value, fleetId)).Select(entry => entry.Key).ToArray();
        foreach (var id in waiting) _orders.Remove(id);
        _nextRefresh = 0;
        return $"已撤令 · 已停航 {stopped} 艘 · 已撤待令 {waiting.Length} 艘"
            + (remaining > 0 ? $" · 仍在途 {remaining} 艘（{reason}）" : "");
    });

    private void RemoveDepartedOrders()
    {
        foreach (var (id, order) in _orders.ToArray())
            if (!Catalog.Vessels.ContainsKey(id) || ((order.WholeFleet || order.RepairReturn) && OwnerOf(id) != order.FleetId))
            {
                _orders.Remove(id);
                Revision++;
            }
    }

    private void SetWaiting(string id, string reason, bool blocked)
    {
        var order = _orders[id];
        if (order.ReceiptUnverified || (order.Reason == reason && order.NeedsNewOrder == blocked)) return;
        _orders[id] = order with { Reason = reason, NeedsNewOrder = blocked };
        Revision++;
    }

    // 仅由战役稳定后的低频刷新调用。以当前归属和位置组批，单舰显式令随舰，
    // 整队派生的待令在成员转隶时作废。成功派发只更新各舰航程，不回写整队目标。
    private void ProcessDeferredMoves()
    {
        if (_orders.Count == 0 || !CampaignMap.Instance || !CampaignMap.CanMoveShips(G.ui.GetPlayer())) return;
        RemoveDepartedOrders();
        // 普通修后归队跟随舰队目标，分港待令保留各舰确认过的港口。
        // 接令待核对的旧令保留到显式下令或撤销，即使智能归港清除了整队归队点。
        foreach (var (id, order) in _orders.Where(e => e.Value.RepairReturn && !e.Value.ReceiptUnverified).ToArray())
        {
            var fleet = _roster.Find(order.FleetId!);
            if (fleet?.ReturnAfterRepair != true || (order.SplitCenterId == null && fleet.ReturnTarget == null))
                CancelRepairOrder(id);
            else if (order.SplitCenterId == null && order.Destination != fleet.ReturnTarget)
            {
                _orders[id] = order with { Destination = fleet.ReturnTarget!, NeedsNewOrder = false };
                Revision++;
            }
        }
        var batches = _orders.Where(entry => !entry.Value.NeedsNewOrder && !entry.Value.ReceiptUnverified)
            .GroupBy(entry => (Fleet: OwnerOf(entry.Key), entry.Value.Destination,
                FleetDirected: entry.Value.WholeFleet || entry.Value.RepairReturn, entry.Value.SplitCenterId)).ToArray();
        foreach (var batch in batches)
        {
            var (fleetId, destination, whole, center) = batch.Key;
            var ids = batch.Select(entry => entry.Key).ToArray();
            try
            {
                var routes = new List<Route>();
                var cache = center == null ? null : new SplitRouteCache();
                var preview = PlanDeparture(fleetId, ids, destination, routes, automatic: true, split: cache);
                foreach (var deferred in preview.Batches.Where(b => b.Action == MovementAction.Wait))
                    foreach (var id in deferred.Members) SetWaiting(id, deferred.Reason!, false);
                foreach (var (id, reason) in preview.Rejected) SetWaiting(id, reason, true);
                if (center != null)
                {
                    var available = CheckSplitWaitingPorts(center, destination, preview, routes);
                    if (available != null)
                    {
                        routes.Clear();
                        if (available.Length == 0) continue;
                        preview = PlanDeparture(fleetId, available, destination, routes, automatic: true, split: cache);
                    }
                }
                var execution = ExecuteRoutes(preview, routes, destination);
                RecordExecution(fleetId == null ? null : _roster.Find(fleetId), destination, whole, execution, center);
                foreach (var route in routes)
                    foreach (var ship in route.Source.Ships)
                        if (_orders.ContainsKey(ship.id.ToString())) SetWaiting(ship.id.ToString(), "原版未接受派令", true);
                if (execution.Accepted.Count > 0 || execution.Unverified.Count > 0 || execution.Errors.Count > 0)
                    Report($"已执行 {execution.Accepted.Count} 艘舰的待令。"
                        + ReceiptNotice(execution.Unverified.Count) + string.Join(" · ", execution.Errors));
            }
            catch (Exception error)
            {
                foreach (var id in ids)
                    if (_orders.ContainsKey(id)) SetWaiting(id, error.Message, true);
                Report("待令需重新核对：" + error.Message);
            }
        }
    }
}
