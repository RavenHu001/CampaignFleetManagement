using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CampaignFleetManagement;

/// <summary>只控制原版舰船行的可见范围。行实例、内容更新和选择仍由游戏管理。</summary>
internal sealed class FleetViewport
{
    // 滚动边缘预留两行。视口完全容纳列表时仍按原版激活所有行。
    private const int BufferRows = 2;
    private readonly Mod _mod;
    private View? _view;
    private CampaignFleetWindow? _unsupported;

    internal FleetViewport(Mod mod) => _mod = mod;

    private static CampaignFleetWindow? CurrentFleet()
    {
        var manager = GameManager.Instance;
        return manager && manager.CurrentState == GameManager.GameState.World
            && manager.CurrentStateUI == GameManager.UIState.WorldFleet
            && !GameManager.IsLoading && !GameManager.IsLoadingScreenActive
            ? G.ui?.FleetWindow : null;
    }

    internal void BeforeShow(CampaignFleetWindow fleet)
    {
        if (_mod.ProbeOnly || CurrentFleet() != fleet)
            return;

        // 父节点仍关闭。屏幕外的行此时停用，可省掉原版 Show 激活整棵层级时的开销。
        _unsupported = null;
        Synchronize(fleet);
    }

    internal void RowsChanged(CampaignFleetWindow fleet)
    {
        // 原版可在一帧内先刷新多行再排序。先标脏，等滚动通知或 LateUpdate 统一读取最终顺序。
        if (_view?.Fleet == fleet)
            _view.MarkRowsChanged();
    }

    internal void Release(CampaignFleetWindow fleet)
    {
        if (_view?.Fleet == fleet)
            Reset();
        if (_unsupported == fleet)
            _unsupported = null;
    }

    internal void Update()
    {
        var fleet = _mod.ProbeOnly ? null : CurrentFleet();
        if (fleet == null || !fleet || !fleet.IsActive)
        {
            // 页签点击会先改状态，下次原版界面刷新才隐藏列表。等 Hide 或设计页隐藏列表后再恢复屏幕外行。
            if (!_mod.ProbeOnly && _view?.Fleet is { } closing && closing && closing == G.ui?.FleetWindow
                && GameManager.Instance?.CurrentState == GameManager.GameState.World
                && !GameManager.IsLoading && !GameManager.IsLoadingScreenActive
                && closing.FleetScroll && closing.FleetScroll.activeInHierarchy)
                return;

            Reset();
            _unsupported = null;
            return;
        }

        // 设计页复用同一个原版窗口。返回舰队页时窗口可能已激活，因而不会再调用 Show。
        if (_unsupported != fleet)
            Synchronize(fleet);
    }

    private void Scrolled(CampaignFleetWindow fleet)
    {
        if (!_mod.ProbeOnly && _view?.Fleet == fleet && CurrentFleet() == fleet)
            Synchronize(fleet);
    }

    private void Synchronize(CampaignFleetWindow fleet)
    {
        try
        {
            if (_view?.Fleet != fleet)
            {
                Reset();
                _view = View.TryCreate(this, fleet);
            }
            if (_view == null || !_view.Synchronize())
                DisableFor(fleet);
        }
        catch (Exception error)
        {
            DisableFor(fleet);
            _mod.LoggerInstance.Warning($"Fleet viewport reverted to the original layout: {error}");
        }
    }

    private void DisableFor(CampaignFleetWindow fleet)
    {
        // 当前布局不满足等高行条件或已被别的 Mod 接管时，清掉本 Mod 的状态。下一次 Show 再探测。
        Reset();
        _unsupported = fleet;
    }

    internal void Reset()
    {
        var view = _view;
        _view = null;
        view?.Restore();
    }

    // 回退切页可能让发起选港的行滚出视口。同步调用原版按钮期间借用这一行，提交前后保持显示范围。
    internal bool WakeForPortAction(CampaignFleetWindow fleet, FleetWindow_ShipElementUI? row) =>
        row != null && row && _view?.Fleet == fleet && _view.WakeRow(row.gameObject);

    internal void EndPortAction(CampaignFleetWindow fleet, FleetWindow_ShipElementUI row)
    {
        if (row && _view?.Fleet == fleet)
            _view.SleepRow(row.gameObject);
    }

