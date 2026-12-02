using System;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal static partial class FleetPanelInput
{
    internal enum RosterSide { Fleet, Construction }
    private enum BackArea { Map, FleetRoster, ConstructionRoster }

    // 回退候选在按下和松手时各解析一次。记录相等要求区域、面板和动作一致，
    // Scope 再区分使用同一动作的不同舰队、舰艇或港口，避免用旧手势回退新对象。
    internal readonly record struct BackStep(Action Apply, bool IsWorkflow = false, string? Scope = null);
    private readonly record struct BackTarget(BackArea Area, RosterSide Side, BackStep Step);
    private readonly record struct BackPress(Vector2 Position, BackTarget Target, bool Dragged = false);

    private static RosterSide _lastRoster;
    private static BackPress? _backPress;
    private static int _backDownFrame = -1, _backReleaseFrame = -1;

    // 拖动超过阈值后仍持有地图点击的归属，直至松手。镜头单独按起点区域判定。
    internal static bool RightBackOwnsPress => _backPress.HasValue || _backReleaseFrame == Time.frameCount;
    internal static bool FleetBackPending => _backPress is { Dragged: false, Target.Side: RosterSide.Fleet };
    private static bool RightBackBlocksCamera => _backPress is { Target.Area: not BackArea.Map };
    private static bool DraggingMapBack => _backPress is { Target.Area: BackArea.Map } press && Input.GetMouseButton(1)
        && (press.Dragged || PastDragThreshold(press.Position, Input.mousePosition));

    internal static void NoteRosterInput(RosterSide side) => _lastRoster = side;

    private static void BeginRightBack()
    {
        // 原版可能先处理按下。原版钩子与 Mod 更新都从同一次按下读取归属。
        if (!Input.GetMouseButtonDown(1) || _backDownFrame == Time.frameCount) return;
        _backDownFrame = Time.frameCount;
        var position = (Vector2)Input.mousePosition;
        _backPress = !Input.GetKeyDown(KeyCode.Escape) && ResolveRightBack(position) is { } target
            ? new(position, target) : null;
    }

    internal static void UpdateRightBack()
    {
        if (Input.GetKeyDown(KeyCode.Escape)) { _backPress = null; return; }
        BeginRightBack();
        if (_backPress is not { } press) return;
        var position = (Vector2)Input.mousePosition;
        if (!press.Dragged && PastDragThreshold(press.Position, position))
            _backPress = press = press with { Dragged = true };
        if (Input.GetMouseButtonUp(1))
        {
            _backPress = null;
            // 即使回退收起了整个面板，本帧的其他输入入口仍应看到这次松手已被接管。
            _backReleaseFrame = Time.frameCount;
            // 布局或上层状态变化后，旧手势不能落到另一个窗口或下面一层。
            if (!press.Dragged && ResolveRightBack(position) == press.Target)
            {
                NoteRosterInput(press.Target.Side);
                press.Target.Step.Apply();
            }
        }
        else if (!Input.GetMouseButton(1) && !Input.GetMouseButtonDown(1)) _backPress = null;
    }

    private static BackTarget? ResolveRightBack(Vector2 screen)
    {
        var mod = Mod.Instance;
        var fleets = mod?.StandingFleets;
        var construction = mod?.Construction;
        if (fleets?.HasPointerGesture == true || construction?.HasPointerGesture == true) return null;

        var point = FromScreen(screen);
        // 右侧画布层级更高。命中面板后，由该面板决定是不是留白。舰船行或具体控件
        // 返回空候选时直接结束判定，保留本地右键菜单，也避免回退到另一侧或地图。
        if (construction?.ContainsPointer(point) == true)
            return construction.RightBackStep(point) is { } right ? new(BackArea.ConstructionRoster, RosterSide.Construction, right) : null;
        if (fleets?.ContainsPointer(point) == true)
            return fleets.RightBackStep(point) is { } left ? new(BackArea.FleetRoster, RosterSide.Fleet, left) : null;

        var fleetStep = fleets?.RightBackStep(null);
        var constructionStep = construction?.RightBackStep(null);
        if ((fleetStep == null && constructionStep == null) || OverGameUi(screen)) return null;

        // 空白海图没有归属面板。先处理进行中的操作，同级再按最近一次名册输入决定。
        bool constructionFirst = constructionStep != null && (fleetStep == null
            || (constructionStep.Value.IsWorkflow != fleetStep.Value.IsWorkflow
                ? constructionStep.Value.IsWorkflow : _lastRoster == RosterSide.Construction));
        return constructionFirst ? new(BackArea.Map, RosterSide.Construction, constructionStep!.Value)
            : new(BackArea.Map, RosterSide.Fleet, fleetStep!.Value);
    }

    internal static bool OverInput(TMP_InputField? field, Vector2 point) => field && field!.gameObject.activeInHierarchy
        && field.transform.TryCast<RectTransform>() is { } rect && ScreenBounds(rect).Contains(point);

    internal static bool OverGameUi(Vector2 screen)
    {
        var events = EventSystem.current;
        if (!events) return false;
        // 重新射线检测本帧的屏幕像素。EventSystem 的悬停结果有时仍指向上一帧的控件。
        var pointer = new PointerEventData(events) { position = screen };
        var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
        events.RaycastAll(pointer, hits);
        for (int i = 0; i < hits.Count; i++)
            if (hits[i].module?.TryCast<UnityEngine.UI.GraphicRaycaster>() != null) return true;
        return false;
    }

    internal static void ResetRightBack()
    {
        _backPress = null;
        _backDownFrame = _backReleaseFrame = -1;
        _lastRoster = RosterSide.Fleet;
    }
}
