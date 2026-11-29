using System;
using MelonLoader;

[assembly: MelonInfo(typeof(CampaignFleetManagement.Mod), "Campaign Fleet Management", "0.1.0", "RavenHu001")]
[assembly: MelonGame("Game Labs", "Ultimate Admiral Dreadnoughts")]
// 由 OnInitializeMelon 统一注册补丁，以便入口绑定失败时撤回本 Mod 的整组补丁。
[assembly: HarmonyDontPatchAll]

namespace CampaignFleetManagement;

public sealed class Mod : MelonMod
{
    internal static Mod? Instance { get; private set; }
    internal MapPortPicker Picker { get; private set; } = null!;
    private MelonPreferences_Entry<bool>? _probeLogs;
    private MelonPreferences_Entry<bool>? _probeOnly;
    private bool _installed;

    internal bool ProbeLogs => _probeLogs?.Value == true;

    // 探针模式仍观察原版事件。MapPortPicker 不会提供入口或接管输入。
    internal bool ProbeOnly => _probeOnly?.Value == true;

    public override void OnInitializeMelon()
    {
        Instance = this;
        Picker = new MapPortPicker(this);
        var preferences = MelonPreferences.CreateCategory("CampaignFleetManagement");
        _probeLogs = preferences.CreateEntry("ProbeLogs", true, description: "Log fleet port picker diagnostics.");
        _probeOnly = preferences.CreateEntry("ProbeOnly", false, description: "Run passive diagnostics without adding map selection.");
        try
        {
            PortSelectionPatches.Install(HarmonyInstance);
            _installed = true;
            LoggerInstance.Msg("Fleet port selection hooks installed.");
        }
        catch (Exception error)
        {
            // 安装可能在注册一部分入口后失败。撤回已注册的补丁，让原版菜单继续工作。
            HarmonyInstance.UnpatchSelf();
            LoggerInstance.Error($"Fleet port selection unavailable: {error}");
        }
    }

    public override void OnUpdate()
    {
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

    public override void OnDeinitializeMelon() => Picker?.Discard();

    internal void Probe(string message)
    {
        if (ProbeLogs)
            LoggerInstance.Msg($"[Port probe] {message}");
    }
}
