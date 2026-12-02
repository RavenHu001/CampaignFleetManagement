using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using SubRole = Il2Cpp.Submarine.CampaignRole;
using TaskForce = Il2Cpp.CampaignController.TaskForce;

namespace CampaignFleetManagement;

internal sealed record FleetCommandScope(string? FleetId, bool WholeFleet, string[] Members)
{
    // 选中顺序可以随视图改变。舰队 ID、整队语义和成员集合共同界定一次命令的作用范围。
    internal bool SameSelection(FleetCommandScope other) => FleetId == other.FleetId && WholeFleet == other.WholeFleet
        && Members.Length == other.Members.Length && Members.ToHashSet(StringComparer.Ordinal).SetEquals(other.Members);
}

internal readonly record struct FleetRole(bool Submarine, int Index)
{
    internal string Name
    {
        get
        {
            string tag;
            bool found = Submarine ? Ui.SubmarineRolesFriendlyName.TryGetValue((SubRole)Index, out tag)
                : Ui.ShipRolesFriendlyName.TryGetValue((Ship.CampaignRole)Index, out tag);
            return found ? LocalizeManager.Localize(tag) : "职责未知";
        }
    }

    internal string Description
    {
        get
        {
            // 原版说明使用自己的本地化键，包含潜艇「无限制」对中立国的影响。
            string? tag = Submarine ? (SubRole)Index switch
            {
                SubRole.Defend => "sub_role_defend",
                SubRole.Restricted => "sub_role_restricted",
                SubRole.Unrestricted => "sub_role_unrestricted",
                _ => null
            } : (Ship.CampaignRole)Index switch
            {
                Ship.CampaignRole.Defend => "ship_role_defend",
                Ship.CampaignRole.InBeing => "ship_role_in_being",
                Ship.CampaignRole.Invade => "ship_role_invade",
                Ship.CampaignRole.Limited => "ship_role_limited",
                Ship.CampaignRole.Protect => "ship_role_protect",
                Ship.CampaignRole.SeaControl => "ship_role_sea_control",
                _ => null
            };
            return tag == null ? "" : LocalizeManager.Localize("$tooltip_" + tag);
        }
    }
}

internal readonly record struct FleetRoleMember(string Id, int Role);

// 同一个原版职责值可以出现在港内、海上两区。位置是命令范围的一部分。
internal readonly record struct FleetRoleAction(bool AtSea, FleetRole Role)
{
    internal string Area => AtSea ? "海上" : "在港";

    internal bool Includes(FleetRoleTarget target) => target.AtSea == AtSea && target.Submarine == Role.Submarine
        && (AtSea || target.PortId != null);

    internal bool AppliesTo(FleetRoleTarget target) => Includes(target) && target.Allows(Role);
}

// 海上目标包含完整编队成员，SelectedCount 则只数这次选中的成员。
internal sealed record FleetRoleTarget(string Id, string Name, string? PortId, bool AtSea, bool Submarine,
    FleetRole? Current, FleetRoleMember[] Members, int SelectedCount, int[] Options, string? Blocked)
{
    internal bool Allows(FleetRole role) => Blocked == null && Submarine == role.Submarine && Options.Contains(role.Index);
    internal int ChangeCount(FleetRole role) => Current == role ? Members.Count(member => member.Role != role.Index) : SelectedCount;

    internal bool SameTarget(FleetRoleTarget other) => Id == other.Id && PortId == other.PortId && AtSea == other.AtSea
        && Submarine == other.Submarine && Current == other.Current && SelectedCount == other.SelectedCount
        && Blocked == other.Blocked && Options.SequenceEqual(other.Options) && Members.SequenceEqual(other.Members);
}

