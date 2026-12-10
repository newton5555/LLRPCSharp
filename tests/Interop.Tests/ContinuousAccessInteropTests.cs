using LlrpDevice.Server;
using LlrpDevice.Virtual;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;

namespace Interop.Tests;

public sealed class ContinuousAccessInteropTests
{
    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public async Task ContinuousTidAndEpcWriteDistinguishTagsSharingPrefix(LlrpProtocolVersion version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        const string shortEpc = "11223344";
        const string longEpc = "1122334455667788";
        const string shortTid = "E20011111111111111111111";
        const string longTid = "E20022222222222222222222";
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = version,
                Reports = new LlrpDeviceReportOptions { ReportInterval = TimeSpan.FromMilliseconds(25), Repeat = true },
            },
            Device = new VirtualDeviceOptions
            {
                RfSimulation = new VirtualRfSimulationOptions { SingleTagProbability = 0, MaxTagsPerRound = 2 },
                Tags = [
                    new VirtualTagDefinition { ElectronicProductCode = Convert.FromHexString(shortEpc), Tid = Convert.FromHexString(shortTid) },
                    new VirtualTagDefinition { ElectronicProductCode = Convert.FromHexString(longEpc), Tid = Convert.FromHexString(longTid) },
                ],
            },
        });
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        var counts = new Dictionary<string, int>();
        var expected = new Dictionary<string, string> { [shortEpc] = shortTid, [longEpc] = longTid };
        var settings = InventorySettings.Create(b => b.WithTid().ReportEveryTag());
        try
        {
            var session = await reader.StartInventoryAsync(settings, timeout.Token);
            await foreach (var report in session.ReadReportsAsync(timeout.Token))
            {
                if (report.TidHex.Length == 0) { continue; }
                Assert.Equal(expected[report.EpcHex], report.TidHex);
                counts[report.EpcHex] = counts.GetValueOrDefault(report.EpcHex) + 1;
                if (expected.Keys.All(epc => counts.GetValueOrDefault(epc) >= 2)) { break; }
            }
            Assert.All(expected.Keys, epc => Assert.True(counts.GetValueOrDefault(epc) >= 2));
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await reader.ClearInventorySettingsAsync(cleanup.Token);
        }
        // Select only the four-word EPC by the five PC length bits.
        var pcSelection = new TagSelection
        {
            MemoryBank = TagMemoryBank.ElectronicProductCode,
            BitPointer = 16, BitLength = 5, Mask = new byte[] { 0xf8 }, Data = new byte[] { 0x20 },
        };
        var pcSelected = await reader.ReadTidAsync(pcSelection, cancellationToken: timeout.Token);
        Assert.True(pcSelected.Success, pcSelected.Error);
        Assert.Equal(longTid, pcSelected.ReadDataHex);
        Assert.Equal(longEpc, pcSelected.Tag.EpcHex);
        const string newEpc = "AABBCCDD";
        var written = await reader.WriteEpcAsync(TagSelection.ByTid(shortTid), newEpc, cancellationToken: timeout.Token);
        Assert.True(written.Success, written.Error);
        var shortRead = await reader.ReadTidAsync(TagSelection.ByTid(shortTid), cancellationToken: timeout.Token);
        var longRead = await reader.ReadTidAsync(TagSelection.ByTid(longTid), cancellationToken: timeout.Token);
        Assert.True(shortRead.Success, shortRead.Error);
        Assert.True(longRead.Success, longRead.Error);
        Assert.Equal(newEpc, shortRead.Tag.EpcHex);
        Assert.Equal(longEpc, longRead.Tag.EpcHex);
        var resources = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Empty(resources.RoSpecs);
        Assert.Empty(resources.AccessSpecs);
    }
}
