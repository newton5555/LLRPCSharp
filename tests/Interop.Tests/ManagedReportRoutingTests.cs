using LlrpDevice.Virtual;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;
using V11Messages = LlrpNet.Protocol.Messages.V1_1;
using V20Messages = LlrpNet.Protocol.Messages.V2_0;

namespace Interop.Tests;

public sealed class ManagedReportRoutingTests
{
    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public async Task UnidentifiedExternalReportsStayOnConnection(LlrpProtocolVersion version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new() { Port = 0, ProtocolVersion = version, Reports = new() { ReportInterval = TimeSpan.FromMilliseconds(25) } },
            Device = new()
            {
                Capabilities = VirtualDeviceOptions.CreateDefaultCapabilities() with { MaxNumROSpecs = 2 },
                Tags =
                [
                    new() { ElectronicProductCode = Convert.FromHexString("112233445566778899AABBCC"), AntennaId = 1 },
                    new() { ElectronicProductCode = Convert.FromHexString("992233445566778899AABBCC"), AntennaId = 2 },
                ],
            },
        });
        await host.StartAsync(ct);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(ct);
        Assert.Equal(version, reader.NegotiatedVersion);
        var external = InventorySettings.Create(b => b.Antennas(1).ReportEveryTag());
        var own = InventorySettings.Create(b => b.Antennas(2).ReportEveryTag());
        var anonymous = external with { Report = external.Report with { IncludeRoSpecId = false } };
        await reader.RoSpecs.AddDefaultAsync(600, anonymous, ct);
        await reader.RoSpecs.EnableAsync(600, ct);
        await reader.RoSpecs.StartAsync(600, ct);

        foreach (bool restart in new[] { false, true })
        {
            await using var session = restart ? await reader.StartPreparedInventoryAsync(ct) : await reader.StartInventoryAsync(own, ct);
            // Read through at least two external frames without refreshing the resource snapshot.
            int missing = 0;
            await foreach (var message in reader.ReadMessagesAsync(ct))
            {
                bool unidentified = message switch
                {
                    V101Messages.RO_ACCESS_REPORT r => r.TagReportDataItems.Any(t => t.ROSpecID is null),
                    V11Messages.RO_ACCESS_REPORT r => r.TagReportDataItems.Any(t => t.ROSpecID is null),
                    V20Messages.RO_ACCESS_REPORT r => r.TagReportDataItems.Any(t => t.ROSpecID is null),
                    _ => false,
                };
                if (unidentified && ++missing >= 2) { break; }
            }
            int received = 0;
            await foreach (var tag in session.ReadReportsAsync(ct))
            {
                Assert.Equal(session.RoSpecId, tag.RoSpecId);
                Assert.Equal("992233445566778899AABBCC", tag.EpcHex);
                if (++received == 4) { break; }
            }
            await session.StopAsync(ct);
        }
        await reader.ClearInventorySettingsAsync(ct);
        Assert.Single((await reader.ObserveResourcesAsync(ct)).RoSpecs);
        await reader.RoSpecs.StopAsync(600, ct);
        await reader.RoSpecs.DisableAsync(600, ct);
        await reader.RoSpecs.DeleteAsync(600, ct);
        await using var single = await reader.StartInventoryAsync(anonymous, ct);
        await using var reports = single.ReadReportsAsync(ct).GetAsyncEnumerator();
        Assert.True(await reports.MoveNextAsync());
        Assert.Null(reports.Current.RoSpecId);
        await reader.ClearInventorySettingsAsync(ct);
    }
}
