using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    // 底栏位于战报与下一回合按钮之间。信息行上方留给地图接收点击。
    private static readonly Rect Dock = new(418, 963, 1142, 108);
    private static readonly Rect Roster = new(18, 332, 496, 418);
    private static readonly Rect RosterScroll = new(Roster.x + 10, 409, 12, 289);
    private static readonly Rect Creation = new(Roster.xMax + 6, Roster.y, 317, Roster.height);
    private static Rect ManageButton => new(Roster.xMax - 75, 338, 69, 31);
    private static Rect PortFilterButton => new(Roster.xMax - 84, 376, 78, 28);
    private static Rect TypeFilterButton => new(PortFilterButton.x - 79, 376, 74, 28);
    private static Rect SearchField => new(Roster.x + 5, 376, TypeFilterButton.x - Roster.x - 10, 28);
    private static Rect CreationNameField => new(Creation.x + 8, 375, Creation.width - 16, 35);
    private const int VisibleRows = 4;
    private const float CardStart = 484, CardEnd = 1359, CardWidth = 197, CardGap = 6;
    private const float CardStride = CardWidth + CardGap, CardY = 975, FullCardHeight = 85;
    private static float CardContentWidth(int count) => Math.Max(0, count * CardStride - CardGap);
    private float MaximumCardOffset => Math.Max(0, CardContentWidth(_controller.Fleets.Count) - (CardEnd - CardStart));
    private Rect CardViewport => new(CardStart, CardY - 4, CardEnd - CardStart,
        (MaximumCardOffset > 0 ? 74 : FullCardHeight) + 8);

    private static readonly Rect InfoStrip = new(418, 922, 1142, 37);
    private int ScrapVisibleRows => Math.Clamp(_scrapReview?.Ids.Length ?? 0, 1, 7);
    private Rect ManagementBounds => new(Roster.x + 10, 411, Roster.width - 20, _editor switch
    {
        Editor.RenameShip => 122,
        Editor.ScrapShip => 82 + ScrapVisibleRows * 29,
        _ => 93
    });

    private bool HasCommandStrip => HasMoveCommand || (_expanded && _editor == Editor.None && CurrentFleet != null);

    internal bool BlocksConstructionDetails => _visible && RoleMenuOpen;
    internal RosterVesselDetails.Dock? DetailDock
    {
        get
        {
            if (!_visible || !_expanded || PickingMovement) return null;
            float edge = _editor == Editor.Create ? Creation.xMax : Roster.xMax;
            if (_context != null) edge = Math.Max(edge, _context.Bounds.xMax);
            bool canShow = _details.Enabled && _editor == Editor.None && _context == null && _fleetManagement == null
                && !RoleMenuOpen && !TypeMenuOpen && !_sortMenuOpen && DetailVessel() != null;
            return new(edge, canShow ? _details.Priority : 0);
        }
    }

    private Rect? DetailsBounds() => DetailDock is { Priority: > 0 } own
        ? RosterVesselDetails.PlaceSide(own, Mod.Instance?.Construction?.DetailDock ?? new(Width, 0),
            RosterScroll.yMax, opensRight: true)
        : null;

    private FleetVessel? DetailVessel() => _checked.Count == 1
        && _controller.Catalog.Vessels.TryGetValue(_checked[0], out var row) && MatchesVessel(row) ? row : null;

    private bool InsideLayout(Vector2 p) => PickingMovement ? CommandStrip.Contains(p) || InfoStrip.Contains(p)
        || InsideMovePreview(p) : Dock.Contains(p) || (_expanded &&
        (Roster.Contains(p) || InfoStrip.Contains(p)
        || (HasCommandStrip && CommandStrip.Contains(p))
        || (_editor == Editor.Create && Creation.Contains(p))));

    private static readonly Color Officer = new(.996f, .802f, .462f);
    private static readonly Color OfficerBackground = new(.275f, .217f, .147f);

    private void Render()
    {
        _dirty = false;
        var ui = _surface!;
        ui.Begin();
        _details.BeginDraw();
        _hits.Clear();
        var fleet = CurrentFleet;
        if (PickingMovement)
        {
            ui.Search.gameObject.SetActive(false);
            ui.Name.gameObject.SetActive(false);
            DrawMovePicker();
            ui.End();
            return;
        }
        DrawDock();
        if (_expanded)
        {
            DrawRoster(fleet);
            DrawActions(fleet);
            if (_editor == Editor.Create) DrawCreation();
            ui.Search.interactable = !EditingVessel && _fleetManagement == null && !_sortMenuOpen;
            ui.Input(ui.Search, SearchField);
        }
        else ui.Search.gameObject.SetActive(false);
        if (_expanded && _editor == Editor.Create)
            ui.Input(ui.Name, CreationNameField);
        else if (_expanded && _editor == Editor.RenameShip)
        {
            var bounds = ManagementBounds;
            ui.Input(ui.Name, new Rect(bounds.x + 9, bounds.y + 34, bounds.width - 18, 34));
        }
        else if (_fleetManagement?.Step != FleetManagementStep.Rename) ui.Name.gameObject.SetActive(false);
        DrawVesselTypeOptions();
        DrawRosterSortMenu(fleet);
        DrawContextMenu();
        DrawFleetManagement();
        DrawRoleMenu();
        ui.End();
    }

    private void Control(Rect rect, string text, Action click, bool active = false, bool caution = false, bool enabled = true, string? id = null)
    {
        _surface!.ButtonFace(rect, text, active, enabled, danger: caution);
        _hits.Add(new Hit(rect, Area.Control, id, enabled ? click : null));
    }

    private void DrawDock()
    {
        var ui = _surface!;
        ui.Frame(Dock);
        var fleets = _controller.Fleets;
        _cardOffset = Math.Clamp(_cardOffset, 0, MaximumCardOffset);
        var viewport = CardViewport;
        float fleetCardHeight = viewport.height - 8;
        var add = new Rect(428, CardY, 50, FullCardHeight);
        ui.Draw(add, Line);
        var addFill = _dragging && _hoverTarget == "+" ? (_dropValid ? Active : Warning) : ControlFill;
        ui.Draw(Inset(add, 1), addFill, "+", 32, true, ink: Accent);
        _hits.Add(new Hit(add, Area.CreateFleet, null, BeginCreate));
        ui.BeginClip(viewport);
        int first = Mathf.FloorToInt(_cardOffset / CardStride);
        for (int i = first; i < fleets.Count; i++)
        {
            float x = CardStart + i * CardStride - _cardOffset;
            if (x >= viewport.xMax) break;
            float left = Math.Max(x, viewport.xMin), right = Math.Min(x + CardWidth, viewport.xMax);
            if (left >= right) continue;
            var f = fleets[i];
            Card(new Rect(x, CardY, CardWidth, fleetCardHeight), f.Id, f.Name,
                $"{(f.IsSubmarine ? "潜艇" : "水面舰")} · {f.Members.Count} 艘",
                new Rect(left, CardY, right - left, fleetCardHeight));
        }
        if (_insertionSlot >= 0)
        {
            // 首尾插入位也使用内容坐标。落点在可见边缘时让标线贴齐视口。
            float x = Math.Clamp(CardStart + _insertionSlot * CardStride - _cardOffset - CardGap / 2,
                viewport.xMin + 2, viewport.xMax - 2);
            ui.Draw(new Rect(x - 2, viewport.y, 4, viewport.height), Officer, raycast: false);
            ui.Draw(new Rect(x - 5, viewport.y, 10, 4), Officer, raycast: false);
        }
        ui.EndClip();
        if (PanelScroll.Create(new Rect(CardStart, 1052, viewport.width, 15), CardContentWidth(fleets.Count),
            viewport.width, _cardOffset) is { } scroll)
            DrawScrollTrack(scroll, offset => _cardOffset = offset);
        ui.Draw(new Rect(1365, CardY + 4, 1, FullCardHeight - 8), Line, raycast: false);
        Card(new Rect(1373, CardY, 177, FullCardHeight), null, "未编组", $"{_unassigned.Count} 艘");
    }

    private void Card(Rect rect, string? id, string title, string detail, Rect? visibleBounds = null)
    {
        bool hovered = _dragging && _hoverTarget == (id ?? "");
        bool selected = _expanded && _fleet == id;
        var ui = _surface!;
        var fill = hovered ? (_dropValid ? Active : Warning) : selected ? Active : Cell;
        var edge = hovered ? (_dropValid ? Accent : Officer) : selected ? Accent : Line;
        ui.Draw(rect, edge);
        ui.Draw(Inset(rect, 1), fill);
        if (selected || hovered)
            ui.Draw(new Rect(rect.x + 1, rect.y + 1, 4, rect.height - 2), edge, raycast: false);
        ui.Draw(new Rect(rect.x + 11, rect.y + 10, rect.width - 20, 37), fill, title, 19, ink: Ink, bold: true);
        var subtitle = hovered ? (_dropValid ? "可移入" : "无法移入") : detail;
        ui.Draw(new Rect(rect.x + 11, rect.y + 46, rect.width - 20, 27), fill, subtitle, 14,
            ink: hovered ? Ink : selected ? Accent : Muted);
        _hits.Add(new Hit(visibleBounds ?? rect, Area.Card, id, null));
    }

    private void DrawRoster(StandingFleet? fleet)
    {
        var ui = _surface!;
        ui.Frame(Roster);
        float titleX = Roster.x + 10;
        ui.Draw(new Rect(titleX, 337, SortButton.x - titleX - 6, 35), Panel, fleet?.Name ?? "未编组舰艇", 19, ink: Ink, bold: true);
        var sort = EffectiveSort(fleet);
        Control(SortButton, sort.ButtonLabel, ToggleSortMenu, _sortMenuOpen, enabled: !EditingVessel, id: "sort");
        if (fleet != null)
            Control(ManageButton, "管理", () =>
            {
                if (_fleetManagement != null) CloseFleetManagement();
                else OpenFleetManagement(fleet.Id);
            }, active: _fleetManagement is { OnCard: false });

        DrawPortFilter(PortFilterButton);

        // 编制顺序由名册保存；未编组舰按位置排列，方便同时在不同港口挑船。
        // 筛选、翻页只影响可见行。勾选按真实舰艇 GUID 保留，重名舰和同级舰互不干扰。
        var catalog = _controller.Catalog.Vessels;
        IEnumerable<FleetVessel> source = fleet == null
            ? _unassigned
            : fleet.Members.Where(catalog.ContainsKey).Select(id => catalog[id]);
        DrawVesselTypeFilter(TypeFilterButton, source);
        var rows = SortedRoster(source, sort);
        _rowOffset = Math.Clamp(_rowOffset, 0, Math.Max(0, rows.Count - VisibleRows));
        float contentLeft = Roster.x + 10;
        float rowLeft = rows.Count > VisibleRows ? RosterScroll.xMax + 5 : contentLeft;
        float rowRight = Roster.xMax - 10;
        var detail = DetailVessel();
        bool hasTarget = detail != null;
        var detailBounds = DetailsBounds();
        _details.Load(rows.Skip(_rowOffset).Take(VisibleRows).Select(static row => row.Id),
            detailBounds.HasValue ? detail!.Id : null, building: false);
        for (int i = 0; i < VisibleRows && _rowOffset + i < rows.Count; i++)
            DrawRow(rows[_rowOffset + i], fleet, new Rect(rowLeft, RosterScroll.y + 73 * i, rowRight - rowLeft, 69));
        if (rows.Count == 0) ui.Draw(new Rect(Roster.x + 6, 414, Roster.width - 12, 43), Panel, "当前列表中没有符合条件的舰艇。", 15);
        ui.Draw(new Rect(contentLeft, 704, Roster.width - 20, 1), Line, raycast: false);
        string count = rows.Count == 0 ? "0 艘" : $"{_rowOffset + 1}–{Math.Min(rows.Count, _rowOffset + VisibleRows)} / {rows.Count} 艘";
        var clear = new Rect(rowRight - 78, 710, 78, 28);
        var detailsButton = new Rect(clear.x - 64, clear.y, 58, clear.height);
        ui.Draw(new Rect(contentLeft, clear.y, detailsButton.x - contentLeft - 6, clear.height), Panel,
            _checked.Count > 0 ? $"{count} · 已选 {_checked.Count}" : count, 14);
        Control(detailsButton, "详情", () => _details.Toggle(hasTarget),
            active: detailBounds.HasValue || (_details.Enabled && !hasTarget),
            enabled: _editor == Editor.None, id: "details");
        Control(clear, "清选", () => { _checked.Clear(); _focus = _anchor = null; }, id: "clear-selection");
        DrawScrollbar(RosterScroll, rows.Count, VisibleRows, _rowOffset, offset => _rowOffset = offset);
        if (detailBounds is { } bounds)
        {
            var close = _details.Draw(ui, bounds, detail!.Id, detail.Name, detail.Design, detail.Type,
                RosterSort.Finite(detail.Tonnage), building: false, Pointer());
            _hits.Add(new Hit(bounds, Area.Control, "details-panel", null));
            Control(close, "×", _details.Disable, id: "close-details");
        }

        if (EditingVessel)
        {
            // 重命名在当前名册内输入、确认和取消，与解散共用这个局部面板。
            // 即使面板遮住成员行，空白区域也不能把点击传到下面的成员行。
            var menu = ManagementBounds;
            if (_editor != Editor.RenameShip) ui.Frame(menu);
            _hits.Add(new Hit(menu, Area.Control, null, null));
            if (_editor == Editor.RenameShip)
            {
                if (_editedShip == null || !catalog.TryGetValue(_editedShip, out var ship)) return;
                var layout = ui.RenameDialog(menu, $"更改舰名 · {ship.Name}");
                Control(layout.Save, "保存舰名", () =>
                {
                    if (_checked.Count == 1 && _checked[0] == ship.Id && _controller.RenameVessel(ship.Id, ui.Name.text))
                        CloseVesselEditor();
                });
                Control(layout.Cancel, "取消", CloseVesselEditor);
            }
            else
            {
                DrawScrapReview(menu);
            }
        }
    }

    private void DrawScrapReview(Rect menu)
    {
        if (_scrapReview is not { } review) return;
        var ui = _surface!;
        float x = menu.x + 9, width = menu.width - 18;
        ui.Draw(new Rect(x, menu.y + 5, width, 28), Panel, $"确认报废 {review.Ids.Length} 艘舰艇？", 16, bold: true);
        var scroll = ui.DrawVesselNames(new Rect(x, menu.y + 36, width, ScrapVisibleRows * 29),
            review.Names, ScrapVisibleRows, _scrapOffset);
        if (scroll != null) DrawScrollbar(scroll, SetScrapOffset);
        var confirm = new Rect(x, menu.yMax - 39, (width - 6) / 2, 32);
        Control(confirm, "确认报废", () =>
        {
            CloseVesselEditor();
            _controller.ScrapVessels(review, _fleet);
        }, caution: true);
        Control(new Rect(confirm.xMax + 6, confirm.y, confirm.width, confirm.height), "取消", CloseVesselEditor);
    }

    private void SetScrapOffset(int offset)
    {
        if (_scrapReview == null) return;
        _scrapOffset = Math.Clamp(offset, 0, _scrapReview.Ids.Length - ScrapVisibleRows);
        _dirty = true;
    }

    private void CloseVesselEditor()
    {
        EndTextInput();
        _editedShip = null;
        _scrapReview = null;
        _editor = Editor.None;
        _dirty = true;
    }

    private string Capacity(StandingFleet f)
    {
        if (f.IsSubmarine)
        {
            int limit = _controller.Catalog.SubLimit;
            return $"{f.Members.Count}/{limit} 艘" + (f.Members.Count > limit ? " · 超额" : "");
        }
        var vessels = _controller.Catalog.Vessels;
        var cost = f.Members.Where(vessels.ContainsKey).Sum(id => vessels[id].Cost);
        float surfaceLimit = _controller.Catalog.SurfaceLimit;
        return $"{cost:0}/{surfaceLimit:0} 人" + (cost > surfaceLimit ? " · 超额" : "");
    }

    private void DrawRow(FleetVessel v, StandingFleet? fleet, Rect row)
    {
        var ui = _surface!;
        bool check = _checked.Contains(v.Id);
        Color color = check ? Active : Cell;
        float y = row.y, left = row.x + 7, right = row.xMax - 3;
        ui.Draw(row, color);
        if (_focus == v.Id || check)
            ui.Draw(new Rect(row.x, row.y, 3, row.height), check ? Accent : Muted, raycast: false);
        bool hasClass = !string.IsNullOrWhiteSpace(v.Design) && v.Design != "—";
        string title = hasClass ? v.Design : v.Name;
        string flagship = fleet?.Flagship == v.Id ? (v.IsSubmarine ? "指挥艇" : "旗舰") : "";
        float titleX = left;
        if (flagship.Length > 0)
        {
            var badgeWidth = flagship.Length == 3 ? 54 : 41;
            ui.Draw(new Rect(titleX, y + 4, badgeWidth, 22), OfficerBackground, flagship, 13, true, ink: Officer, bold: true);
            titleX += badgeWidth + 3;
        }
        // 级名占首行，港口状态与职责使用固定右列。
        const float statusWidth = 108;
        float statusX = right - statusWidth;
        var type = new Rect(statusX - 47, y + 4, 42, 22);
        ui.Draw(new Rect(titleX, y, type.x - titleX - 3, 27), color, title, 17, ink: Ink, bold: true);
        ui.Draw(type, color, v.Type, 14, true, ink: Muted);
        ui.Draw(new Rect(statusX, y + 4, statusWidth, 21), v.InPort ? Active : ControlFill,
            v.InPort ? "在港" : v.AtSea ? "海上" : "不在港", 14, true, ink: v.InPort ? Accent : Ink, bold: true);
        ui.Draw(new Rect(statusX, y + 27, statusWidth, 20), Panel,
            v.CurrentRole?.Name ?? "职责待核对", 14, true, ink: v.CurrentRole.HasValue ? Ink : Muted);
        string voyage = fleet != null && fleet.Voyages.TryGetValue(v.Id, out var order)
            ? _controller.VoyageStatus(v.Id, order) + " · " : "";
        var pending = _controller.OrderFor(v.Id);
        string detail = pending == null ? voyage + v.Location
            : $"{(pending.NeedsNewOrder ? "需改令" : pending.RepairReturn ? "修后归队" : "待执行")} → {DestinationName(pending.Destination)} · {pending.Reason}";
        float detailRight = statusX - 5, detailX = left;
        if (!title.Equals(v.Name, StringComparison.OrdinalIgnoreCase))
        {
            // 舰名和位置分别裁切，待令只占位置栏。舰名给更宽的固定空间，便于区分同级舰。
            float nameWidth = (detailRight - left) * .62f;
            ui.Draw(new Rect(left, y + 26, nameWidth, 20), color, v.Name, 14, ink: Ink);
            detailX += nameWidth + 4;
        }
        ui.Draw(new Rect(detailX, y + 26, detailRight - detailX, 20), color, detail, 14, ink: Muted);
        var damageInk = v.Damage.EndsWith('%') && v.Damage != "0%" ? Officer : Ink;
        const float monthlyWidth = 124, crewWidth = 100;
        float statWidth = (right - left - monthlyWidth - crewWidth) / 3;
        ui.Draw(new Rect(left, y + 48, statWidth, 21), color, $"舰损 {v.Damage}", 13, ink: damageInk);
        ui.Draw(new Rect(left + statWidth, y + 48, statWidth, 21), color, $"弹药 {v.Ammo}", 13, ink: v.Ammo == "—" ? Muted : Ink);
        ui.Draw(new Rect(left + statWidth * 2, y + 48, statWidth, 21), color, $"燃料 {v.Fuel}", 13);
        ui.Draw(new Rect(left + statWidth * 3, y + 48, crewWidth, 21), color, $"船员 {v.Crew}", 13);
        ui.Draw(new Rect(right - monthlyWidth, y + 48, monthlyWidth, 21), color, $"月费 {_details.CardAmount(v.Id)}",
            13, ink: Accent);
        _hits.Add(new Hit(row, Area.Row, v.Id, null));
    }

    private void DrawCreation()
    {
        var ui = _surface!;
        ui.Frame(Creation);
        float x = CreationNameField.x, width = CreationNameField.width;
        ui.Draw(new Rect(x, 337, width, 33), Panel, "新建舰队", 19, bold: true);
        ui.Draw(new Rect(x, 413, width, 34), Panel, $"已选 {_checked.Count} 艘 · {SelectedCapacity()}", 15);
        // 右栏只列已经勾选的舰。左栏更换筛选/搜索/页码时，仍可核对和移出其他港口的成员。
        const int pageSize = 6;
        _chosenOffset = Math.Clamp(_chosenOffset, 0, Math.Max(0, _checked.Count - pageSize));
        for (int i = 0; i < pageSize && _chosenOffset+i < _checked.Count; i++)
        {
            var id = _checked[_chosenOffset + i];
            if (!_controller.Catalog.Vessels.TryGetValue(id, out var ship)) continue;
            int y = 451 + i * 34;
            ui.Draw(new Rect(x, y, 245, 31), Cell, $"{ship.Name} · {ship.Location}", 14);
            Control(new Rect(x + 248, y, 39, 31), "×", () => _checked.Remove(id));
        }
        DrawScrollbar(new Rect(x + 292, 451, 13, 201), _checked.Count, pageSize, _chosenOffset, offset => _chosenOffset = offset);
        Control(new Rect(x, 704, width - 100, 35), "确认建队", CreateFleet, active: true);
        Control(new Rect(x + width - 94, 704, 94, 35), "取消", () => _editor = Editor.None);
    }

    private void DrawActions(StandingFleet? fleet)
    {
        var ui = _surface!;
        if (HasCommandStrip)
        {
            ui.Frame(CommandStrip);
            if (HasMoveCommand)
            {
                Control(new Rect(CommandStrip.x + 5, CommandStrip.y + 3, 165, 31),
                    WholeCommandFleet ? "移动整支舰队" : $"移动所选 {_checked.Count} 艘", BeginMovement);
                if (fleet != null)
                    Control(new Rect(CommandStrip.x + 176, CommandStrip.y + 3, 164, 31), "智能归港", BeginSplitReturn);
                RefreshRoleSummary();
                Control(RoleButton, _roleSummary, OpenRoleMenu, active: RoleMenuOpen);
            }
            if (fleet != null)
                Control(new Rect(CommandStrip.xMax - 182, CommandStrip.y + 3, 177, 31),
                    fleet.ReturnAfterRepair ? "修后自动归队 · 开" : "修后自动归队 · 关",
                    () => _controller.ToggleRepairReturn(fleet.Id), active: fleet.ReturnAfterRepair);
            if (fleet != null && _controller.SplitOverflowWarning(fleet.Id) is { } warning)
                ui.Draw(new Rect(CommandStrip.x + 350, CommandStrip.y + 3, 341, 31), Warning,
                    "  " + warning, 15);
            else if (fleet?.ReturnTarget is { } home)
                ui.Draw(new Rect(CommandStrip.x + 350, CommandStrip.y + 3, 341, 31), Panel,
                    "归队目标 · " + DestinationName(home), 15, ink: Muted);
        }
        var info = InfoStrip;
        string target = fleet?.Name ?? "未编组";
        var detail = fleet == null ? $"共 {_unassigned.Count} 艘" : $"{fleet.Members.Count} 艘 · {Capacity(fleet)}";
        if (_checked.Count > 0)
            detail += $" · 已选 {_checked.Count} 艘";
        else if (_focus != null && _controller.Catalog.Vessels.TryGetValue(_focus, out var focused))
            detail += $" · {focused.Name}";

        ui.Frame(info);
        ui.Draw(new Rect(info.x + 1, info.y + 1, 3, info.height - 2), Accent, raycast: false);
        ui.Draw(new Rect(info.x + 10, info.y + 3, 186, 30), Panel, target, 17, bold: true);
        ui.Draw(new Rect(info.x + 200, info.y + 3, 350, 30), Panel, detail, 15, ink: Muted);
        string message = _dragging ? _hint : _notice;
        if (message.Length > 0)
        {
            ui.Draw(new Rect(info.x + 552, info.y + 7, 1, info.height - 14), Line, raycast: false);
            ui.Draw(new Rect(info.x + 562, info.y + 3, info.width - 570, 30), Panel, message, 15,
                ink: _dragging ? Accent : Ink);
        }
    }

    private string SelectedCapacity()
    {
        var catalog = _controller.Catalog;
        var ships = _checked.Where(catalog.Vessels.ContainsKey).Select(id => catalog.Vessels[id]).ToList();
        if (ships.Count == 0) return "Ctrl 点选或 Shift 连选成员";
        if (ships.Any(v => v.IsSubmarine != ships[0].IsSubmarine)) return "水面舰和潜艇须分别编组";
        return ships[0].IsSubmarine ? $"{ships.Count}/{catalog.SubLimit} 艘" : $"{ships.Sum(v => v.Cost):0}/{catalog.SurfaceLimit:0} 人";
    }
}
