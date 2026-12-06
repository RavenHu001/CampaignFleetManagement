using System;
using System.Collections.Generic;
using System.Globalization;
using Il2Cpp;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;
using static CampaignFleetManagement.PortPickerUi;

namespace CampaignFleetManagement;

internal sealed class RosterVesselDetails
{
    internal readonly record struct Dock(float Edge, long Priority);
    internal enum Charge { Maintenance, Building, Repair, Commissioning, Refit }
    internal readonly record struct Entry(int Year, Charge Kind, float? Monthly);
    private readonly Dictionary<string, Entry?> _entries = new(StringComparer.Ordinal);
    private static long _lastPriority;
    private long _priority;
    private Rect? _amountBounds;
    private bool _hoveringAmount;

    // 启用状态随名册保留。Bounds 只有在当前有可显示的单选舰艇且侧窗已绘制时才存在。
    internal bool Enabled => _priority != 0;
    internal long Priority => _priority;
    internal Rect? Bounds { get; private set; }
    internal bool Contains(Vector2 pointer) => Bounds?.Contains(pointer) == true;

    internal void Toggle(bool hasTarget)
    {
        // 无选中舰艇时仍可关闭常驻。双窗放不下时，点击被隐藏的一侧可优先显示它。
        if (Bounds.HasValue || (Enabled && !hasTarget)) Disable();
        else _priority = ++_lastPriority;
    }

    internal void Disable() => _priority = 0;

    internal void Touch()
    {
        if (Enabled) _priority = ++_lastPriority;
    }

    internal void BeginDraw()
    {
        Bounds = null;
        _amountBounds = null;
    }

    internal static Rect? PlaceSide(Dock own, Dock opposite, float bottom, bool opensRight)
    {
        const float gap = 10, minWidth = 232, preferredWidth = 272, height = 130;
        if (own.Priority == 0) return null;
        float available = (opensRight ? opposite.Edge - own.Edge : own.Edge - opposite.Edge) - 2 * gap;
        if (available < minWidth) return null;
        if (opposite.Priority > 0)
        {
            // 两边使用同一段可用宽度，中间保留一道可点到地图的间隔。放不下时展示最近操作的一侧。
            if (available >= 2 * minWidth + gap) available = (available - gap) / 2;
            else if (own.Priority < opposite.Priority) return null;
        }
        float width = Math.Min(preferredWidth, available);
        return new Rect(opensRight ? own.Edge + gap : own.Edge - gap - width, bottom - height, width, height);
    }

    internal bool UpdateHover(Vector2 pointer)
    {
        bool hovering = _amountBounds?.Contains(pointer) == true;
        if (hovering == _hoveringAmount) return false;
        _hoveringAmount = hovering;
        return true;
    }

    internal void Invalidate() => _entries.Clear();

    internal void Load(IEnumerable<string> ids, string? detailId, bool building)
    {
        // 只给屏内缺项与打开的详情取数。缓存清空后一次遍历原版玩家集合，避免费用常亮
        // 退化成逐舰重新查遍全国舰艇，也避免在两次快照之间保留原生对象引用。
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
            if (!_entries.ContainsKey(id)) missing.Add(id);
        if (detailId != null && !_entries.ContainsKey(detailId)) missing.Add(detailId);
        if (missing.Count == 0 || CampaignController.Instance?.CampaignData is not { } data
            || G.ui?.GetPlayer() is not { } player || CampaignVessels.Owned(data, player) is not { } owned) return;

        for (int i = 0; i < owned.Count && missing.Count > 0; i++)
        {
            var vessel = owned[i];
            if (!CampaignVessels.IsOwned(vessel, player) || vessel.isBuilding != building) continue;
            string id = vessel.id.ToString();
            if (missing.Remove(id)) _entries[id] = Read(vessel, building);
        }
        foreach (var id in missing) _entries[id] = null;
    }

