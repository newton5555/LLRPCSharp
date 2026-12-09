using LlrpSdk.Tests.Support;

namespace LlrpSdk.Tests;

public sealed class ReportDispatcherTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SlowObserver_BoundedQueueDropsOldest_AndResetDiscardsOldBacklog(bool reset)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var controller = new InventoryController(reader, 2);
        var dispatcher = new ReportDispatcher(reader, controller, 2, _ => true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var overflow = new TaskCompletionSource<TagReportOverflowEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var seen = new System.Collections.Concurrent.ConcurrentQueue<string>();
        dispatcher.TagReportsDropped += (_, args) => overflow.TrySetResult(args);
        // An exception from one handler must not suppress subsequent handlers.
        dispatcher.AddTagReportObserver((_, _) => throw new InvalidOperationException("Test subscriber"));
        dispatcher.AddTagReportObserver((_, args) =>
        {
            seen.Enqueue(args.Report.EpcHex);
            if (args.Report.EpcHex == "01")
            {
                entered.TrySetResult();
                release.Wait(timeout.Token);
            }
            if (args.Report.EpcHex == (reset ? "05" : "04"))
            {
                finished.TrySetResult();
            }
        });
        TagReport Make(byte epc) => new(new byte[] { epc }, null, null, null, null, null, null, null, null, null, null);

        try
        {
            dispatcher.Publish(Make(1));
            await entered.Task.WaitAsync(timeout.Token);
            dispatcher.Publish(Make(2));
            dispatcher.Publish(Make(3));
            dispatcher.Publish(Make(4));
            Assert.Equal(1, dispatcher.DroppedReportCount);
            if (reset)
            {
                dispatcher.ResetConnection();
                dispatcher.Publish(Make(5));
            }

            release.Set();
            await finished.Task.WaitAsync(timeout.Token);
            Assert.Equal(reset ? new[] { "01", "05" } : new[] { "01", "03", "04" }, seen.ToArray());
            Assert.Equal(1, dispatcher.DroppedReportCount);
            if (!reset)
            {
                var args = await overflow.Task.WaitAsync(timeout.Token);
                Assert.Equal(1, args.TotalDropped);
            }
            else
            {
                Assert.False(overflow.Task.IsCompleted);
            }
        }
        finally
        {
            release.Set();
            dispatcher.Complete(null);
        }
    }

    [Fact]
    public async Task ReaderStream_ResetDropsBacklogWithoutClosingEnumeration()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var dispatcher = new ReportDispatcher(reader, new InventoryController(reader, 2), 2, _ => true);
        TagReport Make(byte epc) => new(new byte[] { epc }, null, null, null, null, null, null, null, null, null, null);
        await using var stream = dispatcher.ReadTagReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        try
        {
            var first = stream.MoveNextAsync().AsTask();
            dispatcher.Publish(Make(1));
            Assert.True(await first.WaitAsync(timeout.Token));
            dispatcher.Publish(Make(2));
            dispatcher.Publish(Make(3));
            dispatcher.ResetConnection();
            dispatcher.Publish(Make(4));
            Assert.True(await stream.MoveNextAsync());
            Assert.Equal("04", stream.Current.EpcHex);
            Assert.Equal(0, dispatcher.DroppedReportCount);
        }
        finally
        {
            dispatcher.Complete(null);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndedInventory_ReleasesInactiveOutlet(bool eventOutlet)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var controller = new InventoryController(reader, 2);
        var dispatcher = new ReportDispatcher(reader, controller, 2, _ => true);
        TagReport Make(byte epc) => new(new byte[] { epc }, 7, null, null, null, null, null, null, null, null, null);
        var first = controller.Create(null, 7, null, InventoryRuntimeState.Running);
        controller.Activate(first);
        EventHandler<TagReportEventArgs> handler = (_, _) => { };
        try
        {
            if (eventOutlet)
            {
                dispatcher.AddTagReportObserver(handler);
                dispatcher.RemoveTagReportObserver(handler);
            }
            else
            {
                await using var stream = dispatcher.ReadTagReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
                var move = stream.MoveNextAsync().AsTask();
                dispatcher.Publish(Make(1));
                Assert.True(await move.WaitAsync(timeout.Token));
                dispatcher.Publish(Make(2));
            }
            Assert.True(controller.Complete(first));
            var next = controller.Create(null, 7, null, InventoryRuntimeState.Running);
            controller.Activate(next);
            await using var reports = dispatcher.ReadInventorySessionReports(next, timeout.Token).GetAsyncEnumerator(timeout.Token);
            var pending = reports.MoveNextAsync().AsTask();
            dispatcher.Publish(Make(3));
            Assert.True(await pending.WaitAsync(timeout.Token));
            Assert.Equal("03", reports.Current.EpcHex);
        }
        finally
        {
            controller.CompleteCurrent();
            dispatcher.Complete(null);
        }
    }

    [Fact]
    public async Task MultiAccessSession_RoutesEachClaimedAccessAndRejectsForeignReports()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var controller = new InventoryController(reader, 4);
        var dispatcher = new ReportDispatcher(reader, controller, 4, _ => true);
        var session = controller.Create(null, 7, [8u, 9u], InventoryRuntimeState.Running);
        controller.Activate(session);
        TagReport Make(uint ro, uint access) => new(new byte[] { (byte)access }, ro, null, null, null, null, null, null, null, null, access);
        try
        {
            await using var reports = dispatcher.ReadInventorySessionReports(session, timeout.Token).GetAsyncEnumerator(timeout.Token);
            var move = reports.MoveNextAsync().AsTask();
            dispatcher.Publish(Make(7, 10));
            dispatcher.Publish(Make(99, 8));
            dispatcher.Publish(Make(7, 8));
            dispatcher.Publish(Make(7, 9));
            Assert.True(await move.WaitAsync(timeout.Token));
            Assert.Equal(8u, reports.Current.AccessSpecId);
            Assert.True(await reports.MoveNextAsync());
            Assert.Equal(9u, reports.Current.AccessSpecId);
            controller.Complete(session);
            Assert.False(await reports.MoveNextAsync());
        }
        finally
        {
            controller.CompleteCurrent();
            dispatcher.Complete(null);
        }
    }
    [Fact]
    public async Task SuccessorInventory_DiscardsOldConnectionStreamBacklog()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var controller = new InventoryController(reader, 4);
        var dispatcher = new ReportDispatcher(reader, controller, 4, _ => true);
        TagReport Make(byte epc) => new(new byte[] { epc }, 7, null, null, null, null, null, null, null, null, null);
        var first = controller.Create(null, 7, null, InventoryRuntimeState.Running);
        controller.Activate(first);
        await using var stream = dispatcher.ReadTagReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        try
        {
            var move = stream.MoveNextAsync().AsTask();
            dispatcher.Publish(Make(1));
            Assert.True(await move.WaitAsync(timeout.Token));
            dispatcher.Publish(Make(2));
            controller.Complete(first);
            controller.Activate(controller.Create(null, 7, null, InventoryRuntimeState.Running));
            dispatcher.Publish(Make(3));
            Assert.True(await stream.MoveNextAsync());
            Assert.Equal("03", stream.Current.EpcHex);
            Assert.Equal(0, dispatcher.DroppedReportCount);
        }
        finally
        {
            controller.CompleteCurrent();
            dispatcher.Complete(null);
        }
    }
}
