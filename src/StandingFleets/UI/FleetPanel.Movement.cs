using System;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using UnityEngine.EventSystems;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private static readonly Rect CommandStrip = new(418, 881, 1142, 37);
    private bool HasMoveCommand => _expanded && _editor == Editor.None && (_fleet == null ? _checked.Count > 0 : CurrentFleet?.Members.Count > 0);
    internal bool PickingMovement => _moveIds != null;
    // 以完整编制判断全选，搜索或舰种过滤只改变可见行。
    private bool WholeCommandFleet => CurrentFleet is { } fleet && (_checked.Count == 0
        || fleet.Members.Count == _checked.Count && fleet.Members.All(_checked.Contains));

    private FleetCommandScope CommandScope()
    {
        var whole = WholeCommandFleet;
        return new(_fleet, whole, (whole ? CurrentFleet!.Members : _checked).ToArray());
    }
    private string[]? _moveIds;
    private bool _moveWhole;
    private Vector2? _movePress;
    private Hit? _moveButton;
    private FleetDestination? _destination;
    private int _portClickFrame = -1;
    private DeparturePreview? _preview;
    private string _moveTip = "";
    private int _previewOffset;
    private Vector2? _marker;
    private Rect PreviewBounds => new(CommandStrip.x, CommandStrip.y - PreviewRows * 25,
        CommandStrip.width, PreviewRows * 25);
    private int PreviewRows => Math.Min(5, _preview?.Lines.Count ?? 0);
    private bool InsideMovePreview(Vector2 point) => _splitPicking
        ? SplitTableBounds.Contains(point) || SplitDetailsBounds.Contains(point) : PreviewBounds.Contains(point);

    private void BeginMovement()
    {
        if (!HasMoveCommand) return;
        var scope = CommandScope();
        _moveWhole = scope.WholeFleet;
        _moveIds = scope.Members;
        CloseRoleMenu();
        CloseSortMenu();
        EndTextInput();
        CloseContext();
        CloseTypeMenu();
        _moveTip = "点击海面或港口选择目的地，可拖动或缩放地图。";
        _dirty = true;
    }

    private void EndMovement()
    {
        if (_splitPicking) EndSplitReturn();
        _moveIds = null;
        _destination = null;
        _marker = null;
        _movePress = null;
        _moveButton = null;
        _preview = null;
        _previewOffset = 0;
        _dirty = true;
    }

    // 选点使用独立的按下/松手状态，拖图和滚轮仍交给地图镜头。
    private void MovePointer(Vector2 p, Hit? hit, bool down, bool held, bool up, bool escape, float wheel)
    {
        if (escape)
        {
            _escapeFrame = Time.frameCount;
            EndMovement();
            return;
        }
        if (down)
        {
            _moveButton = hit;
            _movePress = hit != null || (!Inside(p) && !OverGameUi(p)) ? p : null;
            if (hit?.Track is { } pressedTrack)
            {
                ScrollTo(pressedTrack, p, begin: true);
                return;
            }
        }
        if (_moveButton?.Track is { } track)
        {
            if (held || up) ScrollTo(track, p, begin: false);
            if (up || !held)
            {
                _moveButton = null;
                _movePress = null;
                _releaseFrame = Time.frameCount;
            }
            return;
        }
        if (wheel != 0 && InsideMovePreview(p))
        {
            int step = wheel > 0 ? -1 : 1;
            if (_splitPicking) ScrollSplitPreview(p, step);
            else
            {
                _previewOffset = Math.Clamp(_previewOffset + step, 0, (_preview?.Lines.Count ?? 0) - PreviewRows);
                _dirty = true;
            }
        }
        if (_movePress is not { } start) return;
        if (PastDragThreshold(start, p) || (!held && !up && !down)) { _movePress = null; _moveButton = null; return; }
        if (!up) return;
        _movePress = null;
        if (_moveButton is { } source)
        {
            _moveButton = null;
            if (hit?.Bounds == source.Bounds && hit.Id == source.Id) hit.Click?.Invoke();
            _releaseFrame = Time.frameCount;
            return;
        }
        if (Inside(p) || OverGameUi(p) || _portClickFrame == Time.frameCount) return;
        // 沿用地图摄像机和真实地图碰撞体，避免读到上一帧的 lastMousePosition。
        var camera = Camera.main;
        var collider = CampaignMap.Instance?.Collider;
        var pixel = new Vector3(p.x * Screen.width / Width, (Height - p.y) * Screen.height / Height);
        if (camera && collider && collider!.Raycast(camera!.ScreenPointToRay(pixel), out var point, float.MaxValue))
        {
            var port = CampaignMap.Instance!.ClickOnPort(point.point);
            if (port) PickPort(port!);
            else if (!_splitPicking) PreviewMovement(point.point);
        }
    }

    private static bool OverGameUi(Vector2 p)
    {
        var events = EventSystem.current;
        if (!events) return false;
        // 按下、松手各检查一次当前像素。EventSystem 的缓存有时仍是上一帧停留的按钮。
        var pointer = new PointerEventData(events)
        {
            position = new Vector2(p.x * Screen.width / Width, (Height - p.y) * Screen.height / Height)
        };
        var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
        events.RaycastAll(pointer, hits);
        for (int i = 0; i < hits.Count; i++)
            if (hits[i].module?.TryCast<UnityEngine.UI.GraphicRaycaster>() != null) return true;
        return false;
    }

    internal void PickPort(PortElement port)
    {
        if (!PickingMovement) return;
        _portClickFrame = Time.frameCount;
        if (_splitPicking) { PickSplitCenter(port); return; }
        var point = port.WorldCoord;
        PreviewDestination(new(point.x, point.y, point.z, port.Id));
    }

    private void PreviewMovement(Vector3 point) => PreviewDestination(new(point.x, point.y, point.z));

    private void PreviewDestination(FleetDestination point)
    {
        try
        {
            _preview = _controller.PreviewDeparture(_fleet, _moveIds!, point);
            _destination = point;
            _previewOffset = 0;
            _moveTip = $"{DestinationName(point)} · 立即 {_preview.Count - _preview.Waiting} · 待执行 {_preview.Waiting} · 无法执行 {_moveIds!.Length - _preview.Count}";
            if (_preview.Lines.Count > PreviewRows) _moveTip += " · 滚轮查看各批";
        }
        catch (Exception ex)
        {
            _preview = null;
            _destination = null;
            _moveTip = ex.Message;
        }
        UpdateMoveMarker();
        _dirty = true;
    }

    private void ConfirmMovement()
    {
        if (_destination is not { } point || _preview == null) return;
        try
        {
            if (_controller.Dispatch(_fleet, _moveIds!, _moveWhole, point, _preview, out var current))
                EndMovement();
            else
            {
                _preview = current;
                _previewOffset = 0;
                _moveTip = $"调遣清单已变化，当前可接令 {current.Count} 艘。请重新核对。";
            }
        }
        catch (Exception ex) { _preview = null; _moveTip = ex.Message; }
        _dirty = true;
    }

    private static string DestinationName(FleetDestination point)
    {
        // 原版反投影方法每次调用都会写一条 Unity 错误日志。这里直接标注海图坐标。
        if (point.PortId is { } id)
            return CampaignMap.PortsDb.PortById.TryGetValue(id, out var port) && port ? port.Name : id;
        return $"海图 X {point.X:0.0} / Z {point.Z:0.0}";
    }

    private void UpdateMoveMarker()
    {
        if (_splitPicking) return;
        Vector2? next = null;
        if (_destination is { } point && Camera.main is { } camera)
        {
            var screen = camera.WorldToScreenPoint(new(point.X, point.Y, point.Z));
            if (screen.z > 0) next = new Vector2(screen.x * Width / Screen.width, Height - screen.y * Height / Screen.height);
        }
        if (_marker != next) { _marker = next; _dirty = true; }
    }

    private void DrawMovePicker()
    {
        if (_splitPicking) { DrawSplitPicker(); return; }
        var ui = _surface!;
        if (_marker is { } marker)
            ui.Draw(new Rect(marker.x - 11, marker.y - 11, 22, 22), Active, "+", 19, true, raycast: false);
        ui.Frame(CommandStrip);
        Control(new Rect(CommandStrip.x + 5, CommandStrip.y + 3, 105, 31), "取消", EndMovement);
        if (_preview?.Count > 0)
            Control(new Rect(CommandStrip.x + 115, CommandStrip.y + 3, 155, 31), "确认移动", ConfirmMovement, active: true);
        ui.Frame(InfoStrip);
        ui.Draw(Inset(InfoStrip, 3), Panel, $"  {CurrentFleet?.Name ?? "未编组"} · {(_moveWhole ? "整队" : "所选")} {_moveIds!.Length} 艘　{_moveTip}", 16);
        if (PreviewRows != 0) ui.Frame(PreviewBounds);
        for (int i = 0; i < PreviewRows; i++)
            ui.Draw(new Rect(PreviewBounds.x + 2, PreviewBounds.y + i * 25 + 1, PreviewBounds.width - 4, 24), Cell,
                "  " + _preview!.Lines[i + _previewOffset], 15);
    }
}
