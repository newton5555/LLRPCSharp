using LlrpSdk.Tests.Support;
using Xunit;

namespace LlrpSdk.Tests;

public sealed class InventoryControllerTests
{
    [Fact]
    public async Task CompletedSession_CannotBeResurrectedByLateStateUpdate()
    {
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var session = new InventorySession(reader, null, 7, null, InventoryRuntimeState.Enabled, 4);
        session.Complete(InventoryRuntimeState.Disabled);
        session.SetState(InventoryRuntimeState.Running);
        Assert.True(session.IsCompleted);
        Assert.Equal(InventoryRuntimeState.Disabled, session.State);
        session.Complete(InventoryRuntimeState.Enabled);
        Assert.Equal(InventoryRuntimeState.Disabled, session.State);
    }

    [Fact]
    public async Task CompletionOfOldSession_DoesNotDetachSuccessor()
    {
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var controller = new InventoryController(reader, 4);
        var first = controller.Create(null, 7, null, InventoryRuntimeState.Running);
        controller.Activate(first);
        Assert.True(controller.Complete(first));
        var second = controller.Create(null, 7, null, InventoryRuntimeState.Running);
        controller.Activate(second);

        Assert.False(controller.Complete(first));
        Assert.Same(second, controller.Active);
        Assert.False(second.IsCompleted);
        controller.CompleteCurrent();
        Assert.Null(controller.Active);
        Assert.True(second.IsCompleted);
    }

    [Fact]
    public async Task Activate_RejectsConcurrentOrCompletedSession()
    {
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var controller = new InventoryController(reader, 4);
        var first = controller.Create(null, 7, null, InventoryRuntimeState.Enabled);
        var second = controller.Create(null, 8, null, InventoryRuntimeState.Enabled);
        controller.Activate(first);
        Assert.Throws<InvalidOperationException>(() => controller.Activate(second));
        Assert.Same(first, controller.Active);
        controller.CompleteCurrent();
        Assert.Throws<InvalidOperationException>(() => controller.Activate(first));
        Assert.Null(controller.Active);
        controller.Activate(second);
        Assert.Same(second, controller.Active);
        controller.CompleteCurrent();
    }

    [Fact]
    public async Task CompletedSession_AllowsOnlyOneDrain()
    {
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var session = new InventorySession(reader, null, 7, null, InventoryRuntimeState.Running, 4);
        var report = new TagReport(new byte[] { 1 }, 7, null, null, null, null, null, null, null, null, null);
        session.Publish(report);
        session.Publish(report);
        session.Complete(InventoryRuntimeState.Disabled);
        await using var first = session.ReadReportsAsync().GetAsyncEnumerator();
        Assert.True(await first.MoveNextAsync());
        await using var second = session.ReadReportsAsync().GetAsyncEnumerator();
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await second.MoveNextAsync());
        Assert.True(await first.MoveNextAsync());
        Assert.False(await first.MoveNextAsync());
    }

    [Fact]
    public async Task CompletedSession_DoesNotCountRejectedWritesAsDroppedReports()
    {
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var session = new InventorySession(reader, null, 7, null, InventoryRuntimeState.Running, 1);
        var report = new TagReport(new byte[] { 1 }, 7, null, null, null, null, null, null, null, null, null);
        session.Publish(report);
        session.Publish(report with { ElectronicProductCode = new byte[] { 2 } });
        Assert.Equal(1, session.DroppedReportCount);
        session.Complete(InventoryRuntimeState.Disabled);
        session.Publish(report);
        Assert.Equal(1, session.DroppedReportCount);
        await using var drain = session.ReadReportsAsync().GetAsyncEnumerator();
        Assert.True(await drain.MoveNextAsync());
        Assert.Equal("02", drain.Current.EpcHex);
        Assert.False(await drain.MoveNextAsync());
    }
}
