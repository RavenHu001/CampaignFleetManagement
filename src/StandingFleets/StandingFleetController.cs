using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2Cpp;
using UnityEngine;

namespace CampaignFleetManagement;

/// <summary>把当前战役的舰艇、随档名册和世界地图面板接在一起。Unity 对象只在主线程使用。</summary>
internal sealed class StandingFleetController
{
    private readonly Mod _mod;
    private readonly FleetRoster _roster = new();
    private FleetPanel _panel;
    private IntPtr _campaign;
    private long _turn;
    private bool _visible;
    private bool _ready;
    private float _nextRefresh;
    private (StandingFleet[] Fleets, string Notice)? _pending;

    internal StandingFleetController(Mod mod)
    {
        _mod = mod;
        _panel = new FleetPanel(this);
    }

    internal VesselCatalog Catalog { get; } = new();
    internal IReadOnlyList<StandingFleet> Fleets => _roster.Fleets;
    internal int Revision { get; private set; }
    internal string Notice { get; private set; } = "";
    // 原版可能在本帧舰队栏更新结束后才打开暂停菜单。输入钩子和提交动作都要读
    // 当前的菜单状态，不能沿用上一帧的 _visible，否则暂停菜单出现时仍可能调编或移动镜头。
    internal bool OwnsPointer => _visible && _panel.OwnsPointer && CanUsePanel();
    internal bool EditingText => _visible && _panel.EditingText && CanUsePanel();
    internal bool WantsEscape => _visible && _panel.WantsEscape && CanUsePanel();
    internal string? OwnerOf(string vesselId) => _roster.OwnerOf(vesselId);
    internal string? CheckTransfer(IReadOnlyList<string> ids, string? target) => _roster.CheckTransfer(ids, target, Catalog);

    private bool MapSurfaceAvailable(GameManager manager, Ui ui)
    {
        // 暂停菜单仍在 WorldMap 页。ShowPopupMenuBasic 直接设置 isShownPopupMenu；
        // 存读档和帮助还可由独立窗口接手输入，这些窗口都不加入 AllActivePopup。
        if (manager.CurrentStateUI != GameManager.UIState.WorldMap || ui.isShownPopupMenu || ui.showHelpTopics
            || _mod.Picker.IsPickingOnMap || BasePopupWindow.IsAnyPopupActive)
            return false;
        var map = ui.WorldMapWindow;
        var settings = ui.SettingsMenu?.Root;
        var saveLoad = ui.SaveLoad;
        return map && map.activeInHierarchy && !(settings && settings!.activeInHierarchy)
            && !(saveLoad && saveLoad.gameObject.activeInHierarchy);
    }

    private bool CanUsePanel()
    {
        var manager = GameManager.Instance;
        var ui = G.ui;
        return manager && manager.CurrentState == GameManager.GameState.World && ui
            && !GameManager.IsLoading && !GameManager.IsLoadingScreenActive && ui.nextTurnCoroutine == null
            && MapSurfaceAvailable(manager, ui);
    }

    internal void HideIfMapBlocked()
    {
        if (_visible && !CanUsePanel())
            Hide();
    }

    // 原版读档协程分帧创建水面舰、潜艇和海上编队。读取附属文件时暂存纯数据，
    // 等世界就绪后一次替换；避免在载入画面因为舰艇还没出现而核销整队。
    internal void QueueRestore(StandingFleet[] fleets, string notice)
    {
        _pending = (fleets, notice);
        _ready = false;
    }

    internal StandingFleet[] Snapshot() =>
        _pending?.Fleets.Select(fleet => fleet.Copy()).ToArray() ?? _roster.Snapshot();

    internal void Update()
    {
        var manager = GameManager.Instance;
        var ui = G.ui;
        if (!manager || manager.CurrentState != GameManager.GameState.World || !ui
            || GameManager.IsLoading || GameManager.IsLoadingScreenActive || ui.nextTurnCoroutine != null)
        {
            Hide();
            return;
        }
        var campaign = CampaignController.Instance;
        var data = campaign?.CampaignData;
        if (data == null)
        {
            Hide();
            return;
        }

        var pageVisible = MapSurfaceAvailable(manager, ui);
        var needsBind = data.Pointer != _campaign || _pending.HasValue || !_ready;
        if (!needsBind && !pageVisible)
        {
            Hide();
            return;
        }
        // 日期与页面转换触发即时刷新。停在同一页时低频对照，捕捉补员、维修和其他 Mod 的
        // 更新。普通帧只检查可见性，舰况实际有变化才让面板重排。
        long turn = campaign!.CurrentDate.AsDate().Ticks;
        if (needsBind || !_visible || _turn != turn || Time.unscaledTime >= _nextRefresh)
        {
            var player = ui.GetPlayer();
            if (player == null)
            {
                Hide();
                return;
            }
            if (needsBind)
                Bind(data.Pointer, player);
            else
                Refresh(player);
            _turn = turn;
            _nextRefresh = Time.unscaledTime + 3f;
        }
        if (pageVisible)
        {
            _visible = true;
            _panel.Show();
        }
        else Hide();
    }

