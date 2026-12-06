using System;
using Il2Cpp;
using MelonLoader;

[assembly: MelonInfo(typeof(CampaignFleetManagement.Mod), "Campaign Fleet Management", "1.0.0", "RavenHu001")]
[assembly: MelonGame("Game Labs", "Ultimate Admiral Dreadnoughts")]
// 由 OnInitializeMelon 统一注册补丁，以便入口绑定失败时撤回本 Mod 的整组补丁。
[assembly: HarmonyDontPatchAll]

namespace CampaignFleetManagement;

public sealed class Mod : MelonMod
{
    internal static Mod? Instance { get; private set; }
    internal MapPortPicker Picker { get; private set; } = null!;
    internal FleetViewport FleetRows { get; private set; } = null!;
    internal FleetViewport SubmarineRows { get; private set; } = null!;
    internal FleetRefreshProbe? RefreshProbe { get; private set; }
    internal StandingFleetController? StandingFleets { get; private set; }
    internal ConstructionPanel? Construction { get; private set; }
    internal ThemeLibrary? Themes { get; private set; }
    private ThemeMenu? _themeMenu;
    private float _nextThemeMenuRetry;
    private FleetPersistence? _fleetPersistence;
    private HarmonyLib.Harmony? _standingFleetHarmony;
    private float _nextFleetRetry;
    private float _nextConstructionRetry;
    internal bool CanRetainFleetMap { get; private set; }
    private MelonPreferences_Entry<bool>? _probeLogs;
    private MelonPreferences_Entry<bool>? _probeOnly;
    private HarmonyLib.Harmony? _cameraHarmony;
    private HarmonyLib.Harmony? _mapInputHarmony;
    private HarmonyLib.Harmony? _viewportHarmony;
    private HarmonyLib.Harmony? _submarineViewportHarmony;
    private HarmonyLib.Harmony? _refreshProbeHarmony;
    private bool _installed;

    internal bool ProbeLogs => _probeLogs?.Value == true;

    // 探针模式仍观察原版事件。MapPortPicker 不会提供入口或接管输入。
    internal bool ProbeOnly => _probeOnly?.Value == true;

    public override void OnInitializeMelon()
    {
        Instance = this;
        Picker = new MapPortPicker(this);
        FleetRows = new FleetViewport(this, GameManager.UIState.WorldFleet);
        SubmarineRows = new FleetViewport(this, GameManager.UIState.WorldSubmarines);
        var preferences = MelonPreferences.CreateCategory("CampaignFleetManagement");
        _probeLogs = preferences.CreateEntry("ProbeLogs", true, description: "Log fleet port picker diagnostics.");
        _probeOnly = preferences.CreateEntry("ProbeOnly", false, description: "Run passive diagnostics without adding map selection.");
        if (!ProbeOnly) Themes = new ThemeLibrary(preferences, LoggerInstance);
        // 共用输入独立于常备舰队的附属存档。附属存档入口绑定失败时，仍可在地图分配原版完工港。
        var mapInputHarmony = new HarmonyLib.Harmony(HarmonyInstance.Id + ".MapInput");
        try
        {
            FleetPanelInput.Install(mapInputHarmony);
            _mapInputHarmony = mapInputHarmony;
            if (!ProbeOnly) Construction = new ConstructionPanel(this);
            LoggerInstance.Msg("Shared campaign map input hooks installed.");
        }
        catch (Exception error)
        {
            mapInputHarmony.UnpatchSelf();
            LoggerInstance.Error($"Campaign map input unavailable: {error}");
        }
        if (!ProbeOnly && _mapInputHarmony != null)
        {
            // 名册与选港分组安装。若本机构建的存档钩子不匹配，不向玩家开放无法保存的编制；
            // 同时撤销这一组已装钩子，其他补丁仍可独立使用。
            var hooks = new HarmonyLib.Harmony(HarmonyInstance.Id + ".StandingFleets");
            try
            {
                StandingFleets = new StandingFleetController(this);
                _fleetPersistence = new FleetPersistence(StandingFleets);
                _fleetPersistence.Install(hooks);
                FleetRepairHooks.Install(hooks);
                _standingFleetHarmony = hooks;
                LoggerInstance.Msg("Standing fleet roster and campaign save hooks installed.");
            }
            catch (Exception error)
            {
                hooks.UnpatchSelf();
                _fleetPersistence?.Dispose();
                StandingFleets?.Dispose();
                StandingFleets = null;
                LoggerInstance.Error($"Standing fleets unavailable: {error}");
            }
        }
        if (_mapInputHarmony != null)
        {
            try
            {
                PortSelectionPatches.Install(HarmonyInstance);
                _installed = true;
                LoggerInstance.Msg("Fleet port selection hooks installed.");
            }
            catch (Exception error)
            {
                HarmonyInstance.UnpatchSelf();
                LoggerInstance.Error($"Fleet port selection unavailable: {error}");
            }
        }

        if (_installed)
        {
            // 镜头补丁绑定失败时，地图选港仍可切到真实 WorldMap。此时跳过保留舰队页的优化。
            var cameraHarmony = new HarmonyLib.Harmony(HarmonyInstance.Id + ".FleetMapCamera");
            try
            {
                FleetMapCameraPatches.Install(cameraHarmony);
                _cameraHarmony = cameraHarmony;
                CanRetainFleetMap = true;
            }
            catch (Exception error)
            {
                cameraHarmony.UnpatchSelf();
                LoggerInstance.Warning($"Retained fleet map camera unavailable: {error}");
            }
        }

        // 可见行补丁使用独立的 Harmony ID，绑定失败时保留地图选港。
        var fleetHarmony = new HarmonyLib.Harmony(HarmonyInstance.Id + ".FleetViewport");
        try
        {
            FleetViewportPatches.Install(fleetHarmony);
            _viewportHarmony = fleetHarmony;
            LoggerInstance.Msg("Fleet viewport hooks installed.");
        }
        catch (Exception error)
        {
            fleetHarmony.UnpatchSelf();
            LoggerInstance.Warning($"Fleet viewport unavailable: {error}");
        }

        // 潜艇原版入口在独立补丁组中。签名不兼容时仅撤销这一组，舰队视口和地图选港可继续工作。
        var submarineHarmony = new HarmonyLib.Harmony(HarmonyInstance.Id + ".SubmarineViewport");
        try
        {
            FleetViewportPatches.InstallSubmarines(submarineHarmony);
            _submarineViewportHarmony = submarineHarmony;
            LoggerInstance.Msg("Submarine viewport hooks installed.");
        }
        catch (Exception error)
        {
            submarineHarmony.UnpatchSelf();
            LoggerInstance.Warning($"Submarine viewport unavailable: {error}");
        }

        // 启动时从隔离测试进程启用。普通运行既不分配探针状态，也不注册这些补丁。
        if (Environment.GetEnvironmentVariable("CFM_FLEET_CACHE_PROBE") == "1")
        {
            var probeHarmony = new HarmonyLib.Harmony(HarmonyInstance.Id + ".FleetRefreshProbe");
            try
            {
                RefreshProbe = new FleetRefreshProbe(this);
                FleetRefreshProbePatches.Install(probeHarmony);
                _refreshProbeHarmony = probeHarmony;
                LoggerInstance.Msg("Fleet cache probe installed (observation only).");
            }
            catch (Exception error)
            {
                RefreshProbe = null;
                probeHarmony.UnpatchSelf();
                LoggerInstance.Warning($"Fleet cache probe unavailable: {error}");
            }
        }
    }

