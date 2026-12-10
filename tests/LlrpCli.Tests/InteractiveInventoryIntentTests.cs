using System.Collections.Concurrent;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using LlrpDevice.Virtual;
using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Zebra;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class InteractiveInventoryIntentTests
{
    [Fact]
    public async Task UnchangedIntentReusesPreparedGraph_ChangedIntentRedeploys()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        await intent.SetAsync(reader, ["--session", "1"], token);
        await intent.PrepareAsync(reader, token);
        var prepared = reader.AppliedInventory;
        Assert.NotNull(prepared);
        received.Clear();

        var first = await intent.StartAsync(reader, token);
        Assert.Same(prepared, reader.AppliedInventory);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        Assert.Contains(V101.START_ROSPEC.MessageType, received);

        await intent.SetAsync(reader, ["--session", "2"], token);
        Assert.True(intent.HasPendingChanges);
        Assert.Equal((byte)1, reader.AppliedInventory!.SourceSettings!.Session);
        Assert.Equal((byte)2, (await intent.GetAsync(reader, token)).Session);
        await first.StopAsync(token);
        received.Clear();

        var second = await intent.StartAsync(reader, token);
        Assert.False(intent.HasPendingChanges);
        Assert.Equal((byte)2, reader.AppliedInventory!.SourceSettings!.Session);
        Assert.Contains(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        await second.StopAsync(token);
    }

    [Fact]
    public async Task ResetAndClearKeepLocalIntentSeparateFromDeviceResources()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        var defaults = await intent.GetAsync(reader, token);
        byte changedSession = (byte)((defaults.Session + 1) % 4);
        await intent.SetAsync(reader, ["--session", changedSession.ToString()], token);
        await intent.PrepareAsync(reader, token);
        var prepared = reader.AppliedInventory;
        received.Clear();

        await intent.ResetToDefaultsAsync(reader, token);
        Assert.True(intent.HasPendingChanges);
        Assert.Equal(defaults.Session, (await intent.GetAsync(reader, token)).Session);
        Assert.Same(prepared, reader.AppliedInventory);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);

        await intent.ClearAsync(reader, token);
        Assert.Null(reader.AppliedInventory);
        Assert.Null(reader.DesiredSettings?.Inventory);
        Assert.Empty((await reader.ObserveResourcesAsync(token)).RoSpecs);
        Assert.True(intent.HasPendingChanges);
        Assert.Equal(defaults.Session, (await intent.GetAsync(reader, token)).Session);
        Assert.Contains(V101.DELETE_ROSPEC.MessageType, received);

        var session = await intent.StartAsync(reader, token);
        Assert.Equal(defaults.Session, reader.AppliedInventory!.SourceSettings!.Session);
        Assert.False(intent.HasPendingChanges);
        await session.StopAsync(token);
    }
    [Fact]
    public async Task SaveAndLoadUseInventoryOnlySettings_RejectInvalidWithoutChangingIntent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        await intent.SetAsync(reader, ["--session", "1"], token);
        await intent.PrepareAsync(reader, token);
        var prepared = reader.AppliedInventory;
        var path = Path.GetTempFileName();
        try
        {
            received.Clear();
            await intent.SaveAsync(reader, path, token);
            var saved = ReaderSettingsSerializer.LoadFromFile(path);
            Assert.Equal((byte)1, saved.Inventory!.Session);
            Assert.False(intent.HasPendingChanges);
            Assert.Empty(received);

            ReaderSettingsSerializer.SaveToFile(path, saved with
            {
                Configuration = new ReaderConfiguration { HoldEventsAndReportsUponReconnect = true },
                Inventory = saved.Inventory with { Session = 2 },
            });
            await intent.LoadAsync(reader, path, token);
            Assert.True(intent.HasPendingChanges);
            Assert.Equal((byte)2, (await intent.GetAsync(reader, token)).Session);
            Assert.Same(prepared, reader.AppliedInventory);

            ReaderSettingsSerializer.SaveToFile(path, new ReaderSettings());
            await Assert.ThrowsAsync<LlrpCli.Commands.CliUsageException>(() => intent.LoadAsync(reader, path, token));
            Assert.Equal((byte)2, (await intent.GetAsync(reader, token)).Session);
            Assert.Same(prepared, reader.AppliedInventory);
            Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
            Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
            Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RestartAndStatusPreserveOrdinaryOwnershipAndReuse()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.ValidateRestartAsync(reader, null, token));
        await intent.SetAsync(reader, ["--session", "1"], token);
        var first = await intent.StartAsync(reader, token);
        var prepared = reader.AppliedInventory;
        received.Clear();
        var cached = await intent.GetStatusAsync(reader, first, false, token);
        Assert.Empty(received);
        Assert.Equal("Inventorying", cached.Status.OperationState);
        Assert.Equal((byte)1, cached.Applied!.Session);
        Assert.False(cached.IsCallerAuthored);
        Assert.False(cached.SessionCompleted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.ValidateRestartAsync(reader, null, token));
        await intent.ValidateRestartAsync(reader, first, token);
        await first.StopAsync(token);
        var second = await intent.StartAsync(reader, token);
        Assert.True(first.IsCompleted);
        Assert.Same(prepared, reader.AppliedInventory);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        Assert.Contains(V101.STOP_ROSPEC.MessageType, received);
        Assert.Contains(V101.START_ROSPEC.MessageType, received);
        await second.StopAsync(token);
    }

    [Fact]
    public async Task OrdinaryCommandsDoNotReplaceOrClearRetainedCallerAuthoredPlan()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        var defaults = await intent.GetAsync(reader, token);
        await intent.PrepareAsync(reader, token);
        var plan = await reader.CompileInventoryPlanAsync(defaults, token);
        var session = await reader.StartInventoryPlanAsync(plan, InventoryResourceLifetime.RetainOnStop, token);
        await session.StopAsync(token);
        var applied = reader.AppliedInventory;
        Assert.True(applied!.IsCallerAuthored);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.PrepareAsync(reader, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.StartAsync(reader, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.ValidateRestartAsync(reader, null, token));
        await Assert.ThrowsAsync<LlrpResourceConflictException>(() => intent.ClearAsync(reader, token));
        Assert.Same(applied, reader.AppliedInventory);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.STOP_ROSPEC.MessageType, received);
        var state = await intent.GetStatusAsync(reader, null, true, token);
        Assert.True(state.IsCallerAuthored);
        Assert.Null(state.Applied);
        await reader.ClearInventoryPlanAsync(token);
    }

    [Fact]
    public async Task AdvancedParametersValidateAndPrepareWithoutStartingOrLeakingCredentials()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        var path = Path.GetTempFileName();
        try
        {
            var initial = await intent.GetAsync(reader, token);
            ReaderSettingsSerializer.SaveToFile(path, new ReaderSettings
            {
                Inventory = initial with { AttachedData = initial.AttachedData with { AccessPassword = "ABCD1234" } },
            });
            await intent.LoadAsync(reader, path, token);
            received.Clear();
            await intent.SetAsync(reader,
                ["--start-period-ms", "500", "--start-trigger", "periodic", "--stop-trigger", "duration",
                 "--stop-duration-ms", "150", "--attached-data", "on", "--attached-bank", "2",
                 "--attached-word-count", "4", "--report-trigger", "rospec", "--report-every", "0",
                 "--report-pc-bits", "on", "--report-peak-rssi", "off"], token);
            var current = await intent.GetAsync(reader, token);
            Assert.Equal(InventoryStartTriggerType.Periodic, current.StartTrigger.Type);
            Assert.Equal(500U, current.StartTrigger.PeriodMilliseconds);
            Assert.Equal(150U, current.StopTrigger.DurationMilliseconds);
            Assert.Equal((ushort)4, current.AttachedData.WordCount);
            Assert.Equal("ABCD1234", current.AttachedData.AccessPassword);
            Assert.True(current.Report.IncludePcBits);
            Assert.False(current.Report.IncludePeakRssi);
            Assert.Empty(received);
            var snapshot = InventoryIntentSnapshot.Capture(current);
            Assert.DoesNotContain("ABCD1234", System.Text.Json.JsonSerializer.Serialize(snapshot));
            Assert.DoesNotContain(snapshot.AdvancedParameters, p => p.Option.Contains("password", StringComparison.OrdinalIgnoreCase));
            Assert.False(snapshot.AdvancedParameters.Single(p => p.Option == "--start-gpi-port").Applicable);
            await Assert.ThrowsAsync<LlrpCli.Commands.CliUsageException>(() => intent.SetAsync(reader,
                ["--start-trigger", "none", "--start-period-ms", "1"], token));
            await Assert.ThrowsAsync<SettingsValidationException>(() => intent.SetAsync(reader,
                ["--attached-word-count", "0"], token));
            Assert.Same(current, await intent.GetAsync(reader, token));
            await intent.PrepareAsync(reader, token);
            var observed = await reader.ObserveResourcesAsync(token);
            Assert.Equal(InventoryRuntimeState.Disabled, observed.ManagedRoSpecState);
            Assert.Single(observed.AccessSpecs);
            Assert.Contains(V101.ADD_ROSPEC.MessageType, received);
            Assert.Contains(V101.ADD_ACCESSSPEC.MessageType, received);
            Assert.DoesNotContain(V101.ENABLE_ROSPEC.MessageType, received);
            Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
            Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
            await intent.ClearAsync(reader, token);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VendorOptionsAreScopedToActiveExtensionAndValidateWithoutDeviceWrites(bool impinj)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = impinj
            ? VirtualLlrpDeviceHost.Create(new VirtualDeviceHostOptions
            {
                ProfileId = VirtualDeviceProfiles.ImpinjR420Id,
                Port = 0,
            })
            : new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
            {
                Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
                Device = new VirtualDeviceOptions
                {
                    Identity = VirtualDeviceOptions.CreateDefaultIdentity() with
                    {
                        ManufacturerId = 161u, ModelId = 96008u, FirmwareVersion = "3.32.37.0",
                    },
                },
            });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).UseImpinj().UseZebra().Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        var before = await intent.GetAsync(reader, token);
        var vendor = impinj ? "impinj" : "zebra";
        var other = impinj ? "--zebra-phase" : "--impinj-serialized-tid";
        var metadata = InventoryIntentSnapshot.Capture(before, reader).AdvancedParameters;
        Assert.Contains(metadata, p => p.Vendor == vendor);
        Assert.DoesNotContain(metadata, p => p.Option == other);
        received.Clear();
        await Assert.ThrowsAsync<LlrpCli.Commands.CliUsageException>(() => intent.SetAsync(reader, [other, "on"], token));
        Assert.Same(before, await intent.GetAsync(reader, token));

        if (impinj)
        {
            Assert.True(metadata.Single(p => p.Option == "--impinj-serialized-tid").VerifiedSupport);
            Assert.False(metadata.Single(p => p.Option == "--impinj-population-estimation").VerifiedSupport);
            await intent.SetAsync(reader, ["--impinj-serialized-tid", "on", "--impinj-rf-phase", "on"], token);
            var configured = await intent.GetAsync(reader, token);
            var options = Assert.IsType<ImpinjInventoryReportOptions>(configured.Extensions[ImpinjInventoryReportOptions.ExtensionKey]);
            Assert.True(options.IncludeSerializedTid);
            Assert.True(options.IncludeRfPhaseAngle);
            Assert.False(options.AllowUnverifiedFields);
            await Assert.ThrowsAsync<SettingsValidationException>(() => intent.SetAsync(reader, ["--impinj-population-estimation", "on"], token));
            Assert.Same(configured, await intent.GetAsync(reader, token));
            await intent.SetAsync(reader, ["--impinj-peak-rssi", "on", "--impinj-population-estimation", "default"], token);
            var updated = Assert.IsType<ImpinjInventoryReportOptions>((await intent.GetAsync(reader, token)).Extensions[ImpinjInventoryReportOptions.ExtensionKey]);
            Assert.True(updated.IncludeSerializedTid);
            Assert.True(updated.IncludeRfPhaseAngle);
            Assert.True(updated.IncludePeakRssi);
            await intent.SetAsync(reader,
                ["--impinj-search-mode", "Dual_Target", "--impinj-filter-verification", "Active",
                 "--impinj-fixed-frequency", "Disabled", "--impinj-reduced-power-frequency", "Disabled",
                 "--impinj-low-duty-cycle", "Disabled,0,0"], token);
            var controls = await intent.GetAsync(reader, token);
            var fields = InventoryIntentSnapshot.Capture(controls, reader).AdvancedParameters.ToDictionary(p => p.Option);
            Assert.Equal("Dual_Target", fields["--impinj-search-mode"].Value);
            Assert.Equal("Active", fields["--impinj-filter-verification"].Value);
            Assert.True(fields["--impinj-filter-verification"].VerifiedSupport);
            Assert.Equal("Disabled,0,0", fields["--impinj-low-duty-cycle"].Value);
            Assert.Null(fields["--impinj-search-mode"].VerifiedSupport);
            await Assert.ThrowsAsync<SettingsValidationException>(() => intent.SetAsync(reader,
                ["--impinj-gen2x-inventory", "ID32,Full,Parity"], token));
            await Assert.ThrowsAsync<SettingsValidationException>(() => intent.SetAsync(reader,
                ["--impinj-optimized-reads", "set,1,Tid,0,4"], token));
            Assert.Same(controls, await intent.GetAsync(reader, token));

            // Exercise only local patch/projection with a synthetic imported credential.
            // This does not load or deploy an unverified feature to the reader.
            const uint credential = 0xA1B2C3D4;
            var extensions = new Dictionary<string, object?>(controls.Extensions, StringComparer.Ordinal)
            {
                [ImpinjInventoryReportOptions.ExtensionKey] = updated with
                {
                    OptimizedReads = [new ImpinjOptimizedReadOperation(1, TagMemoryBank.Tid, 0, 4, credential)],
                },
            };
            var imported = controls with { Extensions = extensions };
            var patched = InventoryAdvancedParameters.Parse(["--impinj-optimized-reads", "set,1,Tid,2,6"], reader)(imported);
            var read = Assert.Single(Assert.IsType<ImpinjInventoryReportOptions>(
                patched.Extensions[ImpinjInventoryReportOptions.ExtensionKey]).OptimizedReads);
            Assert.Equal(credential, read.AccessPassword);
            Assert.Equal((ushort)2, read.WordPointer);
            Assert.Equal((ushort)6, read.WordCount);
            var safe = System.Text.Json.JsonSerializer.Serialize(InventoryIntentSnapshot.Capture(patched, reader));
            Assert.Contains("1,Tid,2,6", safe);
            Assert.DoesNotContain(credential.ToString(System.Globalization.CultureInfo.InvariantCulture), safe);
            Assert.DoesNotContain("A1B2C3D4", safe);
            Assert.Throws<LlrpCli.Commands.CliUsageException>(() =>
                InventoryAdvancedParameters.Parse(["--impinj-optimized-reads", "set,1,Tid,2,6,12345678"], reader));
            await intent.SetAsync(reader, ["--impinj-search-mode", "default"], token);
            Assert.Equal("default", InventoryIntentSnapshot.Capture(await intent.GetAsync(reader, token), reader)
                .AdvancedParameters.Single(p => p.Option == "--impinj-search-mode").Value);
        }
        else
        {
            Assert.Null(metadata.Single(p => p.Option == "--zebra-phase").VerifiedSupport);
            await intent.SetAsync(reader, ["--zebra-zone-id", "on", "--zebra-phase", "on"], token);
            await intent.SetAsync(reader, ["--zebra-gps", "on"], token);
            var options = Assert.IsType<ZebraInventoryReportOptions>((await intent.GetAsync(reader, token)).Extensions[ZebraInventoryReportOptions.ExtensionKey]);
            Assert.True(options.IncludeZoneId);
            Assert.True(options.IncludePhase);
            Assert.True(options.IncludeGps);
        }
        Assert.Empty(received);
        Assert.True(intent.HasPendingChanges);
        Assert.Null(reader.AppliedInventory);
        var path = Path.GetTempFileName();
        try
        {
            var snapshot = InventoryIntentSnapshot.Capture(await intent.GetAsync(reader, token), reader);
            await intent.SaveAsync(reader, path, token);
            intent.Reset();
            await intent.LoadAsync(reader, path, token);
            var loaded = InventoryIntentSnapshot.Capture(await intent.GetAsync(reader, token), reader);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(snapshot), System.Text.Json.JsonSerializer.Serialize(loaded));
            Assert.Empty(received);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MissingCapabilitiesDoNotInventAntennaOrRfModeChoices()
    {
        var settings = new InventorySettings { ModeIndex = 20, Tari = 12500 };
        var metadata = InventoryBasicParameters.Capture(settings, null);
        var antennas = metadata.Single(p => p.Option == "--antennas");
        Assert.Equal("unknown", antennas.ChoiceSource);
        Assert.Equal(new[] { "all" }, antennas.Choices);
        Assert.False(antennas.ChoicesComplete);
        Assert.Null(antennas.MaxValue);
        var mode = metadata.Single(p => p.Option == "--mode");
        Assert.Equal("unknown", mode.ChoiceSource);
        Assert.Empty(mode.Choices);
        Assert.Equal("20", mode.Value);
        var tari = metadata.Single(p => p.Option == "--tari");
        Assert.Equal("unknown", tari.ChoiceSource);
        Assert.Empty(tari.Ranges);
        Assert.Equal("12500", tari.Value);
    }

    [Fact]
    public async Task OrderedFiltersAndAntennaRfEditsPreserveOtherRowsAndPrepareWithoutStarting()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        await intent.GetAsync(reader, token);
        received.Clear();
        await intent.SetAsync(reader, ["--antennas", "1,2", "--antenna-rf", "clear"], token);
        await intent.SetAsync(reader, ["--antenna-rf", "set,1,1,20,1,1"], token);
        await intent.SetAsync(reader, ["--antenna-rf", "set,2,2,none,none,none"], token);
        await intent.SetAsync(reader, ["--antenna-rf", "set,1,2,keep,keep,keep"], token);
        await intent.SetAsync(reader, ["--state-aware", "on", "--filter",
            "add,1,32,E2,7,aware,SelectedFlag,AssertSelectedOrStateAAndDeassertSelectedOrStateB"], token);
        await intent.SetAsync(reader, ["--filter",
            "add,2,0,ABCD,13,aware,SelectedFlag,NoOperationAndAssertSelectedOrStateA"], token);
        await intent.SetAsync(reader, ["--filter", "move,2,1"], token);
        var current = await intent.GetAsync(reader, token);
        Assert.Equal((ushort)2, current.AntennaConfigurations[0].ReceiverSensitivityIndex);
        Assert.Equal((ushort)20, current.AntennaConfigurations[0].TransmitPowerIndex);
        Assert.Equal((ushort)1, current.AntennaConfigurations[0].HopTableId);
        Assert.Equal((ushort)2, current.AntennaConfigurations[1].AntennaId);
        Assert.Null(current.AntennaConfigurations[1].TransmitPowerIndex);
        Assert.Equal((ushort)13, current.Filters[0].BitLength);
        Assert.Equal((ushort)7, current.Filters[1].BitLength);
        Assert.Equal("ABCD", Convert.ToHexString(current.Filters[0].Mask.Span));
        await Assert.ThrowsAsync<SettingsValidationException>(() => intent.SetAsync(reader,
            ["--antenna-rf", "set,1,keep,none,keep,keep"], token));
        await Assert.ThrowsAsync<SettingsValidationException>(() => intent.SetAsync(reader,
            ["--state-aware", "off"], token));
        await Assert.ThrowsAsync<LlrpCli.Commands.CliUsageException>(() => intent.SetAsync(reader,
            ["--filter", "move,1,3"], token));
        Assert.Same(current, await intent.GetAsync(reader, token));
        Assert.Empty(received);

        var path = Path.GetTempFileName();
        try
        {
            var expected = InventoryIntentSnapshot.Capture(current, reader);
            await intent.SaveAsync(reader, path, token);
            intent.Reset();
            await intent.LoadAsync(reader, path, token);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(expected),
                System.Text.Json.JsonSerializer.Serialize(InventoryIntentSnapshot.Capture(await intent.GetAsync(reader, token), reader)));
        }
        finally { File.Delete(path); }

        await intent.PrepareAsync(reader, token);
        var observation = await reader.ObserveResourcesAsync(token);
        Assert.Equal(InventoryRuntimeState.Disabled, observation.ManagedRoSpecState);
        Assert.Contains(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.ENABLE_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        await intent.ClearAsync(reader, token);
    }

    [Fact]
    public async Task UtcStartRequiresExplicitOffsetAndReaderClockCapability()
    {
        var parsed = InventoryAdvancedParameters.Parse(
            ["--start-at-utc", "2030-01-01T08:00:00.123456+08:00", "--start-trigger", "periodic", "--start-period-ms", "500"])(new());
        Assert.Equal(DateTimeOffset.Parse("2030-01-01T00:00:00.123456Z", System.Globalization.CultureInfo.InvariantCulture),
            parsed.StartTrigger.StartAtUtc);
        Assert.Equal(TimeSpan.Zero, parsed.StartTrigger.StartAtUtc!.Value.Offset);
        Assert.Throws<LlrpCli.Commands.CliUsageException>(() =>
            InventoryAdvancedParameters.Parse(["--start-at-utc", "2030-01-01T00:00:00"]));
        Assert.Throws<LlrpCli.Commands.CliUsageException>(() =>
            InventoryAdvancedParameters.Parse(["--start-at-utc", "2030-01-01T00:00:00.0000001Z"]));
        Assert.Null(InventoryAdvancedParameters.Parse(["--start-at-utc", "none"])(parsed).StartTrigger.StartAtUtc);
        Assert.Null(InventoryAdvancedParameters.Parse(["--start-trigger", "none"])(parsed).StartTrigger.StartAtUtc);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
            Device = new VirtualDeviceOptions
            {
                Capabilities = VirtualDeviceOptions.CreateDefaultCapabilities() with { HasUtcClockCapability = false },
            },
        });
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        var before = await intent.GetAsync(reader, token);
        var failure = await Assert.ThrowsAsync<SettingsValidationException>(() => intent.SetAsync(reader,
            ["--start-trigger", "periodic", "--start-period-ms", "500", "--start-at-utc", "2030-01-01T00:00:00Z"], token));
        Assert.Contains(failure.Diagnostics, d => d.Code == "SET-INV-023");
        Assert.Same(before, await intent.GetAsync(reader, token));
        Assert.False(intent.HasPendingChanges);
    }

}
