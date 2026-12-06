using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;
using static CampaignFleetManagement.PortPickerUi;

namespace CampaignFleetManagement;

/// <summary>在 WorldMap 上维护在建舰快照、筛选后的选区和待确认的完工港分配。</summary>
internal sealed partial class ConstructionPanel
{
    private readonly Mod _mod;
    private readonly List<GameObject> _markers = new();
    private readonly List<string> _selected = new();
    private readonly RosterVesselDetails _details = new();
    private MapPanelSurface? _surface;
    // _rows 是当前战役的完整快照，_filtered 是已排序的可选行。滚动只切换显示区间。
    private ConstructionVessel[] _rows = Array.Empty<ConstructionVessel>();
    private ConstructionVessel[] _filtered = Array.Empty<ConstructionVessel>();
    // 同回合也可能读档或切换玩家。待确认命令同时绑定战役实例、玩家和回合。
    private (IntPtr Campaign, IntPtr Player, long Turn) _context;
    private ConstructionPorts.Assignment? _order;
    private string? _portId, _anchor, _focus;
    private string _portName = "", _status = "", _search = "", _type = "", _composition = "";
    private FleetViewFilter _fleetFilter;
    private int _fleetFilterCount;
    private bool _open, _visible, _dirty, _typeMenu, _wasEditing;
    private int _buildFilter, _offset, _typeOffset;
    private int _escapeFrame = -1, _releaseFrame = -1;
    private float _nextRefresh;

    internal ConstructionPanel(Mod mod) => _mod = mod;

    internal void InvalidateTheme()
    {
        _surface?.RefreshTheme();
        MapPortMarkers.RefreshTheme(_markers);
        _dirty = true;
    }

    internal bool HasOrder => _order != null;
    internal bool Picking => HasOrder && _visible && CanUseMap();
    internal bool Renaming => _visible && _renameId != null && CanUseMap();
    internal bool EditingText => _visible && _surface is { Alive: true } ui
        && (ui.Search.isFocused || (_renameInput && _renameInput!.isFocused)) && CanUseMap();
    internal bool EscapeConsumed => _escapeFrame == Time.frameCount;
    internal bool HasEscapeInteraction => _visible && _open
        && (HasOrder || HasAction || EditingText || _wasEditing || _typeMenu || _sortMenuOpen || _portMenu.Open
            || _details.Bounds.HasValue || _press != null || _rightCaptured);
    internal bool OwnsPointer => _visible && CanUseMap() && (_press != null || _rightCaptured
        || _menu != null || _renameId != null || _sortMenuOpen || _portMenu.Open || _releaseFrame == Time.frameCount || Inside(Pointer()));

    private bool CanUseMap()
    {
        var manager = GameManager.Instance;
        var ui = G.ui;
        return manager && manager.CurrentState == GameManager.GameState.World && ui
            && !GameManager.IsLoading && !GameManager.IsLoadingScreenActive && ui.nextTurnCoroutine == null
            && !_mod.ProbeOnly && !_mod.Picker.IsPickingOnMap && _mod.StandingFleets?.PickingMovement != true
            && FleetPanelInput.SurfaceAvailable(manager, ui);
    }

