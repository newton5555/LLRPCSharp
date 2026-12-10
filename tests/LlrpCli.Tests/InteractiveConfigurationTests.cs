using System.Collections.Concurrent;
using LlrpCli.Commands;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using LlrpDevice.Virtual;
using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Zebra;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class InteractiveConfigurationTests
{
    [Fact]
    public async Task PreviewConfirmationAndExternalDriftRespectWireBoundaries()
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
        var initial = (await reader.QueryConfigurationAsync(token)).Configuration;
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => ReaderConfigurationWorkflow.SetAsync(reader, ["keepalive", "5000", "--yes"], token));
        Assert.Empty(received);
        var preview = await ReaderConfigurationWorkflow.SetAsync(reader, ["keepalive", "5000"], token);
        Assert.Equal("preview", preview.Outcome);
        Assert.NotNull(preview.Confirmation);
        Assert.NotEmpty(preview.Changes);
        Assert.Contains(V101.GET_READER_CONFIG.MessageType, received);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);

        // Independent device configuration change between preview and confirmation.
        var external = initial with { HoldEventsAndReportsUponReconnect = !initial.HoldEventsAndReportsUponReconnect };
        await reader.ApplyConfigurationAsync(external, token);
        received.Clear();
        var stale = await ReaderConfigurationWorkflow.SetAsync(reader, ["keepalive", "5000", "--confirm", preview.Confirmation!], token);
        Assert.Equal("stale", stale.Outcome);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);

        var refreshed = await ReaderConfigurationWorkflow.SetAsync(reader, ["keepalive", "5000"], token);
        received.Clear();
        var confirmed = await ReaderConfigurationWorkflow.SetAsync(reader, ["keepalive", "5000", "--confirm", refreshed.Confirmation!], token);
        Assert.Equal("verified", confirmed.Outcome);
        Assert.NotNull(confirmed.Readback);
        var wire = received.ToArray();
        Assert.Equal(1, wire.Count(m => m == V101.SET_READER_CONFIG.MessageType));
        var write = Array.IndexOf(wire, V101.SET_READER_CONFIG.MessageType);
        Assert.Contains(V101.GET_READER_CONFIG.MessageType, wire[..write]);
        Assert.Contains(V101.GET_READER_CONFIG.MessageType, wire[(write + 1)..]);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, wire);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, wire);
        var actual = (await reader.QueryConfigurationAsync(token)).Configuration;
        Assert.Equal(5000u, actual.Keepalive.IntervalMs);
        Assert.Equal(external.HoldEventsAndReportsUponReconnect, actual.HoldEventsAndReportsUponReconnect);
        Assert.Equal(initial.Events, actual.Events);
        received.Clear();
        var noChange = await ReaderConfigurationWorkflow.SetAsync(reader, ["keepalive", "5000"], token);
        Assert.Equal("unchanged", noChange.Outcome);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
    }

    [Fact]
    public async Task GpoPreviewAndConfirmationWriteOnlyTargetAndVerify()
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
        var initial = (await reader.QueryConfigurationAsync(token)).Configuration;
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => GpioWorkflow.SetAsync(reader, ["0", "on"], token));
        Assert.Empty(received);
        var preview = await GpioWorkflow.SetAsync(reader, ["1", "on"], token);
        Assert.Equal("preview", preview.Outcome);
        Assert.False(preview.Before);
        Assert.NotNull(preview.Confirmation);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        var other = await GpioWorkflow.SetAsync(reader, ["2", "on"], token);
        Assert.Equal("preview", other.Outcome);
        Assert.Null(other.Before);
        var wrongTarget = await GpioWorkflow.SetAsync(reader, ["2", "on", "--confirm", preview.Confirmation!], token);
        Assert.Equal("stale", wrongTarget.Outcome);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        await reader.SetGpoAsync(1, true, token);
        received.Clear();
        var stale = await GpioWorkflow.SetAsync(reader, ["1", "on", "--confirm", preview.Confirmation!], token);
        Assert.Equal("stale", stale.Outcome);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        var refreshed = await GpioWorkflow.SetAsync(reader, ["1", "off"], token);
        received.Clear();
        var applied = await GpioWorkflow.SetAsync(reader, ["1", "off", "--confirm", refreshed.Confirmation!], token);
        Assert.Equal("verified", applied.Outcome);
        Assert.False(applied.Readback);
        var wire = received.ToArray();
        Assert.Equal(1, wire.Count(m => m == V101.SET_READER_CONFIG.MessageType));
        var index = Array.IndexOf(wire, V101.SET_READER_CONFIG.MessageType);
        Assert.Contains(V101.GET_READER_CONFIG.MessageType, wire[..index]);
        Assert.Contains(V101.GET_READER_CONFIG.MessageType, wire[(index+1)..]);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, wire);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, wire);
        var after = (await reader.QueryConfigurationAsync(token)).Configuration;
        Assert.Equal(initial.Keepalive, after.Keepalive);
        Assert.Equal(initial.Antennas.ToArray(), after.Antennas.ToArray());
        Assert.Equal(initial.Events, after.Events);
        Assert.Equal(initial.HoldEventsAndReportsUponReconnect, after.HoldEventsAndReportsUponReconnect);
        received.Clear();
        Assert.Equal("unchanged", (await GpioWorkflow.SetAsync(reader, ["1", "off"], token)).Outcome);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VendorConfigurationPreviewIsTypedAndScopedToActiveExtension(bool impinj)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = impinj
            ? VirtualLlrpDeviceHost.Create(new VirtualDeviceHostOptions { ProfileId = VirtualDeviceProfiles.ImpinjR420Id, Port = 0 })
            : new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
            {
                Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
                Device = new VirtualDeviceOptions
                {
                    Identity = VirtualDeviceOptions.CreateDefaultIdentity() with
                    { ManufacturerId = 161u, ModelId = 96008u, FirmwareVersion = "3.32.37.0" },
                },
            });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).UseImpinj().UseZebra().Build();
        await reader.ConnectAsync(token);
        var source = await ReaderConfigurationWorkflow.ReadAsync(reader, token);
        var vendor = impinj ? "impinj" : "zebra";
        var other = impinj ? "zebra" : "impinj";
        var view = ReaderConfigurationWorkflow.ProjectRead(reader, source);
        Assert.Contains(view.VendorParameters, p => p.Vendor == vendor);
        Assert.DoesNotContain(view.VendorParameters, p => p.Vendor == other);
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => ReaderConfigurationWorkflow.SetAsync(reader, [other, "unknown", "on"], token));
        Assert.Empty(received);
        if (impinj)
        {
            var facts = await ReaderConfigurationWorkflow.GetAsync(reader, ["impinj", "facts"], token);
            Assert.Equal(35, facts.GetProperty("temperatureCelsius").GetInt32());
            var preview = await ReaderConfigurationWorkflow.SetAsync(reader, ["impinj", "gpi-debounce", "1", "15"], token);
            Assert.Equal("preview", preview.Outcome);
            var candidate = preview.Candidate.GetProperty("settings").GetProperty("configuration");
            Assert.Equal(15u, candidate.GetProperty("extensions").GetProperty(ImpinjReaderConfiguration.ExtensionKey)
                .GetProperty("value").GetProperty("gpiDebounce")[0].GetProperty("debounceMilliseconds").GetUInt32());
            Assert.Equal(4, candidate.GetProperty("extensions").GetProperty(ImpinjReaderConfiguration.ExtensionKey)
                .GetProperty("value").GetProperty("gpiDebounce").GetArrayLength());
            Assert.DoesNotContain("impinj.facts", preview.Candidate.GetRawText());
            var access = await ReaderConfigurationWorkflow.SetAsync(reader, ["impinj", "access-spec", "keep", "3", "keep"], token);
            var accessValue = access.Candidate.GetProperty("settings").GetProperty("configuration").GetProperty("extensions")
                .GetProperty(ImpinjReaderConfiguration.ExtensionKey).GetProperty("value").GetProperty("accessSpec");
            Assert.Equal(1, accessValue.GetProperty("blockWriteWordCount").GetInt32());
            Assert.Equal(3, accessValue.GetProperty("opSpecRetryCount").GetInt32());
            Assert.Equal("FIFO", accessValue.GetProperty("orderingMode").GetString());
            await Assert.ThrowsAsync<CliUsageException>(() => ReaderConfigurationWorkflow.SetAsync(reader, ["impinj", "report-buffer", "99"], token));
        }
        else
        {
            var preview = await ReaderConfigurationWorkflow.SetAsync(reader, ["zebra", "persistence", "on", "off", "on"], token);
            Assert.Equal("preview", preview.Outcome);
            var candidate = preview.Candidate.GetProperty("settings").GetProperty("configuration").GetProperty("extensions")
                .GetProperty(ZebraReaderConfiguration.ExtensionKey).GetProperty("value");
            Assert.True(candidate.GetProperty("saveConfiguration").GetBoolean());
            Assert.False(candidate.GetProperty("saveTagData").GetBoolean());
            Assert.True(candidate.GetProperty("saveTagEventData").GetBoolean());
            await Assert.ThrowsAsync<CliUsageException>(() => ReaderConfigurationWorkflow.SetAsync(reader, ["zebra", "persistence", "on"], token));
            await Assert.ThrowsAsync<CliUsageException>(() => ReaderConfigurationWorkflow.SetAsync(reader, ["zebra", "transmit-delay", "256"], token));
        }
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        if (impinj)
        {
            var preview = await ReaderConfigurationWorkflow.SetAsync(reader, ["impinj", "gpi-debounce", "1", "15"], token);
            var result = await ReaderConfigurationWorkflow.SetAsync(reader, ["impinj", "gpi-debounce", "1", "15", "--confirm", preview.Confirmation!], token);
            Assert.Equal("verified", result.Outcome);
            Assert.Equal(1, received.Count(m => m == V101.SET_READER_CONFIG.MessageType));
            var actual = await ReaderConfigurationWorkflow.ReadAsync(reader, token);
            var config = Assert.IsType<ImpinjReaderConfiguration>(actual.Configuration.Extensions[ImpinjReaderConfiguration.ExtensionKey]);
            Assert.Equal(4, config.GpiDebounce.Count);
            Assert.Equal(15u, config.GpiDebounce.Single(p => p.GpiPortNumber == 1).DebounceMilliseconds);
            Assert.All(config.GpiDebounce.Where(p => p.GpiPortNumber != 1), p => Assert.Equal(0u, p.DebounceMilliseconds));
            Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LostWriteAcknowledgementIsNotRetried(bool gpio)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101,
                CloseConnectionAfterRequestMessageTypes = new HashSet<ushort> { V101.SET_READER_CONFIG.MessageType },
            },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        received.Clear();
        if (gpio)
        {
            var preview = await GpioWorkflow.SetAsync(reader, ["1", "on"], token);
            var result = await GpioWorkflow.SetAsync(reader, ["1", "on", "--confirm", preview.Confirmation!], token);
            Assert.Equal("write_unconfirmed", result.Outcome);
            Assert.False(result.Success);
            Assert.Null(result.Readback);
        }
        else
        {
            var preview = await ReaderConfigurationWorkflow.SetAsync(reader, ["keepalive", "5000"], token);
            var result = await ReaderConfigurationWorkflow.SetAsync(reader, ["keepalive", "5000", "--confirm", preview.Confirmation!], token);
            Assert.Equal("write_unconfirmed", result.Outcome);
            Assert.False(result.Success);
            Assert.Null(result.Readback);
        }
        Assert.Equal(1, received.Count(m => m == V101.SET_READER_CONFIG.MessageType));
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
    }

    [Fact]
    public async Task ReadbackClassificationNeverRetries()
    {
        int calls = 0;
        var mismatch = await WriteReadback.VerifyAsync<bool>(() => { calls++; return Task.FromResult<bool?>(false); }, v => v);
        Assert.Equal("readback_mismatch", mismatch.Outcome);
        Assert.False(mismatch.Value);
        Assert.Equal(1, calls);
        var missing = await WriteReadback.VerifyAsync<bool>(() => Task.FromResult<bool?>(null), v => v);
        Assert.Equal("readback_unavailable", missing.Outcome);
        calls = 0;
        var lost = await WriteReadback.VerifyAsync<bool>(() => { calls++; throw new IOException("injected readback failure"); }, v => v);
        Assert.Equal("readback_unavailable", lost.Outcome);
        Assert.Null(lost.Value);
        Assert.Equal(1, calls);
    }
    [Fact]
    public void ConfigurationMetadataDoesNotInventCapabilities()
    {
        var snapshot = new ReaderConfigurationSnapshot(new ReaderConfiguration
        {
            Gpos = [new GpoConfiguration { GpoPortNumber = 2, GpoData = false }],
        }, new ReaderPeripheralStatus([], [], DateTimeOffset.UtcNow));
        var meta = ConfigurationParameterMetadata.Capture(snapshot, null);
        Assert.Null(meta.MaxAntennas);
        Assert.Empty(meta.AntennaIds.Values);
        Assert.Equal("unknown", meta.TransmitPowerIndexes.Source);
        Assert.False(meta.HopTableIds.Complete);
        Assert.True(meta.TransmitterTupleRequired);
        Assert.Equal(new ushort[] { 2 }, meta.ReportedGpoPorts);
        Assert.Empty(meta.ReportedGpiPorts);
        Assert.Equal(10, meta.EventNames.Length);
    }
}
