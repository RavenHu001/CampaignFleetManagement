using System.Linq;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    private enum FleetManagementStep { Menu, Rename, Disband, CancelOrder }

    // 保存舰队 ID 与发起位置，右键管理其他舰队时也保留左侧当前名册。
    private sealed record FleetManagement(string FleetId, Rect Anchor, bool OnCard, FleetManagementStep Step)
    {
        internal Rect Bounds
        {
            get
            {
                float height = Step switch
                {
                    FleetManagementStep.Menu => 149,
                    FleetManagementStep.Rename => 120,
                    FleetManagementStep.CancelOrder => 130,
                    _ => 110
                };
                const float cardMenuWidth = 310;
                return OnCard
                    ? new Rect(Mathf.Clamp(Anchor.center.x - cardMenuWidth / 2, 8, Width - cardMenuWidth - 8),
                        Anchor.y - height - 8, cardMenuWidth, height)
                    : new Rect(Anchor.x, Anchor.y, Anchor.width, height);
            }
        }
    }

    private FleetManagement? _fleetManagement;

    private void OpenFleetManagement(string fleetId, Rect? card = null)
    {
        if (!_controller.Fleets.Any(fleet => fleet.Id == fleetId)) return;
        CloseContext();
        CloseTypeMenu();
        EndTextInput();
        _editor = Editor.None;
        _lastClick = null;
        var anchor = card ?? ManagementBounds;
        if (card.HasValue) anchor.y = DockUiTop;
        _fleetManagement = new FleetManagement(fleetId, anchor,
            card.HasValue, FleetManagementStep.Menu);
        _dirty = true;
    }

    private void ChangeFleetManagementStep(FleetManagement menu, FleetManagementStep step, string name = "")
    {
        if (menu.Step == FleetManagementStep.Rename) EndTextInput();
        if (step == FleetManagementStep.Rename) _surface!.Name.text = name;
        _fleetManagement = menu with { Step = step };
        _dirty = true;
    }

    private void CloseFleetManagement()
    {
        if (_fleetManagement == null) return;
        if (_fleetManagement.Step == FleetManagementStep.Rename)
        {
            EndTextInput();
            _surface!.Name.gameObject.SetActive(false);
        }
        _fleetManagement = null;
        _dirty = true;
    }

    private void DrawFleetManagement()
    {
        if (_fleetManagement is not { } menu) return;
        var fleet = _controller.Fleets.FirstOrDefault(fleet => fleet.Id == menu.FleetId);
        if (fleet == null)
        {
            CloseFleetManagement();
            return;
        }

        var ui = _surface!;
        var box = menu.Bounds;
        // 射线层拦截外部点按，使关闭子窗的点击不会同时触发原版控件。
        ui.Draw(new Rect(0, 0, Width, Height), Color.clear);
        _hits.Add(new Hit(box, Area.Control, "fleet-management-panel", null));
        if (menu.Step == FleetManagementStep.Rename)
        {
            var layout = ui.RenameDialog(box, $"重命名舰队 · {fleet.Name}");
            Control(layout.Save, "保存名称", () =>
            {
                if (_controller.Rename(fleet.Id, ui.Name.text)) CloseFleetManagement();
            }, active: true);
            Control(layout.Cancel, "取消", () => ChangeFleetManagementStep(menu, FleetManagementStep.Menu));
            ui.Input(ui.Name, layout.Field, "input.rename.background");
            return;
        }

        var fill = ui.Frame(box, menu.Step == FleetManagementStep.Menu ? "panel.menu" : "panel.dialog") ? Color.clear : Panel;
        float x = box.x + 9, width = box.width - 18;
        ui.Draw(new Rect(x, box.y + 4, width, 29), fill, fleet.Name, 17, bold: true);
        if (menu.Step == FleetManagementStep.Menu)
        {
            Control(new Rect(x, box.y + 35, width, 32), "重命名舰队…",
                () => ChangeFleetManagementStep(menu, FleetManagementStep.Rename, fleet.Name));
            Control(new Rect(x, box.y + 71, width, 32), "撤销命令…",
                () => ChangeFleetManagementStep(menu, FleetManagementStep.CancelOrder),
                enabled: _controller.HasFleetOrder(fleet));
            Control(new Rect(x, box.y + 107, width, 32), "解散舰队…",
                () => ChangeFleetManagementStep(menu, FleetManagementStep.Disband), caution: true);
            return;
        }

        bool disband = menu.Step == FleetManagementStep.Disband;
        ui.Draw(new Rect(x, box.y + 35, width, disband ? 29 : 44), fill,
            disband ? $"解散后，{fleet.Members.Count} 艘舰艇将移入未编组。" : "撤销整队目标及待令，并让执行整队航程的舰艇就地停驻？",
            15, wrap: !disband);
        float half = (width - 6) / 2;
        Control(new Rect(x, box.yMax - 40, half, 32), disband ? "确认解散" : "撤销命令", () =>
        {
            bool changed = disband ? _controller.Disband(fleet.Id) : _controller.CancelFleetOrder(fleet.Id);
            if (!changed) return;
            CloseFleetManagement();
            if (disband && _fleet == fleet.Id) Select(null);
        }, caution: disband);
        Control(new Rect(x + half + 6, box.yMax - 40, half, 32), "取消",
            () => ChangeFleetManagementStep(menu, FleetManagementStep.Menu));
    }
}
