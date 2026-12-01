using System.Collections.Generic;
using Il2Cpp;
using NativeVessels = Il2CppSystem.Collections.Generic.List<Il2Cpp.VesselEntity>;

namespace CampaignFleetManagement;

internal static class CampaignVessels
{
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

    // 其余舰种沿用游戏显示的代码。常见缩写补中文检索。
    internal static string TypeName(string code) => code.ToUpperInvariant() switch
    {
        "BB" => "战列舰", "BC" => "战列巡洋舰", "CA" => "重巡洋舰", "CL" => "轻巡洋舰",
        "DD" => "驱逐舰", "TB" => "鱼雷艇", "SS" => "潜艇", _ => ""
    };
}
