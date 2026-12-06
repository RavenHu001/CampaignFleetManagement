using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private enum RoleGroupKind { AtSea, InPort, Unknown }

    private readonly record struct RoleGroupKey(RoleGroupKind Kind, string Id)
    {
        // 按原版特遣舰队 GUID 或港口 ID 分组。名称可能重复或改名，展开、双击定位和复核均使用分组 ID。
        internal static RoleGroupKey For(FleetRoleTarget target) => target.AtSea && target.Members.Length > 0
            ? new(RoleGroupKind.AtSea, target.Id)
            : target.PortId is { } port ? new(RoleGroupKind.InPort, port) : new(RoleGroupKind.Unknown, "");
    }

    private sealed record RoleGroup(RoleGroupKey Key, string Name, FleetRoleTarget[] Targets, string Detail);
    private sealed record RoleOverviewRow(string Title, string Detail, RoleGroup? Group = null, bool Heading = false);

    private readonly List<RoleGroup> _roleGroups = new();
    private readonly HashSet<RoleGroupKey> _expandedRoleGroups = new();
    private RoleGroupKey? _roleEditedGroup;
    private (RoleGroupKey Key, float Time)? _lastRoleGroupClick;
    private int _roleOverviewOffset, _roleOverviewMaximum;
    private const int VisibleRoleOverviewRows = 6;
    private const float RoleOverviewRowHeight = 43;

    // 总览展示所属常备舰队的全部编队与泊地。未编组没有常备舰队，只从勾选产生总览。
    // 实际写入范围来自 CommandScope，由批量或单组选项各自裁定。
    private FleetCommandScope RoleOverviewScope() => CurrentFleet is { } fleet
        ? new(fleet.Id, true, fleet.Members.ToArray()) : CommandScope();

    private void SetRoleOverview(FleetRolePreview preview)
    {
        var groups = new List<RoleGroup>();
        var vessels = _controller.Catalog.Vessels;
        foreach (var grouping in preview.Targets.GroupBy(RoleGroupKey.For))
        {
            var key = grouping.Key;
            var targets = grouping.ToArray();
            var first = targets[0];
            string name, detail;
            string role = FleetRolePreview.DescribeRoles(targets);
            int count = targets.Sum(target => target.SelectedCount);
            if (key.Kind == RoleGroupKind.AtSea)
            {
                name = $"特遣舰队 · {first.Name}";
                string? area = first.Members.Select(member => vessels.GetValueOrDefault(member.Id)?.SortData.Area)
                    .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                detail = $"{(preview.Scope.FleetId == null ? "所选" : "本队")} {count} / 编队 {first.Members.Length} 艘 · {role}";
                if (area != null) detail = $"{area} · {detail}";
            }
            else if (key.Kind == RoleGroupKind.InPort)
            {
                name = CampaignMap.PortsDb.PortById.TryGetValue(key.Id, out var port) && port ? port.Name : key.Id;
                detail = $"{count} 艘 · {role}";
            }
            else
            {
                name = "位置尚未确认";
                detail = $"{count} 艘";
            }
            groups.Add(new(key, name, targets, detail));
        }
        groups.Sort((a, b) =>
        {
            int category = a.Key.Kind.CompareTo(b.Key.Kind);
            return category == 0 ? StringComparer.CurrentCulture.Compare(a.Name, b.Name) : category;
        });
        _roleOverview = preview;
        _roleSummary = preview.Summary;
        _nextRoleRefresh = Time.unscaledTime + 3;
        _roleGroups.Clear();
        _roleGroups.AddRange(groups);
        _expandedRoleGroups.IntersectWith(_roleGroups.Select(group => group.Key));
        _dirty = true;
    }

    private void RefreshRoleOverview()
    {
        _nextRoleRefresh = Time.unscaledTime + 3;
        try { SetRoleOverview(_controller.PreviewRoles(RoleOverviewScope())); }
        catch (Exception ex) { _roleMessage = $"暂时无法刷新职责：{ex.Message}"; _dirty = true; }
    }

    private void BackToRoleOverview()
    {
        _roleEditedGroup = null;
        _rolePreview = null;
        _roleReview = null;
        _roleMessage = "";
        _roleSummaryScope = null;
        RefreshRoleOverview();
    }

    private void OpenRoleOptions(RoleGroup? group)
    {
        if (!ValidateRoleSelection(CommandScope())) return;
        var scope = CommandScope();
        if (group != null)
        {
            // 总览海上行可以展示原版编队的其他成员。逐组操作仍只取当前命令范围与该组的交集，
            // 原版海上整组约束会在生成预览时另行校验。
            var allowed = group.Targets.SelectMany(target => target.Members).Select(member => member.Id)
                .ToHashSet(StringComparer.Ordinal);
            var ids = scope.Members.Where(allowed.Contains).ToArray();
            if (ids.Length == 0)
            {
                _roleMessage = "当前勾选范围内没有该组舰艇。";
                _dirty = true;
                return;
            }
            scope = new(scope.FleetId, false, ids);
        }
        try
        {
            var preview = _controller.PreviewRoles(scope);
            // 打开选项前再检查舰艇分组。生成总览后可能发生进出港、拆队或合队。
            if (group != null && !preview.Targets.All(target => RoleGroupKey.For(target) == group.Key))
            {
                RefreshRoleOverview();
                _roleMessage = "舰艇所在编队或港口已变化，请重新选择。";
                return;
            }
            _roleEditedGroup = group?.Key;
            _rolePreview = preview;
            _roleReview = null;
            _roleOffset = 0;
            _roleMessage = "";
            _lastRoleGroupClick = null;
            _dirty = true;
        }
        catch (Exception ex) { _roleMessage = $"无法查看职责选项：{ex.Message}"; _dirty = true; }
    }

    private void ScrollRolePage(int step)
    {
        if (_rolePreview != null) ScrollRoles(_roleOffset + step);
        else SetRoleOverviewOffset(_roleOverviewOffset + step);
    }

    private void SetRoleOverviewOffset(int offset)
    {
        _roleOverviewOffset = Math.Clamp(offset, 0, _roleOverviewMaximum);
        _lastRoleGroupClick = null;
        _dirty = true;
    }

    private void DrawRoleOverview()
    {
        if (_roleOverview is not { } overview) return;
        var ui = _surface!;
        var body = CommandBody;
        DrawCommandPage("职责总览", overview.Scope.WholeFleet, overview.Scope.Members.Length, "勾选",
            _checked.Count > 0 ? $"{_checked.Count} 艘" : "整队范围", _roleMessage, "", null, false,
            hint: "双击编队或泊地定位 · 右键留白处返回");
        if (_roleGroups.Count == 0)
        {
            DrawCommandEmpty(body, "暂无舰艇职责", "舰艇状态更新后可查看海上编队或在港职责。");
            return;
        }

        var rows = BuildRoleOverviewRows();
        var selected = _roleMenuScope!.Members.ToHashSet(StringComparer.Ordinal);
        _roleOverviewMaximum = Math.Max(0, rows.Count - VisibleRoleOverviewRows);
        _roleOverviewOffset = Math.Clamp(_roleOverviewOffset, 0, _roleOverviewMaximum);
        const float scrollWidth = 12, scrollGap = 4;
        float listX = body.x + scrollWidth + scrollGap;
        float listWidth = body.xMax - listX;
        for (int i = 0; i < VisibleRoleOverviewRows && i + _roleOverviewOffset < rows.Count; i++)
        {
            var row = rows[i + _roleOverviewOffset];
            var rect = new Rect(listX, body.y + i * RoleOverviewRowHeight, listWidth, RoleOverviewRowHeight - 2);
            if (row.Group is { } group)
            {
                var fill = ui.DrawBackground(rect, Cell, "command.roles.group");
                bool expanded = _expandedRoleGroups.Contains(group.Key);
                var expand = new Rect(rect.x + 3, rect.y + 5, 29, rect.height - 10);
                Control(expand, "", () =>
                {
                    if (!_expandedRoleGroups.Add(group.Key)) _expandedRoleGroups.Remove(group.Key);
                    _lastRoleGroupClick = null;
                    _dirty = true;
                }, active: expanded, id: $"role-expand:{group.Key}");
                DrawRoleChevron(expand.center, expanded);
                bool known = group.Key.Kind != RoleGroupKind.Unknown;
                var label = new Rect(rect.x + 36, rect.y, rect.width - (known ? 126 : 36), rect.height);
                DrawRoleOverviewLabel(label, row, fill);
                if (known)
                {
                    _hits.Add(new Hit(label, Area.Control, $"role-locate:{group.Key}", () => ClickRoleGroup(group)));
                    bool canEdit = group.Targets.Any(target => target.Members.Any(member => selected.Contains(member.Id)));
                    var edit = new Rect(rect.xMax - 87, rect.y + 6, 84, rect.height - 12);
                    Control(edit, "调整职责", () => OpenRoleOptions(group), enabled: canEdit, id: $"role-edit:{group.Key}");
                }
            }
            else
            {
                var item = row.Heading ? rect : new Rect(rect.x + 43, rect.y, rect.width - 43, rect.height);
                DrawRoleOverviewLabel(item, row, row.Heading ? ControlFill : Panel);
            }
        }
        DrawScrollbar(new Rect(body.x, body.y, scrollWidth, VisibleRoleOverviewRows * RoleOverviewRowHeight),
            rows.Count, VisibleRoleOverviewRows, _roleOverviewOffset, SetRoleOverviewOffset);
        Control(new Rect(body.x, Roster.yMax - 41, 114, 31), "批量设置", () => OpenRoleOptions(null), id: "role-batch");
    }

    private void DrawRoleChevron(Vector2 center, bool expanded)
    {
        var ui = _surface!;
        if (Theme(expanded ? "icon.role.expanded" : "icon.role.collapsed") is { } graphic)
        {
            ui.Draw(new Rect(center.x - 6, center.y - 6, 12, 12), Color.white, raycast: false, graphic: graphic);
            return;
        }
        if (expanded)
        {
            var tip = center + new Vector2(0, 3);
            ui.MapSegment(center + new Vector2(-5, -2), tip, Accent);
            ui.MapSegment(tip, center + new Vector2(5, -2), Accent);
        }
        else
        {
            var tip = center + new Vector2(3, 0);
            ui.MapSegment(center + new Vector2(-2, -5), tip, Ink);
            ui.MapSegment(tip, center + new Vector2(-2, 5), Ink);
        }
    }

    private void DrawRoleOverviewLabel(Rect rect, RoleOverviewRow row, Color fill)
    {
        var ui = _surface!;
        if (row.Heading)
        {
            ui.DrawSkin(rect, fill, "command.roles.group", row.Title, 15, ink: Accent, bold: true, maxLines: 1);
            return;
        }
        if (row.Group == null) ui.DrawSkin(rect, fill, "command.roles.member");
        var title = new Rect(rect.x, rect.y + 2, rect.width, 20);
        var detail = new Rect(rect.x, rect.y + 22, rect.width, 17);
        if (ui.Draw(title, Color.clear, row.Title, 15, bold: row.Group != null, maxLines: 1)) AddTooltip(title, row.Title);
        if (ui.Draw(detail, Color.clear, row.Detail, 13, ink: Muted, maxLines: 1)) AddTooltip(detail, row.Detail);
    }

    private List<RoleOverviewRow> BuildRoleOverviewRows()
    {
        var rows = new List<RoleOverviewRow>();
        var scope = _roleOverview!.Scope.Members.ToHashSet(StringComparer.Ordinal);
        var vessels = _controller.Catalog.Vessels;
        var fleetNames = _controller.Fleets.ToDictionary(fleet => fleet.Id, fleet => fleet.Name, StringComparer.Ordinal);
        foreach (var section in _roleGroups.GroupBy(group => group.Key.Kind))
        {
            string title = section.Key switch
            {
                RoleGroupKind.AtSea => $"海上特遣舰队 · {section.Count()} 支",
                RoleGroupKind.InPort => $"在港泊地 · {section.Count()} 港",
                _ => "位置待确认"
            };
            rows.Add(new(title, "", Heading: true));
            foreach (var group in section)
            {
                rows.Add(new(group.Name, group.Detail, group));
                if (!_expandedRoleGroups.Contains(group.Key)) continue;
                foreach (var target in group.Targets)
                {
                    if (group.Key.Kind == RoleGroupKind.Unknown)
                        rows.Add(new(target.Name, target.Blocked ?? "状态待核对"));
                    else
                    {
                        if (target.Blocked != null) rows.Add(new("调整受限", target.Blocked));
                        foreach (var member in target.Members)
                        {
                            var ship = vessels.GetValueOrDefault(member.Id);
                            string affiliation = scope.Contains(member.Id) ? _roleOverview.Scope.FleetId == null ? "所选舰艇" : "本队"
                                : _controller.OwnerOf(member.Id) is { } owner ? fleetNames.GetValueOrDefault(owner) ?? "其他舰队" : "未编组";
                            string duty = new FleetRole(target.Submarine, member.Role).Name;
                            rows.Add(new(ship?.Name ?? target.Name, $"{affiliation} · {ship?.Type ?? "—"} · {duty}"));
                        }
                    }
                }
            }
        }
        return rows;
    }

    private void ClickRoleGroup(RoleGroup group)
    {
        float now = Time.unscaledTime;
        if (_lastRoleGroupClick is { } previous && previous.Key == group.Key && now - previous.Time <= .3f)
        {
            _lastRoleGroupClick = null;
            _controller.LocateRoleGroup(group.Targets[0]);
        }
        else _lastRoleGroupClick = (group.Key, now);
    }
}
