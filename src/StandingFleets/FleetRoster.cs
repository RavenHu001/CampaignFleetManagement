using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

namespace CampaignFleetManagement;

// 使用战役地图的世界坐标。纯值对象可直接随名册快照保存，无需序列化 Unity 对象或航路。
internal sealed record FleetDestination(float X, float Y, float Z, string? PortId = null);
internal sealed record FleetVoyage(FleetDestination Destination, bool WholeFleet,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SplitCenterId = null);

// 待令按舰艇编号随战役保存，未编组舰也可以持有。记录仅包含不可变值。
internal sealed record DeferredMove(FleetDestination Destination, string? FleetId, bool WholeFleet, string Reason,
    bool NeedsNewOrder = false, bool RepairReturn = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SplitCenterId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ReceiptUnverified = false);
internal sealed record FleetSnapshot(StandingFleet[] Fleets, Dictionary<string, DeferredMove> Orders)
{
    internal static FleetSnapshot Empty() => new(Array.Empty<StandingFleet>(), new());
}

/// <summary>一支常备舰队的持久数据。Members 是入队顺序，也用于同吨位时决定接替顺序。</summary>
internal sealed class StandingFleet
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsSubmarine { get; set; }
    public List<string> Members { get; set; } = new();
    public string? Flagship { get; set; }
    public bool ReturnAfterRepair { get; set; } = true;
    public FleetDestination? ReturnTarget { get; set; }
    // 每舰最后接受的舰队栏航令。原版特遣舰队合并后 GUID 会变化，故以成员 GUID 为键。
    public Dictionary<string, FleetVoyage> Voyages { get; set; } = new();

    // 保存过程中玩家仍可继续操作。深拷贝成员列表才能让附属文件对应取快照的那一刻。
    internal StandingFleet Copy() => new()
    {
        Id = Id, Name = Name, IsSubmarine = IsSubmarine,
        Members = new List<string>(Members), Flagship = Flagship, ReturnAfterRepair = ReturnAfterRepair, ReturnTarget = ReturnTarget,
        Voyages = new(Voyages)
    };
}

/// <summary>
/// 只管理编制，不持有 IL2CPP 对象。舰艇换港、送修或海上特遣队重组都不会改变其编制身份。
/// 点击建队和批量拖放共用一次整批校验，确认后才修改任一来源队的名册。
/// </summary>
internal sealed class FleetRoster
{
    private readonly List<StandingFleet> _fleets = new();
    internal IReadOnlyList<StandingFleet> Fleets => _fleets;
    internal StandingFleet? Find(string id) => _fleets.Find(fleet => fleet.Id == id);
    internal string? OwnerOf(string id) => _fleets.Find(fleet => fleet.Members.Contains(id))?.Id;
    internal StandingFleet[] Snapshot() => _fleets.Select(fleet => fleet.Copy()).ToArray();

    internal void Restore(StandingFleet[] saved)
    {
        // 先完整检查后替换，防止损坏的 JSON 前半段把舰艇编进两支队。只有空舰队可以没有旗舰。
        var fleetIds = new HashSet<string>();
        var vesselIds = new HashSet<string>();
        foreach (var fleet in saved)
        {
            if (fleet == null || !ValidId(fleet.Id) || !fleetIds.Add(fleet.Id)
                || string.IsNullOrWhiteSpace(fleet.Name) || fleet.Members == null
                || fleet.Members.Any(id => !ValidId(id) || !vesselIds.Add(id))
                || fleet.Voyages == null || fleet.Voyages.Any(v => !fleet.Members.Contains(v.Key) || v.Value?.Destination == null
                    || (v.Value.SplitCenterId != null && (!v.Value.WholeFleet || string.IsNullOrWhiteSpace(v.Value.SplitCenterId)
                        || string.IsNullOrWhiteSpace(v.Value.Destination.PortId))))
                || (fleet.Flagship == null ? fleet.Members.Count != 0 : !fleet.Members.Contains(fleet.Flagship)))
                throw new InvalidDataException("舰队名册包含无效的编号、重复归属或职务。");
        }
        _fleets.Clear();
        _fleets.AddRange(saved.Select(fleet => fleet.Copy()));
    }

    private static bool ValidId(string? id) =>
        Guid.TryParseExact(id, "D", out var parsed) && parsed != Guid.Empty && parsed.ToString("D") == id;

