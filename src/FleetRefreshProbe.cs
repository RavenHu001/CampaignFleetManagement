using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2Cpp;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CampaignFleetManagement;

/// <summary>模拟缓存命中并用本次原版结果交叉核对。探针只保存观测值。</summary>
internal sealed class FleetRefreshProbe
{
    private readonly Mod _mod;
    private readonly Dictionary<string, RowSample> _previous = new(StringComparer.Ordinal);
    private Context? _context;
    private Batch? _batch;
    private string? _resetReason;
    private int _requests;
    private int _forced;
    private int _firstRequestFrame;
    private int _lastRequestFrame;
    private bool _failed;

    internal FleetRefreshProbe(Mod mod) => _mod = mod;

    // 页签和视口变化允许跨页比较。读档、回合、国家、语言或根节点变化会开始新的观测窗口。
    private sealed record Context(IntPtr Campaign, IntPtr Player, long Date, string? Language, IntPtr Fleet, int Root)
    {
        internal string ChangedFrom(Context prior)
        {
            var changes = new List<string>(5);
            if (Campaign != prior.Campaign) changes.Add("campaign");
            if (Player != prior.Player) changes.Add("player");
            if (Date != prior.Date) changes.Add("turn");
            if (Language != prior.Language) changes.Add("language");
            if (Fleet != prior.Fleet || Root != prior.Root) changes.Add("window");
            return string.Join("+", changes);
        }
    }

    private readonly record struct RowInput(bool Selected, int Status, int Role, float Health, float Fuel,
        float Crew, float Tonnage, bool BuildPaused, bool RepairPaused, bool RefitPaused,
        bool AtSea, IntPtr Port, IntPtr BuildPort);

    // 分组摘要用于定位变化类型。只记录公开的原版行字段，不展开 TAF 额外的界面对象或事件闭包。
    private readonly record struct RowOutput(int Identity, int Condition, int Assignment, int Details, string? Cost, int Controls)
    {
        internal static RowOutput Read(FleetWindow_ShipElementUI row) => new(
            HashCode.Combine(Text(row.Type), Text(row.Name), Text(row.Class), Text(row.Sold), Text(row.Year)),
            HashCode.Combine(Text(row.Damage), Text(row.Ammo), Text(row.Fuel), Text(row.Status), Text(row.CrewAmount)),
            HashCode.Combine(Text(row.Port), Text(row.Area), Text(row.CurrentRole)),
            HashCode.Combine(Text(row.Tonnes), Text(row.Speed), Text(row.Weapons), Text(row.Range),
                Text(row.Attack), Text(row.Stealth), Text(row.HullStrength), Text(row.ShipCount)),
            Text(row.Cost),
            HashCode.Combine(row.Highlighted && row.Highlighted.enabled, row.Alpha ? row.Alpha.alpha : -1f,
                ButtonState(row.Btn), ButtonState(row.PortButton), ButtonState(row.AreaButton),
                ButtonState(row.PortSelectionButton), ButtonState(row.RoleSelectionButton), ButtonState(row.CrewAction)));

        private static string? Text(TMP_Text text) => text ? text.text : null;

        // 使用控件自身状态，避免 CanvasGroup 或视口停用父节点时把整行误判为变化。
        private static int ButtonState(Button button) =>
            button ? 1 + (button.interactable ? 1 : 0) + (button.gameObject.activeSelf ? 2 : 0) : 0;
    }

    private sealed record RowSample(IntPtr Ship, int Row, RowInput Input, RowOutput Output);

    internal sealed class Batch
    {
        internal readonly string Trigger;
        internal readonly int Frame = Time.frameCount;
        internal readonly GameManager.UIState State;
        internal readonly IntPtr Fleet;
        internal readonly int SelectionCount;
        internal readonly long Start = Stopwatch.GetTimestamp();
        internal readonly string? Reset;
        internal string Requests = "0";
        internal int Show, Hide, Sort, FleetRefresh, FullRows, PartialRows;
        internal int Rows, Missing, First, Replaced, ChangedInput, Predicted, Verified, FalseHit, SameOutput, Repaint;
        internal int Identity, Condition, Assignment, Details, Cost, Controls;
        internal int CostCalls;
        internal long RowTicks, CostTicks, CostMaxTicks;

        internal Batch(string trigger, GameManager.UIState state, CampaignFleetWindow fleet, string? reset)
        {
            Trigger = trigger;
            State = state;
            Fleet = fleet.Pointer;
            SelectionCount = fleet.selectedElements?.Count ?? 0;
            Reset = reset;
        }
    }

    internal sealed class RowCall
    {
        private readonly RowSample? _previous;
        private readonly RowInput _input;
        private readonly RowOutput _before;
        private readonly string _shipId;
        private readonly IntPtr _ship;
        private readonly int _row;
        internal readonly Batch? Owner;
        internal readonly Batch Batch;
        internal readonly FleetWindow_ShipElementUI View;
        internal readonly long Start;

