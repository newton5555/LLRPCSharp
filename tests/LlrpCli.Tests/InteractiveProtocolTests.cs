using LlrpCli.Commands;
using LlrpNet.Core.Protocol;
using System.Collections.Concurrent;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpSdk;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using E101 = LlrpNet.Protocol.Enumerations.V1_0_1;

namespace LlrpCli.Tests;

public sealed class InteractiveProtocolTests
{
    [Theory]
    [InlineData("1.0.1", "Version101")]
    [InlineData("1.1", "Version11")]
    [InlineData("2.0", "Version20")]
    public void OfflineProtocolFramesShareCodecAndTree(string version, string expected)
    {
        var encoded = OfflineProtocolWorkflow.Run("encode", ["start-rospec", "--llrp", version, "--message-id", "42", "--rospec-id", "700"]);
        Assert.Equal(expected, encoded.ProtocolVersion);
        Assert.Equal(42u, encoded.MessageId);
        Assert.Equal("START_ROSPEC", encoded.Model);
        Assert.True(encoded.ExactRoundtrip);
        var inspected = OfflineProtocolWorkflow.Run("inspect", [encoded.RawHex]);
        Assert.Equal(encoded.RawHex, inspected.RawHex);
        Assert.Null(inspected.Model);
        Assert.Null(inspected.ExactRoundtrip);
        var decoded = OfflineProtocolWorkflow.Run("decode", [encoded.RawHex]);
        Assert.Equal(encoded.RawHex, decoded.RawHex);
        Assert.Equal("700", Assert.Single(decoded.Fields, f => f.Path == "message.ROSpecID").Value);
        var field = Assert.Single(OfflineProtocolWorkflow.Run("tree", [encoded.RawHex, "message.ROSpecID"]).Fields);
        Assert.True(field.Editable);
        var edited = OfflineProtocolWorkflow.Run("edit", [encoded.RawHex, "set", "message.ROSpecID", "701", "--then", "set", "message.MessageId", "43"]);
        Assert.Equal(43u, edited.MessageId);
        Assert.Equal("701", Assert.Single(edited.Fields, f => f.Path == "message.ROSpecID").Value);
        Assert.NotEqual(encoded.RawHex, edited.RawHex);
        Assert.Equal(encoded.RawHex, OfflineProtocolWorkflow.Run("validate", [encoded.RawHex]).RawHex);
        Assert.Throws<CliUsageException>(() => OfflineProtocolWorkflow.Run("edit", [encoded.RawHex, "set", "message.ROSpecID", "4294967296"]));
        Assert.Throws<LlrpProtocolException>(() => OfflineProtocolWorkflow.Run("inspect", [encoded.RawHex + "00"]));
    }