    private void Bind(IntPtr pointer, Player player)
    {
        // 同一槽位重读也要换一套选择状态。先读出完整的当前舰艇，读失败时保留 pending，
        // 下次尝试仍能恢复本次快照，绝不会把上个战役的 GUID 当成当前名册。
        Catalog.Refresh(player);
        var incoming = _pending;
        string message = incoming?.Notice ?? "";
        try { _roster.Restore(incoming?.Fleets ?? Array.Empty<StandingFleet>()); }
        catch (InvalidDataException error)
        {
            _roster.Restore(Array.Empty<StandingFleet>());
            message = $"名册未能恢复：{error.Message}";
            _mod.LoggerInstance.Warning(message);
        }
        _pending = null;
        _campaign = pointer;
        _ready = true;
        _panel.Dispose();
        _panel = new FleetPanel(this);
        Notice = message;
        Revision++;
        Reconcile();
    }

    private void Refresh(Player player)
    {
        var previous = Catalog.Vessels;
        var surfaceLimit = Catalog.SurfaceLimit;
        var subLimit = Catalog.SubLimit;
        Catalog.Refresh(player);
        var current = Catalog.Vessels;
        if (previous.Count != current.Count || surfaceLimit != Catalog.SurfaceLimit || subLimit != Catalog.SubLimit
            || previous.Any(entry => !current.TryGetValue(entry.Key, out var value) || entry.Value != value))
            Revision++;
        Reconcile(previous);
    }

    private void Reconcile(IReadOnlyDictionary<string, FleetVessel>? previous = null)
    {
        var notices = new List<string>();
        if (!_roster.Reconcile(Catalog, notices, previous))
            return;
        Revision++;
        if (notices.Count > 0)
            Report(string.Join(" ", notices));
    }

    private bool Change(Func<string> change)
    {
        // UI 松手可能比上一次目录刷新晚几帧。用最新名册和科技复核整批后才提交操作。
        try
        {
            var ui = G.ui;
            var campaign = CampaignController.Instance;
            if (!_ready || !_visible || _pending.HasValue || !CanUsePanel()
                || campaign?.CampaignData?.Pointer != _campaign)
                throw new InvalidOperationException("战役状态已变化，请重新打开名册。");
            var player = ui.GetPlayer();
            if (player == null)
                throw new InvalidOperationException("玩家舰艇尚未就绪。");
            Refresh(player);
            Report(change());
            return true;
        }
        catch (Exception error)
        {
            Report(error is InvalidOperationException ? error.Message : $"编制操作失败：{error.Message}");
            return false;
        }
    }

    internal bool Create(string name, IReadOnlyList<string> ids, out string fleetId)
    {
        string created = "";
        var changed = Change(() =>
        {
            var fleet = _roster.Create(name, ids, Catalog);
            created = fleet.Id;
            return $"已建立「{fleet.Name}」，共 {fleet.Members.Count} 艘。";
        });
        fleetId = created;
        return changed;
    }

    internal bool Transfer(IReadOnlyList<string> ids, string? destination) =>
        Change(() => _roster.Transfer(ids, destination, Catalog));

    internal bool Rename(string fleetId, string name) =>
        Change(() => { _roster.Rename(fleetId, name); return $"舰队已更名为「{name.Trim()}」。"; });

    internal bool Disband(string fleetId) =>
        Change(() => { _roster.Disband(fleetId); return "舰队已解散，原成员已归入未编组。"; });

    internal bool SetRole(string fleetId, string? vesselId, bool deputy) =>
        Change(() => { _roster.SetRole(fleetId, vesselId, deputy); return "舰队职务已更新。"; });

    internal bool Locate(string vesselId)
    {
        if (_visible && _ready && !_pending.HasValue && CanUsePanel() && Catalog.Locate(vesselId))
            return true;
        Report("当前无法定位该舰。");
        return false;
    }

    internal void Report(string message)
    {
        Notice = message;
        Revision++;
        _mod.LoggerInstance.Msg($"[Fleet] {message}");
    }

    internal void Hide()
    {
        if (_visible)
            _panel.Hide();
        _visible = false;
    }

    internal void Dispose()
    {
        _visible = false;
        _panel.Dispose();
        Catalog.Clear();
    }
}
