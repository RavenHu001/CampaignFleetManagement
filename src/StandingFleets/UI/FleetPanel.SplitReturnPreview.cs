using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private const int SplitPortRows = 5;
    private const float SplitPortRowHeight = 34, SplitTableHeader = 27;
    private const float SplitDetailWidth = 424, SplitDetailHeight = 214;
    private enum SplitDetailView { None, Port, Waiting, Rejected }
    private sealed record SplitDetailVessel(string Name, string Status, float? Tonnage);

    private SplitReturnPort[] _splitAssigned = Array.Empty<SplitReturnPort>();
    private SplitReturnPort? _splitDetailPort;
    private SplitDetailView _splitDetailView;
    private SplitDetailVessel[] _splitVessels = Array.Empty<SplitDetailVessel>();
    private int _splitPortOffset, _splitVesselOffset;

    private int SplitPortVisible => Math.Min(SplitPortRows, _splitAssigned.Length);
    private int SplitVesselVisible => _splitDetailView == SplitDetailView.Port ? 4 : 5;
    private Rect SplitTableBounds
    {
        get
        {
            if (SplitPortVisible == 0) return default;
            float height = SplitTableHeader + SplitPortVisible * SplitPortRowHeight + 6;
            float width = CommandStrip.width - (_splitDetailView == SplitDetailView.None ? 0 : SplitDetailWidth + 5);
            return new Rect(CommandStrip.x, CommandStrip.y - height, width, height);
        }
    }

    private Rect SplitDetailsBounds => _splitDetailView == SplitDetailView.None ? default
        : new Rect(CommandStrip.xMax - SplitDetailWidth, CommandStrip.y - SplitDetailHeight, SplitDetailWidth, SplitDetailHeight);

    private void ClearSplitPreviewDisplay()
    {
        _splitAssigned = Array.Empty<SplitReturnPort>();
        _splitPortOffset = 0;
        SelectSplitDetails(SplitDetailView.None);
    }

    private void SetSplitPreviewDisplay(SplitReturnPreview preview)
    {
        _splitAssigned = preview.Ports.Where(port => port.Departure.Count > 0).ToArray();
        _splitPortOffset = Math.Clamp(_splitPortOffset, 0, _splitAssigned.Length - SplitPortVisible);
        var selected = _splitAssigned.FirstOrDefault(port => port.Load.Id == _splitDetailPort?.Load.Id);
        var view = _splitDetailView switch
        {
            SplitDetailView.Port when selected == null => SplitDetailView.None,
            SplitDetailView.Waiting when preview.Waiting == 0 => SplitDetailView.None,
            SplitDetailView.Rejected when preview.Rejected.Count == 0 => SplitDetailView.None,
            _ => _splitDetailView
        };
        SelectSplitDetails(view, selected);
    }

    private void SelectSplitDetails(SplitDetailView view, SplitReturnPort? port = null)
    {
        _splitDetailView = view;
        _splitDetailPort = port;
        _splitVesselOffset = 0;
        _splitVessels = view switch
        {
            SplitDetailView.Port => port!.Departure.Batches.SelectMany(batch => batch.Members.Select(id =>
                Detail(id, batch.Action switch
                {
                    MovementAction.Docked => "留泊",
                    MovementAction.Wait => batch.Reason ?? "待执行",
                    _ => $"约 {batch.Turns ?? 1} 回合"
                }))).ToArray(),
            SplitDetailView.Waiting => _splitAssigned.SelectMany(destination => destination.Departure.Batches
                .Where(batch => batch.Action == MovementAction.Wait).SelectMany(batch => batch.Members.Select(id =>
                    Detail(id, $"{batch.Reason ?? "待执行"} · {DestinationName(destination.Destination)}")))).ToArray(),
            SplitDetailView.Rejected => _splitPreview!.Rejected.Select(entry => Detail(entry.Key, entry.Value)).ToArray(),
            _ => Array.Empty<SplitDetailVessel>()
        };
        _splitPointer = null;
        _dirty = true;

        SplitDetailVessel Detail(string id, string status)
        {
            var ship = _controller.Catalog.Vessels.GetValueOrDefault(id);
            return new(ship?.Name ?? id, status, ship?.Tonnage);
        }
    }

    private void ScrollSplitPreview(Vector2 point, int step)
    {
        if (SplitDetailsBounds.Contains(point))
            _splitVesselOffset = Math.Clamp(_splitVesselOffset + step, 0, Math.Max(0, _splitVessels.Length - SplitVesselVisible));
        else _splitPortOffset = Math.Clamp(_splitPortOffset + step, 0, _splitAssigned.Length - SplitPortVisible);
        _dirty = true;
    }

    private void DrawSplitSummary(FleetPanelSurface ui)
    {
        ui.Frame(InfoStrip);
        var content = Inset(InfoStrip, 4);
        float x = content.x + 5;
        if (_splitPreview is { } plan)
        {
            ui.Draw(new Rect(x, content.y, 231, content.height), Panel, $"已安排 {plan.Count} 艘 · {_splitAssigned.Length} 港", 16, bold: true);
            x += 238;
            if (plan.Waiting > 0) SummaryDetail(SplitDetailView.Waiting, $"待执行 {plan.Waiting} 艘");
            if (plan.Rejected.Count > 0) SummaryDetail(SplitDetailView.Rejected, $"未安排 {plan.Rejected.Count} 艘");
        }
        else
        {
            string title = _destination is { } center ? $"{DestinationName(center)} · 中心港" : "智能归港";
            ui.Draw(new Rect(x, content.y, 231, content.height), Panel, title, 16, bold: true);
            x += 238;
        }
        if (_splitMessage.Length > 0)
            ui.Draw(new Rect(x, content.y, content.xMax - x, content.height), Panel, _splitMessage, 15, ink: Muted);

        void SummaryDetail(SplitDetailView view, string label)
        {
            Control(new Rect(x, content.y, 120, content.height), label, () =>
                SelectSplitDetails(_splitDetailView == view ? SplitDetailView.None : view),
                active: _splitDetailView == view, caution: view == SplitDetailView.Rejected, id: view.ToString());
            x += 126;
        }
    }

    private void DrawSplitPreview(FleetPanelSurface ui)
    {
        if (_splitDetailView != SplitDetailView.None)
            DrawSplitDetails(ui, SplitDetailsBounds);
        if (SplitPortVisible == 0) return;
        var bounds = SplitTableBounds;
        ui.Frame(bounds);
        var table = Inset(bounds, 3);

        var scrollBounds = new Rect(table.xMax - 13, table.y + SplitTableHeader, 12, SplitPortVisible * SplitPortRowHeight);
        if (_splitAssigned.Length > SplitPortVisible)
        {
            table.xMax = scrollBounds.x - 4;
            DrawScrollbar(scrollBounds, _splitAssigned.Length, SplitPortVisible, _splitPortOffset, offset => _splitPortOffset = offset);
        }
        float fleetColumn = table.x + table.width * .32f;
        float capacityColumn = table.x + table.width * .57f;
        const float rowControl = 28, margin = 10;
        var header = new Rect(table.x, table.y, table.width, SplitTableHeader - 1);
        ui.Draw(header, ControlFill);
        ui.Draw(new Rect(table.x + margin, header.y, fleetColumn - table.x - margin, header.height), Color.clear, "港口", 14, ink: Muted);
        ui.Draw(new Rect(fleetColumn, header.y, capacityColumn - fleetColumn - margin, header.height), Color.clear, "本队停泊", 14, ink: Muted, right: true);
        ui.Draw(new Rect(capacityColumn, header.y, table.xMax - capacityColumn - rowControl, header.height), Color.clear,
            "预计占用 / 容量上限", 14, ink: Muted, right: true);
        for (int i = 0; i < SplitPortVisible; i++)
        {
            var port = _splitAssigned[_splitPortOffset + i];
            bool selected = _splitDetailPort?.Load.Id == port.Load.Id, over = port.Balance < 0;
            var line = new Rect(table.x, table.y + SplitTableHeader + i * SplitPortRowHeight, table.width, SplitPortRowHeight - 2);
            ui.Draw(line, selected ? Active : Cell);
            if (selected) ui.Draw(new Rect(line.x, line.y, 3, line.height), Accent, raycast: false);
            bool center = port.Load.Id == _destination?.PortId;
            string name = DestinationName(port.Destination) + (center ? " · 中心港" : "");
            ui.Draw(new Rect(line.x + margin, line.y, fleetColumn - line.x - margin, line.height), Color.clear,
                name, 16, ink: center ? Accent : Ink, bold: center, raycast: false);
            ui.Draw(new Rect(fleetColumn, line.y, capacityColumn - fleetColumn - margin, line.height), Color.clear,
                $"{port.Departure.Count} 艘 · {port.AssignedTonnage:N0} 吨", 15, raycast: false, right: true);
            var usage = new Rect(capacityColumn, line.y + 1, line.xMax - capacityColumn - rowControl, line.height - 9);
            ui.Draw(usage, Color.clear, $"{port.ExpectedOccupancy:N0} / {port.Load.Capacity:N0} 吨"
                + (over ? $" · 超载 {-port.Balance:N0} 吨" : ""), 15, ink: over ? Officer : Ink, raycast: false, right: true);
            var bar = new Rect(usage.x + 5, line.yMax - 6, usage.width - 9, 3);
            ui.Draw(bar, Line, raycast: false);
            double fraction = port.Load.Capacity > 0 ? port.ExpectedOccupancy / port.Load.Capacity : over ? 1 : 0;
            if (fraction > 0)
                ui.Draw(new Rect(bar.x, bar.y, bar.width * (float)Math.Min(fraction, 1), bar.height), over ? Officer : Accent, raycast: false);
            ui.Draw(new Rect(line.xMax - rowControl, line.y, rowControl, line.height), Color.clear,
                selected ? "‹" : "›", 19, true, ink: Muted, raycast: false);
            _hits.Add(new Hit(line, Area.Control, port.Load.Id, () =>
            {
                if (selected) SelectSplitDetails(SplitDetailView.None);
                else SelectSplitDetails(SplitDetailView.Port, port);
            }));
        }
    }

    private void DrawSplitDetails(FleetPanelSurface ui, Rect bounds)
    {
        ui.Frame(bounds);
        const float headerHeight = 29, shipRowHeight = 29;
        var content = Inset(bounds, 5);
        var port = _splitDetailPort;
        string title = _splitDetailView switch
        {
            SplitDetailView.Port => $"{DestinationName(port!.Destination)} · {port.Load.Km:0.#} 公里",
            SplitDetailView.Waiting => "待执行舰艇",
            _ => "未安排舰艇"
        };
        ui.Draw(new Rect(content.x + 3, content.y, content.width - 40, headerHeight), Panel, title, 16, bold: true);
        Control(new Rect(content.xMax - 31, content.y, 31, 24), "×", () => SelectSplitDetails(SplitDetailView.None));
        float y = content.y + headerHeight;
        float width = content.width - (_splitVessels.Length > SplitVesselVisible ? 16 : 0);
        for (int i = 0; i < SplitVesselVisible && _splitVesselOffset + i < _splitVessels.Length; i++)
        {
            var vessel = _splitVessels[_splitVesselOffset + i];
            var line = new Rect(content.x, y + i * shipRowHeight, width, shipRowHeight - 3);
            ui.Draw(line, Cell);
            float nameWidth = line.width * (port == null ? .43f : .48f);
            float statusWidth = line.width * (port == null ? .57f : .29f);
            ui.Draw(new Rect(line.x + 3, line.y, nameWidth - 3, line.height), Color.clear, vessel.Name, 14, raycast: false);
            if (port != null)
                ui.Draw(new Rect(line.x + nameWidth, line.y, line.width - nameWidth - statusWidth, line.height), Color.clear,
                    vessel.Tonnage is { } tons ? $"{tons:N0} 吨" : "—", 14, ink: Muted, raycast: false, right: true);
            ui.Draw(new Rect(line.xMax - statusWidth + 4, line.y, statusWidth - 4, line.height), Color.clear,
                vessel.Status, 14, ink: Muted, raycast: false, right: true);
        }
        DrawScrollbar(new Rect(content.xMax - 12, y, 12, SplitVesselVisible * shipRowHeight),
            _splitVessels.Length, SplitVesselVisible, _splitVesselOffset, offset => _splitVesselOffset = offset);
        if (port == null) return;
        var load = port.Load;
        float foot = content.yMax - 53, half = content.width * .5f;
        ui.Draw(new Rect(content.x, foot, content.width, 1), Line, raycast: false);
        ui.Draw(new Rect(content.x, foot + 3, half, 23), Panel, $"在港 {load.Docked:N0} 吨", 14, ink: Muted);
        ui.Draw(new Rect(content.x + half, foot + 3, half, 23), Panel, $"在途 {load.Inbound:N0} 吨", 14, ink: Muted);
        ui.Draw(new Rect(content.x, foot + 26, half, 23), Panel, $"已预留 {load.Reserved:N0} 吨", 14, ink: Muted);
        ui.Draw(new Rect(content.x + half, foot + 26, half, 23), Panel, $"本次新增 {port.Added:N0} 吨", 14, ink: Accent);
    }
}
