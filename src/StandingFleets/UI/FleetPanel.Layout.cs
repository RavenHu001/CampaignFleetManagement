using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private static readonly Rect Roster = new(18, 332, 496, 418);
    private static readonly Rect RosterScroll = new(Roster.x + 10, 450, 12, 248);
    private static readonly Rect Creation = new(Roster.xMax + 6, Roster.y, 317, Roster.height);
    private static Rect ManageButton => new(Roster.xMax - 75, 338, 69, 31);
    private static Rect PortFilterButton => new(Roster.xMax - 84, 417, 78, 28);
    private static Rect TypeFilterButton => new(PortFilterButton.x - 79, PortFilterButton.y, 74, 28);
    private static Rect SearchField => new(Roster.x + 5, PortFilterButton.y, TypeFilterButton.x - Roster.x - 10, 28);
    private static Rect CreationNameField => new(Creation.x + 8, 375, Creation.width - 16, 35);
    private const int VisibleRows = 4;
    private const float RowPitch = 62;
    private int ScrapVisibleRows => Math.Clamp(_scrapReview?.Ids.Length ?? 0, 1, 7);
    private Rect ManagementBounds => new(Roster.x + 10, RosterScroll.y, Roster.width - 20, _editor switch
    {
        Editor.RenameShip => 122,
        Editor.ScrapShip => 82 + ScrapVisibleRows * 29,
        _ => 93
    });

    internal RosterVesselDetails.Dock? DetailDock
    {
        get
        {
            if (!_visible || !_expanded) return null;
            if (CommandOpen) return new(Roster.xMax, 0);
            float edge = _editor == Editor.Create ? Creation.xMax : Roster.xMax;
            if (_context != null) edge = Math.Max(edge, _context.Bounds.xMax);
            bool canShow = _details.Enabled && _editor == Editor.None && _context == null && _fleetManagement == null
                && !TypeMenuOpen && !_sortMenuOpen && !_portMenu.Open && DetailVessel() != null;
            return new(edge, canShow ? _details.Priority : 0);
        }
    }

    private Rect? DetailsBounds() => DetailDock is { Priority: > 0 } own
        ? RosterVesselDetails.PlaceSide(own, Mod.Instance?.Construction?.DetailDock ?? new(Width, 0),
            RosterScroll.yMax, opensRight: true)
        : null;

    private FleetVessel? DetailVessel() => _checked.Count == 1
        && _controller.Catalog.Vessels.TryGetValue(_checked[0], out var row) && MatchesVessel(row) ? row : null;

    private bool InsideLayout(Vector2 p) => Dock.Contains(p) || CommandStripVisible && CommandStrip.Contains(p)
        || (CommandOpen || _expanded) && Roster.Contains(p)
        || (_expanded && _editor == Editor.Create && Creation.Contains(p));

    private static readonly Color Officer = new(.996f, .802f, .462f);
    private static readonly Color OfficerBackground = new(.275f, .217f, .147f);

    private void Render()
    {
        _dirty = false;
        // 建队和转编会在松手当帧更新名册，不能等到下一次 Show 才发布对应的摘要。
        RefreshSummaries();
        var ui = _surface!;
        ui.Begin();
        _details.BeginDraw();
        _hits.Clear();
        _tooltips.Clear();
        var fleet = CurrentFleet;
        if (CommandOpen)
        {
            ui.Search.gameObject.SetActive(false);
            ui.Name.gameObject.SetActive(false);
            switch (ActiveCommand)
            {
                case FleetCommand.Move when PickingMovement: DrawMovePicker(); break;
                case FleetCommand.SplitReturn when PickingMovement:
                    DrawSplitMap(ui, Pointer());
                    DrawSplitPicker();
                    break;
                case FleetCommand.Roles when RoleMenuOpen: DrawRoleMenu(); break;
                default: DrawUnavailableCommand(); break;
            }
            DrawDock();
            DrawCommandConsole(fleet);
            DrawHoverTip();
            ui.End();
            return;
        }
        DrawDock();
        DrawCommandConsole(fleet);
        if (_expanded)
        {
            DrawRoster(fleet);
            if (_editor == Editor.Create) DrawCreation();
            ui.Search.interactable = !EditingVessel && _fleetManagement == null && !_sortMenuOpen && !_portMenu.Open;
            ui.Input(ui.Search, SearchField);
        }
        else ui.Search.gameObject.SetActive(false);
        if (_expanded && _editor == Editor.Create)
            ui.Input(ui.Name, CreationNameField, "input.creation.background");
        else if (_expanded && _editor == Editor.RenameShip)
        {
            var bounds = ManagementBounds;
            ui.Input(ui.Name, new Rect(bounds.x + 9, bounds.y + 34, bounds.width - 18, 34), "input.rename.background");
        }
        else if (_fleetManagement?.Step != FleetManagementStep.Rename) ui.Name.gameObject.SetActive(false);
        DrawVesselTypeOptions();
        DrawRosterSortMenu(fleet);
        DrawContextMenu();
        DrawFleetManagement();
        DrawHoverTip();
        ui.End();
    }

    private void Control(Rect rect, string text, Action click, bool active = false, bool caution = false, bool enabled = true,
        string? id = null, string? icon = null)
    {
        _surface!.ButtonFace(rect, text, active, enabled, danger: caution, icon: icon);
        _hits.Add(new Hit(rect, Area.Control, id, enabled ? click : null));
    }

    private void DrawRoster(StandingFleet? fleet)
    {
        var ui = _surface!;
        var textFill = ui.Frame(Roster, "roster.in-service") ? Color.clear : Panel;
        ui.DrawFleetFilterStrip(Roster, ViewFilter);
        float titleX = Roster.x + 10;
        var titleBounds = new Rect(titleX, 337, SortButton.x - titleX - 6, 35);
        string title = fleet?.Name ?? "未编组舰艇";
        if (ViewFilter != FleetViewFilter.All) title = $"{ViewFilter.Label()} · {title}";
        if (ui.Draw(titleBounds, textFill, title, 19, ink: Ink, bold: true, maxLines: 1)) AddTooltip(titleBounds, title);
        DrawSummary(new Rect(titleX, 372, Roster.width - 20, 42), SummaryFor(fleet), fleet?.IsSubmarine);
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
            DrawRow(rows[_rowOffset + i], fleet, new Rect(rowLeft, RosterScroll.y + RowPitch * i, rowRight - rowLeft, RowPitch - 3));
        if (rows.Count == 0) ui.Draw(new Rect(Roster.x + 6, RosterScroll.y + 4, Roster.width - 12, 43), textFill, "当前列表中没有符合条件的舰艇。", 15);
        ui.Draw(new Rect(contentLeft, 704, Roster.width - 20, 1), Line, raycast: false);
        string count = rows.Count == 0 ? "0 艘" : $"{_rowOffset + 1}–{Math.Min(rows.Count, _rowOffset + VisibleRows)} / {rows.Count} 艘";
        var clear = new Rect(rowRight - 78, 710, 78, 28);
        var detailsButton = new Rect(clear.x - 64, clear.y, 58, clear.height);
        ui.Draw(new Rect(contentLeft, clear.y, detailsButton.x - contentLeft - 6, clear.height), textFill,
            _checked.Count > 0 ? $"{count} · 已选 {_checked.Count}" : count, 14);
        Control(detailsButton, "详情", () => _details.Toggle(hasTarget),
            active: detailBounds.HasValue || (_details.Enabled && !hasTarget),
            enabled: _editor == Editor.None, id: "details");
        Control(clear, "清选", ClearVesselSelection, id: "clear-selection");
        DrawScrollbar(RosterScroll, rows.Count, VisibleRows, _rowOffset, offset => _rowOffset = offset);
        if (detailBounds is { } bounds)
        {
            var close = _details.Draw(ui, bounds, detail!.Id, detail.Name, detail.Design, detail.Type,
                detail.ActualTonnage, building: false, Pointer());
            _hits.Add(new Hit(bounds, Area.Control, "details-panel", null));
            Control(close, "×", _details.Disable, id: "close-details", icon: "icon.control.close");
        }

        if (EditingVessel)
        {
            // 重命名在当前名册内输入、确认和取消，与解散共用这个局部面板。
            // 即使面板遮住成员行，空白区域也不能把点击传到下面的成员行。
            var menu = ManagementBounds;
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
        DrawPortOptions(source);
    }

    private void DrawScrapReview(Rect menu)
    {
        var ui = _surface!;
        var fill = ui.Frame(menu, "panel.dialog") ? Color.clear : Panel;
        if (_scrapReview is not { } review) return;
        float x = menu.x + 9, width = menu.width - 18;
        ui.Draw(new Rect(x, menu.y + 5, width, 28), fill, $"确认报废 {review.Ids.Length} 艘舰艇？", 16, bold: true);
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

    private void DrawRow(FleetVessel v, StandingFleet? fleet, Rect row)
    {
        var ui = _surface!;
        bool check = _checked.Contains(v.Id);
        var textFill = ui.DrawBackground(row, check ? Active : Cell,
            check ? "roster.row.background.selected" : "roster.row.background.normal");
        float y = row.y, left = row.x + 7, right = row.xMax - 3;
        if (_focus == v.Id || check)
            ui.Draw(new Rect(row.x, row.y, 3, row.height), check ? Accent : Muted, raycast: false);
        bool hasClass = !string.IsNullOrWhiteSpace(v.Design) && v.Design != "—";
        string title = hasClass ? v.Design : v.Name;
        string flagship = fleet?.Flagship == v.Id ? (v.IsSubmarine ? "指挥艇" : "旗舰") : "";
        float titleX = left;
        if (flagship.Length > 0)
        {
            var badgeWidth = flagship.Length == 3 ? 54 : 41;
            var badge = new Rect(titleX, y + 3, badgeWidth, 18);
            var icon = Theme(v.IsSubmarine ? "icon.roster.commander" : "icon.roster.flagship");
            if (icon.HasValue) ui.Draw(badge, Color.white, raycast: false, graphic: icon);
            ui.Draw(badge, icon.HasValue ? Color.clear : OfficerBackground, flagship, 13, true, ink: Officer, bold: true);
            titleX += badgeWidth + 3;
        }
        // 级名占首行，港口状态与职责使用固定右列。
        const float statusWidth = 108;
        float statusX = right - statusWidth;
        var type = new Rect(statusX - 47, y + 2, 42, 20);
        ui.Draw(new Rect(titleX, y, type.x - titleX - 3, 23), textFill, title, 17, ink: Ink, bold: true);
        ui.Draw(type, textFill, v.Type, 14, true, ink: Muted);
        ui.DrawSkin(new Rect(statusX, y + 3, statusWidth, 18), v.InPort ? Active : ControlFill,
            v.InPort ? "roster.status.port" : "roster.status.sea",
            v.InPort ? "在港" : v.AtSea ? "海上" : "不在港", 14, true, ink: v.InPort ? Accent : Ink, bold: true);
        ui.Draw(new Rect(statusX, y + 23, statusWidth, 18), Panel,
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
            ui.Draw(new Rect(left, y + 22, nameWidth, 18), textFill, v.Name, 14, ink: Ink);
            detailX += nameWidth + 4;
        }
        ui.Draw(new Rect(detailX, y + 22, detailRight - detailX, 18), textFill, detail, 14, ink: Muted);
        var damageInk = v.Damage.EndsWith('%') && v.Damage != "0%" ? Officer : Ink;
        const float monthlyWidth = 124, crewWidth = 100;
        float statWidth = (right - left - monthlyWidth - crewWidth) / 3;
        ui.Draw(new Rect(left, y + 40, statWidth, 19), textFill, $"舰损 {v.Damage}", 13, ink: damageInk);
        ui.Draw(new Rect(left + statWidth, y + 40, statWidth, 19), textFill, $"弹药 {v.Ammo}", 13, ink: v.Ammo == "—" ? Muted : Ink);
        ui.Draw(new Rect(left + statWidth * 2, y + 40, statWidth, 19), textFill, $"燃料 {v.Fuel}", 13);
        ui.Draw(new Rect(left + statWidth * 3, y + 40, crewWidth, 19), textFill, $"船员 {v.Crew}", 13);
        ui.Draw(new Rect(right - monthlyWidth, y + 40, monthlyWidth, 19), textFill, $"月费 {_details.CardAmount(v.Id)}",
            13, ink: Accent);
        _hits.Add(new Hit(row, Area.Row, v.Id, null));
    }

    private void DrawCreation()
    {
        var ui = _surface!;
        var portrait = new Rect(Creation.xMax - 145, Creation.yMax - 249, 128, 190);
        bool themed = ui.Frame(Creation, "fleet.creation", portraitBounds: portrait);
        ui.DrawFleetFilterStrip(Creation, ViewFilter);
        float x = CreationNameField.x, width = CreationNameField.width;
        ui.Draw(new Rect(x, 337, width, 33), themed ? Color.clear : Panel,
            ViewFilter == FleetViewFilter.All ? "新建舰队" : $"新建舰队 · {ViewFilter.Label()}", 19, bold: true);
        var selected = _checked.Select(id => _controller.Catalog.Vessels.GetValueOrDefault(id)).ToArray();
        var types = selected.OfType<FleetVessel>().Select(ship => ship.IsSubmarine).Distinct().ToArray();
        DrawSummary(new Rect(x, 413, width, 54), Summarize(selected), types.Length == 1 ? types[0] : null,
            creating: true, mixed: types.Length > 1);
        // 右栏只列已经勾选的舰。左栏更换筛选/搜索/页码时，仍可核对和移出其他港口的成员。
        const int pageSize = 6;
        _chosenOffset = Math.Clamp(_chosenOffset, 0, Math.Max(0, _checked.Count - pageSize));
        for (int i = 0; i < pageSize && _chosenOffset+i < _checked.Count; i++)
        {
            var id = _checked[_chosenOffset + i];
            if (!_controller.Catalog.Vessels.TryGetValue(id, out var ship)) continue;
            int y = 475 + i * 34;
            ui.Draw(new Rect(x, y, 245, 31), themed ? Color.clear : Cell, $"{ship.Name} · {ship.Location}", 14);
            Control(new Rect(x + 248, y, 39, 31), "×", () => _checked.Remove(id), icon: "icon.control.remove");
        }
        DrawScrollbar(new Rect(x + 292, 475, 13, 201), _checked.Count, pageSize, _chosenOffset, offset => _chosenOffset = offset);
        Control(new Rect(x, 704, width - 100, 35), "确认建队", CreateFleet, active: true);
        Control(new Rect(x + width - 94, 704, 94, 35), "取消", CloseCreateEditor);
    }

}
