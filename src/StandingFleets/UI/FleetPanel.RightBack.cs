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
        if (TypeMenuOpen) return new(CloseTypeMenu, true, _fleet);
        if (EditingVessel) return new(CloseVesselEditor, true, _editedShip);
        if (_editor == Editor.Create) return new(CloseCreateEditor, true, _fleet);
        if (EditingText || _textWasFocused) return new(EndTextInput, true, _fleet);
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
        return (hit == null || hit.Id is "details-panel" or "fleet-management-panel")
            && !OverInput(_surface?.Name, point) && !OverInput(_surface?.Search, point);
    }

    private void BackToFleetManagement()
    {
        if (_fleetManagement is { } menu) ChangeFleetManagementStep(menu, FleetManagementStep.Menu);
    }
}
