using V101Parameters = LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpSdk.Hardware.Tests;

/// <summary>
/// Managed <see cref="LlrpReader"/> hardware acceptance tests. These tests require a real reader on the network
/// (see <c>appsettings.local.json</c>) and at least one tag in the field; they are non-destructive: no tag writes.
/// The reconnect test temporarily changes the report hold setting and restores it.
/// </summary>
/// <remarks>
/// Verified against Impinj R420, firmware 6.4.1.x, LLRP 1.0.1. Tag-population estimation is not enabled because
/// that firmware rejects it (see docs/acceptance/reader-interoperability.md).
/// </remarks>
public sealed class ManagedReaderHardwareTests
{
    [Fact]
    public async Task ManagedInventory_OnePhaseStart_ReportsTagsAndCleansUp()
    {
        if (HardwareTestEnvironment.SkipReason is { } skip)
        {
            return;
        }

        TargetReaderConfig config = HardwareTestEnvironment.Config.TargetReader;
        await using LlrpReader reader = CreateReader(config);
        await reader.ConnectAsync();

        ReaderSettingsDefaults defaults = await reader.GetDefaultSettingsAsync();
        InventorySettings template = defaults.Settings.Inventory ?? new InventorySettings();
        InventorySettings inventory = template with
        {
            AntennaIds = config.Antennas.ToArray(),
            AntennaConfigurations = template.AntennaConfigurations
                .Where(a => a.AntennaId == 0 || config.Antennas.Contains((ushort)0) || config.Antennas.Contains(a.AntennaId))
                .ToArray(),
        };

        // One-phase inventory on an idle test reader.
        await using var session = await reader.StartInventoryAsync(inventory);
        IReadOnlyList<TagReport> reports;
        try
        {
            reports = await SampleReportsAsync(session, maxReports: 5, duration: TimeSpan.FromSeconds(8));
            Assert.NotEmpty(reports); // Requires at least one tag in the field.
            Assert.All(reports, report => Assert.False(string.IsNullOrEmpty(report.EpcHex), "Report must carry a hex EPC."));
        }
        finally
        {
            await reader.ClearInventorySettingsAsync(); // Clean up even on failure so tests never poison the shared device.
        }

        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
    }

    [Fact]
    public async Task ManagedInventory_TwoPhaseStart_StartsDeployedInventory()
    {
        if (HardwareTestEnvironment.SkipReason is { } skip)
        {
            return;
        }

        TargetReaderConfig config = HardwareTestEnvironment.Config.TargetReader;
        await using LlrpReader reader = CreateReader(config);
        await reader.ConnectAsync();
        await reader.ClearInventorySettingsAsync(); // Defensive: ensure a clean device before this test's deployment.

        ReaderSettingsDefaults defaults = await reader.GetDefaultSettingsAsync();
        InventorySettings template = defaults.Settings.Inventory ?? new InventorySettings();
        InventorySettings inventory = template with
        {
            AntennaIds = config.Antennas.ToArray(),
            AntennaConfigurations = template.AntennaConfigurations
                .Where(a => a.AntennaId == 0 || config.Antennas.Contains((ushort)0) || config.Antennas.Contains(a.AntennaId))
                .ToArray(),
        };

        // Two-phase: deploy without starting, then start explicitly.
        await reader.PrepareInventoryAsync(inventory);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState); // Deployed but not running.

