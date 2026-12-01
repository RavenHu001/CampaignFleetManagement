using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;

namespace CampaignFleetManagement;

/// <summary>复现原版完工港候选和批量资格，并通过舰艇的原版存档字段提交。</summary>
internal static class ConstructionPorts
{
    // Selected 含用户勾选的舰艇，Batch 仅含实际会被写入的舰艇。两者分别冻结，
    // 防止某艘变为已分配后，另一艘顶替它而批次总数碰巧不变。潜艇候选始终绑定发起艇。
    internal sealed record Assignment(string[] Selected, string SourceId, string[] Batch, HashSet<string> CandidateIds);

    internal static Assignment? Prepare(CampaignController campaign, Player player,
        IReadOnlyList<string> selected, string? focus, out string reason)
    {
        reason = "";
        if (!ReadSelection(campaign.CampaignData, player, selected, focus, out var batch, out var source, out reason))
            return null;
        return new Assignment(selected.ToArray(), source!.id.ToString(),
            batch.Select(vessel => vessel.id.ToString()).ToArray(), Candidates(campaign, player, source));
    }

    internal static int? Confirm(CampaignController campaign, Player player, Assignment order, string destination,
        out string reason, out Exception? failure)
    {
        failure = null;
        // 先复核整批，再读最新港口归属及容量。任何预检失败都应在第一艘写入之前退出。
        if (!ReadSelection(campaign.CampaignData, player, order.Selected, order.SourceId,
                out var batch, out var source, out reason)
            || source!.id.ToString() != order.SourceId
            || !batch.Select(vessel => vessel.id.ToString()).SequenceEqual(order.Batch))
        {
            reason = Text("可分配的舰艇已变化，请重新选港。", "The eligible vessels changed. Select a port again.");
            return null;
        }
        if (!order.CandidateIds.Contains(destination) || !Candidates(campaign, player, source).Contains(destination)
            || !CampaignMap.PortsDb.PortById.TryGetValue(destination, out var port) || !port)
        {
            reason = Text("目的港已不在候选名单，请重新选港。", "That port is no longer eligible. Select a port again.");
            return null;
        }

        try
        {
            // 这是原版舰队页与潜艇页确认时写入的字段。原版建造推进会在完工时处理实际驻港。
            foreach (var vessel in batch)
                vessel.VesselBuildingSelectedLocation = port;
        }
        catch (Exception error) { failure = error; }

        // 互操作调用可能在写入后抛错。即使只提交了一部分，也以舰艇当前字段为准。
        return batch.Count(vessel => vessel.VesselBuildingSelectedLocation?.Id == destination);
    }

    private static bool ReadSelection(CampaignController.Data data, Player player, IReadOnlyList<string> selected,
        string? focus, out List<VesselEntity> batch, out VesselEntity? source, out string reason)
    {
        batch = new List<VesselEntity>();
        source = null;
        reason = Text("请选择尚未分配完工港的舰艇。", "Select a vessel awaiting a completion port.");
        if (selected.Count == 0 || CampaignVessels.Owned(data, player) is not { } owned)
            return false;

        // 从当前战役按 GUID 重新解析。选港期间保存的是 ID，舰艇包装和原生引用只在此次调用中使用。
        var selection = new HashSet<string>(selected, StringComparer.Ordinal);
        var matches = new Dictionary<string, VesselEntity>(StringComparer.Ordinal);
        for (int index = 0; index < owned.Count && matches.Count < selection.Count; index++)
        {
            var vessel = owned[index];
            if (!CampaignVessels.IsOwned(vessel, player) || !vessel.isBuilding)
                continue;
            var id = vessel.id.ToString();
            if (selection.Contains(id) && vessel.TryCast<Ship>() is not { isDesign: true })
                matches.TryAdd(id, vessel);
        }
        if (matches.Count != selection.Count)
        {
            reason = Text("在建舰艇已变化，请重新选择。", "Construction has changed. Select vessels again.");
            return false;
        }

        // 原版水面舰与潜艇分别批量选港。当前焦点若已分配，使用选区里第一艘具备资格的同类舰。
        bool submarines = matches[selected[0]].TryCast<Submarine>() != null;
        foreach (var id in selected)
        {
            var vessel = matches[id];
            if ((vessel.TryCast<Submarine>() != null) != submarines)
            {
                reason = Text("请分别为水面舰和潜艇分配完工港。", "Assign surface ships and submarines separately.");
                return false;
            }
            if (!ConstructionVessels.CanAssign(vessel))
                continue;
            batch.Add(vessel);
            if (source == null || id == focus)
                source = vessel;
        }
        return source != null;
    }

    private static HashSet<string> Candidates(CampaignController campaign, Player player, VesselEntity source)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var provinces = player.provincesWithPort;
        if (source.TryCast<Submarine>() is { } sub)
        {
            // CampaignSubmarineWindow 在统计批次之前按发起艇吨位调用原版方法。
            // 一批潜艇同选一个港时，按批次吨位求和会改变原版候选。
            var ports = campaign.GetAllPortsAvailableForWeight(provinces, sub.Tonnage());
            for (int index = 0; index < ports.Count; index++) AddPort(ports[index], result);
        }
        else
        {
            // CampaignFleetWindow 的在建行展开玩家辖下省份的港口。载重超限在原版只改变颜色，
            // 因此这里保留超载港。现役舰调港另有容量限制。
            for (int index = 0; index < provinces.Count; index++)
            {
                var ports = provinces[index]?.Ports;
                if (ports == null) continue;
                for (int offset = 0; offset < ports.Count; offset++) AddPort(ports[offset], result);
            }
        }
        return result;
    }

    private static void AddPort(PortElement port, HashSet<string> ports)
    {
        if (port && !string.IsNullOrEmpty(port.Id)) ports.Add(port.Id);
    }

    private static string Text(string chinese, string english) => PortPickerUi.Text(chinese, english);
}
