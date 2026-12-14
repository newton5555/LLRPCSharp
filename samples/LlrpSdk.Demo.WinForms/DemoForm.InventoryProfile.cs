using System.Text.Json;
using LlrpNet.Protocol.Parameters;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk.Demo.WinForms;

internal sealed partial class DemoForm
{
    private sealed record RfSettings(ushort Power, ushort Hop, ushort Channel);
    private sealed record ReaderInventoryDefaults(ushort[] Antennas, (byte Session, ushort Population)[] Singulation,
        RfSettings?[] Rf, uint? DurationMilliseconds);
    private sealed record InventoryUiProfile(int Version, ushort[] Antennas, int Seconds, byte Session,
        ushort Population, bool Tid, bool Phase, bool SerializedTid, bool HighRssi, RfSettings? Rf);

    // Pull only values this small UI can represent; the next scan builds a new graph.
    private static ReaderInventoryDefaults? ProjectReaderInventory(ILlrpParameter item) => item switch
    {
        P101.ROSpec r => new(
            r.SpecParameterItems.OfType<P101.AISpec>().SelectMany(a => a.AntennaIDs).Distinct().ToArray(),
            r.SpecParameterItems.OfType<P101.AISpec>().SelectMany(a => a.InventoryParameterSpecItems)
                .SelectMany(i => i.AntennaConfigurationItems).SelectMany(a => a.AirProtocolInventoryCommandSettingsItems)
                .OfType<P101.C1G2InventoryCommand>().Where(c => c.C1G2SingulationControl is not null)
                .Select(c => (c.C1G2SingulationControl!.Session, c.C1G2SingulationControl.TagPopulation)).Distinct().ToArray(),
            r.SpecParameterItems.OfType<P101.AISpec>().SelectMany(a => a.InventoryParameterSpecItems)
                .SelectMany(i => i.AntennaConfigurationItems).Select(a => a.RFTransmitter)
                .Select(t => t is null ? (RfSettings?)null : new RfSettings(t.TransmitPower, t.HopTableID, t.ChannelIndex)).Distinct().ToArray(),
            (long)r.ROBoundarySpec.ROSpecStopTrigger.ROSpecStopTriggerType == 1
                ? r.ROBoundarySpec.ROSpecStopTrigger.DurationTriggerValue : null),
        P11.ROSpec r => new(
            r.SpecParameterItems.OfType<P11.AISpec>().SelectMany(a => a.AntennaIDs).Distinct().ToArray(),
            r.SpecParameterItems.OfType<P11.AISpec>().SelectMany(a => a.InventoryParameterSpecItems)
                .SelectMany(i => i.AntennaConfigurationItems).SelectMany(a => a.AirProtocolInventoryCommandSettingsItems)
                .OfType<P11.C1G2InventoryCommand>().Where(c => c.C1G2SingulationControl is not null)
                .Select(c => (c.C1G2SingulationControl!.Session, c.C1G2SingulationControl.TagPopulation)).Distinct().ToArray(),
            r.SpecParameterItems.OfType<P11.AISpec>().SelectMany(a => a.InventoryParameterSpecItems)
                .SelectMany(i => i.AntennaConfigurationItems).Select(a => a.RFTransmitter)
                .Select(t => t is null ? (RfSettings?)null : new RfSettings(t.TransmitPower, t.HopTableID, t.ChannelIndex)).Distinct().ToArray(),
            (long)r.ROBoundarySpec.ROSpecStopTrigger.ROSpecStopTriggerType == 1
                ? r.ROBoundarySpec.ROSpecStopTrigger.DurationTriggerValue : null),
        P20.ROSpec r => new(
            r.SpecParameterItems.OfType<P20.AISpec>().SelectMany(a => a.AntennaIDs).Distinct().ToArray(),
            r.SpecParameterItems.OfType<P20.AISpec>().SelectMany(a => a.InventoryParameterSpecItems)
                .SelectMany(i => i.AntennaConfigurationItems).SelectMany(a => a.AirProtocolInventoryCommandSettingsItems)
                .OfType<P20.C1G2InventoryCommand>().Where(c => c.C1G2SingulationControl is not null)
                .Select(c => (c.C1G2SingulationControl!.Session, c.C1G2SingulationControl.TagPopulation)).Distinct().ToArray(),
            r.SpecParameterItems.OfType<P20.AISpec>().SelectMany(a => a.InventoryParameterSpecItems)
                .SelectMany(i => i.AntennaConfigurationItems).Select(a => a.RFTransmitter)
                .Select(t => t is null ? (RfSettings?)null : new RfSettings(t.TransmitPower, t.HopTableID, t.ChannelIndex)).Distinct().ToArray(),
            (long)r.ROBoundarySpec.ROSpecStopTrigger.ROSpecStopTriggerType == 1
                ? r.ROBoundarySpec.ROSpecStopTrigger.DurationTriggerValue : null),
        _ => null,
    };