    private static Entry Read(VesselEntity vessel, bool building)
    {
        // 原版 Fleet/Submarine 页把原始数值交给 Ui.Money。这里调用同一组费用方法，
        // 保留数值给卡片与详情分别格式化。暂停建造的水面舰仍按维护费计，潜艇为零。
        var (kind, value) = vessel.status switch
        {
            VesselEntity.Status.Building when vessel.isBuildingPaused && vessel.TryCast<Ship>() != null =>
                (Charge.Maintenance, vessel.MaintenanceCost()),
            VesselEntity.Status.Building =>
                (Charge.Building, vessel.isBuildingPaused ? 0f : vessel.BuildingCostPerMonth()),
            VesselEntity.Status.Repairing => (Charge.Repair, vessel.RepairingCostPerMonth()),
            VesselEntity.Status.Commissioning => (Charge.Commissioning, vessel.CommissioningCostPerMonth()),
            VesselEntity.Status.Refit when vessel.TryCast<Ship>() is { } ship =>
                (Charge.Refit, ship.isRefitPaused ? 0f : ship.RefitCostPerMonth()),
            VesselEntity.Status.Normal or VesselEntity.Status.InSea or VesselEntity.Status.Mothballed
                or VesselEntity.Status.LowCrew => (Charge.Maintenance, vessel.MaintenanceCost()),
            _ => (Charge.Maintenance, float.NaN)
        };
        var date = building ? vessel.dateCreated : vessel.dateFinished;
        return new Entry(date.AsDate().Year, kind, RosterSort.Finite(value));
    }

    internal string CardAmount(string id) => FormatMonthly(_entries.GetValueOrDefault(id)?.Monthly);

    internal static string FormatMonthly(float? amount, bool detail = false)
    {
        if (amount is not { } value || !float.IsFinite(value)) return "—";
        double magnitude = Math.Abs((double)value);
        // 卡片进位时直接切换到 m，避免显示 $1,000k/月。详情金额从一千起统一使用 k。
        double divisor = !detail && magnitude >= 999_950 ? 1_000_000 : magnitude >= 1_000 ? 1_000 : 1;
        string suffix = divisor == 1_000_000 ? "m" : divisor == 1_000 ? "k" : "";
        return $"${(value / divisor).ToString("#,0.#", CultureInfo.InvariantCulture)}{suffix}/月";
    }

    internal Rect Draw(MapPanelSurface ui, Rect bounds, string id, string name, string design, string type,
        float? tonnage, bool building, Vector2 pointer)
    {
        var entry = _entries.GetValueOrDefault(id);
        Bounds = bounds;
        var portrait = new Rect(bounds.xMax - 92, bounds.y + 32, 86, bounds.height - 39);
        var textFill = ui.Frame(bounds, "roster.detail", portraitBounds: portrait) ? Color.clear : Panel;
        float x = bounds.x + 10, y = bounds.y + 5, width = bounds.width - 20;
        float labelWidth = Math.Min(100, width * .42f);
        var close = new Rect(bounds.xMax - 36, y, 28, 26);
        ui.Draw(new Rect(x, y, close.x - x - 5, 24), textFill, name, 17, bold: true);
        ui.Draw(new Rect(x, y + 24, width, 20), textFill, $"{design} · {type}", 14, ink: Muted);
        ui.Draw(new Rect(x, y + 47, width, 1), Line, raycast: false);
        void Field(int index, string label, string value, Color ink)
        {
            float top = y + 51 + index * 22;
            ui.Draw(new Rect(x, top, labelWidth, 22), textFill, label, 14, ink: Muted);
            var valueBounds = new Rect(x + labelWidth + 4, top, width - labelWidth - 4, 22);
            ui.Draw(valueBounds, textFill, value, 15, ink: ink);
            if (index == 2 && entry?.Monthly != null) _amountBounds = valueBounds;
        }
        Field(0, Text("排水量", "Displacement"), tonnage is { } tons
            ? Text($"{tons:N0} 吨", $"{tons:N0} t") : "—", Ink);
        Field(1, building ? Text("开工年", "Started") : Text("建成年", "Completed"),
            entry?.Year.ToString(CultureInfo.InvariantCulture) ?? "—", Ink);
        Field(2, entry?.Kind switch
        {
            Charge.Maintenance => Text("维护费", "Maintenance"),
            Charge.Building => Text("建造费", "Construction"),
            Charge.Repair => Text("维修费", "Repairs"),
            Charge.Commissioning => Text("海试费", "Sea trials"),
            Charge.Refit => Text("改装费", "Refit"),
            _ => Text("月费", "Monthly cost")
        }, FormatMonthly(entry?.Monthly, detail: true), Accent);
        if (_amountBounds is { } amountBounds && amountBounds.Contains(pointer) && entry?.Monthly is { } amount)
        {
            var tip = new Rect(amountBounds.x, amountBounds.y - 23, amountBounds.width, 23);
            var fill = ui.Frame(tip, "panel.tooltip") ? Color.clear : Panel;
            ui.Draw(Inset(tip, 1), fill, $"${amount.ToString("#,0.##", CultureInfo.InvariantCulture)}/月",
                13, ink: Accent, raycast: false);
        }
        return close;
    }
}
