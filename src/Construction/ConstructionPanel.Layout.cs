using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using UnityEngine.UI;
using static CampaignFleetManagement.MapPanelSurface;
using static CampaignFleetManagement.PortPickerUi;

namespace CampaignFleetManagement;

internal sealed partial class ConstructionPanel
{
    private const float RowHeight = 65;
    private readonly List<Hit> _hits = new();
    private Rect _entry, _panel, _typesBounds;
    private Press? _press, _rightPress;
    private bool _rightCaptured;
    private int _visibleRows, _typeMaximum;
    private sealed record Hit(string Key, Rect Bounds, Action? Click, PanelScroll? Scroll = null,
        Action<int>? ScrollTo = null, string? VesselId = null);
    private sealed record Press(Hit? Hit, Vector2 ScreenPoint, float Grab);

    private bool Inside(Vector2 pointer) => _entry.Contains(pointer) || (_open && (_panel.Contains(pointer) || _details.Contains(pointer)));

    internal RosterVesselDetails.Dock? DetailDock
    {
        get
        {
            if (!_visible || !_open) return null;
            bool canShow = _selected.Count == 1 && !HasOrder && !HasAction && !_sortMenuOpen && !_typeMenu && !_portMenu.Open;
            return new(_panel.xMin, canShow ? _details.Priority : 0);
        }
    }

    private Rect? DetailsBounds() => DetailDock is { Priority: > 0 } own
        ? RosterVesselDetails.PlaceSide(own, _mod.StandingFleets?.DetailDock ?? new(0, 0),
            _panel.yMax - 67, opensRight: false)
        : null;

    private static bool Measure(Ui ui, out Rect entry, out Rect panel)
    {
        entry = panel = default;
        var content = ui.CountryInfo?.RTransform;
        if (!content || !content!.gameObject.activeInHierarchy) return false;
        // 国情内容会随项目增减。外框随滚动视口定位，底部可能比内容低一截。
        var viewport = content.GetComponentInParent<ScrollRect>()?.viewport
            ?? content.parent?.TryCast<RectTransform>();
        var bounds = ScreenBounds(viewport && viewport!.gameObject.activeInHierarchy ? viewport : content);
        if (bounds.width < 100 || bounds.height < 30) return false;
        const float margin = 10;
        float left = Math.Clamp(bounds.xMin, margin, Width - 185);
        float right = Math.Clamp(bounds.xMax, left + 175, Width - margin);
        float entryTop = Math.Max(margin, bounds.yMax + margin);
        var nextTurn = ui.NextTurnButton;
        float entryLimit = Height - margin;
        if (nextTurn && nextTurn.gameObject.activeInHierarchy
            && nextTurn.transform.TryCast<RectTransform>() is { } nextTurnRect)
            entryLimit = Math.Min(entryLimit, ScreenBounds(nextTurnRect).yMin - margin);
        float entryHeight = Math.Min(36, entryLimit - entryTop);
        if (entryHeight < 24) return false;
        entry = new Rect(left, entryTop, right - left, entryHeight);

        float panelWidth = Math.Min(458, left - 2 * margin);
        if (panelWidth < 300) return false;
        const float panelBottom = FleetPanel.CommandTop - 4, panelHeight = 500;
        float top = Math.Clamp(entry.yMax - 405, 101, panelBottom - panelHeight);
        panel = new Rect(left - margin - panelWidth, top, panelWidth, panelHeight);
        return true;
    }

