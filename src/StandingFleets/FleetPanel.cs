using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using static CampaignFleetManagement.FleetPanelSurface;

namespace CampaignFleetManagement;

/// <summary>地图上的常备舰队栏，仅通过控制器读取战役、修改名册或定位舰艇。</summary>
internal sealed class FleetPanel
{
    // 参考画布中间留给地图。三个内容区是仅有的输入阻挡区，空白背景不铺设全屏 Image。
    private static readonly Rect Dock = new(418, 993, 1142, 78);
    private static readonly Rect Actions = new(418, 934, 1142, 54);
    private static readonly Rect Roster = new(18, 332, 362, 418);
    private static readonly Rect Creation = new(386, 332, 317, 418);
    private const int VisibleRows = 4, VisibleCards = 4;
    private readonly StandingFleetController _controller;
    private FleetPanelSurface? _surface;
    private string? _fleet, _focus, _lastClick, _hoverTarget;
    private readonly List<string> _checked = new();
    private List<FleetVessel> _unassigned = new();
    private bool _visible, _expanded, _dirty = true, _captured, _dragging;
    private int _revision = -1, _rowOffset, _cardOffset, _chosenOffset, _filter, _releaseFrame = -1;
    private string _search = "", _notice = "", _hint = "";
    private float _lastClickTime;
    private Vector2 _press;
    private Hit? _pressed;
    private List<string>? _payload;
    private readonly List<Hit> _hits = new();
    private Editor _editor;
    private enum Editor { None, Create, Manage, Rename, Disband }
    private enum Area { Control, Card, Row, Check }
    private sealed record Hit(Rect Bounds, Area Kind, string? Id, Action? Click);

    internal FleetPanel(StandingFleetController controller) => _controller = controller;
    internal bool EditingText => _visible && _surface is { Alive: true } ui && (ui.Name.isFocused || ui.Search.isFocused);
    // 原版港旗、世界坐标点击和镜头滚轮有各自的入口。在按钮/行上开始的拖动即使越界，
    // 松手当帧也仍由本栏消费，避免落在空白或港旗上的一次操作同时成为原版地图命令。
    internal bool OwnsPointer => _visible && (_captured || _releaseFrame == Time.frameCount || Inside(Pointer()));
    private bool Inside(Vector2 p) => Dock.Contains(p) || (_expanded && (Roster.Contains(p) || Actions.Contains(p)
        || (_editor == Editor.Create && Creation.Contains(p))));

    internal void Show()
    {
        if (_surface == null || !_surface.Alive)
        {
            _surface?.Dispose();
            _surface = new FleetPanelSurface();
            _visible = false; // 游戏重建 HUD 时，新画布在构造中保持隐藏，下面统一激活。
            _dirty = true;
        }
        if (!_visible)
        {
            _surface.SetVisible(true);
            _visible = true;
            _dirty = true;
        }
        if (_revision != _controller.Revision)
        {
            _revision = _controller.Revision;
            // 只在战役舰况/成员变化时重建未编组清单。滚轮、勾选、拖动预览共用同一份排序，
            // 避免每一格滚动都拿全国所有舰艇逐支扫描每一队的成员列表。
            var assigned = _controller.Fleets.SelectMany(f => f.Members).ToHashSet(StringComparer.Ordinal);
            _unassigned = _controller.Catalog.Vessels.Values.Where(v => !assigned.Contains(v.Id))
                .OrderBy(v => v.Location, StringComparer.CurrentCulture).ThenBy(v => v.Name, StringComparer.CurrentCulture)
                .ThenBy(v => v.Id, StringComparer.Ordinal).ToList();
            // 一次读档/战损或他处的编制变更可能让选中的 GUID 失去成员资格。
            if (_fleet != null && CurrentFleet == null) Select(null);
            _checked.RemoveAll(id => !_controller.Catalog.Vessels.ContainsKey(id) || _controller.OwnerOf(id) != _fleet);
            if (_focus != null && (!_controller.Catalog.Vessels.ContainsKey(_focus) || _controller.OwnerOf(_focus) != _fleet))
                _focus = null;
            _dirty = true;
        }
        if (_search != _surface.Search.text)
        {
            _search = _surface.Search.text;
            _rowOffset = 0;
            _dirty = true;
        }
        if (_notice != _controller.Notice)
        {
            _notice = _controller.Notice;
            _dirty = true;
        }
        if (_dirty) Render();
        PointerInput();
        if (_dirty) Render();
    }

