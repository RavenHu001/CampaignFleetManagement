using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    // 菜单绑定到打开它的对象。即使名册随后重排，右键动作也不应作用于同一行的新舰。
    private sealed record ContextItem(string Text, Action Execute, bool Caution = false, ContextItem? Alongside = null);
    private sealed record ContextMenu(Rect Bounds, string Title, string? FleetId, string ShipId,
        List<ContextItem> Items);
    private ContextMenu? _context;
    private bool _rightCaptured, _dropValid, _textWasFocused;
    private Hit? _rightOrigin;
    private Vector2 _rightPress;
    private Vector2? _outsidePress;
    private const int CardStart = 484, CardStride = 203;
    private bool _sorting;
    private int _insertionSlot = -1;
    private float _nextEdgeScroll;
    private string _dragTitle = "";
    private int _dragRevision = -1, _escapeFrame = -1;

    // UI 和原版菜单可能以不同顺序轮询同一次 Esc。处理后保留帧号，让原版不会再打开暂停菜单。
    internal bool WantsEscape => _visible && (PickingMovement || _captured || _rightCaptured || _context != null || TypeMenuOpen
        || _editor != Editor.None || EditingText || _textWasFocused || _escapeFrame == Time.frameCount);

    private void PointerInput()
    {
        var construction = Mod.Instance?.Construction;
        bool escape = Input.GetKeyDown(KeyCode.Escape) && construction?.EscapeConsumed != true;
        var pointer = Pointer();
        if (!_captured && !_rightCaptured && construction != null
            && (construction.OwnsPointer || construction.EditingText || construction.EscapeConsumed))
        {
            _outsidePress = null;
            // 鼠标停在右侧时仍可退出左侧的活动菜单。只转发已归属左侧的按键。
            if (escape && WantsEscape) FeedPointer(pointer, false, false, false, false, false, false, true, 0);
            return;
        }
        FeedPointer(pointer, UnityEngine.Input.GetMouseButtonDown(0), UnityEngine.Input.GetMouseButton(0),
            UnityEngine.Input.GetMouseButtonUp(0), UnityEngine.Input.GetMouseButtonDown(1),
            UnityEngine.Input.GetMouseButton(1), UnityEngine.Input.GetMouseButtonUp(1),
            escape, UnityEngine.Input.mouseScrollDelta.y);
    }

    private void FeedPointer(Vector2 p, bool leftDown, bool leftHeld, bool leftUp, bool rightDown,
        bool rightHeld, bool rightUp, bool escape, float wheel)
    {
        if (!_visible) return;
        var hit = HitAt(p);
        if (PickingMovement)
        {
            MovePointer(p, hit, leftDown, leftHeld, leftUp, escape, wheel);
            return;
        }
        if (escape && WantsEscape)
        {
            _escapeFrame = Time.frameCount;
            if (_captured || _rightCaptured) CancelIntention();
            else if (_context != null) CloseContext();
            else if (TypeMenuOpen) CloseTypeMenu();
            else if (EditingVessel) CloseVesselEditor();
            else if (EditingText || _textWasFocused) EndTextInput();
            else _editor = Editor.None;
            _dirty = true;
        }
        _textWasFocused = EditingText;
        if (rightDown) { _lastClick = null; StartRightPress(p, hit); }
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
        if (_outsidePress is { } outside)
        {
            // 放开时才取消舰队选择，允许玩家拖动地图照常平移、来回查看舰队的位置。
            if (PastDragThreshold(outside, p) || !leftHeld || leftUp)
            {
                if (leftUp && !PastDragThreshold(outside, p) && !Inside(p)) DeselectFleet();
                _outsidePress = null;
            }
        }
        if (_captured && _pressed?.Track is { } track && (leftHeld || leftUp))
            ScrollTo(track, p, begin: false);
        // 先更新可见区，再计算本帧插入线，滚轮滚过屏外几队后松手也能对准当前牌。
        if (wheel != 0 && _context == null && _pressed?.Track == null)
        {
            int step = wheel > 0 ? -1 : 1;
            if (TypeMenuOpen && TypeMenuContains(p)) { _typeOffset += step; _dirty = true; }
            else if (!TypeMenuOpen)
            {
                if (_editor == Editor.ScrapShip && ManagementBounds.Contains(p)) SetScrapOffset(_scrapOffset + step);
                else if (_expanded && Roster.Contains(p)) { _rowOffset += step; _dirty = true; }
                else if (_expanded && _editor == Editor.Create && Creation.Contains(p)) { _chosenOffset += step; _dirty = true; }
                else if (Dock.Contains(p)) { ScrollCards(step); _dirty = true; }
            }
        }
        if (_captured && _pressed is { Kind: Area.Card, Id: not null } card
            && (_sorting || PastDragThreshold(_press, p)))
            TrackFleetOrder(p, card.Id);
        if (_captured && _pressed is { Kind: Area.Row, Id: not null } origin
            && (_dragging || PastDragThreshold(_press, p)))
            TrackDrag(p, origin.Id, hit);
        if (_captured && leftUp)
        {
            _releaseFrame = Time.frameCount;
            if (_sorting)
            {
                var fleets = _controller.Fleets;
                if (_insertionSlot >= 0 && _insertionSlot <= fleets.Count)
                    _controller.Reorder(_pressed!.Id!, _insertionSlot < fleets.Count ? fleets[_insertionSlot].Id : null);
            }
            else if (_dragging)
            {
                if (hit?.Kind == Area.CreateFleet && _payload != null)
                {
                    if (_dropValid)
                    {
                        _checked.Clear();
                        _checked.AddRange(_payload);
                        OpenCreateEditor();
                    }
                    else _controller.Report(_hint);
                }
                else if (hit?.Kind == Area.Card && _payload != null)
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

    }

    private void ScrollCards(int step) => _cardOffset = Math.Clamp(_cardOffset + step, 0,
        Math.Max(0, _controller.Fleets.Count - VisibleCards));

    private void TrackFleetOrder(Vector2 p, string fleetId)
    {
        var fleets = _controller.Fleets;
        var fleet = fleets.FirstOrDefault(f => f.Id == fleetId);
        if (fleet == null) { CancelIntention(); return; }
        if (!_sorting) _nextEdgeScroll = Time.unscaledTime + .45f;
        _lastClick = null;
        _sorting = true;
        int slot = -1;
        int shown = Math.Min(VisibleCards, fleets.Count - _cardOffset);
        var lane = new Rect(CardStart - 3, 968, CardStride * shown, 84);
        if (lane.Contains(p))
        {
            int edge = p.x < lane.x + 20 ? -1 : p.x > lane.xMax - 20 ? 1 : 0;
            if (edge == 0) _nextEdgeScroll = Time.unscaledTime + .45f;
            else if (Time.unscaledTime >= _nextEdgeScroll)
            {
                ScrollCards(edge);
                _nextEdgeScroll = Time.unscaledTime + .35f;
                _dirty = true;
            }
            // 左半张牌对应其前方，右半张对应其后方；始终按实际可见卡组计算。
            slot = _cardOffset + Mathf.Clamp(Mathf.FloorToInt((p.x - lane.x) / CardStride + .5f), 0, shown);
        }
        if (_insertionSlot != slot) _dirty = true;
        _insertionSlot = slot;
        _surface!.MoveDragCard(p, fleet.Name, slot >= 0 ? "松手插入标线处" : "移至舰队卡之间排序", Officer);
    }

    private void StartLeftPress(Vector2 p, Hit? hit)
    {
        bool outside = !Inside(p);
        bool popupDismissed = false;
        if (_context != null && !_context.Bounds.Contains(p))
        {
            CloseContext();
            popupDismissed = true;
        }
        if (TypeMenuOpen && !TypeMenuContains(p))
        {
            CloseTypeMenu();
            popupDismissed = true;
        }
        if (HasManagementMenu && !ManagementBounds.Contains(p)
            && (EditingVessel || CurrentFleet == null || !ManageButton.Contains(p)))
        {
            popupDismissed |= EditingVessel;
            CloseVesselEditor();
        }
        if (outside)
        {
            if (_expanded && !popupDismissed) _outsidePress = p;
            // 普通地图点击继续交给原版。带全屏射线遮罩的弹层则消费本次关闭点击。
            if (!popupDismissed) return;
        }
        if (popupDismissed) hit = null;
        else if (_expanded && hit == null && !SearchField.Contains(p)
            && !(_editor == Editor.Create && Creation.Contains(p)))
            DeselectFleet();
        _captured = true;
        _pressed = hit;
        _press = p;
        if (hit?.Track is { } track) ScrollTo(track, p, begin: true);
    }

    private bool CanOpenItemMenu => _editor is Editor.None or Editor.Manage;

    private void StartRightPress(Vector2 p, Hit? hit)
    {
        if (!_captured && _context == null && !TypeMenuOpen && !Inside(p)) return;
        _rightCaptured = true;
        _rightOrigin = null;
        _rightPress = p;
        if (_captured) { CancelIntention(); return; }
        if (_context != null) { CloseContext(); return; }
        if (TypeMenuOpen) { CloseTypeMenu(); return; }
        if (CanOpenItemMenu && hit?.Kind == Area.Row)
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
        var target = hit?.Kind == Area.CreateFleet ? "+" : hit?.Kind == Area.Card ? hit.Id ?? "" : null;
        if (_dragRevision != _revision || _hoverTarget != target || _hint.Length == 0)
        {
            _dragRevision = _revision;
            _hoverTarget = target;
            _dropValid = false;
            if (target == null) _hint = "拖至舰队、未编组或 + · 空白处松手取消";
            else if (hit?.Kind == Area.CreateFleet)
            {
                var reason = _controller.CheckCreate(_payload!, _fleet);
                _dropValid = reason == null;
                _hint = reason ?? "松手打开建队清单";
            }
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
        _sorting = false;
        _insertionSlot = -1;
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
        if (hit.Id == null || !_controller.Catalog.Vessels.TryGetValue(hit.Id, out var ship)) return;
        if (!_checked.Contains(ship.Id)) SelectRow(ship.Id, false, false);
        _focus = ship.Id;
        if (_checked.Count == 1)
            items.Add(new ContextItem("重命名舰船…", () => BeginShipRename(ship)));
        if (_controller.OrderFor(ship.Id) != null)
            items.Add(new ContextItem("撤销该舰待令", () => _controller.CancelOrder(ship.Id)));
        // 单舰命令绑定右击的舰；批量命令只在右击已勾选成员时沿用这次勾选。
        var targets = _checked.ToArray();
        var fleet = CurrentFleet;
        if (fleet != null)
        {
            var role = fleet.IsSubmarine ? "指挥艇" : "旗舰";
            if (fleet.Flagship != ship.Id)
                items.Add(new ContextItem("设为" + role, () => _controller.SetFlagship(fleet.Id, ship.Id)));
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
        if (ship.InPort)
        {
            // 港内批量操作采用当前筛选结果和右键所在舰种，调编仍可沿用跨筛选选区。
            var portTargets = _filteredRows.Where(row => targets.Contains(row.Id) && row.InPort
                && row.IsSubmarine == ship.IsSubmarine).ToArray();
            var mothball = portTargets.Where(row => row.CanMothball).Select(row => row.Id).ToArray();
            var activate = portTargets.Where(row => row.CanActivate).Select(row => row.Id).ToArray();
            var scope = _fleet;
            bool multiple = targets.Length > 1;
            // 混合选区可同时封存有船员的舰和启用缺员舰；每个按钮给出各自的目标数。
            var enableItem = activate.Length == 0 ? null
                : new ContextItem(multiple ? $"启用（{activate.Length} 艘）" : "启用（补满船员）",
                    () => _controller.ActivateVessels(activate, scope));
            if (mothball.Length != 0)
                items.Add(new ContextItem(multiple ? $"封存（{mothball.Length} 艘）" : "封存（船员归零）",
                    () => _controller.MothballVessels(mothball, scope), Alongside: enableItem));
            else if (enableItem != null) items.Add(enableItem);
            var scrapLabel = multiple ? $"报废舰艇（{portTargets.Length} 艘）" : "报废舰艇";
            if (portTargets.Length != 0) items.Add(new ContextItem(scrapLabel, () =>
            {
                _scrapReview = new CampaignVessels.ScrapReview(portTargets.Select(row => row.Id).ToArray(),
                    portTargets.Select(row => row.Name).ToArray());
                _scrapOffset = 0;
                _editor = Editor.ScrapShip;
            }, true));
        }
        _editor = Editor.None;
        EndTextInput();
        float height = 40 + items.Count * 35;
        float width = items.Any(item => item.Alongside != null) ? 300 : 224;
        var rect = new Rect(Mathf.Clamp(at.x, 2, Width - width - 2), Mathf.Clamp(at.y, 2, Height - height - 2), width, height);
        _context = new ContextMenu(rect, ship.Name, _fleet, ship.Id, items);
        _lastClick = null;
        _dirty = true;
    }

    private void BeginShipRename(FleetVessel ship)
    {
        if (_checked.Count != 1 || _checked[0] != ship.Id) return;
        _editedShip = ship.Id;
        _editor = Editor.RenameShip;
        _surface!.Name.text = ship.Name;
        _dirty = true;
    }

    private void DrawContextMenu()
    {
        if (_context == null) return;
        var menu = _context;
        if (menu.FleetId != _fleet || !_controller.Catalog.Vessels.ContainsKey(menu.ShipId)
            || _controller.OwnerOf(menu.ShipId) != _fleet)
        {
            CloseContext();
            return;
        }
        var box = menu.Bounds;
        // 透明射线层阻止菜单外第一次点击激活下层的 TMP 输入框。手势层同样消费这一按键。
        var ui = _surface!;
        ui.Draw(new Rect(0, 0, Width, Height), Color.clear);
        ui.Frame(box);
        _hits.Add(new Hit(box, Area.Control, null, null));
        ui.Draw(new Rect(box.x+4, box.y+2, box.width-8, 32), Panel, menu.Title, 17);
        for (int i = 0; i < menu.Items.Count; i++)
        {
            var entry = menu.Items[i];
            var row = new Rect(box.x + 4, box.y + 36 + i * 35, box.width - 8, 32);
            if (entry.Alongside is { } other)
            {
                row.width = (row.width - 4) / 2;
                DrawContextButton(new Rect(row.xMax + 4, row.y, row.width, row.height), other);
            }
            DrawContextButton(row, entry);
        }
    }

    private void DrawContextButton(Rect rect, ContextItem entry) => Control(rect, entry.Text, () =>
    {
        CloseContext();
        entry.Execute();
    }, caution: entry.Caution);

    private void CloseContext()
    {
        if (_context == null) return;
        _context = null;
        _dirty = true;
    }
}
