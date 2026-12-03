using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using NativeVessels = Il2CppSystem.Collections.Generic.List<Il2Cpp.VesselEntity>;

namespace CampaignFleetManagement;

internal static class CampaignVessels
{
    internal sealed class TypeCounts
    {
        private readonly SortedDictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);
        private int _unknown;

        internal void Add(string? type)
        {
            if (string.IsNullOrWhiteSpace(type) || type == "—")
            {
                _unknown++;
                return;
            }
            _counts[type] = _counts.GetValueOrDefault(type) + 1;
        }

        internal string Format(string unknownLabel = "未知")
        {
            var groups = _counts.Select(group => $"{group.Value} {group.Key}");
            if (_unknown > 0) groups = groups.Append($"{_unknown} {unknownLabel}");
            return string.Join(", ", groups);
        }
    }

    internal sealed record ScrapReview(string[] Ids, string[] Names)
    {
        internal bool Matches(IReadOnlyList<VesselEntity> vessels) =>
            Names.SequenceEqual(vessels.Select(vessel => vessel.vesselName ?? "—"), StringComparer.Ordinal);
    }

    internal static int Scrap(CampaignController campaign, IReadOnlyList<VesselEntity> vessels, Action<Exception> onError)
    {
        // 两侧名册均先做各自的整批预检。原版方法负责资金、船员和战报。
        try
        {
            foreach (var vessel in vessels)
            {
                if (vessel.TryCast<Ship>() is { } ship) campaign.ScrapShip(ship);
                else campaign.ScrapSubmarine(vessel.Cast<Submarine>());
            }
        }
        catch (Exception error) { onError(error); }

        // 互操作异常可能发生在写入之后。按实际状态清理已完成的原版缓存，并报告真实数量。
        int scrapped = 0;
        foreach (var vessel in vessels)
        {
            if (vessel && !vessel.isScrapped) continue;
            scrapped++;
            try { FleetList.ForgetScrappedRow(vessel); }
            catch (Exception error) { onError(error); }
        }
        return scrapped;
    }

    internal static IEnumerable<T> ReadNative<T>(Il2CppSystem.Collections.Generic.IEnumerable<T> source)
        where T : VesselEntity
    {
        // 泛型包装只公开 Current。推进和释放使用 IL2CPP 原生的基接口。
        var enumerator = source.GetEnumerator();
        try
        {
            var cursor = enumerator.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (cursor.MoveNext())
                yield return enumerator.Current;
        }
        finally { enumerator.Cast<Il2CppSystem.IDisposable>().Dispose(); }
    }

    internal static NativeVessels? Owned(CampaignController.Data data, Player player) =>
        player.data != null && data.VesselsByPlayer != null
        && data.VesselsByPlayer.TryGetValue(player.data, out var vessels) ? vessels : null;

    internal static bool IsOwned(VesselEntity vessel, Player player) =>
        vessel && vessel.player?.Pointer == player.Pointer && !vessel.isTempForBattle;

    internal static float? ActualTonnage(VesselEntity vessel, float portTonnage)
    {
        if (vessel.TryCast<Ship>() is not { } ship) return KnownTonnage(portTonnage);
        // 战役舰体缓存记录已装配置。原版开始改装时会替换舰上配置；SMS/TAF 的 Weight
        // 后缀还会从改装设计重新取数，改装中直接读舰体缓存即可。
        var cached = KnownTonnage(ship.weight);
        if (cached.HasValue || ship.isRefit) return cached;
        try { return KnownTonnage(ship.Weight(force: false, updateCache: false)); }
        catch (Il2CppInterop.Runtime.Il2CppException) { return null; }
    }

    private static float? KnownTonnage(float value) => float.IsFinite(value) && value > 0f ? value : null;

    // 其余舰种沿用游戏显示的代码。常见缩写补中文检索。
    internal static string TypeName(string code) => code.ToUpperInvariant() switch
    {
        "BB" => "战列舰", "BC" => "战列巡洋舰", "CA" => "重巡洋舰", "CL" => "轻巡洋舰",
        "DD" => "驱逐舰", "TB" => "鱼雷艇", "SS" => "潜艇", _ => ""
    };
}
