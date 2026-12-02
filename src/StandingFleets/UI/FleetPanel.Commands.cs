using System;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private enum FleetCommand { None, Move, SplitReturn, Roles }
    private FleetCommand ActiveCommand => _splitPicking ? FleetCommand.SplitReturn : PickingMovement ? FleetCommand.Move
        : RoleMenuOpen ? FleetCommand.Roles : FleetCommand.None;
    internal bool CommandOpen => ActiveCommand != FleetCommand.None;

    private Vector2? _commandPress, _commandRightPress;
    private Hit? _commandButton;

    private static Rect CommandBody => new(Roster.x + 10, Roster.y + 76, Roster.width - 20, 266);

    private FleetCommandScope CommandScopeFor(FleetCommand command) => command == FleetCommand.SplitReturn && CurrentFleet is { } fleet
        ? new(fleet.Id, true, fleet.Members.ToArray()) : CommandScope();

    private void ToggleCommand(FleetCommand command)
    {
        var previous = ActiveCommand;
        if (previous == command)
        {
            CloseCommand();
            return;
        }
        if (!HasMoveCommand || (command == FleetCommand.SplitReturn && CurrentFleet == null)) return;
        CloseCommand();
        CloseContext();
        CloseFleetManagement();
        CloseSortMenu();
        CloseTypeMenu();
        EndTextInput();
        _lastClick = null;
        _deselectAt = null;
        switch (command)
        {
            case FleetCommand.Move: BeginMovement(CommandScopeFor(command)); break;
            case FleetCommand.SplitReturn: BeginSplitReturn(); break;
            case FleetCommand.Roles: OpenRoleMenu(); break;
        }
    }

    private void CloseCommand()
    {
        if (PickingMovement) EndMovement();
        if (RoleMenuOpen) CloseRoleMenu();
        ClearCommandPress();
        _commandRightPress = null;
    }

    private void ClearCommandPress()
    {
        _commandPress = null;
        _commandButton = null;
    }

    private void ValidateOpenCommand()
    {
        if (RoleMenuOpen) ValidateRoleSelection(CommandScope());
        else if (PickingMovement && !new FleetCommandScope(_fleet, _moveWhole, _moveIds!).SameSelection(CommandScopeFor(ActiveCommand)))
        {
            CloseCommand();
            _controller.Report("舰艇选区已变化，请重新打开命令。");
        }
    }

    private void DrawCommandPage(string title, bool whole, int count, string fieldLabel, string fieldValue,
        string message, string confirmLabel, Action? confirm, bool enabled,
        string hint = "右键空白地图或再点当前命令退出")
    {
        var ui = _surface!;
        ui.Frame(Roster);
        ui.DrawFleetFilterStrip(Roster, ViewFilter);
        var body = CommandBody;
        var titleRect = new Rect(body.x, Roster.y + 6, 137, 29);
        ui.Draw(titleRect, Panel, title, 19, ink: Accent, bold: true);
        var nameRect = new Rect(titleRect.xMax + 4, titleRect.y, body.xMax - titleRect.xMax - 4, titleRect.height);
        string fleetName = CurrentFleet?.Name ?? "未编组";
        if (ui.Draw(nameRect, Panel, fleetName, 17, bold: true, maxLines: 1)) AddTooltip(nameRect, fleetName);

        var scope = new Rect(body.x, Roster.y + 40, 138, 26);
        DrawStatus(scope, "范围", $"{(whole ? "整队" : "所选")} {count} 艘");
        DrawStatus(new Rect(scope.xMax + 4, scope.y, body.xMax - scope.xMax - 4, scope.height), fieldLabel, fieldValue);
        ui.Draw(new Rect(body.x, body.y - 5, body.width, 1), Line, raycast: false);

        var footer = new Rect(body.x, body.yMax + 5, body.width, 27);
        if (message.Length > 0)
        {
            if (ui.Draw(footer, Panel, message, 14, ink: Officer, maxLines: 1)) AddTooltip(footer, message);
        }
        else
        {
            ui.Draw(footer, Panel, hint, 13, ink: Muted);
        }

        float y = Roster.yMax - 41;
        Control(new Rect(body.xMax - 230, y, 115, 31), "取消", CloseCommand, id: "command-cancel");
        if (confirm != null)
            Control(new Rect(body.xMax - 109, y, 109, 31), confirmLabel, confirm,
                active: enabled, enabled: enabled, id: "command-confirm");
    }

    private void DrawCommandEmpty(Rect body, string title, string description)
    {
        var ui = _surface!;
        ui.Draw(new Rect(body.x, body.y, body.width, 37), Cell, title, 16, bold: true);
        ui.Draw(new Rect(body.x, body.y + 39, body.width, 48), Panel, description, 14, ink: Muted, wrap: true);
    }

    private void DrawCommandMetric(Rect box, string label, string value, Action? click = null,
        bool active = false, bool caution = false)
    {
        var ui = _surface!;
        var fill = active ? Active : Cell;
        ui.Draw(box, active ? Accent : Line);
        ui.Draw(Inset(box, 1), fill);
        ui.Draw(new Rect(box.x + 3, box.y + 2, box.width - 6, 16), fill, label, 12, ink: Muted);
        ui.Draw(new Rect(box.x + 3, box.y + 17, box.width - 6, 21), fill, value, 16,
            ink: caution ? Officer : Ink, bold: true, maxLines: 1);
        if (click != null) _hits.Add(new Hit(box, Area.Control, label, click));
    }
}
