using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.FleetPanelSurface;

namespace CampaignFleetManagement;

/// <summary>地图上的常备舰队栏，仅通过控制器读取战役、修改名册或定位舰艇。</summary>
internal sealed partial class FleetPanel
{
    private readonly StandingFleetController _controller;
    private FleetPanelSurface? _surface;
    private string? _fleet, _focus, _lastClick, _hoverTarget;
    private readonly List<string> _checked = new();
    private List<FleetVessel> _unassigned = new();
    private bool _visible, _expanded, _dirty = true, _captured, _dragging;
    private int _revision = -1, _rowOffset, _cardOffset, _chosenOffset, _releaseFrame = -1;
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
    internal bool OwnsPointer => _visible && (_captured || _rightCaptured || _context != null || TypeMenuOpen || _releaseFrame == Time.frameCount || Inside(Pointer()));
    private bool Inside(Vector2 p) => InsideLayout(p) || (_expanded && TypeMenuContains(p))
        || (_context != null && _context.Bounds.Contains(p));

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
        CloseContext();
        CloseTypeMenu();
        _rightCaptured = false;
        if (EditingText) EndTextInput();
        _textWasFocused = false;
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
        _rowOffset = _cardOffset = 0;
        ResetTypeFilter();
        _revision = -1;
    }

    private StandingFleet? CurrentFleet => _fleet == null ? null : _controller.Fleets.FirstOrDefault(f => f.Id == _fleet);
    private void Select(string? id)
    {
        _expanded = true;
        _fleet = id;
        _focus = _lastClick = null;
        _checked.Clear();
        _rowOffset = 0;
        CloseContext();
        ResetTypeFilter();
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

    private Hit? HitAt(Vector2 p)
    {
        // 后画的复选框和管理菜单位于行上方；从末端查找使视觉层次与命中顺序一致。
        for (int i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Bounds.Contains(p)) return _hits[i];
        return null;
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

}
