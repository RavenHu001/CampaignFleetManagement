using System;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class ConstructionPanel
{
    private static readonly RosterSortKey[] ConstructionSortOptions =
    {
        RosterSortKey.Name, RosterSortKey.Class, RosterSortKey.Type, RosterSortKey.Tonnage,
        RosterSortKey.Progress, RosterSortKey.Remaining, RosterSortKey.CompletionPort, RosterSortKey.BuildStatus
    };
    private RosterSort _rosterSort;
    private bool _sortMenuOpen;
    private Rect _sortMenuBounds;

    private static IComparable? SortValue(ConstructionVessel vessel, RosterSortKey key) => key switch
    {
        RosterSortKey.Name => RosterSort.KnownText(vessel.Name),
        RosterSortKey.Class => RosterSort.KnownText(vessel.Design),
        RosterSortKey.Type => RosterSort.KnownText(vessel.Type),
        RosterSortKey.Tonnage => vessel.ActualTonnage,
        RosterSortKey.Progress => vessel.Progress >= 0 ? RosterSort.Finite(vessel.Progress) : null,
        // 暂停舰没有预计完工时间，和工期未知的舰艇一起放到末尾。
        RosterSortKey.Remaining => vessel.Paused ? null : vessel.RemainingMonths,
        RosterSortKey.CompletionPort => RosterSort.KnownText(vessel.PortName),
        RosterSortKey.BuildStatus => vessel.Paused,
        _ => null
    };

    private void ToggleSortMenu()
    {
        _typeMenu = false;
        _surface!.Search.DeactivateInputField();
        _sortMenuOpen = !_sortMenuOpen;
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
        CloseSortMenu();
        ApplyFilters();
    }

    private void DrawSortMenu(Rect button)
    {
        if (!_sortMenuOpen) return;
        _sortMenuBounds = RosterSort.MenuBounds(button, _panel, ConstructionSortOptions.Length);
        _surface!.Draw(new Rect(0, 0, Width, Height), Color.clear);
        _surface.Frame(_sortMenuBounds, "panel.menu");
        _hits.Add(new Hit("sort-menu", _sortMenuBounds, null));
        _rosterSort.DrawMenu(_sortMenuBounds, ConstructionSortOptions, ApplyRosterSort,
            (id, bounds, label, click, active, enabled) => Button(id, bounds, label, click, active, enabled));
    }
}
