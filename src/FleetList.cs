using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace CampaignFleetManagement;

/// <summary>提供舰队页与潜艇页共用的原版窗口和行。</summary>
internal static class FleetList
{
    // 按页签从当前 G.ui 取得窗口，避免跨地图切页或读档持有旧页面引用。
    internal static BaseWindowUI? GetWindow(GameManager.UIState page) => page switch
    {
        GameManager.UIState.WorldFleet => G.ui?.FleetWindow,
        GameManager.UIState.WorldSubmarines => G.ui?.SubmarineWindow,
        _ => null
    };

    internal static GameObject? GetRoot(BaseWindowUI window) => window switch
    {
        CampaignFleetWindow fleet => fleet.Root,
        CampaignSubmarineWindow submarines => submarines.Root,
        _ => null
    };

    // 原版报废按钮会移除其行缓存。地图从战役控制器提交时，原版页可能已经打开过，
    // 也要清掉对应缓存，避免再次切页时残留已报废舰艇。
    internal static void ForgetScrappedRow(VesselEntity vessel)
    {
        var ui = G.ui;
        if (vessel.TryCast<Ship>() is { } ship)
        {
            var window = ui?.FleetWindow;
            if (window && window!.fleetUiByShip?.TryGetValue(ship, out var row) == true)
            {
                window.fleetUiByShip.Remove(ship);
                RemoveRow(window.selectedElements, row);
            }
        }
        else if (vessel.TryCast<Submarine>() is { } submarine)
        {
            var window = ui?.SubmarineWindow;
            if (window && window!.fleetUiBySubmarine?.TryGetValue(submarine, out var row) == true)
            {
                window.fleetUiBySubmarine.Remove(submarine);
                RemoveRow(window.selectedElements, row);
            }
        }
    }

    private static void RemoveRow(Il2CppSystem.Collections.Generic.List<FleetWindow_ShipElementUI>? selected,
        FleetWindow_ShipElementUI row)
    {
        selected?.Remove(row);
        if (!row) return;
        row.gameObject.SetActive(false);
        Object.Destroy(row.gameObject);
    }

    // 原版字典覆盖整个列表，包含停用的离屏行。选港据此按 GUID 查找行，视口再按 Transform 读取原版排序。
    internal static IEnumerable<FleetWindow_ShipElementUI> Rows(BaseWindowUI window)
    {
        if (window is CampaignFleetWindow fleet)
        {
            var rows = fleet.fleetUiByShip.GetEnumerator();
            while (rows.MoveNext())
                yield return rows.Current.Value;
        }
        else if (window is CampaignSubmarineWindow submarines)
        {
            var rows = submarines.fleetUiBySubmarine.GetEnumerator();
            while (rows.MoveNext())
                yield return rows.Current.Value;
        }
    }
}
