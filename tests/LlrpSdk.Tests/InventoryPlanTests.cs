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
        var current = reader.AppliedInventory?.SourceSettings;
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
            Assert.Equal(LlrpNet.Protocol.Enumerations.V1_0_1.AccessSpecStopTriggerType.Null, access.AccessSpecStopTrigger.AccessSpecStopTrigger_2);
            Assert.Equal((ushort)0, access.AccessSpecStopTrigger.OperationCountValue);
            Assert.Equal(LlrpNet.Protocol.Enumerations.V1_0_1.AccessReportTriggerType.Whenever_ROReport_Is_Generated, access.AccessReportSpec!.AccessReportTrigger);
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
        Assert.Same(current, reader.AppliedInventory?.SourceSettings);
        Assert.Equal(mode, reader.ResourceMode);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public void AttachedReadAndSingleAccess_UseDistinctWireLifetimes(LlrpProtocolVersion version)
    {
        ILlrpProtocolAdapter adapter = version switch
        {
            LlrpProtocolVersion.Version101 => new Llrp101ProtocolAdapter(),
            LlrpProtocolVersion.Version11 => new Llrp11ProtocolAdapter(),
            LlrpProtocolVersion.Version20 => new Llrp20ProtocolAdapter(),
            _ => throw new ArgumentOutOfRangeException(nameof(version)),
        };
        var request = new ReadTagRequest
        {
            Selection = new TagSelection { MemoryBank = TagMemoryBank.ElectronicProductCode, BitPointer = 32, BitLength = 1, Mask = new byte[] { 0 }, Data = new byte[] { 0 } },
            MemoryBank = TagMemoryBank.Tid,
            WordCount = 6,
        };
        var attached = adapter.CompileAttachedRead(8, 7, request);
        var once = adapter.CompileTagAccess(8, 7, request);
        Assert.True(InventoryPlanGraph.IsContinuousAccess(attached));
        Assert.False(InventoryPlanGraph.IsContinuousAccess(once));
        static (long Report, ushort Count) GetLifetime(LlrpNet.Protocol.Parameters.ILlrpParameter item) => item switch
        {
            V101.AccessSpec access => ((long)access.AccessReportSpec!.AccessReportTrigger, access.AccessSpecStopTrigger.OperationCountValue),
            LlrpNet.Protocol.Parameters.V1_1.AccessSpec access => ((long)access.AccessReportSpec!.AccessReportTrigger, access.AccessSpecStopTrigger.OperationCountValue),
            LlrpNet.Protocol.Parameters.V2_0.AccessSpec access => ((long)access.AccessReportSpec!.AccessReportTrigger, access.AccessSpecStopTrigger.OperationCountValue),
            _ => throw new ArgumentException("Expected AccessSpec.", nameof(item)),
        };
        Assert.Equal((0L, (ushort)0), GetLifetime(attached));
        Assert.Equal((1L, (ushort)1), GetLifetime(once));
    }
    [Fact]
    public void Builder_UpdatesRfTupleAndTriggersWithoutMutatingSource()
    {
        var original = InventorySettings.Create(b => b.Antennas(1)
            .TransmitPower(1, 10, 1, 0).ReceiveSensitivity(1, 2)
            .StartOnGpi(1).StopAfter(500));
        var rf = Assert.Single(original.AntennaConfigurations);
        Assert.Equal((ushort)10, rf.TransmitPowerIndex);
        Assert.Equal((ushort)1, rf.HopTableId);
        Assert.Equal((ushort)0, rf.ChannelIndex);
        Assert.Equal((ushort)2, rf.ReceiverSensitivityIndex);
        Assert.Equal(InventoryStartTriggerType.Gpi, original.StartTrigger.Type);
        Assert.Equal((ushort)1, original.StartTrigger.GpiPortNumber);
        Assert.True(original.StartTrigger.GpiState);
        Assert.Equal(500u, original.StopTrigger.DurationMilliseconds);
        var edited = original.Edit(b => b.ReceiveSensitivity(1, 3).StartPeriodically(1000).StopManually());
        Assert.Equal((ushort)10, Assert.Single(edited.AntennaConfigurations).TransmitPowerIndex);
        Assert.Equal((ushort)3, Assert.Single(edited.AntennaConfigurations).ReceiverSensitivityIndex);
        Assert.Equal((ushort)2, rf.ReceiverSensitivityIndex);
        Assert.Equal(InventoryStartTriggerType.Periodic, edited.StartTrigger.Type);
        Assert.Equal(1000u, edited.StartTrigger.PeriodMilliseconds);
        Assert.Equal(InventoryStopTriggerType.None, edited.StopTrigger.Type);
        Assert.Equal(InventoryStartTriggerType.Immediate, edited.Edit(b => b.StartImmediately()).StartTrigger.Type);
        Assert.Equal(InventoryStartTriggerType.None, edited.Edit(b => b.StartExplicitly()).StartTrigger.Type);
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
