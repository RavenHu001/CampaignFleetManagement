using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2Cpp;
using UnityEngine;

namespace CampaignFleetManagement;

/// <summary>把当前战役的舰艇、随档名册和世界地图面板接在一起。Unity 对象只在主线程使用。</summary>
internal sealed partial class StandingFleetController
{
    private readonly Mod _mod;
    private readonly FleetRoster _roster = new();
    private FleetPanel _panel;
    private IntPtr _campaign;
    private long _turn;
    private bool _visible;
    private bool _ready;
    private float _nextRefresh;
    private (FleetSnapshot State, string Notice)? _pending;

    internal StandingFleetController(Mod mod)
    {
        _mod = mod;
        _panel = new FleetPanel(this);
    }

    internal VesselCatalog Catalog { get; } = new();
    internal IReadOnlyList<StandingFleet> Fleets => _roster.Fleets;
    internal int Revision { get; private set; }
    internal string Notice { get; private set; } = "";
    internal int NoticeRevision { get; private set; }
    // 原版可能在本帧舰队栏更新结束后才打开暂停菜单。输入钩子和提交动作都要读
    // 当前的菜单状态，不能沿用上一帧的 _visible，否则暂停菜单出现时仍可能调编或移动镜头。
    internal bool OwnsPointer => _visible && _panel.OwnsPointer && CanUsePanel();
    internal bool HasPointerGesture => _visible && _panel.HasPointerGesture && CanUsePanel();
    internal bool ContainsPointer(Vector2 point) => _visible && CanUsePanel() && _panel.ContainsPointer(point);
    internal FleetPanelInput.BackStep? RightBackStep(Vector2? point) => _visible && CanUsePanel()
        ? _panel.RightBackStep(point) : null;
    internal bool EditingText => _visible && _panel.EditingText && CanUsePanel();
    internal bool Renaming => _visible && _panel.Renaming && CanUsePanel();
    internal bool PickingMovement => _visible && _panel.PickingMovement && CanUsePanel();
    internal bool PickingFleetMove => _visible && _panel.PickingFleetMove && CanUsePanel();
    internal bool CommandOpen => _visible && _panel.CommandOpen && CanUsePanel();
    internal FleetViewFilter ViewFilter => _panel.ViewFilter;
    internal RosterVesselDetails.Dock? DetailDock => _panel.DetailDock;
    internal void PickPort(PortElement port) => _panel.PickPort(port);
    internal bool WantsEscape => _visible && _panel.WantsEscape && CanUsePanel();
    internal void InvalidateTheme() => _panel.InvalidateTheme();
    internal string? OwnerOf(string vesselId) => _roster.OwnerOf(vesselId);
    internal string? CheckTransfer(IReadOnlyList<string> ids, string? target) => _roster.CheckTransfer(ids, target, Catalog);

