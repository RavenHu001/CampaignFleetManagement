using System;
using System.Collections.Generic;

namespace CampaignFleetManagement;

internal static class RosterSelection
{
    internal static string? Deselect(List<string> selected, ref string? anchor, string? focus, string id)
    {
        selected.Remove(id);
        string? remaining = selected.Count > 0 ? selected[^1] : null;
        if (anchor == id) anchor = remaining;
        return focus == id ? remaining : focus;
    }

    internal static string? Select<T>(IReadOnlyList<T> rows, Func<T, string> key, List<string> selected,
        ref string? anchor, string id, bool range, bool toggle)
    {
        int start = -1, end = -1;
        if (range)
        {
            for (int index = 0; index < rows.Count && (start < 0 || end < 0); index++)
            {
                var rowId = key(rows[index]);
                if (rowId == anchor) start = index;
                if (rowId == id) end = index;
            }
        }
        if (!toggle) selected.Clear();
        if (start >= 0 && end >= 0)
        {
            for (int index = Math.Min(start, end); index <= Math.Max(start, end); index++)
            {
                var member = key(rows[index]);
                if (!selected.Contains(member)) selected.Add(member);
            }
        }
        else
        {
            anchor = id;
            if (!(toggle && !range && selected.Remove(id)) && !selected.Contains(id)) selected.Add(id);
        }
        return selected.Contains(id) ? id : null;
    }
}
