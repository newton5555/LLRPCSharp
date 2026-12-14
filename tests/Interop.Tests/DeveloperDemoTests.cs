using System.Collections.Concurrent;
using LlrpDevice.Server;
using LlrpDevice.Virtual;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using LlrpSdk.Demo;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace Interop.Tests;

public sealed class DeveloperDemoTests
{
    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public async Task Demo_PublicSdkScenariosExecuteAndCleanResources(LlrpProtocolVersion version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        const string epc = "E28011710000020D056E9BEE";
        const string tid = "E20034120123456789ABCDEF";
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = version, KeepAliveInterval = TimeSpan.FromMilliseconds(150),
                Reports = new LlrpDeviceReportOptions { ReportInterval = TimeSpan.FromMilliseconds(25), ReportCount = 0, Repeat = true },
            },
            Device = new VirtualDeviceOptions
            {
                Capabilities = VirtualDeviceOptions.CreateDefaultCapabilities() with { MaxNumberOfGpos = 1 },
                Tags = [new VirtualTagDefinition { ElectronicProductCode = Convert.FromHexString(epc), Tid = Convert.FromHexString(tid) }],
            },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        var info = await Invoke("info");
        Assert.Contains($"Connected: {version}", info);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);

        foreach (var scenario in new[] { "inventory", "inventory-tid", "prepared", "plan", "expert" })
        {
            received.Clear();
            var result = await Invoke(scenario, "--yes");
            Assert.Contains("EPC=" + epc, result);
            Assert.Contains("cleared.", result);
            if (scenario == "inventory-tid")
            {
                Assert.True(result.Split('\n').Count(line => line.Contains("TID=" + tid, StringComparison.Ordinal)) >= 2, result);
                Assert.Contains(V101.ADD_ACCESSSPEC.MessageType, received);
                Assert.Contains(V101.ENABLE_ACCESSSPEC.MessageType, received);
                Assert.Contains(V101.DELETE_ACCESSSPEC.MessageType, received);
            }
            Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
            await WaitForReaderSlotAsync();
            await using var inspector = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
            await inspector.ConnectAsync(timeout.Token);
            var resources = await inspector.ObserveResourcesAsync(timeout.Token);
            Assert.Empty(resources.RoSpecs);
            Assert.Empty(resources.AccessSpecs);
        }
        Assert.Contains("TID=" + tid, await Invoke("read-tid", epc, "--yes"));
        Assert.Contains("User=00000000", await Invoke("read-user", epc, "--yes"));
        Assert.Contains("User=ABCD1234", await Invoke("write-user", epc, "ABCD1234", "--yes"));
        var sequence = await Invoke("sequence", epc, "--yes");
        Assert.Contains("data=" + tid, sequence);
        Assert.Contains("data=ABCD1234", sequence);
        Assert.Contains("GPO 1=on", await Invoke("gpo", "1", "on", "--yes"));
        Assert.Contains("GPO 1=off", await Invoke("gpo", "1", "off", "--yes"));
        var events = await Invoke("events");
        Assert.Matches(@"Keepalives observed: [1-9][0-9]*", events);
        received.Clear();
        const string newEpc = "E28011710000020D056E9BEF";
        Assert.Contains("EPC verified: " + newEpc, await Invoke("write-epc", epc, newEpc, "--yes"));
        Assert.Contains("TID=" + tid, await Invoke("read-tid", newEpc, "--yes"));
        Assert.Contains("User=ABCD1234", await Invoke("read-user", newEpc, "--yes"));
        const string shorter = "12345678";
        Assert.Contains("EPC verified: " + shorter, await Invoke("write-epc", newEpc, shorter, "--yes"));
        Assert.Contains("EPC verified: " + epc, await Invoke("write-epc", shorter, epc, "--yes"));
        received.Clear();
        Assert.Contains("5000 ms", await Invoke("keepalive", "5000", "--yes"));
        Assert.Contains(V101.SET_READER_CONFIG.MessageType, received);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);

        async Task WaitForReaderSlotAsync()
        {
            // The host admits one client. A disposed client socket does not mean
            // the server has finished processing the disconnect.
            while (host.ConnectedClientCount != 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
            }
        }

        async Task<string> Invoke(string scenario, params string[] extra)
        {
            await WaitForReaderSlotAsync();
            using var output = new StringWriter();
            using var error = new StringWriter();
            int code = await DemoApplication.RunAsync([scenario, "127.0.0.1", host.BoundPort.ToString(), ..extra], output, error, timeout.Token);
            Assert.True(code == 0, scenario + ": " + output + error);
            return output.ToString();
        }
    }

    [Fact]
    public async Task Demo_ImpinjPlanUsesMatchingVirtualProfile()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = VirtualLlrpDeviceHost.Create(new VirtualDeviceHostOptions { ProfileId = VirtualDeviceProfiles.ImpinjR420Id, Port = 0 });
        await host.StartAsync(timeout.Token);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = await DemoApplication.RunAsync(["impinj-plan", "127.0.0.1", host.BoundPort.ToString()], output, error, timeout.Token);
        Assert.True(code == 0, output.ToString() + error);
        Assert.Contains("No inventory deployed.", output.ToString());
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        Assert.Empty((await reader.ObserveResourcesAsync(timeout.Token)).RoSpecs);
    }

    [Fact]
    public async Task Demo_ZebraPlanCompilesForMatchingIdentityAndRejectsUnmatchedVendor()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0 },
            Device = new VirtualDeviceOptions
            {
                Identity = VirtualDeviceOptions.CreateDefaultIdentity() with { ManufacturerId = 161, ModelId = 96008, FirmwareVersion = "3.32.37.0" },
            },
        });
        await host.StartAsync(timeout.Token);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, await DemoApplication.RunAsync(["zebra-plan", "127.0.0.1", host.BoundPort.ToString()], output, error, timeout.Token));
        Assert.Contains("No inventory deployed.", output.ToString());
        Assert.Equal(1, await DemoApplication.RunAsync(["impinj-plan", "127.0.0.1", host.BoundPort.ToString()], output, error, timeout.Token));
        Assert.Contains("not active", error.ToString());
    }

    [Theory]
    [InlineData("inventory", "127.0.0.1", "1")]
    [InlineData("keepalive", "127.0.0.1", "1", "5000")]
    [InlineData("read-tid", "127.0.0.1", "1", "bad", "--yes")]
    [InlineData("info", "127.0.0.1", "0")]
    [InlineData("write-user", "127.0.0.1", "1", "1234", "ABCD", "--yes")]
    [InlineData("write-epc", "127.0.0.1", "1", "1234", "5678")]
    [InlineData("gpo", "127.0.0.1", "1", "0", "on", "--yes")]
    public async Task Demo_RejectsUnconfirmedOrInvalidInput(string scenario, string host, string port, params string[] rest)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(2, await DemoApplication.RunAsync([scenario, host, port, ..rest], output, error));
    }
}
