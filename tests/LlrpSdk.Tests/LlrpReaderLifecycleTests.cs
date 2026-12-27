using System.Collections.Concurrent;
using System.Linq;
using LlrpNet.Core.Protocol;
using LlrpNet.Core.Session;
using LlrpSdk.Tests.Support;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;
using V11Messages = LlrpNet.Protocol.Messages.V1_1;
using V101Parameters = LlrpNet.Protocol.Parameters.V1_0_1;

namespace LlrpSdk.Tests;

public sealed class LlrpReaderLifecycleTests
{
    [Fact]
    public async Task NegotiationRetry_DiscardsFailedAttemptMessagesAndQueuedObservers()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tagEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var eventEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tagDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var eventDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int tagCount = 0, eventCount = 0;
        void OldTag(object? sender, TagReportEventArgs e)
        {
            Interlocked.Increment(ref tagCount);
            tagEntered.TrySetResult();
            release.Task.Wait(timeout.Token);
        }
        void OldEvent(object? sender, EventArgs e)
        {
            Interlocked.Increment(ref eventCount);
            eventEntered.TrySetResult();
            release.Task.Wait(timeout.Token);
        }
        reader.TagsReported += OldTag;
        reader.KeepaliveReceived += OldEvent;
        void EnqueuePair(uint id)
        {
            var tag = new V101Parameters.TagReportData(new V101Parameters.EPC_96(new byte[12]),
                null, null, null, null, null, null, null, null, null, null, null, [], null, [], []);
            transport.EnqueueFrame(reader.Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                new V101Messages.RO_ACCESS_REPORT(id, [tag], [], [])));
            transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE.MessageType, id + 1));
        }
        transport.SupportedVersionResponseFactory = id => transport.ConnectCallCount == 2
            ? null : LlrpTestFrames.UnsupportedVersionResponse(id);
        try
        {
            var reconnect = reader.ReconnectAsync(timeout.Token);
            await transport.ReadSentFrameAsync(V11Messages.GET_SUPPORTED_VERSION.MessageType, timeout.Token);
            await transport.ReadSentFrameAsync(V11Messages.GET_SUPPORTED_VERSION.MessageType, timeout.Token);
            EnqueuePair(901);
            await Task.WhenAll(tagEntered.Task, eventEntered.Task).WaitAsync(timeout.Token);
            EnqueuePair(903);
            await transport.ReadSentFrameAsync(V101Messages.KEEPALIVE_ACK.MessageType, timeout.Token);
            await transport.ReadSentFrameAsync(V101Messages.KEEPALIVE_ACK.MessageType, timeout.Token);
            transport.EnqueueFailure(new EndOfStreamException("Negotiation interrupted"));
            await reconnect;
            Assert.Equal(3, transport.ConnectCallCount);
            reader.TagsReported += (_, _) => tagDone.TrySetResult();
            reader.KeepaliveReceived += (_, _) => eventDone.TrySetResult();
            reader.TagsReported -= OldTag;
            reader.KeepaliveReceived -= OldEvent;
            EnqueuePair(905);
        }
        finally
        {
            release.TrySetResult();
        }
        await Task.WhenAll(tagDone.Task, eventDone.Task).WaitAsync(timeout.Token);
        await using var messages = reader.ReadMessagesAsync(timeout.Token).GetAsyncEnumerator();
        Assert.True(await messages.MoveNextAsync());
        Assert.Equal(905u, messages.Current.MessageId);
        Assert.Equal(1, tagCount);
        Assert.Equal(1, eventCount);
    }

    [Fact]
    public async Task ConcurrentConnectAndDisconnect_AreIdempotentAndPublishState()
    {
        var transport = new ScriptedLlrpTransport();
        var reader = CreateReader(transport);
        var transitions = new ConcurrentQueue<ReaderConnectionState>();
        reader.ConnectionChanged += (_, args) => transitions.Enqueue(args.CurrentState);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => reader.ConnectAsync()));

        Assert.True(reader.IsConnected);
        Assert.Equal(ReaderConnectionState.Ready, reader.ConnectionState);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(LlrpProtocolVersion.Version101, reader.NegotiatedVersion);
        Assert.NotNull(reader.Identity);
        Assert.NotNull(reader.Capabilities);
        Assert.Equal(1, transport.ConnectCallCount);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => reader.DisconnectAsync()));

        Assert.False(reader.IsConnected);
        Assert.Equal(ReaderConnectionState.Disconnected, reader.ConnectionState);
        Assert.Null(reader.Identity);
        Assert.Null(reader.Capabilities);
        Assert.Equal(1, transport.DisconnectCount);
        Assert.Equal(
            [
                ReaderConnectionState.Connecting,
                ReaderConnectionState.Negotiating,
                ReaderConnectionState.Initializing,
                ReaderConnectionState.Ready,
                ReaderConnectionState.Disconnecting,
                ReaderConnectionState.Disconnected,
            ],
            transitions.ToArray());

        await reader.DisposeAsync();
        await reader.DisposeAsync();
        Assert.Equal(1, transport.DisposeCount);
    }

    [Fact]
    public async Task ReceiveFailure_TransitionsToFaultedAndCanReconnect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        var transitions = new System.Collections.Concurrent.ConcurrentQueue<ReaderConnectionState>();
        var faulted = new TaskCompletionSource<ReaderConnectionChangedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var error = new TaskCompletionSource<ReaderErrorEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            transitions.Enqueue(args.CurrentState);
            if (args.CurrentState == ReaderConnectionState.Faulted)
            {
                faulted.TrySetResult(args);
            }
        };
        reader.ErrorOccurred += (_, args) => error.TrySetResult(args);

        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFailure(new IOException("simulated receive failure"));

        ReaderConnectionChangedEventArgs transition = await faulted.Task.WaitAsync(timeout.Token);
        ReaderErrorEventArgs observedError = await error.Task.WaitAsync(timeout.Token);
        Assert.Equal(ReaderConnectionState.Ready, transition.PreviousState);
        Assert.NotNull(transition.Error);
        Assert.Equal(ReaderConnectionState.Faulted, observedError.ConnectionState);
        LlrpSessionDisconnectedException sessionError =
            Assert.IsType<LlrpSessionDisconnectedException>(observedError.Error);
        Assert.IsType<IOException>(sessionError.InnerException);
        Assert.False(reader.IsConnected);
        Assert.Null(reader.Identity);
        Assert.Null(reader.Capabilities);

        await reader.ReconnectAsync(timeout.Token);
        Assert.True(reader.IsConnected);
        Assert.Equal(2, transport.ConnectCallCount);
        Assert.Contains(ReaderConnectionState.Reconnecting, transitions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExplicitReconnect_DroppedNegotiationIsRetriedAtMostOnce(bool rejectRetry)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        transport.SupportedVersionResponseFactory = messageId =>
        {
            if (transport.ConnectCallCount == 2 || rejectRetry)
            {
                transport.EnqueueFailure(new EndOfStreamException("The peer rejected the replacement connection."));
                return null;
            }

            return LlrpTestFrames.UnsupportedVersionResponse(messageId);
        };

        if (rejectRetry)
        {
            await Assert.ThrowsAsync<LlrpSessionDisconnectedException>(() => reader.ReconnectAsync(timeout.Token));
            Assert.Equal(ReaderConnectionState.Faulted, reader.ConnectionState);
        }
        else
        {
            await reader.ReconnectAsync(timeout.Token);
            Assert.Equal(ReaderConnectionState.Ready, reader.ConnectionState);
            Assert.Equal(LlrpProtocolVersion.Version101, reader.NegotiatedVersion);
        }

        Assert.Equal(3, transport.ConnectCallCount);
        var messages = transport.SentFrames.Select(frame => LlrpMessageHeader.Decode(frame).MessageType).ToArray();
        Assert.Equal(3, messages.Count(type => type == V11Messages.GET_SUPPORTED_VERSION.MessageType));
        Assert.DoesNotContain(V101Messages.ADD_ROSPEC.MessageType, messages);
        Assert.DoesNotContain(V101Messages.ADD_ACCESSSPEC.MessageType, messages);
        Assert.DoesNotContain(V101Messages.SET_READER_CONFIG.MessageType, messages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reconnect_DiscardsOldDecodedMessages(bool disconnectFirst)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var messages = reader.ReadMessagesAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE.MessageType, 901));
        transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE.MessageType, 902));
        await transport.ReadSentFrameAsync(V101Messages.KEEPALIVE_ACK.MessageType, timeout.Token);
        await transport.ReadSentFrameAsync(V101Messages.KEEPALIVE_ACK.MessageType, timeout.Token);
        // The second ACK proves the first unsolicited message was already queued.
        if (disconnectFirst)
        {
            await reader.DisconnectAsync(timeout.Token);
            await reader.ConnectAsync(timeout.Token);
        }
        else
        {
            await reader.ReconnectAsync(timeout.Token);
        }
        transport.EnqueueFrame(LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE.MessageType, 903));
        Assert.True(await messages.MoveNextAsync());
        Assert.Equal(903u, messages.Current.MessageId);
    }

    [Fact]
    public async Task Disconnect_DrainsInFlightOperationBeforeCompleting()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.OnSendAsync = async (frame, _) =>
        {
            if (LlrpMessageHeader.Decode(frame.Span).MessageType == V101Messages.GET_ROSPECS.MessageType)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(timeout.Token);
            }
        };
        var old = reader.ObserveResourcesAsync(timeout.Token);
        await entered.Task.WaitAsync(timeout.Token);
        var disconnect = reader.DisconnectAsync(timeout.Token);
        try
        {
            await transport.DisconnectEntered.Task.WaitAsync(timeout.Token);
            await Assert.ThrowsAsync<TimeoutException>(() => disconnect.WaitAsync(TimeSpan.FromMilliseconds(150)));
        }
        finally
        {
            release.TrySetResult();
        }
        await Assert.ThrowsAsync<LlrpSessionDisconnectedException>(() => old);
        await disconnect;
        Assert.Equal(ReaderConnectionState.Disconnected, reader.ConnectionState);
        Assert.Equal(ReaderObservedState.Unknown, reader.ObservedState);
        Assert.Equal(ReaderResourceMode.Idle, reader.ResourceMode);
    }
    [Fact]
    public async Task Reconnect_RemainsInitializingUntilObservationCompletes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.OnSendAsync = async (frame, _) =>
        {
            var header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == V101Messages.GET_ROSPECS.MessageType)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(timeout.Token);
                transport.EnqueueFrame(LlrpTestFrames.GetRoSpecsResponseFrame(header.MessageId));
            }
            else if (header.MessageType == V101Messages.GET_ACCESSSPECS.MessageType)
            {
                transport.EnqueueFrame(LlrpTestFrames.GetAccessSpecsResponseFrame(header.MessageId));
            }
            else if (header.MessageType == V101Messages.GET_READER_CONFIG.MessageType)
            {
                transport.EnqueueFrame(LlrpTestFrames.GetReaderConfigResponseFrame(header.MessageId));
            }
        };
        var reconnect = reader.ReconnectAsync(timeout.Token);
        try
        {
            await entered.Task.WaitAsync(timeout.Token);
            Assert.Equal(ReaderConnectionState.Initializing, reader.ConnectionState);
            Assert.False(reader.IsConnected);
            await Assert.ThrowsAsync<InvalidOperationException>(() => reader.RoSpecs.GetAllAsync(timeout.Token));
            await Assert.ThrowsAsync<InvalidOperationException>(() => reader.RequestTagReportsAsync(timeout.Token));
            Assert.DoesNotContain(transport.SentFrames, frame =>
                LlrpMessageHeader.Decode(frame).MessageType == V101Messages.GET_REPORT.MessageType);
        }
        finally
        {
            release.TrySetResult();
            await reconnect;
        }
        Assert.True(reader.IsConnected);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
    }

    [Fact]
    public async Task QueuedReportFetch_CannotCrossConnectionBoundary()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.OnSendAsync = async (frame, _) =>
        {
            if (LlrpMessageHeader.Decode(frame.Span).MessageType == V101Messages.GET_ROSPECS.MessageType)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(timeout.Token);
            }
        };
        var old = reader.RoSpecs.GetAllAsync(timeout.Token);
        await entered.Task.WaitAsync(timeout.Token);
        var fetch = reader.RequestTagReportsAsync(timeout.Token);
        var disconnect = reader.DisconnectAsync(timeout.Token);
        try
        {
            await transport.DisconnectEntered.Task.WaitAsync(timeout.Token);
        }
        finally
        {
            release.TrySetResult();
        }
        await Assert.ThrowsAsync<LlrpSessionDisconnectedException>(() => old);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fetch);
        await disconnect;
        Assert.DoesNotContain(transport.SentFrames, frame =>
            LlrpMessageHeader.Decode(frame).MessageType == V101Messages.GET_REPORT.MessageType);
    }
    [Fact]
    public async Task Reconnect_DrainsInFlightOperationAndRejectsQueuedOldQuery()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int roQueries = 0;
        transport.OnSendAsync = async (frame, _) =>
        {
            var header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == V101Messages.GET_ROSPECS.MessageType)
            {
                if (Interlocked.Increment(ref roQueries) == 1)
                {
                    entered.TrySetResult();
                    // Deliberately hold the old send even after its connection is cancelled.
                    await release.Task.WaitAsync(timeout.Token);
                    return;
                }

                transport.EnqueueFrame(LlrpTestFrames.GetRoSpecsResponseFrame(header.MessageId));
            }
            else if (header.MessageType == V101Messages.GET_ACCESSSPECS.MessageType)
            {
                transport.EnqueueFrame(LlrpTestFrames.GetAccessSpecsResponseFrame(header.MessageId));
            }
            else if (header.MessageType == V101Messages.GET_READER_CONFIG.MessageType)
            {
                transport.EnqueueFrame(LlrpTestFrames.GetReaderConfigResponseFrame(header.MessageId));
            }
        };

        var inFlight = reader.RoSpecs.GetAllAsync(timeout.Token);
        await entered.Task.WaitAsync(timeout.Token);
        var queued = reader.RoSpecs.GetAllAsync(timeout.Token);
        Assert.False(queued.IsCompleted);
        var reconnect = reader.ReconnectAsync(timeout.Token);
        try
        {
            await transport.DisconnectEntered.Task.WaitAsync(timeout.Token);
            Assert.Equal(1, transport.ConnectCallCount);
            Assert.False(reconnect.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
        }

        await Assert.ThrowsAsync<LlrpSessionDisconnectedException>(() => inFlight);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queued);
        await reconnect;
        Assert.Equal(2, transport.ConnectCallCount);
        Assert.Equal(2, roQueries); // first old query + reconnect observation only
        Assert.True(reader.IsConnected);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        Assert.Null(reader.AppliedInventory);
    }
    [Fact]
    public async Task Reconnect_AfterFault_QueriesCurrentDeviceResourceState()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        var faulted = new TaskCompletionSource<ReaderConnectionChangedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted)
            {
                faulted.TrySetResult(args);
            }
        };

        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFailure(new IOException("simulated receive failure"));
        await faulted.Task.WaitAsync(timeout.Token);
        Assert.Equal(ReaderConnectionState.Faulted, reader.ConnectionState);

        await reader.ReconnectAsync(timeout.Token);
        Assert.Equal(ReaderConnectionState.Ready, reader.ConnectionState);
        Assert.True(reader.IsConnected);

        // Reconnect must observe the device's current resource state rather than assuming the previous configuration.
        Assert.Contains(
            transport.SentFrames,
            frame => LlrpMessageHeader.Decode(frame).MessageType == V101Messages.GET_ROSPECS.MessageType);
        Assert.Contains(
            transport.SentFrames,
            frame => LlrpMessageHeader.Decode(frame).MessageType == V101Messages.GET_ACCESSSPECS.MessageType);
    }

    [Fact]
    public async Task DisposeDuringConnect_CompletesWithoutLeakingTheTransport()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport
        {
            ConnectGate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var reader = CreateReader(transport);

        Task connectTask = reader.ConnectAsync(timeout.Token);
        await transport.ConnectEntered.Task.WaitAsync(timeout.Token);
        Task disposeTask = reader.DisposeAsync().AsTask();
        transport.ConnectGate.SetResult(true);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => connectTask);
        await disposeTask.WaitAsync(timeout.Token);
        await reader.DisposeAsync();

        Assert.Equal(ReaderConnectionState.Disconnected, reader.ConnectionState);
        Assert.False(reader.IsConnected);
        Assert.Equal(1, transport.DisposeCount);
    }

    [Fact]
    public async Task StartInventoryAsync_WithoutSettings_ThrowsInvalidOperationException()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => reader.StartPreparedInventoryAsync(timeout.Token));

        Assert.Equal(
            "No stopped SDK-managed inventory configuration is available to start.",
            exception.Message);
    }

    [Fact]
    public async Task Reconnect_WithHoldConfigured_SendsEnableEventsAndReports()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport
        {
            ReaderConfigResponseFactory = messageId => LlrpTestFrames.GetReaderConfigResponseFrame(
                messageId,
                new V101Parameters.EventsAndReports(HoldEventsAndReportsUponReconnect: true)),
        };
        await using var reader = CreateReader(transport);
        var faulted = new TaskCompletionSource<ReaderConnectionChangedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted)
            {
                faulted.TrySetResult(args);
            }
        };

        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFailure(new IOException("simulated receive failure"));
        await faulted.Task.WaitAsync(timeout.Token);
        Assert.Equal(ReaderConnectionState.Faulted, reader.ConnectionState);

        await reader.ReconnectAsync(timeout.Token);
        Assert.Equal(ReaderConnectionState.Ready, reader.ConnectionState);

        // With HoldEventsAndReportsUponReconnect=true on the device, the SDK must release held
        // events/reports by sending ENABLE_EVENTS_AND_REPORTS after reconnecting.
        Assert.Contains(
            transport.SentFrames,
            frame => LlrpMessageHeader.Decode(frame).MessageType ==
                V101Messages.ENABLE_EVENTS_AND_REPORTS.MessageType);
    }

    [Fact]
    public async Task ThrowingLifecycleSubscriber_DoesNotSuppressOtherSubscribers()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        var transitions = new ConcurrentQueue<ReaderConnectionState>();
        var observed = new TaskCompletionSource<ReaderErrorEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, _) => throw new InvalidOperationException("subscriber");
        reader.ConnectionChanged += (_, args) => transitions.Enqueue(args.CurrentState);
        reader.ErrorOccurred += (_, _) => throw new InvalidOperationException("subscriber");
        reader.ErrorOccurred += (_, args) => observed.TrySetResult(args);
        await reader.ConnectAsync(timeout.Token);
        Assert.Contains(ReaderConnectionState.Ready, transitions);
        transport.EnqueueFailure(new IOException("receive failure"));
        await observed.Task.WaitAsync(timeout.Token);
        Assert.Contains(ReaderConnectionState.Faulted, transitions);
    }

    [Fact]
    public async Task FaultedReader_DoesNotGenerateNewKeepaliveTimeouts()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithKeepaliveTimeout(TimeSpan.FromMilliseconds(500))
            .Build();
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted) { faulted.TrySetResult(); }
        };
        reader.KeepaliveTimedOut += (_, _) =>
        {
            if (reader.ConnectionState == ReaderConnectionState.Faulted) { stale.TrySetResult(); }
        };
        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFailure(new IOException("receive failure"));
        await faulted.Task.WaitAsync(timeout.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(1100), timeout.Token);
        Assert.False(stale.Task.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticReconnect_RespectsExplicitDisconnect(bool disconnect)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithAutomaticReconnect(new LlrpAutomaticReconnectOptions(
                maximumAttempts: 2, initialDelay: TimeSpan.FromMilliseconds(300),
                maximumDelay: TimeSpan.FromMilliseconds(300)))
            .Build();
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted) { faulted.TrySetResult(); }
            if (args.CurrentState == ReaderConnectionState.Ready && faulted.Task.IsCompleted) { readyAgain.TrySetResult(); }
        };
        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFailure(new IOException("simulated receive failure"));
        await faulted.Task.WaitAsync(timeout.Token);
        if (disconnect)
        {
            await reader.DisconnectAsync(timeout.Token);
            await Task.Delay(TimeSpan.FromMilliseconds(900), timeout.Token);
            Assert.Equal(1, transport.ConnectCallCount);
            Assert.Equal(ReaderConnectionState.Disconnected, reader.ConnectionState);
        }
        else
        {
            await readyAgain.Task.WaitAsync(timeout.Token);
            Assert.True(reader.IsConnected);
            Assert.Equal(2, transport.ConnectCallCount);
            Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
            Assert.Null(reader.AppliedInventory);
            Assert.DoesNotContain(transport.SentFrames, frame =>
                LlrpMessageHeader.Decode(frame).MessageType is V101Messages.ADD_ROSPEC.MessageType or V101Messages.ADD_ACCESSSPEC.MessageType);
        }
    }

    [Fact]
    public async Task DisposeAsync_CancelsAutomaticReconnectAttemptInFlight()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var transport = new ScriptedLlrpTransport();
        var reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithAutomaticReconnect(new LlrpAutomaticReconnectOptions(
                maximumAttempts: 3, initialDelay: TimeSpan.FromMilliseconds(10),
                maximumDelay: TimeSpan.FromMilliseconds(10)))
            .Build();
        try
        {
            var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            reader.ConnectionChanged += (_, args) =>
            {
                if (args.CurrentState == ReaderConnectionState.Faulted) { faulted.TrySetResult(); }
            };
            await reader.ConnectAsync(timeout.Token);
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            transport.ConnectGate = gate;
            transport.EnqueueFailure(new IOException("simulated receive failure"));
            await faulted.Task.WaitAsync(timeout.Token);
            while (transport.ConnectCallCount < 2)
            {
                await Task.Delay(10, timeout.Token);
            }

            await reader.DisposeAsync().AsTask().WaitAsync(timeout.Token);

            Assert.Equal(ReaderConnectionState.Disconnected, reader.ConnectionState);
            int connectsAfterDispose = transport.ConnectCallCount;
            await Task.Delay(100, timeout.Token);
            Assert.Equal(connectsAfterDispose, transport.ConnectCallCount);
        }
        finally
        {
            await reader.DisposeAsync();
        }
    }

    [Fact]
    public async Task DisconnectAsync_CancelsAutomaticReconnectAttemptInFlight()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithAutomaticReconnect(new LlrpAutomaticReconnectOptions(
                maximumAttempts: 3, initialDelay: TimeSpan.FromMilliseconds(10),
                maximumDelay: TimeSpan.FromMilliseconds(10)))
            .Build();
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted) { faulted.TrySetResult(); }
        };
        await reader.ConnectAsync(timeout.Token);
        transport.ConnectGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.EnqueueFailure(new IOException("simulated receive failure"));
        await faulted.Task.WaitAsync(timeout.Token);
        while (transport.ConnectCallCount < 2)
        {
            await Task.Delay(10, timeout.Token);
        }

        await reader.DisconnectAsync(timeout.Token).WaitAsync(timeout.Token);

        Assert.Equal(ReaderConnectionState.Disconnected, reader.ConnectionState);
        int connectsAfterDisconnect = transport.ConnectCallCount;
        await Task.Delay(100, timeout.Token);
        Assert.Equal(connectsAfterDisconnect, transport.ConnectCallCount);
    }

    [Fact]
    public async Task AutomaticReconnect_RestartsWhenFaultArrivesDuringPreviousAttemptCleanup()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithAutomaticReconnect(new LlrpAutomaticReconnectOptions(
                maximumAttempts: 2, initialDelay: TimeSpan.FromMilliseconds(10),
                maximumDelay: TimeSpan.FromMilliseconds(10)))
            .Build();
        int readyCount = 0;
        int faultedCount = 0;
        int secondFaultTriggered = 0;
        var secondFaulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thirdReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted)
            {
                if (Interlocked.Increment(ref faultedCount) == 2)
                {
                    secondFaulted.TrySetResult();
                }
            }
            else if (args.CurrentState == ReaderConnectionState.Ready)
            {
                int count = Interlocked.Increment(ref readyCount);
                if (count == 2 && Interlocked.Exchange(ref secondFaultTriggered, 1) == 0)
                {
                    transport.EnqueueFailure(new IOException("second failure during cleanup"));
                    secondFaulted.Task.Wait(TimeSpan.FromSeconds(5));
                    Thread.Sleep(100);
                }
                else if (count >= 3)
                {
                    thirdReady.TrySetResult();
                }
            }
        };

        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFailure(new IOException("first failure"));
        await thirdReady.Task.WaitAsync(timeout.Token);

        Assert.Equal(3, transport.ConnectCallCount);
        Assert.Equal(ReaderConnectionState.Ready, reader.ConnectionState);
    }

    internal static LlrpReader CreateReader(ScriptedLlrpTransport transport)
    {
        LlrpReaderOptions options = new LlrpReaderBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .BuildOptions();
        return new LlrpReader(options);
    }

    [Fact]
    public async Task Receive_CloseConnection_FlagsDeviceInitiatedCloseAndAcknowledges()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = CreateReader(transport);
        var faulted = new TaskCompletionSource<ReaderConnectionChangedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted)
            {
                faulted.TrySetResult(args);
            }
        };

        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFrame(LlrpTestFrames.CloseConnectionFrame(7));
        // The reader closes the TCP connection shortly after sending CLOSE_CONNECTION; wait for the SDK's
        // acknowledgment to be sent before simulating the link loss (mirrors the real-device ordering).
        byte[]? acknowledgment = await WaitForSentFrameAsync(
            transport,
            frame => LlrpMessageHeader.Decode(frame).MessageType ==
                V101Messages.CLOSE_CONNECTION_RESPONSE.MessageType,
            timeout.Token);
        transport.EnqueueFailure(new IOException("simulated close after CLOSE_CONNECTION"));

        ReaderConnectionChangedEventArgs transition = await faulted.Task.WaitAsync(timeout.Token);
        Assert.Equal(ReaderConnectionState.Ready, transition.PreviousState);
        Assert.True(transition.DeviceInitiatedClose);
        Assert.NotNull(acknowledgment);
    }

    private static async Task<byte[]?> WaitForSentFrameAsync(
        ScriptedLlrpTransport transport,
        Func<byte[], bool> predicate,
        CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            byte[]? match = transport.SentFrames.FirstOrDefault(predicate);
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }
}