        internal RowCall(FleetRefreshProbe probe, Batch batch, Batch? owner, Ship ship, FleetWindow_ShipElementUI row, bool selected)
        {
            Batch = batch;
            Owner = owner;
            View = row;
            _ship = ship.Pointer;
            _row = row.GetInstanceID();
            _shipId = ship.id.ToString();
            probe._previous.TryGetValue(_shipId, out _previous);
            _input = new RowInput(selected, (int)ship.status, (int)ship.CurrentRole, ship.HP, ship.Fuel,
                ship.CrewPercents, ship.tonnage, ship.isBuildingPaused, ship.isRepairingPaused,
                ship.isRefitPaused, ship.IsInSea, ship.PortLocation?.Pointer ?? IntPtr.Zero,
                ship.VesselBuildingSelectedLocation?.Pointer ?? IntPtr.Zero);
            _before = RowOutput.Read(row);
            Start = Stopwatch.GetTimestamp();
        }

        internal void Compare(FleetRefreshProbe probe)
        {
            var after = RowOutput.Read(View);
            probe._previous[_shipId] = new RowSample(_ship, _row, _input, after);
            if (_before != after)
                Batch.Repaint++;

            var prior = _previous;
            if (prior == null)
                Batch.First++;
            else if (prior.Row != _row || prior.Ship != _ship)
                Batch.Replaced++;
            else
            {
                if (prior.Output == after)
                    Batch.SameOutput++;
                CompareOutput(Batch, prior.Output, after);
                if (prior.Input != _input)
                    Batch.ChangedInput++;
                else
                {
                    Batch.Predicted++;
                    // 即使两次原版输出相同，跳过本次刷新也可能保留外部刚改过的控件状态。
                    if (prior.Output == after && _before == after)
                        Batch.Verified++;
                    else
                        Batch.FalseHit++;
                }
            }
        }

        private static void CompareOutput(Batch batch, RowOutput prior, RowOutput after)
        {
            if (prior.Identity != after.Identity) batch.Identity++;
            if (prior.Condition != after.Condition) batch.Condition++;
            if (prior.Assignment != after.Assignment) batch.Assignment++;
            if (prior.Details != after.Details) batch.Details++;
            if (prior.Cost != after.Cost) batch.Cost++;
            if (prior.Controls != after.Controls) batch.Controls++;
        }
    }

    internal void Request(bool force)
    {
        if (_failed || GameManager.Instance?.CurrentState != GameManager.GameState.World)
            return;
        _lastRequestFrame = Time.frameCount;
        if (_requests++ == 0)
            _firstRequestFrame = _lastRequestFrame;
        if (force)
            _forced++;
    }

    internal Batch? Dispatch()
    {
        var requests = _requests == 0 ? "0" : $"{_requests}/{_forced}@{_firstRequestFrame}-{_lastRequestFrame}";
        _requests = _forced = 0;
        var owner = Begin(G.ui?.FleetWindow, "campaign-ui");
        if (owner != null)
            owner.Requests = requests;
        return owner;
    }

    internal Batch? Begin(CampaignFleetWindow? fleet, string trigger)
    {
        if (_failed || !fleet || G.ui?.FleetWindow != fleet || _batch != null
            || GameManager.Instance?.CurrentState != GameManager.GameState.World || GameManager.IsLoading)
            return null;
        try
        {
            var controller = CampaignController.Instance;
            var root = fleet!.Root;
            var data = controller?.CampaignData;
            if (data == null || !root)
                return null;

            var context = new Context(data.Pointer, G.ui!.GetPlayer()?.Pointer ?? IntPtr.Zero,
                controller!.CurrentDate.AsDate().Ticks, LocalizeManager.CurrentLanguage, fleet.Pointer, root.GetInstanceID());
            var previous = _context;
            var changed = previous == null ? string.Empty : context.ChangedFrom(previous);
            var reason = changed.Length == 0 ? _resetReason ?? (previous == null ? "initial" : string.Empty) : changed;
            if (reason.Length != 0)
                _previous.Clear();
            _context = context;
            _resetReason = null;
            return _batch = new Batch(trigger, GameManager.Instance!.CurrentStateUI, fleet, reason.Length == 0 ? null : reason);
        }
        catch (Exception error)
        {
            Fail(error);
            return null;
        }
    }

    internal Batch? FleetRefresh(CampaignFleetWindow fleet)
    {
        var owner = Begin(fleet, "fleet-refresh");
        if (_batch is { } batch && batch.Fleet == fleet.Pointer) batch.FleetRefresh++;
        return owner;
    }

