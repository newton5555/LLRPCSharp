using System.Collections.Concurrent;
using LlrpDevice.Server;
using LlrpDevice.Virtual;
using LlrpDevice.Virtual.Hosting;
using LlrpDevice.Virtual.Impinj;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Registry;
using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpNet.Protocol.Enumerations.V1_0_1;
using LlrpNet.Protocol.Impinj.Messages.V1_0_1;
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;
using LlrpNet.Protocol.Impinj.Parameters.V1_0_1;
using LlrpNet.Protocol.Zebra.Parameters.V1_0_1;
using LlrpSdk.Extensions.Zebra;
using LlrpSdk.Extensions.Seuic;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace Interop.Tests;

public sealed class VendorExtensionInteropTests
{
    private static LlrpReader Reader(int port) => LlrpReader.CreateBuilder("127.0.0.1")
        .WithPort(port).WithConnectTimeout(TimeSpan.FromSeconds(2))
        .WithRequestTimeout(TimeSpan.FromSeconds(2)).UseImpinj().UseZebra().UseSeuic().Build();

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, "impinj")]
    [InlineData(LlrpProtocolVersion.Version101, "zebra")]
    [InlineData(LlrpProtocolVersion.Version101, "seuic")]
    [InlineData(LlrpProtocolVersion.Version101, "generic")]
    [InlineData(LlrpProtocolVersion.Version11, "impinj")]
    [InlineData(LlrpProtocolVersion.Version11, "zebra")]
    [InlineData(LlrpProtocolVersion.Version11, "seuic")]
    [InlineData(LlrpProtocolVersion.Version11, "generic")]
    [InlineData(LlrpProtocolVersion.Version20, "impinj")]
    [InlineData(LlrpProtocolVersion.Version20, "zebra")]
    [InlineData(LlrpProtocolVersion.Version20, "seuic")]
    [InlineData(LlrpProtocolVersion.Version20, "generic")]
    public async Task VendorIdentityAndVersion_ControlActivationAcrossReconnect(LlrpProtocolVersion version, string vendor)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        (uint manufacturer, uint model, string firmware, string profile) = vendor switch
        {
            "impinj" => (25882u, 2001002u, "6.4.1.240", "impinj.r420.llrp-1.0.1"),
            "zebra" => (161u, 96008u, "3.32.37.0", "zebra.fx9600.llrp-1.0.1"),
            "seuic" => (57690u, 40u, "1.0", "seuic.uf40.llrp-1.0.1"),
            _ => (12345u, 999u, "1.0", "llrp.generic"),
        };
        bool active = version == LlrpProtocolVersion.Version101 && vendor != "generic";
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = version,
                ProtocolModules = active && vendor == "impinj" ? [ImpinjVirtualDeviceProtocolModule.Instance] : [],
            },
            Device = new VirtualDeviceOptions
            {
                Identity = VirtualDeviceOptions.CreateDefaultIdentity() with
                { ManufacturerId = manufacturer, ModelId = model, FirmwareVersion = firmware },
            },
        });
        var requests = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { requests.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        await Check();
        await reader.ReconnectAsync(timeout.Token);
        await Check();
        Assert.Equal(active && vendor == "impinj" ? 2 : 0,
            requests.Count(type => type == IMPINJ_ENABLE_EXTENSIONS.MessageType));
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, requests);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, requests);
        await reader.DisconnectAsync(timeout.Token);
        Assert.Empty(reader.Extensions);
        Assert.Null(reader.Identity);

        async Task Check()
        {
            Assert.Equal(version, reader.NegotiatedVersion);
            Assert.Equal(manufacturer, reader.Identity!.ManufacturerId);
            Assert.Equal(active && vendor == "impinj", reader.Extensions.Get<ImpinjReaderExtension>() is not null);
            Assert.Equal(active && vendor == "zebra", reader.Extensions.Get<ZebraReaderExtension>() is not null);
            Assert.Equal(active && vendor == "seuic", reader.Extensions.Get<SeuicReaderExtension>() is not null);
            Assert.Equal(active ? 1 : 0, reader.Extensions.Count());
            var defaults = await reader.GetDefaultSettingsAsync(timeout.Token);
            Assert.Equal(active ? profile : "llrp.generic", defaults.ProfileId);
            Assert.NotNull(defaults.Settings.Inventory);
            var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
            Assert.Equal(version, plan.ProtocolVersion);
        }
    }

    [Fact]
    public async Task ExplicitReconnect_RemainsReadyAcrossSingleClientTcpHandoffs()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = LlrpProtocolVersion.Version20,
                MaximumClientConnections = 1,
                ConnectionLimitPolicy = LlrpDeviceConnectionLimitPolicy.RejectAdditional,
            },
            Device = new VirtualDeviceOptions
            {
                Identity = VirtualDeviceOptions.CreateDefaultIdentity() with
                { ManufacturerId = 161, ModelId = 96008, FirmwareVersion = "3.32.37.0" },
            },
        });
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        for (int attempt = 0; attempt < 100; attempt++)
        {
            await reader.ReconnectAsync(timeout.Token);
            Assert.Equal(ReaderConnectionState.Ready, reader.ConnectionState);
            Assert.Equal(LlrpProtocolVersion.Version20, reader.NegotiatedVersion);
        }

        var resources = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Empty(resources.RoSpecs);
        Assert.Empty(resources.AccessSpecs);
    }

    [Fact]
    public async Task ImpinjTypedEnableRejection_DoesNotPublishReady()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolModules = [new RejectEnableModule()] },
            Device = new VirtualDeviceOptions
            {
                Identity = VirtualDeviceOptions.CreateDefaultIdentity() with
                { ManufacturerId = 25882, ModelId = 2001002, FirmwareVersion = "6.4.1.240" },
            },
        });
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        var transitions = new ConcurrentQueue<ReaderConnectionState>();
        reader.ConnectionChanged += (_, e) => transitions.Enqueue(e.CurrentState);
        var failure = await Assert.ThrowsAsync<LlrpReaderOperationException>(() => reader.ConnectAsync(timeout.Token));
        Assert.Equal("IMPINJ_ENABLE_EXTENSIONS", failure.Operation);
        Assert.Equal((ushort)StatusCode.M_ParameterError, failure.StatusCode);
        Assert.Equal("Injected typed enable rejection", failure.ErrorDescription);
        Assert.Equal(ReaderConnectionState.Faulted, reader.ConnectionState);
        Assert.False(reader.IsConnected);
        Assert.Null(reader.Identity);
        Assert.Null(reader.Capabilities);
        Assert.Empty(reader.Extensions);
        Assert.DoesNotContain(ReaderConnectionState.Ready, transitions);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, true)]
    [InlineData(LlrpProtocolVersion.Version101, false)]
    [InlineData(LlrpProtocolVersion.Version11, false)]
    [InlineData(LlrpProtocolVersion.Version20, false)]
    public async Task InactiveVendorIntent_IsRejectedBeforeDeviceMutation(LlrpProtocolVersion version, bool zebra)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = version },
            Device = new VirtualDeviceOptions
            {
                Identity = VirtualDeviceOptions.CreateDefaultIdentity() with
                { ManufacturerId = zebra ? 161u : 12345u, ModelId = 96008u },
            },
        });
        var requests = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { requests.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var configuration = new ReaderConfiguration
        {
            Extensions = new Dictionary<string, object?>
            {
                [ImpinjReaderConfiguration.ExtensionKey] = new ImpinjReaderConfiguration(),
            },
        };
        var inventory = InventorySettings.Create(b => b.Impinj(i => i.IncludeSerializedTid()));
        Assert.False((await reader.ValidateConfigurationAsync(configuration, timeout.Token)).IsValid);
        Assert.False((await reader.ValidateInventoryAsync(inventory, timeout.Token)).IsValid);
        await Assert.ThrowsAsync<SettingsValidationException>(() => reader.ApplyConfigurationAsync(configuration, timeout.Token));
        await Assert.ThrowsAsync<SettingsValidationException>(() => reader.CompileInventoryPlanAsync(inventory, timeout.Token));
        await Assert.ThrowsAsync<SettingsValidationException>(() => reader.StartInventoryAsync(inventory, timeout.Token));
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, requests);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, requests);
        Assert.True(reader.IsConnected);
    }

    [Theory]
    [InlineData("impinj")]
    [InlineData("zebra")]
    [InlineData("generic")]
    public async Task MixedVendorReports_OnlyActiveExtensionProjectsAndDuplicateDoesNotFault(string vendor)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        uint manufacturer = vendor == "impinj" ? 25882u : vendor == "zebra" ? 161u : 12345u;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolModules = [new MixedReportModule()] },
            Device = new VirtualDeviceOptions
            {
                Identity = VirtualDeviceOptions.CreateDefaultIdentity() with
                { ManufacturerId = manufacturer, ModelId = vendor == "impinj" ? 2001002u : 96008u },
            },
        });
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        await using var reports = reader.ReadTagReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        // Fixture-only message: no actual save or physical device mutation occurs.
        await reader.Protocol.TransactAsync<IMPINJ_SAVE_SETTINGS_RESPONSE>(
            new IMPINJ_SAVE_SETTINGS(reader.Protocol.NextMessageId(), false, []), cancellationToken: timeout.Token);
        for (int i = 0; i < 3; i++)
        {
            Assert.True(await reports.MoveNextAsync());
            var report = reports.Current;
            Assert.Equal("E28011910000000000000001", report.EpcHex);
            if (i == 1)
            {
                Assert.Empty(report.Extensions);
            }
            else if (vendor == "impinj")
            {
                Assert.Equal("E2001234", report.GetSerializedTidHex());
                Assert.Equal((short)-4234, report.Extensions["impinj.peakRssi"]);
                Assert.Equal((ushort)789, report.Extensions["impinj.rfPhaseAngle"]);
                Assert.Null(report.GetPhase());
            }
            else if (vendor == "zebra")
            {
                Assert.Equal((short)-123, report.GetPhase());
                Assert.Equal(new ZebraGpsCoordinates(100, 200, 300), report.GetGps());
                Assert.Equal(new ZebraExtendedPc(0xE201, 1), report.GetExtendedPc());
                Assert.Null(report.GetSerializedTidHex());
            }
            else { Assert.Empty(report.Extensions); }
        }
        Assert.True(reader.IsConnected);
        await reader.ObserveResourcesAsync(timeout.Token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VendorConfiguration_VirtualWireWriteAndReadback(bool impinj)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolModules = [new MixedReportModule()] },
            Device = new VirtualDeviceOptions
            {
                Identity = VirtualDeviceOptions.CreateDefaultIdentity() with
                { ManufacturerId = impinj ? 25882u : 161u, ModelId = impinj ? 2001002u : 96008u },
            },
        });
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var config = (await reader.QueryConfigurationAsync(timeout.Token)).Configuration;
        var extensions = impinj
            ? new Dictionary<string, object?> { [ImpinjReaderConfiguration.ExtensionKey] = new ImpinjReaderConfiguration { GpiDebounce = [new ImpinjGpiDebounceSetting(1, 250)] } }
            : new Dictionary<string, object?> { [ZebraReaderConfiguration.ExtensionKey] = new ZebraReaderConfiguration { RadioPowerState = true, RadioTransmitDelay = 5, AutonomousModeState = false } };
        await reader.ApplyConfigurationAsync(config with { Extensions = extensions }, timeout.Token);
        var actual = await reader.QueryConfigurationAsync(timeout.Token);
        if (impinj)
        {
            var value = Assert.IsType<ImpinjReaderConfiguration>(actual.Configuration.Extensions[ImpinjReaderConfiguration.ExtensionKey]);
            Assert.Equal(new ImpinjGpiDebounceSetting(1, 250), Assert.Single(value.GpiDebounce));
            Assert.False(actual.Configuration.Extensions.ContainsKey(ZebraReaderConfiguration.ExtensionKey));
        }
        else
        {
            var value = Assert.IsType<ZebraReaderConfiguration>(actual.Configuration.Extensions[ZebraReaderConfiguration.ExtensionKey]);
            Assert.True(value.RadioPowerState);
            Assert.Equal((byte)5, value.RadioTransmitDelay);
            Assert.False(value.AutonomousModeState);
            Assert.False(actual.Configuration.Extensions.ContainsKey(ImpinjReaderConfiguration.ExtensionKey));
        }
    }

    private sealed class MixedReportModule : ILlrpDeviceProtocolModule
    {
        public string Id => "test-mixed-vendor-reports";
        public IReadOnlySet<LlrpProtocolVersion> SupportedVersions { get; } = new HashSet<LlrpProtocolVersion> { LlrpProtocolVersion.Version101 };
        public void RegisterCodecs(LlrpCodecRegistry registry)
        {
            ImpinjVirtualDeviceProtocolModule.Instance.RegisterCodecs(registry);
            ZebraProtocolModule.Instance.Register(registry);
        }
        public void RegisterHandlers(LlrpDeviceHandlerRegistry registry) => registry.Add(new MixedReportHandler());
    }

    private sealed class MixedReportHandler : ILlrpDeviceMessageHandler
    {
        public string Name => "test-mixed-vendor-reports";
        public bool CanHandle(LlrpProtocolVersion version, ILlrpMessage message) =>
            version == LlrpProtocolVersion.Version101 && message is IMPINJ_ENABLE_EXTENSIONS or IMPINJ_SAVE_SETTINGS;
        public ValueTask<LlrpDeviceDispatchResult> HandleAsync(LlrpDeviceRequestContext context, ILlrpMessage message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = new LLRPStatus(StatusCode.M_Success, "", null, null);
            if (message is IMPINJ_ENABLE_EXTENSIONS)
            {
                return ValueTask.FromResult(LlrpDeviceDispatchResult.FromResponse(
                    new IMPINJ_ENABLE_EXTENSIONS_RESPONSE(message.MessageId, status, [])));
            }
            LlrpNet.Protocol.Parameters.ILlrpParameter[] fields = [
                new ImpinjSerializedTID([0xE200, 0x1234], null, []),
                new ImpinjPeakRSSI(-4234, []), new ImpinjRFPhaseAngle(789, []),
                new MotoTagPhase(-123), new MotoTagGPS(100, 200, 300), new MotoC1G2ExtendedPC(0xE201, 1),
            ];
            var tag = new TagReportData(new EPC_96(Convert.FromHexString("E28011910000000000000001")),
                ROSpecID: null, SpecIndex: null, InventoryParameterSpecID: null, AntennaID: null,
                PeakRSSI: null, ChannelIndex: null, FirstSeenTimestampUTC: null, FirstSeenTimestampUptime: null,
                LastSeenTimestampUTC: null, LastSeenTimestampUptime: null, TagSeenCount: null,
                AirProtocolTagDataItems: [], AccessSpecID: null, AccessCommandOpSpecResultItems: [], CustomItems: fields);
            var duplicate = tag with { CustomItems = [..fields, new ImpinjPeakRSSI(-1, []), new MotoTagPhase(1)] };
            return ValueTask.FromResult(LlrpDeviceDispatchResult.WithMessages(
                new IMPINJ_SAVE_SETTINGS_RESPONSE(message.MessageId, status, []),
                new V101.RO_ACCESS_REPORT(0, [tag, duplicate, tag], [], [])));
        }
    }

    private sealed class RejectEnableModule : ILlrpDeviceProtocolModule
    {
        public string Id => "test-reject-impinj-enable";
        public IReadOnlySet<LlrpProtocolVersion> SupportedVersions { get; } = new HashSet<LlrpProtocolVersion> { LlrpProtocolVersion.Version101 };
        public void RegisterCodecs(LlrpCodecRegistry registry) => ImpinjVirtualDeviceProtocolModule.Instance.RegisterCodecs(registry);
        public void RegisterHandlers(LlrpDeviceHandlerRegistry registry) => registry.Add(new RejectEnableHandler());
    }

    private sealed class RejectEnableHandler : ILlrpDeviceMessageHandler
    {
        public string Name => "test-reject-impinj-enable";
        public bool CanHandle(LlrpProtocolVersion version, ILlrpMessage message) =>
            version == LlrpProtocolVersion.Version101 && message is IMPINJ_ENABLE_EXTENSIONS;
        public ValueTask<LlrpDeviceDispatchResult> HandleAsync(LlrpDeviceRequestContext context, ILlrpMessage message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(LlrpDeviceDispatchResult.FromResponse(
                new IMPINJ_ENABLE_EXTENSIONS_RESPONSE(message.MessageId,
                    new LLRPStatus(StatusCode.M_ParameterError, "Injected typed enable rejection", null, null), [])));
        }
    }
}
