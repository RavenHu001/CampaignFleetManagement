using System;
using HarmonyLib;
using Il2Cpp;
using GameAction = Il2CppSystem.Action<int>;
using PortOptions = Il2CppSystem.Collections.Generic.Dictionary<string, Il2Cpp.PortElement>;
using OptionNames = Il2CppSystem.Collections.Generic.List<string>;

namespace CampaignFleetManagement;

/// <summary>捕获舰队与潜艇页面原版弹窗提供的选港请求。</summary>
internal static class PortSelectionPatches
{
    internal static void Install(HarmonyLib.Harmony harmony)
    {
        // Show 也被其他弹窗流程复用。按 IL2CPP 参数类型绑定完整签名，避免选到继承的 Show。
        var show = AccessTools.DeclaredMethod(typeof(ListSelectionPopupUI), nameof(ListSelectionPopupUI.Show),
            new[] { typeof(string), typeof(OptionNames), typeof(GameAction),
                typeof(Il2CppSystem.Action<UnityEngine.UI.Button, int>), typeof(PortOptions) })
            ?? throw new MissingMethodException(nameof(ListSelectionPopupUI), nameof(ListSelectionPopupUI.Show));
        harmony.Patch(show, postfix: new HarmonyMethod(typeof(PortSelectionPatches), nameof(AfterShow)));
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
}
