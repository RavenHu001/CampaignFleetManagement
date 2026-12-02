using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

/// <summary>地图上的常备舰队栏，仅通过控制器读取战役、修改名册或定位舰艇。</summary>
internal sealed partial class FleetPanel
{
    private readonly StandingFleetController _controller;
    private FleetPanelSurface? _surface;
    private string? _fleet, _focus, _lastClick, _hoverTarget;
    private string? _anchor, _editedShip;
    private CampaignVessels.ScrapReview? _scrapReview;
    private int _scrapOffset;
    private List<FleetVessel> _filteredRows = new();
    private readonly List<string> _checked = new();
    private readonly RosterVesselDetails _details = new();
    private List<FleetVessel> _unassigned = new();
    private bool _visible, _expanded, _dirty = true, _captured, _dragging;
    private int _revision = -1, _rowOffset, _chosenOffset, _releaseFrame = -1;
    private float _cardOffset;
    private string _search = "", _notice = "", _hint = "";
    private const float DoubleClickInterval = .15f;
    private Area _lastClickKind;
    private float _lastClickTime;
    private float? _deselectAt;
    private (string Id, float At)? _rowDeselect;
    private bool _doublePress;
    private Vector2 _press;
    private Hit? _pressed;
    private List<string>? _payload;
    private readonly List<Hit> _hits = new();
    private Editor _editor;
    private enum Editor { None, Create, RenameShip, ScrapShip }
    private enum Area { Control, Card, Row, Scroll, CreateFleet }
    private sealed record Hit(Rect Bounds, Area Kind, string? Id, Action? Click, ScrollTrack? Track = null);

    internal FleetPanel(StandingFleetController controller) => _controller = controller;
    internal void RefreshVesselDetails()
    {
        _details.Invalidate();
        if (_expanded && !PickingMovement) _dirty = true;
    }
    internal bool EditingText => _visible && _surface is { Alive: true } ui && (ui.Name.isFocused || ui.Search.isFocused);
    internal bool Renaming => _editor == Editor.RenameShip || _fleetManagement?.Step == FleetManagementStep.Rename;
    // 原版港旗、世界坐标点击和镜头滚轮有各自的入口。在按钮/行上开始的拖动即使越界，
    // 松手当帧也仍由本栏消费，避免落在空白或港旗上的一次操作同时成为原版地图命令。
    internal bool OwnsPointer => _visible && (_captured || _rightCaptured || _moveButton?.Track != null || _context != null
        || _fleetManagement != null || EditingVessel || TypeMenuOpen || RoleMenuOpen || _sortMenuOpen
        || _releaseFrame == Time.frameCount || Inside(Pointer()));
    private bool EditingVessel => _editor is Editor.RenameShip or Editor.ScrapShip;
    private bool Inside(Vector2 p) => InsideLayout(p) || _details.Contains(p)
        || (_expanded && (TypeMenuContains(p) || SortMenuContains(p)))
        || (_context != null && _context.Bounds.Contains(p)) || (_fleetManagement?.Bounds.Contains(p) == true)
        || (RoleMenuOpen && RoleBounds.Contains(p));

