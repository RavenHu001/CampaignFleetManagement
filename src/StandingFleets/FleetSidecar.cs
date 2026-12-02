using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;

namespace CampaignFleetManagement;

/// <summary>一份战役二进制快照配一份编制文件。这里仅处理普通文件，便于用存档副本独立验证。</summary>
internal static class FleetSidecar
{
    private const int Format = 1;
    private const string Suffix = ".fleets.json";
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    private sealed class Envelope
    {
        public int Version { get; set; }
        public string? CampaignSha256 { get; set; }
        public StandingFleet[]? Fleets { get; set; }
        public Dictionary<string, DeferredMove> Orders { get; set; } = new();
        public FleetSnapshot Snapshot() => new(Fleets!, Orders);
    }

    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static void Write(string campaignPath, string campaignHash, FleetSnapshot snapshot)
    {
        var primary = campaignPath + Suffix;
        var next = JsonSerializer.SerializeToUtf8Bytes(new Envelope
        {
            Version = Format, CampaignSha256 = campaignHash, Fleets = snapshot.Fleets, Orders = snapshot.Orders
        }, Json);

        if (File.Exists(primary))
        {
            var previous = File.ReadAllBytes(primary);
            if (next.AsSpan().SequenceEqual(previous))
                return;

            // 原版槽位会覆盖，也允许在同一回合仅改舰队编制再保存。保留上一份实际配套文件。
            // 文件名同时含战役和名册摘要，同一原档字节的两版编制不会互相覆盖。损坏的原件也可取回。
            var previousHash = "unreadable";
            try
            {
                var envelope = JsonSerializer.Deserialize<Envelope>(previous, Json);
                if (envelope?.CampaignSha256 is { Length: 64 } hash && IsHex(hash))
                    previousHash = hash.ToUpperInvariant();
            }
            catch (JsonException) { }
            var history = primary + ".history";
            Directory.CreateDirectory(history);
            var backup = Path.Combine(history, previousHash + "." + Hash(previous) + ".json");
            if (!File.Exists(backup))
                Publish(backup, previous);
        }
        Publish(primary, next);
    }

    // 暂存与目标同目录，Move 发生在同一卷上。写入、归档或替换失败由调用者提示，
    // 不会通过先删除旧文件的方式强行覆盖，也不会向游戏的 .bin 文件写入任何内容。
    private static void Publish(string target, byte[] bytes)
    {
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    internal static FleetSnapshot Read(string campaignPath, string campaignHash, out string notice)
    {
        var primary = campaignPath + Suffix;
        notice = "";
        if (File.Exists(primary))
        {
            var envelope = ReadEnvelope(primary);
            if (string.Equals(envelope.CampaignSha256, campaignHash, StringComparison.OrdinalIgnoreCase))
                return envelope.Snapshot();
        }

        // 旧槽位二进制可能由玩家单独回滚。仅有一个确切的历史配对才可自动恢复；
        // 若相同快照字节有两版名册，需要玩家同时还原所需的 .fleets.json。
        var history = primary + ".history";
        if (Directory.Exists(history))
        {
            FleetSnapshot? found = null;
            foreach (var file in Directory.EnumerateFiles(history, campaignHash + ".*.json"))
            {
                var candidate = ReadEnvelope(file);
                if (!string.Equals(candidate.CampaignSha256, campaignHash, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (found != null)
                {
                    notice = "这份战役快照对应多版舰队编制。请同时还原配套的 .fleets.json；本次以空名册开始。";
                    return FleetSnapshot.Empty();
                }
                found = candidate.Snapshot();
            }
            if (found != null)
            {
                notice = "已按战役快照从本槽位的历史记录恢复舰队编制。";
                return found;
            }
        }
        notice = "这份战役快照没有配套的舰队编制，本次以空名册开始。";
        return FleetSnapshot.Empty();
    }

    private static Envelope ReadEnvelope(string path)
    {
        var envelope = JsonSerializer.Deserialize<Envelope>(File.ReadAllBytes(path), Json);
        if (envelope == null || envelope.Version != Format || envelope.Fleets == null || envelope.Orders == null ||
            envelope.CampaignSha256 is not { Length: 64 } hash || !IsHex(hash))
            throw new InvalidDataException("舰队文件格式、版本或快照摘要无效。");

        foreach (var (id, order) in envelope.Orders)
            if (!Guid.TryParse(id, out _) || order?.Destination is not { } target
                || !float.IsFinite(target.X) || !float.IsFinite(target.Y) || !float.IsFinite(target.Z)
                || string.IsNullOrWhiteSpace(order.Reason) || ((order.WholeFleet || order.RepairReturn) && string.IsNullOrWhiteSpace(order.FleetId))
                || (order.SplitCenterId != null && (!order.WholeFleet || string.IsNullOrWhiteSpace(order.SplitCenterId)
                    || string.IsNullOrWhiteSpace(target.PortId))))
                throw new InvalidDataException("舰队文件中存在无效的待执行命令。");

        // 舰艇存在性要等游戏建好现役舰表才可判断，重复归属和旗舰等编制规则也由
        // FleetRoster.Restore 一次性检验。文件层只负责快照的结构和配对。
        return envelope;
    }

    private static bool IsHex(string value)
    {
        foreach (var digit in value)
            if (!Uri.IsHexDigit(digit))
                return false;
        return true;
    }
}