    public override void OnUpdate()
    {
        UpdateThemes();
        // 两个名册和智能归港的分帧复核都在下方更新。先确定右键归属、应用回退，
        // 避免面板各自消费同一次点击，也避免待取消的确认在这个松手帧发出。
        FleetPanelInput.UpdateFleetMovePress();
        FleetPanelInput.UpdateRightBack();
        if (Construction != null && UnityEngine.Time.unscaledTime >= _nextConstructionRetry)
        {
            try { Construction.Update(); }
            catch (Exception error)
            {
                Construction.Hide();
                _nextConstructionRetry = UnityEngine.Time.unscaledTime + 3f;
                LoggerInstance.Warning($"Construction map roster update failed: {error}");
            }
        }
        if (StandingFleets != null && UnityEngine.Time.unscaledTime >= _nextFleetRetry)
        {
            try { StandingFleets.Update(); }
            catch (Exception error)
            {
                // 切场景时引擎对象可能失效。暂时收起面板，避免逐帧重复报错。
                StandingFleets.Hide();
                _nextFleetRetry = UnityEngine.Time.unscaledTime + 3f;
                LoggerInstance.Warning($"Standing fleet update failed: {error}");
            }
        }
        if (!_installed)
            return;

        try
        {
            // 选港确认只在 Unity 主线程推进。事件回调排队后，由后续帧切换页面。
            Picker.Update();
        }
        catch (Exception error)
        {
            Picker.Discard();
            LoggerInstance.Warning($"Fleet port picker failed: {error}");
        }
    }

    private void UpdateThemes()
    {
        if (Themes is not { } themes) return;
        using (var retired = themes.Update())
        {
            if (retired != null)
            {
                Construction?.InvalidateTheme();
                StandingFleets?.InvalidateTheme();
                Picker?.RefreshTheme();
            }
        }
        if (UnityEngine.Time.unscaledTime < _nextThemeMenuRetry) return;
        try
        {
            if (ThemeMenu.CanShow())
            {
                if (_themeMenu is not { Alive: true }) _themeMenu = new ThemeMenu(themes);
                _themeMenu.Update();
            }
            else CloseThemeMenu();
        }
        catch (Exception error)
        {
            CloseThemeMenu();
            _nextThemeMenuRetry = UnityEngine.Time.unscaledTime + 3f;
            LoggerInstance.Warning($"Fleet theme menu unavailable: {error.Message}");
        }
    }

    private void CloseThemeMenu()
    {
        _themeMenu?.Dispose();
        _themeMenu = null;
    }

    public override void OnLateUpdate()
    {
        if (_viewportHarmony != null)
            FleetRows.Update();
        if (_submarineViewportHarmony != null)
            SubmarineRows.Update();
    }

    public override void OnDeinitializeMelon()
    {
        // 恢复 Unity 对象时可能同步触发原版回调。先解除这些钩子对本实例的访问，
        // 再还原界面并撤回由独立 Harmony ID 安装的补丁。
        Instance = null;
        FleetPanelInput.ResetRightBack();
        FleetPanelInput.ResetFleetMovePress();
        _standingFleetHarmony?.UnpatchSelf();
        _mapInputHarmony?.UnpatchSelf();
        Construction?.Reset();
        Construction = null;
        _fleetPersistence?.Dispose();
        StandingFleets?.Dispose();
        StandingFleets = null;
        CloseThemeMenu();
        Picker?.Dispose();
        Themes?.Dispose();
        Themes = null;
        FleetRows?.Reset();
        SubmarineRows?.Reset();
        _cameraHarmony?.UnpatchSelf();
        _viewportHarmony?.UnpatchSelf();
        _submarineViewportHarmony?.UnpatchSelf();
        _refreshProbeHarmony?.UnpatchSelf();
    }

    internal void Probe(string message)
    {
        if (ProbeLogs)
            LoggerInstance.Msg($"[Port probe] {message}");
    }
}
