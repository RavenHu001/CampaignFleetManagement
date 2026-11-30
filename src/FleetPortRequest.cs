using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using GameAction = Il2CppSystem.Action<int>;
using GameShips = Il2CppSystem.Collections.Generic.List<Il2Cpp.Ship>;
using OptionNames = Il2CppSystem.Collections.Generic.List<string>;
using PortOptions = Il2CppSystem.Collections.Generic.Dictionary<string, Il2Cpp.PortElement>;

namespace CampaignFleetManagement;

internal enum PortOperation
{
    Construction,
    Transfer
}

/// <summary>保存切图前的选港意图。跨页面保存舰船与港口 ID，返回后从当前界面重新查找对象。</summary>
internal sealed record FleetPortRequest(PortOperation Operation, string? SourceShipId, string[] SelectedShips,
    int ShipCount, string? OriginPortId, HashSet<string> CandidatePorts)
{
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
        var selectedIds = new string[selected.Count];
        for (var index = 0; index < selected.Count; index++)
            selectedIds[index] = ShipId(selected[index].CurrentShip);

        // 以原版 Show 收到的港口选项为准。单舰换港此时已经经过前面的候选生成，
        // 而在建舰回调会直接提供自己的列表。实际吨位保留在原版标签中。
        // Unity 按钮的状态还受弹窗和布局影响。候选按选项与港口映射绑定，不按按钮状态推断。
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < options.Count; index++)
        {
            if (ports.TryGetValue(options[index], out var port) && port && !string.IsNullOrEmpty(port.Id))
                candidates.Add(port.Id);
        }

        if (construction != null)
        {
            // 发起动作的舰船行持有用于重开单舰或多舰完工港弹窗的按钮。
            var source = construction.field_Public___c__DisplayClass62_0_0?.ship;
            if (source == null || !source)
                return null;

            // 直接点击在建舰行的按钮时，闭包的 shipsCount 可以为 0。
            // 原版确认按单舰分支处理，操作对象是发起按钮所属的舰船。
            return new FleetPortRequest(PortOperation.Construction, ShipId(source), selectedIds,
                Math.Max(1, construction.shipsCount), null, candidates);
        }

        var ships = transfer!.shipPortList.GetEnumerator();
        if (!ships.MoveNext())
            return null;

        var entry = ships.Current;
        if (!entry.Key || !entry.Value || ShipId(entry.Key) != selectedIds[0])
            return null;

        return new FleetPortRequest(PortOperation.Transfer, null, selectedIds, 1, entry.Value.Id, candidates);
    }

    // 这里比较派令对象与出发港。可选目的港由重新生成的弹窗单独校验。
    internal bool Matches(FleetPortRequest other) =>
        Operation == other.Operation && SourceShipId == other.SourceShipId && ShipCount == other.ShipCount
        && SelectedShips.SequenceEqual(other.SelectedShips) && OriginPortId == other.OriginPortId;

    internal bool PrepareSelection(CampaignFleetWindow fleet, bool keepCurrentSelection, out FleetWindow_ShipElementUI? source)
    {
        // 原版切页会清空选中行，面板也可能重建。每次都从当前舰队查找 GUID 对应的行。
        // 发起按钮的行要单独解析。直接点击单艘在建舰时，选中列表可能为空。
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

        var selected = fleet.selectedElements;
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
        var changed = new GameShips();
        var refreshed = new HashSet<string>(StringComparer.Ordinal);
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
