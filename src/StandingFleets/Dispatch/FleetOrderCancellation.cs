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

internal sealed partial class StandingFleetController
{
    private IEnumerable<(string Id, VesselEntity Vessel, TaskForce Group)> ActiveFleetVoyages(StandingFleet fleet)
    {
        var data = CampaignController.Instance?.CampaignData;
        var player = G.ui?.GetPlayer();
        if (data == null || player == null) yield break;
        foreach (var id in fleet.Members)
        {
            if (!fleet.Voyages.TryGetValue(id, out var voyage) || !voyage.WholeFleet
                || Catalog.Resolve(id) is not { IsInSea: true } vessel
                || data.GetTaskForce(vessel.SeaGroupId) is not { } group
                || group.Controller?.Pointer != player.Pointer || !group.Vessels.Contains(vessel)
                || group.Path is not { Count: > 0 }) continue;

            // 保留原版另行改航和单舰改令。目的港尚未实际入港时仍可撤令，
            // 包括已经走完最后一段、下一次战役结算才会入港的编队。
            if (MatchesActiveDestination(group, voyage.Destination)) yield return (id, vessel, group);
        }
    }

    private static bool MatchesActiveDestination(TaskForce group, FleetDestination goal) => goal.PortId is { } port
        ? group.To?.Id == port
        : !group.To && group.IsMoving() && group.ToPosition.Equals(new Vector3(goal.X, goal.Y, goal.Z));

    private (int Stopped, int Remaining, string? Reason) StopFleetVoyages(StandingFleet fleet)
    {
        var active = ActiveFleetVoyages(fleet).ToArray();
        if (active.Length == 0) return (0, 0, null);
        if (!CampaignMap.CanMoveShips(G.ui.GetPlayer()))
            return (0, active.Length, "当前无法调遣舰艇");
        var data = CampaignController.Instance.CampaignData;
        var stopped = new List<string>();
        string? reason = null;
        foreach (var batch in active.GroupBy(entry => entry.Group.Id.ToString(), StringComparer.Ordinal))
        {
            var group = batch.First().Group;
            var ready = batch.Where(entry =>
            {
                var wait = MovementWaitReason(entry.Vessel, group);
                if (wait == null) return true;
                reason ??= wait;
                return false;
            }).ToArray();
            if (ready.Length == 0) continue;

            var source = new Origin(null, group, ready.Select(entry => entry.Vessel).ToList());
            var position = group.CurrentPosition();
            var role = group.RoleIndex;
            try
            {
                // 原版以当前海面为目的地保存单点航程。全员停驻沿用原编队，
                // 混编时沿用选舰拆队入口，原编队的其他成员继续原航程。
                var ships = new NativeVessels();
                foreach (var entry in ready) ships.Add(entry.Vessel);
                var full = new MapPath();
                var stationary = new MapPath();
                full.Add(position);
                stationary.Add(position);
                var stoppedGroup = ApplyRoute(new(source, ships, Move.Position(position), full, stationary, new Segments()));
                if (stoppedGroup != null && stoppedGroup.RoleIndex != role)
                    stoppedGroup.RoleIndex = role;
            }
            catch (Exception error)
            {
                reason ??= "原版停航异常";
                _mod.LoggerInstance.Warning($"[Fleet] Stop {source.Name}: {error}");
            }

            foreach (var entry in ready)
            {
                var vessel = entry.Vessel;
                if (!vessel.IsInSea || data.GetTaskForce(vessel.SeaGroupId) is not { } actual
                    || actual.To || actual.Path is not { Count: > 0 } || actual.IsMoving()
                    || !Near(actual.CurrentPosition(), position) || !actual.Vessels.Contains(vessel))
                {
                    reason ??= "原版未接受停航";
                    continue;
                }
                fleet.Voyages.Remove(entry.Id);
                stopped.Add(entry.Id);
            }
        }
        MergeCoincidentGroups(stopped, null);
        return (stopped.Count, active.Length - stopped.Count, reason);
    }
}
