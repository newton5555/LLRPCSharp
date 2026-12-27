using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpNet.Core.Transport;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Parameters;
using LlrpNet.Protocol.Registry;
using LlrpSdk;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;
using V101Parameters = LlrpNet.Protocol.Parameters.V1_0_1;
using V11Messages = LlrpNet.Protocol.Messages.V1_1;
using V11Parameters = LlrpNet.Protocol.Parameters.V1_1;
using V20Messages = LlrpNet.Protocol.Messages.V2_0;
using V20Parameters = LlrpNet.Protocol.Parameters.V2_0;

namespace Interop.Tests;

public sealed class TagAccessResultFaultTests
{
    public static TheoryData<LlrpProtocolVersion, string> Faults()
    {
        var cases = new TheoryData<LlrpProtocolVersion, string>();
        foreach (var version in new[] { LlrpProtocolVersion.Version101, LlrpProtocolVersion.Version11, LlrpProtocolVersion.Version20 })
        {
            foreach (var fault in new[] { "wrong-read", "wrong-block", "length" }) { cases.Add(version, fault); }
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Faults))]
    public async Task SequenceChecksCompiledTypesAndCounts(LlrpProtocolVersion version, string fault)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        const string epc = "11223344";
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new() { Port = 0, ProtocolVersion = version },
            Device = new() { Tags = [new() { ElectronicProductCode = Convert.FromHexString(epc), UserMemory = [1, 2, 3, 4] }] },
        });
        await host.StartAsync(ct);
        var transport = new FaultTransport(host.BoundPort, version, fault);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithTransportFactory(_ => transport).Build();
        transport.Registry = reader.Registry;
        await reader.ConnectAsync(ct);
        Assert.Equal(version, reader.NegotiatedVersion);
        Assert.True(reader.Capabilities?.IsMultiwordBlockWriteAvailable);
        var target = TagSelection.ByEpc(epc);
        var result = await reader.ExecuteTagAccessSequenceAsync(new()
        {
            Operations =
            [
                new ReadTagRequest { Selection = target, MemoryBank = TagMemoryBank.User, WordCount = 2 },
                new WriteTagRequest { Selection = target, MemoryBank = TagMemoryBank.User, WriteData = [5] },
                new WriteTagRequest { Selection = target, MemoryBank = TagMemoryBank.User, WriteData = [6, 7] },
            ],
        }, cancellationToken: ct);
        Assert.True(transport.Injected);
        if (fault == "length")
        {
            Assert.All(result.Operations, op => { Assert.False(op.Success); Assert.NotNull(op.Error); });
            Assert.All(result.Tag.AccessOperationResults, op => Assert.False(op.Success));
            Assert.Equal([1], result.Operations[0].ReadData);
            Assert.Equal((ushort)0, result.Operations[1].WordsWritten);
            Assert.Equal((ushort)3, result.Operations[2].WordsWritten);
        }
        else
        {
            Assert.All(result.Operations, op => Assert.True(op.Success, op.Error));
            Assert.Equal([1, 2], result.Operations[0].ReadData);
            Assert.Equal((ushort)2, result.Operations[2].WordsWritten);
        }
        var snapshot = await reader.ObserveResourcesAsync(ct);
        Assert.Empty(snapshot.AccessSpecs);
        Assert.Empty(snapshot.RoSpecs);
    }

    private sealed class FaultTransport(int port, LlrpProtocolVersion version, string fault) : ILlrpTransport
    {
        private readonly LlrpTcpTransport _inner = new(new() { Host = "127.0.0.1", Port = port });
        public ILlrpCodecRegistryReader Registry { private get; set; } = null!;
        public bool Injected { get; private set; }
        public string ConnectionId => _inner.ConnectionId;
        public bool IsConnected => _inner.IsConnected;
        public ValueTask ConnectAsync(CancellationToken token = default) => _inner.ConnectAsync(token);
        public ValueTask DisconnectAsync(CancellationToken token = default) => _inner.DisconnectAsync(token);
        public ValueTask DisposeAsync() => _inner.DisposeAsync();
        public ValueTask SendFrameAsync(ReadOnlyMemory<byte> frame, CancellationToken token = default)
            => _inner.SendFrameAsync(frame, token);

        public async ValueTask<ReadOnlyMemory<byte>> ReceiveFrameAsync(CancellationToken token = default)
        {
            var frame = await _inner.ReceiveFrameAsync(token);
            // The canonical virtual server omits the longer 2.0 capability parameter.
            // Advertise BlockWrite explicitly in this simulated peer to exercise that path.
            if (version == LlrpProtocolVersion.Version20 &&
                LlrpMessageHeader.Decode(frame.Span).MessageType == V20Messages.GET_READER_CAPABILITIES_RESPONSE.MessageType &&
                Registry.DecodeMessage(frame.Span) is V20Messages.GET_READER_CAPABILITIES_RESPONSE caps)
            {
                return Registry.EncodeMessage(version, caps with
                {
                    AirProtocolLLRPCapabilities = new V20Parameters.C1G2LLRPCapabilities(
                        false, true, false, false, false, false, 1, false, false, false, false, false, false, false, false, false),
                });
            }
            if (Injected || LlrpMessageHeader.Decode(frame.Span).MessageType != V101Messages.RO_ACCESS_REPORT.MessageType)
            {
                return frame;
            }
            ILlrpMessage? changed = Registry.DecodeMessage(frame.Span) switch
            {
                V101Messages.RO_ACCESS_REPORT r when r.TagReportDataItems is [var tag] && tag.AccessSpecID is not null
                    => r with { TagReportDataItems = Inject(tag.AccessCommandOpSpecResultItems,
                        items => tag with { AccessCommandOpSpecResultItems = items }) },
                V11Messages.RO_ACCESS_REPORT r when r.TagReportDataItems is [var tag] && tag.AccessSpecID is not null
                    => r with { TagReportDataItems = Inject(tag.AccessCommandOpSpecResultItems,
                        items => tag with { AccessCommandOpSpecResultItems = items }) },
                V20Messages.RO_ACCESS_REPORT r when r.TagReportDataItems is [var tag] && tag.AccessSpecID is not null
                    => r with { TagReportDataItems = Inject(tag.AccessCommandOpSpecResultItems,
                        items => tag with { AccessCommandOpSpecResultItems = items }) },
                _ => null,
            };
            if (changed is null) { return frame; }
            Injected = true;
            return Registry.EncodeMessage(version, changed);
        }

        private T[] Inject<T>(IReadOnlyList<ILlrpParameter> results, Func<ILlrpParameter[], T> replace)
        {
            // Wrong kinds precede a valid report for the same IDs. A partial transfer
            // has no later correction. Return the OpSpecs in reverse order in both cases.
            ILlrpParameter[] changed = results switch
            {
                [V101Parameters.C1G2ReadOpSpecResult read, V101Parameters.C1G2WriteOpSpecResult write,
                    V101Parameters.C1G2BlockWriteOpSpecResult block] => fault switch
                {
                    "wrong-read" => [block, write, write with { OpSpecID = 1 }],
                    "wrong-block" => [write with { OpSpecID = 3, NumWordsWritten = 2 }, write, read with { ReadData = [8, 9] }],
                    _ => [block with { NumWordsWritten = 3 }, write with { NumWordsWritten = 0 }, read with { ReadData = [1] }],
                },
                [V11Parameters.C1G2ReadOpSpecResult read, V11Parameters.C1G2WriteOpSpecResult write,
                    V11Parameters.C1G2BlockWriteOpSpecResult block] => fault switch
                {
                    "wrong-read" => [block, write, write with { OpSpecID = 1 }],
                    "wrong-block" => [write with { OpSpecID = 3, NumWordsWritten = 2 }, write, read with { ReadData = [8, 9] }],
                    _ => [block with { NumWordsWritten = 3 }, write with { NumWordsWritten = 0 }, read with { ReadData = [1] }],
                },
                [V20Parameters.C1G2ReadOpSpecResult read, V20Parameters.C1G2WriteOpSpecResult write,
                    V20Parameters.C1G2BlockWriteOpSpecResult block] => fault switch
                {
                    "wrong-read" => [block, write, write with { OpSpecID = 1 }],
                    "wrong-block" => [write with { OpSpecID = 3, NumWordsWritten = 2 }, write, read with { ReadData = [8, 9] }],
                    _ => [block with { NumWordsWritten = 3 }, write with { NumWordsWritten = 0 }, read with { ReadData = [1] }],
                },
                _ => throw new InvalidOperationException("Expected Read, Write and BlockWrite."),
            };
            return fault == "length" ? [replace(changed)] : [replace(changed), replace(results.Reverse().ToArray())];
        }
    }
}
