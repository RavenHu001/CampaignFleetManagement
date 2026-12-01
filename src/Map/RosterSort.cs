using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.PortPickerUi;

namespace CampaignFleetManagement;

internal enum RosterSortKey
{
    Default, Name, Class, Type, Tonnage, Port, Area, Status, Role, Damage, Ammo, Fuel, Crew,
    HullStrength, Stealth, Attack, Progress, Remaining, CompletionPort, BuildStatus
}

internal readonly record struct RosterSort(RosterSortKey Key, bool Descending)
{
    internal string ButtonLabel => Key == RosterSortKey.Default ? Text("排序", "Sort") : Label(Key) + (Descending ? " ↓" : " ↑");

    internal IEnumerable<T> Apply<T>(IEnumerable<T> rows, Func<T, RosterSortKey, IComparable?> select,
        Func<T, string> name, Func<T, string> id)
    {
        if (Key == RosterSortKey.Default) return rows;
        var key = Key;
        // 只反转有值的主键。缺值在两个方向都排末尾，并为同值舰艇保留确定的顺序。
        return rows.OrderBy(row => select(row, key), Descending ? SortKeyComparer.Descending : SortKeyComparer.Ascending)
            .ThenBy(name, StringComparer.CurrentCultureIgnoreCase).ThenBy(id, StringComparer.Ordinal);
    }

    internal static string? KnownText(string? text) => string.IsNullOrWhiteSpace(text) || text == "—" ? null : text;

    internal static float? Finite(float value) => float.IsFinite(value) ? value : null;

    private sealed class SortKeyComparer : IComparer<IComparable?>
    {
        internal static readonly SortKeyComparer Ascending = new(false), Descending = new(true);
        private readonly bool _descending;

        private SortKeyComparer(bool descending) => _descending = descending;

        public int Compare(IComparable? x, IComparable? y)
        {
            if (x == null) return y == null ? 0 : 1;
            if (y == null) return -1;
            if (_descending) (x, y) = (y, x);
            return x is string text && y is string other ? StringComparer.CurrentCultureIgnoreCase.Compare(text, other) : x.CompareTo(y);
        }
    }

    private static string Label(RosterSortKey key) => key switch
    {
        RosterSortKey.Name => Text("舰名", "Name"),
        RosterSortKey.Class => Text("舰级／艇级", "Class"),
        RosterSortKey.Type => Text("舰种", "Type"),
        RosterSortKey.Tonnage => Text("排水量", "Displacement"),
        RosterSortKey.Port => Text("驻港", "Current port"),
        RosterSortKey.Area => Text("海域", "Sea area"),
        RosterSortKey.Status => Text("舰艇状态", "Status"),
        RosterSortKey.Role => Text("职责", "Role"),
        RosterSortKey.Damage => Text("舰损", "Damage"),
        RosterSortKey.Ammo => Text("弹药", "Ammo"),
        RosterSortKey.Fuel => Text("燃料", "Fuel"),
        RosterSortKey.Crew => Text("现员人数", "Crew aboard"),
        RosterSortKey.HullStrength => Text("艇体强度", "Hull strength"),
        RosterSortKey.Stealth => Text("隐蔽", "Stealth"),
        RosterSortKey.Attack => Text("攻击", "Attack"),
        RosterSortKey.Progress => Text("建造进度", "Progress"),
        RosterSortKey.Remaining => Text("剩余工期", "Time remaining"),
        RosterSortKey.CompletionPort => Text("完工港", "Completion port"),
        RosterSortKey.BuildStatus => Text("建造状态", "Build status"),
        _ => Text("恢复默认", "Restore default")
    };

    internal static Rect MenuBounds(Rect button, Rect roster, int count)
    {
        float width = Math.Min(300, roster.width - 10);
        float x = Math.Clamp(button.xMax - width, roster.x + 5, roster.xMax - width - 5);
        return new(x, button.yMax + 4, width, 42 + (count + 1) / 2 * 32);
    }

    internal void DrawMenu(Rect bounds, IReadOnlyList<RosterSortKey> options, Action<RosterSort> apply,
        Action<string, Rect, string, Action, bool, bool> button)
    {
        var key = Key;
        bool descending = Descending, custom = key != RosterSortKey.Default;
        float x = bounds.x + 6, y = bounds.y + 6;
        float half = (bounds.width - 18) / 2, third = (bounds.width - 24) / 3;
        button("sort:asc", new Rect(x, y, third, 28), Text("升序 ↑", "Ascending ↑"),
            () => apply(new(key, false)), custom && !descending, custom);
        button("sort:desc", new Rect(x + third + 6, y, third, 28), Text("降序 ↓", "Descending ↓"),
            () => apply(new(key, true)), custom && descending, custom);
        button("sort:default", new Rect(x + 2 * (third + 6), y, third, 28), Label(RosterSortKey.Default),
            () => apply(default), !custom, true);
        for (int i = 0; i < options.Count; i++)
        {
            var option = options[i];
            button($"sort:{option}", new Rect(x + i % 2 * (half + 6), y + 36 + i / 2 * 32, half, 27),
                Label(option), () => apply(new(option, descending)), option == key, true);
        }
    }
}
