using System;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.EventSystems;
using GameAction = Il2CppSystem.Action<int>;
using PortOptions = Il2CppSystem.Collections.Generic.Dictionary<string, Il2Cpp.PortElement>;
using OptionNames = Il2CppSystem.Collections.Generic.List<string>;

namespace CampaignFleetManagement;

/// <summary>将舰队与潜艇的原版弹窗及地图点击接到选港流程，保留普通战役操作的入口。</summary>
internal static class PortSelectionPatches
{
    private static bool _loggedMapClick;

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        // Show 也被其他弹窗流程复用。按 IL2CPP 参数类型绑定完整签名，避免选到继承的 Show。
        var show = AccessTools.DeclaredMethod(typeof(ListSelectionPopupUI), nameof(ListSelectionPopupUI.Show),
            new[] { typeof(string), typeof(OptionNames), typeof(GameAction),
                typeof(Il2CppSystem.Action<UnityEngine.UI.Button, int>), typeof(PortOptions) })
            ?? throw new MissingMethodException(nameof(ListSelectionPopupUI), nameof(ListSelectionPopupUI.Show));
        // 原生符号 MapUI.<InitPortsUI>b__0 是港口图标注册的左键处理器。
        // 互操作程序集以 _InitPortsUI_b__0 暴露它。升级游戏后应重新核对该编译生成的方法。
        var click = AccessTools.DeclaredMethod(typeof(MapUI.__c__DisplayClass65_0), "_InitPortsUI_b__0",
            new[] { typeof(PointerEventData) })
            ?? throw new MissingMethodException(nameof(MapUI), "<InitPortsUI>b__0");
        var worldClick = AccessTools.DeclaredMethod(typeof(CampaignMap), nameof(CampaignMap.OnClickDetected),
            new[] { typeof(Vector3) })
            ?? throw new MissingMethodException(nameof(CampaignMap), nameof(CampaignMap.OnClickDetected));

        // Show 创建原版弹窗后再添加地图入口。地图点击需在原版打开港口详情或派令前决定是否消费。
        harmony.Patch(show, postfix: new HarmonyMethod(typeof(PortSelectionPatches), nameof(AfterShow)));
        harmony.Patch(click, prefix: new HarmonyMethod(typeof(PortSelectionPatches), nameof(BeforePortClick)));
        harmony.Patch(worldClick, prefix: new HarmonyMethod(typeof(PortSelectionPatches), nameof(BeforeWorldClick)));
    }

    // 按参数位置读取 Show 的原版选项、选择回调和港口映射。
    private static void AfterShow(ListSelectionPopupUI __instance, OptionNames __1, GameAction __2, PortOptions __4)
    {
        var mod = Mod.Instance;
        if (mod == null)
            return;

        try
        {
            var ui = G.ui;
            var fleet = ui?.FleetWindow;
            var submarines = ui?.SubmarineWindow;
            // 先限定原版面板的弹窗实例，再由当前页和确认回调区分操作。
            if ((!fleet || fleet!.SelectionWindow != __instance)
                && (!submarines || submarines!.SelectionWindow != __instance))
                return;

            // 原版共用弹窗也显示角色和建造类型。仍向会话报告这些弹窗，以清掉上一次的地图入口。
            FleetPortRequest? request = null;
            if (__1 != null && __2 != null && __4 != null)
            {
                var page = GameManager.Instance?.CurrentStateUI;
                if (page == GameManager.UIState.WorldFleet && fleet && fleet!.SelectionWindow == __instance)
                    request = FleetPortRequest.Capture(fleet, __2, __1, __4);
                else if (page == GameManager.UIState.WorldSubmarines && submarines && submarines!.SelectionWindow == __instance)
                    request = FleetPortRequest.Capture(submarines, __2, __1, __4);
            }
            if (request != null)
                mod.Probe($"Popup {request.Operation}: {request.CandidatePorts.Count} port(s), {request.VesselCount} affected vessel(s), {request.SelectedVessels.Length} selected row(s).");
            mod.Picker.ObservePopup(__instance, request);
        }
        catch (Exception error)
        {
            mod.Picker.Discard();
            mod.LoggerInstance.Warning($"Fleet port popup hook failed: {error}");
        }
    }

    private static bool BeforePortClick(MapUI.__c__DisplayClass65_0 __instance, PointerEventData __0)
    {
        var mod = Mod.Instance;
        if (mod == null || __0 == null)
            return true;

        var picking = false;
        try
        {
            if (__0.button != PointerEventData.InputButton.Left)
                return true;

            picking = mod.Picker.IsPickingOnMap;
            if (!picking && (_loggedMapClick || !mod.ProbeLogs))
                return true;

            var icon = __instance.port;
            // 地图元素的 Id 是港口 ID。例如蓬塔德尔加达是 ponta_delgada，ProvinceId 是 azores。
            // 省份 ID 只进诊断日志。候选匹配和派令都使用港口 ID。
            var element = icon ? icon.GetComponentInParent<CampaignMapElement>() : null;
            var portId = element ? element!.Id : null;
            var provinceId = icon ? icon.ProvinceId : null;
            if (!_loggedMapClick && mod.ProbeLogs && !string.IsNullOrEmpty(provinceId))
            {
                _loggedMapClick = true;
                mod.Probe($"Native map icon clicked: port {portId ?? "<unknown>"}, province {provinceId}.");
            }

            // 港旗本身可以没有 UGUI 拖动处理器。对选港中的鼠标松开也检查原版像素阈值，
            // 避免在同一个较大的港旗上按下、移动再松开时误提交目的港。
            if (!picking)
                return true;

            var events = EventSystem.current;
            var dragThreshold = events ? Mathf.Max(1, events.pixelDragThreshold) : 5;
            var dragged = __0.dragging
                || (__0.position - __0.pressPosition).sqrMagnitude >= dragThreshold * dragThreshold;
            return !mod.Picker.ConsumePortClick(portId, provinceId, dragged);
        }
        catch (Exception error)
        {
            mod.Picker.Discard();
            mod.LoggerInstance.Warning($"Fleet map port hook failed: {error}");
            // 选港中已捕获的点击即使出错也应被消费，避免同一次输入随后触发原版操作。
            return !picking;
        }
    }

    // 战役地图还有独立的世界坐标派令入口。由选港会话决定是否拦截，覆盖保留来源页和实际切页两条路径。
    // 镜头拖拽和缩放走游戏已有的输入处理。
    private static bool BeforeWorldClick() => Mod.Instance?.Picker.IsPickingOnMap != true;
}