internal sealed record FleetRolePreview(FleetCommandScope Scope, FleetRoleTarget[] Targets)
{
    internal string Summary
    {
        get
        {
            var port = Targets.Where(target => target.PortId != null).ToArray();
            var sea = Targets.Where(target => target.AtSea).ToArray();
            if (port.Length > 0 && sea.Length > 0)
                return $"港 {DescribeRoles(port)} / 海 {DescribeRoles(sea)}";
            return DescribeRoles(Targets);
        }
    }

    internal static string DescribeRoles(IEnumerable<FleetRoleTarget> targets)
    {
        var roles = targets.Select(target => target.Current).Distinct().ToArray();
        if (roles.Count(role => role.HasValue) > 1) return "混合";
        return roles.Length == 1 && roles[0] is { } current ? current.Name : "待核对";
    }

    internal bool SameAction(FleetRolePreview other, FleetRoleAction action)
    {
        // 一条职责只写入一个位置和舰种组合。复核该组合的编队身份、成员、当前职责与限制，
        // 让现况变化先返回预览，而其他区的状态变动可以继续沿用这次核对。
        var before = Targets.Where(action.Includes).ToArray();
        var after = other.Targets.Where(action.Includes).ToArray();
        return Scope.SameSelection(other.Scope) && before.Length == after.Length
            && before.Zip(after).All(pair => pair.First.SameTarget(pair.Second));
    }
}

internal sealed partial class StandingFleetController
{
    // 预览只跨帧保存值。确认当帧才保留这批即将写入的原版对象。
    private sealed record RoleWrite(FleetRoleTarget Target, TaskForce? Group, VesselEntity[] Vessels);

    internal FleetRolePreview PreviewRoles(FleetCommandScope scope) => PlanRoles(scope, null);

    internal bool LocateRoleGroup(FleetRoleTarget target)
    {
        if (!_visible || !_ready || _pending.HasValue || !CanUsePanel()) return false;
        if (target.PortId is { } portId && G.cam is { } camera && camera
            && CampaignMap.PortsDb.PortById.TryGetValue(portId, out var port) && port)
        {
            var point = port.WorldCoord;
            if (float.IsFinite(point.x) && float.IsFinite(point.y) && float.IsFinite(point.z))
            {
                camera.LookAtPointEx(point, true, false);
                return true;
            }
        }
        else if (target.AtSea)
        {
            // 总览跨帧只保留 ID。定位时寻找仍属于这支原版编队的成员，避免镜头追到已调走的舰艇。
            foreach (var member in target.Members)
            {
                var vessel = Catalog.Resolve(member.Id);
                if (vessel && vessel!.IsInSea && vessel.SeaGroupId.ToString() == target.Id && Catalog.Locate(member.Id))
                    return true;
            }
        }
        Report("该编队或泊地当前无法定位。");
        return false;
    }