    private void Render()
    {
        _dirty = false;
        _hits.Clear();
        var ui = _surface!;
        ui.Begin();
        _details.BeginDraw();
        Button("entry", _entry, Text("在建舰", "Ships under construction"), Toggle, active: _open);
        if (!_open)
        {
            ui.Search.gameObject.SetActive(false);
            ui.End();
            return;
        }

        var textFill = ui.Frame(_panel, "roster.construction") ? Color.clear : Panel;
        ui.DrawFleetFilterStrip(_panel, _fleetFilter);
        float x = _panel.x + 10, y = _panel.y, w = _panel.width - 20;
        var sortButton = new Rect(x + w - 120, y + 39, 120, 29);
        var closeButton = new Rect(x + w - 35, y + 6, 35, 29);
        string title = _fleetFilter switch
        {
            FleetViewFilter.Surface => Text("在建舰 · 水面", "Construction · Surface"),
            FleetViewFilter.Submarine => Text("在建舰 · 潜艇", "Construction · Subs"),
            _ => Text("在建舰", "Construction")
        };
        if (_scrap == null && _composition.Length > 0) title += $" · {_composition}";
        ui.Draw(new Rect(x, y + 5, closeButton.x - x - 6, 32), textFill, title, 19, bold: true, maxLines: 1);
        Button("close", closeButton, "×", Toggle);
        if (_scrap != null)
        {
            ui.Search.gameObject.SetActive(false);
            DrawScrapReview(x, y + 42, w);
            ui.End();
            return;
        }
        Button("sort", sortButton, _rosterSort.ButtonLabel, ToggleSortMenu, _sortMenuOpen, !HasOrder && !HasAction);
        float filterWidth = (w - 12) / 3;
        var typeBounds = new Rect(x, y + 75, filterWidth, 27);
        Button("types", typeBounds, TypeLabel(), ToggleTypes, _typeMenu || _type.Length != 0, !HasOrder);
        var portBounds = new Rect(x + filterWidth + 6, typeBounds.y, filterWidth, 27);
        DrawPortFilter(portBounds);
        Button("build", new Rect(x + 2 * (filterWidth + 6), typeBounds.y, filterWidth, 27), _buildFilter switch
        {
            1 => Text("建造中", "Building"),
            2 => Text("已暂停", "Paused"),
            _ => Text("所有建造状态", "Any build status")
        }, () => { _typeMenu = false; _buildFilter = (_buildFilter + 1) % 3; ApplyFilters(); }, _buildFilter != 0, !HasOrder);
        var detail = _selected.Count == 1 ? _filtered.FirstOrDefault(row => row.Id == _selected[0]) : null;
        var detailBounds = DetailsBounds();
        DrawRows(x, y + 108, w, detailBounds.HasValue ? detail!.Id : null);
        float footer = _panel.yMax - 62;
        DrawFooter(x, footer, w, detail != null, detailBounds.HasValue);
        if (detailBounds is { } bounds)
        {
            var close = _details.Draw(ui, bounds, detail!.Id, detail.Name, detail.Design, detail.Type,
                detail.ActualTonnage, building: true, Pointer());
            _hits.Add(new Hit("details-panel", bounds, null));
            Button("close-details", close, "×", _details.Disable);
        }
        if (_typeMenu) DrawTypes(typeBounds);
        DrawVesselMenu();
        ui.Search.interactable = !HasOrder && !HasAction && !_sortMenuOpen && !_portMenu.Open;
        ui.Input(ui.Search, new Rect(x, sortButton.y, sortButton.x - x - 6, sortButton.height));
        DrawSortMenu(sortButton);
        DrawPortOptions(portBounds);
        DrawRenameOverlay();
        ui.End();
    }

