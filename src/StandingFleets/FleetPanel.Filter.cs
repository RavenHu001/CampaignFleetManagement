using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.FleetPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    // 空串表示全部舰种。水面舰为跨舰种的原有筛选项，单列以免与其他 Mod 注册的舰种代码冲突。
    private bool _surfaceOnly, _typeMenuOpen;
    private string _selectedType = "";
    private string[] _typeOptions = Array.Empty<string>();
    private int _typePage;
    private Rect _typeButton, _typeMenu;
    private const int TypesPerPage = 8;

    private bool TypeMenuOpen => _typeMenuOpen;
    private bool TypeMenuContains(Vector2 p) => _typeMenuOpen && (_typeButton.Contains(p) || _typeMenu.Contains(p));

    private void CloseTypeMenu()
    {
        if (!_typeMenuOpen) return;
        _typeMenuOpen = false;
        _dirty = true;
    }

    private void ResetTypeFilter()
    {
        CloseTypeMenu();
        _selectedType = "";
        _surfaceOnly = false;
        _typePage = 0;
    }

    // 选项来自当前舰队/未编组池。新舰种沿用游戏显示的代码，名称表只给常见缩写补中文检索。
    private static string TypeName(string code) => code.ToUpperInvariant() switch
    {
        "BB" => "战列舰", "BC" => "战列巡洋舰", "CA" => "重巡洋舰", "CL" => "轻巡洋舰",
        "DD" => "驱逐舰", "TB" => "鱼雷艇", "SS" => "潜艇", _ => ""
    };

    private bool MatchesVessel(FleetVessel vessel)
    {
        if ((_surfaceOnly && vessel.IsSubmarine) || (_selectedType.Length > 0
            && !vessel.Type.Equals(_selectedType, StringComparison.OrdinalIgnoreCase))) return false;
        var query = _search.Trim();
        return query.Length == 0 || vessel.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || vessel.Design.Contains(query, StringComparison.OrdinalIgnoreCase)
            || vessel.Type.Equals(query, StringComparison.OrdinalIgnoreCase)
            || TypeName(vessel.Type).Contains(query, StringComparison.Ordinal);
    }

    private void DrawVesselTypeFilter(Rect button, IEnumerable<FleetVessel> source)
    {
        _typeButton = button;
        string label = _surfaceOnly ? "水面舰" : _selectedType.Length > 0 ? _selectedType : "舰种";
        Control(button, label, () =>
        {
            if (_typeMenuOpen) { CloseTypeMenu(); return; }
            if (_editor is Editor.Manage or Editor.Rename or Editor.Disband) _editor = Editor.None;
            _typeMenuOpen = true;
            _typePage = 0;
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
        int lastPage = Math.Max(0, (_typeOptions.Length - 1) / TypesPerPage);
        _typePage = Math.Clamp(_typePage, 0, lastPage);
        int start = _typePage * TypesPerPage;
        int count = Math.Min(TypesPerPage, _typeOptions.Length - start);
        float x = Roster.x + 6, y = _typeButton.yMax + 4;
        float w = Roster.width - 12, cell = (w - 18) / 2;
        _typeMenu = new Rect(x, y, w, 42 + 35 * ((count + 1) / 2) + (lastPage > 0 ? 35 : 0));
        // 游戏的 EventSystem 还会单独派发给 TMP 输入框或地图按钮。透明背景仅在选项
        // 打开期间拦截这次关闭菜单的点击，不能让下面的输入框同时取得焦点。
        _surface!.Draw(new Rect(0, 0, Width, Height), Color.clear);
        _surface.Draw(_typeMenu, Panel);
        // 弹层覆盖的行不能再接受点击。把背景登记在名册行之后、选项按钮之前。
        _hits.Add(new Hit(_typeMenu, Area.Control, null, null));
        Control(new Rect(x + 6, y + 5, cell, 30), "全部舰种", () => ApplyTypeFilter(""), !_surfaceOnly && _selectedType == "");
        Control(new Rect(x + 12 + cell, y + 5, cell, 30), "全部水面舰", () => ApplyTypeFilter("", true), _surfaceOnly);
        for (int i = 0; i < count; i++)
        {
            string code = _typeOptions[start + i];
            string label = (code + " " + TypeName(code)).TrimEnd();
            var rect = new Rect(x + 6 + (i % 2) * (cell + 6), y + 40 + (i / 2) * 35, cell, 30);
            Control(rect, label, () => ApplyTypeFilter(code), code == _selectedType);
        }
        if (_typePage > 0)
            Control(new Rect(x + 6, _typeMenu.yMax - 34, cell, 28), "上一页", () => { _typePage--; _dirty = true; });
        if (_typePage < lastPage)
            Control(new Rect(x + 12 + cell, _typeMenu.yMax - 34, cell, 28), "下一页", () => { _typePage++; _dirty = true; });
    }
}