    private FleetRolePreview PlanRoles(FleetCommandScope scope, List<RoleWrite>? writes)
    {
        var (data, player) = RequireCommandContext();
        var selected = scope.Members.ToHashSet(StringComparer.Ordinal);
        var owned = CampaignVessels.Owned(data, player)
            ?? throw new InvalidOperationException("玩家舰艇尚未就绪。");
        var vessels = new Dictionary<string, VesselEntity>(selected.Count, StringComparer.Ordinal);
        for (int i = 0; i < owned.Count; i++)
        {
            var vessel = owned[i];
            if (!vessel) continue;
            var id = vessel.id.ToString();
            if (selected.Contains(id) && OwnerOf(id) == scope.FleetId && VesselCatalog.IsOwnedInService(vessel, player)
                && vessel.TryCast<Ship>() is not { isDesign: true }) vessels.TryAdd(id, vessel);
        }

        var targets = new List<FleetRoleTarget>();
        var seaSelections = new Dictionary<string, List<VesselEntity>>(StringComparer.Ordinal);
        var options = new Dictionary<(bool AtSea, bool Submarine), int[]>();
        bool atWar = player.IsAtWar();
        foreach (var id in selected.OrderBy(id => id, StringComparer.Ordinal))
        {
            if (!vessels.TryGetValue(id, out var vessel))
            {
                AddUnavailable(id, Catalog.Vessels.TryGetValue(id, out var row) ? row.Name : id, "舰艇归属或状态已变化");
                continue;
            }
            if (vessel.IsInSea)
            {
                string groupId = vessel.SeaGroupId.ToString();
                if (!seaSelections.TryGetValue(groupId, out var ships)) seaSelections.Add(groupId, ships = new());
                ships.Add(vessel);
                continue;
            }
            bool submarine = vessel.TryCast<Submarine>() != null;
            if (!VesselCatalog.IsInPort(vessel))
            {
                AddUnavailable(id, vessel.vesselName, "当前位置尚未确认", submarine);
                continue;
            }
            int role = vessel.GetRoleIndex();
            Add(new(id, vessel.vesselName, vessel.PortLocation.Id, false, submarine, new(submarine, role),
                new[] { new FleetRoleMember(id, role) }, 1, Options(false, submarine), null), null, new[] { vessel });
        }

        foreach (var (groupId, ships) in seaSelections)
        {
            var first = ships[0];
            var group = data.GetTaskForce(first.SeaGroupId);
            if (group == null || !group.Id.Equals(first.SeaGroupId) || group.Controller?.Pointer != player.Pointer || group.Vessels == null)
            {
                foreach (var ship in ships)
                    AddUnavailable(ship.id.ToString(), ship.vesselName, "海上编队尚未确认", ship.TryCast<Submarine>() != null, atSea: true);
                continue;
            }

            // 先按选中舰的海上编队 ID 去重。完整性同时检查原版成员的 GUID 和对象身份，
            // 避免过渡态漏掉一艘舰时仍把剩余成员当成可写的整组。
            var groupVessels = new VesselEntity[group.Vessels.Count];
            for (int i = 0; i < groupVessels.Length; i++) groupVessels[i] = group.Vessels[i];
            var nativePointers = new HashSet<IntPtr>(groupVessels.Where(ship => ship).Select(ship => ship.Pointer));
            var members = groupVessels.Where(ship => ship).Select(ship => new FleetRoleMember(ship.id.ToString(), ship.GetRoleIndex()))
                .OrderBy(member => member.Id, StringComparer.Ordinal).ToArray();
            bool submarine = first.TryCast<Submarine>() != null;
            bool validMembers = nativePointers.Count == groupVessels.Length && ships.All(ship => nativePointers.Contains(ship.Pointer))
                && members.Select(member => member.Id).Distinct().Count() == members.Length
                && groupVessels.All(ship => VesselCatalog.IsOwnedInService(ship, player) && ship.IsInSea
                    && ship.SeaGroupId.Equals(group.Id) && (ship.TryCast<Submarine>() != null) == submarine);
            var type = group.GetVesselType();
            bool knownType = type == (submarine ? VesselEntity.VesselType.Submarine : VesselEntity.VesselType.Ship);
            // 原版地图在编队进入战斗时禁用编队详情。正常航行中仍可改职责。
            var blocked = !validMembers || !knownType ? "原版编队状态已变化"
                : ships.Count != members.Length ? $"已选 {ships.Count} / {members.Length} 艘，需覆盖原版全组"
                : group.GroupMovingToBattle ? "编队正在进入战斗" : null;
            Add(new(groupId, first.vesselName, null, true, submarine, knownType ? new(submarine, group.RoleIndex) : null,
                members, ships.Count, Options(true, submarine), blocked), group, groupVessels);
        }

        return new(scope, targets.OrderBy(target => target.AtSea).ThenBy(target => target.Id, StringComparer.Ordinal).ToArray());

        int[] Options(bool atSea, bool submarine)
        {
            var key = (atSea, submarine);
            if (!options.TryGetValue(key, out var list))
                options.Add(key, list = atSea ? SeaRoleOptions(submarine) : PortRoleOptions(submarine, atWar));
            return list;
        }

        void Add(FleetRoleTarget target, TaskForce? group, VesselEntity[] participants)
        {
            targets.Add(target);
            if (target.Blocked == null) writes?.Add(new(target, group, participants));
        }

        void AddUnavailable(string id, string name, string reason, bool submarine = false, bool atSea = false) =>
            targets.Add(new(id, name, null, atSea, submarine, null, Array.Empty<FleetRoleMember>(), 1, Array.Empty<int>(), reason));
    }

