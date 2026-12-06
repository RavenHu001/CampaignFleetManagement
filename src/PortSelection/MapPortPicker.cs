using System;
using System.Diagnostics;
using Il2Cpp;
using UnityEngine;
using UnityEngine.UI;

namespace CampaignFleetManagement;

/// <summary>在舰队页或潜艇页的原版弹窗、战役地图和原版确认之间维护一次选港会话。</summary>
internal sealed class MapPortPicker
{
    private readonly Mod _mod;
    private readonly PortPickerUi _ui = new();
    // _offer 对应当前原版弹窗。进入地图后由 _session 持有请求，_reopened 只在提交时接收新弹窗。
    private ListSelectionPopupUI? _originalPopup;
    private FleetPortRequest? _offer;
    private Session? _session;
    private (ListSelectionPopupUI Popup, FleetPortRequest Request)? _reopened;

    private enum Phase
    {
        Map,             // 等待有效港口或取消。
        Returning,       // 已锁定结果，继续消费当帧的重复点击。
        WaitingForPage,  // 切页回退后等原版激活来源页。
        Reopening        // 同步接收本次原版舰船操作新建的弹窗。
    }

    private sealed class Session
    {
        internal Session(FleetPortRequest request, CampaignController.Data campaign, long turn)
        {
            Request = request;
            Campaign = campaign;
            Turn = turn;
        }

        internal FleetPortRequest Request { get; }
        internal CampaignController.Data Campaign { get; }
        internal long Turn { get; }
        internal Phase Phase { get; set; }
        // 保留面板时游戏维持来源页的状态，候选旗标来自已有战役地图。
        internal bool KeepsPage { get; set; }
        internal GameManager.UIState MapState =>
            KeepsPage ? Request.Page : GameManager.UIState.WorldMap;
        // Esc 与有效点击共用返回阶段。没有目的港时恢复界面和选中行即可。
        internal string? Destination { get; set; }
        internal int ClickFrame { get; set; }
        internal long ClickTimestamp { get; set; }
        internal float PageReadyDeadline { get; set; }
    }

    internal MapPortPicker(Mod mod) => _mod = mod;

    internal void RefreshTheme() => _ui.RefreshTheme();

    internal void Dispose()
    {
        Discard();
        _ui.RemoveEntry();
    }

    // 港旗和世界坐标两处输入钩子共用此判定。普通舰队页和普通地图的点击继续走原版。
    internal bool IsPickingOnMap =>
        _session is { Phase: Phase.Map or Phase.Returning } session
        && GameManager.Instance?.CurrentStateUI == session.MapState;

    // 保留视图时才需要桥接镜头查询。切到真实 WorldMap 的回退路径天然允许地图输入。
    internal bool IsRetainedMapActive =>
        _session is { KeepsPage: true, Phase: Phase.Map } && IsPickingOnMap;

    internal void ObservePopup(ListSelectionPopupUI popup, FleetPortRequest? request)
    {
        // 重开原版弹窗会同步再次进入 Show Postfix。在此只接收与本次请求匹配的新弹窗。
        if (_session?.Phase == Phase.Reopening)
        {
            if (request != null && _session.Request.Matches(request))
                _reopened = (popup, request);
            return;
        }

        // 重开阶段由上面的匹配处理。其他新弹窗会接管当前 UI，需要先释放旧会话持有的界面状态。
        if (_session != null)
            Discard();

        if (_mod.ProbeOnly || request == null || request.CandidatePorts.Count == 0)
        {
            _offer = null;
            _originalPopup = null;
            _ui.HideEntry();
            return;
        }

        _offer = request;
        _originalPopup = popup;
        _ui.ShowEntry(popup.SelectButton, Begin);
    }

    // 返回 true 表示该次点击由选港流程处理，Harmony Prefix 会跳过原版港口点击。
    internal bool ConsumePortClick(string? portId, string? provinceId, bool dragging)
    {
        var session = _session;
        if (session == null || !IsPickingOnMap)
            return false;

        if (session.Phase != Phase.Map || dragging)
        {
            _mod.Probe($"Port input suppressed: {session.Phase}, dragging {dragging}.");
            return true;
        }

        if (!CampaignMatches(session))
        {
            Discard();
            return true;
        }

        if (portId == null || !session.Request.CandidatePorts.Contains(portId))
        {
            _mod.Probe($"Port {portId} (province {provinceId}) is not a current candidate.");
            _ui.SetStatus(PortPickerUi.Text("该港口不可用，请选择高亮港口", "Choose a highlighted port"));
            return true;
        }

        session.Destination = portId;
        session.ClickTimestamp = Stopwatch.GetTimestamp();
        QueueReturn(session);
        _mod.Probe($"Map accepted {session.Request.Operation} target: {portId}.");
        return true;
    }

