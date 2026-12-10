using System.Collections.Concurrent;
using System.Text.Json;
using LlrpCli.Commands;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class OneShotDeviceCommandTests
{
    [Theory]
    [InlineData("tag", "write", "127.0.0.1", "--port", "0")]
    [InlineData("gpi", "list", "127.0.0.1", "--output", "xml")]
    [InlineData("configuration", "edit", "127.0.0.1", "--port", "5084")]
    [InlineData("tag", "read", "127.0.0.1", "--password", "--port")]
    public void InvalidArguments_ReturnSingleJsonUsageError(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = new LlrpCliApplication().Run(args, output, error);
        Assert.Equal(2, exit);
        using var json = JsonDocument.Parse(output.ToString());
        Assert.False(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(exit, json.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task OneShot_ConfigurationGpioAndTagUseSharedHandlers()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        string file = Path.GetTempFileName();
        try
        {
            var show = await Invoke("configuration", "show");
            Assert.Equal(0, show.Code);
            Assert.Equal("configuration show", show.Json.GetProperty("command").GetString());
            Assert.True(show.Json.GetProperty("success").GetBoolean());

            var quickSet = await Invoke("configuration", "set", "keepalive", "5000", "--yes");
            Assert.Equal(0, quickSet.Code);
            var quickGet = await Invoke("configuration", "get", "keepalive");
            Assert.Equal(5000u, quickGet.Json.GetProperty("data").GetProperty("intervalMs").GetUInt32());
            var saved = await Invoke("configuration", "save", file);
            Assert.Equal(0, saved.Code);
            var validated = await Invoke("configuration", "validate", file);
            Assert.Equal(0, validated.Code);
            Assert.True(validated.Json.GetProperty("data").TryGetProperty("diagnostics", out _));

            received.Clear();
            var missing = await Invoke("configuration", "apply", file);
            Assert.Equal(2, missing.Code);
            Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);

            var applied = await Invoke("configuration", "apply", file, "--yes");
            Assert.Equal(0, applied.Code);
            Assert.Contains(V101.SET_READER_CONFIG.MessageType, received);
            Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);

            var gpi = await Invoke("gpi", "status");
            Assert.Equal(0, gpi.Code);
            Assert.Equal(JsonValueKind.Array, gpi.Json.GetProperty("data").GetProperty("ports").ValueKind);
            var gpo = await Invoke("gpo", "list");
            Assert.Equal(0, gpo.Code);

            received.Clear();
            var dryRun = await Invoke("tag", "write", "1234", "--bank", "user", "--data", "ABCD", "--dry-run");
            Assert.Equal(0, dryRun.Code);
            Assert.True(dryRun.Json.GetProperty("data").GetProperty("dryRun").GetBoolean());
            var unconfirmed = await Invoke("tag", "write-epc", "1234", "5678");
            Assert.Equal(2, unconfirmed.Code);
            Assert.False(unconfirmed.Json.GetProperty("success").GetBoolean());
            Assert.DoesNotContain(V101.ADD_ACCESSSPEC.MessageType, received);
            Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        }
        finally { File.Delete(file); }

        async Task<(int Code, JsonElement Json)> Invoke(string group, string action, params string[] options)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            string[] args = [group, action, "127.0.0.1", "--port", host.BoundPort.ToString(), "--vendor", "none", ..options];
            int code = await Task.Run(() => new LlrpCliApplication().Run(args, output, error), timeout.Token);
            Assert.Empty(error.ToString());
            using var json = JsonDocument.Parse(output.ToString());
            Assert.Equal(code, json.RootElement.GetProperty("exitCode").GetInt32());
            return (code, json.RootElement.Clone());
        }
    }

    [Fact]
    public void TagFailure_ResultDoesNotClaimSuccess()
    {
        var tag = new TagReport(new byte[] { 0x12, 0x34 }, null, null, null, null, null, null, null, null, null, null);
        var failed = new TagAccessOperationResult(1, false, [], null, "test failure");
        var result = DeviceCommandResult.Tag(new TagAccessResult(tag, failed));
        Assert.False(result.Success);
        Assert.Equal(1, result.ExitCode);
        Assert.False(DeviceCommandResult.Sequence(new TagAccessSequenceResult(tag, []), 1).Success);
    }
}
