using UnityEngine;
using static CampaignFleetManagement.FleetPanelInput;
using static CampaignFleetManagement.PortPickerUi;

namespace CampaignFleetManagement;

internal sealed partial class ConstructionPanel
{
    internal bool HasPointerGesture => _visible && CanUseMap() && (_press != null || _rightCaptured);
    internal bool ContainsPointer(Vector2 point) => _visible && CanUseMap() && Inside(point);

    internal BackStep? RightBackStep(Vector2? point)
    {
        if (!_visible || !_open || !CanUseMap() || (point is { } local && !BackBackground(local))) return null;
        if (HasOrder) return _portId != null ? new(BackToPortCandidates, true, _portId) : new(CancelFromPanel, true);
        if (HasAction) return new(CloseActions, true, _menu?.Id ?? _renameId);
        if (_sortMenuOpen) return new(CloseSortMenu, true);
        if (_typeMenu) return new(CloseTypeMenu, true);
        if (EditingText || _wasEditing) return new(EndSearchInput, true);
        if (_details.Bounds.HasValue) return new(_details.Disable);
        if (_selected.Count > 0) return new(ClearVesselSelection);
        return new(Toggle);
    }

    private bool BackBackground(Vector2 point)
    {
        var hit = HitAt(point);
        return (_panel.Contains(point) || _details.Contains(point))
            && (hit == null || hit.Key == "details-panel")
            && !OverInput(_surface?.Search, point) && !OverInput(_renameInput, point);
    }

    private void EndSearchInput()
    {
        _surface!.Search.DeactivateInputField();
        _wasEditing = false;
        _dirty = true;
    }

    private void CloseTypeMenu()
    {
        _typeMenu = false;
        _dirty = true;
    }

    private void BackToPortCandidates()
    {
        ClearPortPreview();
        _status = Text("请选择高亮的候选港。", "Choose a highlighted port.");
    }
}