    internal void Update()
    {
        _ui.Update();
        var session = _session;
        if (session == null)
            return;

        var manager = GameManager.Instance;
        var state = manager?.CurrentStateUI;
        if (!CampaignMatches(session))
        {
            _mod.Probe("Map selection ended because the campaign or turn changed.");
            Discard();
            return;
        }

        var window = FleetList.GetWindow(session.Request.Page);
        var root = window ? FleetList.GetRoot(window!) : null;
        // 原版先切换页签枚举，再激活对应窗口。确认按钮与选择恢复都需要等到窗口实际激活。
        if (session.Phase == Phase.WaitingForPage)
        {
            if (state != session.Request.Page)
                Discard();
            else if (root && root!.activeInHierarchy)
                RestoreAndSubmit(session, window!);
            else if (Time.unscaledTime >= session.PageReadyDeadline)
                FinishWithMessage("来源页面未就绪，请重新选港。", "The original page did not reopen. Select a port again.");
            return;
        }

        // 页签或来源根节点变化意味着当前选港视图已经失效。此时结束会话，防止向新页面提交旧请求。
        if (state != session.MapState
            || (session.KeepsPage && (!root || !_ui.HasFleetMap(root!))))
        {
            Discard();
            return;
        }

        if (session.Phase == Phase.Map && Input.GetKeyDown(KeyCode.Escape))
            QueueReturn(session);

        if (session.Phase == Phase.Returning && Time.frameCount != session.ClickFrame)
        {
            // 先恢复面板的可交互状态，原版按钮才可用于重开列表。保留面板时同一帧即可继续提交。
            _ui.EndMap();
            if (session.KeepsPage)
            {
                if (session.Destination == null)
                {
                    Discard();
                    _mod.Probe("Map port selection cancelled.");
                }
                else
                {
                    RestoreAndSubmit(session, window!);
                }
                return;
            }

            session.Phase = Phase.WaitingForPage;
            // UI 状态先切换，来源页和选中行随后才就绪。等待面板激活后再恢复选择。
            session.PageReadyDeadline = Time.unscaledTime + 3f;
            manager!.ChangeStateUI(session.Request.Page, true);
            G.ui.Refresh();
        }
    }

    internal void Discard()
    {
        // 先解除会话和重入判定，再复原 Unity 对象。原版界面事件可以在清理过程中同步执行。
        _session = null;
        _offer = null;
        _originalPopup = null;
        _reopened = null;
        _ui.EndMap();
        _ui.HideEntry();
    }

    private void Begin()
    {
        try
        {
            var request = _offer;
            var popup = _originalPopup;
            var manager = GameManager.Instance;
            var campaign = CampaignController.Instance;
            if (_session != null || _mod.ProbeOnly || request == null || popup == null || !popup
                || !popup.IsCurrentPopupActive() || manager?.CurrentState != GameManager.GameState.World
                || manager.CurrentStateUI != request.Page || GameManager.IsLoading || GameManager.IsLoadingScreenActive
                || campaign?.CampaignData == null || G.ui.nextTurnCoroutine != null)
                return;

            var session = new Session(request, campaign.CampaignData, campaign.CurrentDate.AsDate().Ticks);
            _session = session;
            _originalPopup = null;
            _offer = null;
            // Hide 会释放原版弹窗的输入占用并清理旧选项行。提交时用来源页的原版按钮重建这些数据。
            popup.Hide();
            var ui = G.ui;
            var window = FleetList.GetWindow(request.Page);
            var root = window ? FleetList.GetRoot(window!) : null;
            if (root && _mod.CanRetainFleetMap)
            {
                try
                {
                    // 该路径通过 CanvasGroup 让点击穿过来源面板。原版根节点继续激活，保留滚动位置和选中行。
                    session.KeepsPage = _ui.TryBeginFleetMap(root!, ui.WorldMapWindow, request.CandidatePorts);
                }
                catch (Exception error)
                {
                    _ui.EndMap();
                    _mod.Probe($"Could not retain {request.Page}, using the original map transition: {error.Message}");
                }
            }
            if (!session.KeepsPage)
            {
                // 保留面板失败时这里统一进入原版地图。界面刷新由原版按其生命周期处理。
                manager.ChangeStateUI(GameManager.UIState.WorldMap, true);
                ui.Refresh();
                _ui.BeginMap(request.CandidatePorts);
            }
            _mod.Probe($"Map opened for {request.Operation} ({request.Page} retained: {session.KeepsPage}).");
        }
        catch (Exception error)
        {
            Discard();
            _mod.LoggerInstance.Warning($"Could not open fleet map selector: {error}");
        }
    }