    private sealed class View
    {
        internal CampaignFleetWindow Fleet { get; }
        private readonly ScrollRect _scroll;
        private readonly RectTransform _content;
        private readonly RectTransform _viewport;
        private readonly VerticalLayoutGroup _layout;
        private readonly ContentSizeFitter _fitter;
        private readonly RectOffset _originalPadding;
        private readonly UnityAction<Vector2> _onScroll;
        // _rows 保存原版兄弟顺序。_hidden 只记录由本视口停用的对象，恢复时不会启用原版自己隐藏的行。
        private readonly List<GameObject> _rows = new();
        private readonly HashSet<GameObject> _hidden = new();
        private RectOffset _padding;
        private int _childCount = -1;
        private int _rowStride;
        private float _spacing;
        private int _first;
        private int _end;
        private bool _dirty = true;
        // 改行状态或布局时 Unity 可能同步发出滚动通知。期间沿用正在应用的范围。
        private bool _applying;

        private View(FleetViewport owner, CampaignFleetWindow fleet, ScrollRect scroll, RectTransform content,
            RectTransform viewport, VerticalLayoutGroup layout, ContentSizeFitter fitter)
        {
            Fleet = fleet;
            _scroll = scroll;
            _content = content;
            _viewport = viewport;
            _layout = layout;
            _fitter = fitter;
            _padding = _originalPadding = layout.padding;
            _onScroll = (UnityAction<Vector2>)(Action<Vector2>)(_ => owner.Scrolled(fleet));
            _scroll.onValueChanged.AddListener(_onScroll);
        }

        internal static View? TryCreate(FleetViewport owner, CampaignFleetWindow fleet)
        {
            // 原版舰队页的滚动内容是舰船行的直接父节点，设计页有自己的 ScrollRect。
            // 只有纵向布局和首选高度适配器配合时，替换首尾 padding 才能代表离屏行。
            var scrollObject = fleet.FleetScroll;
            var scroll = scrollObject ? scrollObject.GetComponentInChildren<ScrollRect>(true) : null;
            var content = scroll && scroll!.vertical ? scroll.content : null;
            if (!content || content != fleet.FleetRoot || !scroll!.viewport)
                return null;

            var layout = content!.GetComponent<VerticalLayoutGroup>();
            var fitter = content.GetComponent<ContentSizeFitter>();
            return layout && fitter && layout.padding != null
                ? new View(owner, fleet, scroll, content, scroll.viewport, layout, fitter)
                : null;
        }

        internal void MarkRowsChanged() => _dirty = true;

