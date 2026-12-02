using System;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CampaignFleetManagement;

/// <summary>协调名册与原版地图、镜头和回合输入。</summary>
internal static partial class FleetPanelInput
{
    [ThreadStatic] private static bool _insidePanelCameraUpdate;
    private static bool _loggedMapClick;

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var worldClick = AccessTools.DeclaredMethod(typeof(CampaignMap), nameof(CampaignMap.OnClickDetected), new[] { typeof(Vector3) });
        // 原生 MapUI.<InitPortsUI>b__0 是地图旗标的点击回调。升级游戏后应复核这个生成的符号。
        var portClick = AccessTools.DeclaredMethod(typeof(MapUI.__c__DisplayClass65_0), "_InitPortsUI_b__0", new[] { typeof(PointerEventData) });
        var update = AccessTools.DeclaredMethod(typeof(Cam), nameof(Cam.Update));
        var worldQuery = AccessTools.PropertyGetter(typeof(GameManager), nameof(GameManager.IsWorldMap));
        var menu = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.ShowPopupMenuBasic), new[] { typeof(bool), typeof(string), typeof(bool) });
        var message = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.ShowMessageGeneric),
            new[] { typeof(string), typeof(Il2CppSystem.Action), typeof(Il2CppSystem.Action), typeof(Il2CppSystem.Action) });
        var page = AccessTools.DeclaredMethod(typeof(GameManager), nameof(GameManager.ChangeStateUI), new[] { typeof(GameManager.UIState), typeof(bool) });
        var uiLate = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.LateUpdate), Type.EmptyTypes);
        var nextTurn = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.NextTurn), new[] { typeof(bool) });
        var mapInput = AccessTools.DeclaredMethod(typeof(CampaignMap), nameof(CampaignMap.DetectClick), Type.EmptyTypes);
        var unload = AccessTools.DeclaredMethod(typeof(GameManager), nameof(GameManager.UnloadCampaign), Type.EmptyTypes);
        if (worldClick == null || portClick == null || update == null || worldQuery == null
            || menu == null || message == null || page == null || uiLate == null || nextTurn == null
            || mapInput == null || unload == null)
            throw new MissingMethodException("无法绑定舰队栏地图输入入口。");
        var click = new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowClick)) { priority = Priority.First };
        harmony.Patch(worldClick, prefix: click);
        harmony.Patch(portClick, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowPortClick))
            { priority = Priority.First });
        // 原版 DetectClick 的海图右键会调用上面的 OnClickDetected；同一方法的 Esc
        // 分支还会清空已有的地图航线。取消拖动、编辑或上下文菜单时只消费这一帧的 Esc。
        harmony.Patch(mapInput, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowMapKeyboard)));
        // 原版键盘快捷键和「下一回合」按钮共用 Ui.NextTurn。输入框收到回车后可能失去焦点，
        // 因此以重命名窗口是否仍打开为准，让输入框照常处理回车和输入法。
        harmony.Patch(nextTurn, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowNextTurn)));
        // 原版切页和打开确认框时立即释放画布及其射线检测。帮助、存读档等其他入口
        // 仍在 LateUpdate 后检查，覆盖舰队栏本帧更新完才弹出窗口的情况。
        var checkMap = new HarmonyMethod(typeof(FleetPanelInput), nameof(CheckMapSurface));
        harmony.Patch(menu, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowMenu)), postfix: checkMap);
        harmony.Patch(message, postfix: checkMap);
        harmony.Patch(page, postfix: checkMap);
        harmony.Patch(uiLate, postfix: checkMap);
        harmony.Patch(unload, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(ResetConstruction)));
        // 游戏和 TAF 镜头都单独检查 IsWorldMap。只在本次镜头更新内屏蔽属于面板的输入，
        // 其余系统读取真实页签，且面板外的镜头拖动和滚轮仍由游戏处理。
        harmony.Patch(update,
            prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(BeginCamera)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(FleetPanelInput), nameof(EndCamera)));
        harmony.Patch(worldQuery, postfix: new HarmonyMethod(typeof(FleetPanelInput), nameof(MapInput)) { priority = Priority.Last });
    }

    private static bool AllowClick()
    {
        // 原版 DetectClick 在右键按下时就可能转发世界坐标。这里先登记归属，
        // 等 Mod 更新在松手时执行回退，避免同一次点击先向原版派令。
        BeginRightBack();
        var mod = Mod.Instance;
        return !RightBackOwnsPress && mod?.Picker.IsPickingOnMap != true && mod?.Construction?.Picking != true
            && mod?.Construction?.OwnsPointer != true && mod?.StandingFleets?.CommandOpen != true
            && mod?.StandingFleets?.OwnsPointer != true;
    }
    private static bool AllowPortClick(MapUI.__c__DisplayClass65_0 __instance, PointerEventData __0)
    {
        var mod = Mod.Instance;
        if (mod == null) return true;
        var fleets = mod.StandingFleets;
        var construction = mod.Construction;
        if (RightBackOwnsPress || construction?.OwnsPointer == true || fleets?.OwnsPointer == true) return false;
        // 原版页选港、在建舰分配和现役移动共享同一旗标入口。未接管时放行以打开原版港口详情。
        bool legacy = mod.Picker.IsPickingOnMap;
        bool building = construction?.Picking == true;
        bool moving = fleets?.PickingMovement == true;
        if (!moving && fleets?.CommandOpen == true) return false;
        bool picking = legacy || building || moving;
        if (__0 == null || __0.button != PointerEventData.InputButton.Left) return !building && !moving;
        if (!picking && (_loggedMapClick || !mod.ProbeLogs)) return true;
        try
        {
            var icon = __instance.port;
            var element = icon ? icon.GetComponentInParent<CampaignMapElement>() : null;
            // 同一省份可能有多个港口。候选和写入都按地图元素的港口 ID，省份 ID 仅用于诊断。
            var portId = element ? element!.Id : null;
            var provinceId = icon ? icon.ProvinceId : null;
            if (!_loggedMapClick && mod.ProbeLogs && !string.IsNullOrEmpty(provinceId))
            {
                _loggedMapClick = true;
                mod.Probe($"Native map icon clicked: port {portId ?? "<unknown>"}, province {provinceId}.");
            }
            if (!picking) return true;

            // 港旗可能没有原版拖动处理器，同时检查本次按下到松开的距离。
            bool dragged = __0.dragging || PastDragThreshold(__0.pressPosition, __0.position);
            if (legacy) return !mod.Picker.ConsumePortClick(portId, provinceId, dragged);
            if (dragged) return false;
            if (building) construction!.PickPort(portId);
            else if (!string.IsNullOrEmpty(portId) && CampaignMap.PortsDb.PortById.TryGetValue(portId, out var port) && port)
                fleets!.PickPort(port);
        }
        catch (Exception error)
        {
            if (legacy) mod.Picker.Discard();
            if (building) construction!.CancelPicking();
            mod.LoggerInstance.Warning($"Fleet map port hook failed: {error}");
        }
        return !picking;
    }

    internal static bool SurfaceAvailable(GameManager manager, Ui ui)
    {
        if (manager.CurrentStateUI != GameManager.UIState.WorldMap || ui.isShownPopupMenu
            || ui.showMessageShow || ui.showHelpTopics || BasePopupWindow.IsAnyPopupActive)
            return false;
        var map = ui.WorldMapWindow;
        var settings = ui.SettingsMenu?.Root;
        var saveLoad = ui.SaveLoad;
        var world = ui.worldUi;
        return world && world.activeInHierarchy && map && map.activeInHierarchy
            && !(settings && settings!.activeInHierarchy) && !(saveLoad && saveLoad.gameObject.activeInHierarchy);
    }

    private static bool EscapeBelongsToPanel() => Input.GetKeyDown(KeyCode.Escape) && HandleEscape();

    internal static bool HandleEscape()
    {
        var mod = Mod.Instance;
        var construction = mod?.Construction;
        var fleets = mod?.StandingFleets;
        if (construction?.EscapeConsumed == true || fleets?.EditingText == true) return true;
        if (construction?.HasEscapeInteraction == true && construction.ConsumeEscape()) return true;
        // 左侧的编辑和菜单先接收 Esc。只有没有活动操作时，Esc 才收起右侧的浏览名册。
        return fleets?.WantsEscape == true || construction?.ConsumeEscape() == true;
    }

    internal static bool PastDragThreshold(Vector2 from, Vector2 to)
    {
        var events = EventSystem.current;
        int threshold = events ? Mathf.Max(1, events.pixelDragThreshold) : 5;
        return (to - from).sqrMagnitude >= threshold * threshold;
    }
    private static bool AllowMapKeyboard() => !EscapeBelongsToPanel();
    private static bool AllowNextTurn()
    {
        var mod = Mod.Instance;
        return mod?.StandingFleets?.Renaming != true && mod?.Construction?.Renaming != true;
    }

    private static bool AllowMenu(bool __0) => !__0 || !EscapeBelongsToPanel();
    private static void CheckMapSurface()
    {
        Mod.Instance?.StandingFleets?.HideIfMapBlocked();
        Mod.Instance?.Construction?.HideIfMapBlocked();
    }
    // 在原版释放舰艇、港口和 HUD 之前销毁依附其上的状态。
    private static void ResetConstruction()
    {
        ResetRightBack();
        Mod.Instance?.Construction?.Reset();
    }

    private static void BeginCamera(out bool __state)
    {
        __state = _insidePanelCameraUpdate;
        var mod = Mod.Instance;
        // 从空白海图开始的拖动即使经过面板也交给镜头。输入焦点仍优先，
        // 避免用户正在编辑文本时触发镜头的键盘快捷键。
        _insidePanelCameraUpdate = RightBackBlocksCamera || mod?.StandingFleets?.EditingText == true || mod?.Construction?.EditingText == true
            || (!DraggingMapBack && (mod?.StandingFleets?.OwnsPointer == true || mod?.Construction?.OwnsPointer == true));
    }
    private static void EndCamera(bool __state) => _insidePanelCameraUpdate = __state;
    private static void MapInput(ref bool __result)
    {
        if (_insidePanelCameraUpdate)
            __result = false;
    }
}
