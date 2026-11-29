using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using GameAction = Il2CppSystem.Action<int>;
using GameShips = Il2CppSystem.Collections.Generic.List<Il2Cpp.Ship>;

namespace CampaignFleetManagement;

internal enum PortOperation
{
    Construction,
    Transfer
}

/// <summary>保存切图前的选港意图。跨页面保存舰船与港口 ID，返回后从当前界面重新查找对象。</summary>
internal sealed record FleetPortRequest(PortOperation Operation, string? SourceShipId, string[] SelectedShips,
    int ShipCount, string[] Origins, HashSet<string> CandidatePorts)
{
    internal static FleetPortRequest? Capture(CampaignFleetWindow fleet, ListSelectionPopupUI popup, GameAction callback)
    {
        // 两种原版动作共用弹窗，标题也可能相同。在当前游戏构建中，62_3 对应在建舰完工港，
        // 59_3 对应已服役舰换港。识别闭包类型后再读取该动作原版计算的舰船数或出发港。
        var target = callback.Target;
        var construction = target?.TryCast<CampaignFleetWindow.__c__DisplayClass62_3>();
        var transfer = target?.TryCast<CampaignFleetWindow.__c__DisplayClass59_3>();
        if (construction == null && transfer == null)
            return null;

        // 保留原版选中行的顺序。返回后同样的选择才能用来重新生成该次选港弹窗。
        var selected = fleet.selectedElements;
        var selectedIds = new string[selected.Count];
        for (var index = 0; index < selected.Count; index++)
            selectedIds[index] = ShipId(selected[index].CurrentShip);

        // 候选以实际生成且可交互的港口行为准，继承原版筛选和 FoF 港口数据。
        // 保存港口 ID 后，可以跨过收藏港排序与列表重建识别同一目的港。
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        var templates = popup.templates;
        for (var index = 0; index < templates.Count; index++)
        {
            var row = templates[index];
            if (row && row.portElement && row.Btn.IsInteractable() && !string.IsNullOrEmpty(row.portElement.Id))
                candidates.Add(row.portElement.Id);
        }

        if (construction != null)
        {
            // 发起动作的舰船行持有用于重开单舰或多舰完工港弹窗的按钮。
            var source = construction.field_Public___c__DisplayClass62_0_0?.ship;
            if (source == null || !source || construction.shipsCount < 1)
                return null;

            return new FleetPortRequest(PortOperation.Construction, ShipId(source), selectedIds,
                construction.shipsCount, Array.Empty<string>(), candidates);
        }

        if (transfer == null || transfer.shipPortList.Count == 0)
            return null;

        // 使用换港闭包里已经通过原版资格检查的舰船与出发港，作为返回时的校验依据。
        // 按序排序后比较，避免把 IL2CPP 字典的枚举顺序变化误判为派令对象变化。
        var origins = new List<string>(transfer.shipPortList.Count);
        var ships = transfer.shipPortList.GetEnumerator();
        while (ships.MoveNext())
        {
            var entry = ships.Current;
            if (!entry.Key || !entry.Value)
                return null;

            origins.Add(ShipId(entry.Key) + "|" + entry.Value.Id);
        }

        origins.Sort(StringComparer.Ordinal);
        return new FleetPortRequest(PortOperation.Transfer, null, selectedIds,
            origins.Count, origins.ToArray(), candidates);
    }

    // 这里比较派令对象与出发港。可选目的港由重新生成的弹窗单独校验。
    internal bool Matches(FleetPortRequest other) =>
        Operation == other.Operation && SourceShipId == other.SourceShipId && ShipCount == other.ShipCount
        && SelectedShips.SequenceEqual(other.SelectedShips) && Origins.SequenceEqual(other.Origins);

    internal bool RestoreSelection(CampaignFleetWindow fleet, out FleetWindow_ShipElementUI? source)
    {
        // CampaignFleetWindow.Show 会清空选中行。界面可能也已重建，应按 GUID 查当前行。
        source = null;
        var lookup = new Dictionary<string, FleetWindow_ShipElementUI>(StringComparer.Ordinal);
        var rows = fleet.fleetUiByShip.GetEnumerator();
        while (rows.MoveNext())
        {
            var row = rows.Current.Value;
            if (row && row.CurrentShip)
                lookup[ShipId(row.CurrentShip)] = row;
        }

        // 先验证全部原选中行及发起操作的行，再更新选中列表，避免缺少舰船时部分恢复。
        var selection = new List<FleetWindow_ShipElementUI>(SelectedShips.Length);
        foreach (var id in SelectedShips)
        {
            if (!lookup.TryGetValue(id, out var row))
                return false;

            selection.Add(row);
        }

        if (SourceShipId != null && !lookup.TryGetValue(SourceShipId, out source))
            return false;

        // 刷新新旧所选舰船的并集，让原版同时恢复应高亮的行和撤销已取消选择的行。
        var changed = new GameShips();
        var refreshed = new HashSet<string>(StringComparer.Ordinal);
        var selected = fleet.selectedElements;
        for (var index = 0; index < selected.Count; index++)
        {
            var row = selected[index];
            if (row && row.CurrentShip && refreshed.Add(ShipId(row.CurrentShip)))
                changed.Add(row.CurrentShip);
        }

        selected.Clear();
        foreach (var row in selection)
        {
            selected.Add(row);
            if (refreshed.Add(ShipId(row.CurrentShip)))
                changed.Add(row.CurrentShip);
        }

        if (changed.Count > 0)
            fleet.RefreshAllShipsUi(false, changed);

        return (SourceShipId == null || source) && selected.Count == SelectedShips.Length;
    }

    private static string ShipId(Ship ship) => ship.id.ToString();
}
