using System;
using System.IO;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace CampaignFleetManagement;

/// <summary>把名册配对到实际写入或读取的战役快照。所有钩子只观察原版，不更改其返回值或参数。</summary>
internal sealed class FleetPersistence
{
    private readonly StandingFleetController _controller;
    private static FleetPersistence? _active;

    // 原版 SaveInternal 同步经历 GetStore → 序列化 → WriteByte。按线程和调用作用域记录，
    // 不把设置文件、战斗文件、其他线程的读写或提前返回的保存请求识别成战役保存。
    [ThreadStatic] private static SaveAttempt? _saving;
    [ThreadStatic] private static bool _readingCampaign;

    private sealed class SaveAttempt
    {
        internal readonly string Path;
        internal StandingFleet[]? Fleets;
        internal SaveAttempt(string path) => Path = path;
    }

    internal FleetPersistence(StandingFleetController controller) => _controller = controller;

    internal void Install(HarmonyLib.Harmony harmony)
    {
        // 当前 UAD 1.7.0.0 的实际读档在 LoadCampaign 编译生成的迭代器内。存档选择页也会
        // 多次调用同一个 GetSaveContents 读取预览，因此不能直接在 GetSaveContents 后切换名册。
        Bind(typeof(GameManager), nameof(GameManager.SaveInternal), new[] { typeof(bool), typeof(bool) },
            before: nameof(BeforeSave), finallyDo: nameof(EndSave));
        Bind(typeof(CampaignController), nameof(CampaignController.GetStore), Type.EmptyTypes,
            after: nameof(OnCampaignSnapshot));
        Bind(typeof(Storage), nameof(Storage.WriteByte), new[] { typeof(string), typeof(Il2CppStructArray<byte>) },
            after: nameof(AfterWrite));
        Bind(typeof(GameManager._LoadCampaign_d__98), nameof(GameManager._LoadCampaign_d__98.MoveNext), Type.EmptyTypes,
            before: nameof(BeforeLoadStep), finallyDo: nameof(EndLoadStep));
        Bind(typeof(GameManager), nameof(GameManager.GetSaveContents), new[] { typeof(string), typeof(int) },
            after: nameof(AfterRead));
        Bind(typeof(GameManager), nameof(GameManager.UnloadCampaign), Type.EmptyTypes, after: nameof(AfterUnload));
        _active = this;

        void Bind(Type type, string method, Type[] args, string? before = null, string? after = null,
            string? finallyDo = null)
        {
            var target = AccessTools.DeclaredMethod(type, method, args)
                ?? throw new MissingMethodException(type.FullName, method);
            HarmonyMethod? Hook(string? name) => name == null ? null : new HarmonyMethod(typeof(FleetPersistence), name);
            harmony.Patch(target, prefix: Hook(before), postfix: Hook(after), finalizer: Hook(finallyDo));
        }
    }

    internal void Dispose()
    {
        if (_active == this)
            _active = null;
        _saving = null;
        _readingCampaign = false;
    }

    private static void BeforeSave(GameManager __instance, out SaveAttempt? __state)
    {
        __state = _saving;
        _saving = null;
        if (_active == null)
            return;
        try
        {
            _saving = new SaveAttempt(Path.GetFullPath(__instance.GetSavePath()));
        }
        catch (Exception error) { _active._controller.Report("无法确定战役存档路径：" + error.Message); }
    }

    private static void EndSave(SaveAttempt? __state) => _saving = __state;

    private static void OnCampaignSnapshot()
    {
        if (_active == null || _saving == null)
            return;
        try
        {
            // GetStore 已汇总本次游戏状态，名册在这里深拷贝。写成功前发生的后续编制修改
            // 留给下一次保存。没有生成战役快照的调用不会发布或覆盖配套文件。
            _saving.Fleets = _active._controller.Snapshot();
        }
        catch (Exception error) { _active._controller.Report("无法保存本次舰队名册：" + error.Message); }
    }

    private static void AfterWrite(Il2CppStructArray<byte> __1, string __result)
    {
        var attempt = _saving;
        if (_active == null || attempt?.Fleets == null || string.IsNullOrEmpty(__result))
            return;
        try
        {
            // 本机的 Storage.WriteByte 在 File.WriteAllBytes 成功后返回实际完整路径。
            // 核对它与 SaveInternal 当前所用槽位一致，再以该次原始字节计算摘要。
            var written = Path.GetFullPath(__result);
            if (!string.Equals(written, attempt.Path, StringComparison.OrdinalIgnoreCase))
                return;
            var fleets = attempt.Fleets;
            attempt.Fleets = null;
            FleetSidecar.Write(written, FleetSidecar.Hash(__1.AsSpan()), fleets);
        }
        catch (Exception error) { _active._controller.Report("战役已保存，舰队编制写入失败：" + error.Message); }
    }

    private static void BeforeLoadStep(GameManager._LoadCampaign_d__98 __instance, out bool __state)
    {
        __state = _readingCampaign;
        // 该版本第一次 yield 后以状态 1 继续，同一步先卸载旧战役，再读取用户所选快照。
        // 加载器的其他阶段（例如重建 UI）和从菜单列举存档槽都不能替换当前名册。
        _readingCampaign = _active != null && __instance.__1__state == 1;
    }

    private static void EndLoadStep(bool __state) => _readingCampaign = __state;

    private static void AfterRead(GameManager __instance, string? __0, int __1, Il2CppStructArray<byte>? __result)
    {
        if (_active == null || !_readingCampaign || __result == null || __result.Length == 0)
            return;
        _readingCampaign = false;
        try
        {
            // filename 非空时游戏按显式文件名加载（例如备份），否则从实际槽号取得文件名。
            // 两条路径都通过 Storage 解析目录，因而同样支持隔离测试和更改存档前缀的 Mod。
            var name = string.IsNullOrEmpty(__0) ? __instance.GetCampaignSaveName(__1) : __0;
            var path = Path.GetFullPath(Storage.GetSavePath(name));
            var fleets = FleetSidecar.Read(path, FleetSidecar.Hash(__result.AsSpan()), out var notice);
            _active._controller.QueueRestore(fleets, notice);
        }
        catch (Exception error)
        {
            _active._controller.QueueRestore(Array.Empty<StandingFleet>(), "舰队编制读取失败，本次以空名册开始：" + error.Message);
        }
    }

    // 从战役退至菜单或开始加载另一战役时先解除旧编制。实际存档读取若成功，会用新快照覆盖
    // 空的待恢复项。由控制器等港口、舰艇和特遣舰队全部就绪后，再按 GUID 解析成员。
    private static void AfterUnload() => _active?._controller.QueueRestore(Array.Empty<StandingFleet>(), "");
}
