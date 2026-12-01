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
    private sealed record VesselMenu(string Id, string[] Selected, Rect Bounds);
    private sealed record ScrapRequest(string[] Ids, string[] Names);

    private VesselMenu? _menu;
    private ScrapRequest? _scrap;
    private string? _renameId;
    private TMP_InputField? _renameInput;
    private bool _focusRename;
    private int _scrapOffset;
    private const int ScrapVisibleRows = 10;

    private bool EditingAction => _renameId != null || _scrap != null;
    private bool HasAction => _menu != null || EditingAction;

    private void OpenVesselMenu(string id, Vector2 at)
    {
        if (!_open || HasOrder || EditingAction || _filtered.FirstOrDefault(row => row.Id == id) is not { } clicked)
            return;
        // 右键未勾选行时切成单选。右键多选中的一行时，批量操作仍只作用于该行的同类舰艇。
        if (!_selected.Contains(id)) SelectRow(id, false, false);
        var selected = _filtered.Where(row => _selected.Contains(row.Id) && row.Submarine == clicked.Submarine)
            .Select(row => row.Id).ToArray();
        const float width = 252, height = 170;
        var bounds = new Rect(Math.Clamp(at.x, _panel.x + 6, _panel.xMax - width - 6),
            Math.Clamp(at.y, _panel.y + 106, _panel.yMax - height - 6), width, height);
        _surface!.Search.DeactivateInputField();
        _typeMenu = false;
        _status = "";
        _menu = new VesselMenu(id, selected, bounds);
        _dirty = true;
    }

    private void DrawVesselMenu()
    {
        if (_menu is not { } menu || _filtered.FirstOrDefault(row => row.Id == menu.Id) is not { } clicked) return;
        var selected = _filtered.Where(row => menu.Selected.Contains(row.Id)).ToArray();
        // 原版潜艇暂停只处理一艘。水面舰可多选，菜单给暂停与恢复各自明确的目标集合。
        var pauseScope = clicked.Submarine ? new[] { clicked } : selected;
        var pause = pauseScope.Where(row => !row.Paused).Select(row => row.Id).ToArray();
        var resume = pauseScope.Where(row => row.Paused).Select(row => row.Id).ToArray();
        var scrap = selected.Where(row => row.CanScrap).Select(row => row.Id).ToArray();
        var bounds = menu.Bounds;
        _surface!.Draw(bounds, Line);
        _surface.Draw(Inset(bounds, 1), Panel);
        _surface.Draw(new Rect(bounds.x + 7, bounds.y + 3, bounds.width - 14, 29), Panel,
            clicked.Name, 16, bold: true);
        _hits.Add(new Hit("vessel-menu", bounds, null));
        Rect Item(int index) => new(bounds.x + 7, bounds.y + 34 + index * 33, bounds.width - 14, 29);
        Button("rename-vessel", Item(0), Text("重命名此舰艇", "Rename this vessel"), () => BeginRename(clicked.Id));
        Button("pause-vessels", Item(1), Text($"暂停建造 ({pause.Length})", $"Pause construction ({pause.Length})"),
            () => SetPaused(pause, true), enabled: pause.Length > 0);
        Button("resume-vessels", Item(2), Text($"恢复建造 ({resume.Length})", $"Resume construction ({resume.Length})"),
            () => SetPaused(resume, false), enabled: resume.Length > 0);
        Button("scrap-vessels", Item(3), Text($"报废在建舰 ({scrap.Length})", $"Scrap construction ({scrap.Length})"),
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
        if (!ResolveTargets(new[] { id }, out _, out _, out var vessels)) return;
        CloseActions();
        _renameId = id;
        if (!_renameInput) _renameInput = _surface!.MakeInput("ConstructionName", Text("输入舰名", "Enter vessel name"));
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
        _scrap = new ScrapRequest(ids, vessels.Select(ScrapName).ToArray());
        _scrapOffset = 0;
        _status = "";
        _dirty = true;
    }

    private void ConfirmScrap()
    {
        if (_scrap is not { } request || !ResolveTargets(request.Ids, out var campaign, out var player, out var vessels))
            return;
        CloseActions();
        if (vessels.Any(vessel => !ConstructionVessels.CanScrap(vessel))
            || !request.Names.SequenceEqual(vessels.Select(ScrapName)))
        {
            _status = Text("待报废的舰艇已变化，请重新确认。", "The vessels to scrap changed. Review the selection again.");
            RefreshAfterAction(player);
            return;
        }

        // 在整批复核后调用原版拆解方法，保留原版对资金、船员、战报和存档对象的处理。
        try
        {
            foreach (var vessel in vessels)
            {
                if (vessel.TryCast<Ship>() is { } ship) campaign.ScrapShip(ship);
                else campaign.ScrapSubmarine(vessel.Cast<Submarine>());
            }
        }
        catch (Exception error) { _mod.LoggerInstance.Warning($"Construction scrap: {error}"); }

        // 原版可能在批次中途抛错。实际完成的舰艇仍应从两个名册移除，并计入结果。
        int scrapped = 0;
        foreach (var vessel in vessels)
        {
            if (vessel && !vessel.isScrapped) continue;
            scrapped++;
            try { FleetList.ForgetScrappedRow(vessel); }
            catch (Exception error) { _mod.LoggerInstance.Warning($"Construction native row cleanup: {error}"); }
        }
        _status = Text($"已报废 {scrapped}/{vessels.Length} 艘。", $"Scrapped {scrapped}/{vessels.Length} vessels.");
        RefreshAfterAction(player);
    }

    private static string ScrapName(VesselEntity vessel) => vessel.vesselName ?? "—";

    private void RefreshAfterAction(Player player)
    {
        Refresh(player);
        G.ui.CountryInfo?.Refresh();
        _dirty = true;
    }

    private void DrawActionEditor(float x, float y, float width)
    {
        var ui = _surface!;
        if (_renameId != null)
        {
            ui.Draw(new Rect(x, y, width, 35), Panel, Text("重命名舰艇", "Rename vessel"), 17, bold: true);
            ui.Input(_renameInput!, new Rect(x, y + 42, width, 34));
            if (_focusRename)
            {
                _focusRename = false;
                _renameInput!.ActivateInputField();
            }
        }
        else if (_scrap is { } scrap)
        {
            ui.Draw(new Rect(x, y, width, 35), Panel,
                Text($"确认报废 {scrap.Ids.Length} 艘在建舰艇？", $"Scrap {scrap.Ids.Length} vessels under construction?"), 17, bold: true);
            var track = new Rect(x + width - 12, y + 42, 12, ScrapVisibleRows * 32);
            var scroll = PanelScroll.Create(track, scrap.Names.Length, ScrapVisibleRows, _scrapOffset);
            for (int index = 0; index < ScrapVisibleRows && _scrapOffset + index < scrap.Names.Length; index++)
                ui.Draw(new Rect(x, track.y + index * 32, width - (scroll == null ? 0 : 17), 28),
                    Cell, scrap.Names[_scrapOffset + index], 15);
            if (scroll != null) DrawScroll(scroll, SetScrapOffset);
        }
        float footer = _panel.yMax - 61;
        ui.Draw(new Rect(x, footer, width, 22), Panel, _status, 14, ink: Muted);
        Button("cancel-action", new Rect(x + width - 184, footer + 25, 69, 29), Text("取消", "Cancel"), CloseActions);
        Button("confirm-action", new Rect(x + width - 108, footer + 25, 108, 29),
            _scrap == null ? Text("保存舰名", "Save name") : Text("确认报废", "Scrap vessels"),
            _scrap == null ? ConfirmRename : ConfirmScrap, danger: _scrap != null);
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
