using LlrpNet.Core.Protocol;
using LlrpSdk.Tests.Support;
using V101 = LlrpNet.Protocol.Parameters.V1_0_1;

namespace LlrpSdk.Tests;

public sealed class InventoryPlanTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompilePlan_ProducesEditableWireGraphWithoutMutatingReader(bool attached)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var sent = transport.SentFrames.Count;
        var desired = reader.DesiredSettings;
        var current = reader.CurrentInventorySettings;
        var mode = reader.ResourceMode;
        var settings = new InventorySettings
        {
            ReportEveryNTags = 7,
            AttachedData = new AttachedDataOptions { Enabled = attached }
        };

        var plan = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        Assert.Equal(LlrpProtocolVersion.Version101, plan.ProtocolVersion);
        var ro = Assert.IsType<V101.ROSpec>(plan.RoSpec);
        Assert.Equal((ushort)7, ro.ROReportSpec!.N);
        Assert.Equal(LlrpReader.ManagedInventoryRoSpecId, ro.ROSpecID);
        if (attached)
        {
            var access = Assert.IsType<V101.AccessSpec>(Assert.Single(plan.AccessSpecs));
            Assert.Equal(ro.ROSpecID, access.ROSpecID);
        }
        else
        {
            Assert.Empty(plan.AccessSpecs);
        }
        var edited = plan with { RoSpec = ro with { ROReportSpec = ro.ROReportSpec with { N = 19 } } };
        Assert.Equal((ushort)19, Assert.IsType<V101.ROSpec>(edited.RoSpec).ROReportSpec!.N);
        Assert.Equal((ushort)7, ro.ROReportSpec.N);
        Assert.Equal((ushort)7, settings.ReportEveryNTags);
        Assert.Equal(sent, transport.SentFrames.Count);
        Assert.Same(desired, reader.DesiredSettings);
        Assert.Same(current, reader.CurrentInventorySettings);
        Assert.Equal(mode, reader.ResourceMode);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
    }

    [Fact]
    public async Task CompilePlan_RejectsInvalidIntentBeforeAnyWireOperation()
    {
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync();
        int sent = transport.SentFrames.Count;
        await Assert.ThrowsAsync<SettingsValidationException>(() =>
            reader.CompileInventoryPlanAsync(new InventorySettings { InventoryParameterSpecId = 0 }));
        Assert.Equal(sent, transport.SentFrames.Count);
    }
}