    private static int[] PortRoleOptions(bool submarine, bool atWar) => submarine ? RoleIndices(Ui.SubmarineRolesInPort)
        : RoleIndices(atWar ? Ui.ShipRolesInPortWithWar : Ui.ShipRolesInPortWithPeace);

    private static int[] SeaRoleOptions(bool submarine) => submarine ? RoleIndices(Ui.SubmarineRolesInSea) : RoleIndices(Ui.ShipRolesInSea);

    private static int[] RoleIndices<T>(Il2CppSystem.Collections.Generic.List<T> list) where T : Enum =>
        Enumerable.Range(0, list.Count).Select(index => Convert.ToInt32(list[index])).ToArray();

    internal bool ConfirmRoleChange(FleetRolePreview shown, FleetCommandScope scope, FleetRoleAction action, out FleetRolePreview current)
    {
        var writes = new List<RoleWrite>();
        current = PlanRoles(scope, writes);
        if (!shown.SameAction(current, action)) return false;

        var role = action.Role;
        int changed = 0, groups = 0, already = 0, failed = 0;
        foreach (var write in writes.Where(write => action.AppliesTo(write.Target)))
        {
            var count = write.Vessels.Length;
            int delta = write.Target.ChangeCount(role);
            if (delta == 0) { already += count; continue; }
            try
            {
                ApplyRole(write, role.Index);
                changed += delta;
                already += count - delta;
                if (write.Group != null) groups++;
            }
            catch (Exception ex)
            {
                failed += count;
                _mod.LoggerInstance.Warning($"[Fleet] 职责写入失败 {write.Target.Id}: {ex}");
            }
        }
        int skipped = current.Targets.Where(action.Includes).Sum(target => target.SelectedCount) - changed - already - failed;
        string seaCount = action.AtSea ? $"（{groups} 支编队）" : "";
        _nextRefresh = 0; // 下一帧的名册快照直接读回原版职责。
        Report($"{action.Area} · {role.Name} · 已改 {changed} 艘{seaCount} · 已一致 {already} 艘 · 跳过 {skipped} 艘 · 失败 {failed} 艘");
        return true;
    }

    private static void ApplyRole(RoleWrite write, int role)
    {
        try
        {
            if (write.Group != null) write.Group.RoleIndex = role;
            foreach (var vessel in write.Vessels) vessel.SetRole(role);
            if ((write.Group != null && write.Group.RoleIndex != role) || write.Vessels.Any(vessel => vessel.GetRoleIndex() != role))
                throw new InvalidOperationException("原版未接受整个职责变更。");
        }
        catch (Exception error)
        {
            // 逐项恢复原值。某一项恢复失败时，仍继续恢复同组的其余舰艇并保留原始异常。
            var recoveryErrors = new List<Exception>();
            if (write.Group != null) Restore(() => write.Group.RoleIndex = write.Target.Current!.Value.Index);
            var previous = write.Target.Members.ToDictionary(member => member.Id, member => member.Role, StringComparer.Ordinal);
            foreach (var vessel in write.Vessels) Restore(() => vessel.SetRole(previous[vessel.id.ToString()]));
            if (recoveryErrors.Count > 0)
            {
                recoveryErrors.Insert(0, error);
                throw new AggregateException("原版职责写入失败，且部分原值未能恢复。", recoveryErrors);
            }
            throw;

            void Restore(Action action)
            {
                try { action(); }
                catch (Exception failure) { recoveryErrors.Add(failure); }
            }
        }
    }
}
