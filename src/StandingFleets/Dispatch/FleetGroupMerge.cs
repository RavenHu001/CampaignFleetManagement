using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using TaskForce = Il2Cpp.CampaignController.TaskForce;

namespace CampaignFleetManagement;

internal sealed partial class StandingFleetController
{
    private sealed record GroupForMerge(TaskForce Group, List<VesselEntity> Ships, float Load);

    private int MergeCoincidentGroups(List<string> accepted, FleetDestination? destination)
    {
        if (accepted.Count < 2) return 0;
        try { return MergeAcceptedGroups(accepted, destination); }
        catch (Exception error)
        {
            // 派令已经确认，归并失败也要正常提交航程和待令的结果。
            _mod.LoggerInstance.Warning($"[Fleet] Review coincident task forces: {error}");
            return 0;
        }
    }

    private int MergeAcceptedGroups(List<string> accepted, FleetDestination? destination)
    {
        var data = CampaignController.Instance.CampaignData;
        var player = G.ui.GetPlayer();
        var selected = accepted.ToHashSet(StringComparer.Ordinal);
        var groups = new Dictionary<string, GroupForMerge>(StringComparer.Ordinal);
        foreach (var id in selected)
        {
            if (Catalog.Resolve(id) is not { IsInSea: true } vessel
                || data.GetTaskForce(vessel.SeaGroupId) is not { } group
                || group.Controller?.Pointer != player.Pointer || group.Vessels.Count == 0
                || group.Path is not { Count: > 0 } || group.PathInvalid) continue;
            string key = group.Id.ToString();
            if (groups.ContainsKey(key) || (destination == null
                ? group.To || group.IsMoving() : !MatchesActiveDestination(group, destination))) continue;
            var type = group.GetVesselType();
            if (type is not (VesselEntity.VesselType.Ship or VesselEntity.VesselType.Submarine)) continue;
            var ships = new List<VesselEntity>(group.Vessels.Count);
            for (int i = 0; i < group.Vessels.Count; i++)
            {
                var member = group.Vessels[i];
                // 只合并整支已接令的原版编队。原版并队会把调入舰艇的职责设为接收队的职责。
                if (!member || !member.IsInSea || !member.SeaGroupId.Equals(group.Id)
                    || !selected.Contains(member.id.ToString()) || member.GetRoleIndex() != group.RoleIndex
                    || MovementWaitReason(member, group) != null) break;
                ships.Add(member);
            }
            if (ships.Count != group.Vessels.Count) continue;
            float load = type == VesselEntity.VesselType.Submarine ? ships.Count : ships.Sum(ship => ship.GetTotalCrew());
            groups.Add(key, new(group, ships, load));
        }

        int merged = 0;
        foreach (var samePosition in groups.Values.GroupBy(entry => (Position: entry.Group.CurrentPosition(),
            Type: entry.Group.GetVesselType(), entry.Group.RoleIndex, Base: entry.Group.OriginPort?.Id)))
        {
            bool submarine = samePosition.Key.Type == VesselEntity.VesselType.Submarine;
            float limit = submarine ? player.GetSubsMaxGroupSize() : player.GetShipsMaxCrewForTaskForce();
            var receivers = new List<GroupForMerge>();
            foreach (var incoming in samePosition.OrderByDescending(entry => entry.Load).ThenByDescending(entry => entry.Ships.Count))
            {
                int index = receivers.FindIndex(entry => entry.Load + incoming.Load <= limit);
                if (index < 0)
                {
                    receivers.Add(incoming);
                    continue;
                }
                var receiver = receivers[index];
                var joined = receiver.Ships.Concat(incoming.Ships).ToList();
                try
                {
                    Route? route = null;
                    if (destination != null)
                    {
                        // 先按合并后的航速准备完整航程，再写入原版编队，避免沿用其中一队的航段。
                        var port = receiver.Group.To;
                        var end = port ? port.NearestNavmeshPoint : new Vector3(destination.X, destination.Y, destination.Z);
                        var routes = new List<Route>();
                        if (PrepareRoute(submarine, new Origin(null, receiver.Group, joined), player, port, end,
                            routes, out _, out _, null, false, replan: true) != null)
                        {
                            receivers.Add(incoming);
                            continue;
                        }
                        route = routes[0];
                    }

                    data.MergeShipGroups(receiver.Group, incoming.Group);
                    if (receiver.Group.Vessels.Count != joined.Count || joined.Any(ship => !ship.SeaGroupId.Equals(receiver.Group.Id)
                        || !receiver.Group.Vessels.Contains(ship)))
                    {
                        // 原版部分接收时沿用现有航程，防止按曾经的名单再写一次。
                        receivers.RemoveAt(index);
                        _mod.LoggerInstance.Warning("[Fleet] 原版未完整接收同位编队，后续不再合并该批。");
                        continue;
                    }
                    receivers[index] = new(receiver.Group, joined, receiver.Load + incoming.Load);
                    merged++;
                    if (route != null) ApplyRoute(route);
                }
                catch (Exception error)
                {
                    receivers.RemoveAt(index);
                    _mod.LoggerInstance.Warning($"[Fleet] Merge coincident task forces: {error}");
                }
            }
        }
        if (merged > 0 && destination == null) CampaignMap.UI?.RefreshMovingGroups();
        return merged;
    }
}