    internal void Update()
    {
        if (!CanUseMap() || CampaignController.Instance is not { CampaignData: { } data } campaign
            || G.ui.GetPlayer() is not { } player || !Measure(G.ui, out var entry, out var panel))
        {
            Hide();
            return;
        }

        // 跨回合保留浏览状态并刷新舰况，跨存档或玩家切换时清掉查询、选区和临时 UI。
        var context = (Campaign: data.Pointer, Player: player.Pointer, Turn: campaign.CurrentDate.AsDate().Ticks);
        if (_context.Campaign != context.Campaign || _context.Player != context.Player) Reset();
        if (_context != context)
        {
            if (HasOrder) _status = "";
            CancelPicking();
            CloseActions();
            CloseSortMenu();
            ClosePortMenu();
            _nextRefresh = 0;
            _context = context;
        }
        var fleetFilter = _mod.StandingFleets?.ViewFilter ?? FleetViewFilter.All;
        if (_fleetFilter != fleetFilter)
        {
            // 在建舰共享舰队带的舰种模式，本面板仍保有自己的搜索、港口和建造状态筛选。
            // 舰种子条件与新模式互斥时才清除，然后按新的可见行整理勾选。
            _fleetFilter = fleetFilter;
            _typeMenu = false;
            CloseSortMenu();
            ClosePortMenu();
            if (_type == "*" && fleetFilter == FleetViewFilter.Submarine
                || _type.Length > 0 && _type != "*" && !_rows.Any(row => fleetFilter.Includes(row.Submarine)
                    && row.Type.Equals(_type, StringComparison.OrdinalIgnoreCase)))
                _type = "";
            ApplyFilters();
        }
        if (_surface is not { Alive: true })
        {
            _surface?.Dispose();
            CloseActions();
            _renameInput = null;
            _surface = new MapPanelSurface("CFM_ConstructionPanel", 161,
                Text("舰级 / 舰名 / 舰种 / 完工港", "Class / name / type / port"));
            _surface.Search.text = _search;
            _dirty = true;
        }
        if (!_visible)
        {
            _visible = true;
            _surface.SetVisible(true);
            _nextRefresh = 0;
            _dirty = true;
        }
        if (_entry != entry || _panel != panel)
        {
            _entry = entry;
            _panel = panel;
            _dirty = true;
        }

        // 同回合也可能有其他页签或 Mod 更新舰艇。名册打开时才低频枚举原版舰艇集合。
        if (_open && Time.unscaledTime >= _nextRefresh) Refresh(player);
        if (!HasOrder && _search != _surface.Search.text)
        {
            _search = _surface.Search.text;
            ApplyFilters();
        }
        if (DetailsBounds() != _details.Bounds || _details.UpdateHover(Pointer())) _dirty = true;
        if (_dirty) Render();
        if (Input.GetKeyDown(KeyCode.Escape)) FleetPanelInput.HandleEscape();
        _wasEditing = EditingText;
        HandlePointer();
        if (_dirty) Render();
    }

    private void Refresh(Player player)
    {
        var rows = ConstructionVessels.Read(player).OrderBy(row => row.Paused)
            .ThenBy(row => row.Months ?? int.MaxValue).ThenBy(row => row.Name, StringComparer.CurrentCulture)
            .ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
        _nextRefresh = Time.unscaledTime + 2f;
        _details.Invalidate();
        if (_open) _dirty = true;
        if (_rows.SequenceEqual(rows)) return;
        _rows = rows;
        ApplyFilters(resetScroll: false);
        if (_renameId != null && !_rows.Any(row => row.Id == _renameId))
        {
            CloseActions();
            _status = Text("舰艇已离开在建名册。", "The vessel left the construction roster.");
        }
        if (HasOrder && !_order!.Selected.All(_selected.Contains))
        {
            CancelPicking();
            _status = Text("选中的舰艇已变化，请重新选港。", "The selected vessels changed. Select a port again.");
        }
    }

    private void ApplyFilters(bool resetScroll = true)
    {
        var query = _search.Trim();
        var inMode = _rows.Where(row => _fleetFilter.Includes(row.Submarine));
        // 编成和页脚总数使用同一份名册范围，面板内的筛选只缩小可选行。
        var types = new CampaignVessels.TypeCounts();
        _fleetFilterCount = 0;
        foreach (var row in inMode)
        {
            _fleetFilterCount++;
            types.Add(row.Type);
        }
        _composition = types.Format(Text("未知", "Unknown"));
        var filtered = inMode.Where(row => (_type.Length == 0 || (_type == "*" ? !row.Submarine
                : row.Type.Equals(_type, StringComparison.OrdinalIgnoreCase)))
            && _portMenu.Matches(row.PortId != null, row.PortId)
            && (_buildFilter == 0 || (_buildFilter == 2) == row.Paused)
            && (query.Length == 0 || Matches(row.Name, query) || Matches(row.Design, query)
                || Matches(row.Type, query) || RosterPortFilter.NameMatches(row.PortName, query)
                || Matches(CampaignVessels.TypeName(row.Type), query)));
        _filtered = _rosterSort.Apply(filtered, SortValue, static row => row.Name, static row => row.Id).ToArray();
        // 多选可以跨滚动区间。滤掉或移除的舰艇退出选区，并释放 Shift 锚点和潜艇发起艇焦点。
        var visibleIds = _filtered.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        _selected.RemoveAll(id => !visibleIds.Contains(id));
        if (_anchor != null && !visibleIds.Contains(_anchor)) _anchor = null;
        if (_focus != null && !visibleIds.Contains(_focus)) _focus = null;
        if (_menu is { } menu && !menu.Selected.All(_selected.Contains)) CloseActions();
        if (resetScroll) _offset = 0;
        _dirty = true;
    }