    internal Batch? RowsRefresh(CampaignFleetWindow fleet, bool full)
    {
        var owner = Begin(fleet, full ? "all-rows" : "row-list");
        if (_batch is { } batch && batch.Fleet == fleet.Pointer)
        {
            if (full) batch.FullRows++;
            else batch.PartialRows++;
        }
        return owner;
    }

    internal void WindowEvent(CampaignFleetWindow fleet, string name)
    {
        var owner = Begin(fleet, name);
        if (_batch is { } batch && batch.Fleet == fleet.Pointer)
        {
            switch (name)
            {
                case "show": batch.Show++; break;
                case "hide": batch.Hide++; break;
                case "sort": batch.Sort++; break;
            }
        }
        End(owner);
    }

    internal RowCall? BeforeRow(CampaignFleetWindow fleet, Ship ship, bool selected)
    {
        if (_failed)
            return null;
        var owner = Begin(fleet, "single-row");
        var batch = _batch;
        if (batch == null || batch.Fleet != fleet.Pointer)
            return null;
        try
        {
            batch.Rows++;
            if (!ship || !fleet.fleetUiByShip.TryGetValue(ship, out var row) || !row)
            {
                batch.Missing++;
                End(owner);
                return null;
            }
            return new RowCall(this, batch, owner, ship, row, selected);
        }
        catch (Exception error)
        {
            Fail(error);
            End(owner);
            return null;
        }
    }

    internal void AfterRow(RowCall? call, bool completed)
    {
        if (call == null)
            return;
        try
        {
            call.Batch.RowTicks += Stopwatch.GetTimestamp() - call.Start;
            if (!completed || !call.View)
                call.Batch.Missing++;
            else
                call.Compare(this);
        }
        catch (Exception error) { Fail(error); }
        finally { End(call.Owner); }
    }

    internal long CostStart() => _batch == null ? 0 : Stopwatch.GetTimestamp();

    internal void CostEnd(long started)
    {
        if (started == 0 || _batch is not { } batch)
            return;
        var elapsed = Stopwatch.GetTimestamp() - started;
        batch.CostCalls++;
        batch.CostTicks += elapsed;
        batch.CostMaxTicks = Math.Max(batch.CostMaxTicks, elapsed);
    }

    internal void Reset(string reason)
    {
        _previous.Clear();
        _context = null;
        _resetReason = _resetReason == null || _resetReason == reason ? reason : _resetReason + "+" + reason;
        _requests = _forced = 0;
    }

    internal void End(Batch? batch)
    {
        if (batch == null || _batch != batch)
            return;
        _batch = null;
        if (batch.Rows == 0 && batch.Show == 0 && batch.Hide == 0 && batch.Sort == 0 && batch.FleetRefresh == 0
            && batch.FullRows == 0 && batch.PartialRows == 0 && batch.State != GameManager.UIState.WorldFleet)
        {
            // 首次调度往往发生在其他页签。把刚消费的失效原因留到首个有记录的舰队事件。
            if (batch.Reset != null)
                _resetReason = batch.Reset;
            return;
        }
        var predicted = batch.Rows == 0 ? 0 : 100.0 * batch.Predicted / batch.Rows;
        var verified = batch.Rows == 0 ? 0 : 100.0 * batch.Verified / batch.Rows;
        _mod.LoggerInstance.Msg(
            $"[Fleet cache probe] frame={batch.Frame} state={batch.State} trigger={batch.Trigger} selected={batch.SelectionCount} requests={batch.Requests} reset={batch.Reset ?? "-"} " +
            $"show={batch.Show} hide={batch.Hide} sort={batch.Sort} refresh={batch.FleetRefresh} all={batch.FullRows} subset={batch.PartialRows} " +
            $"rows={batch.Rows} missing={batch.Missing} first={batch.First} replaced={batch.Replaced} inputChanged={batch.ChangedInput} " +
            FormattableString.Invariant($"predicted={batch.Predicted} ({predicted:F1}%) verified={batch.Verified} ({verified:F1}%) ") +
            $"falseHit={batch.FalseHit} sameOutput={batch.SameOutput} repaint={batch.Repaint} " +
            $"changed(identity/condition/assignment/details/cost/controls)={batch.Identity}/{batch.Condition}/{batch.Assignment}/{batch.Details}/{batch.Cost}/{batch.Controls} " +
            FormattableString.Invariant($"costCalls={batch.CostCalls} costMs={Ms(batch.CostTicks):F3} costMaxMs={Ms(batch.CostMaxTicks):F3} rowMs={Ms(batch.RowTicks):F3} elapsedMs={Ms(Stopwatch.GetTimestamp() - batch.Start):F3}"));
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private void Fail(Exception error)
    {
        _failed = true;
        _previous.Clear();
        _mod.LoggerInstance.Warning($"Fleet cache probe disabled: {error}");
    }
}
