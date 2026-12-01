using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private static Rect RoleButton => new(CommandStrip.x + 698, CommandStrip.y + 3, 251, 31);
    // 浮层向左展开，给右侧在建舰名册留出空间。
    private const int RoleVisibleRows = 11;
    private const float RoleRowHeight = 31;
    private Rect RoleBounds;
    private FleetCommandScope? _roleSummaryScope;
    private FleetRolePreview? _rolePreview;
    private FleetRoleAction? _roleReview;
    private string _roleSummary = "职责", _roleMessage = "";
    private float _nextRoleRefresh;
    private int _roleOffset, _roleMaximumOffset;
    private bool RoleMenuOpen => _rolePreview != null;

    private sealed record RoleMenuRow(string Label, FleetRoleAction? Action = null, bool Enabled = false, bool Heading = false);

    private void RefreshRoleSummary()
    {
        if (!HasMoveCommand || PickingMovement) return;
        var scope = CommandScope();
        if (Time.unscaledTime < _nextRoleRefresh && _roleSummaryScope?.SameSelection(scope) == true) return;
        _nextRoleRefresh = Time.unscaledTime + 3f;
        _roleSummaryScope = scope;
        string label;
        try { label = "职责 · " + _controller.PreviewRoles(scope).Summary; }
        catch (Exception) { label = "职责"; }
        if (_roleSummary == label) return;
        _roleSummary = label;
        _dirty = true;
    }

    private void OpenRoleMenu()
    {
        if (!HasMoveCommand) return;
        if (RoleMenuOpen) { CloseRoleMenu(); return; }
        try
        {
            var preview = _controller.PreviewRoles(CommandScope());
            _rolePreview = preview;
            _roleSummary = "职责 · " + preview.Summary;
            _roleReview = null;
            _roleOffset = 0;
            _roleMessage = "";
            EndTextInput();
            CloseContext();
            CloseFleetManagement();
            CloseTypeMenu();
            _lastClick = null;
            _deselectAt = null;
            _dirty = true;
        }
        catch (Exception ex) { _controller.Report($"无法读取职责：{ex.Message}"); }
    }

    private void CloseRoleMenu()
    {
        if (!RoleMenuOpen) return;
        _rolePreview = null;
        _roleReview = null;
        _dirty = true;
    }

    private void ConfirmRole()
    {
        if (_rolePreview is not { } shown || _roleReview is not { } action) return;
        var scope = CommandScope();
        if (!ValidateRoleSelection(scope)) return;
        try
        {
            if (_controller.ConfirmRoleChange(shown, scope, action, out var current))
            {
                CloseRoleMenu();
                _roleSummaryScope = null;
                return;
            }
            _rolePreview = current;
            _roleSummary = "职责 · " + current.Summary;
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
        if (_rolePreview is not { } shown || shown.Scope.SameSelection(scope)) return true;
        // 名册自动移除最后一艘勾选舰时，默认命令范围会变为整队。旧确认必须在这里结束。
        CloseRoleMenu();
        _controller.Report("舰艇选区已变化，请重新打开职责。");
        return false;
    }

    private void ScrollRoles(int offset)
    {
        _roleOffset = Math.Clamp(offset, 0, _roleMaximumOffset);
        _dirty = true;
    }

    private void DrawRoleMenu()
    {
        if (_rolePreview is not { } preview) return;
        var ui = _surface!;
        var rows = _roleReview.HasValue ? null : RoleRows(preview);
        // 短名册只占用实际行高，长名册保留固定底边并在面板内滚动。
        float height = rows == null ? 360 : Math.Min(RoleVisibleRows, rows.Count) * RoleRowHeight + (_roleMessage.Length > 0 ? 82 : 49);
        float left = Roster.xMax + 10;
        var bounds = RoleBounds = new Rect(left, CommandStrip.y - height - 7, 1094 - left, height);
        ui.Frame(bounds);
        float x = bounds.x + 9, y = bounds.y + 7, width = bounds.width - 18;
        string scope = preview.Scope.WholeFleet ? "整队" : "所选";
        ui.Draw(new Rect(x, y, width - 38, 28), Panel, $"职责 · {scope} {preview.Scope.Members.Length} 艘", 17, bold: true);
        Control(new Rect(bounds.xMax - 41, y, 32, 28), "×", CloseRoleMenu);
        y += 34;

        if (_roleReview is { } action)
        {
            var role = action.Role;
            var targets = preview.Targets.Where(action.AppliesTo).ToArray();
            string range = RoleRange(targets, action.AtSea);
            int unchanged = targets.Sum(target => target.SelectedCount - target.ChangeCount(role));
            int skipped = preview.Targets.Where(action.Includes).Sum(target => target.SelectedCount) - targets.Sum(target => target.SelectedCount);
            ui.Draw(new Rect(x, y, width, 33), Cell, $"  {action.Area}职责 · {role.Name} · {range}", 17, bold: true);
            ui.Draw(new Rect(x, y + 39, width, 27), Panel, $"  已一致 {unchanged} 艘 · 跳过 {skipped} 艘", 15, ink: Muted);
            ui.Draw(new Rect(x, y + 73, width, 184), Cell, role.Description.Trim().Replace("\\n", "\n"), 16, wrap: true);
            Control(new Rect(bounds.xMax - 231, bounds.yMax - 40, 109, 31), "返回",
                () => { _roleReview = null; _roleMessage = ""; _roleOffset = 0; });
            Control(new Rect(bounds.xMax - 115, bounds.yMax - 40, 106, 31), "确认职责", ConfirmRole, active: true);
        }
        else if (rows != null)
        {
            _roleMaximumOffset = Math.Max(0, rows.Count - RoleVisibleRows);
            _roleOffset = Math.Clamp(_roleOffset, 0, _roleMaximumOffset);
            float contentWidth = width - (_roleMaximumOffset > 0 ? 17 : 0);
            for (int i = 0; i < RoleVisibleRows && i + _roleOffset < rows.Count; i++)
            {
                var row = rows[i + _roleOffset];
                float indent = row.Heading ? 0 : 14;
                var rect = new Rect(x + indent, y + i * RoleRowHeight, contentWidth - indent, RoleRowHeight - 3);
                if (row.Action is { } option)
                    Control(rect, row.Label, () => { _roleReview = option; _roleMessage = ""; }, enabled: row.Enabled,
                        id: $"role:{option.AtSea}:{option.Role.Submarine}:{option.Role.Index}");
                else ui.Draw(rect, row.Heading ? Cell : Panel, "  " + row.Label, 15, ink: row.Heading ? Accent : Muted, bold: row.Heading);
            }
            DrawScrollbar(new Rect(bounds.xMax - 21, y, 12, RoleVisibleRows * RoleRowHeight - 3),
                rows.Count, RoleVisibleRows, _roleOffset, ScrollRoles);
        }
        if (_roleMessage.Length > 0)
            ui.Draw(new Rect(x, bounds.yMax - (_roleReview.HasValue ? 77 : 40), width, 31), Panel, _roleMessage, 15, ink: Accent);
    }

    private static List<RoleMenuRow> RoleRows(FleetRolePreview preview)
    {
        var rows = new List<RoleMenuRow>();
        var targets = preview.Targets;
        foreach (var section in targets.Where(target => target.AtSea || target.PortId != null).GroupBy(target => target.AtSea))
        {
            bool atSea = section.Key;
            string title = atSea ? $"海上 · {section.Count(target => target.Members.Length > 0)} 支编队" : "在港";
            string duties = FleetRolePreview.DescribeRoles(section);
            rows.Add(new($"{title} · {section.Sum(target => target.SelectedCount)} 艘 · {duties}", Heading: true));

            // 只有未编组混选有必要区分潜艇的同名选项，单一舰种直接显示职责名。
            bool mixed = section.Select(target => target.Submarine).Distinct().Count() > 1;
            var roles = section.Where(target => target.Blocked == null)
                .SelectMany(target => target.Options.Select(index => new FleetRole(target.Submarine, index))).Distinct();
            foreach (var role in roles)
            {
                var action = new FleetRoleAction(atSea, role);
                var applicable = section.Where(action.AppliesTo).ToArray();
                string label = mixed && role.Submarine ? "潜艇 · " + role.Name : role.Name;
                rows.Add(new($"{label} · {RoleRange(applicable, atSea)}", action,
                    applicable.Any(target => target.ChangeCount(role) > 0)));
            }
            foreach (var target in section.Where(target => target.Blocked != null))
                rows.Add(new($"{target.Name} · {target.Blocked}"));
        }
        var blocked = targets.Where(target => !target.AtSea && target.PortId == null).ToArray();
        if (blocked.Length > 0) rows.Add(new($"位置待核对 · {blocked.Length} 艘", Heading: true));
        foreach (var target in blocked) rows.Add(new($"{target.Name} · {target.Blocked}"));
        return rows;
    }

    private static string RoleRange(FleetRoleTarget[] targets, bool atSea) => atSea
        ? $"{targets.Length} 支编队 / {targets.Sum(target => target.SelectedCount)} 艘"
        : $"{targets.Sum(target => target.SelectedCount)} 艘";
}
