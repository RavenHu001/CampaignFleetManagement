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
