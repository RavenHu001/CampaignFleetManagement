using System;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CampaignFleetManagement;

/// <summary>协调名册与原版地图、镜头和回合输入。</summary>
internal static partial class FleetPanelInput
{
    [ThreadStatic] private static CameraInput _cameraInput;
    private static bool _loggedMapClick;
    private static bool _fleetMovePress;
    private static int _fleetMoveDownFrame = -1, _fleetMoveReleaseFrame = -1;
    private record struct CameraInput(bool BlockMouse, bool BlockKeyboard);

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var worldClick = AccessTools.DeclaredMethod(typeof(CampaignMap), nameof(CampaignMap.OnClickDetected), new[] { typeof(Vector3) });
        // 原生 MapUI.<InitPortsUI>b__0 是地图旗标的点击回调。升级游戏后应复核这个生成的符号。
        var portClick = AccessTools.DeclaredMethod(typeof(MapUI.__c__DisplayClass65_0), "_InitPortsUI_b__0", new[] { typeof(PointerEventData) });
        // 舰队和两种战斗标记通过各自的 UI 回调打开详情，不经过 OnClickDetected。
        var groupClick = AccessTools.DeclaredMethod(typeof(MapUI.__c__DisplayClass75_0), "_RefreshMovingGroups_b__7", new[] { typeof(PointerEventData) });
        var battleClick = AccessTools.DeclaredMethod(typeof(MapUI.__c__DisplayClass82_0), "_RefreshBattles_b__0", Type.EmptyTypes);
        var subBattleClick = AccessTools.DeclaredMethod(typeof(MapUI.__c__DisplayClass82_2), "_RefreshBattles_b__3", Type.EmptyTypes);
        var update = AccessTools.DeclaredMethod(typeof(Cam), nameof(Cam.Update));
        var cameraMouse = AccessTools.DeclaredMethod(typeof(GameManager), nameof(GameManager.CanHandleMouseInput), Type.EmptyTypes);
        var cameraKeyboard = AccessTools.DeclaredMethod(typeof(GameManager), nameof(GameManager.CanHandleKeyboardInput), Type.EmptyTypes);
        var moveKeys = AccessTools.DeclaredMethod(typeof(Cam), nameof(Cam.GetKeyboardInputForMoveCam), new[] { typeof(bool), typeof(bool) });
        var menu = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.ShowPopupMenuBasic), new[] { typeof(bool), typeof(string), typeof(bool) });
        var message = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.ShowMessageGeneric),
            new[] { typeof(string), typeof(Il2CppSystem.Action), typeof(Il2CppSystem.Action), typeof(Il2CppSystem.Action) });
        var page = AccessTools.DeclaredMethod(typeof(GameManager), nameof(GameManager.ChangeStateUI), new[] { typeof(GameManager.UIState), typeof(bool) });
        var uiLate = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.LateUpdate), Type.EmptyTypes);
        var nextTurn = AccessTools.DeclaredMethod(typeof(Ui), nameof(Ui.NextTurn), new[] { typeof(bool) });
        var mapInput = AccessTools.DeclaredMethod(typeof(CampaignMap), nameof(CampaignMap.DetectClick), Type.EmptyTypes);
        var unload = AccessTools.DeclaredMethod(typeof(GameManager), nameof(GameManager.UnloadCampaign), Type.EmptyTypes);
        if (worldClick == null || portClick == null || groupClick == null || battleClick == null || subBattleClick == null
            || update == null || cameraMouse == null || cameraKeyboard == null || moveKeys == null
            || menu == null || message == null || page == null || uiLate == null || nextTurn == null
            || mapInput == null || unload == null)
            throw new MissingMethodException("无法绑定舰队栏地图输入入口。");
        var click = new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowClick)) { priority = Priority.First };
        harmony.Patch(worldClick, prefix: click);
        harmony.Patch(portClick, prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowPortClick))
            { priority = Priority.First });
        var markerClick = new HarmonyMethod(typeof(FleetPanelInput), nameof(AllowMapMarkerClick)) { priority = Priority.First };
        harmony.Patch(groupClick, prefix: markerClick);
        harmony.Patch(battleClick, prefix: markerClick);
        harmony.Patch(subBattleClick, prefix: markerClick);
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
        // 原版和 TAF 都在 Cam.Update 内分别查询鼠标和键盘能否操作镜头。
        // 将屏蔽范围限制在这次更新内，世界地图状态继续由游戏和选港入口维护。
        harmony.Patch(update,
            prefix: new HarmonyMethod(typeof(FleetPanelInput), nameof(BeginCamera)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(FleetPanelInput), nameof(EndCamera)));
        harmony.Patch(cameraMouse, postfix: new HarmonyMethod(typeof(FleetPanelInput), nameof(FilterCameraMouse)) { priority = Priority.Last });
        harmony.Patch(cameraKeyboard, postfix: new HarmonyMethod(typeof(FleetPanelInput), nameof(FilterCameraKeyboard)) { priority = Priority.Last });
        harmony.Patch(moveKeys, postfix: new HarmonyMethod(typeof(FleetPanelInput), nameof(AfterCameraMoveKeys)));
    }

    private static bool AllowClick()
    {
        // 原版 DetectClick 在右键按下时就可能转发世界坐标。这里先登记归属，
        // 等 Mod 更新在松手时执行回退，避免同一次点击先向原版派令。
        BeginRightBack();
        var mod = Mod.Instance;
        return !RightBackOwnsPress && !FleetMoveOwnsPress() && mod?.Picker.IsPickingOnMap != true && mod?.Construction?.Picking != true
            && mod?.Construction?.OwnsPointer != true && mod?.StandingFleets?.CommandOpen != true
            && mod?.StandingFleets?.OwnsPointer != true;
    }

    private static bool AllowMapMarkerClick() => !FleetMoveOwnsPress() && Mod.Instance?.StandingFleets?.PickingFleetMove != true;

    internal static void UpdateFleetMovePress()
    {
        // 原版事件系统可能先于 Mod 更新。两个入口读取同一次按下，松手帧即使命令已关闭也保留归属。
        int frame = Time.frameCount;
        if (_fleetMoveDownFrame != frame && Input.GetMouseButtonDown(0))
        {
            _fleetMoveDownFrame = frame;
            _fleetMovePress = Mod.Instance?.StandingFleets?.PickingFleetMove == true;
        }
        if (!_fleetMovePress || Input.GetMouseButton(0) || _fleetMoveDownFrame == frame) return;
        _fleetMovePress = false;
        if (Input.GetMouseButtonUp(0)) _fleetMoveReleaseFrame = frame;
    }

    private static bool FleetMoveOwnsPress()
    {
        UpdateFleetMovePress();
        return _fleetMovePress || _fleetMoveReleaseFrame == Time.frameCount;
    }

    internal static void ResetFleetMovePress()
    {
        _fleetMovePress = false;
        _fleetMoveDownFrame = _fleetMoveReleaseFrame = -1;
    }

    private static bool AllowPortClick(MapUI.__c__DisplayClass65_0 __instance, PointerEventData __0)
    {
        var mod = Mod.Instance;
        if (mod == null) return true;
        var fleets = mod.StandingFleets;
        var construction = mod.Construction;
        if (RightBackOwnsPress || construction?.OwnsPointer == true || fleets?.OwnsPointer == true) return false;
        // 移动跟随现有港旗回调预览目的港。若原移动已退出，旧手势不能落入下一项选港或打开港口详情。
        if (__0?.button == PointerEventData.InputButton.Left && FleetMoveOwnsPress() && fleets?.PickingFleetMove != true)
            return false;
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
        ResetFleetMovePress();
        Mod.Instance?.Construction?.Reset();
    }

    private static void BeginCamera(out CameraInput __state)
    {
        __state = _cameraInput;
        var mod = Mod.Instance;
        // 从空白海图开始的拖动可经过面板。文本输入焦点优先于镜头的鼠标和键盘操作。
        bool editingText = mod?.StandingFleets?.EditingText == true || mod?.Construction?.EditingText == true;
        bool blockMouse = editingText || RightBackBlocksCamera
            || (!DraggingMapBack && (mod?.StandingFleets?.OwnsPointer == true || mod?.Construction?.OwnsPointer == true));
        _cameraInput = new(blockMouse, editingText);
        // TAF 的进行中拖动可跳过鼠标输入检查。面板接管时结束该镜头拖动。
        if (blockMouse) Cam.IsDrag = false;
    }

    private static void EndCamera(CameraInput __state) => _cameraInput = __state;

    private static void FilterCameraMouse(ref bool __result)
    {
        if (_cameraInput.BlockMouse) __result = false;
    }

    private static void FilterCameraKeyboard(ref bool __result)
    {
        if (_cameraInput.BlockKeyboard) __result = false;
    }

    private static void AfterCameraMoveKeys()
    {
        // 原版在读取移动键后又用键盘许可检查屏幕边缘平移。指针归面板时跳过这一步，
        // 防止边缘平移覆盖已读取的键盘移动量。TAF 的战役镜头只做前一次查询。
        if (_cameraInput.BlockMouse) _cameraInput.BlockKeyboard = true;
    }
}