    private void DrawRows(float x, float y, float width, string? detailId)
    {
        var ui = _surface!;
        // 行控件按屏内位置复用，命中项按舰艇 GUID 记录。刷新后原位置可能已显示另一艘舰。
        var track = new Rect(x + width - 12, y, 12, _panel.yMax - 67 - y);
        _visibleRows = Math.Max(1, (int)((track.height + 4) / RowHeight));
        _offset = Math.Clamp(_offset, 0, Math.Max(0, _filtered.Length - _visibleRows));
        _details.Load(_filtered.Skip(_offset).Take(_visibleRows).Select(static row => row.Id), detailId, building: true);
        if (_filtered.Length == 0)
            ui.Draw(new Rect(x, y + 12, width, 35), Panel, _rows.Length == 0
                ? Text("本国暂无在建舰艇。", "Your navy has no ships under construction.")
                : Text("没有符合筛选条件的舰艇。", "No vessels match the filters."), 15, ink: Muted);
        var scroll = PanelScroll.Create(track, _filtered.Length, _visibleRows, _offset);
        for (int index = 0; index < _visibleRows && _offset + index < _filtered.Length; index++)
        {
            var row = _filtered[_offset + index];
            var bounds = new Rect(x, y + index * RowHeight, width - (scroll != null ? 17 : 0), RowHeight - 4);
            var checkedRow = _selected.Contains(row.Id);
            var fill = ui.DrawBackground(bounds, checkedRow ? Active : Cell,
                checkedRow ? "roster.row.background.selected" : "roster.row.background.normal");
            if (checkedRow)
                ui.Draw(new Rect(x, bounds.y, 3, bounds.height), Accent, raycast: false);
            string? name = RosterSort.KnownText(row.Name);
            string title = RosterSort.KnownText(row.Design) ?? name ?? "—";
            ui.Draw(new Rect(x + 7, bounds.y + 2, bounds.width - 72, 22), fill, title, 16, bold: true);
            ui.Draw(new Rect(bounds.xMax - 56, bounds.y + 2, 53, 22), fill,
                string.IsNullOrEmpty(row.Type) ? "—" : row.Type, 14, true, ink: Muted);
            float half = (bounds.width - 12) * .5f;
            string progress = row.Progress < 0 ? "—" : $"{row.Progress:0.#}%";
            string timing = row.Paused ? Text("已暂停", "Paused")
                : row.Months is { } months ? Text($"约 {months} 个月", $"~{months} mo") : "";
            string status = timing.Length == 0 ? progress : $"{progress} · {timing}";
            string port = row.PortName ?? (row.CanAssign ? Text("未分配", "Unassigned") : "—");
            if (name != null && !title.Equals(name, StringComparison.OrdinalIgnoreCase))
                ui.Draw(new Rect(x + 7, bounds.y + 24, half, 17), fill, name, 14, ink: Ink);
            ui.Draw(new Rect(x + 7, bounds.y + 41, half, 18), fill, status, 13, ink: row.Paused ? Muted : Ink);
            var portBounds = new Rect(x + 9 + half, bounds.y + 24, half - 2, 17);
            ui.Draw(portBounds, fill,
                Text($"完工港 · {port}", $"Port · {port}"), 13, ink: row.PortId == null ? Muted : Ink);
            string amount = _details.CardAmount(row.Id);
            ui.Draw(new Rect(portBounds.x, bounds.y + 41, portBounds.width, 18), fill,
                Text($"月费 {amount}", $"Cost {amount}"), 13, ink: Accent);
            _hits.Add(new Hit(row.Id, bounds, () => ClickRow(row.Id), VesselId: row.Id));
        }
        if (scroll != null) DrawScroll(scroll, value => SetOffset(value, false));
    }

    private void DrawFooter(float x, float y, float width, bool hasTarget, bool showingDetails)
    {
        var ui = _surface!;
        ui.Draw(new Rect(x, y, width, 1), Line, raycast: false);
        if (_order is { } order)
        {
            ui.Draw(new Rect(x, y + 3, width, 21), Panel, _status, 14, ink: Muted);
            ui.Draw(new Rect(x, y + 26, width - 200, 29), Panel,
                Text($"待分配 {order.Batch.Length} 艘", $"Assign {order.Batch.Length} vessels"), 14);
            Button("cancel", new Rect(x + width - 188, y + 26, 71, 29), Text("取消", "Cancel"), CancelFromPanel);
            Button("confirm", new Rect(x + width - 111, y + 26, 111, 29), Text("确认分配", "Confirm"),
                Confirm, active: _portId != null, enabled: _portId != null);
            return;
        }
        var assignButton = new Rect(x + width - 127, y + 26, 127, 29);
        var clearButton = new Rect(assignButton.x - 71, assignButton.y, 65, assignButton.height);
        var detailsButton = new Rect(clearButton.x - 64, clearButton.y, 58, clearButton.height);
        var count = _selected.Count;
        float countWidth = detailsButton.x - x - 8;
        bool narrow = countWidth < 150;
        string counts = narrow
            ? Text($"{_filtered.Length}/{_fleetFilterCount} · 选 {count}", $"{_filtered.Length}/{_fleetFilterCount} · {count} sel.")
            : Text($"显示 {_filtered.Length}/{_fleetFilterCount} · 已选 {count}", $"{_filtered.Length}/{_fleetFilterCount} shown · {count} selected");
        const float narrowCountWidth = 116;
        ui.Draw(narrow ? new Rect(x, y + 3, narrowCountWidth, 21)
            : new Rect(x, detailsButton.y, countWidth, detailsButton.height), Panel, counts, 14);
        float statusX = narrow ? x + narrowCountWidth + 5 : x;
        ui.Draw(new Rect(statusX, y + 3, x + width - statusX, 21), Panel, _status, 14, ink: Muted);
        Button("details", detailsButton, Text("详情", "Details"), () => _details.Toggle(hasTarget),
            showingDetails || (_details.Enabled && !hasTarget), !HasAction);
        Button("clear", clearButton, Text("清选", "Clear"), ClearVesselSelection, enabled: count != 0);
        Button("assign", assignButton, Text("分配完工港", "Assign port"), BeginPicking,
            enabled: _filtered.Any(row => row.CanAssign && _selected.Contains(row.Id)));
    }