    internal void Show()
    {
        if (_surface == null || !_surface.Alive)
        {
            _surface?.Dispose();
            _surface = new FleetPanelSurface();
            _lastClick = null;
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
            _rosterView = null;
            RefreshVesselDetails();
            // 右键命令绑定打开时的职务和勾选；编制变化后应重新选取。拖动允许舰况刷新，
            // 只有拖动成员消失或其原归属已改变才取消手势。
            CloseContext();
            if (_payload != null && _payload.Any(id => !_controller.Catalog.Vessels.ContainsKey(id)
                || _controller.OwnerOf(id) != _fleet))
                CancelIntention();
            // 只在战役舰况/成员变化时重建未编组清单。滚轮、勾选、拖动预览共用同一份排序，
            // 避免每一格滚动都拿全国所有舰艇逐支扫描每一队的成员列表。
            var assigned = _controller.Fleets.SelectMany(f => f.Members).ToHashSet(StringComparer.Ordinal);
            _unassigned = _controller.Catalog.Vessels.Values.Where(v => !assigned.Contains(v.Id))
                .OrderBy(v => v.Location, StringComparer.CurrentCulture).ThenBy(v => v.Name, StringComparer.CurrentCulture)
                .ThenBy(v => v.Id, StringComparer.Ordinal).ToList();
            // 一次读档/战损或他处的编制变更可能让选中的 GUID 失去成员资格。
            if (_fleet != null && CurrentFleet == null) Select(null);
            // 整队预览绑定当时的成员清单。名单在选点期间变化，要让玩家重新确认命令范围。
            if (_moveWhole && _moveIds != null && CurrentFleet != null && !_moveIds.SequenceEqual(CurrentFleet.Members))
                EndMovement();
            _checked.RemoveAll(id => !_controller.Catalog.Vessels.ContainsKey(id) || _controller.OwnerOf(id) != _fleet);
            if (RoleMenuOpen) ValidateRoleSelection(CommandScope());
            if (_focus != null && (!_controller.Catalog.Vessels.ContainsKey(_focus) || _controller.OwnerOf(_focus) != _fleet))
                _focus = null;
            if (_editor == Editor.RenameShip && (_editedShip == null || _checked.Count != 1
                || _checked[0] != _editedShip || !_controller.Catalog.Vessels.ContainsKey(_editedShip)))
            {
                CloseVesselEditor();
            }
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
        if (Time.unscaledTime >= _nextRoleRefresh) RefreshRoleSummary();
        UpdateSplitPreview();
        if (DetailsBounds() != _details.Bounds || _details.UpdateHover(Pointer())) _dirty = true;
        if (_dirty) Render();
        UpdateMoveMarker();
        PointerInput();
        FinishCardClick(Time.unscaledTime);
        FinishRowClick(Time.unscaledTime);
        if (_dirty) Render();
    }

    internal void Hide()
    {
        if (!_visible) return;
        EndMovement();
        CancelGesture();
        CloseContext();
        CloseFleetManagement();
        CloseTypeMenu();
        CloseSortMenu();
        CloseRoleMenu();
        _roleSummaryScope = null;
        _rightCaptured = false;
        if (EditingVessel) CloseVesselEditor();
        else if (EditingText) EndTextInput();
        _textWasFocused = false;
        _lastClick = null;
        _deselectAt = null;
        _rowDeselect = null;
        _details.BeginDraw();
        _visible = false;
        _surface?.SetVisible(false);
    }

    internal void Dispose()
    {
        Hide();
        _surface?.Dispose();
        _surface = null;
        _fleet = _anchor = _editedShip = _focus = _lastClick = null;
        _scrapReview = null;
        _checked.Clear();
        _unassigned.Clear();
        _rosterView = null;
        _rosterSort = default;
        _details.Disable();
        _details.Invalidate();
        _expanded = false;
        _editor = Editor.None;
        _rowOffset = 0;
        _cardOffset = 0;
        ResetVesselFilters();
        _revision = -1;
    }

    private StandingFleet? CurrentFleet => _fleet == null ? null : _controller.Fleets.FirstOrDefault(f => f.Id == _fleet);
    private void Select(string? id)
    {
        EndMovement();
        _expanded = true;
        _fleet = id;
        _anchor = _editedShip = _focus = _lastClick = null;
        _deselectAt = null;
        _rowDeselect = null;
        _scrapReview = null;
        _checked.Clear();
        _rowOffset = 0;
        CloseContext();
        CloseFleetManagement();
        CloseRoleMenu();
        CloseSortMenu();
        ResetVesselFilters();
        _search = "";
        if (_surface != null) _surface.Search.text = "";
        _editor = Editor.None;
        _hint = "";
        _dirty = true;
    }

    private void BeginCreate()
    {
        CloseTypeMenu();
        if (_fleet != null || !_expanded) Select(null);
        OpenCreateEditor();
    }

    private void OpenCreateEditor()
    {
        _expanded = true;
        _editor = Editor.Create;
        _chosenOffset = 0;
        _surface!.Name.text = $"第 {_controller.Fleets.Count + 1} 舰队";
        _dirty = true;
    }

    private void CreateFleet()
    {
        if (!_controller.Create(_surface!.Name.text.Trim(), _checked.ToArray(), out var id, _fleet)) return;
        Select(id);
        var index = _controller.Fleets.ToList().FindIndex(f => f.Id == id);
        _cardOffset = Math.Clamp(CardContentWidth(index + 1) - (CardEnd - CardStart), 0, MaximumCardOffset);
    }

    private Hit? HitAt(Vector2 p)
    {
        // 后画的管理菜单位于行上方；从末端查找使视觉层次与命中顺序一致。
        for (int i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Bounds.Contains(p)) return _hits[i];
        return null;
    }

    private void Click(Hit hit)
    {
        // 卡片会在第一次单击时重建名册，按类型与持久 ID 识别第二击。
        float now = Time.unscaledTime;
        _lastClick = null;
        if (hit.Kind == Area.Row && hit.Id != null)
        {
            bool range = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool toggle = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            _rowDeselect = null;
            if (range || toggle) { SelectRow(hit.Id, range, toggle); return; }
            if (_doublePress) { _controller.Locate(hit.Id); return; }
            // 已选行先保留到双击窗口结束，期间仍可从原选区开始拖放。
            if (_checked.Contains(hit.Id)) _rowDeselect = (hit.Id, now + DoubleClickInterval);
            else SelectRow(hit.Id, false, false);
        }
        else if (hit.Kind == Area.Card)
        {
            if (!_expanded || _fleet != hit.Id) Select(hit.Id);
            else if (hit.Id == null) { DeselectFleet(); return; }
            else if (_doublePress)
            {
                _deselectAt = null;
                if (CurrentFleet?.Flagship is { } flagship) _controller.Locate(flagship);
                else _controller.Report("当前舰队没有可定位的旗舰。");
                return;
            }
            // 首击松手后给第二次按下留出窗口，确认双击仍需原卡片上松手。
            else _deselectAt = now + DoubleClickInterval;
        }
        else { hit.Click?.Invoke(); return; }
        _lastClick = hit.Id;
        _lastClickKind = hit.Kind;
        _lastClickTime = now;
    }

    private void FinishCardClick(float now)
    {
        if (_deselectAt is { } at && now > at && !_captured && !_rightCaptured)
            DeselectFleet();
    }

    private void FinishRowClick(float now, bool force = false)
    {
        if (_rowDeselect is not { } pending || (!force && now <= pending.At) || _captured || _rightCaptured) return;
        _rowDeselect = null;
        _lastClick = null;
        _focus = RosterSelection.Deselect(_checked, ref _anchor, _focus, pending.Id);
        _dirty = true;
    }

    private void SelectRow(string id, bool range, bool toggle)
    {
        // Shift 按当前筛选后的完整显示顺序取区间，包含其他页；锚点被过滤后从本行重新开始。
        var previous = _focus;
        _focus = RosterSelection.Select(_filteredRows, static row => row.Id, _checked, ref _anchor, id, range, toggle);
        if (_checked.Count == 1 && _focus != previous) _details.Touch();
        _dirty = true;
    }

    private void DeselectFleet()
    {
        Select(null);
        _expanded = false;
        EndTextInput();
    }

}
