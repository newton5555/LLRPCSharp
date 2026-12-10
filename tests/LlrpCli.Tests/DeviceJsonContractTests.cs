using System.Text.Json;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;

namespace LlrpCli.Tests;

public sealed class DeviceJsonContractTests
{
    [Theory]
    [InlineData("status", "127.0.0.1", "--port", "0")]
    [InlineData("caps", "127.0.0.1", "--llrp", "wrong")]
    [InlineData("inventory", "127.0.0.1", "--duration", "0", "--yes")]
    [InlineData("inventory", "127.0.0.1", "--duration", "4294968", "--yes")]
    [InlineData("inventory", "127.0.0.1")]
    [InlineData("status", "127.0.0.1", "--port", "not-a-number")]
    [InlineData("caps", "127.0.0.1", "--unknown")]
    public void LegacyUsageErrors_AreSingleJsonDocuments(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = new LlrpCliApplication().Run(args, output, error);
        Assert.Equal(2, code);
        using var doc = JsonDocument.Parse(output.ToString());
        Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(args[0], doc.RootElement.GetProperty("command").GetString());
        Assert.Equal(code, doc.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal("usage", doc.RootElement.GetProperty("error").GetString());
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData("status", "negotiatedVersion")]
    [InlineData("caps", "maxNumberOfAntennas")]
    public async Task LegacyQueries_UseSameEnvelope(string command, string property)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        await host.StartAsync(timeout.Token);
        using var output = new StringWriter();
        using var error = new StringWriter();
        string[] args = [command, "127.0.0.1", "--port", host.BoundPort.ToString(), "--vendor", "none"];
        int code = await Task.Run(() => new LlrpCliApplication().Run(args, output, error), timeout.Token);
        Assert.Equal(0, code);
        using var doc = JsonDocument.Parse(output.ToString());
        Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(command, doc.RootElement.GetProperty("command").GetString());
        Assert.Equal(code, doc.RootElement.GetProperty("exitCode").GetInt32());
        Assert.True(doc.RootElement.GetProperty("data").TryGetProperty(property, out _));
        Assert.Empty(error.ToString());
    }
}
