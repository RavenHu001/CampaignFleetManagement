using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using GameAction = Il2CppSystem.Action<int>;
using GameRows = Il2CppSystem.Collections.Generic.List<Il2Cpp.FleetWindow_ShipElementUI>;
using GameShips = Il2CppSystem.Collections.Generic.List<Il2Cpp.Ship>;
using OptionNames = Il2CppSystem.Collections.Generic.List<string>;
using PortOptions = Il2CppSystem.Collections.Generic.Dictionary<string, Il2Cpp.PortElement>;

namespace CampaignFleetManagement;

internal enum PortOperation
{
    Construction,
    Transfer,
    SubmarineConstruction
}

/// <summary>保存进入地图前的选港意图。返回来源页后，按舰艇与港口 ID 查找当前原版对象。</summary>
internal sealed record FleetPortRequest(PortOperation Operation, string? SourceVesselId, string[] SelectedVessels,
    int VesselCount, string? OriginPortId, HashSet<string> CandidatePorts, string[]? BatchSubmarineIds = null)
{
    // 选中行可能为空。由原版回调识别出的操作类型决定返回哪一页。
    internal GameManager.UIState Page => Operation == PortOperation.SubmarineConstruction
        ? GameManager.UIState.WorldSubmarines : GameManager.UIState.WorldFleet;

    internal static FleetPortRequest? Capture(CampaignFleetWindow fleet, GameAction callback,
        OptionNames options, PortOptions ports)
    {
        // 两种原版动作共用弹窗，标题也可能相同。在当前游戏构建中，62_3 对应在建舰完工港，
        // 59_3 对应已服役舰换港。识别闭包类型后再读取该动作原版计算的舰船数或出发港。
        var target = callback.Target;
        var construction = target?.TryCast<CampaignFleetWindow.__c__DisplayClass62_3>();
        var transfer = target?.TryCast<CampaignFleetWindow.__c__DisplayClass59_3>();
        var selected = fleet.selectedElements;
        // 已服役舰只接管原版单舰换港。在建舰仍可通过原版弹窗同时指定多艘舰的完工港。
        if (construction == null && (transfer == null || selected.Count != 1 || transfer.shipPortList.Count != 1))
            return null;

        // 保留原版选中行的顺序。返回后同样的选择才能用来重新生成该次选港弹窗。
        var selectedIds = ReadSelection(selected, submarines: false);
        if (selectedIds == null)
            return null;
        var candidates = ReadCandidates(options, ports);

        if (construction != null)
        {
            // 发起动作的舰船行持有用于重开单舰或多舰完工港弹窗的按钮。
            var source = construction.field_Public___c__DisplayClass62_0_0?.ship;
            if (source == null || !source)
                return null;

            // 直接点击在建舰行的按钮时，闭包的 shipsCount 可以为 0。
            // 原版确认按单舰分支处理，操作对象是发起按钮所属的舰船。
            return new FleetPortRequest(PortOperation.Construction, source.id.ToString(), selectedIds,
                Math.Max(1, construction.shipsCount), null, candidates);
        }

        var ships = transfer!.shipPortList.GetEnumerator();
        if (!ships.MoveNext())
            return null;

        var entry = ships.Current;
        if (!entry.Key || !entry.Value || entry.Key.id.ToString() != selectedIds[0])
            return null;

        return new FleetPortRequest(PortOperation.Transfer, null, selectedIds, 1, entry.Value.Id, candidates);
    }

    internal static FleetPortRequest? Capture(CampaignSubmarineWindow window, GameAction callback,
        OptionNames options, PortOptions ports)
    {
        // 潜艇的 PortSelectionButton 通过 RefreshUI 的 b__7 打开完工港弹窗，29_3 保存确认回调所需数据。
        // 建造类型、角色等其他弹窗共用同一窗口。识别确认回调后才能读取发起艇和原版批次数量。
        var construction = callback.Target?.TryCast<CampaignSubmarineWindow.__c__DisplayClass29_3>();
        var source = construction?.field_Public___c__DisplayClass29_0_0?.submarine;
        if (construction == null || !source || !source!.isBuilding || source.VesselBuildingSelectedLocation)
            return null;

        var selected = window.selectedElements;
        var selectedIds = ReadSelection(selected, submarines: true);
        if (selectedIds == null)
            return null;
        // SelectedVessels 保存所有高亮行，用于恢复选择。批量提交还要核对其中实际会被分港的艇。
        var nativeCount = construction.submarinesCount;
        string[]? batchIds = null;
        if (nativeCount > 1)
        {
            // 原版确认实时遍历所选艇，只给驻港和完工港都为空的艇分配。记录这批 GUID，
            // 防止在地图期间发生状态变化时，仅因新旧数量相同而接受了不同的批次。
            var eligible = new List<string>(nativeCount);
            for (var index = 0; index < selected.Count; index++)
            {
                var submarine = selected[index].CurrentSubmarine;
                if (!submarine.PortLocation && !submarine.VesselBuildingSelectedLocation)
                    eligible.Add(submarine.id.ToString());
            }
            if (eligible.Count != nativeCount)
                return null;
            batchIds = eligible.ToArray();
        }

        // 原版的 0 或 1 均走发起艇分支，按下某一行的选港按钮时可以没有选中行。
        return new FleetPortRequest(PortOperation.SubmarineConstruction, source.id.ToString(), selectedIds,
            Math.Max(1, nativeCount), null, ReadCandidates(options, ports), batchIds);
    }

    private static string[]? ReadSelection(GameRows selected, bool submarines)
    {
        var ids = new string[selected.Count];
        for (var index = 0; index < selected.Count; index++)
        {
            var vessel = Vessel(selected[index], submarines);
            if (!vessel)
                return null;
            ids[index] = vessel!.id.ToString();
        }
        return ids;
    }

    private static HashSet<string> ReadCandidates(OptionNames options, PortOptions ports)
    {
        // 潜艇完工港在打开弹窗前已用 GetAllPortsAvailableForWeight 做容量筛选。
        // 按 Show 收到的选项顺序解析港口 ID。弹窗按钮的可见状态会随滚动和布局变化。
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < options.Count; index++)
        {
            if (ports.TryGetValue(options[index], out var port) && port && !string.IsNullOrEmpty(port.Id))
                candidates.Add(port.Id);
        }
        return candidates;
    }

    // 这里比较派令对象与出发港。可选目的港由重新生成的弹窗单独校验。
    internal bool Matches(FleetPortRequest other) =>
        Operation == other.Operation && SourceVesselId == other.SourceVesselId && VesselCount == other.VesselCount
        && SelectedVessels.SequenceEqual(other.SelectedVessels) && OriginPortId == other.OriginPortId
        && (BatchSubmarineIds ?? Array.Empty<string>()).SequenceEqual(other.BatchSubmarineIds ?? Array.Empty<string>());

    internal bool PrepareSelection(BaseWindowUI window, bool keepCurrentSelection, out FleetWindow_ShipElementUI? source)
    {
        // 原版切页会清空选中行，面板也可能重建。每次都从当前页面查找 GUID 对应的行。
        // 发起按钮的行要单独解析。直接点击单舰或单艇的完工港按钮时，选中列表可能为空。
        source = null;
        var fleet = window as CampaignFleetWindow;
        var submarines = window as CampaignSubmarineWindow;
        var selected = submarines?.selectedElements ?? fleet?.selectedElements;
        if (selected == null || (submarines != null) != (Page == GameManager.UIState.WorldSubmarines))
            return false;

        var lookup = new Dictionary<string, FleetWindow_ShipElementUI>(StringComparer.Ordinal);
        foreach (var row in FleetList.Rows(window))
        {
            var vessel = Vessel(row, submarines != null);
            if (vessel)
                lookup[vessel!.id.ToString()] = row;
        }

        // 先验证全部原选中行及发起操作的行，再更新选中列表，避免缺少舰船时部分恢复。
        var selection = new List<FleetWindow_ShipElementUI>(SelectedVessels.Length);
        foreach (var id in SelectedVessels)
        {
            if (!lookup.TryGetValue(id, out var row))
                return false;

            selection.Add(row);
        }

        if (SourceVesselId != null && !lookup.TryGetValue(SourceVesselId, out source))
            return false;

        if (keepCurrentSelection)
        {
            // 保留原面板时，逐项确认选中行及顺序。原版多舰回调会使用实时选中列表。
            // 缺少或改变任一行都会终止请求。通过校验后可直接复用选择，省掉额外刷新。
            if (selected.Count != selection.Count)
                return false;
            for (var index = 0; index < selected.Count; index++)
            {
                if (selected[index] != selection[index])
                    return false;
            }
            return true;
        }

        // 刷新新旧所选舰船的并集，让原版同时恢复应高亮的行和撤销已取消选择的行。
        var changedRows = new List<FleetWindow_ShipElementUI>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < selected.Count; index++)
        {
            var row = selected[index];
            var vessel = Vessel(row, submarines != null);
            if (vessel && seen.Add(vessel!.id.ToString()))
                changedRows.Add(row);
        }

        selected.Clear();
        foreach (var row in selection)
        {
            selected.Add(row);
            if (seen.Add(Vessel(row, submarines != null)!.id.ToString()))
                changedRows.Add(row);
        }

        if (submarines != null)
        {
            // 同一个原版行可能从字典和选择列表得到不同的托管包装，按艇的 GUID 恢复高亮。
            foreach (var row in changedRows)
            {
                var submarine = row.CurrentSubmarine;
                submarines.RefreshUI(submarine, Array.IndexOf(SelectedVessels, submarine.id.ToString()) >= 0);
            }
        }
        else if (changedRows.Count > 0)
        {
            var changed = new GameShips();
            foreach (var row in changedRows)
                changed.Add(row.CurrentShip);
            fleet!.RefreshAllShipsUi(false, changed);
        }

        return (SourceVesselId == null || source) && selected.Count == SelectedVessels.Length;
    }

    private static VesselEntity? Vessel(FleetWindow_ShipElementUI row, bool submarines) =>
        !row ? null : submarines ? row.CurrentSubmarine : row.CurrentShip;
}