    private StandingFleet PrepareFleet(IReadOnlyList<string> ids, VesselCatalog catalog, string? sourceId)
    {
        var vessels = Resolve(ids, catalog);
        if (vessels.Any(vessel => OwnerOf(vessel.Id) != sourceId))
            throw new InvalidOperationException("所选舰艇的归属已改变，请重新选择。");
        var fleet = new StandingFleet { IsSubmarine = vessels[0].IsSubmarine };
        CheckComposition(fleet, vessels, catalog);
        fleet.Members.AddRange(vessels.Select(vessel => vessel.Id));
        return fleet;
    }

    internal string? CheckCreate(IReadOnlyList<string> ids, VesselCatalog catalog, string? sourceId)
    {
        try { PrepareFleet(ids, catalog, sourceId); return null; }
        catch (InvalidOperationException error) { return error.Message; }
    }

    internal StandingFleet Create(string name, IReadOnlyList<string> ids, VesselCatalog catalog, string? sourceId = null)
    {
        // 先核对整批舰艇的当前归属、舰种、科技上限和名称。预览及取消都不改动原队。
        var fleet = PrepareFleet(ids, catalog, sourceId);
        fleet.Name = RequireName(name);
        fleet.Id = Guid.NewGuid().ToString("D");
        if (sourceId != null)
        {
            var source = RequireFleet(sourceId);
            source.Members.RemoveAll(fleet.Members.Contains);
            UpdateOfficers(source, catalog, catalog.Vessels, null);
        }
        // 建队按加入顺序授旗。现任离队后才使用吨位优先的接替规则。
        fleet.Flagship = fleet.Members[0];
        _fleets.Add(fleet);
        return fleet;
    }

    // 预览与提交共用同一套规则。悬停时只说明结果，松手时按控制器刚刷新的舰况再校验一次。
    internal string? CheckTransfer(IReadOnlyList<string> ids, string? destination, VesselCatalog catalog)
    {
        try
        {
            var (_, joining) = PrepareTransfer(ids, destination, catalog);
            return joining.Length == 0 ? "舰艇已在目标名册中。" : null;
        }
        catch (InvalidOperationException error) { return error.Message; }
    }

    private (StandingFleet? Target, FleetVessel[] Joining) PrepareTransfer(IReadOnlyList<string> ids,
        string? destination, VesselCatalog catalog)
    {
        var selected = Resolve(ids, catalog);
        var target = destination == null ? null : RequireFleet(destination);
        // 拖到本队的成员已经占用额度，不能重复计入。全选都在目标时是无副作用的操作。
        var joining = selected.Where(vessel => OwnerOf(vessel.Id) != destination).ToArray();
        if (joining.Length != 0 && target != null)
            CheckComposition(target, joining, catalog);
        return (target, joining);
    }

    internal string Transfer(IReadOnlyList<string> ids, string? destination, VesselCatalog catalog)
    {
        var (target, joining) = PrepareTransfer(ids, destination, catalog);
        if (joining.Length == 0) return "舰艇已在目标名册中。";

        var moved = joining.Select(vessel => vessel.Id).ToHashSet();
        var notices = new List<string>();
        foreach (var fleet in _fleets)
            if (fleet != target && fleet.Members.RemoveAll(moved.Contains) != 0)
                UpdateOfficers(fleet, catalog, catalog.Vessels, notices);
        if (target != null)
        {
            bool wasEmpty = target.Members.Count == 0;
            target.Members.AddRange(joining.Select(vessel => vessel.Id));
            if (wasEmpty) target.Flagship = LargestMember(target, catalog);
        }
        notices.Insert(0, $"已将 {joining.Length} 艘舰艇移入「{target?.Name ?? "未编组"}」。");
        return string.Join(" ", notices);
    }

    private static List<FleetVessel> Resolve(IReadOnlyList<string> ids, VesselCatalog catalog)
    {
        if (ids.Count == 0)
            throw new InvalidOperationException("请先选择舰艇。");
        var result = new List<FleetVessel>(ids.Count);
        var seen = new HashSet<string>();
        foreach (var id in ids)
        {
            if (!seen.Add(id))
                continue;
            if (!catalog.Vessels.TryGetValue(id, out var vessel))
                throw new InvalidOperationException("舰艇已离开当前战役名册，请重新选择。");
            result.Add(vessel);
        }
        return result;
    }

