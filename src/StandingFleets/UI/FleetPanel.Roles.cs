using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private const int RoleVisibleRows = 9;
    private const float RoleRowHeight = 25;
    private FleetCommandScope? _roleSummaryScope;
    private FleetCommandScope? _roleMenuScope;
    private FleetRolePreview? _roleOverview;
    private FleetRolePreview? _rolePreview;
    private FleetRoleAction? _roleReview;
    private string _roleSummary = "—", _roleMessage = "";
    private float _nextRoleRefresh;
    private int _roleOffset, _roleMaximumOffset;
    private bool RoleMenuOpen => _roleOverview != null;

    private sealed record RoleMenuRow(string Label, string Detail, FleetRoleAction? Action = null, bool Enabled = false, bool Heading = false);

    private void RefreshRoleSummary()
    {
        if (!HasMoveCommand || PickingMovement) return;
        if (RoleMenuOpen)
        {
            if (Time.unscaledTime >= _nextRoleRefresh && _rolePreview == null) RefreshRoleOverview();
            return;
        }
        var scope = CommandScope();
        if (Time.unscaledTime < _nextRoleRefresh && _roleSummaryScope?.SameSelection(scope) == true) return;
        _nextRoleRefresh = Time.unscaledTime + 3f;
        _roleSummaryScope = scope;
        string label;
        try { label = _controller.PreviewRoles(scope).Summary; }
        catch (Exception) { label = "—"; }
        if (_roleSummary == label) return;
        _roleSummary = label;
        _dirty = true;
    }

    private void OpenRoleMenu()
    {
        try
        {
            _roleMenuScope = CommandScope();
            var preview = _controller.PreviewRoles(RoleOverviewScope());
            SetRoleOverview(preview);
            _roleReview = null;
            _roleOffset = 0;
            _roleOverviewOffset = 0;
            _roleMessage = "";
            _dirty = true;
        }
        catch (Exception ex) { _controller.Report($"无法读取职责：{ex.Message}"); }
    }

    private void CloseRoleMenu()
    {
        if (!RoleMenuOpen) return;
        _roleOverview = null;
        _roleMenuScope = null;
        _roleSummaryScope = null;
        _roleGroups.Clear();
        _expandedRoleGroups.Clear();
        _lastRoleGroupClick = null;
        _roleEditedGroup = null;
        _rolePreview = null;
        _roleReview = null;
        _dirty = true;
    }

    private void ConfirmRole()
    {
        if (_rolePreview is not { } shown || _roleReview is not { } action) return;
        if (!ValidateRoleSelection(CommandScope())) return;
        // 逐组操作确认的是选项页记录的子集。用整队总览的范围替换它会扩大这次写入。
        var scope = shown.Scope;
        try
        {
            if (_controller.ConfirmRoleChange(shown, scope, action, out var current))
            {
                BackToRoleOverview();
                return;
            }
            if (_roleEditedGroup is { } group && !current.Targets.All(target => RoleGroupKey.For(target) == group))
            {
                BackToRoleOverview();
                _roleMessage = "舰艇所在编队或港口已变化，请重新选择。";
                return;
            }
            _rolePreview = current;
            _roleSummary = current.Summary;
            _roleMessage = "舰况或职责选项已变化，请核对后再次确认。";
            if (!current.Targets.Any(t => action.AppliesTo(t) && t.ChangeCount(action.Role) > 0)) _roleReview = null;
            _roleOffset = 0;
        }
        catch (Exception ex)
        {
            _roleReview = null;
            _roleMessage = $"无法确认职责：{ex.Message}";
        }
        _dirty = true;
    }

    private bool ValidateRoleSelection(FleetCommandScope scope)
    {
        if (_roleOverview == null || _roleMenuScope is { } opened && opened.SameSelection(scope)
            && _roleOverview.Scope.SameSelection(RoleOverviewScope())) return true;
        // 名册自动移除最后一艘勾选舰时，默认命令范围会变为整队。旧确认必须在这里结束。
        CloseCommand();
        _controller.Report("舰艇选区已变化，请重新打开职责。");
        return false;
    }

    private void ScrollRoles(int offset)
    {
        _roleOffset = Math.Clamp(offset, 0, _roleMaximumOffset);
        _dirty = true;
    }

    private void BackToRoleOptions()
    {
        _roleReview = null;
        _roleMessage = "";
        _dirty = true;
    }

    private void DrawRoleMenu()
    {
        if (_rolePreview is not { } preview)
        {
            DrawRoleOverview();
            return;
        }
        var ui = _surface!;
        var body = CommandBody;
        DrawCommandPage("设置职责", preview.Scope.WholeFleet, preview.Scope.Members.Length, "新职责",
            _roleReview is { } selected ? $"{selected.Area} · {selected.Role.Name}" : "待选",
            _roleMessage, "确认职责", ConfirmRole, _roleReview.HasValue);

        if (_roleReview is { } action)
        {
            var role = action.Role;
            var targets = preview.Targets.Where(action.AppliesTo).ToArray();
            int applicable = targets.Sum(target => target.SelectedCount);
            int changed = targets.Sum(target => target.ChangeCount(role));
            int skipped = preview.Targets.Where(action.Includes).Sum(target => target.SelectedCount) - applicable;
            float metricWidth = (body.width - 8) / 3;
            DrawCommandMetric(new Rect(body.x, body.y, metricWidth, 42), "将变更", $"{changed} 艘");
            DrawCommandMetric(new Rect(body.x + metricWidth + 4, body.y, metricWidth, 42), "已是该职责", $"{applicable - changed} 艘");
            DrawCommandMetric(new Rect(body.x + 2 * (metricWidth + 4), body.y, metricWidth, 42), "同区跳过", $"{skipped} 艘",
                caution: skipped > 0);
            ui.Draw(new Rect(body.x, body.y + 50, body.width, 25), ControlFill,
                $"{action.Area}职责 · 适用 {RoleRange(targets, action.AtSea)}", 14, bold: true);
            string description = role.Description.Trim().Replace("\\n", "\n");
            var descriptionBounds = new Rect(body.x, body.y + 78, body.width, body.height - 78);
            if (description.Length > 0)
                ui.Draw(descriptionBounds, Cell, description, 15, wrap: true);
            Control(new Rect(body.x, Roster.yMax - 41, 110, 31), "返回选项",
                BackToRoleOptions, id: "role-back");
            return;
        }

        var rows = RoleRows(preview);
        if (rows.Count == 0)
        {
            DrawCommandEmpty(body, "当前选区没有可用职责", "检查舰艇位置及编队范围。海上职责需要选中原版编队的所有成员。");
            Control(new Rect(body.x, Roster.yMax - 41, 110, 31), "返回总览", BackToRoleOverview, id: "role-overview");
            return;
        }

        ui.Draw(new Rect(body.x, body.y, body.width, 28), Panel, _roleEditedGroup is { } key
            ? (_roleGroups.FirstOrDefault(group => group.Key == key)?.Name ?? "选择职责") : "按位置批量设置职责",
            15, bold: true, maxLines: 1);
        Control(new Rect(body.x, Roster.yMax - 41, 110, 31), "返回总览", BackToRoleOverview, id: "role-overview");
        _roleMaximumOffset = Math.Max(0, rows.Count - RoleVisibleRows);
        _roleOffset = Math.Clamp(_roleOffset, 0, _roleMaximumOffset);
        float y = body.y + 34;
        float width = body.width - (_roleMaximumOffset > 0 ? 16 : 0);
        for (int i = 0; i < RoleVisibleRows && i + _roleOffset < rows.Count; i++)
        {
            var row = rows[i + _roleOffset];
            float indent = row.Heading ? 0 : 8;
            var rect = new Rect(body.x + indent, y + i * RoleRowHeight, width - indent, RoleRowHeight - 2);
            var fill = row.Heading ? ControlFill : row.Enabled ? Cell : Panel;
            ui.Draw(rect, fill);
            float labelWidth = rect.width * (row.Heading ? .34f : .42f);
            var labelBounds = new Rect(rect.x, rect.y, labelWidth, rect.height);
            var detailBounds = new Rect(rect.x + labelWidth, rect.y, rect.width - labelWidth, rect.height);
            if (ui.Draw(labelBounds, Color.clear, row.Label, 14,
                ink: row.Heading ? Accent : row.Enabled ? Ink : Muted, bold: row.Heading, maxLines: 1))
                AddTooltip(labelBounds, row.Label);
            if (ui.Draw(detailBounds, Color.clear, row.Detail, 13,
                ink: row.Action == null && !row.Heading ? Officer : Muted, maxLines: 1, right: true))
                AddTooltip(detailBounds, row.Detail);
            if (row.Action is { } option && row.Enabled)
                _hits.Add(new Hit(rect, Area.Control, $"role:{option.AtSea}:{option.Role.Submarine}:{option.Role.Index}",
                    () => { _roleReview = option; _roleMessage = ""; _dirty = true; }));
        }
        DrawScrollbar(new Rect(body.xMax - 12, y, 12, RoleVisibleRows * RoleRowHeight - 2),
            rows.Count, RoleVisibleRows, _roleOffset, ScrollRoles);
    }

    private static List<RoleMenuRow> RoleRows(FleetRolePreview preview)
    {
        var rows = new List<RoleMenuRow>();
        var targets = preview.Targets;
        foreach (var section in targets.Where(target => target.AtSea || target.PortId != null).GroupBy(target => target.AtSea).OrderBy(section => section.Key))
        {
            bool atSea = section.Key;
            string title = atSea ? $"海上 · {section.Count(target => target.Members.Length > 0)} 支编队" : "在港";
            string duties = FleetRolePreview.DescribeRoles(section);
            rows.Add(new(title, $"{section.Sum(target => target.SelectedCount)} 艘 · 当前 {duties}", Heading: true));

            // 只有未编组混选有必要区分潜艇的同名选项，单一舰种直接显示职责名。
            bool mixed = section.Select(target => target.Submarine).Distinct().Count() > 1;
            var roles = section.Where(target => target.Blocked == null)
                .SelectMany(target => target.Options.Select(index => new FleetRole(target.Submarine, index))).Distinct();
            foreach (var role in roles)
            {
                var action = new FleetRoleAction(atSea, role);
                var applicable = section.Where(action.AppliesTo).ToArray();
                string label = mixed && role.Submarine ? "潜艇 · " + role.Name : role.Name;
                bool changes = applicable.Any(target => target.ChangeCount(role) > 0);
                rows.Add(new(label, changes ? RoleRange(applicable, atSea) : "已是该职责", action, changes));
            }
            foreach (var target in section.Where(target => target.Blocked != null))
                rows.Add(new(target.Name, target.Blocked ?? "状态待核对"));
        }
        var blocked = targets.Where(target => !target.AtSea && target.PortId == null).ToArray();
        if (blocked.Length > 0) rows.Add(new("位置待核对", $"{blocked.Sum(target => target.SelectedCount)} 艘", Heading: true));
        foreach (var target in blocked) rows.Add(new(target.Name, target.Blocked ?? "状态待核对"));
        return rows;
    }

    private static string RoleRange(FleetRoleTarget[] targets, bool atSea) => atSea
        ? $"{targets.Length} 支编队 / {targets.Sum(target => target.SelectedCount)} 艘"
        : $"{targets.Sum(target => target.SelectedCount)} 艘";
}
