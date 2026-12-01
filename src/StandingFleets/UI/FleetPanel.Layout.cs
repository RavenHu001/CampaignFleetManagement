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
    private static readonly Rect ManageButton = new(305, 338, 69, 31);
    private static readonly Rect SearchField = new(23, 376, 189, 28);
    private static readonly Rect RenameField = new(37, 445, 323, 34);
    private static readonly Rect Roster = new(18, 332, 362, 418);
    private static readonly Rect RosterScroll = new(Roster.x + 10, 409, 12, 289);
    private static readonly Rect Creation = new(386, 332, 317, 418);
    private const int VisibleRows = 4, VisibleCards = 4;

    private static readonly Rect InfoStrip = new(418, 922, 1142, 37);
    private bool HasManagementMenu => _editor is Editor.Manage or Editor.Rename or Editor.Disband
        or Editor.RenameShip or Editor.ScrapShip;
    private int ScrapVisibleRows => Math.Clamp(_scrapReview?.Ids.Length ?? 0, 1, 7);
    private Rect ManagementBounds => new(28, 411, 341, _editor switch
    {
        Editor.Rename or Editor.RenameShip => 122,
        Editor.ScrapShip => 82 + ScrapVisibleRows * 29,
        Editor.Manage when CurrentFleet?.ReturnTarget != null => 131,
        _ => 93
    });

    private bool HasCommandStrip => HasMoveCommand || (_expanded && _editor == Editor.None && CurrentFleet != null);

    private bool InsideLayout(Vector2 p) => PickingMovement ? CommandStrip.Contains(p) || InfoStrip.Contains(p)
        || PreviewBounds.Contains(p) : Dock.Contains(p) || (_expanded &&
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
            ui.Search.interactable = !EditingVessel;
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
        _surface!.ButtonFace(rect, text, active, danger: caution);
        _hits.Add(new Hit(rect, Area.Control, null, click));
    }

    private void DrawDock()
    {
        var ui = _surface!;
        ui.Frame(Dock);
        var fleets = _controller.Fleets;
        _cardOffset = Math.Clamp(_cardOffset, 0, Math.Max(0, fleets.Count - VisibleCards));
        const int y = 975, fullCardHeight = 85;
        int fleetCardHeight = fleets.Count > VisibleCards ? 74 : fullCardHeight;
        var add = new Rect(428, y, 50, fullCardHeight);
        ui.Draw(add, Line);
        var addFill = _dragging && _hoverTarget == "+" ? (_dropValid ? Active : Warning) : ControlFill;
        ui.Draw(Inset(add, 1), addFill, "+", 32, true, ink: Accent);
        _hits.Add(new Hit(add, Area.CreateFleet, null, BeginCreate));
        for (int i = 0; i < VisibleCards && _cardOffset + i < fleets.Count; i++)
        {
            var f = fleets[_cardOffset + i];
            Card(new Rect(CardStart + i * CardStride, y, CardStride - 6, fleetCardHeight), f.Id, f.Name,
                $"{(f.IsSubmarine ? "潜艇" : "水面舰")} · {f.Members.Count} 艘");
        }
        DrawScrollbar(new Rect(CardStart, 1052, CardStride * VisibleCards - 6, 15), fleets.Count, VisibleCards,
            _cardOffset, offset => _cardOffset = offset);
        if (_insertionSlot >= 0)
        {
            // 两牌之间的竖线即松手后的插入点。首端和尾端也有独立的位置。
            float x = CardStart + (_insertionSlot - _cardOffset) * CardStride - 3;
            ui.Draw(new Rect(x - 2, y - 4, 4, fleetCardHeight + 8), Officer, raycast: false);
            ui.Draw(new Rect(x - 5, y - 4, 10, 4), Officer, raycast: false);
        }
        ui.Draw(new Rect(1365, y + 4, 1, fullCardHeight - 8), Line, raycast: false);
        Card(new Rect(1373, y, 177, fullCardHeight), null, "未编组", $"{_unassigned.Count} 艘");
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
        ui.Draw(new Rect(rect.x + 11, rect.y + 10, rect.width - 20, 37), fill, title, 19, ink: Ink, bold: true);
        var subtitle = hovered ? (_dropValid ? "可移入" : "无法移入") : detail;
        ui.Draw(new Rect(rect.x + 11, rect.y + 46, rect.width - 20, 27), fill, subtitle, 14,
            ink: hovered ? Ink : selected ? Accent : Muted);
        _hits.Add(new Hit(rect, Area.Card, id, () => Select(id)));
    }

    private void DrawRoster(StandingFleet? fleet)
    {
        var ui = _surface!;
        ui.Frame(Roster);
        ui.Draw(new Rect(28, 337, 245, 35), Panel, fleet?.Name ?? "未编组舰艇", 19, ink: Ink, bold: true);
        if (fleet != null)
            Control(ManageButton, "管理", () =>
            {
                CloseTypeMenu();
                _editor = _editor == Editor.Manage ? Editor.None : Editor.Manage;
            }, active: _editor is Editor.Manage or Editor.Rename or Editor.Disband);

        DrawPortFilter(new Rect(296, 376, 78, 28));

        // 编制顺序由名册保存；未编组舰按位置排列，方便同时在不同港口挑船。
        // 筛选、翻页只影响可见行。勾选按真实舰艇 GUID 保留，重名舰和同级舰互不干扰。
        var catalog = _controller.Catalog.Vessels;
        IEnumerable<FleetVessel> source = fleet == null
            ? _unassigned
            : fleet.Members.Where(catalog.ContainsKey).Select(id => catalog[id]);
        DrawVesselTypeFilter(new Rect(217, 376, 74, 28), source);
        var rows = _filteredRows = source.Where(MatchesVessel).ToList();
        _rowOffset = Math.Clamp(_rowOffset, 0, Math.Max(0, rows.Count - VisibleRows));
        float contentLeft = Roster.x + 10;
        float rowLeft = rows.Count > VisibleRows ? RosterScroll.xMax + 5 : contentLeft;
        float rowRight = Roster.xMax - 10;
        for (int i = 0; i < VisibleRows && _rowOffset + i < rows.Count; i++)
            DrawRow(rows[_rowOffset + i], fleet, new Rect(rowLeft, RosterScroll.y + 73 * i, rowRight - rowLeft, 69));
        if (rows.Count == 0) ui.Draw(new Rect(24, 414, 350, 43), Panel, "当前列表中没有符合条件的舰艇。", 15);
        ui.Draw(new Rect(contentLeft, 704, Roster.width - 20, 1), Line, raycast: false);
        string count = rows.Count == 0 ? "0 艘" : $"{_rowOffset + 1}–{Math.Min(rows.Count, _rowOffset + VisibleRows)} / {rows.Count} 艘";
        var clear = new Rect(rowRight - 78, 710, 78, 28);
        ui.Draw(new Rect(contentLeft, clear.y, clear.x - contentLeft - 6, clear.height), Panel,
            _checked.Count > 0 ? $"{count} · 已选 {_checked.Count}" : count, 14);
        Control(clear, "清选", () => { _checked.Clear(); _focus = _anchor = null; });
        DrawScrollbar(RosterScroll, rows.Count, VisibleRows, _rowOffset, offset => _rowOffset = offset);

        if (HasManagementMenu)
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
            else if (_editor == Editor.ScrapShip)
            {
                DrawScrapReview(menu);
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
        Color color = check ? Active : Cell;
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
        ui.Draw(type, color, v.Type, 14, true, ink: Muted);
        string voyage = fleet != null && fleet.Voyages.TryGetValue(v.Id, out var order)
            ? _controller.VoyageStatus(v.Id, order) + " · " : "";
        var pending = _controller.OrderFor(v.Id);
        string detail = pending == null ? $"{voyage}{v.Design} · {v.Location}"
            : $"{(pending.NeedsNewOrder ? "需改令" : pending.RepairReturn ? "修后归队" : "待执行")} · {DestinationName(pending.Destination)} · {pending.Reason}";
        ui.Draw(new Rect(left, y + 26, right - left, 20), color, detail, 14, ink: Muted);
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
        ui.Frame(Creation);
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
            ui.Frame(CommandStrip);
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