    internal void Hide()
    {
        if (!_visible) return;
        CancelGesture();
        _visible = false;
        _surface?.SetVisible(false);
    }

    internal void Dispose()
    {
        Hide();
        _surface?.Dispose();
        _surface = null;
        _fleet = _focus = _lastClick = null;
        _checked.Clear();
        _unassigned.Clear();
        _expanded = false;
        _editor = Editor.None;
        _rowOffset = _cardOffset = _filter = 0;
        _revision = -1;
    }

    private StandingFleet? CurrentFleet => _fleet == null ? null : _controller.Fleets.FirstOrDefault(f => f.Id == _fleet);
    private void Select(string? id)
    {
        _expanded = true;
        _fleet = id;
        _focus = _lastClick = null;
        _checked.Clear();
        _filter = _rowOffset = 0;
        _search = "";
        if (_surface != null) _surface.Search.text = "";
        _editor = Editor.None;
        _hint = "";
        _dirty = true;
    }

    private void BeginCreate()
    {
        if (_fleet != null || !_expanded) Select(null);
        _expanded = true;
        _editor = Editor.Create;
        _chosenOffset = 0;
        _surface!.Name.text = $"第 {_controller.Fleets.Count + 1} 舰队";
        _dirty = true;
    }

    private void CreateFleet()
    {
        if (!_controller.Create(_surface!.Name.text.Trim(), _checked.ToArray(), out var id)) return;
        Select(id);
        var index = _controller.Fleets.ToList().FindIndex(f => f.Id == id);
        _cardOffset = Math.Max(0, index - VisibleCards + 1);
    }

    private void Render()
    {
        _dirty = false;
        var ui = _surface!;
        ui.Begin();
        _hits.Clear();
        var fleet = CurrentFleet;
        DrawDock();
        if (_expanded)
        {
            DrawRoster(fleet);
            DrawActions(fleet);
            if (_editor == Editor.Create) DrawCreation();
            ui.Input(ui.Search, new Rect(23, 376, 189, 28));
        }
        else ui.Search.gameObject.SetActive(false);
        if (_expanded && _editor == Editor.Create)
            ui.Input(ui.Name, new Rect(394, 375, 301, 35));
        else if (_expanded && _editor == Editor.Rename)
            ui.Input(ui.Name, new Rect(427, 943, 255, 35));
        else ui.Name.gameObject.SetActive(false);
        ui.End();
    }

    private void Control(Rect rect, string text, Action click, bool active = false, bool caution = false)
    {
        _surface!.Draw(rect, caution ? Warning : active ? Active : Cell, text, 15, true);
        _hits.Add(new Hit(rect, Area.Control, null, click));
    }

    private void DrawDock()
    {
        var ui = _surface!;
        ui.Draw(Dock, Panel);
        var fleets = _controller.Fleets;
        _cardOffset = Math.Clamp(_cardOffset, 0, Math.Max(0, fleets.Count - VisibleCards));
        Control(new Rect(424, 1001, 64, 61), "＋ 建队", BeginCreate);
        if (_cardOffset > 0) Control(new Rect(493, 1001, 27, 61), "‹", () => _cardOffset--);
        for (int i = 0; i < VisibleCards && _cardOffset + i < fleets.Count; i++)
        {
            var f = fleets[_cardOffset + i];
            Card(new Rect(524 + i * 202, 1001, 197, 61), f.Id, $"{f.Name}\n{(f.IsSubmarine ? "潜艇" : "水面舰")} · {f.Members.Count} 艘");
        }
        if (_cardOffset + VisibleCards < fleets.Count) Control(new Rect(1334, 1001, 27, 61), "›", () => _cardOffset++);
        Card(new Rect(1367, 1001, 185, 61), null, $"未编组\n{_unassigned.Count} 艘");
    }