    private string TypeLabel() => _type switch
    {
        "" => Text("全部舰种", "All types"),
        "*" => Text("全部水面舰", "Surface ships"),
        _ => _type
    };

    private void ToggleTypes()
    {
        _typeMenu = !_typeMenu;
        _typeOffset = 0;
    }

    private void DrawTypes(Rect trigger)
    {
        var options = _rows.Where(row => _fleetFilter.Includes(row.Submarine)).Select(row => row.Type).Where(type => type.Length != 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(type => type, StringComparer.OrdinalIgnoreCase).ToArray();
        const int shown = 6;
        int count = Math.Min(shown, options.Length);
        _typeMaximum = Math.Max(0, options.Length - shown);
        _typeOffset = Math.Clamp(_typeOffset, 0, _typeMaximum);
        float width = Math.Min(218, _panel.width - 20);
        int commonRows = _fleetFilter == FleetViewFilter.All ? 2 : 1;
        _typesBounds = new Rect(trigger.x, trigger.yMax + 2, width, 8 + (commonRows + count) * 29);
        _surface!.Draw(_typesBounds, Line);
        _surface.Draw(Inset(_typesBounds, 1), Panel);
        _hits.Add(new Hit("type-menu", _typesBounds, null));
        void TypeButton(string type, string label, int index, float trim = 0)
        {
            Button("type:" + type, new Rect(trigger.x + 4, _typesBounds.y + 4 + 29 * index, width - 8 - trim, 26),
                label, () => { _type = type; _typeMenu = false; ApplyFilters(); }, _type == type);
        }
        TypeButton("", Text("全部舰种", "All types"), 0);
        if (commonRows == 2) TypeButton("*", Text("全部水面舰", "Surface ships"), 1);
        float trim = _typeMaximum == 0 ? 0 : 16;
        for (int index = 0; index < count; index++)
        {
            var type = options[_typeOffset + index];
            TypeButton(type, Text((type + " " + CampaignVessels.TypeName(type)).TrimEnd(), type), index + commonRows, trim);
        }
        var track = new Rect(_typesBounds.xMax - 15, _typesBounds.y + 4 + 29 * commonRows, 10, 29 * count);
        if (PanelScroll.Create(track, options.Length, shown, _typeOffset) is { } scroll)
            DrawScroll(scroll, value => SetOffset(value, true));
    }

    private void DrawScroll(PanelScroll scroll, Action<int> setOffset)
    {
        _surface!.Draw(scroll.Bounds, Cell);
        _surface.Draw(Inset(scroll.Thumb, 2), Muted, raycast: false);
        _hits.Add(new Hit("scroll", scroll.Bounds, null, scroll, setOffset));
    }

    private void Button(string id, Rect bounds, string label, Action click, bool active = false,
        bool enabled = true, bool danger = false)
    {
        _surface!.ButtonFace(bounds, label, active, enabled, danger);
        _hits.Add(new Hit(id, bounds, enabled ? click : null));
    }

    private Hit? HitAt(Vector2 pointer)
    {
        // 类型菜单画在行区之上。倒序检查，使弹层和选项先接收点击。
        for (int index = _hits.Count - 1; index >= 0; index--)
            if (_hits[index].Bounds.Contains(pointer)) return _hits[index];
        return null;
    }

    private void HandlePointer()
    {
        if (EscapeConsumed || FleetPanelInput.RightBackOwnsPress) return;
        var screenPoint = (Vector2)Input.mousePosition;
        var pointer = FromScreen(screenPoint);
        var inside = Inside(pointer);
        var hit = HitAt(pointer);
        if (inside && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.mouseScrollDelta.y != 0))
            FleetPanelInput.NoteRosterInput(FleetPanelInput.RosterSide.Construction);
        if (HandleRightPointer(pointer, screenPoint, hit, inside)) return;
        if (Input.GetMouseButtonDown(0) && (_sortMenuOpen && !_sortMenuBounds.Contains(pointer) && hit?.Key != "sort"
            || _portMenu.Open && !_portMenu.Bounds.Contains(pointer) && hit?.Key != "ports"))
        {
            CloseSortMenu();
            ClosePortMenu();
            _press = new Press(null, screenPoint, 0);
            return;
        }
        var dismissBounds = _menu?.Bounds ?? (_renameId != null ? RenameBounds : (Rect?)null);
        if (Input.GetMouseButtonDown(0) && dismissBounds is { } bounds && !bounds.Contains(pointer))
        {
            // 菜单外点击只收起菜单。按下到松手仍属于名册，阻止点击穿透到海图。
            CloseActions();
            _press = new Press(null, screenPoint, 0);
            return;
        }
        if (Input.GetMouseButtonDown(0) && inside)
        {
            if (_typeMenu && !_typesBounds.Contains(pointer) && hit?.Key != "types")
            {
                _typeMenu = false;
                _dirty = true;
            }
            _press = new Press(hit, screenPoint, hit?.Scroll?.Grab(pointer) ?? 0);
        }
        float wheel = Input.mouseScrollDelta.y;
        if (_press?.Hit?.Scroll is { } scroll)
            _press.Hit.ScrollTo!.Invoke(scroll.Offset(pointer, _press.Grab));
        else
        {
            // 超过阈值后撤销按钮命中，仍接管鼠标直至松手。拖出再回到确认键也不会提交。
            if (_press is { Hit: not null } captured && FleetPanelInput.PastDragThreshold(captured.ScreenPoint, screenPoint))
                _press = captured with { Hit = null };
            if (wheel != 0 && _open && !_sortMenuOpen && _menu == null && _panel.Contains(pointer))
            {
                int step = wheel > 0 ? -1 : 1;
                if (_portMenu.Open) { if (_portMenu.Bounds.Contains(pointer) && _portMenu.Scroll(step)) _dirty = true; }
                else if (_scrap != null) SetScrapOffset(_scrapOffset + step);
                else if (!EditingAction)
                {
                    bool types = _typeMenu && _typesBounds.Contains(pointer);
                    SetOffset((types ? _typeOffset : _offset) + step, types);
                }
            }
        }
        if (_press == null || Input.GetMouseButton(0)) return;
        var pressed = _press;
        _press = null;
        _releaseFrame = Time.frameCount;
        // 松手时重新命中。列表刷新或窗口尺寸变化后，旧的按钮动作应失效。
        if (Input.GetMouseButtonUp(0) && pressed.Hit is { } original && hit?.Key == original.Key
            && hit.Bounds == original.Bounds)
        {
            hit?.Click?.Invoke();
            _dirty = true;
        }
    }