    private void LoadReaderInventoryDefaults(ReaderResourceSnapshot resources)
    {
        if (resources.RoSpecs.Count == 0)
        {
            takeoverNotice.Text = "设备没有现有 ROSpec；按界面参数寻卡。";
            return;
        }
        if (resources.RoSpecs.Count != 1 || ProjectReaderInventory(resources.RoSpecs[0]) is not { } p)
        {
            takeoverNotice.Text = "无法预填多个或未知 ROSpec；请检查界面参数。";
            Log(takeoverNotice.Text);
            return;
        }
        var available = antennas.Items.Cast<AntennaChoice>().Select(a => a.Id).ToHashSet();
        if (p.Antennas.Length > 0 && p.Antennas.All(id => id == 0 || available.Contains(id)))
        {
            for (int i = 0; i < antennas.Items.Count; i++)
            {
                ushort antenna = ((AntennaChoice)antennas.Items[i]).Id;
                antennas.SetItemChecked(i, p.Antennas.Contains((ushort)0) || p.Antennas.Contains(antenna));
            }
        }
        if (p.Singulation is [(var session, var people)] && session <= 3 && people > 0)
        {
            sessionNumber.Value = session;
            population.Value = people;
        }
        if (p.Rf is [{ } rf])
        {
            overridePower.Checked = true;
            power.Value = rf.Power;
            hop.Value = rf.Hop;
            channel.Value = rf.Channel;
        }
        if (p.DurationMilliseconds is uint ms && ms % 1000 == 0 && ms / 1000 >= duration.Minimum && ms / 1000 <= duration.Maximum)
        {
            duration.Value = ms / 1000;
        }
        takeoverNotice.Text = $"连接时 ROSpec {ReadRo(resources.RoSpecs[0]).Id}：已预填可表示的参数；寻卡以界面为准。";
        Log($"已读取 ROSpec {ReadRo(resources.RoSpecs[0]).Id} 中界面可表示的参数。未映射的参数使用当前界面值；TID 和厂商选项请按需勾选。");
    }

    private InventoryUiProfile ReadInventoryProfile() => new(1,
        antennas.CheckedItems.Cast<AntennaChoice>().Select(a => a.Id).ToArray(), (int)duration.Value,
        (byte)sessionNumber.Value, (ushort)population.Value, tid.Checked, phase.Checked, serializedTid.Checked,
        highRssi.Checked, overridePower.Checked ? new((ushort)power.Value, (ushort)hop.Value, (ushort)channel.Value) : null);

    private void ApplyInventoryProfile(InventoryUiProfile profile)
    {
        var current = Connected();
        var available = antennas.Items.Cast<AntennaChoice>().Select(a => a.Id).ToHashSet();
        if (profile.Version != 1 || profile.Antennas is not { Length: > 0 } ids ||
            ids.Any(id => !available.Contains(id)) || ids.Distinct().Count() != ids.Length ||
            profile.Seconds < duration.Minimum || profile.Seconds > duration.Maximum ||
            profile.Session > 3 || profile.Population < 1)
        {
            throw new InvalidOperationException("配置版本、天线或寻卡参数不受当前界面支持；界面未修改。");
        }
        bool hasImpinj = current.Extensions.Get<LlrpSdk.Extensions.Impinj.ImpinjReaderExtension>() is not null;
        bool hasZebra = current.Extensions.Get<LlrpSdk.Extensions.Zebra.ZebraReaderExtension>() is not null;
        if ((profile.SerializedTid || profile.HighRssi) && !hasImpinj || profile.Phase && !(hasImpinj || hasZebra))
        {
            throw new InvalidOperationException("当前设备没有配置文件要求的厂商字段；界面未修改。");
        }

        for (int i = 0; i < antennas.Items.Count; i++)
        {
            antennas.SetItemChecked(i, ids.Contains(((AntennaChoice)antennas.Items[i]).Id));
        }
        duration.Value = profile.Seconds;
        sessionNumber.Value = profile.Session;
        population.Value = profile.Population;
        tid.Checked = profile.Tid;
        phase.Checked = profile.Phase;
        serializedTid.Checked = profile.SerializedTid;
        highRssi.Checked = profile.HighRssi;
        overridePower.Checked = profile.Rf is not null;
        if (profile.Rf is { } rf)
        {
            power.Value = rf.Power;
            hop.Value = rf.Hop;
            channel.Value = rf.Channel;
        }
    }

    private async Task ImportInventoryAsync()
    {
        using var file = new OpenFileDialog { Filter = "寻卡配置 (*.json)|*.json" };
        if (file.ShowDialog(this) != DialogResult.OK) { return; }
        var profile = JsonSerializer.Deserialize<InventoryUiProfile>(await File.ReadAllTextAsync(file.FileName), Json)
            ?? throw new InvalidOperationException("寻卡配置为空。");
        ApplyInventoryProfile(profile);
        state.Text = "已导入到界面；没有下发设备。";
    }

    private async Task ExportInventoryAsync()
    {
        var profile = ReadInventoryProfile();
        if (profile.Antennas.Length == 0) { throw new InvalidOperationException("请先选至少一根天线。"); }
        using var file = new SaveFileDialog { Filter = "寻卡配置 (*.json)|*.json", FileName = "inventory-ui.json" };
        if (file.ShowDialog(this) != DialogResult.OK) { return; }
        await File.WriteAllTextAsync(file.FileName, JsonSerializer.Serialize(profile, Json));
        state.Text = "已导出界面寻卡参数；设备未修改。";
    }
}