    private void Card(Rect rect, string? id, string title)
    {
        bool hovered = _dragging && _hoverTarget == (id ?? "");
        _surface!.Draw(rect, hovered || (_expanded && _fleet == id) ? Active : Cell, title, 17, true);
        _hits.Add(new Hit(rect, Area.Card, id, () => Select(id)));
    }

    private void DrawRoster(StandingFleet? fleet)
    {
        var ui = _surface!;
        ui.Draw(Roster, Panel);
        string count = fleet == null ? "" : " · " + Capacity(fleet);
        ui.Draw(new Rect(23, 337, 251, 35), Panel, (fleet?.Name ?? "未编组舰艇") + count, 17);
        if (fleet != null)
            Control(new Rect(276, 338, 60, 31), "管理", () => _editor = _editor == Editor.Manage ? Editor.None : Editor.Manage);
        Control(new Rect(340, 338, 34, 31), "×", () => { _expanded = false; _editor = Editor.None; });
        string[] filters = { "全部", "水面舰", "潜艇" };
        Control(new Rect(217, 376, 74, 28), filters[_filter], () => { _filter = (_filter + 1) % 3; _rowOffset = 0; });
        Control(new Rect(296, 376, 78, 28), $"清选 ({_checked.Count})", () => _checked.Clear());

        // 编制顺序由名册保存；未编组舰按位置排列，方便同时在不同港口挑船。
        // 筛选、翻页只影响可见行。勾选按真实舰艇 GUID 保留，重名舰和同级舰互不干扰。
        var catalog = _controller.Catalog.Vessels;
        IEnumerable<FleetVessel> source = fleet == null
            ? _unassigned
            : fleet.Members.Where(catalog.ContainsKey).Select(id => catalog[id]);
        var rows = source.Where(v => (_filter == 0 || v.IsSubmarine == (_filter == 2))
            && (v.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) || v.Design.Contains(_search, StringComparison.OrdinalIgnoreCase))).ToList();
        _rowOffset = Math.Clamp(_rowOffset, 0, Math.Max(0, rows.Count - VisibleRows));
        for (int i = 0; i < VisibleRows && _rowOffset + i < rows.Count; i++)
            DrawRow(rows[_rowOffset + i], fleet, 409 + 73 * i);
        if (rows.Count == 0) ui.Draw(new Rect(24, 414, 350, 43), Panel, "当前列表中没有符合条件的舰艇。", 15);
        ui.Draw(new Rect(24, 705, 216, 36), Panel, rows.Count == 0 ? "0 艘" : $"{_rowOffset + 1}–{Math.Min(rows.Count, _rowOffset + VisibleRows)} / {rows.Count} 艘", 14);
        if (_rowOffset > 0) Control(new Rect(249, 707, 60, 31), "上一页", () => _rowOffset -= VisibleRows);
        if (_rowOffset + VisibleRows < rows.Count) Control(new Rect(313, 707, 61, 31), "下一页", () => _rowOffset += VisibleRows);

        if (fleet != null && _editor is Editor.Manage or Editor.Disband)
        {
            // 解散位于左侧舰队管理菜单。确认前显示移出的成员数，取消时保留选择。
            var menu = new Rect(28, 411, 341, _editor == Editor.Manage ? 129 : 93);
            ui.Draw(menu, Panel);
            _hits.Add(new Hit(menu, Area.Control, null, null));
            if (_editor == Editor.Disband)
            {
                ui.Draw(new Rect(35, 414, 326, 41), Panel, $"解散「{fleet.Name}」？{fleet.Members.Count} 艘将移入未编组。", 15);
                Control(new Rect(39, 460, 146, 34), "确认解散", () => { if (_controller.Disband(fleet.Id)) Select(null); }, caution: true);
                Control(new Rect(192, 460, 163, 34), "取消", () => _editor = Editor.None);
            }
            else
            {
                Control(new Rect(39, 422, 147, 34), "重命名", () => { ui.Name.text = fleet.Name; _editor = Editor.Rename; });
                Control(new Rect(192, 422, 163, 34), "解散舰队…", () => _editor = Editor.Disband, caution: true);
                var target = RoleTarget;
                if (target != null) RoleControls(fleet, target, new Rect(39, 461, 147, 31), new Rect(192, 461, 163, 31));
                else ui.Draw(new Rect(39, 462, 316, 30), Panel, "在名册点选一艘成员舰可指定职务。", 14);
                Control(new Rect(39, 500, 316, 31), "关闭菜单", () => _editor = Editor.None);
            }
        }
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

