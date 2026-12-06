using System;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private bool HasMoveCommand => _expanded && _editor == Editor.None && (_fleet == null ? _checked.Count > 0 : CurrentFleet?.Members.Count > 0);
    internal bool PickingMovement => _moveIds != null;
    internal bool PickingFleetMove => PickingMovement && !_splitPicking;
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
    private FleetDestination? _destination;
    private int _portClickFrame = -1;
    private DeparturePreview? _preview;
    private string _moveTip = "";
    private int _previewOffset;
    private Vector2? _marker;
    private const float MovePreviewRowHeight = 30;
    private static Rect PreviewBounds => new(CommandBody.x, CommandBody.y + 77, CommandBody.width, 180);
    private int PreviewRows => Math.Min(6, _preview?.Lines.Count ?? 0);

    private void BeginMovement(FleetCommandScope scope)
    {
        _moveWhole = scope.WholeFleet;
        _moveIds = scope.Members;
        _moveTip = "";
        _dirty = true;
    }

    private void EndMovement()
    {
        _moveIds = null;
        if (_splitPicking) ClearSplitPreview();
        else ClearMovePreview();
        _splitPicking = false;
    }

    private void ClearMovePreview()
    {
        // 右键清掉这次目标后继续沿用 _moveIds。只有退出或换队才撤掉整个选点会话。
        _destination = null;
        _marker = null;
        _preview = null;
        _moveTip = "";
        _previewOffset = 0;
        _dirty = true;
    }

    // 选点使用独立的按下/松手状态，拖图和滚轮仍交给地图镜头。
    private void CommandPointer(Vector2 p, Hit? hit, bool down, bool held, bool up, bool escape, float wheel)
    {
        if (escape)
        {
            _escapeFrame = Time.frameCount;
            CloseCommand();
            return;
        }
        var pixel = new Vector2(p.x * Screen.width / Width, (Height - p.y) * Screen.height / Height);
        if (down)
        {
            _commandButton = hit;
            _commandPress = hit != null || (PickingMovement && !Inside(p) && !FleetPanelInput.OverGameUi(pixel)) ? p : null;
            if (hit?.Track is { } pressedTrack)
            {
                ScrollTo(pressedTrack, p, begin: true);
                return;
            }
        }
        if (_commandButton?.Track is { } track)
        {
            if (held || up) ScrollTo(track, p, begin: false);
            if (up || !held)
            {
                ClearCommandPress();
                _releaseFrame = Time.frameCount;
            }
            return;
        }
        if (wheel != 0)
        {
            if (Dock.Contains(p)) ScrollCards(-wheel * CardStride / 2);
            else if (Roster.Contains(p))
            {
                int step = wheel > 0 ? -1 : 1;
                if (_splitPicking) ScrollSplitPreview(p, step);
                else if (RoleMenuOpen && _roleReview == null && CommandBody.Contains(p)) ScrollRolePage(step);
                else if (PickingMovement && PreviewBounds.Contains(p)) SetMovePreviewOffset(_previewOffset + step);
            }
        }
        if (_commandPress is not { } start) return;
        if (PastDragThreshold(start, p) || (!held && !up && !down)) { ClearCommandPress(); return; }
        if (!up) return;
        _commandPress = null;
        if (_commandButton is { } source)
        {
            _commandButton = null;
            if (hit?.Bounds == source.Bounds && hit.Id == source.Id) hit.Click?.Invoke();
            _releaseFrame = Time.frameCount;
            return;
        }
        if (!PickingMovement || Inside(p) || FleetPanelInput.OverGameUi(pixel) || _portClickFrame == Time.frameCount) return;
        // 沿用地图摄像机和真实地图碰撞体，避免读到上一帧的 lastMousePosition。
        var camera = Camera.main;
        var collider = CampaignMap.Instance?.Collider;
        if (camera && collider && collider!.Raycast(camera!.ScreenPointToRay(pixel), out var point, float.MaxValue))
        {
            var port = CampaignMap.Instance!.ClickOnPort(point.point);
            if (port) PickPort(port!);
            else if (!_splitPicking) PreviewMovement(point.point);
        }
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
            _moveTip = _preview.Count == 0 ? "当前目标没有可接令舰艇。" : "";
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
        // 控制器在确认时重新组批。原版状态变化时先把新清单交回界面供用户再次核对。
        try
        {
            if (_controller.Dispatch(_fleet, _moveIds!, _moveWhole, point, _preview, out var current))
                CloseCommand();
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
        var ui = _surface!;
        if (_marker is { } marker)
            DrawDestinationBadge(ui, marker);
        var plan = _preview;
        DrawCommandPage("移动舰队", _moveWhole, _moveIds!.Length, "目的地",
            _destination is { } target ? DestinationName(target) : "待选", _moveTip, "确认移动", ConfirmMovement, plan?.Count > 0);
        if (plan == null)
        {
            DrawCommandEmpty(CommandBody, "在海图选择目的地", "左键选择海面或港口。选定后，这里会列出调遣批次及无法接令的原因。");
            return;
        }

        var body = CommandBody;
        int waiting = plan.Waiting;
        int needsNoOrder = plan.Batches.Where(batch => batch.Action is MovementAction.Docked or MovementAction.SameCourse)
            .Sum(batch => batch.Members.Length);
        float metricWidth = (body.width - 12) / 4;
        Metric(0, "立即调遣", plan.Count - waiting - needsNoOrder);
        Metric(1, "无需新令", needsNoOrder);
        Metric(2, "待执行", waiting);
        Metric(3, "无法执行", plan.Rejected.Count, caution: plan.Rejected.Count > 0);

        var list = PreviewBounds;
        int count = plan.Lines.Count;
        float rowWidth = list.width - (count > PreviewRows ? 16 : 0);
        var heading = new Rect(list.x, list.y - 27, rowWidth, 25);
        var originWidth = rowWidth * .41f;
        const float countWidth = 55;
        ui.DrawSkin(heading, ControlFill, "command.table.header");
        ui.Draw(new Rect(heading.x, heading.y, originWidth, heading.height), Color.clear, "调遣批次", 13, ink: Muted);
        ui.Draw(new Rect(heading.x + originWidth, heading.y, countWidth, heading.height), Color.clear, "舰数", 13, true, ink: Muted);
        ui.Draw(new Rect(heading.x + originWidth + countWidth + 4, heading.y, rowWidth - originWidth - countWidth - 4, heading.height),
            Color.clear, "结果", 13, ink: Muted);
        if (count > PreviewRows)
            DrawScrollbar(new Rect(list.xMax - 12, list.y, 12, list.height), count, PreviewRows, _previewOffset, SetMovePreviewOffset);
        for (int i = 0; i < PreviewRows; i++)
        {
            var line = plan.Lines[i + _previewOffset];
            var row = new Rect(list.x, list.y + i * MovePreviewRowHeight, rowWidth, MovePreviewRowHeight - 2);
            ui.DrawSkin(row, Cell, "command.table.row");
            var sourceBounds = new Rect(row.x, row.y, originWidth, row.height);
            if (ui.Draw(sourceBounds, Color.clear, line.Source, 14, maxLines: 1)) AddTooltip(sourceBounds, line.Source);
            ui.Draw(new Rect(row.x + originWidth, row.y, countWidth, row.height), Color.clear,
                $"{line.Count} 艘", 13, true, ink: Muted);
            var resultBounds = new Rect(row.x + originWidth + countWidth + 4, row.y,
                rowWidth - originWidth - countWidth - 4, row.height);
            if (ui.Draw(resultBounds, Color.clear, line.Result, 14, ink: line.Rejected ? Officer : Ink, maxLines: 1))
                AddTooltip(resultBounds, line.Result);
        }

        void Metric(int index, string label, int value, bool caution = false) =>
            DrawCommandMetric(new Rect(body.x + index * (metricWidth + 4), body.y, metricWidth, 42),
                label, $"{value} 艘", caution: caution);
    }

    private static void DrawDestinationBadge(MapPanelSurface ui, Vector2 point)
    {
        var bounds = new Rect(point.x - 11, point.y - 11, 22, 22);
        if (Theme("icon.map.destination") is { } graphic)
            ui.Draw(bounds, Color.white, raycast: false, graphic: graphic);
        else
            ui.Draw(bounds, Active, "+", 19, true, raycast: false);
    }

    private void SetMovePreviewOffset(int offset)
    {
        _previewOffset = Math.Clamp(offset, 0, (_preview?.Lines.Count ?? 0) - PreviewRows);
        _dirty = true;
    }
}
