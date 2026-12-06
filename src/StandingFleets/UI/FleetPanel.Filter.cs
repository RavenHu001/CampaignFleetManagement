using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    // 空串表示全部舰种。水面舰为跨舰种的原有筛选项，单列以免与其他 Mod 注册的舰种代码冲突。
    private bool _surfaceOnly, _typeMenuOpen;
    private string _selectedType = "";
    private string[] _typeOptions = Array.Empty<string>();
    private int _typeOffset;
    private Rect _typeButton, _typeMenu;
    private const int VisibleTypeRows = 4;
    internal FleetViewFilter ViewFilter { get; private set; }
    private StandingFleet[] _typedFleets = Array.Empty<StandingFleet>();
    private int _typedRevision = -1;

    private IReadOnlyList<StandingFleet> VisibleFleets
    {
        get
        {
            if (ViewFilter == FleetViewFilter.All) return _controller.Fleets;
            if (_typedRevision != _controller.Revision)
            {
                _typedFleets = _controller.Fleets.Where(fleet => ViewFilter.Includes(fleet.IsSubmarine)).ToArray();
                _typedRevision = _controller.Revision;
            }
            return _typedFleets;
        }
    }

    private void SetViewFilter(FleetViewFilter filter)
    {
        if (ViewFilter == filter) return;
        ViewFilter = filter;
        // 舰种筛选同时影响舰队卡和未编组汇总。即使控制器版本未变，也要重算两处缓存。
        _typedRevision = _summaryRevision = -1;
        CloseContext();
        CloseFleetManagement();
        CloseTypeMenu();
        CloseSortMenu();
        ClosePortMenu();
        if (EditingVessel) CloseVesselEditor();
        _rosterView = null;
        _rowOffset = _chosenOffset = 0;
        _cardOffset = 0;

        if (CurrentFleet is { } fleet && !filter.Includes(fleet.IsSubmarine)) DeselectFleet();
        else
        {
            // 和名册自己的搜索、排序不同，舰种模式切换会清理隐藏的勾选及 Shift 锚点。
            // 先清理再复核命令，避免确认旧的一组舰艇。
            var vessels = _controller.Catalog.Vessels;
            _checked.RemoveAll(id => !MatchesVisibleType(id));
            if (_focus != null && !MatchesVisibleType(_focus)) _focus = null;
            if (_anchor != null && !MatchesVisibleType(_anchor)) _anchor = null;
            if (filter == FleetViewFilter.Submarine) _surfaceOnly = false;
            if (_selectedType.Length > 0 && !vessels.Values.Any(ship => filter.Includes(ship.IsSubmarine)
                && ship.Type.Equals(_selectedType, StringComparison.OrdinalIgnoreCase)))
                _selectedType = "";
            ValidateOpenCommand();
            RevealCard(_fleet);

            bool MatchesVisibleType(string id) => vessels.TryGetValue(id, out var ship) && filter.Includes(ship.IsSubmarine);
        }
        _dirty = true;
    }

    private readonly RosterPortFilter _portMenu = new();
    private static readonly string[] PortStatuses = { "全部", "在港", "不在港" };

    private void ClosePortMenu()
    {
        if (_portMenu.Close()) _dirty = true;
    }

    private bool TypeMenuOpen => _typeMenuOpen;
    private bool TypeMenuContains(Vector2 p) => _typeMenuOpen && (_typeButton.Contains(p) || _typeMenu.Contains(p));

    private void CloseTypeMenu()
    {
        if (!_typeMenuOpen) return;
        _typeMenuOpen = false;
        _dirty = true;
    }

    private void ResetVesselFilters()
    {
        CloseTypeMenu();
        _selectedType = "";
        _surfaceOnly = false;
        _typeOffset = 0;
        _portMenu.Reset();
    }

    private bool MatchesVessel(FleetVessel vessel)
    {
        if (!_portMenu.Matches(vessel.InPort, vessel.SortData.Port?.Id)) return false;
        if (!ViewFilter.Includes(vessel.IsSubmarine) || (_surfaceOnly && vessel.IsSubmarine) || (_selectedType.Length > 0
            && !vessel.Type.Equals(_selectedType, StringComparison.OrdinalIgnoreCase))) return false;
        var query = _search.Trim();
        return query.Length == 0 || vessel.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || vessel.Design.Contains(query, StringComparison.OrdinalIgnoreCase)
            || vessel.Type.Equals(query, StringComparison.OrdinalIgnoreCase)
            || RosterPortFilter.NameMatches(vessel.SortData.Port?.Name, query)
            || CampaignVessels.TypeName(vessel.Type).Contains(query, StringComparison.Ordinal);
    }

    private void DrawPortFilter(Rect button)
    {
        Control(button, _portMenu.Label(PortStatuses), () =>
        {
            if (_portMenu.Open) { ClosePortMenu(); return; }
            EndTextInput();
            CloseTypeMenu();
            CloseSortMenu();
            _portMenu.Show();
            _dirty = true;
        }, active: _portMenu.Active,
            enabled: !EditingVessel && _fleetManagement == null, id: "port-filter");
    }

    private void DrawPortOptions(IEnumerable<FleetVessel> source)
    {
        if (!_portMenu.Open) return;
        var ports = source.Where(ship => ViewFilter.Includes(ship.IsSubmarine) && ship.SortData.Port.HasValue)
            .Select(ship => ship.SortData.Port!.Value);
        var scroll = _portMenu.Draw(_surface!, Roster, PortFilterButton, ports, PortStatuses, ApplyPortFilter,
            bounds => _hits.Add(new Hit(bounds, Area.Control, "port-menu", null)),
            (id, bounds, label, click, active) => Control(bounds, label, click, active, id: id));
        if (scroll != null)
            DrawScrollbar(scroll, offset => { if (_portMenu.SetOffset(offset)) _dirty = true; });
    }

    private void ApplyPortFilter()
    {
        _rowOffset = 0;
        ClosePortMenu();
    }

    private void DrawVesselTypeFilter(Rect button, IEnumerable<FleetVessel> source)
    {
        _typeButton = button;
        string label = _surfaceOnly ? "水面舰" : _selectedType.Length > 0 ? _selectedType : "舰种";
        Control(button, label, () =>
        {
            if (_typeMenuOpen) { CloseTypeMenu(); return; }
            _typeMenuOpen = true;
            _typeOffset = 0;
            _dirty = true;
        }, active: _typeMenuOpen || _surfaceOnly || _selectedType.Length > 0);
        if (!_typeMenuOpen) return;
        _typeOptions = source.Select(vessel => vessel.Type)
            .Where(code => !string.IsNullOrWhiteSpace(code)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(code => code, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void ApplyTypeFilter(string code, bool surfaceOnly = false)
    {
        _selectedType = code;
        _surfaceOnly = surfaceOnly;
        _rowOffset = 0;
        // 勾选和舰名查询在切换舰种时保留，允许从不同舰种分批选船建队。
        CloseTypeMenu();
        _dirty = true;
    }

    private void DrawVesselTypeOptions()
    {
        if (!_expanded || !_typeMenuOpen) return;
        int totalRows = (_typeOptions.Length + 1) / 2;
        _typeOffset = Math.Clamp(_typeOffset, 0, Math.Max(0, totalRows - VisibleTypeRows));
        int start = _typeOffset * 2;
        int count = Math.Min(VisibleTypeRows * 2, _typeOptions.Length - start);
        float x = Roster.x + 6, y = _typeButton.yMax + 4;
        float w = Roster.width - 12, cell = (w - 18 - (totalRows > VisibleTypeRows ? 15 : 0)) / 2;
        _typeMenu = new Rect(x, y, w, 42 + 35 * ((count + 1) / 2));
        // 游戏的 EventSystem 还会单独派发给 TMP 输入框或地图按钮。透明背景仅在选项
        // 打开期间拦截这次关闭菜单的点击，不能让下面的输入框同时取得焦点。
        _surface!.Draw(new Rect(0, 0, Width, Height), Color.clear);
        _surface.Frame(_typeMenu, "panel.menu");
        // 弹层覆盖的行不能再接受点击。把背景登记在名册行之后、选项按钮之前。
        _hits.Add(new Hit(_typeMenu, Area.Control, null, null));
        bool all = ViewFilter == FleetViewFilter.All;
        Control(new Rect(x + 6, y + 5, all ? cell : w - 12, 30), all ? "全部舰种" : $"全部{ViewFilter.Label()}舰种",
            () => ApplyTypeFilter(""), !_surfaceOnly && _selectedType == "");
        if (all) Control(new Rect(x + 12 + cell, y + 5, cell, 30), "全部水面舰", () => ApplyTypeFilter("", true), _surfaceOnly);
        for (int i = 0; i < count; i++)
        {
            string code = _typeOptions[start + i];
            string label = (code + " " + CampaignVessels.TypeName(code)).TrimEnd();
            var rect = new Rect(x + 6 + (i % 2) * (cell + 6), y + 40 + (i / 2) * 35, cell, 30);
            Control(rect, label, () => ApplyTypeFilter(code), code == _selectedType);
        }
        DrawScrollbar(new Rect(_typeMenu.xMax - 15, y + 40, 13, VisibleTypeRows * 35 - 5),
            totalRows, VisibleTypeRows, _typeOffset, offset => _typeOffset = offset);
    }
}
