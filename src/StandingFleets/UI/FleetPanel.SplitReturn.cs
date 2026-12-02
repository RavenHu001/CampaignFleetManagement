using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private static readonly int[] SplitRanges = { 0, 250, 500, 1000, 2000 };
    private static readonly Color RangeInk = new(.69f, .9f, .85f, .82f);
    private static readonly (Vector2 Start, Vector2 End)[] RangeDashes = Enumerable.Range(0, 48).Select(index =>
    {
        float angle = index * (2 * Mathf.PI / 48);
        float end = angle + 2 * Mathf.PI * .64f / 48;
        return (new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)), new Vector2(Mathf.Cos(end), Mathf.Sin(end)));
    }).ToArray();

    private bool _splitPicking, _splitConfirming;
    private int _splitRange;
    private SplitReturnStrategy _splitStrategy;
    private StandingFleetController.SplitRouteCache? _splitRoutes;
    private IEnumerator<SplitReturnPreview?>? _splitWork;
    private SplitReturnPreview? _splitPreview;
    private readonly List<GameObject> _splitFlags = new();
    private string? _splitHover;
    private string _splitMessage = "";
    private Matrix4x4? _splitView;
    private Vector2Int _splitScreen;
    private Vector2? _splitPointer;

    private void BeginSplitReturn()
    {
        if (CurrentFleet is not { Members.Count: > 0 } fleet || !HasMoveCommand) return;
        BeginMovement();
        _moveIds = fleet.Members.ToArray();
        _moveWhole = true;
        _splitPicking = true;
        _splitRange = 500;
        _splitStrategy = SplitReturnStrategy.Concentrate;
        _splitMessage = "在地图上选择本国港口作为中心港。";
    }

    private void EndSplitReturn()
    {
        _splitWork?.Dispose();
        _splitWork = null;
        _splitRoutes = null;
        _splitPreview = null;
        ClearSplitPreviewDisplay();
        MapPortMarkers.Clear(_splitFlags);
        _splitPicking = _splitConfirming = false;
        _splitHover = null;
        _splitView = null;
        _splitPointer = null;
    }

    private void PickSplitCenter(PortElement port)
    {
        if (!StandingFleetController.OwnsSplitPort(port, G.ui.GetPlayer()))
        {
            _splitMessage = "请选择当前由本国控制的港口。";
            _dirty = true;
            return;
        }
        if (_destination?.PortId == port.Id) return;
        var point = port.WorldCoord;
        _destination = new(point.x, point.y, point.z, port.Id);
        StartSplitPreview(freshRoutes: true);
    }

    private void StartSplitPreview(bool freshRoutes = false, bool confirm = false)
    {
        if (_destination?.PortId is not { } center || _fleet == null) return;
        _splitWork?.Dispose();
        _splitConfirming = confirm;
        _splitPointer = null;
        if (!confirm)
        {
            _splitPreview = null;
            ClearSplitPreviewDisplay();
            MapPortMarkers.Clear(_splitFlags);
        }
        if (freshRoutes || _splitRoutes == null) _splitRoutes = new();
        _splitMessage = confirm ? "正在重新核对港容和航路…" : "正在计算候选港与分配方案…";
        _splitWork = _controller.PreviewSplitReturn(_fleet, _moveIds!, center, _splitRange, _splitStrategy, _splitRoutes).GetEnumerator();
        _dirty = true;
    }

    private void UpdateSplitPreview()
    {
        if (!_splitPicking) return;
        if (_splitWork != null)
        {
            try
            {
                long started = Stopwatch.GetTimestamp();
                for (int i = 0; i < 2 && (i == 0 || Stopwatch.GetTimestamp() - started < Stopwatch.Frequency * .0015); i++)
                {
                    if (!_splitWork.MoveNext()) throw new InvalidOperationException("智能归港预览未完成，请重新选港。");
                    if (_splitWork.Current is not { } ready) continue;
                    _splitWork.Dispose();
                    _splitWork = null;
                    string center = _destination!.PortId!;
                    bool confirm = _splitConfirming && _splitPreview != null;
                    _splitConfirming = false;
                    if (confirm && ready.Count > 0 && ready.StillMatches(_splitPreview!))
                    {
                        if (_controller.DispatchSplitReturn(_fleet!, _moveIds!, center, ready, _splitRoutes!))
                            EndMovement();
                        else
                        {
                            StartSplitPreview(freshRoutes: true);
                            _splitMessage = "港口状态已变化，正在重新计算分配…";
                        }
                        return;
                    }
                    _splitPreview = ready;
                    _splitMessage = confirm ? "分配已变化，请重新核对。" : "";
                    SetSplitPreviewDisplay(ready);
                    var flags = _splitAssigned.Where(port => port.Load.Id != center).Select(port => port.Load.Id).ToHashSet(StringComparer.Ordinal);
                    if (flags.Count > 0) MapPortMarkers.Show(flags, _splitFlags);
                    else MapPortMarkers.Clear(_splitFlags);
                    break;
                }
            }
            catch (Exception error)
            {
                _splitWork?.Dispose();
                _splitWork = null;
                _splitConfirming = false;
                _splitPreview = null;
                _splitRoutes = null;
                _destination = null;
                MapPortMarkers.Clear(_splitFlags);
                ClearSplitPreviewDisplay();
                _splitMessage = error.Message;
                _dirty = true;
            }
        }

        var camera = Camera.main;
        if (!camera || _destination == null) return;
        var view = camera!.projectionMatrix * camera.worldToCameraMatrix;
        var screen = new Vector2Int(Screen.width, Screen.height);
        if (_splitView != view || _splitScreen != screen)
        {
            _splitView = view;
            _splitScreen = screen;
            _splitPointer = null;
            _dirty = true;
        }
        var pointer = Pointer();
        if (_splitPointer == pointer) return;
        _splitPointer = pointer;
        string? hovered = null;
        float nearest = 27 * 27;
        if (!InsideLayout(pointer))
            foreach (var port in _splitAssigned)
                foreach (var point in SplitFlagPoints(camera, port.Destination))
                {
                    float distance = (point - pointer).sqrMagnitude;
                    if (distance >= nearest) continue;
                    hovered = port.Load.Id;
                    nearest = distance;
                }
        if (_splitHover != hovered) { _splitHover = hovered; _dirty = true; }
    }

    private void DrawSplitPicker()
    {
        var ui = _surface!;
        DrawSplitMap(ui);
        ui.Frame(CommandStrip);
        var cancel = new Rect(CommandStrip.x + 5, CommandStrip.y + 3, 66, 31);
        Control(cancel, "取消", EndMovement);
        for (int i = 0; i < SplitRanges.Length; i++)
        {
            int range = SplitRanges[i];
            var label = range == 0 ? "仅中心港" : $"{range:N0} 公里";
            Control(new Rect(cancel.xMax + 7 + i * 106, cancel.y, 101, 31), label, () =>
            {
                if (_splitRange == range) return;
                _splitRange = range;
                StartSplitPreview();
                _dirty = true;
            }, active: _splitRange == range);
        }
        Control(new Rect(CommandStrip.x + 614, cancel.y, 112, 31), "集中驻泊", () => ChangeStrategy(SplitReturnStrategy.Concentrate),
            active: _splitStrategy == SplitReturnStrategy.Concentrate);
        Control(new Rect(CommandStrip.x + 732, cancel.y, 112, 31), "均衡港容", () => ChangeStrategy(SplitReturnStrategy.Balance),
            active: _splitStrategy == SplitReturnStrategy.Balance);
        bool canConfirm = _splitWork == null && _splitPreview?.Count > 0;
        Control(new Rect(CommandStrip.xMax - 176, cancel.y, 170, 31), _splitConfirming ? "正在复核…" : "确认智能归港",
            () => StartSplitPreview(freshRoutes: true, confirm: true), active: canConfirm, enabled: canConfirm);
        if (_destination != null && _splitRange > 0)
            ui.Draw(new Rect(CommandStrip.x + 851, cancel.y, 109, 31), Panel, "直线参考圈", 14, true, ink: Muted);
        DrawSplitSummary(ui);
        DrawSplitPreview(ui);
    }

    private void ChangeStrategy(SplitReturnStrategy strategy)
    {
        if (_splitStrategy == strategy) return;
        _splitStrategy = strategy;
        StartSplitPreview();
        _dirty = true;
    }

    private static Vector2? ProjectSplit(Camera camera, Vector3 world)
    {
        var screen = camera.WorldToScreenPoint(world);
        return screen.z > 0 ? FromScreen(new Vector2(screen.x, screen.y)) : null;
    }

    private static readonly Rect SplitScreenBounds = new(-25, -25, Width + 50, Height + 50);

    private static IEnumerable<Vector2> SplitFlagPoints(Camera camera, FleetDestination port)
    {
        float width = CampaignMap.mapWidth;
        for (int i = -1; i <= 1; i++)
            if (ProjectSplit(camera, new Vector3(port.X + i * width, port.Y, port.Z)) is { } point
                && SplitScreenBounds.Contains(point)) yield return point;
    }

    private void DrawSplitMap(FleetPanelSurface ui)
    {
        if (_destination is not { } center || Camera.main is not { } camera || !camera) return;
        float width = CampaignMap.mapWidth;
        float scale = CampaignMap.WorldKmToUnityDistanceMultiplier;
        if (_splitRange > 0 && scale > 0 && float.IsFinite(scale))
        {
            float radius = _splitRange * scale;
            var expanded = new Rect(-100, -100, Width + 200, Height + 200);
            for (int copy = -1; copy <= 1; copy++)
            {
                float x = center.X + copy * width;
                Vector3 World(Vector2 direction) => new(x + direction.x * radius, center.Y, center.Z + direction.y * radius);
                foreach (var dash in RangeDashes)
                    if (ProjectSplit(camera, World(dash.Start)) is { } start && ProjectSplit(camera, World(dash.End)) is { } end
                        && (expanded.Contains(start) || expanded.Contains(end)))
                        ui.MapSegment(start, end, RangeInk);
            }
        }
        foreach (var point in SplitFlagPoints(camera, center))
            ui.Draw(new Rect(point.x - 11, point.y - 11, 22, 22), Active, "+", 19, true, raycast: false);

        // 展开详情以后，把靠近底栏的标签让到港旗另一侧，保留完整的容量数字。
        var labels = new List<Rect> { CommandStrip, InfoStrip };
        if (SplitTableBounds is { height: > 0 } table) labels.Add(table);
        if (SplitDetailsBounds is { height: > 0 } details) labels.Add(details);
        var pointer = Pointer();
        foreach (var port in _splitAssigned)
            foreach (var point in SplitFlagPoints(camera, port.Destination))
            {
                var label = PlaceSplitMapLabel(point, labels);
                labels.Add(label);
                ui.Draw(label, port.Balance < 0 ? Warning : Active,
                    $"+{port.Arriving} 艘 · +{port.Added:N0} 吨 ｜ {port.Load.Docked:N0} / {port.Load.Capacity:N0} 吨", 14, true, raycast: false);
            }
        var hovered = _splitAssigned.FirstOrDefault(port => port.Load.Id == _splitHover);
        if (hovered == null) return;
        foreach (var point in SplitFlagPoints(camera, hovered.Destination))
            if ((point - pointer).sqrMagnitude < 27 * 27)
            {
                string warning = hovered.Balance < 0 ? $" · 预计超载 {-hovered.Balance:N0} 吨" : "";
                ui.Draw(new Rect(Math.Clamp(point.x + 15, 0, Width - 295), Math.Max(0, point.y - 30), 295, 26), Panel,
                    $"{DestinationName(hovered.Destination)} · {hovered.Load.Km:0.#} 公里{warning}", 14, true, raycast: false);
                break;
            }
    }

    private static Rect PlaceSplitMapLabel(Vector2 point, List<Rect> placed)
    {
        const float width = 255, height = 22;
        // 密集港旗优先使用另一侧，仍重叠时在相邻行让出空间。
        var label = At(point.x + 12, point.y + 11);
        if (Free(label)) return label;
        for (int row = 0; row <= 2; row++)
        {
            var left = At(point.x - width - 12, point.y + 11 + row * (height + 2));
            if (Free(left)) return left;
            var right = At(point.x + 12, point.y - 9 - (row + 1) * (height + 2));
            if (Free(right)) return right;
        }
        return label;

        Rect At(float x, float y) => new(Math.Clamp(x, 0, Width - width), Math.Clamp(y, 0, Height - height), width, height);
        bool Free(Rect rect)
        {
            var gap = Inset(rect, -2);
            return !placed.Any(existing => existing.Overlaps(gap));
        }
    }
}
