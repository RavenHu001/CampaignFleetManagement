using System;
using System.Linq;
using Il2Cpp;
using Il2CppTMPro;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;
using static CampaignFleetManagement.PortPickerUi;

namespace CampaignFleetManagement;

internal sealed partial class ConstructionPanel
{
    private sealed record VesselMenu(string Id, string[] Selected, Rect Bounds, bool MultipleSelected);

    private VesselMenu? _menu;
    private CampaignVessels.ScrapReview? _scrap;
    private string? _renameId;
    private TMP_InputField? _renameInput;
    private bool _focusRename;
    private int _scrapOffset;
    private const int ScrapVisibleRows = 10;

    private bool EditingAction => _renameId != null || _scrap != null;
    private bool HasAction => _menu != null || EditingAction;
    private Rect RenameBounds => new(_panel.x + 10, _panel.y + 108, _panel.width - 20, 120);

    private void OpenVesselMenu(string id, Vector2 at)
    {
        if (!_open || HasOrder || EditingAction || _filtered.FirstOrDefault(row => row.Id == id) is not { } clicked)
            return;
        // 右键未勾选行时切成单选。右键多选中的一行时，批量操作仍只作用于该行的同类舰艇。
        if (!_selected.Contains(id)) SelectRow(id, false, false);
        var selected = _filtered.Where(row => _selected.Contains(row.Id) && row.Submarine == clicked.Submarine)
            .Select(row => row.Id).ToArray();
        bool multipleSelected = _selected.Count > 1;
        const float width = 252;
        float height = 37 + (multipleSelected ? 2 : 3) * 33;
        var bounds = new Rect(Math.Clamp(at.x, _panel.x + 6, _panel.xMax - width - 6),
            Math.Clamp(at.y, _panel.y + 106, _panel.yMax - height - 6), width, height);
        _surface!.Search.DeactivateInputField();
        _typeMenu = false;
        _status = "";
        _menu = new VesselMenu(id, selected, bounds, multipleSelected);
        _dirty = true;
    }

    private void DrawVesselMenu()
    {
        if (_menu is not { } menu || _filtered.FirstOrDefault(row => row.Id == menu.Id) is not { } clicked) return;
        var selected = _filtered.Where(row => menu.Selected.Contains(row.Id)).ToArray();
        // 右键舰艇的状态决定菜单动作。混合状态的水面舰选区只处理需要切换的舰艇。
        var pauseScope = clicked.Submarine ? new[] { clicked } : selected;
        bool pause = !clicked.Paused;
        var pauseTargets = pauseScope.Where(row => row.Paused != pause).Select(row => row.Id).ToArray();
        var scrap = selected.Where(row => row.CanScrap).Select(row => row.Id).ToArray();
        var bounds = menu.Bounds;
        var fill = _surface!.Frame(bounds, "panel.menu") ? Color.clear : Panel;
        _surface.Draw(new Rect(bounds.x + 7, bounds.y + 3, bounds.width - 14, 29), fill,
            clicked.Name, 16, bold: true);
        _hits.Add(new Hit("vessel-menu", bounds, null));
        Rect Item(int index) => new(bounds.x + 7, bounds.y + 34 + index * 33, bounds.width - 14, 29);
        int item = 0;
        if (!menu.MultipleSelected)
            Button("rename-vessel", Item(item++), Text("重命名舰船…", "Rename vessel…"), () => BeginRename(clicked.Id));
        var label = pause ? Text($"暂停建造 ({pauseTargets.Length})", $"Pause construction ({pauseTargets.Length})")
            : Text($"继续建造 ({pauseTargets.Length})", $"Resume construction ({pauseTargets.Length})");
        Button(pause ? "pause-vessels" : "resume-vessels", Item(item++), label,
            () => SetPaused(pauseTargets, pause));
        var scrapLabel = menu.MultipleSelected ? Text($"报废舰艇 ({scrap.Length})", $"Scrap vessels ({scrap.Length})")
            : Text("报废舰艇", "Scrap vessel");
        Button("scrap-vessels", Item(item), scrapLabel,
            () => BeginScrap(scrap), enabled: scrap.Length > 0, danger: true);
    }

    private void CloseActions()
    {
        if (!HasAction) return;
        _menu = null;
        _renameId = null;
        _scrap = null;
        _focusRename = false;
        _status = "";
        if (_renameInput)
        {
            _renameInput!.DeactivateInputField();
            _renameInput.gameObject.SetActive(false);
        }
        _dirty = true;
    }

    private bool ResolveTargets(string[] ids, out CampaignController campaign, out Player player, out VesselEntity[] vessels)
    {
        campaign = CampaignController.Instance;
        player = G.ui?.GetPlayer()!;
        vessels = Array.Empty<VesselEntity>();
        if (!_open || !_visible || HasOrder || campaign is null || player is null || !SameContext(campaign, player))
            return false;
        if (ConstructionVessels.Resolve(campaign.CampaignData, player, ids) is { } current)
        {
            vessels = current;
            return true;
        }
        CloseActions();
        _status = Text("在建舰艇已变化，请重新选择。", "Construction has changed. Select vessels again.");
        Refresh(player);
        _dirty = true;
        return false;
    }

    private void SetPaused(string[] ids, bool paused)
    {
        if (!ResolveTargets(ids, out _, out var player, out var vessels)) return;
        CloseActions();
        int changed = 0;
        foreach (var vessel in vessels)
        {
            if (vessel.isBuildingPaused == paused) continue;
            // 原版在建分支只切换暂停标记。工期进度、完工港和其他状态由战役数据继续维护。
            vessel.isBuildingPaused = paused;
            if (vessel.isBuildingPaused == paused) changed++;
        }
        _status = paused ? Text($"已暂停 {changed} 艘的建造。", $"Paused construction of {changed} vessels.")
            : Text($"已恢复 {changed} 艘的建造。", $"Resumed construction of {changed} vessels.");
        RefreshAfterAction(player);
    }