    private static bool Matches(string? value, string query) => !string.IsNullOrEmpty(value)
        && CultureInfo.CurrentCulture.CompareInfo.IndexOf(value, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void SelectRow(string id, bool range, bool toggle)
    {
        if (HasOrder) return;
        var previous = _focus;
        _focus = RosterSelection.Select(_filtered, static row => row.Id, _selected, ref _anchor, id, range, toggle);
        if (_selected.Count == 1 && _focus != previous) _details.Touch();
        _status = "";
        _dirty = true;
    }

    private void ClickRow(string id)
    {
        if (HasOrder) return;
        bool range = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool toggle = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (range || toggle || !_selected.Contains(id)) SelectRow(id, range, toggle);
    }

    private void ClearVesselSelection()
    {
        _selected.Clear();
        _anchor = _focus = null;
        _status = "";
        _dirty = true;
    }

    private void Toggle()
    {
        _open = !_open;
        _status = "";
        _typeMenu = false;
        CloseSortMenu();
        ClosePortMenu();
        if (_open) _nextRefresh = 0;
        else
        {
            _surface?.Search.DeactivateInputField();
            CloseActions();
            CancelPicking();
        }
        _dirty = true;
    }

    private bool SameContext(CampaignController campaign, Player player) =>
        CanUseMap() && campaign.CampaignData?.Pointer == _context.Campaign && player.Pointer == _context.Player
        && campaign.CurrentDate.AsDate().Ticks == _context.Turn;

    private void BeginPicking()
    {
        if (!_open || HasOrder || HasAction || CampaignController.Instance is not { } campaign || G.ui?.GetPlayer() is not { } player
            || !SameContext(campaign, player))
            return;
        // 选港可跨多帧。请求只保留舰艇 GUID 与港口 ID，确认时再查原生对象。
        var assignment = ConstructionPorts.Prepare(campaign, player, _selected, _focus, out _status);
        if (assignment != null)
        {
            if (assignment.CandidateIds.Count == 0)
                _status = Text("没有符合原版规则的候选港。", "No port is eligible for this selection.");
            else if (!MapPortMarkers.Show(assignment.CandidateIds, _markers))
            {
                MapPortMarkers.Clear(_markers);
                _status = Text("地图上暂无可点击的候选港旗。", "No eligible port flag is currently clickable.");
            }
            else
            {
                _surface!.Search.DeactivateInputField();
                _typeMenu = false;
                CloseSortMenu();
                _order = assignment;
                _status = Text("点击高亮港旗预览完工港。", "Click a highlighted flag to preview the port.");
                _mod.StandingFleets?.HideIfMapBlocked();
            }
        }
        _dirty = true;
    }

    internal void PickPort(string? id)
    {
        if (!Picking || _order == null) return;
        if (id == null || !_order.CandidateIds.Contains(id) ||
            !CampaignMap.PortsDb.PortById.TryGetValue(id, out var port) || !port)
        {
            _portId = null;
            _portName = "";
            _status = Text("请选择高亮的候选港。", "Choose a highlighted port.");
        }
        else
        {
            // 旗标回调只预览，容量和归属在确认时按当前原版数据复核。
            _portId = id;
            _portName = port.Name;
            float used = CampaignController.Instance.GetPortVesselsWeight(port);
            float capacity = port.GetPortCapacity();
            _status = used > capacity
                ? Text($"{port.Name} · 已超载 {used:N0} / {capacity:N0} 吨",
                    $"{port.Name} · over capacity {used:N0} / {capacity:N0} t")
                : Text($"{port.Name} · {used:N0} / {capacity:N0} 吨", $"{port.Name} · {used:N0} / {capacity:N0} t");
        }
        _dirty = true;
    }

    private void Confirm()
    {
        if (!Picking || _order is not { } order || _portId is not { } portId
            || CampaignController.Instance is not { } campaign || G.ui.GetPlayer() is not { } player
            || !SameContext(campaign, player))
            return;
        var name = _portName;
        // 原生写入可能同步触发 UI。先撤销本次请求与高亮，重复事件就无法再次提交。
        CancelPicking();
        int? applied = ConstructionPorts.Confirm(campaign, player, order, portId, out var reason, out var failure);
        _status = applied switch
        {
            null => reason,
            int count when count != order.Batch.Length => Text($"已分配 {count}/{order.Batch.Length} 艘 · {name}",
                $"Assigned {count}/{order.Batch.Length} vessels · {name}"),
            int count => Text($"已分配 {count} 艘 · {name}", $"Assigned {count} vessels · {name}")
        };
        if (failure != null) _mod.LoggerInstance.Warning($"Construction port assignment: {failure}");
        _nextRefresh = 0;
        Refresh(player);
    }

    internal void CancelPicking()
    {
        _order = null;
        ClearPortPreview();
        MapPortMarkers.Clear(_markers);
    }

    private void ClearPortPreview()
    {
        _portId = null;
        _portName = "";
        _dirty = true;
    }

    private void CancelFromPanel()
    {
        CancelPicking();
        _status = Text("已取消选港。", "Port selection cancelled.");
    }

    internal bool ConsumeEscape()
    {
        // Mod 更新、原版地图键盘和暂停入口可能在同一帧读取 Esc。取消只执行一次，
        // 后续调用继续报告已消费，避免游戏再清空航线或弹出暂停菜单。
        if (EscapeConsumed) return true;
        if (!_visible || !_open || !CanUseMap()) return false;
        _escapeFrame = Time.frameCount;
        if (HasOrder) CancelFromPanel();
        else if (HasAction) CloseActions();
        else if (_typeMenu) _typeMenu = false;
        else if (_sortMenuOpen) CloseSortMenu();
        else if (_portMenu.Open) ClosePortMenu();
        else if (EditingText || _wasEditing) _surface!.Search.DeactivateInputField();
        else if (_details.Bounds.HasValue) _details.Disable();
        else if (_press == null && !_rightCaptured) Toggle();
        _press = null;
        _rightPress = null;
        _rightCaptured = false;
        _dirty = true;
        return true;
    }

    internal void HideIfMapBlocked()
    {
        if (_visible && !CanUseMap()) Hide();
    }

    internal void Hide()
    {
        // 暂时切页或打开模态窗时保留浏览状态，立即释放选港、射线检测和 TMP 输入焦点。
        if (!_visible && !HasOrder && !HasAction && _markers.Count == 0) return;
        if (HasOrder) _status = "";
        CancelPicking();
        CloseActions();
        CloseSortMenu();
        ClosePortMenu();
        _details.BeginDraw();
        _visible = _wasEditing = _typeMenu = _rightCaptured = false;
        _press = null;
        _rightPress = null;
        if (_surface is { Alive: true } ui)
        {
            ui.Search.DeactivateInputField();
            ui.SetVisible(false);
        }
    }

    internal void Reset()
    {
        // 卸载钩子也会调用这里。同槽重读即使复用原生地址，也从空选区开始。
        Hide();
        _surface?.Dispose();
        _surface = null;
        _renameInput = null;
        _open = false;
        _rosterSort = default;
        _details.Disable();
        _details.Invalidate();
        _context = default;
        _offset = _typeOffset = _buildFilter = 0;
        _portMenu.Reset();
        _escapeFrame = _releaseFrame = -1;
        _rows = _filtered = Array.Empty<ConstructionVessel>();
        _fleetFilter = FleetViewFilter.All;
        _fleetFilterCount = 0;
        _selected.Clear();
        _focus = _anchor = null;
        _type = _search = _status = _composition = "";
    }
}