        await using var session = await reader.StartPreparedInventoryAsync();
        try
        {
            IReadOnlyList<TagReport> reports = await SampleReportsAsync(session, maxReports: 5, duration: TimeSpan.FromSeconds(8));
            Assert.NotEmpty(reports); // Requires at least one tag in the field.
        }
        finally
        {
            await session.StopAsync();
            await reader.ClearInventorySettingsAsync(); // Clean up even on failure so tests never poison the shared device.
        }
    }

    [Theory]
    [InlineData(TagMemoryBank.User)]
    [InlineData(TagMemoryBank.Tid)]
    public async Task TagAccess_ReadsTagMemory_NonDestructive(TagMemoryBank bank)
    {
        if (HardwareTestEnvironment.SkipReason is { } skip)
        {
            return;
        }

        TargetReaderConfig config = HardwareTestEnvironment.Config.TargetReader;
        await using LlrpReader reader = CreateReader(config);
        await reader.ConnectAsync();

        // Locate one tag first so the access operation has a concrete target.
        var inventory = new InventorySettings { AntennaIds = config.Antennas.ToArray() };
        await using var discovery = await reader.StartInventoryAsync(inventory);
        IReadOnlyList<TagReport> discovered;
        try
        {
            discovered = await SampleReportsAsync(discovery, maxReports: 200, duration: TimeSpan.FromSeconds(4));
            await discovery.StopAsync();
        }
        finally
        {
            await reader.ClearInventorySettingsAsync();
        }
        Assert.NotEmpty(discovered);

        // Prefer a repeatedly observed EPC over a single transient read at the edge of the field.
        string? requiredEpc = config.ReadTagEpc;
        var candidates = discovered.Where(report => string.IsNullOrEmpty(requiredEpc) ||
            string.Equals(report.EpcHex, requiredEpc, StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(candidates);
        var target = candidates.GroupBy(report => report.EpcHex)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .First();
        byte[] epc = Convert.FromHexString(target.Key);
        var selection = new TagSelection
        {
            MemoryBank = TagMemoryBank.ElectronicProductCode,
            BitPointer = 32,
            BitLength = checked((ushort)(epc.Length * 8)),
            Mask = Enumerable.Repeat((byte)0xFF, epc.Length).ToArray(),
            Data = epc,
        };

        // Read is non-destructive; the tag access temporarily takes over inventory resources and cleans up after.
        TagAccessResult result = await reader.ReadTagMemoryAsync(
            new ReadTagRequest
            {
                Selection = selection,
                MemoryBank = bank,
                WordPointer = 0,
                WordCount = 1,
            },
            timeout: TimeSpan.FromSeconds(10));

        Assert.True(result.Operation.Success, $"Tag read failed: {result.Operation.Error}");
        Assert.NotNull(result.Operation.ReadData);
    }

    [Fact]
    public async Task ImpinjSerializedTid_IsProjectedWhenRequested()
    {
        if (HardwareTestEnvironment.SkipReason is { } skip || !HardwareTestEnvironment.Config.TargetReader.SupportsImpinjExtensions)
        {
            return;
        }

        TargetReaderConfig config = HardwareTestEnvironment.Config.TargetReader;
        await using LlrpReader reader = CreateReader(config);
        await reader.ConnectAsync();

        InventorySettings inventory = InventorySettings.Create(builder => builder
            .Antennas(config.Antennas.ToArray())
            .Impinj(imp => imp.IncludeSerializedTid().IncludePeakRssi()));

        await using var session = await reader.StartInventoryAsync(inventory);
        try
        {
            IReadOnlyList<TagReport> reports = await SampleReportsAsync(session, maxReports: 5, duration: TimeSpan.FromSeconds(8));
            Assert.NotEmpty(reports); // Requires at least one tag in the field.
            Assert.Contains(reports, report => !string.IsNullOrEmpty(report.GetSerializedTidHex()));
        }
        finally
        {
            await reader.ClearInventorySettingsAsync(); // Clean up even on failure so tests never poison the shared device.
        }
    }

    [Fact]
    public async Task QuerySettingsAsync_ReturnsDeviceConfiguration()
    {
        if (HardwareTestEnvironment.SkipReason is { } skip)
        {
            return;
        }

        TargetReaderConfig config = HardwareTestEnvironment.Config.TargetReader;
        await using LlrpReader reader = CreateReader(config);
        await reader.ConnectAsync();

        ReaderSettingsSnapshot snapshot = await reader.QuerySettingsAsync();

        Assert.NotNull(snapshot.Settings.Configuration);
        Assert.NotEmpty(snapshot.Settings.Configuration.Antennas);
    }

    [Fact]
    public async Task HoldEventsAndReportsUponReconnect_ReportsFlowRestoredAfterReconnect()
    {
        if (HardwareTestEnvironment.SkipReason is { } skip)
        {
            return;
        }

        TargetReaderConfig config = HardwareTestEnvironment.Config.TargetReader;
        await using LlrpReader reader = CreateReader(config);
        await reader.ConnectAsync();

        // Only meaningful when the device advertises event/report holding support.
        if (reader.Capabilities?.RawResponse is not V101Messages.GET_READER_CAPABILITIES_RESPONSE capabilities ||
            capabilities.LLRPCapabilities?.SupportsEventAndReportHolding != true)
        {
            return; // Device does not support the hold mechanism; environment capability, not an SDK failure.
        }

        uint? ownedId = null;
        ReaderConfiguration original = (await reader.QuerySettingsAsync()).Settings.Configuration;
        try
        {
            await reader.ApplyConfigurationAsync(original with { HoldEventsAndReportsUponReconnect = true });
            var inventory = new InventorySettings { AntennaIds = config.Antennas.ToArray() };
            await using var session = await reader.StartInventoryAsync(inventory);
            ownedId = session.RoSpecId;
            IReadOnlyList<TagReport> before = await SampleReportsAsync(session, maxReports: 3, duration: TimeSpan.FromSeconds(8));
            Assert.NotEmpty(before); // Requires at least one tag in the field.

            // 3. Reconnect: the reader holds events/reports until the SDK releases them with
            //    ENABLE_EVENTS_AND_REPORTS after managed state synchronization.
            await reader.ReconnectAsync();
            // The previous session is connection-scoped. Observe the surviving ROSpec explicitly.
            await using var resumed = await reader.AttachInventoryAsync(session.RoSpecId);
            IReadOnlyList<TagReport> after = await SampleReportsAsync(resumed, maxReports: 3, duration: TimeSpan.FromSeconds(8));
            Assert.NotEmpty(after);
        }
        finally
        {
            try
            {
                if (ownedId is uint id)
                {
                    var resources = await reader.RoSpecs.GetAllAsync();
                    var spec = resources.OfType<V101Parameters.ROSpec>().SingleOrDefault(item => item.ROSpecID == id);
                    if (spec is not null)
                    {
                        if (spec.CurrentState.ToString() == "Active")
                        {
                            await reader.RoSpecs.StopAsync(id);
                        }
                        await reader.RoSpecs.DeleteAsync(id);
                    }
                }
            }
            finally
            {
                await reader.ApplyConfigurationAsync(original);
                Assert.Equal(original.HoldEventsAndReportsUponReconnect,
                    (await reader.QuerySettingsAsync()).Settings.Configuration.HoldEventsAndReportsUponReconnect);
            }
        }
    }

    private static LlrpReader CreateReader(TargetReaderConfig config)
    {
        LlrpReaderBuilder builder = LlrpReader.CreateBuilder(config.Ip)
            .WithPort(config.Port)
            .WithConnectTimeout(TimeSpan.FromSeconds(10))
            .WithRequestTimeout(TimeSpan.FromSeconds(10));
        if (config.SupportsImpinjExtensions)
        {
            builder.UseImpinj();
        }

        return builder.Build();
    }

    private static async Task<IReadOnlyList<TagReport>> SampleReportsAsync(
        InventorySession session,
        int maxReports,
        TimeSpan duration)
    {
        var reports = new List<TagReport>();
        using var cts = new CancellationTokenSource(duration);
        try
        {
            await foreach (TagReport report in session.ReadReportsAsync(cts.Token))
            {
                reports.Add(report);
                if (reports.Count >= maxReports)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Sampling window elapsed; return what was observed.
        }

        return reports;
    }
}