        internal bool Synchronize()
        {
            if (_applying)
                return true;
            if (!Fleet || !_scroll || !_content || !_viewport || !_layout || !_fitter
                || !_layout.enabled || !_fitter.enabled || _scroll.content != _content || _scroll.viewport != _viewport
                || !_scroll.vertical || _fitter.verticalFit != ContentSizeFitter.FitMode.PreferredSize
                || _layout.padding.Pointer != _padding.Pointer)
                return false;

            var count = _content.childCount;
            // 同一批行滚动时只计算索引区间。刷新、原版排序、增删子节点或行距变化才重读行顺序。
            var rebuild = _dirty || _childCount != count || _spacing != _layout.spacing;
            if (rebuild && !ReadRows(count))
                return false;
            if (_rows.Count == 0)
            {
                if (_padding.Pointer != _originalPadding.Pointer)
                    _layout.padding = _padding = _originalPadding;
                _first = _end = 0;
                return true;
            }

            // 将视口边缘换算到内容坐标。拖动超过边界时将位置夹在有效滚动范围内。
            var viewRect = _viewport.rect;
            var top = _content.InverseTransformPoint(_viewport.TransformPoint(new Vector3(0, viewRect.yMax, 0))).y;
            var bottom = _content.InverseTransformPoint(_viewport.TransformPoint(new Vector3(0, viewRect.yMin, 0))).y;
            var height = top - bottom;
            if (height <= 0 || !float.IsFinite(height))
                return false;
            // 完整列表的高度独立于 Unity 当帧测出的内容高度。末行之后不应计入一段行距。
            var fullHeight = _originalPadding.top + _originalPadding.bottom + _rows.Count * _rowStride - _spacing;
            var offset = Mathf.Clamp(_content.rect.yMax - top, 0, Mathf.Max(0, fullHeight - height));
            var first = Mathf.Clamp(Mathf.FloorToInt((offset - _originalPadding.top) / _rowStride) - BufferRows, 0, _rows.Count - 1);
            var end = Mathf.Clamp(Mathf.CeilToInt((offset + height - _originalPadding.top) / _rowStride) + BufferRows,
                first + 1, _rows.Count);
            if (!rebuild && first == _first && end == _end)
                return true;

            _applying = true;
            try
            {
                if (rebuild)
                {
                    for (var i = 0; i < _rows.Count; i++)
                        SetVisible(_rows[i], i >= first && i < end);
                }
                else
                {
                    // 滚动时只更新旧区间离开和新区间进入的行。两个区间重叠的行保持当前激活状态。
                    for (var i = _first; i < _end; i++)
                        if (i < first || i >= end)
                            SetVisible(_rows[i], false);
                    for (var i = first; i < end; i++)
                        if (i < _first || i >= _end)
                            SetVisible(_rows[i], true);
                }

                // Unity 的纵向布局跳过未激活行。留白补回各端缺失的行高与间距，维持原版滚动范围。
                var padTop = _originalPadding.top + first * _rowStride;
                var padBottom = _originalPadding.bottom + (_rows.Count - end) * _rowStride;
                if (_padding.top != padTop || _padding.bottom != padBottom)
                {
                    _padding = first == 0 && end == _rows.Count ? _originalPadding
                        : new RectOffset { left = _originalPadding.left, right = _originalPadding.right, top = padTop, bottom = padBottom };
                    _layout.padding = _padding;
                }
                _first = first;
                _end = end;
                return true;
            }
            finally { _applying = false; }
        }

        private bool ReadRows(int count)
        {
            _rows.Clear();
            var nativeRows = new HashSet<GameObject>();
            var iterator = Fleet.fleetUiByShip.GetEnumerator();
            while (iterator.MoveNext())
            {
                var row = iterator.Current.Value;
                if (!row)
                    continue;
                var item = row.gameObject;
                if (item.activeSelf || _hidden.Contains(item))
                    nativeRows.Add(item);
            }

            // 以 Transform 的兄弟顺序为准。原版排序可移动整批行，包括当前停用的行。
            _spacing = _layout.spacing;
            _rowStride = 0;
            for (var i = 0; i < count; i++)
            {
                var child = _content.GetChild(i);
                var item = child.gameObject;
                if (!nativeRows.Remove(item))
                {
                    if (item.activeSelf)
                        return false;
                    continue;
                }
                var rect = child.TryCast<RectTransform>();
                var stride = rect == null ? 0 : rect.rect.height + _spacing;
                var rounded = Mathf.RoundToInt(stride);
                if (rounded <= 0 || Mathf.Abs(stride - rounded) > 0.05f
                    || (_rowStride != 0 && rounded != _rowStride))
                    return false;
                _rowStride = rounded;
                _rows.Add(item);
            }
            if (nativeRows.Count != 0)
                return false;

            _hidden.RemoveWhere(item => !item);
            _childCount = count;
            _dirty = false;
            return true;
        }

        private void SetVisible(GameObject item, bool visible)
        {
            if (visible)
            {
                if (_hidden.Remove(item))
                    item.SetActive(true);
            }
            else if (item.activeSelf)
            {
                _hidden.Add(item);
                item.SetActive(false);
            }
        }

        internal bool WakeRow(GameObject row)
        {
            if (!_hidden.Contains(row) || row.activeSelf)
                return false;
            row.SetActive(true);
            return true;
        }

        internal void SleepRow(GameObject row)
        {
            if (_hidden.Contains(row))
                row.SetActive(false);
        }

        internal void Restore()
        {
            if (_scroll)
                _scroll.onValueChanged.RemoveListener(_onScroll);
            if (_layout && _layout.padding.Pointer == _padding.Pointer && _padding.Pointer != _originalPadding.Pointer)
                _layout.padding = _originalPadding;
            foreach (var row in _hidden)
                if (row)
                    row.SetActive(true);
            _hidden.Clear();
        }
    }
}
