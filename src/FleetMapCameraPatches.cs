using System;
using HarmonyLib;
using Il2Cpp;

namespace CampaignFleetManagement;

/// <summary>让保留舰队页的选港会话复用现有的战役镜头输入。</summary>
internal static class FleetMapCameraPatches
{
    [ThreadStatic]
    private static bool _allowMapInput;

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var update = AccessTools.DeclaredMethod(typeof(Cam), nameof(Cam.Update))
            ?? throw new MissingMethodException(nameof(Cam), nameof(Cam.Update));
        var isWorldMap = AccessTools.PropertyGetter(typeof(GameManager), nameof(GameManager.IsWorldMap))
            ?? throw new MissingMethodException(nameof(GameManager), nameof(GameManager.IsWorldMap));

        // 原版 Cam.Update 检查 IsWorldMap 后才读拖动、滚轮和键盘输入。TAF 在 Update 的
        // Prefix 中接管镜头，沿用同一判断，因此这里要比它先进入上下文，即使它随后跳过原版。
        harmony.Patch(update,
            prefix: new HarmonyMethod(typeof(FleetMapCameraPatches), nameof(BeginCameraUpdate)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(FleetMapCameraPatches), nameof(EndCameraUpdate)) { priority = Priority.Last });
        harmony.Patch(isWorldMap,
            postfix: new HarmonyMethod(typeof(FleetMapCameraPatches), nameof(AllowMapInput)) { priority = Priority.Last });
    }

    private static void BeginCameraUpdate(out bool __state)
    {
        __state = _allowMapInput;
        _allowMapInput = Mod.Instance?.Picker.IsRetainedMapActive == true;
    }

    // 只在同步镜头更新期间调整此查询。实际 UI 状态仍是 WorldFleet，其他更新按原状态工作。
    // Finalizer 同时覆盖原版被跳过和镜头代码抛出异常的情形，并保留外层嵌套调用的上下文。
    private static void EndCameraUpdate(bool __state) => _allowMapInput = __state;

    private static void AllowMapInput(ref bool __result)
    {
        if (_allowMapInput)
            __result = true;
    }
}
