using System;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private enum FleetCommand { None, Move, SplitReturn, Roles }
    // 活动页与可执行预览独立。换到空舰队或未编组池时仍保留命令种类，
    // StartCommand 只在新对象有合法选区时建立选点状态或职责预览。
    private FleetCommand ActiveCommand { get; set; }
    internal bool CommandOpen => ActiveCommand != FleetCommand.None;

    private Vector2? _commandPress;
    private Hit? _commandButton;

    private static Rect CommandBody => new(Roster.x + 10, Roster.y + 76, Roster.width - 20, 266);

    // 智能归港始终以整队分配港容。移动和职责则沿用当前舰艇勾选。
    private FleetCommandScope CommandScopeFor(FleetCommand command) => command == FleetCommand.SplitReturn && CurrentFleet is { } fleet
        ? new(fleet.Id, true, fleet.Members.ToArray()) : CommandScope();

    private bool CanUseCommand(FleetCommand command) => HasMoveCommand
        && (command != FleetCommand.SplitReturn || CurrentFleet != null);

    private void ToggleCommand(FleetCommand command)
    {
        if (ActiveCommand == command)
        {
            CloseCommand();
            return;
        }
        if (!CanUseCommand(command)) return;
        CloseCommand();
        CloseContext();
        CloseFleetManagement();
        CloseSortMenu();
        CloseTypeMenu();
        ClosePortMenu();
        EndTextInput();
        _lastClick = null;
        if (command == FleetCommand.SplitReturn)
        {
            // 从命令栏重新进入时取默认值。只换舰队时走 SelectCommandFleet，沿用当前设置。
            _splitRange = 500;
            _splitStrategy = SplitReturnStrategy.Concentrate;
        }
        StartCommand(command);
    }

    private void SelectCommandFleet(string? id)
    {
        var command = ActiveCommand;
        // Select 先关闭旧命令，销毁旧航点、路线和确认状态，再切换到新舰队的选区。
        // 留下的只有命令种类与智能归港的半径、策略，舰艇和目的地都要重新解析。
        Select(id);
        if (command != FleetCommand.Roles) RefreshRoleSummary();
        StartCommand(command);
    }

    private void StartCommand(FleetCommand command)
    {
        ActiveCommand = command;
        _dirty = true;
        if (!CanUseCommand(command)) return;
        switch (command)
        {
            case FleetCommand.Move: BeginMovement(CommandScopeFor(command)); break;
            case FleetCommand.SplitReturn: BeginSplitReturn(); break;
            case FleetCommand.Roles: OpenRoleMenu(); break;
        }
    }

    private void CloseCommand()
    {
        if (CommandOpen) _dirty = true;
        ActiveCommand = FleetCommand.None;
        if (PickingMovement) EndMovement();
        if (RoleMenuOpen) CloseRoleMenu();
        ClearCommandPress();
    }

    private void ClearCommandPress()
    {
        _commandPress = null;
        _commandButton = null;
    }

    private void ValidateOpenCommand()
    {
        // 刷新名册可能移走成员，甚至让部分选区退回整队默认值。旧预览只允许用于原选区。
        // 一个暂时不可用的命令页则可在舰况恢复后，直接为相同舰队建立首个预览。
        if (RoleMenuOpen) ValidateRoleSelection(CommandScope());
        else if (PickingMovement && !new FleetCommandScope(_fleet, _moveWhole, _moveIds!).SameSelection(CommandScopeFor(ActiveCommand)))
        {
            CloseCommand();
            _controller.Report("舰艇选区已变化，请重新打开命令。");
        }
        else if (CommandOpen && !PickingMovement && CanUseCommand(ActiveCommand)) StartCommand(ActiveCommand);
    }

    private void DrawUnavailableCommand()
    {
        var (title, field) = ActiveCommand switch
        {
            FleetCommand.SplitReturn => ("智能归港", "中心港"),
            FleetCommand.Roles => ("职责总览", "勾选"),
            _ => ("移动舰队", "目的地")
        };
        var scope = CommandScopeFor(ActiveCommand);
        DrawCommandPage(title, scope.WholeFleet, scope.Members.Length, field, "—", "", "", null, false);
        if (CurrentFleet == null)
            DrawCommandEmpty(CommandBody, "未编组舰艇", ActiveCommand == FleetCommand.SplitReturn
                ? "切换到有成员的舰队继续智能归港。" : "可切换到其他舰队，或退出命令后从名册勾选舰艇。");
        else if (scope.Members.Length == 0)
            DrawCommandEmpty(CommandBody, "当前舰队没有舰艇", "切换到有成员的舰队继续。");
        else
            DrawCommandEmpty(CommandBody, "职责暂不可用", "舰艇状态更新后可重试。");
    }

    private void DrawCommandPage(string title, bool whole, int count, string fieldLabel, string fieldValue,
        string message, string confirmLabel, Action? confirm, bool enabled,
        string hint = "右键留白处返回上一级 · 取消退出命令")
    {
        // 三个命令页都占用名册的位置和同一套标题、范围、正文及底栏坐标。
        // 子页更换内容时沿用这些锚点，反馈和确认按钮各占固定槽位。
        var ui = _surface!;
        var fill = ui.Frame(Roster, "command.page") ? Color.clear : Panel;
        ui.DrawFleetFilterStrip(Roster, ViewFilter);
        var body = CommandBody;
        var titleRect = new Rect(body.x, Roster.y + 6, 137, 29);
        ui.Draw(titleRect, fill, title, 19, ink: Accent, bold: true);
        var nameRect = new Rect(titleRect.xMax + 4, titleRect.y, body.xMax - titleRect.xMax - 4, titleRect.height);
        string fleetName = CurrentFleet?.Name ?? "未编组";
        if (ui.Draw(nameRect, fill, fleetName, 17, bold: true, maxLines: 1)) AddTooltip(nameRect, fleetName);

        var scope = new Rect(body.x, Roster.y + 40, 138, 26);
        DrawStatus(scope, "范围", $"{(whole ? "整队" : "所选")} {count} 艘");
        DrawStatus(new Rect(scope.xMax + 4, scope.y, body.xMax - scope.xMax - 4, scope.height), fieldLabel, fieldValue);
        ui.Draw(new Rect(body.x, body.y - 5, body.width, 1), Line, raycast: false);

        var footer = new Rect(body.x, body.yMax + 5, body.width, 27);
        if (message.Length > 0)
        {
            if (ui.Draw(footer, fill, message, 14, ink: Officer, maxLines: 1)) AddTooltip(footer, message);
        }
        else
        {
            ui.Draw(footer, fill, hint, 13, ink: Muted);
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
        var graphic = Theme("command.empty.background");
        if (graphic.HasValue)
            ui.Draw(new Rect(body.x, body.y, body.width, 87), Color.white, raycast: false, graphic: graphic);
        ui.Draw(new Rect(body.x, body.y, body.width, 37), graphic.HasValue ? Color.clear : Cell, title, 16, bold: true);
        ui.Draw(new Rect(body.x, body.y + 39, body.width, 48), graphic.HasValue ? Color.clear : Panel,
            description, 14, ink: Muted, wrap: true);
    }

    private void DrawCommandMetric(Rect box, string label, string value, Action? click = null,
        bool active = false, bool caution = false)
    {
        var ui = _surface!;
        var fill = active ? Active : Cell;
        ui.Draw(box, active ? Accent : Line);
        string state = caution ? "warning" : active ? "active" : "normal";
        fill = ui.DrawBackground(Inset(box, 1), fill, "command.metric.background." + state);
        ui.Draw(new Rect(box.x + 3, box.y + 2, box.width - 6, 16), fill, label, 12, ink: Muted);
        ui.Draw(new Rect(box.x + 3, box.y + 17, box.width - 6, 21), fill, value, 16,
            ink: caution ? Officer : Ink, bold: true, maxLines: 1);
        if (click != null) _hits.Add(new Hit(box, Area.Control, label, click));
    }
}