    private void BeginRename(string id)
    {
        if (_selected.Count != 1 || _selected[0] != id || !ResolveTargets(new[] { id }, out _, out _, out var vessels)) return;
        CloseActions();
        _renameId = id;
        if (!_renameInput)
            _renameInput = _surface!.MakeInput("ConstructionName", Text("输入舰名", "Enter vessel name"), "input.rename.background");
        _renameInput!.text = vessels[0].vesselName ?? "";
        _focusRename = true;
        _status = "";
        _dirty = true;
    }

    private void ConfirmRename()
    {
        if (_renameId is not { } id || !_renameInput) return;
        var name = _renameInput!.text.Trim();
        if (name.Length == 0)
        {
            _status = Text("请输入舰名。", "Enter a vessel name.");
            _dirty = true;
            return;
        }
        if (!ResolveTargets(new[] { id }, out _, out var player, out var vessels)) return;
        var vessel = vessels[0];
        CloseActions();
        if (vessel.TryCast<Ship>() is { } ship) ship.SetShipName(name);
        else vessel.Cast<Submarine>().SetSubmarineName(name);
        _status = Text($"舰名 · {vessel.vesselName}", $"Vessel name · {vessel.vesselName}");
        RefreshAfterAction(player);
    }

    private void BeginScrap(string[] ids)
    {
        if (!ResolveTargets(ids, out _, out _, out var vessels)) return;
        CloseActions();
        if (vessels.Any(vessel => !ConstructionVessels.CanScrap(vessel)))
        {
            _status = Text("可报废的舰艇已变化，请重新选择。", "Scrap eligibility changed. Select vessels again.");
            return;
        }
        _scrap = new CampaignVessels.ScrapReview(ids, vessels.Select(vessel => vessel.vesselName ?? "—").ToArray());
        _scrapOffset = 0;
        _status = "";
        _dirty = true;
    }

    private void ConfirmScrap()
    {
        if (_scrap is not { } request || !ResolveTargets(request.Ids, out var campaign, out var player, out var vessels))
            return;
        CloseActions();
        if (vessels.Any(vessel => !ConstructionVessels.CanScrap(vessel)) || !request.Matches(vessels))
        {
            _status = Text("待报废的舰艇已变化，请重新确认。", "The vessels to scrap changed. Review the selection again.");
            RefreshAfterAction(player);
            return;
        }

        int scrapped = CampaignVessels.Scrap(campaign, vessels,
            error => _mod.LoggerInstance.Warning($"Construction scrap: {error}"));
        _status = Text($"已报废 {scrapped}/{vessels.Length} 艘。", $"Scrapped {scrapped}/{vessels.Length} vessels.");
        RefreshAfterAction(player);
    }

    private void RefreshAfterAction(Player player)
    {
        Refresh(player);
        G.ui.CountryInfo?.Refresh();
        _dirty = true;
    }

    private void DrawRenameOverlay()
    {
        if (_renameId is not { } id || _rows.FirstOrDefault(row => row.Id == id) is not { } row) return;
        var ui = _surface!;
        var bounds = RenameBounds;
        var layout = ui.RenameDialog(bounds, Text($"更改舰名 · {row.Name}", $"Rename vessel · {row.Name}"));
        _hits.Add(new Hit("rename-overlay", bounds, null));
        Button("confirm-action", layout.Save, Text("保存舰名", "Save name"), ConfirmRename);
        Button("cancel-action", layout.Cancel, Text("取消", "Cancel"), CloseActions);
        ui.Input(_renameInput!, layout.Field);
        if (_focusRename)
        {
            _focusRename = false;
            _renameInput!.ActivateInputField();
        }
    }

    private void DrawScrapReview(float x, float y, float width)
    {
        var ui = _surface!;
        var scrap = _scrap!;
        var bounds = new Rect(x - 3, y - 3, width + 6, _panel.yMax - y - 2);
        var fill = Theme("panel.dialog.background").HasValue || Theme("panel.dialog.border").HasValue
            ? (ui.Frame(bounds, "panel.dialog") ? Color.clear : Panel) : Panel;
        ui.Draw(new Rect(x, y, width, 35), fill,
            Text($"确认报废 {scrap.Ids.Length} 艘在建舰艇？", $"Scrap {scrap.Ids.Length} vessels under construction?"), 17, bold: true);
        var names = new Rect(x, y + 42, width, ScrapVisibleRows * 32);
        var scroll = ui.DrawVesselNames(names, scrap.Names, ScrapVisibleRows, _scrapOffset);
        if (scroll != null) DrawScroll(scroll, SetScrapOffset);
        float footer = _panel.yMax - 61;
        ui.Draw(new Rect(x, footer, width, 22), fill, _status, 14, ink: Muted);
        Button("cancel-action", new Rect(x + width - 184, footer + 25, 69, 29), Text("取消", "Cancel"), CloseActions);
        Button("confirm-action", new Rect(x + width - 108, footer + 25, 108, 29),
            Text("确认报废", "Scrap vessels"), ConfirmScrap, danger: true);
    }

    private void SetScrapOffset(int value)
    {
        if (_scrap == null) return;
        value = Math.Clamp(value, 0, Math.Max(0, _scrap.Ids.Length - ScrapVisibleRows));
        if (value == _scrapOffset) return;
        _scrapOffset = value;
        _dirty = true;
    }
}
