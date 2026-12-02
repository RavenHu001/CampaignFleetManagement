using System;
using System.Collections.Generic;
using System.Linq;

namespace CampaignFleetManagement;

internal enum SplitReturnStrategy { Concentrate, Balance }

internal static class SplitReturnAllocation
{
    internal sealed record Port(string Id, float Km, double Capacity, double Docked, double Inbound, double Reserved)
    {
        internal double Occupied => Docked + Inbound + Reserved;
    }

    internal sealed record Option(Port Port, double Added);
    internal sealed record Ship(string Id, double Tons, Option[] Options);
    internal sealed record Placement(Ship Ship, Option Option, bool Overflow = false);

    internal static List<Placement> Distribute(IEnumerable<Ship> ships, string centerId, SplitReturnStrategy strategy)
    {
        var ordered = ships.Where(s => s.Options.Length != 0)
            .OrderBy(s => s.Options.Length).ThenByDescending(s => s.Tons).ToArray();
        var preferred = Build(ordered, centerId, strategy);
        double overflow = preferred.Where(p => p.Overflow).Sum(p => p.Ship.Tons);
        if (overflow == 0 && preferred.Count == ordered.Length) return preferred;

        // 两种策略都先减少中心港兜底。若另一种摆放顺序能保留原有接令舰并降低兜底吨位，就采用它。
        var other = strategy == SplitReturnStrategy.Concentrate ? SplitReturnStrategy.Balance : SplitReturnStrategy.Concentrate;
        var alternate = Build(ordered, centerId, other);
        var reached = alternate.Select(p => p.Ship.Id).ToHashSet(StringComparer.Ordinal);
        return preferred.All(p => reached.Contains(p.Ship.Id)) && alternate.Where(p => p.Overflow).Sum(p => p.Ship.Tons) < overflow
            ? alternate : preferred;
    }

    private static List<Placement> Build(Ship[] ordered, string centerId, SplitReturnStrategy strategy)
    {
        var assigned = new Dictionary<string, Placement>(StringComparer.Ordinal);
        var added = new Dictionary<string, double>(StringComparer.Ordinal);
        var count = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var ship in ordered)
            if (Best(ship) is { } option) Place(ship, option);

        // 先试把占位的舰调到它也可去的另一港，再用腾出的容量接收尚未安排的舰。
        // 每次只挪动一艘已安排的舰艇，控制大型舰队的计算量。
        foreach (var ship in ordered)
        {
            if (assigned.ContainsKey(ship.Id)) continue;
            foreach (var desired in Rank(ship.Options))
            {
                if (Fits(desired)) { Place(ship, desired); break; }
                foreach (var incumbent in assigned.Values.Where(p => p.Option.Port.Id == desired.Port.Id && p.Option.Added > 0)
                    .OrderBy(p => p.Option.Added).ToArray())
                {
                    if (Free(desired) + incumbent.Option.Added < desired.Added
                        || Best(incumbent.Ship, desired.Port.Id) is not { } alternative) continue;
                    Remove(incumbent);
                    Place(incumbent.Ship, alternative);
                    Place(ship, desired);
                    break;
                }
                if (assigned.ContainsKey(ship.Id)) break;
            }
        }

        // 连续装满中心港后，尽量把同一周边港的接收批次移入已使用的其他港。
        if (strategy == SplitReturnStrategy.Concentrate)
            foreach (var port in assigned.Values.Select(p => p.Option.Port).DistinctBy(p => p.Id)
                .Where(p => p.Id != centerId).OrderByDescending(p => p.Km).ToArray())
            {
                var original = assigned.Values.Where(p => p.Option.Port.Id == port.Id)
                    .OrderBy(p => p.Ship.Options.Length).ThenByDescending(p => p.Ship.Tons).ToArray();
                var moved = new List<Placement>();
                foreach (var placement in original)
                {
                    var alternative = Rank(placement.Ship.Options.Where(o => o.Port.Id != port.Id && Fits(o)
                        && (o.Port.Id == centerId || count.GetValueOrDefault(o.Port.Id) > 0))).FirstOrDefault();
                    if (alternative == null) break;
                    Remove(placement);
                    moved.Add(Place(placement.Ship, alternative));
                }
                if (moved.Count == original.Length) continue;
                foreach (var placement in moved) Remove(placement);
                foreach (var placement in original.Take(moved.Count)) Place(placement.Ship, placement.Option);
            }

        var result = assigned.Values.ToList();
        foreach (var ship in ordered)
            if (!assigned.ContainsKey(ship.Id) && ship.Options.FirstOrDefault(o => o.Port.Id == centerId) is { } center)
                result.Add(new(ship, center, Overflow: true));
        return result;

        double Free(Option o) => o.Port.Capacity - o.Port.Occupied - added.GetValueOrDefault(o.Port.Id);
        bool Fits(Option o) => o.Added == 0 || Free(o) >= o.Added;

        IOrderedEnumerable<Option> Rank(IEnumerable<Option> options) => strategy == SplitReturnStrategy.Concentrate
            ? options.OrderBy(o => o.Port.Id != centerId).ThenBy(o => count.GetValueOrDefault(o.Port.Id) == 0)
                .ThenBy(o => o.Port.Km).ThenBy(o => o.Port.Id, StringComparer.Ordinal)
            : options.OrderBy(o => o.Port.Capacity > 0
                    ? (o.Port.Occupied + added.GetValueOrDefault(o.Port.Id) + o.Added) / o.Port.Capacity : double.PositiveInfinity)
                .ThenBy(o => o.Added).ThenBy(o => o.Port.Km).ThenBy(o => o.Port.Id, StringComparer.Ordinal);

        Option? Best(Ship ship, string? except = null) => Rank(ship.Options.Where(o => o.Port.Id != except && Fits(o))).FirstOrDefault();

        Placement Place(Ship ship, Option option)
        {
            added[option.Port.Id] = added.GetValueOrDefault(option.Port.Id) + option.Added;
            count[option.Port.Id] = count.GetValueOrDefault(option.Port.Id) + 1;
            var placement = new Placement(ship, option);
            assigned.Add(ship.Id, placement);
            return placement;
        }

        void Remove(Placement placement)
        {
            var option = placement.Option;
            added[option.Port.Id] -= option.Added;
            count[option.Port.Id]--;
            assigned.Remove(placement.Ship.Id);
        }
    }
}
