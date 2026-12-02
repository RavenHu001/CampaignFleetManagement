using UnityEngine;
using static CampaignFleetManagement.FleetPanelInput;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    internal bool HasPointerGesture => _captured || _rightCaptured || _commandPress != null;
    internal bool ContainsPointer(Vector2 point) => Inside(point);

    internal BackStep? RightBackStep(Vector2? point)
    {
        if (point is { } local && !BackBackground(local)) return null;

        // 此处只描述当前最深的一层，交给共享输入入口在松手时执行。
        // 命令页逐层退掉复核、明细和选点。退出整条命令后，原名册的勾选才参与下一次回退。
        if (CommandOpen)
        {
            if (_splitConfirming) return new(CancelSplitConfirmation, true, _fleet);
            if (_splitDetailView != SplitDetailView.None) return new(BackToSplitPorts, true, _fleet);
            if (_splitPicking && _destination != null) return new(ClearSplitPreview, true, _fleet);
            if (PickingMovement && _destination != null) return new(ClearMovePreview, true, _fleet);
            if (_roleReview.HasValue) return new(BackToRoleOptions, true, _fleet);
            if (_rolePreview != null) return new(BackToRoleOverview, true, _fleet);
            return new(CloseCommand, true, _fleet);
        }

        if (_context != null) return new(CloseContext, true, _context.ShipId);
        if (_fleetManagement is { } management)
            return management.Step == FleetManagementStep.Menu ? new(CloseFleetManagement, true, management.FleetId)
                : new(BackToFleetManagement, true, management.FleetId);
        if (_sortMenuOpen) return new(CloseSortMenu, true, _fleet);
        if (_portMenu.Open) return new(ClosePortMenu, true, _fleet);
        if (TypeMenuOpen) return new(CloseTypeMenu, true, _fleet);
        if (EditingVessel) return new(CloseVesselEditor, true, _editedShip);
        if (_editor == Editor.Create) return new(CloseCreateEditor, true, _fleet);
        if (EditingText || _textWasFocused) return new(EndTextInput, true, _fleet);
        // 详情属于当前单选的子层。先退详情，再清勾选，最后收起包含该选区的名册。
        if (_details.Bounds.HasValue) return new(_details.Disable, Scope: _fleet);
        if (_checked.Count > 0) return new(ClearVesselSelection, Scope: _fleet);
        return _expanded ? new(DeselectFleet, Scope: _fleet) : null;
    }

    private bool BackBackground(Vector2 point)
    {
        if (!(Roster.Contains(point) && (CommandOpen || _expanded)
            || _editor == Editor.Create && Creation.Contains(point)
            || _details.Contains(point)
            || _fleetManagement?.Bounds.Contains(point) == true)) return false;
        var hit = HitAt(point);
        // 详情与管理窗口会登记整块背景作为输入屏障。其子按钮仍由更靠后的命中项覆盖，
        // TMP 输入框则单独检测，因为它们通过 Unity EventSystem 接收点击。
        return (hit == null || hit.Id is "details-panel" or "fleet-management-panel" or "port-menu")
            && !OverInput(_surface?.Name, point) && !OverInput(_surface?.Search, point);
    }

    private void BackToFleetManagement()
    {
        if (_fleetManagement is { } menu) ChangeFleetManagementStep(menu, FleetManagementStep.Menu);
    }
}