    private static void CheckComposition(StandingFleet fleet, IReadOnlyList<FleetVessel> joining, VesselCatalog catalog)
    {
        if (joining.Any(vessel => vessel.IsSubmarine != fleet.IsSubmarine))
            throw new InvalidOperationException("水面舰与潜艇需要分别编组。");
        var limit = fleet.IsSubmarine ? catalog.SubLimit : catalog.SurfaceLimit;
        double cost = joining.Sum(vessel => (double)vessel.Cost);
        foreach (var id in fleet.Members)
            cost += catalog.Vessels[id].Cost;
        if (cost > limit)
            throw new InvalidOperationException($"编制需要 {cost:0.##}，科技上限为 {limit:0.##}，超出 {cost - limit:0.##}。");
    }

    // 由控制器在战役完整、舰艇目录成功重建后调用。一次战斗可能同时损失多艘舰艇，
    // 先移除本批全部失去的成员，随后至多办理一次继任，避免让同批沉没的舰短暂接任。
    internal bool Reconcile(VesselCatalog catalog, List<string> notices, IReadOnlyDictionary<string, FleetVessel>? previous = null)
    {
        bool changed = false;
        foreach (var fleet in _fleets)
        {
            if (fleet.Members.RemoveAll(id => !catalog.Vessels.ContainsKey(id)) == 0)
                continue;
            changed = true;
            UpdateOfficers(fleet, catalog, previous, notices);
        }
        return changed;
    }

    private static void UpdateOfficers(StandingFleet fleet, VesselCatalog catalog,
        IReadOnlyDictionary<string, FleetVessel>? previous, List<string>? notices)
    {
        foreach (var id in fleet.Voyages.Keys.Where(id => !fleet.Members.Contains(id)).ToArray())
            fleet.Voyages.Remove(id);
        if (fleet.Flagship == null || fleet.Members.Contains(fleet.Flagship))
            return;
        var title = fleet.IsSubmarine ? "指挥艇" : "旗舰";
        var outgoing = previous != null && previous.TryGetValue(fleet.Flagship, out var former) ? former.Name : title;
        var successor = LargestMember(fleet, catalog);
        fleet.Flagship = successor;
        notices?.Add(successor == null ? $"「{fleet.Name}」的{outgoing}离队，{title}空缺。"
            : $"「{fleet.Name}」的{outgoing}离队，由 {catalog.Vessels[successor].Name} 接任{title}。");
    }

    // 优先从可行动成员中按吨位选任；全队都在维修等状态时，仍由吨位最大的成员接任。
    private static string? LargestMember(StandingFleet fleet, VesselCatalog catalog) =>
        fleet.Members.OrderByDescending(id => catalog.Vessels[id].Available)
            .ThenByDescending(id => catalog.Vessels[id].ActualTonnage).FirstOrDefault();

    internal void SetFlagship(string fleetId, string vesselId)
    {
        var fleet = RequireFleet(fleetId);
        if (!fleet.Members.Contains(vesselId))
            throw new InvalidOperationException("该舰已不在本舰队。");
        fleet.Flagship = vesselId;
    }

    // beforeId 是插入线右侧的舰队；末尾为空。保存和恢复直接使用这个列表的顺序。
    internal void MoveBefore(string fleetId, string? beforeId)
    {
        var fleet = RequireFleet(fleetId);
        int from = _fleets.IndexOf(fleet);
        int to = beforeId == null ? _fleets.Count : _fleets.IndexOf(RequireFleet(beforeId));
        if (to > from) to--;
        if (from == to) return;
        _fleets.RemoveAt(from);
        _fleets.Insert(to, fleet);
    }

    internal void Rename(string fleetId, string name) => RequireFleet(fleetId).Name = RequireName(name);
    internal void Disband(string fleetId) => _fleets.Remove(RequireFleet(fleetId));
    private StandingFleet RequireFleet(string id) => Find(id) ?? throw new InvalidOperationException("舰队已不存在。");
    private static string RequireName(string name) => string.IsNullOrWhiteSpace(name)
        ? throw new InvalidOperationException("请输入舰队名称。") : name.Trim();
}