    private void DrawRow(FleetVessel v, StandingFleet? fleet, int y)
    {
        var ui = _surface!;
        bool check = _checked.Contains(v.Id);
        Color color = _focus == v.Id || check ? Active : Cell;
        var row = new Rect(23, y, 351, 70);
        var box = new Rect(24, y, 31, 70);
        ui.Draw(row, color);
        ui.Draw(box, color, check ? "选" : "□", 17, true);
        string role = fleet?.Flagship == v.Id ? (v.IsSubmarine ? "指挥艇 · " : "旗舰 · ") : fleet?.Deputy == v.Id ? "候补 · " : "";
        // 本地化字体有较高的行间距；三行各自留出完整高度，长舰名的职务仍显示在前端。
        ui.Draw(new Rect(55, y, 317, 27), color, $"{role}{v.Name} · {v.Type}", 17);
        ui.Draw(new Rect(55, y+27, 317, 21), color, $"{v.Design} · {v.Location}", 14);
        ui.Draw(new Rect(55, y+48, 70, 22), color, $"舰损 {v.Damage}", 13);
        ui.Draw(new Rect(125, y+48, 70, 22), color, $"弹药 {v.Ammo}", 13);
        ui.Draw(new Rect(195, y+48, 70, 22), color, $"燃料 {v.Fuel}", 13);
        ui.Draw(new Rect(265, y+48, 108, 22), color, $"船员 {v.Crew}", 13);
        _hits.Add(new Hit(row, Area.Row, v.Id, null));
        _hits.Add(new Hit(box, Area.Check, v.Id, null));
    }

    private string? RoleTarget => _checked.Count == 1 ? _checked[0] : _checked.Count == 0 ? _focus : null;

    private void RoleControls(StandingFleet fleet, string target, Rect primary, Rect alternate)
    {
        string role = fleet.IsSubmarine ? "指挥艇" : "旗舰";
        Control(primary, fleet.Flagship == target ? "撤下" + role : "设为" + role,
            () => _controller.SetRole(fleet.Id, fleet.Flagship == target ? null : target, false));
        Control(alternate, fleet.Deputy == target ? "撤下候补" : "设为候补",
            () => _controller.SetRole(fleet.Id, fleet.Deputy == target ? null : target, true));
    }

    private void DrawCreation()
    {
        var ui = _surface!;
        ui.Draw(Creation, Panel);
        ui.Draw(new Rect(393, 337, 299, 33), Panel, "新建舰队", 17);
        ui.Draw(new Rect(394, 413, 300, 34), Panel, $"已选 {_checked.Count} 艘 · {SelectedCapacity()}", 15);
        // 右栏只列已经勾选的舰。左栏更换筛选/搜索/页码时，仍可核对和移出其他港口的成员。
        const int pageSize = 6;
        _chosenOffset = Math.Clamp(_chosenOffset, 0, Math.Max(0, _checked.Count - pageSize));
        for (int i = 0; i < pageSize && _chosenOffset+i < _checked.Count; i++)
        {
            var id = _checked[_chosenOffset + i];
            if (!_controller.Catalog.Vessels.TryGetValue(id, out var ship)) continue;
            int y = 451 + i * 34;
            ui.Draw(new Rect(394, y, 257, 31), Cell, $"{ship.Name} · {ship.Location}", 14);
            Control(new Rect(655, y, 39, 31), "×", () => _checked.Remove(id));
        }
        if (_chosenOffset > 0) Control(new Rect(394, 664, 90, 28), "上一页", () => _chosenOffset -= pageSize);
        if (_chosenOffset + pageSize < _checked.Count) Control(new Rect(491, 664, 90, 28), "下一页", () => _chosenOffset += pageSize);
        Control(new Rect(394, 704, 201, 35), "确认建队", CreateFleet, active: true);
        Control(new Rect(601, 704, 93, 35), "取消", () => _editor = Editor.None);
    }