    private void RestoreAndSubmit(Session session, BaseWindowUI window)
    {
        if (!session.Request.PrepareSelection(window, session.KeepsPage, out var source))
        {
            FinishWithMessage("无法恢复原舰船选择，请重新选港。", "The original ship selection could not be restored.");
            return;
        }

        if (session.Destination == null)
        {
            Discard();
            _mod.Probe("Map port selection cancelled.");
            return;
        }

        session.Phase = Phase.Reopening;
        _reopened = null;
        Button? opener = session.Request.Operation == PortOperation.Transfer
            ? (window as CampaignFleetWindow)?.ChangePort : source?.PortSelectionButton;
        var viewport = window is CampaignSubmarineWindow ? _mod.SubmarineRows : _mod.FleetRows;
        // 离屏按钮需要在其所属的视口临时启用，才能重开弹窗。Show Postfix 会在这次调用内记录新请求。
        var wokeRow = viewport.WakeForPortAction(window, source);
        try
        {
            if (opener == null || !opener || !opener.isActiveAndEnabled)
            {
                FinishWithMessage("当前舰船无法执行原选港操作。", "The original port action is unavailable.");
                return;
            }

            // 用当前原版按钮重算港口候选，并把回调绑定到本次弹窗。
            opener.onClick.Invoke();
        }
        finally
        {
            if (wokeRow)
                viewport.EndPortAction(window, source!);
        }
        var reopened = _reopened;
        if (reopened == null || !reopened.Value.Popup || !reopened.Value.Popup.IsCurrentPopupActive())
        {
            FinishWithMessage("原版选港操作已变化，请重新选港。", "The original port action changed. Select a port again.");
            return;
        }

        var popup = reopened.Value.Popup;
        // 港口容量和可用性可能变化。地图点击只记录 ID，提交以重建的原版弹窗及其确认按钮为准。
        if (!reopened.Value.Request.CandidatePorts.Contains(session.Destination)
            || !SelectPortRow(popup, session.Destination) || !popup.SelectButton.IsInteractable())
        {
            FinishWithMessage("原版港口列表已变化，请重新选港。", "The original port options changed. Select a port again.");
            ObservePopup(popup, reopened.Value.Request);
            return;
        }

        // 清除挂起的命令后再调用原版确认。即使游戏刷新界面并重入补丁，也只能执行一次。
        Discard();
        // 总耗时从有效港旗点击算起。确认耗时只包住同步的原版按钮回调，便于区分界面等待与派令开销。
        var confirmStart = Stopwatch.GetTimestamp();
        popup.SelectButton.onClick.Invoke();
        var confirmed = Stopwatch.GetTimestamp();
        _mod.Probe($"Original {session.Request.Operation} command submitted: {session.Destination}.");
        if (_mod.ProbeLogs)
        {
            var totalMs = (confirmed - session.ClickTimestamp) * 1000.0 / Stopwatch.Frequency;
            var confirmMs = (confirmed - confirmStart) * 1000.0 / Stopwatch.Frequency;
            _mod.Probe(FormattableString.Invariant(
                $"Port picker timing: {session.Request.Operation}, {totalMs:F1} ms from click to submit, {confirmMs:F1} ms in native confirmation."));
        }
    }

    private void FinishWithMessage(string chinese, string english)
    {
        Discard();
        _ui.Notify(PortPickerUi.Text(chinese, english));
        _mod.Probe(english);
    }

    private static bool SelectPortRow(ListSelectionPopupUI popup, string destination)
    {
        var rows = popup.templates;
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            if (!row || !row.portElement || row.portElement.Id != destination || !row.Btn)
                continue;

            // 行的回调按本次列表绑定的索引更新选择。索引随原版收藏和排序改变，所以先匹配港口 ID。
            // 行按钮受当前界面状态影响。只要有原版选项和行回调，就由原版确认按钮决定是否可提交。
            row.Btn.onClick.Invoke();
            return true;
        }

        return false;
    }

    private static void QueueReturn(Session session)
    {
        // 保持地图接管到当前输入帧结束。下一帧的 Update 恢复界面，避免同一帧内再次选择或派令。
        session.Phase = Phase.Returning;
        session.ClickFrame = Time.frameCount;
    }

    private static bool CampaignMatches(Session session)
    {
        var campaign = CampaignController.Instance;
        // 战役对象和回合日期必须同时匹配。读档、切战役或推进回合都会使挂起的选择失效。
        var active = campaign?.CampaignData;
        return active != null && active.Pointer == session.Campaign.Pointer
            && GameManager.Instance?.CurrentState == GameManager.GameState.World
            && !GameManager.IsLoading && !GameManager.IsLoadingScreenActive
            && G.ui != null && G.ui.nextTurnCoroutine == null
            && campaign!.CurrentDate.AsDate().Ticks == session.Turn;
    }
}
