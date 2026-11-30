using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.FleetPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    // 底栏位于战报与下一回合按钮之间。信息行上方留给地图接收点击。
    private static readonly Rect Dock = new(418, 963, 1142, 108);
    private static readonly Rect ManageButton = new(305, 338, 69, 31);
    private static readonly Rect SearchField = new(23, 376, 189, 28);
    private static readonly Rect RenameField = new(37, 445, 325, 34);
    private static readonly Rect Roster = new(18, 332, 362, 418);
    private static readonly Rect RosterScroll = new(Roster.x + 2, 409, 14, 289);
    private static readonly Rect Creation = new(386, 332, 317, 418);
    private const int VisibleRows = 4, VisibleCards = 4;

    private static readonly Rect InfoStrip = new(418, 922, 1142, 37);
    private bool HasManagementMenu => _editor is Editor.Manage or Editor.Rename or Editor.Disband
        or Editor.RenameShip or Editor.ScrapShip;
    private Rect ManagementBounds => new(28, 411, 341, _editor switch
    {
        Editor.Rename or Editor.RenameShip => 122,
        Editor.Manage when CurrentFleet?.ReturnTarget != null => 131,
        _ => 93
    });

    private bool HasCommandStrip => HasMoveCommand || (_expanded && _editor == Editor.None && CurrentFleet != null);

    private bool InsideLayout(Vector2 p) => PickingMovement ? CommandStrip.Contains(p) || InfoStrip.Contains(p)
        || PreviewBounds.Contains(p) : Dock.Contains(p) || (_expanded &&
        (Roster.Contains(p) || InfoStrip.Contains(p)
        || (HasCommandStrip && CommandStrip.Contains(p))
        || (_editor == Editor.Create && Creation.Contains(p))));

    private static readonly Color Raised = new(.175f, .247f, .276f);
    private static readonly Color RosterFocus = new(.146f, .230f, .273f);
    private static readonly Color Officer = new(.996f, .802f, .462f);
    private static readonly Color OfficerBackground = new(.275f, .217f, .147f);
    private const float MenuHintWidth = 60;

    // 牌面上的提示只绘制，不注册独立命中区；在提示上按键和拖动仍由整张牌处理。
    private void DrawMenuHint(Rect hint)
    {
        if (!CanOpenItemMenu || TypeMenuOpen || _context != null) return;
        _surface!.Draw(hint, Line, raycast: false);
        _surface.Draw(Inset(hint, 1), Panel, "右键菜单", 12, true, ink: Muted, raycast: false);
    }

    private void Render()
    {
        _dirty = false;
        var ui = _surface!;
        ui.Begin();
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
            ui.Input(ui.Search, SearchField);
        }
        else ui.Search.gameObject.SetActive(false);
        if (_expanded && _editor == Editor.Create)
            ui.Input(ui.Name, new Rect(394, 375, 301, 35));
        else if (_expanded && (_editor is Editor.Rename or Editor.RenameShip))
            ui.Input(ui.Name, RenameField);
        else ui.Name.gameObject.SetActive(false);
        DrawVesselTypeOptions();
        DrawContextMenu();
        ui.End();
    }

    private void Control(Rect rect, string text, Action click, bool active = false, bool caution = false)
    {
        var ui = _surface!;
        ui.Draw(rect, caution ? OfficerBackground : active ? Accent : Line);
        ui.Draw(Inset(rect, 1), caution ? Warning : active ? Active : Raised, text, 15, true,
            ink: Ink, bold: active);
        _hits.Add(new Hit(rect, Area.Control, null, click));
    }

    private static Rect Inset(Rect rect, float margin) => new(rect.x + margin, rect.y + margin,
        rect.width - 2 * margin, rect.height - 2 * margin);

    // 面板装饰线不吸收事件；覆盖地图的范围统一由所属面板背景决定。
    private void TopLine(Rect area) =>
        _surface!.Draw(new Rect(area.x, area.y, area.width, 2), Line, raycast: false);

    private void DrawDock()
    {
        var ui = _surface!;
        ui.Draw(Dock, Panel);
        TopLine(Dock);
        var fleets = _controller.Fleets;
        _cardOffset = Math.Clamp(_cardOffset, 0, Math.Max(0, fleets.Count - VisibleCards));
        const int y = 975;
        int h = fleets.Count > VisibleCards ? 74 : 85;
        var add = new Rect(428, y, 50, h);
        ui.Draw(add, Line);
        var addFill = _dragging && _hoverTarget == "+" ? (_dropValid ? Active : Warning) : Raised;
        ui.Draw(Inset(add, 1), addFill, "+", 32, true, ink: Accent);
        _hits.Add(new Hit(add, Area.CreateFleet, null, BeginCreate));
        for (int i = 0; i < VisibleCards && _cardOffset + i < fleets.Count; i++)
        {
            var f = fleets[_cardOffset + i];
            Card(new Rect(CardStart + i * CardStride, y, CardStride - 6, h), f.Id, f.Name,
                $"{(f.IsSubmarine ? "潜艇" : "水面舰")} · {f.Members.Count} 艘");
        }
        DrawScrollbar(new Rect(CardStart, 1052, CardStride * VisibleCards - 6, 15), fleets.Count, VisibleCards,
            _cardOffset, offset => _cardOffset = offset);
        if (_insertionSlot >= 0)
        {
            // 两牌之间的竖线即松手后的插入点。首端和尾端也有独立的位置。
            float x = CardStart + (_insertionSlot - _cardOffset) * CardStride - 3;
            ui.Draw(new Rect(x - 2, y - 4, 4, h + 8), Officer, raycast: false);
            ui.Draw(new Rect(x - 5, y - 4, 10, 4), Officer, raycast: false);
        }
        ui.Draw(new Rect(1365, y + 4, 1, h - 8), Line, raycast: false);
        Card(new Rect(1373, y, 177, h), null, "未编组", $"{_unassigned.Count} 艘");
    }

    private void Card(Rect rect, string? id, string title, string detail)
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
        ui.Draw(new Rect(rect.x + 11, rect.y + 10, rect.width - 20, 37), fill, title, 20, ink: Ink, bold: true);
        var subtitle = hovered ? (_dropValid ? "可移入" : "无法移入") : detail;
        ui.Draw(new Rect(rect.x + 11, rect.y + 46, rect.width - 20, 27), fill, subtitle, 15,
            ink: hovered ? Ink : selected ? Accent : Muted);
        _hits.Add(new Hit(rect, Area.Card, id, () => Select(id)));
    }

    private void DrawRoster(StandingFleet? fleet)
    {
        var ui = _surface!;
        ui.Draw(Roster, Panel);
        TopLine(Roster);
        ui.Draw(new Rect(23, 337, 245, 35), Panel, fleet?.Name ?? "未编组舰艇", 19, ink: Ink, bold: true);
        if (fleet != null)
            Control(ManageButton, "管理", () =>
            {
                CloseTypeMenu();
                _editor = _editor == Editor.Manage ? Editor.None : Editor.Manage;
            }, active: _editor is Editor.Manage or Editor.Rename or Editor.Disband);

        Control(new Rect(296, 376, 78, 28), $"清选 ({_checked.Count})", () => { _checked.Clear(); _focus = _anchor = null; });

        // 编制顺序由名册保存；未编组舰按位置排列，方便同时在不同港口挑船。
        // 筛选、翻页只影响可见行。勾选按真实舰艇 GUID 保留，重名舰和同级舰互不干扰。
        var catalog = _controller.Catalog.Vessels;
        IEnumerable<FleetVessel> source = fleet == null
            ? _unassigned
            : fleet.Members.Where(catalog.ContainsKey).Select(id => catalog[id]);
        DrawVesselTypeFilter(new Rect(217, 376, 74, 28), source);
        var rows = _filteredRows = source.Where(MatchesVessel).ToList();
        _rowOffset = Math.Clamp(_rowOffset, 0, Math.Max(0, rows.Count - VisibleRows));
        float rowLeft = rows.Count > VisibleRows ? RosterScroll.xMax + 3 : Roster.x + 5;
        for (int i = 0; i < VisibleRows && _rowOffset + i < rows.Count; i++)
            DrawRow(rows[_rowOffset + i], fleet, new Rect(rowLeft, RosterScroll.y + 73 * i, Roster.xMax - 5 - rowLeft, 70));
        if (rows.Count == 0) ui.Draw(new Rect(24, 414, 350, 43), Panel, "当前列表中没有符合条件的舰艇。", 15);
        ui.Draw(new Rect(24, 705, 216, 36), Panel, rows.Count == 0 ? "0 艘" : $"{_rowOffset + 1}–{Math.Min(rows.Count, _rowOffset + VisibleRows)} / {rows.Count} 艘", 14);
        DrawScrollbar(RosterScroll, rows.Count, VisibleRows, _rowOffset, offset => _rowOffset = offset);

        if (HasManagementMenu)
        {
            // 重命名在当前名册内输入、确认和取消，与解散共用这个局部面板。
            // 即使面板遮住成员行，空白区域也不能把点击传到下面的成员行。
            var menu = ManagementBounds;
            ui.Draw(menu, Line);
            ui.Draw(Inset(menu, 1), Panel);
            _hits.Add(new Hit(menu, Area.Control, null, null));
            if (_editor == Editor.RenameShip)
            {
                if (_editedShip == null || !catalog.TryGetValue(_editedShip, out var ship)) return;
                ui.Draw(new Rect(35, 414, 326, 28), Panel, $"更改舰名 · {ship.Name}", 16, bold: true);
                Control(new Rect(37, 487, 158, 34), "保存舰名", () =>
                {
                    if (_controller.RenameVessel(ship.Id, ui.Name.text)) _editor = Editor.None;
                });
                Control(new Rect(201, 487, 161, 34), "取消", () => _editor = Editor.None);
            }
            else if (_editor == Editor.ScrapShip)
            {
                if (_editedShip == null || !catalog.TryGetValue(_editedShip, out var ship)) return;
                ui.Draw(new Rect(35, 414, 326, 41), Panel, $"拆解「{ship.Name}」？此舰将除籍。", 16, bold: true);
                Control(new Rect(37, 460, 158, 34), "确认拆解", () =>
                {
                    if (_controller.ScrapVessel(ship.Id)) _editor = Editor.None;
                }, caution: true);
                Control(new Rect(201, 460, 161, 34), "取消", () => _editor = Editor.None);
            }
            else if (fleet == null) return;
            else if (_editor == Editor.Disband)
            {
                ui.Draw(new Rect(35, 414, 326, 41), Panel, $"解散「{fleet.Name}」？{fleet.Members.Count} 艘将移入未编组。", 15);
                Control(new Rect(39, 460, 146, 34), "确认解散", () => { if (_controller.Disband(fleet.Id)) Select(null); }, caution: true);
                Control(new Rect(192, 460, 163, 34), "取消", () => _editor = Editor.None);
            }
            else if (_editor == Editor.Rename)
            {
                ui.Draw(new Rect(35, 414, 326, 28), Panel, "重命名舰队", 17, bold: true);
                Control(new Rect(37, 487, 158, 34), "保存名称", () =>
                {
                    if (_controller.Rename(fleet.Id, ui.Name.text.Trim())) _editor = Editor.None;
                }, active: true);
                Control(new Rect(201, 487, 161, 34), "取消", () => _editor = Editor.None);
            }
            else
            {
                Control(new Rect(39, 422, 147, 34), "重命名", () => BeginRename(fleet));
                if (fleet.ReturnTarget != null)
                    Control(new Rect(39, 499, 316, 34), "撤销整队目标及待令", () => { _controller.CancelFleetOrder(fleet.Id); _editor = Editor.None; });
                Control(new Rect(192, 422, 163, 34), "解散舰队…", () => _editor = Editor.Disband, caution: true);
                var target = RoleTarget;
                if (target != null && target != fleet.Flagship) RoleControls(fleet, target, new Rect(39, 461, 316, 31));
                else if (target == null) ui.Draw(new Rect(39, 462, 316, 30), Panel, "在名册点选一艘成员舰可指定职务。", 14);
            }
        }
    }

    private void BeginRename(StandingFleet fleet)
    {
        CloseTypeMenu();
        _surface!.Name.text = fleet.Name;
        _editor = Editor.Rename;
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
        Color color = check ? Active : _focus == v.Id ? RosterFocus : Cell;
        float y = row.y, left = row.x + 7, right = row.xMax - 3;
        ui.Draw(row, color);
        if (_focus == v.Id || check)
            ui.Draw(new Rect(row.x, row.y, 3, row.height), check ? Accent : Muted, raycast: false);
        string role = fleet?.Flagship == v.Id ? (v.IsSubmarine ? "指挥艇" : "旗舰") : "";
        float nameX = left;
        if (role.Length > 0)
        {
            var badgeWidth = role.Length == 3 ? 54 : 41;
            ui.Draw(new Rect(nameX, y + 4, badgeWidth, 22), OfficerBackground, role, 13, true, ink: Officer, bold: true);
            nameX += badgeWidth + 3;
        }
        // 舰种固定在右端；名称可在自己的范围内收缩，始终为舰种和旗舰徽标保留位置。
        var type = new Rect(right - 51, y + 4, 51, 22);
        ui.Draw(new Rect(nameX, y, type.x - nameX - 3, 27), color, v.Name, 17, ink: Ink, bold: true);
        ui.Draw(type, Raised, v.Type, 14, true, ink: Ink);
        var hint = new Rect(right - MenuHintWidth, y + 27, MenuHintWidth, 19);
        string voyage = fleet != null && fleet.Voyages.TryGetValue(v.Id, out var order)
            ? _controller.VoyageStatus(v.Id, order) + " · " : "";
        var pending = _controller.OrderFor(v.Id);
        string detail = pending == null ? $"{voyage}{v.Design} · {v.Location}"
            : $"{(pending.NeedsNewOrder ? "需改令" : pending.RepairReturn ? "修后归队" : "待执行")} · {DestinationName(pending.Destination)} · {pending.Reason}";
        ui.Draw(new Rect(left, y + 27, hint.x - left - 2, 21), color, detail, 14, ink: Muted);
        DrawMenuHint(hint);
        var damageInk = v.Damage.EndsWith('%') && v.Damage != "0%" ? Officer : Ink;
        ui.Draw(new Rect(left, y+48, 80, 22), color, $"舰损 {v.Damage}", 13, ink: damageInk);
        ui.Draw(new Rect(left + 80, y+48, 72, 22), color, $"弹药 {v.Ammo}", 13, ink: v.Ammo == "—" ? Muted : Ink);
        ui.Draw(new Rect(left + 152, y+48, 69, 22), color, $"燃料 {v.Fuel}", 13);
        ui.Draw(new Rect(left + 221, y+48, right - left - 221, 22), color, $"船员 {v.Crew}", 13);
        _hits.Add(new Hit(row, Area.Row, v.Id, null));
    }

    private string? RoleTarget => _checked.Count == 1 ? _checked[0] : null;

    private void RoleControls(StandingFleet fleet, string target, Rect primary)
    {
        string role = fleet.IsSubmarine ? "指挥艇" : "旗舰";
        Control(primary, "设为" + role,
            () => _controller.SetFlagship(fleet.Id, target));
    }

    private void DrawCreation()
    {
        var ui = _surface!;
        ui.Draw(Creation, Panel);
        TopLine(Creation);
        ui.Draw(new Rect(393, 337, 299, 33), Panel, "新建舰队", 19, bold: true);
        ui.Draw(new Rect(394, 413, 300, 34), Panel, $"已选 {_checked.Count} 艘 · {SelectedCapacity()}", 15);
        // 右栏只列已经勾选的舰。左栏更换筛选/搜索/页码时，仍可核对和移出其他港口的成员。
        const int pageSize = 6;
        _chosenOffset = Math.Clamp(_chosenOffset, 0, Math.Max(0, _checked.Count - pageSize));
        for (int i = 0; i < pageSize && _chosenOffset+i < _checked.Count; i++)
        {
            var id = _checked[_chosenOffset + i];
            if (!_controller.Catalog.Vessels.TryGetValue(id, out var ship)) continue;
            int y = 451 + i * 34;
            ui.Draw(new Rect(394, y, 245, 31), Cell, $"{ship.Name} · {ship.Location}", 14);
            Control(new Rect(642, y, 39, 31), "×", () => _checked.Remove(id));
        }
        DrawScrollbar(new Rect(686, 451, 13, 201), _checked.Count, pageSize, _chosenOffset, offset => _chosenOffset = offset);
        Control(new Rect(394, 704, 201, 35), "确认建队", CreateFleet, active: true);
        Control(new Rect(601, 704, 93, 35), "取消", () => _editor = Editor.None);
    }

    private void DrawActions(StandingFleet? fleet)
    {
        var ui = _surface!;
        if (HasCommandStrip)
        {
            ui.Draw(CommandStrip, Panel);
            if (HasMoveCommand)
                Control(new Rect(CommandStrip.x + 5, CommandStrip.y + 3, 165, 31),
                    MovingWholeFleet ? "移动整支舰队" : $"移动所选 {_checked.Count} 艘", BeginMovement);
            if (fleet != null)
                Control(new Rect(CommandStrip.xMax - 182, CommandStrip.y + 3, 177, 31),
                    fleet.ReturnAfterRepair ? "修后自动归队 · 开" : "修后自动归队 · 关",
                    () => _controller.ToggleRepairReturn(fleet.Id), active: fleet.ReturnAfterRepair);
            if (fleet?.ReturnTarget is { } home)
                ui.Draw(new Rect(CommandStrip.x + 180, CommandStrip.y + 3, 510, 31), Panel,
                    "归队目标 · " + DestinationName(home), 15, ink: Muted);
        }
        var info = InfoStrip;
        string target = fleet?.Name ?? "未编组";
        var detail = fleet == null ? $"共 {_unassigned.Count} 艘" : $"{fleet.Members.Count} 艘 · {Capacity(fleet)}";
        if (_checked.Count > 0)
            detail += $" · 已选 {_checked.Count} 艘";
        else if (_focus != null && _controller.Catalog.Vessels.TryGetValue(_focus, out var focused))
            detail += $" · {focused.Name}";

        ui.Draw(info, Panel);
        ui.Draw(new Rect(info.x, info.y, 3, info.height), Accent, raycast: false);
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
