using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.PortPickerUi;

namespace CampaignFleetManagement;

internal sealed partial class ConstructionPanel
{
    private readonly RosterPortFilter _portMenu = new();

    private static string[] PortStatuses() => new[]
    {
        Text("全部", "All"), Text("已分配", "Assigned"), Text("未分配", "Unassigned")
    };

    private void ClosePortMenu()
    {
        if (_portMenu.Close()) _dirty = true;
    }

    private void DrawPortFilter(Rect bounds)
    {
        Button("ports", bounds, _portMenu.Label(PortStatuses()), () =>
        {
            if (_portMenu.Open) { ClosePortMenu(); return; }
            _surface!.Search.DeactivateInputField();
            CloseTypeMenu();
            CloseSortMenu();
            _portMenu.Show();
            _dirty = true;
        }, _portMenu.Active, !HasOrder && !HasAction);
    }

    private void DrawPortOptions(Rect bounds)
    {
        if (!_portMenu.Open) return;
        var ports = _rows.Where(row => _fleetFilter.Includes(row.Submarine) && !string.IsNullOrEmpty(row.PortId))
            .Select(row => new RosterPort(row.PortId!, row.PortName));
        var scroll = _portMenu.Draw(_surface!, _panel, bounds, ports, PortStatuses(), ApplyPortFilter,
            menu => _hits.Add(new Hit("port-menu", menu, null)),
            (id, cell, label, click, active) => Button(id, cell, label, click, active));
        if (scroll != null)
            DrawScroll(scroll, offset => { if (_portMenu.SetOffset(offset)) _dirty = true; });
    }

    private void ApplyPortFilter()
    {
        ClosePortMenu();
        ApplyFilters();
    }
}