    [Fact]
    public void UnknownFramesPreserveExactBytesAndAreNotEditable()
    {
        const string raw = "07FE0000000B00000001AB";
        var decoded = OfflineProtocolWorkflow.Run("decode", [raw]);
        Assert.Equal(raw, decoded.RawHex);
        Assert.Contains("Unknown", decoded.Message);
        Assert.All(decoded.Fields, f => Assert.False(f.Editable));
        Assert.Throws<CliUsageException>(() => OfflineProtocolWorkflow.Run("edit", [raw, "set", "message.MessageId", "2"]));
    }
    [Fact]
    public void ReadOnlyClassificationRequiresRegisteredStandardQueryWithoutCustomParameters()
    {
        Assert.Equal<ushort?>(V101.GET_ROSPECS_RESPONSE.MessageType, OnlineProtocolWorkflow.ReadOnlyResponseType(new V101.GET_ROSPECS(1)));
        Assert.Equal<ushort?>(V101.GET_READER_CAPABILITIES_RESPONSE.MessageType,
            OnlineProtocolWorkflow.ReadOnlyResponseType(new V101.GET_READER_CAPABILITIES(1, E101.GetReaderCapabilitiesRequestedData.All, [])));
        // Any extension parameter makes the effect uncertain, regardless of its interpretation.
        Assert.Null(OnlineProtocolWorkflow.ReadOnlyResponseType(new V101.GET_READER_CAPABILITIES(1,
            E101.GetReaderCapabilitiesRequestedData.All, [new P101.LLRPStatus(E101.StatusCode.M_Success, "", null, null)])));
        Assert.Null(OnlineProtocolWorkflow.ReadOnlyResponseType(new V101.GET_READER_CONFIG(1, 0,
            E101.GetReaderConfigRequestedData.All, 0, 0, [new P101.LLRPStatus(E101.StatusCode.M_Success, "", null, null)])));
        var response = new V101.GET_ROSPECS_RESPONSE(1, new P101.LLRPStatus((E101.StatusCode)100, "rejected", null, null), []);
        var status = Assert.IsType<ProtocolResponseStatus>(OnlineProtocolWorkflow.ReadStatus(response));
        Assert.Equal((ushort)100, status.Code);
        Assert.Equal("rejected", status.Description);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, LlrpProtocolVersionPolicy.Force101)]
    [InlineData(LlrpProtocolVersion.Version11, LlrpProtocolVersionPolicy.Force11)]
    [InlineData(LlrpProtocolVersion.Version20, LlrpProtocolVersionPolicy.Force20)]
    public async Task OnlineQueriesPreserveManagedInventoryAndRejectUnsafeRawWhileRunning(LlrpProtocolVersion version, LlrpProtocolVersionPolicy policy)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = version },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).WithProtocolVersionPolicy(policy).Build();
        await reader.ConnectAsync(token);
        var workflow = new OnlineProtocolWorkflow();
        var review = new ExpertMutationReview();
        var inventory = await reader.StartInventoryAsync(new InventorySettings(), ResourceTakeoverPolicy.PreserveForeign, token);
        var claim = reader.AppliedInventory;
        received.Clear();
        var configs = await workflow.RequestAsync(reader, ["get-reader-config", "--requested-data", "KeepaliveSpec"], token);
        Assert.Equal("response", configs.Outcome);
        Assert.Equal((ushort)0, configs.Status!.Code);
        Assert.False(configs.ResponseExact);
        var access = await workflow.RequestAsync(reader, ["get-accessspecs"], token);
        Assert.Equal("GET_ACCESSSPECS_RESPONSE", access.Response!.Model);
        var request = ProtocolCodecTools.CreateEncodeMessage("get-rospecs", version, 900001, null, "All");
        string raw = Convert.ToHexString(reader.Registry.EncodeMessage(version, request));
        var exact = await workflow.RawAsync(reader, "transact", [raw, "--response-type", "36"], review, true, false, token);
        Assert.True(exact.ResponseExact);
        Assert.Equal(raw, exact.Request.RawHex);
        Assert.Equal(900001u, exact.Response!.MessageId);
        Assert.Equal((ushort)0, exact.Status!.Code);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(inventory.IsCompleted);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.RawAsync(reader, "send", [raw], review, true, false, token));
        Assert.Empty(received);
        Assert.False(review.NeedsReview);
        string bulk = Convert.ToHexString(reader.Registry.EncodeMessage(version,
            ProtocolCodecTools.CreateEncodeMessage("delete-rospec", version, 900002, 0, "All")));
        await Assert.ThrowsAsync<CliUsageException>(() => workflow.RawAsync(reader, "send", [bulk], review, true, false, token));
        Assert.Empty(received);
        await inventory.StopAsync(token);
        await reader.ClearInventorySettingsAsync(token);
        string missing = Convert.ToHexString(reader.Registry.EncodeMessage(version,
            ProtocolCodecTools.CreateEncodeMessage("start-rospec", version, 900003, 987654, "All")));
        var preview = await workflow.RawAsync(reader, "transact", [missing, "--response-type", "32"], review, false, false, token);
        Assert.Equal("preview", preview.Outcome);
        received.Clear();
        var rejected = await workflow.RawAsync(reader, "transact", [missing, "--response-type", "32", "--confirm", preview.Confirmation!], review, false, false, token);
        Assert.Equal("error_response", rejected.Outcome);
        Assert.NotNull(rejected.Status);
        Assert.NotEqual((ushort)0, rejected.Status.Code);
        Assert.True(rejected.ResponseExact);
        Assert.True(review.NeedsReview);
        Assert.Single(received, m => m == V101.START_ROSPEC.MessageType);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.RawAsync(reader, "transact", [missing, "--response-type", "32"], review, false, false, token));
        Assert.Empty(received);
        await review.ReviewAsync(reader, false, token);
        Assert.True(review.NeedsReview);
        await review.ReviewAsync(reader, true, token);
        Assert.False(review.NeedsReview);
    }

    [Fact]
    public async Task LostRawMutationResponseRequiresReviewAndNoAutomaticReplay()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101,
                CloseConnectionAfterRequestMessageTypes = new HashSet<ushort> { V101.START_ROSPEC.MessageType },
            },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).WithRequestTimeout(TimeSpan.FromSeconds(3)).Build();
        await reader.ConnectAsync(token);
        var workflow = new OnlineProtocolWorkflow();
        var review = new ExpertMutationReview();
        string raw = Convert.ToHexString(reader.Registry.EncodeMessage(reader.NegotiatedVersion, new V101.START_ROSPEC(900005, 900)));
        var preview = await workflow.RawAsync(reader, "transact", [raw, "--response-type", "32"], review, false, false, token);
        received.Clear();
        await Assert.ThrowsAnyAsync<Exception>(() => workflow.RawAsync(reader, "transact",
            [raw, "--response-type", "32", "--confirm", preview.Confirmation!], review, false, false, token));
        Assert.True(review.NeedsReview);
        Assert.Single(received, m => m == V101.START_ROSPEC.MessageType);
    }
}