    private void DrawActions(StandingFleet? fleet)
    {
        var ui = _surface!;
        ui.Draw(Actions, Panel);
        if (_editor == Editor.Create)
        {
            ui.Draw(new Rect(427, 939, 1120, 45), Panel, _dragging ? _hint : "新建舰队 · 可跨港勾选成员" + Feedback(), 15);
            return;
        }
        if (_editor == Editor.Rename)
        {
            Control(new Rect(690, 943, 130, 35), "保存舰队名", () =>
            {
                if (fleet != null && _controller.Rename(fleet.Id, ui.Name.text.Trim())) _editor = Editor.None;
            });
            Control(new Rect(826, 943, 66, 35), "取消", () => _editor = Editor.None);
            ui.Draw(new Rect(900, 939, 650, 45), Panel, fleet!.Name + Feedback(), 15);
            return;
        }
        int x = 426;
        if (fleet == null)
        {
            Control(new Rect(x, 943, 150, 35), "以所选舰建队", BeginCreate);
            x += 159;
        }
        else
        {
            var target = RoleTarget;
            if (target != null)
            {
                RoleControls(fleet, target, new Rect(x, 943, 121, 35), new Rect(x + 129, 943, 116, 35));
                x += 253;
            }
            if (_checked.Count > 0)
            {
                Control(new Rect(x, 943, 125, 35), "移出所选舰", () => _controller.Transfer(_checked.ToArray(), null));
                x += 133;
            }
        }
        string context = _checked.Count > 0 ? $"已选 {_checked.Count} 艘" : fleet?.Name ?? "未编组";
        ui.Draw(new Rect(x, 939, 1550 - x, 45), Panel, _dragging ? _hint : context + Feedback(), 15);
    }

    private string Feedback() => string.IsNullOrEmpty(_notice) ? "" : "　" + _notice;
    private string SelectedCapacity()
    {
        var catalog = _controller.Catalog;
        var ships = _checked.Where(catalog.Vessels.ContainsKey).Select(id => catalog.Vessels[id]).ToList();
        if (ships.Count == 0) return "可从不同港口勾选成员";
        if (ships.Any(v => v.IsSubmarine != ships[0].IsSubmarine)) return "水面舰和潜艇须分别编组";
        return ships[0].IsSubmarine ? $"{ships.Count}/{catalog.SubLimit} 艘" : $"{ships.Sum(v => v.Cost):0}/{catalog.SurfaceLimit:0} 人";
    }

    private Hit? HitAt(Vector2 p)
    {
        // 后画的复选框和管理菜单位于行上方；从末端查找使视觉层次与命中顺序一致。
        for (int i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Bounds.Contains(p)) return _hits[i];
        return null;
    }