    private bool MapSurfaceAvailable(GameManager manager, Ui ui)
    {
        // 暂停和退出确认都可能保留 WorldMap 页签。退出确认由 ShowMessageGeneric
        // 设置独立标志，不在 BasePopupWindow 的活动列表中，也不要求暂停菜单仍然打开。
        return !_mod.Picker.IsPickingOnMap && _mod.Construction?.HasOrder != true
            && FleetPanelInput.SurfaceAvailable(manager, ui);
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
    internal void QueueRestore(FleetSnapshot fleets, string notice)
    {
        _pending = (fleets, notice);
        _ready = false;
    }

    internal FleetSnapshot Snapshot() => _pending?.State ?? new(_roster.Snapshot(), new(_orders));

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
        if (!needsBind && !pageVisible && _orders.Count == 0)
        {
            Hide();
            return;
        }
        // 日期与页面转换触发即时刷新。停在同一页时低频对照，捕捉补员、维修和其他 Mod 的
        // 更新。普通帧只检查可见性，舰况实际有变化才让面板重排。
        long turn = campaign!.CurrentDate.AsDate().Ticks;
        if (needsBind || (pageVisible && !_visible) || _turn != turn || Time.unscaledTime >= _nextRefresh)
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
            ProcessDeferredMoves();
            if (pageVisible) RefreshSplitOverflow(data, player);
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
        try
        {
            _roster.Restore(incoming?.State.Fleets ?? Array.Empty<StandingFleet>());
            _orders = incoming?.State.Orders ?? new();
        }
        catch (InvalidDataException error)
        {
            _roster.Restore(Array.Empty<StandingFleet>());
            _orders = new();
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
        // 战斗后直接载入战役时，战损回调可能早于名册绑定。此时用原版随档的
        // 返修标记补登记；普通在港维修没有该标记，不会被归队逻辑接管。
        foreach (var fleet in Fleets)
            foreach (var id in fleet.Members)
                if (Catalog.Resolve(id) is { isRepairing: true } vessel
                    && !vessel.ReturnAfterRepairToGroup.Equals(Il2CppSystem.Guid.Empty))
                    ObserveRepairMarker(vessel);
    }

    private void Refresh(Player player)
    {
        var previous = Catalog.Vessels;
        var surfaceLimit = Catalog.SurfaceLimit;
        var subLimit = Catalog.SubLimit;
        Catalog.Refresh(player);
        _panel.RefreshVesselDetails();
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

    private (CampaignController.Data Data, Player Player) RequireCommandContext()
    {
        var data = CampaignController.Instance?.CampaignData;
        if (!_ready || !_visible || _pending.HasValue || !CanUsePanel() || data?.Pointer != _campaign)
            throw new InvalidOperationException("战役状态已变化，请重新打开名册。");
        var player = G.ui.GetPlayer();
        if (player == null)
            throw new InvalidOperationException("玩家舰艇尚未就绪。");
        return (data!, player);
    }

    private bool Change(Func<string> change)
    {
        // UI 松手可能比上一次目录刷新晚几帧。用最新名册和科技复核整批后才提交操作。
        try
        {
            var (_, player) = RequireCommandContext();
            Refresh(player);
            var result = change();
            RemoveDepartedOrders();
            Report(result);
            return true;
        }
        catch (Exception error)
        {
            Report(error is InvalidOperationException ? error.Message : $"编制操作失败：{error.Message}");
            return false;
        }
    }

    internal string? CheckCreate(IReadOnlyList<string> ids, string? sourceId) => _roster.CheckCreate(ids, Catalog, sourceId);

    internal bool Create(string name, IReadOnlyList<string> ids, out string fleetId, string? sourceId = null)
    {
        string created = "";
        var changed = Change(() =>
        {
            var fleet = _roster.Create(name, ids, Catalog, sourceId);
            created = fleet.Id;
            return $"已建立「{fleet.Name}」，共 {fleet.Members.Count} 艘。";
        });
        fleetId = created;
        return changed;
    }

    internal bool Transfer(IReadOnlyList<string> ids, string? destination) =>
        Change(() => _roster.Transfer(ids, destination, Catalog));

    internal bool Reorder(string fleetId, string? beforeId) =>
        Change(() => { _roster.MoveBefore(fleetId, beforeId); return "舰队顺序已更新。"; });

    internal bool Rename(string fleetId, string name) =>
        Change(() => { _roster.Rename(fleetId, name); return $"舰队已更名为「{name.Trim()}」。"; });

    internal bool Disband(string fleetId) =>
        Change(() => { _roster.Disband(fleetId); return "舰队已解散，原成员已归入未编组。"; });

    internal bool SetFlagship(string fleetId, string vesselId) =>
        Change(() => { _roster.SetFlagship(fleetId, vesselId); return "舰队职务已更新。"; });

    private VesselEntity RequireVessel(string id) => Catalog.Resolve(id)
        ?? throw new InvalidOperationException("该舰已离开玩家名册。");

    internal bool RenameVessel(string id, string name) => Change(() =>
    {
        name = name.Trim();
        if (name.Length == 0) throw new InvalidOperationException("请输入舰名。");
        var vessel = RequireVessel(id);
        if (vessel.TryCast<Ship>() is { } ship) ship.SetShipName(name);
        else vessel.Cast<Submarine>().SetSubmarineName(name);
        Refresh(vessel.player);
        return $"已更名为「{name}」。";
    });

    private VesselEntity[] RequirePortBatch(IReadOnlyList<string> ids, string? fleetId)
    {
        // 批量操作先按 GUID 核对全部调度对象与归属，避免旧选区部分写入。
        var vessels = ids.Select(RequireVessel).ToArray();
        if (vessels.Length == 0 || ids.Any(id => _roster.OwnerOf(id) != fleetId)
            || vessels.Any(vessel => !VesselCatalog.IsInPort(vessel)))
            throw new InvalidOperationException("选中的舰艇已出港或归属已变化，请重新选择。");
        return vessels;
    }

    internal bool ScrapVessels(CampaignVessels.ScrapReview review, string? fleetId) => Change(() =>
    {
        var vessels = RequirePortBatch(review.Ids, fleetId);
        if (!review.Matches(vessels))
            throw new InvalidOperationException("待报废名单已变化，请重新确认。");
        int count = CampaignVessels.Scrap(CampaignController.Instance, vessels,
            error => _mod.LoggerInstance.Warning($"Fleet scrap: {error}"));
        Refresh(G.ui.GetPlayer());
        G.ui.CountryInfo?.Refresh();
        return $"已报废 {count}/{vessels.Length} 艘。";
    });

    internal bool MothballVessels(string[] ids, string? fleetId) => Change(() =>
    {
        var vessels = RequirePortBatch(ids, fleetId);
        var player = vessels[0].player;
        var eligible = ids.Select((id, index) => (Id: id, Vessel: vessels[index]))
            .Where(target => Catalog.Vessels[target.Id].CanMothball).ToArray();
        try
        {
            foreach (var target in eligible)
            {
                if (target.Vessel.TryCast<Ship>() is { } ship) ship.Mothball();
                else target.Vessel.Cast<Submarine>().Mothball();
            }
        }
        catch (Exception error) { _mod.LoggerInstance.Warning($"Fleet mothball: {error}"); }
        Refresh(player);
        int count = eligible.Count(target => Catalog.Vessels.TryGetValue(target.Id, out var row) && !row.CanMothball);
        return $"已封存 {count}/{vessels.Length} 艘。";
    });

    internal bool ActivateVessels(string[] ids, string? fleetId) => Change(() =>
    {
        var vessels = RequirePortBatch(ids, fleetId);
        var player = vessels[0].player;
        static int CrewOnBoard(Ship? ship, Submarine? sub) =>
            Mathf.RoundToInt(ship != null ? ship.GetShipCrew() : sub!.GetCurrentCrew());

        var targets = vessels.Select(vessel =>
        {
            var ship = vessel.TryCast<Ship>();
            var sub = ship == null ? vessel.Cast<Submarine>() : null;
            int current = CrewOnBoard(ship, sub);
            return (Vessel: vessel, Ship: ship, Sub: sub, Current: current,
                Needed: Mathf.RoundToInt(vessel.GetTotalCrew()) - current);
        }).Where(target => target.Needed > 0).ToArray();
        int needed = targets.Sum(target => target.Needed);
        if (needed == 0) throw new InvalidOperationException("所选舰艇已满员。");

        // 先从原版预备池领取整批差额，余额不足时任何一艘都不会补员。
        float poolTraining = player.AverageCrewPoolTraining;
        if (player.crewPool < needed || !player.TakeCrewFromPool(needed))
            throw new InvalidOperationException($"预备船员不足，启用 {targets.Length} 艘需要补充 {needed} 人。");
        try
        {
            foreach (var target in targets)
            {
                if (target.Ship != null) target.Ship.AddCrew(target.Needed);
                else target.Sub!.AddCrew(target.Needed);
                target.Vessel.CheckLowCrew(true);
            }
        }
        catch (Exception error) { _mod.LoggerInstance.Warning($"Fleet activation: {error}"); }

        // 原版调用可能在写入后抛错。用实际补员量结算，并按原训练水平退回未分配的船员。
        int unused = needed, activated = 0;
        foreach (var target in targets)
        {
            int added = Math.Clamp(CrewOnBoard(target.Ship, target.Sub) - target.Current, 0, target.Needed);
            unused -= added;
            if (added == target.Needed) activated++;
        }
        if (unused > 0) player.AddCrewToPool(unused, poolTraining);
        Refresh(player);
        return ids.Length == 1 && activated == 1 ? $"「{vessels[0].vesselName}」已补满船员。"
            : $"已启用 {activated}/{targets.Length} 艘。";
    });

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
        NoticeRevision++;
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
