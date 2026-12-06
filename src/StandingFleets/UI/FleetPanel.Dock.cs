using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private const float DockLeft = 418, DockDefaultRight = 1560;
    private const float CardWidth = 110, CardHeight = 160, CardGap = 6, CardStride = CardWidth + CardGap;
    private const float CreateFleetButtonWidth = 44;
    private const float DockTop = 893, CardY = DockTop + 6;
    internal const float CommandTop = DockTop - 67;
    private float _dockRight = DockDefaultRight;
    private Vector2Int _dockScreen;
    private Rect Dock => new(DockLeft, DockTop, _dockRight - DockLeft, 178);
    private Rect CommandStrip => new(DockLeft, CommandTop, Dock.width, 63);
    // 未编组名册可在零勾选时浏览。选中舰队或勾选舰艇时才显示上方命令栏。
    // 绘制与 InsideLayout 共用这个条件，命令栏隐藏时海图也接回原区域的输入。
    private bool CommandStripVisible => _expanded && (_fleet != null || _checked.Count > 0);
    private float DockUiTop => CommandStripVisible ? CommandTop : DockTop;
    private float CardStart => DockLeft + 80;
    private Rect FleetPoolCard => new(_dockRight - CardWidth - 7, CardY, CardWidth, CardHeight);
    private Rect CreateFleetButton => new(FleetPoolCard.x - CardGap - CreateFleetButtonWidth, CardY, CreateFleetButtonWidth, CardHeight);
    // 只滚动舰队卡这一段。两端筛选、建队和未编组在视口之外，裁切与点击都使用这个边界。
    private Rect CardViewport => new(CardStart, CardY, CreateFleetButton.x - CardGap - CardStart, CardHeight);
    private static float CardContentWidth(int count) => Math.Max(0, count * CardStride - CardGap);
    private float MaximumCardOffset => Math.Max(0, CardContentWidth(VisibleFleets.Count) - CardViewport.width);
    private float CommandButtonWidth => Math.Min(134, CommandStrip.width * .125f);
    private Rect OrderButton(int index) => new(DockLeft + 6 + index * (CommandButtonWidth + 5),
        CommandTop + 5, CommandButtonWidth, 53);
    private Rect RepairReturnButton => new(_dockRight - 132, CommandTop + 5, 126, 53);

    private sealed record FleetSummary(int Count, double? Tons, double? Crew, int AtSea, int InPort, int Repairing, string Composition);
    private int _summaryRevision = -1;
    private readonly Dictionary<string, FleetSummary> _fleetSummaries = new(StringComparer.Ordinal);
    private FleetSummary _unassignedSummary = new(0, 0, 0, 0, 0, 0, "");
    private sealed record Tooltip(Rect Anchor, string Text);
    private readonly List<Tooltip> _tooltips = new();
    private Tooltip? _shownTooltip;
    private CampaignMap? _returnTargetMap;
    private FleetDestination? _namedReturnTarget;
    private string? _returnTargetSea;

    private void MeasureDock()
    {
        var size = new Vector2Int(Screen.width, Screen.height);
        if (_dockScreen == size) return;
        _dockScreen = size;
        float right = DockDefaultRight;
        var nextTurn = G.ui?.NextTurnButton;
        if (nextTurn && nextTurn!.gameObject.activeInHierarchy && nextTurn.transform.TryCast<RectTransform>() is { } rect)
        {
            float edge = ScreenBounds(rect).xMin - 10;
            if (edge > DockLeft + 640) right = Math.Min(right, edge);
        }
        _dockRight = right;
        RevealCard(_fleet);
        _dirty = true;
    }

    private void RevealCard(string? id)
    {
        if (id == null) return;
        var fleets = VisibleFleets;
        for (int i = 0; i < fleets.Count; i++)
        {
            if (fleets[i].Id != id) continue;
            float start = i * CardStride, end = start + CardWidth;
            // 使卡片两侧都落入视口，只移动足够露出整张卡的距离。
            _cardOffset = Math.Clamp(_cardOffset, Math.Max(0, end - CardViewport.width), start);
            return;
        }
    }

    private void RefreshSummaries()
    {
        // 常备舰队统计按完整编制。只有未编组池按当前舰种筛选后汇总，
        // 且须从池中排除所有已编组舰艇，包括卡片当前不可见的舰队成员。
        int revision = _controller.Revision;
        if (_summaryRevision == revision) return;
        _fleetSummaries.Clear();
        var vessels = _controller.Catalog.Vessels;
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fleet in _controller.Fleets)
        {
            _fleetSummaries.Add(fleet.Id, Summarize(fleet.Members.Select(id => vessels.GetValueOrDefault(id))));
            assigned.UnionWith(fleet.Members);
        }
        _unassigned = vessels.Values.Where(vessel => ViewFilter.Includes(vessel.IsSubmarine) && !assigned.Contains(vessel.Id))
            .OrderBy(vessel => vessel.Location, StringComparer.CurrentCulture)
            .ThenBy(vessel => vessel.Name, StringComparer.CurrentCulture)
            .ThenBy(vessel => vessel.Id, StringComparer.Ordinal).ToList();
        _unassignedSummary = Summarize(_unassigned);
        _summaryRevision = revision;
    }

    private FleetSummary SummaryFor(StandingFleet? fleet) => fleet == null ? _unassignedSummary : _fleetSummaries[fleet.Id];

    private static FleetSummary Summarize(IEnumerable<FleetVessel?> ships)
    {
        int count = 0, atSea = 0, inPort = 0, repairing = 0;
        double? tons = 0, crew = 0;
        var types = new CampaignVessels.TypeCounts();
        foreach (var ship in ships)
        {
            count++;
            types.Add(ship?.Type);
            if (ship == null)
            {
                // GUID 仍计入编制舰数。失去舰况快照时，吨位和编制占用用未知值，避免显示偏低的合计。
                tons = crew = null;
                continue;
            }

            tons += ship.ActualTonnage;
            crew += ship.Cost;
            if (ship.AtSea) atSea++;
            if (ship.InPort) inPort++;
            if (ship.SortData.Status == VesselEntity.Status.Repairing) repairing++;
        }
        return new(count, tons, crew, atSea, inPort, repairing, types.Format());
    }

    private static string Tonnage(FleetSummary summary, bool compact = false) => summary.Tons switch
    {
        null => "—",
        >= 10_000 when compact => $"{summary.Tons / 10_000:0.##} 万吨",
        _ => $"{summary.Tons:N0} 吨"
    };

    private void DrawSummary(Rect box, FleetSummary summary, bool? submarine, bool creating = false, bool mixed = false)
    {
        var ui = _surface!;
        var count = new Rect(box.x, box.y, creating ? box.width * .40f : box.width - 152, 20);
        var weight = new Rect(count.xMax, box.y, box.xMax - count.xMax, 20);
        string countLabel = $"{(creating ? "已选" : "舰艇")} {summary.Count} 艘";
        if (!creating && summary.Composition.Length > 0) countLabel += $" · {summary.Composition}";
        var summaryGraphic = Theme("roster.summary.background");
        if (summaryGraphic.HasValue)
            ui.Draw(new Rect(box.x, box.y, box.width, 38), Color.white, raycast: false, graphic: summaryGraphic);
        var countFill = summaryGraphic.HasValue ? Color.clear : Cell;
        var stateFill = summaryGraphic.HasValue ? Color.clear : Panel;
        if (ui.Draw(count, countFill, countLabel, 14, bold: true, maxLines: 1))
            AddTooltip(count, countLabel);
        ui.Draw(weight, countFill, summary.Tons == null ? "总吨位 待核对" : $"总吨位 {Tonnage(summary)}", 14);

        var state = new Rect(box.x, box.y + 20, box.width, 18);
        var track = new Rect(box.x + 4, state.yMax, box.width - 8, 3);
        ui.DrawSkin(track, Line, "bar.capacity.track", raycast: false);
        if (CapacityOf(summary, submarine) is not { } capacity)
        {
            ui.Draw(state, stateFill, mixed ? "水面舰和潜艇须分别编组" : "编制占用 —", 14, ink: mixed ? Officer : Muted);
            return;
        }

        double remainder = capacity.Limit - capacity.Used;
        string balance = remainder < 0 ? $"超额 {-remainder:N0} {capacity.Unit}"
            : remainder > 0 ? $"余 {remainder:N0} {capacity.Unit}" : "已满";
        ui.Draw(state, stateFill, CapacityLabel(capacity) + " · " + balance, 14, ink: remainder < 0 ? Officer : Ink);
        DrawCapacityFill(track, capacity);
    }

    private readonly record struct FleetCapacity(double Used, double Limit, string Unit);

    private FleetCapacity? CapacityOf(FleetSummary summary, bool? submarine)
    {
        // 水面编制按满编舰员数计算，潜艇按艘数。混编或上限未知时不给出占用比例。
        if (submarine == null) return null;
        double? used = submarine.Value ? summary.Count : summary.Crew;
        double limit = submarine.Value ? _controller.Catalog.SubLimit : _controller.Catalog.SurfaceLimit;
        return used is { } amount && limit > 0 && double.IsFinite(limit)
            ? new(amount, limit, submarine.Value ? "艘" : "人") : null;
    }

    private static string CapacityLabel(FleetCapacity capacity) =>
        $"编制占用 {capacity.Used:N0} / {capacity.Limit:N0} {capacity.Unit}";

    private void DrawCapacityFill(Rect track, FleetCapacity capacity)
    {
        float filled = track.width * (float)Math.Clamp(capacity.Used / capacity.Limit, 0, 1);
        if (filled > 0)
            _surface!.DrawSkin(new Rect(track.x, track.y, filled, track.height), capacity.Used > capacity.Limit ? Officer : Accent,
                capacity.Used > capacity.Limit ? "bar.capacity.fill.warning" : "bar.capacity.fill.normal", raycast: false);
    }

    private void DrawDock()
    {
        var ui = _surface!;
        Color dockFill = ViewFilter switch
        {
            FleetViewFilter.Submarine => new Color(.079f, .089f, .155f),
            FleetViewFilter.Surface => new Color(.044f, .123f, .126f),
            _ => Panel
        };
        ui.Frame(Dock, "fleet.dock", fill: dockFill);
        var fleets = VisibleFleets;
        if (ViewFilter != FleetViewFilter.All)
            ui.Draw(new Rect(Dock.x + 1, Dock.y + 1, Dock.width - 2, 3), FleetTint(ViewFilter), raycast: false);
        _cardOffset = Math.Clamp(_cardOffset, 0, MaximumCardOffset);
        var viewport = CardViewport;
        float railX = DockLeft + 7;
        const float filterHeight = (CardHeight - 2 * CardGap) / 3;
        DrawViewFilter(new Rect(railX, CardY, 66, filterHeight), FleetViewFilter.All, "全部");
        DrawViewFilter(new Rect(railX, CardY + filterHeight + CardGap, 66, filterHeight), FleetViewFilter.Surface, "▲ 水面",
            "水面", "icon.fleet.surface");
        DrawViewFilter(new Rect(railX, CardY + 2 * (filterHeight + CardGap), 66, filterHeight), FleetViewFilter.Submarine, "◆ 潜艇",
            "潜艇", "icon.fleet.submarine");

        ui.BeginClip(viewport);
        int first = Mathf.FloorToInt(_cardOffset / CardStride);
        for (int i = first; i < fleets.Count; i++)
        {
            float x = CardStart + i * CardStride - _cardOffset;
            if (x >= viewport.xMax) break;
            float left = Math.Max(x, viewport.xMin), right = Math.Min(x + CardWidth, viewport.xMax);
            if (left >= right) continue;
            var fleet = fleets[i];
            // 卡片仍用完整矩形排版，命中只登记露出的部分，避免边缘文字重排或点到遮住的卡。
            DrawCard(new Rect(x, CardY, CardWidth, CardHeight), new Rect(left, CardY, right - left, CardHeight),
                fleet, SummaryFor(fleet));
        }
        if (_insertionSlot >= 0)
        {
            float x = Math.Clamp(CardStart + _insertionSlot * CardStride - _cardOffset - CardGap / 2,
                viewport.xMin + 2, viewport.xMax - 2);
            ui.DrawSkin(new Rect(x - 2, viewport.y, 4, viewport.height), Officer, "drag.insertion.line", raycast: false);
            ui.DrawSkin(new Rect(x - 5, viewport.y, 10, 4), Officer, "drag.insertion.cap", raycast: false);
        }
        ui.EndClip();
        var track = new Rect(viewport.x, CardY + CardHeight + 2, viewport.width, 9);
        if (PanelScroll.Create(track, CardContentWidth(fleets.Count),
            viewport.width, _cardOffset) is { } scroll)
            DrawScrollTrack(scroll, offset => _cardOffset = offset);
        var add = CreateFleetButton;
        bool creating = _editor == Editor.Create;
        bool draggingToAdd = _dragging && _hoverTarget == "+";
        var addTint = creating ? FleetTint(ViewFilter) : Accent;
        var addFill = draggingToAdd ? (_dropValid ? Active : Warning)
            : creating ? FleetSelectionFill(ViewFilter) : ControlFill;
        string addState = draggingToAdd ? (_dropValid ? "drop-allowed" : "drop-denied") : creating ? "active" : "normal";
        var addGraphic = Theme("button.create-fleet." + addState);
        ui.Draw(add, addGraphic.HasValue ? Color.white : creating ? addTint : Line, graphic: addGraphic);
        bool themedPlus = Theme("icon.create-fleet").HasValue;
        ui.Draw(Inset(add, 1), addGraphic.HasValue ? Color.clear : addFill, themedPlus ? "" : "+", 30, true, ink: addTint);
        if (themedPlus)
            ui.DrawIcon(new Rect(add.center.x - 12, add.center.y - 12, 24, 24), "icon.create-fleet");
        if (!CommandOpen) _hits.Add(new Hit(add, Area.CreateFleet, null, BeginCreate));

        var pool = FleetPoolCard;
        DrawCard(pool, pool, null, _unassignedSummary);
    }

    private void DrawCard(Rect box, Rect hit, StandingFleet? fleet, FleetSummary summary)
    {
        string? id = fleet?.Id;
        string title = fleet?.Name ?? "未编组";
        bool hovered = _dragging && _hoverTarget == (id ?? "");
        bool selected = _expanded && _fleet == id;
        var ui = _surface!;
        var fill = selected ? FleetSelectionFill(ViewFilter) : Cell;
        var edge = hovered ? (_dropValid ? Accent : Officer) : selected ? FleetTint(ViewFilter) : Line;
        string border = hovered ? (_dropValid ? ".drop-allowed" : ".drop-denied") : selected ? ".selected" : ".normal";
        var portrait = new Rect(box.xMax - 66, box.yMax - 106, 62, 82);
        Color textFill = ui.Frame(box, "fleet.card", fill, edge, border, portrait) ? Color.clear : fill;
        if (selected || hovered)
            ui.Draw(new Rect(box.x + 1, box.y + 1, box.width - 2, 3), edge, raycast: false);
        var (kind, text, icon) = fleet == null
            ? ("◇", ViewFilter == FleetViewFilter.All ? "舰艇池" : ViewFilter.Label(), "icon.fleet.pool")
            : fleet.IsSubmarine ? ("◆", "潜艇", "icon.fleet.submarine") : ("▲", "水面舰", "icon.fleet.surface");
        var kindBounds = new Rect(box.x + 4, box.y + 7, box.width - 8, 19);
        if (summary.Repairing > 0)
        {
            kindBounds.width -= 37;
            ui.DrawSkin(new Rect(kindBounds.xMax, kindBounds.y, 37, kindBounds.height), fill, "icon.fleet.repair",
                $"修 {summary.Repairing}",
                11, ink: Officer, right: true);
        }
        ui.DrawIconLabel(kindBounds, textFill, $"{kind} {text}", text, icon, 13, ink: Muted);
        ui.Draw(new Rect(box.x + 4, box.y + 27, box.width - 8, 41), textFill, title, 16, bold: true, maxLines: 2);
        ui.Draw(new Rect(box.x + 4, box.y + 70, box.width - 8, 30), textFill, $"{summary.Count} 艘", 23, bold: true);
        ui.Draw(new Rect(box.x + 4, box.y + 100, box.width - 8, 18), textFill, Tonnage(summary, compact: true), 14, ink: Accent);
        ui.Draw(new Rect(box.x + 4, box.y + 119, box.width - 8, 18), textFill, $"海上 {summary.AtSea} · 在港 {summary.InPort}", 12, ink: Muted);
        var track = new Rect(box.x + 7, box.y + 151, box.width - 14, 4);
        if (fleet != null)
        {
            ui.Draw(track, Line, raycast: false);
            if (CapacityOf(summary, fleet.IsSubmarine) is { } capacity)
            {
                DrawCapacityFill(track, capacity);
                var area = Rect.MinMaxRect(Math.Max(track.x, hit.xMin), track.y - 3,
                    Math.Min(track.xMax, hit.xMax), track.yMax + 3);
                if (area.width > 0)
                    AddTooltip(area, CapacityLabel(capacity) + (capacity.Used > capacity.Limit ? " · 超额" : ""));
            }
        }
        ui.Draw(new Rect(box.x + 4, box.y + 137, box.width - 8, 13), textFill, summary.Composition, 11, raycast: false, ink: Muted, maxLines: 1);
        if (!CommandOpen || !selected)
            _hits.Add(new Hit(hit, Area.Card, id, CommandOpen ? () => SelectCommandFleet(id) : null));
    }

    private static Color FleetSelectionFill(FleetViewFilter filter) =>
        filter == FleetViewFilter.Submarine ? new(.18f, .23f, .39f) : Active;

    private void DrawViewFilter(Rect box, FleetViewFilter filter, string label, string? text = null, string? icon = null)
    {
        var ui = _surface!;
        bool active = ViewFilter == filter;
        var tint = FleetTint(filter);
        var graphic = Theme(active ? "button.fleet-filter.active" : "button.fleet-filter.normal");
        ui.Draw(box, graphic.HasValue ? Color.white : active ? tint : Line, graphic: graphic);
        var fill = graphic.HasValue ? Color.clear : active ? FleetSelectionFill(filter) : ControlFill;
        if (text != null && icon != null)
            ui.DrawIconLabel(Inset(box, 1), fill, label, text, icon, 14, ink: active ? tint : Ink, center: true, bold: active);
        else
            ui.Draw(Inset(box, 1), fill, label, 14, true, ink: active ? tint : Ink, bold: active);
        _hits.Add(new Hit(box, Area.Control, $"fleet-filter-{filter}", () => SetViewFilter(filter)));
    }

    private void DrawCommandConsole(StandingFleet? fleet)
    {
        if (!CommandStripVisible) return;
        var ui = _surface!;
        ui.Frame(CommandStrip, "command.bar");
        bool ready = HasMoveCommand;
        var warning = fleet == null ? null : _controller.SplitOverflowWarning(fleet.Id);
        bool whole = WholeCommandFleet;
        int memberCount = whole ? fleet!.Members.Count : _checked.Count;
        string scope = _editor == Editor.Create ? $"建队 · 已选 {memberCount} 艘"
            : memberCount > 0 ? $"{(whole ? "整队" : "所选")} {memberCount} 艘"
            : "暂无成员";
        if (ready) RefreshRoleSummary();
        var command = ActiveCommand;
        DrawCommandButton(OrderButton(0), "移动", scope, () => ToggleCommand(FleetCommand.Move), ready, command == FleetCommand.Move);
        DrawCommandButton(OrderButton(1), "智能归港", "整队", () => ToggleCommand(FleetCommand.SplitReturn), ready && fleet != null,
            command == FleetCommand.SplitReturn, warning);
        DrawCommandButton(OrderButton(2), "职责", ready ? _roleSummary : "—", () => ToggleCommand(FleetCommand.Roles), ready, command == FleetCommand.Roles);
        DrawCommandButton(RepairReturnButton, "修后自动归队", fleet == null ? "—" : fleet.ReturnAfterRepair ? "开" : "关",
            () => { if (fleet != null) _controller.ToggleRepairReturn(fleet.Id); },
            fleet != null && _editor == Editor.None, fleet?.ReturnAfterRepair == true);

        float x = OrderButton(2).xMax + 8, width = RepairReturnButton.x - x - 6;
        var targetSlot = new Rect(x, CommandTop + 6, width, 24);
        var scopeSlot = new Rect(x, CommandTop + 33, Math.Min(145, width * .42f), 25);
        var feedbackSlot = new Rect(scopeSlot.xMax + 3, scopeSlot.y, targetSlot.xMax - scopeSlot.xMax - 3, scopeSlot.height);
        DrawReturnTarget(targetSlot, fleet?.ReturnTarget);
        DrawStatus(scopeSlot, "范围", scope);

        string? feedback = _dragging ? _hint : _noticeUntil > 0 ? _notice : warning;
        DrawStatus(feedbackSlot, "反馈", string.IsNullOrEmpty(feedback) ? "—" : feedback,
            caution: warning != null && feedback == warning);
    }

    private void DrawReturnTarget(Rect box, FleetDestination? point)
    {
        if (point == null)
        {
            DrawStatus(box, "归队点", "—");
            return;
        }

        var ui = _surface!;
        const float labelWidth = 54;
        // 坐标保留独立宽度，地名过长时仅截断地名一列。
        float coordinatesWidth = Math.Min(132, box.width * .46f);
        bool atSea = point.PortId == null;
        string name = atSea ? ReturnTargetSea(point) : DestinationName(point);
        ui.DrawBackground(box, Cell, "command.info.background.normal");
        ui.Draw(new Rect(box.x, box.y, labelWidth, box.height), Color.clear, "归队点", 13, ink: Muted);
        ui.Draw(new Rect(box.x + labelWidth, box.y, box.width - coordinatesWidth - labelWidth, box.height),
            Color.clear, name, 14, ink: atSea && !CommandOpen ? Accent : Ink, maxLines: 1);
        ui.Draw(new Rect(box.xMax - coordinatesWidth, box.y, coordinatesWidth, box.height),
            Color.clear, $"X {point.X:0.0} / Z {point.Z:0.0}", 13, ink: Muted, right: true);
        if (atSea && !CommandOpen)
            _hits.Add(new Hit(box, Area.Control, "locate-return-target",
                () => { if (G.cam) G.cam.LookAtPointEx(new Vector3(point.X, point.Y, point.Z), true, false); }));
    }

    private string ReturnTargetSea(FleetDestination point)
    {
        var map = CampaignMap.Instance;
        if (!map) return "海上";
        // 组合键包含当前海图实例。重载战役时，同一坐标也需从新海图取地名。
        if (_returnTargetMap == map && _namedReturnTarget == point) return _returnTargetSea!;
        var areas = CampaignMap.AreasDb?.Areas;
        if (areas is not { Count: > 0 }) return "海上";

        // 战役地图用海域中心表示地理位置。任意海面点按海图距离给出附近的海域名。
        var position = new Vector3(point.X, point.Y, point.Z);
        float nearest = float.PositiveInfinity;
        string name = "海上";
        foreach (var area in areas)
        {
            if (!area) continue;
            float distance = CampaignMap.SqrDistance(position, area.VirtualCenter);
            if (!float.IsFinite(distance) || distance >= nearest || string.IsNullOrWhiteSpace(area.Name)) continue;
            nearest = distance;
            name = $"近 {area.Name}";
        }
        _returnTargetMap = map;
        _namedReturnTarget = point;
        return _returnTargetSea = name;
    }

    private void DrawCommandButton(Rect box, string title, string detail, Action action, bool enabled, bool active, string? warning = null)
    {
        var ui = _surface!;
        var fill = active ? Active : enabled ? ControlFill : Panel;
        string state = active ? "active" : !enabled ? "disabled" : warning != null ? "warning" : "normal";
        var graphic = Theme("button.command." + state);
        ui.Draw(box, graphic.HasValue ? Color.white : active ? Accent : warning != null ? Officer : Line, graphic: graphic);
        if (!graphic.HasValue) ui.Draw(Inset(box, 1), fill);
        var textFill = graphic.HasValue ? Color.clear : fill;
        ui.Draw(new Rect(box.x + 2, box.y + 4, box.width - 4, 23), textFill, warning == null ? title : title + " !", 17, true,
            ink: active || enabled ? Ink : Muted, bold: true);
        ui.Draw(new Rect(box.x + 2, box.y + 28, box.width - 4, 20), textFill, detail, 13, true,
            ink: active ? Accent : Muted, maxLines: 1);
        _hits.Add(new Hit(box, Area.Control, title, enabled || active ? action : null));
    }

    private void DrawStatus(Rect box, string label, string value, bool caution = false)
    {
        var ui = _surface!;
        var fill = ui.DrawBackground(box, caution ? Warning : Cell,
            caution ? "command.info.background.warning" : "command.info.background.normal");
        float labelWidth = label.Length > 2 ? 54 : 42;
        ui.Draw(new Rect(box.x, box.y, labelWidth, box.height), fill, label, 13, ink: Muted);
        var text = new Rect(box.x + labelWidth, box.y, box.width - labelWidth, box.height);
        if (ui.Draw(text, fill, value, 14, maxLines: 1)) AddTooltip(text, value);
    }

    private void AddTooltip(Rect anchor, string text) => _tooltips.Add(new Tooltip(anchor, text));

    private Tooltip? HoverTooltip(Vector2 pointer) => _dragging || _sorting || _fleetManagement != null
        || _context != null || TypeMenuOpen || _sortMenuOpen || (CommandOpen && Dock.Contains(pointer))
        ? null : _tooltips.LastOrDefault(tip => tip.Anchor.Contains(pointer));

    private void DrawHoverTip()
    {
        _shownTooltip = HoverTooltip(Pointer());
        if (_shownTooltip is not { } tip) return;
        float width = Math.Clamp(tip.Text.Length * 16 + 12, 108, 500);
        int lines = tip.Text.Split('\n').Sum(line => Math.Max(1, Mathf.CeilToInt(line.Length * 16 / (width - 12))));
        float height = Math.Clamp(lines * 22 + 8, 32, Height - 16);
        float bottom = tip.Anchor.y >= DockTop ? DockUiTop : tip.Anchor.y;
        var bounds = new Rect(Math.Clamp(tip.Anchor.x, 8, Width - width - 8),
            Math.Max(8, bottom - height - 4), width, height);
        var ui = _surface!;
        ui.Frame(bounds, "panel.tooltip", raycast: false);
        ui.Draw(Inset(bounds, 1), Color.clear, tip.Text, 15, raycast: false, wrap: true);
    }
}
