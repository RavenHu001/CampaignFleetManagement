using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;
using static CampaignFleetManagement.PortPickerUi;

namespace CampaignFleetManagement;

internal readonly record struct RosterPort(string Id, string? Name);

/// <summary>两侧名册共用的单选港口菜单，每次只应用一个状态或一个港口。</summary>
internal sealed class RosterPortFilter
{
    internal enum Scope { All, WithPort, WithoutPort }
    private const int VisiblePorts = 5;
    private const int RowPitch = 28;
    private int _offset, _maximum;
    private Scope _scope;
    private RosterPort? _port;
    internal bool Open { get; private set; }
    internal Rect Bounds { get; private set; }
    internal bool Active => Open || _scope != Scope.All;
    internal (Scope Status, string? PortId) Key => (_scope, _port?.Id);

    internal string Label(IReadOnlyList<string> statuses) => _port is { } port ? PortLabel(port)
        : _scope == Scope.All ? Text("港口", "Ports") : statuses[(int)_scope];

    internal bool Matches(bool hasPort, string? id) => _port is { } port
        ? StringComparer.Ordinal.Equals(port.Id, id)
        : _scope == Scope.All || (_scope == Scope.WithPort) == hasPort;
    internal bool Contains(Rect trigger, Vector2 point) => Open && (trigger.Contains(point) || Bounds.Contains(point));
    internal static bool NameMatches(string? port, string query) => !string.IsNullOrWhiteSpace(port)
        && CultureInfo.CurrentCulture.CompareInfo.IndexOf(port, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    internal void Show() => Open = true;

    internal void Reset()
    {
        _scope = Scope.All;
        _port = null;
        _offset = 0;
        Close();
    }

    internal bool Close()
    {
        if (!Open) return false;
        Open = false;
        return true;
    }

    internal bool SetOffset(int offset)
    {
        offset = Math.Clamp(offset, 0, _maximum);
        if (_offset == offset) return false;
        _offset = offset;
        return true;
    }

    internal bool Scroll(int step) => SetOffset(_offset + step);

    internal PanelScroll? Draw(MapPanelSurface ui, Rect roster, Rect trigger, IEnumerable<RosterPort> source,
        IReadOnlyList<string> statuses, Action apply,
        Action<Rect> capture, Action<string, Rect, string, Action, bool> button)
    {
        var ports = source.DistinctBy(static port => port.Id, StringComparer.Ordinal).ToArray();
        var duplicateNames = ports.GroupBy(PortLabel, StringComparer.CurrentCultureIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var options = ports.Select(port => (Port: port, Label: MenuLabel(port, duplicateNames)))
            .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(option => option.Port.Id, StringComparer.Ordinal).ToArray();

        _maximum = Math.Max(0, options.Length - VisiblePorts);
        _offset = Math.Clamp(_offset, 0, _maximum);
        int visible = Math.Max(1, Math.Min(options.Length, VisiblePorts));
        float width = Math.Min(300, roster.width - 12);
        Bounds = new(Math.Clamp(trigger.xMax - width, roster.x + 6, roster.xMax - width - 6),
            trigger.yMax + 4, width, 34 + RowPitch * visible);
        ui.Draw(new Rect(0, 0, Width, Height), Color.clear);
        var fill = ui.Frame(Bounds, "panel.menu") ? Color.clear : Panel;
        capture(Bounds);

        float x = Bounds.x + 6, y = Bounds.y + 6;
        float cell = (width - 12 - (statuses.Count - 1) * 4) / statuses.Count;
        for (int i = 0; i < statuses.Count; i++)
        {
            var choice = (Scope)i;
            button("port-status:" + i, new Rect(x + i * (cell + 4), y, cell, 25), statuses[i],
                () => Select(choice, null), _port == null && choice == _scope);
        }

        float rowsY = y + RowPitch;
        if (options.Length == 0)
            ui.Draw(new Rect(x, rowsY, width - 12, 25), fill, Text("名册中没有港口", "No ports in this roster"), 13, ink: Muted);
        float rowWidth = width - 12 - (_maximum > 0 ? 16 : 0);
        for (int i = 0; i < visible && _offset + i < options.Length; i++)
        {
            var (port, label) = options[_offset + i];
            button("port-name:" + port.Id, new Rect(x, rowsY + RowPitch * i, rowWidth, 25),
                label, () => Select(Scope.WithPort, port), port.Id == _port?.Id);
        }
        return PanelScroll.Create(new Rect(Bounds.xMax - 16, rowsY, 10, RowPitch * visible), options.Length, VisiblePorts, _offset);

        void Select(Scope scope, RosterPort? port)
        {
            _scope = scope;
            _port = port;
            apply();
        }
    }

    private static string PortLabel(RosterPort port) => RosterSort.KnownText(port.Name) ?? port.Id;

    private static string MenuLabel(RosterPort port, HashSet<string> duplicateNames)
    {
        string label = PortLabel(port);
        if (!duplicateNames.Contains(label)) return label;
        if (CampaignMap.PortsDb?.PortById is { } ports && ports.TryGetValue(port.Id, out var native) && native)
        {
            string? province = native.CurrentProvince?.Name ?? native.ProvinceId;
            if (!string.IsNullOrWhiteSpace(province)) return $"{label} · {province} ({port.Id})";
        }
        return $"{label} · {port.Id}";
    }
}