    private bool HandleRightPointer(Vector2 pointer, Vector2 screenPoint, Hit? hit, bool inside)
    {
        if (Input.GetMouseButtonDown(1) && inside && _press == null && _mod.StandingFleets?.HasPointerGesture != true)
        {
            _rightCaptured = true;
            _rightPress = !HasOrder && !EditingAction && !_sortMenuOpen && !_portMenu.Open && hit?.VesselId != null
                ? new Press(hit, screenPoint, 0) : null;
            if (_sortMenuOpen) CloseSortMenu();
            else if (_portMenu.Open) ClosePortMenu();
            else if (_menu != null) CloseActions();
        }
        if (!_rightCaptured) return false;
        if (_rightPress is { } captured && FleetPanelInput.PastDragThreshold(captured.ScreenPoint, screenPoint))
            _rightPress = null;
        if (!Input.GetMouseButton(1))
        {
            if (Input.GetMouseButtonUp(1) && _rightPress?.Hit is { VesselId: { } id } original
                && hit?.VesselId == id && hit.Bounds == original.Bounds)
                OpenVesselMenu(id, pointer);
            _rightCaptured = false;
            _rightPress = null;
            _releaseFrame = Time.frameCount;
        }
        return true;
    }

    private void SetOffset(int value, bool typeScroll)
    {
        if (typeScroll)
        {
            value = Math.Clamp(value, 0, _typeMaximum);
            if (value == _typeOffset) return;
            _typeOffset = value;
        }
        else
        {
            value = Math.Clamp(value, 0, Math.Max(0, _filtered.Length - _visibleRows));
            if (value == _offset) return;
            _offset = value;
        }
        _dirty = true;
    }
}
