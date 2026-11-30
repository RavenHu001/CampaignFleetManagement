using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using static CampaignFleetManagement.FleetPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    // 菜单绑定到打开它的对象。即使名册随后重排，右键动作也不应作用于同一行的新舰。
    private sealed record ContextItem(string Text, Action Execute, bool Caution = false);
    private sealed record ContextMenu(Rect Bounds, string Title, string? FleetId, string? ShipId,
        List<ContextItem> Items);
    private ContextMenu? _context;
    private bool _rightCaptured, _dropValid, _textWasFocused;
    private Hit? _rightOrigin;
    private Vector2 _rightPress;
    private string _dragTitle = "";
    private int _dragRevision = -1, _escapeFrame = -1;

    // UI 和原版菜单可能以不同顺序轮询同一次 Esc。处理后保留帧号，让原版不会再打开暂停菜单。
    internal bool WantsEscape => _visible && (_captured || _rightCaptured || _context != null || TypeMenuOpen
        || _editor != Editor.None || EditingText || _textWasFocused || _escapeFrame == Time.frameCount);

    private void PointerInput()
    {
        FeedPointer(Pointer(), UnityEngine.Input.GetMouseButtonDown(0), UnityEngine.Input.GetMouseButton(0),
            UnityEngine.Input.GetMouseButtonUp(0), UnityEngine.Input.GetMouseButtonDown(1),
            UnityEngine.Input.GetMouseButton(1), UnityEngine.Input.GetMouseButtonUp(1),
            UnityEngine.Input.GetKeyDown(KeyCode.Escape), UnityEngine.Input.mouseScrollDelta.y);
    }

    private void FeedPointer(Vector2 p, bool leftDown, bool leftHeld, bool leftUp, bool rightDown,
        bool rightHeld, bool rightUp, bool escape, float wheel)
    {
        if (!_visible) return;
        var hit = HitAt(p);
        if (escape && WantsEscape)
        {
            _escapeFrame = Time.frameCount;
            if (_captured || _rightCaptured) CancelIntention();
            else if (_context != null) CloseContext();
            else if (TypeMenuOpen) CloseTypeMenu();
            else if (EditingText || _textWasFocused) EndTextInput();
            else _editor = Editor.None;
            _dirty = true;
        }
        _textWasFocused = EditingText;
        if (rightDown) StartRightPress(p, hit);
        if (_rightCaptured && rightUp)
        {
            if (_rightOrigin != null && hit?.Kind == _rightOrigin.Kind && hit.Id == _rightOrigin.Id
                && !PastDragThreshold(_rightPress, p))
                OpenContext(hit, p);
            _rightOrigin = null;
            _rightCaptured = false;
            _releaseFrame = Time.frameCount;
        }
        if (!rightHeld && !rightDown && !rightUp) { _rightCaptured = false; _rightOrigin = null; }

        if (leftDown && !_rightCaptured) StartLeftPress(p, hit);
        if (_captured && _pressed is { Kind: Area.Row or Area.Check, Id: not null } origin
            && (_dragging || PastDragThreshold(_press, p)))
            TrackDrag(p, origin.Id, hit);
        if (_captured && leftUp)
        {
            _releaseFrame = Time.frameCount;
            if (_dragging)
            {
                if (hit?.Kind == Area.Card && _payload != null)
                {
                    if (_dropValid) _controller.Transfer(_payload, hit.Id);
                    else _controller.Report(_hint);
                }
            }
            else if (_pressed != null && _pressed.Kind == hit?.Kind && _pressed.Id == hit.Id && _pressed.Bounds == hit.Bounds)
                Click(hit);
            CancelGesture();
            _dirty = true;
        }
        if (_captured && !leftHeld && !leftDown && !leftUp) CancelGesture();

        if (wheel == 0 || _context != null || TypeMenuOpen) return;
        int step = wheel > 0 ? -1 : 1;
        if (_expanded && Roster.Contains(p)) { _rowOffset += step; _dirty = true; }
        else if (_expanded && _editor == Editor.Create && Creation.Contains(p)) { _chosenOffset += step; _dirty = true; }
        else if (Dock.Contains(p)) { _cardOffset += step; _dirty = true; }
    }

    private void StartLeftPress(Vector2 p, Hit? hit)
    {
        // 点击菜单外只负责关闭。从按下捕获至松手，避免同次点击选到下方的舰艇或地图港旗。
        if (_context != null && !_context.Bounds.Contains(p))
        {
            CloseContext();
            hit = null;
        }
        else if (TypeMenuOpen && !TypeMenuContains(p))
        {
            CloseTypeMenu();
            hit = null;
        }
        else if (!Inside(p)) return;
        _captured = true;
        _pressed = hit;
        _press = p;
    }

    private void StartRightPress(Vector2 p, Hit? hit)
    {
        if (!_captured && _context == null && !TypeMenuOpen && !Inside(p)) return;
        _rightCaptured = true;
        _rightOrigin = null;
        _rightPress = p;
        if (_captured) { CancelIntention(); return; }
        if (_context != null) { CloseContext(); return; }
        if (TypeMenuOpen) { CloseTypeMenu(); return; }
        if (_editor is Editor.None or Editor.Manage && hit?.Kind is Area.Row or Area.Check or Area.Card)
            _rightOrigin = hit;
    }

    private static bool PastDragThreshold(Vector2 from, Vector2 to)
    {
        var delta = to - from;
        var pixels = new Vector2(delta.x * Screen.width / Width, delta.y * Screen.height / Height);
        float threshold = EventSystem.current ? Mathf.Max(1, EventSystem.current.pixelDragThreshold) : 5;
        return pixels.sqrMagnitude >= threshold * threshold;
    }

    private void TrackDrag(Vector2 p, string originId, Hit? hit)
    {
        if (!_dragging)
        {
            if (!_controller.Catalog.Vessels.TryGetValue(originId, out var origin)) return;
            _payload = _checked.Contains(originId) ? new List<string>(_checked) : new List<string> { originId };
            _dragTitle = (_payload.Count > 1 ? $"{_payload.Count} 艘 · " : "") + $"{origin.Name} · {origin.Type}";
            _dragging = true;
            _lastClick = null;
        }
        var target = hit?.Kind == Area.Card ? hit.Id ?? "" : null;
        if (_dragRevision != _revision || _hoverTarget != target || _hint.Length == 0)
        {
            _dragRevision = _revision;
            _hoverTarget = target;
            _dropValid = false;
            if (target == null) _hint = "拖至舰队或未编组 · 在空白处松手取消";
            else
            {
                var fleet = target == "" ? null : _controller.Fleets.FirstOrDefault(f => f.Id == target);
                string? reason = _controller.CheckTransfer(_payload!, hit!.Id);
                _dropValid = reason == null;
                _hint = reason ?? (fleet == null ? "松手移入未编组" : $"松手编入「{fleet.Name}」");
            }
            _dirty = true;
        }
        _surface!.MoveDragCard(p, _dragTitle, _hint, target == null ? Muted : _dropValid ? Accent : Warning);
    }

    private void EndTextInput()
    {
        _surface!.Name.DeactivateInputField();
        _surface.Search.DeactivateInputField();
        _textWasFocused = false;
    }

    private void CancelIntention()
    {
        // Esc 或右键取消拖动时，左键可能还按着。只清掉待提交目标，继续持有手势直到松手。
        _pressed = _rightOrigin = null;
        _dragging = _dropValid = false;
        _payload = null;
        _hoverTarget = null;
        _dragTitle = _hint = "";
        _dragRevision = -1;
        _surface?.HideDragCard();
        _dirty = true;
    }

    private void CancelGesture()
    {
        CancelIntention();
        _captured = false;
    }

    private void OpenContext(Hit hit, Vector2 at)
    {
        var items = new List<ContextItem>();
        string title;
        string? shipId = null;
        if (hit.Kind == Area.Card)
        {
            if (!_expanded || hit.Id != _fleet) Select(hit.Id);
            var fleet = CurrentFleet;
            title = fleet?.Name ?? "未编组舰艇";
            if (fleet == null) items.Add(new ContextItem("新建舰队", BeginCreate));
            else
            {
                items.Add(new ContextItem("重命名舰队", () => BeginRename(fleet)));
                items.Add(new ContextItem("解散舰队…", () => _editor = Editor.Disband, true));
            }
        }
        else
        {
            if (hit.Id == null || !_controller.Catalog.Vessels.TryGetValue(hit.Id, out var ship)) return;
            _focus = shipId = ship.Id;
            title = ship.Name;
            items.Add(new ContextItem("定位到此舰", () => _controller.Locate(ship.Id)));
            // 单舰命令绑定右击的舰；批量命令只在右击已勾选成员时沿用这次勾选。
            var targets = _checked.Contains(ship.Id) ? _checked.ToArray() : new[] { ship.Id };
            var fleet = CurrentFleet;
            if (fleet != null)
            {
                var role = fleet.IsSubmarine ? "指挥艇" : "旗舰";
                bool primary = fleet.Flagship == ship.Id;
                bool deputy = fleet.Deputy == ship.Id;
                items.Add(new ContextItem((primary ? "撤下" : "设为") + role,
                    () => _controller.SetRole(fleet.Id, primary ? null : ship.Id, false)));
                if (!primary) items.Add(new ContextItem(deputy ? "撤下候补" : "设为候补",
                    () => _controller.SetRole(fleet.Id, deputy ? null : ship.Id, true)));
                items.Add(new ContextItem($"移出舰队（{targets.Length} 艘）", () => _controller.Transfer(targets, null)));
            }
            else
            {
                items.Add(new ContextItem($"以所选舰建队（{targets.Length} 艘）", () =>
                {
                    _checked.Clear();
                    _checked.AddRange(targets);
                    BeginCreate();
                }));
            }
        }
        _editor = Editor.None;
        EndTextInput();
        float height = 40 + items.Count * 35;
        const float width = 224;
        var rect = new Rect(Mathf.Clamp(at.x, 2, Width - width - 2), Mathf.Clamp(at.y, 2, Height - height - 2), width, height);
        _context = new ContextMenu(rect, title, _fleet, shipId, items);
        _lastClick = null;
        _dirty = true;
    }

    private void DrawContextMenu()
    {
        if (_context == null) return;
        var menu = _context;
        if (menu.FleetId != _fleet || (menu.ShipId != null && (!_controller.Catalog.Vessels.ContainsKey(menu.ShipId)
            || _controller.OwnerOf(menu.ShipId) != _fleet)))
        {
            CloseContext();
            return;
        }
        var box = menu.Bounds;
        // 透明射线层阻止菜单外第一次点击激活下层的 TMP 输入框。手势层同样消费这一按键。
        var ui = _surface!;
        ui.Draw(new Rect(0, 0, Width, Height), Color.clear);
        ui.Draw(box, Panel);
        _hits.Add(new Hit(box, Area.Control, null, null));
        ui.Draw(new Rect(box.x+4, box.y+2, box.width-8, 32), Panel, menu.Title, 17);
        for (int i = 0; i < menu.Items.Count; i++)
        {
            var entry = menu.Items[i];
            Control(new Rect(box.x+4, box.y+36+i*35, box.width-8, 32), entry.Text, () =>
            {
                CloseContext();
                entry.Execute();
            }, caution: entry.Caution);
        }
    }

    private void CloseContext()
    {
        if (_context == null) return;
        _context = null;
        _dirty = true;
    }
}
