using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Enumerations.V1_0_1;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Messages.V1_0_1;
using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpSdk.Tests.Support;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpSdk.Tests;

public sealed class LlrpReaderProtocolTests
{
    [Fact]
    public async Task TypedAndRawTransactions_CanRunConcurrently()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == V101Messages.KEEPALIVE.MessageType)
            {
                transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(
                    V101Messages.KEEPALIVE_ACK.MessageType,
                    header.MessageId));
            }

            return ValueTask.CompletedTask;
        };
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        Task<V101Messages.KEEPALIVE_ACK>[] typed = Enumerable.Range(1, 16)
            .Select(id => reader.Protocol.TransactAsync<V101Messages.KEEPALIVE_ACK>(
                new V101Messages.KEEPALIVE((uint)id),
                cancellationToken: timeout.Token))
            .ToArray();
        Task<ReadOnlyMemory<byte>>[] raw = Enumerable.Range(101, 16)
            .Select(id => reader.Protocol.TransactRawAsync(
                LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE.MessageType, (uint)id),
                static (header, _) => header.MessageType == V101Messages.KEEPALIVE_ACK.MessageType,
                cancellationToken: timeout.Token))
            .ToArray();

        await Task.WhenAll(typed.Cast<Task>().Concat(raw));

        Assert.Equal(
            Enumerable.Range(1, 16).Select(static id => (uint)id),
            typed.Select(static task => task.Result.MessageId));
        Assert.Equal(
            Enumerable.Range(101, 16).Select(static id => (uint)id),
            raw.Select(static task => LlrpMessageHeader.Decode(task.Result.Span).MessageId));
    }

    [Fact]
    public async Task TypedTransaction_LeavesUnexpectedResponseUnsolicitedAndTimesOut()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == V101Messages.KEEPALIVE.MessageType)
            {
                transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(
                    V101Messages.KEEPALIVE_ACK.MessageType,
                    header.MessageId));
            }

            return ValueTask.CompletedTask;
        };
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using IAsyncEnumerator<ILlrpMessage> messages = reader
            .ReadMessagesAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);

        Task<V101Messages.KEEPALIVE> transaction = reader.Protocol.TransactAsync<V101Messages.KEEPALIVE>(
            new V101Messages.KEEPALIVE(900),
            timeout: TimeSpan.FromMilliseconds(100),
            cancellationToken: timeout.Token);

        Assert.True(await messages.MoveNextAsync());
        V101Messages.KEEPALIVE_ACK response = Assert.IsType<V101Messages.KEEPALIVE_ACK>(messages.Current);
        Assert.Equal(900U, response.MessageId);
        await Assert.ThrowsAsync<TimeoutException>(() => transaction);
    }

    [Fact]
    public async Task TypedTransactionTimeout_IncludesRequestAndExpectedResponseTypes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        transport.OnSendAsync = (_, _) => ValueTask.CompletedTask;
        TimeoutException exception = await Assert.ThrowsAsync<TimeoutException>(() =>
            reader.Protocol.TransactAsync<GET_ROSPECS_RESPONSE>(
                new GET_ROSPECS(100),
                timeout: TimeSpan.FromMilliseconds(100),
                cancellationToken: timeout.Token));

        Assert.Contains("message identifier 100", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Request: GET_ROSPECS (LLRP message type 26)", exception.Message, StringComparison.Ordinal);
        Assert.Contains("expected response: GET_ROSPECS_RESPONSE", exception.Message, StringComparison.Ordinal);
        Assert.Contains("no matching response frame", exception.Message, StringComparison.Ordinal);
        Assert.IsType<TimeoutException>(exception.InnerException);
    }

    [Fact]
    public void UnexpectedResponseException_ValidatesBeforeBuildingItsMessage()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new LlrpUnexpectedResponseException(
                typeof(V101Messages.KEEPALIVE),
                typeof(V101Messages.KEEPALIVE_ACK),
                null!));
    }

    [Fact]
    public async Task Keepalive_IsAcknowledgedWithSameIdAndPublished()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using IAsyncEnumerator<ILlrpMessage> messages = reader
            .ReadMessagesAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);

        transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE.MessageType, 0x12345678));

        Assert.True(await messages.MoveNextAsync());
        V101Messages.KEEPALIVE keepalive = Assert.IsType<V101Messages.KEEPALIVE>(messages.Current);
        byte[] acknowledgement = await transport.ReadSentFrameAsync(
            V101Messages.KEEPALIVE_ACK.MessageType,
            timeout.Token);
        LlrpMessageHeader header = LlrpMessageHeader.Decode(acknowledgement);
        Assert.Equal(0x12345678U, keepalive.MessageId);
        Assert.Equal(V101Messages.KEEPALIVE_ACK.MessageType, header.MessageType);
        Assert.Equal(keepalive.MessageId, header.MessageId);
    }

    [Fact]
    public async Task IncomingMessageQueue_WhenApplicationDoesNotConsume_DoesNotFaultReader()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using LlrpReader reader = LlrpReader.CreateBuilder("scripted.local")
            .WithIncomingMessageCapacity(1)
            .WithTransportFactory(_ => transport)
            .Build();
        await reader.ConnectAsync(timeout.Token);

        transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE_ACK.MessageType, 1));
        transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE_ACK.MessageType, 2));

        await Task.Delay(100, timeout.Token);
        Assert.Equal(ReaderConnectionState.Ready, reader.ConnectionState);
        Assert.True(reader.IsConnected);
    }

    [Fact]
    public async Task RawResponseMatcher_RejectsReentrantReaderOperation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        transport.OnSendAsync = (frame, _) =>
        {
            var header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == V101Messages.KEEPALIVE.MessageType)
            {
                transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE_ACK.MessageType, header.MessageId));
            }
            return ValueTask.CompletedTask;
        };
        Exception? failure = null;
        var response = await reader.Protocol.TransactRawAsync(
            LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE.MessageType, 945),
            (header, _) =>
            {
                if (header.MessageType != V101Messages.KEEPALIVE_ACK.MessageType)
                {
                    return false;
                }
                using var bound = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
                failure = Record.Exception(() =>
                    reader.RoSpecs.GetAllAsync(bound.Token).GetAwaiter().GetResult());
                return true;
            }, cancellationToken: timeout.Token);
        Assert.Equal(945u, LlrpMessageHeader.Decode(response.Span).MessageId);
        Assert.IsType<InvalidOperationException>(failure);
        Assert.True(reader.IsConnected);
    }
    [Fact]
    public async Task TypedAndRawSend_PreserveTheirCompleteFrames()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        await reader.Protocol.SendAsync(new V101Messages.KEEPALIVE_ACK(41), timeout.Token);
        byte[] raw = LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE_ACK.MessageType, 42);
        await reader.Protocol.SendRawAsync(raw, timeout.Token);

        byte[][] sentMessages = transport.SentFrames
            .Where(static frame =>
                LlrpMessageHeader.Decode(frame).MessageType == V101Messages.KEEPALIVE_ACK.MessageType)
            .ToArray();
        Assert.Equal(2, sentMessages.Length);
        LlrpMessageHeader[] headers = sentMessages
            .Select(static frame => LlrpMessageHeader.Decode(frame))
            .ToArray();
        Assert.Equal([41U, 42U], headers.Select(static header => header.MessageId));
        Assert.Equal(raw, sentMessages[^1]);
    }

    private static LlrpReader CreateReader(ScriptedLlrpTransport transport)
    {
        LlrpReaderOptions options = new LlrpReaderBuilder("scripted.local")
            .WithRequestTimeout(TimeSpan.FromSeconds(3))
            .WithTransportFactory(_ => transport)
            .BuildOptions();
        return new LlrpReader(options);
    }
}
