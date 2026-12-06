using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private static readonly RosterSortKey[] FleetSortOptions =
    {
        RosterSortKey.Name, RosterSortKey.Class, RosterSortKey.Type, RosterSortKey.Tonnage,
        RosterSortKey.Port, RosterSortKey.Area, RosterSortKey.Status, RosterSortKey.Role,
        RosterSortKey.Damage, RosterSortKey.Fuel, RosterSortKey.Ammo, RosterSortKey.Crew,
        RosterSortKey.HullStrength, RosterSortKey.Stealth, RosterSortKey.Attack
    };
    private static Rect SortButton => new(ManageButton.x - 126, ManageButton.y, 120, ManageButton.height);
    private RosterSort _rosterSort;
    private bool _sortMenuOpen;
    private Rect _sortMenuBounds;
    private (int Revision, string? Fleet, string Search, bool SurfaceOnly, string Type,
        (RosterPortFilter.Scope Status, string? PortId) Port, RosterSort Sort)? _rosterView;

    private bool SupportsSort(RosterSortKey key, StandingFleet? fleet) => key switch
    {
        RosterSortKey.Ammo => fleet != null ? !fleet.IsSubmarine : _unassigned.Any(v => !v.IsSubmarine),
        RosterSortKey.HullStrength or RosterSortKey.Stealth or RosterSortKey.Attack =>
            fleet != null ? fleet.IsSubmarine : _unassigned.Any(v => v.IsSubmarine),
        _ => true
    };

    private RosterSort EffectiveSort(StandingFleet? fleet) => SupportsSort(_rosterSort.Key, fleet) ? _rosterSort : default;

    private List<FleetVessel> SortedRoster(IEnumerable<FleetVessel> source, RosterSort sort)
    {
        var view = (_controller.Revision, _fleet, _search, _surfaceOnly, _selectedType, _portMenu.Key, sort);
        if (_rosterView != view)
        {
            _filteredRows = sort.Apply(source.Where(MatchesVessel), SortValue, static row => row.Name, static row => row.Id).ToList();
            _rosterView = view;
        }
        return _filteredRows;
    }

    private static IComparable? SortValue(FleetVessel vessel, RosterSortKey key) => key switch
    {
        RosterSortKey.Name => RosterSort.KnownText(vessel.Name),
        RosterSortKey.Class => RosterSort.KnownText(vessel.Design),
        RosterSortKey.Type => RosterSort.KnownText(vessel.Type),
        RosterSortKey.Tonnage => vessel.ActualTonnage,
        RosterSortKey.Port => RosterSort.KnownText(vessel.SortData.Port?.Name),
        RosterSortKey.Area => RosterSort.KnownText(vessel.SortData.Area),
        RosterSortKey.Status => (int)vessel.SortData.Status,
        RosterSortKey.Role => vessel.CurrentRole is { } role ? (role.Submarine, role.Index) : null,
        RosterSortKey.Damage => vessel.SortData.Damage,
        RosterSortKey.Ammo => vessel.SortData.Ammo,
        RosterSortKey.Fuel => vessel.SortData.Fuel,
        RosterSortKey.Crew => vessel.SortData.Crew,
        RosterSortKey.HullStrength => vessel.SortData.Submarine.HullStrength,
        RosterSortKey.Stealth => vessel.SortData.Submarine.Stealth,
        RosterSortKey.Attack => vessel.SortData.Submarine.Attack,
        _ => null
    };

    private bool SortMenuContains(Vector2 pointer) => _sortMenuOpen && (SortButton.Contains(pointer) || _sortMenuBounds.Contains(pointer));

    private void ToggleSortMenu()
    {
        if (_sortMenuOpen) { CloseSortMenu(); return; }
        EndTextInput();
        _sortMenuOpen = true;
        _dirty = true;
    }

    private void CloseSortMenu()
    {
        if (!_sortMenuOpen) return;
        _sortMenuOpen = false;
        _dirty = true;
    }

    private void ApplyRosterSort(RosterSort sort)
    {
        _rosterSort = sort;
        _rowOffset = 0;
        CloseSortMenu();
        _dirty = true;
    }

    private void DrawRosterSortMenu(StandingFleet? fleet)
    {
        if (!_sortMenuOpen) return;
        var options = FleetSortOptions.Where(key => SupportsSort(key, fleet)).ToArray();
        _sortMenuBounds = RosterSort.MenuBounds(SortButton, Roster, options.Length);
        _surface!.Draw(new Rect(0, 0, Width, Height), Color.clear);
        _surface.Frame(_sortMenuBounds, "panel.menu");
        _hits.Add(new Hit(_sortMenuBounds, Area.Control, "sort-menu", null));
        EffectiveSort(fleet).DrawMenu(_sortMenuBounds, options, ApplyRosterSort,
            (id, bounds, label, click, active, enabled) => Control(bounds, label, click, active, enabled: enabled, id: id));
    }
}
