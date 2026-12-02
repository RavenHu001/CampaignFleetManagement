namespace CampaignFleetManagement;

internal enum FleetViewFilter { All, Surface, Submarine }

internal static class FleetViewFilters
{
    internal static bool Includes(this FleetViewFilter filter, bool submarine) =>
        filter == FleetViewFilter.All || (filter == FleetViewFilter.Submarine) == submarine;

    internal static string Label(this FleetViewFilter filter) => filter switch
    {
        FleetViewFilter.Surface => "水面",
        FleetViewFilter.Submarine => "潜艇",
        _ => "全部"
    };
}
