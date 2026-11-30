using System;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CampaignFleetManagement;

/// <summary>隔开名册与其下方地图的输入。地图背景、港旗和原版／TAF 镜头分别读取输入。</summary>
internal static class FleetPanelInput
{
    [ThreadStatic] private static bool _insidePanelCameraUpdate;

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var worldClick = AccessTools.DeclaredMethod(typeof(CampaignMap), nameof(CampaignMap.OnClickDetected), new[] { typeof(Vector3) });
        var portClick = AccessTools.DeclaredMethod(typeof(MapUI.__c__DisplayClass65_0), "_InitPortsUI_b__0", new[] { typeof(PointerEventData) });
        var update = AccessTools.DeclaredMethod(typeof(Cam), nameof(Cam.Update));
        var worldQuery = AccessTools.PropertyGetter(typeof(GameManager), nameof(GameManager.IsWorldMap));
        var menu = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.ShowPopupMenuBasic), new[] { typeof(bool), typeof(string), typeof(bool) });
        var message = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.ShowMessageGeneric),
            new[] { typeof(string), typeof(Il2CppSystem.Action), typeof(Il2CppSystem.Action), typeof(Il2CppSystem.Action) });
        var page = AccessTools.DeclaredMethod(typeof(GameManager), nameof(GameManager.ChangeStateUI), new[] { typeof(GameManager.UIState), typeof(bool) });
        var uiLate = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.LateUpdate), Type.EmptyTypes);
        var mapInput = AccessTools.DeclaredMethod(typeof(CampaignMap), nameof(CampaignMap.DetectClick), Type.EmptyTypes);
        if (worldClick == null || portClick == null || update == null || worldQuery == null
            || menu == null || message == null || page == null || uiLate == null || mapInput == null)
            throw new MissingMethodException("无法绑定舰队栏地图输入入口。");
        var click = new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowClick)) { priority = Priority.First };
        harmony.Patch(worldClick, prefix: click);
        harmony.Patch(portClick, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowPortClick))
            { priority = Priority.First });
        // 原版 DetectClick 的海图右键会调用上面的 OnClickDetected；同一方法的 Esc
        // 分支还会清空已有的地图航线。取消拖动、编辑或上下文菜单时只消费这一帧的 Esc。
        harmony.Patch(mapInput, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowMapKeyboard)));
        // 原版切页和打开确认框时立即释放画布及其射线检测。帮助、存读档等其他入口
        // 仍在 LateUpdate 后检查，覆盖舰队栏本帧更新完才弹出窗口的情况。
        var checkMap = new HarmonyMethod(typeof(FleetPanelInput), nameof(CheckMapSurface));
        harmony.Patch(menu, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowMenu)), postfix: checkMap);
        harmony.Patch(message, postfix: checkMap);
        harmony.Patch(page, postfix: checkMap);
        harmony.Patch(uiLate, postfix: checkMap);
        // 游戏和 TAF 镜头都单独检查 IsWorldMap。只在本次镜头更新内屏蔽属于面板的输入，
        // 其余系统读取真实页签，且面板外的镜头拖动和滚轮仍由游戏处理。
        harmony.Patch(update,
            prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(BeginCamera)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(FleetPanelInput), nameof(EndCamera)));
        harmony.Patch(worldQuery, postfix: new HarmonyMethod(typeof(FleetPanelInput), nameof(MapInput)) { priority = Priority.Last });
    }

    private static bool AllowClick()
    {
        var fleets = Mod.Instance?.StandingFleets;
        return fleets?.PickingMovement != true && fleets?.OwnsPointer != true;
    }
    private static bool AllowPortClick(MapUI.__c__DisplayClass65_0 __instance, PointerEventData __0)
    {
        var fleets = Mod.Instance?.StandingFleets;
        if (fleets?.PickingMovement != true) return fleets?.OwnsPointer != true;
        // 港旗可以遮住地图碰撞体。沿用原版实际命中的旗标，并过滤拖图后的松手。
        var threshold = EventSystem.current ? Mathf.Max(1, EventSystem.current.pixelDragThreshold) : 5;
        if (!fleets.OwnsPointer && __0 != null && __0.button == PointerEventData.InputButton.Left
            && !__0.dragging && (__0.position - __0.pressPosition).sqrMagnitude < threshold * threshold
            && __instance.port && __instance.port.GetComponentInParent<CampaignMapElement>() is { } element
            && CampaignMap.PortsDb.PortById.TryGetValue(element.Id, out var port) && port)
            fleets.PickPort(port);
        return false;
    }
    private static bool EscapeBelongsToPanel() =>
        Input.GetKeyDown(KeyCode.Escape) && Mod.Instance?.StandingFleets?.WantsEscape == true;
    private static bool AllowMapKeyboard() => !EscapeBelongsToPanel();
    private static bool AllowMenu(bool __0) => !__0 || !EscapeBelongsToPanel();
    private static void CheckMapSurface() => Mod.Instance?.StandingFleets?.HideIfMapBlocked();
    private static void BeginCamera(out bool __state)
    {
        __state = _insidePanelCameraUpdate;
        var fleets = Mod.Instance?.StandingFleets;
        _insidePanelCameraUpdate = fleets != null && (fleets.EditingText || fleets.OwnsPointer);
    }
    private static void EndCamera(bool __state) => _insidePanelCameraUpdate = __state;
    private static void MapInput(ref bool __result)
    {
        if (_insidePanelCameraUpdate)
            __result = false;
    }
}