    private void PointerInput()
    {
        var p = Pointer();
        var hover = HitAt(p);
        if (UnityEngine.Input.GetMouseButtonDown(0) && Inside(p))
        {
            _pressed = hover;
            _press = p;
            _captured = true;
        }
        if (_captured && _pressed is { Kind: Area.Row or Area.Check, Id: not null } origin)
        {
            // 原版拖动阈值以物理屏幕像素计；坐标只在 UI 布局转换后才使用参考分辨率。
            var delta = p - _press;
            var pixels = new Vector2(delta.x * Screen.width / Width, delta.y * Screen.height / Height);
            float threshold = EventSystem.current ? Mathf.Max(1, EventSystem.current.pixelDragThreshold) : 5;
            if (!_dragging && pixels.sqrMagnitude >= threshold * threshold)
            {
                _dragging = true;
                _payload = _checked.Contains(origin.Id) ? new List<string>(_checked) : new List<string> { origin.Id };
                _lastClick = null;
                _dirty = true;
            }
            if (_dragging)
            {
                string? destination = hover?.Kind == Area.Card ? hover.Id ?? "" : null;
                if (_hoverTarget != destination || _hint.Length == 0)
                {
                    _hoverTarget = destination;
                    _hint = DropHint(hover);
                    _dirty = true;
                }
            }
        }
        if (UnityEngine.Input.GetKeyDown(KeyCode.Escape) && (_captured || _editor != Editor.None))
        {
            _releaseFrame = Time.frameCount;
            if (!_captured) _editor = Editor.None;
            // 如果仍按着鼠标，只清除动作意图，保留输入所有权直到实际松手。
            _pressed = null;
            _dragging = false;
            _payload = null;
            _hint = "";
            _hoverTarget = null;
            _dirty = true;
        }
        if (_captured && UnityEngine.Input.GetMouseButtonUp(0))
        {
            _releaseFrame = Time.frameCount;
            if (_dragging)
            {
                if (hover?.Kind == Area.Card && _payload != null && hover.Id != _fleet)
                    _controller.Transfer(_payload, hover.Id);
            }
            else if (_pressed != null && _pressed.Kind == hover?.Kind && _pressed.Id == hover.Id && _pressed.Bounds == hover.Bounds)
                Click(hover);
            CancelGesture();
            _dirty = true;
        }
        if (_captured && !UnityEngine.Input.GetMouseButton(0)) CancelGesture();
        float wheel = UnityEngine.Input.mouseScrollDelta.y;
        if (wheel == 0) return;
        int step = wheel > 0 ? -1 : 1;
        if (_expanded && Roster.Contains(p)) { _rowOffset += step; _dirty = true; }
        else if (_expanded && _editor == Editor.Create && Creation.Contains(p)) { _chosenOffset += step; _dirty = true; }
        else if (Dock.Contains(p)) { _cardOffset += step; _dirty = true; }
    }

    private string DropHint(Hit? hover)
    {
        if (hover?.Kind != Area.Card) return "拖到目标舰队卡可转隶，拖到「未编组」可移出。";
        if (hover.Id == _fleet) return "所选舰艇已在此编制。";
        if (hover.Id == null) return $"移入未编组 · {_payload!.Count} 艘";
        var fleet = _controller.Fleets.FirstOrDefault(f => f.Id == hover.Id);
        if (fleet == null || _payload == null) return "舰队已变更";
        var catalog = _controller.Catalog;
        var vessels = catalog.Vessels;
        if (_payload.Any(id => !vessels.TryGetValue(id, out var v) || v.IsSubmarine != fleet.IsSubmarine)) return $"{fleet.Name} · 舰艇类型不符";
        bool over = fleet.IsSubmarine ? fleet.Members.Count + _payload.Count > catalog.SubLimit
            : fleet.Members.Concat(_payload).Where(vessels.ContainsKey).Sum(id => vessels[id].Cost) > catalog.SurfaceLimit;
        return $"{fleet.Name} · " + (over ? "超过科技上限" : $"可接收 {_payload.Count} 艘");
    }

    private void Click(Hit hit)
    {
        if (hit.Kind is Area.Row or Area.Check && hit.Id != null)
        {
            _focus = hit.Id;
            if (hit.Kind == Area.Check)
            {
                _lastClick = null;
                if (!_checked.Remove(hit.Id)) _checked.Add(hit.Id);
            }
            else
            {
                float now = Time.unscaledTime;
                if (_lastClick == hit.Id && now - _lastClickTime <= .4f)
                {
                    _controller.Locate(hit.Id);
                    _lastClick = null;
                }
                else { _lastClick = hit.Id; _lastClickTime = now; }
            }
        }
        else { _lastClick = null; hit.Click?.Invoke(); }
    }

    private void CancelGesture()
    {
        _captured = _dragging = false;
        _pressed = null;
        _payload = null;
        _hoverTarget = null;
        _hint = "";
    }
}
