using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Enumerations.V1_0_1;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Messages.V1_0_1;
using LlrpNet.Protocol.Parameters;
using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpNet.Protocol.Registry;
using LlrpNet.Protocol.Registry.V1_0_1;
using LlrpSdk.Extensions.Seuic;
using LlrpSdk.Tests.Support;
using Xunit;
using V11Parameters = LlrpNet.Protocol.Parameters.V1_1;

namespace LlrpSdk.Tests;

public sealed class LlrpReaderConfigurationTests
{
    [Fact]
    public void InventorySettingsNormalizer_expands_all_antennas_and_projects_common_rf_values()
    {
        InventorySettings normalized = InventorySettingsNormalizer.ExpandAllAntennas(
            new InventorySettings
            {
                AntennaIds = [0],
                AntennaConfigurations =
                [
                    new InventoryAntennaConfiguration
                    {
                        AntennaId = 0,
                        ReceiverSensitivityIndex = 0,
                        TransmitPowerIndex = 192,
                        HopTableId = 1,
                        ChannelIndex = 1,
                    },
                ],
            },
            maxAntennas: 8);

        Assert.Equal(new ushort[] { 1, 2, 3, 4, 5, 6, 7, 8 }, normalized.AntennaIds);
        Assert.Equal(8, normalized.AntennaConfigurations.Count);
        Assert.All(normalized.AntennaConfigurations, configuration =>
        {
            Assert.InRange(configuration.AntennaId, (ushort)1, (ushort)8);
            Assert.Equal((ushort)0, configuration.ReceiverSensitivityIndex);
            Assert.Equal((ushort)192, configuration.TransmitPowerIndex);
            Assert.Equal((ushort)1, configuration.HopTableId);
            Assert.Equal((ushort)1, configuration.ChannelIndex);
        });
    }

    [Fact]
    public void InventorySettingsNormalizer_projects_common_rf_values_for_explicit_antennas()
    {
        InventorySettings normalized = InventorySettingsNormalizer.ExpandAllAntennas(
            new InventorySettings
            {
                AntennaIds = [1, 2],
                AntennaConfigurations =
                [
                    new InventoryAntennaConfiguration
                    {
                        AntennaId = 0,
                        TransmitPowerIndex = 20,
                        HopTableId = 1,
                        ChannelIndex = 1,
                    },
                ],
            },
            maxAntennas: 8);

        Assert.Equal(new ushort[] { 1, 2 }, normalized.AntennaIds);
        Assert.Equal(new ushort[] { 1, 2 }, normalized.AntennaConfigurations.Select(static configuration => configuration.AntennaId));
        Assert.All(normalized.AntennaConfigurations, configuration => Assert.Equal((ushort)20, configuration.TransmitPowerIndex));
    }

    [Fact]
    public async Task Managed_inventory_compiler_expands_all_antennas_using_connected_reader_capabilities()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);

        await reader.ConnectAsync(timeout.Token);

        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings { AntennaIds = [0] }, timeout.Token);
        ROSpec roSpec = Assert.IsType<ROSpec>(plan.RoSpec);
        var aiSpec = Assert.IsType<AISpec>(Assert.Single(roSpec.SpecParameterItems));

        Assert.Equal(new ushort[] { 1, 2, 3, 4 }, aiSpec.AntennaIDs);
    }

    [Fact]
    public void SettingsBuilders_CreateAndEditCanonicalRecords()
    {
        ReaderSettings created = ReaderSettings.Create(settings => settings
            .Inventory(inventory => inventory
                .Antennas(1, 2)
                .Session(2)
                .Population(64)
                .ReportEveryTag()
                .WithTid(words: 6)));

        Assert.Equal(new ushort[] { 1, 2 }, created.Inventory!.AntennaIds);
        Assert.Equal((byte)2, created.Inventory.Session);
        Assert.Equal((ushort)64, created.Inventory.TagPopulationEstimate);
        Assert.True(created.Inventory.AttachedData.Enabled);
        Assert.Equal((ushort)TagMemoryBank.Tid, created.Inventory.AttachedData.MemoryBank);

        ReaderSettings edited = created.Edit(settings => settings.Inventory(inventory => inventory.BatchAfterStop()));

        Assert.NotSame(created, edited);
        Assert.Equal(created.Configuration, edited.Configuration);
        Assert.Equal(created.Inventory.AntennaIds, edited.Inventory!.AntennaIds);
        Assert.Equal((ushort)0, edited.Inventory.ReportEveryNTags);
        Assert.Equal(InventoryReportTrigger.UponNTagsOrEndOfRoSpec, edited.Inventory.Report.Trigger);
    }

    [Fact]
    public async Task ValidateSettings_ReturnsStructuredDiagnosticsWithoutWritingReaderState()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        bool settingsWriteSent = false;
        transport.OnSendAsync = (frame, _) =>
        {
            ushort messageType = LlrpMessageHeader.Decode(frame.Span).MessageType;
            settingsWriteSent |= messageType == SET_READER_CONFIG.MessageType ||
                messageType == DELETE_ROSPEC.MessageType ||
                messageType == DELETE_ACCESSSPEC.MessageType;
            return ValueTask.CompletedTask;
        };

        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new ReaderSettings
        {
            Configuration = new ReaderConfiguration
            {
                Keepalive = new KeepaliveConfiguration { TriggerType = KeepaliveTriggerType.Periodic },
                Antennas = [new AntennaConfigurationSettings { AntennaId = 0 }],
            },
            Inventory = new InventorySettings
            {
                AntennaIds = [0, 1],
                Session = 4,
                TagPopulationEstimate = 0,
            },
        };

        SettingsValidationResult result = await reader.ValidateSettingsAsync(settings, timeout.Token);

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, static item => item.Path == "configuration.keepalive.intervalMs");
        Assert.Contains(result.Diagnostics, static item => item.Path == "configuration.antennas");
        Assert.Contains(result.Diagnostics, static item => item.Path == "inventory.antennaIds");
        Assert.Contains(result.Diagnostics, static item => item.Path == "inventory.session");
        Assert.Contains(result.Diagnostics, static item => item.Path == "inventory.tagPopulationEstimate");
        Assert.False(settingsWriteSent);
    }

    [Fact]
    public async Task IndependentValidation_MatchesCombinedDiagnosticsWithoutWireOrIntentChanges()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var configuration = new ReaderConfiguration
        {
            Keepalive = new KeepaliveConfiguration { TriggerType = KeepaliveTriggerType.Periodic },
        };
        var inventory = new InventorySettings { Session = 4, TagPopulationEstimate = 0 };
        int before = transport.SentFrames.Count;
        var desired = reader.DesiredSettings;
        var applied = reader.AppliedInventory;
        var observation = reader.ResourceObservation;
        var configResult = await reader.ValidateConfigurationAsync(configuration, timeout.Token);
        var inventoryResult = await reader.ValidateInventoryAsync(inventory, timeout.Token);
        var combined = await reader.ValidateSettingsAsync(new ReaderSettings
        {
            Configuration = configuration,
            Inventory = inventory,
        }, timeout.Token);
        Assert.False(configResult.IsValid);
        Assert.False(inventoryResult.IsValid);
        Assert.All(configResult.Diagnostics, d => Assert.StartsWith("configuration", d.Path));
        Assert.All(inventoryResult.Diagnostics, d => Assert.StartsWith("inventory", d.Path));
        Assert.Equal(configResult.Diagnostics.Concat(inventoryResult.Diagnostics), combined.Diagnostics);
        Assert.True((await reader.ValidateInventoryAsync(new InventorySettings(), timeout.Token)).IsValid);
        Assert.True((await reader.ValidateConfigurationAsync(new ReaderConfiguration(), timeout.Token)).IsValid);
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.Same(desired, reader.DesiredSettings);
        Assert.Same(applied, reader.AppliedInventory);
        Assert.Same(observation, reader.ResourceObservation);
    }

    [Fact]
    public async Task ApplySettings_ValidatesBeforeMutatingReaderResources()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        bool mutationSent = false;
        transport.OnSendAsync = (frame, _) =>
        {
            ushort messageType = LlrpMessageHeader.Decode(frame.Span).MessageType;
            mutationSent |= messageType == SET_READER_CONFIG.MessageType ||
                messageType == DELETE_ROSPEC.MessageType ||
                messageType == DELETE_ACCESSSPEC.MessageType;
            return ValueTask.CompletedTask;
        };

        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new ReaderSettings
        {
            Inventory = new InventorySettings
            {
                Session = 4,
            },
        };

        SettingsValidationException error = await Assert.ThrowsAsync<SettingsValidationException>(
            () => reader.ApplySettingsAsync(settings, timeout.Token));

        Assert.Contains(error.Diagnostics, static item => item.Code == "SET-INV-005");
        Assert.False(mutationSent);
    }

    [Fact]
    public async Task ApplySettings_PreserveForeignCapacityFailsBeforeAnyMutation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        bool mutationSent = false;
        var transport = new ScriptedLlrpTransport
        {
            CapabilityResponseFactory = messageId => LlrpTestFrames.CapabilitiesResponseWithResourceLimits(
                messageId,
                new LLRPCapabilities(
                    CanDoRFSurvey: false,
                    CanReportBufferFillWarning: false,
                    SupportsClientRequestOpSpec: false,
                    CanDoTagInventoryStateAwareSingulation: false,
                    SupportsEventAndReportHolding: false,
                    MaxNumPriorityLevelsSupported: 1,
                    ClientRequestOpSpecTimeout: 0,
                    MaxNumROSpecs: 1,
                    MaxNumSpecsPerROSpec: 8,
                    MaxNumInventoryParameterSpecsPerAISpec: 8,
                    MaxNumAccessSpecs: 8,
                    MaxNumOpSpecsPerAccessSpec: 8),
                maxNumSelectFiltersPerQuery: 8),
        };
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            switch (header.MessageType)
            {
                case GET_ROSPECS.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.GetRoSpecsResponseFrame(
                        header.MessageId,
                        roSpecs: [CreateForeignRoSpec(77)]));
                    break;
                case GET_ACCESSSPECS.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.GetAccessSpecsResponseFrame(header.MessageId));
                    break;
                case SET_READER_CONFIG.MessageType:
                case DELETE_ROSPEC.MessageType:
                case DELETE_ACCESSSPEC.MessageType:
                case ADD_ROSPEC.MessageType:
                case ADD_ACCESSSPEC.MessageType:
                    mutationSent = true;
                    break;
            }

            return ValueTask.CompletedTask;
        };

        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        LlrpResourceCapacityException exception = await Assert.ThrowsAsync<LlrpResourceCapacityException>(
            () => reader.ApplySettingsAsync(new ReaderSettings { Inventory = new InventorySettings() }, timeout.Token));

        Assert.Equal("ROSpec", exception.ResourceType);
        Assert.Equal((uint)1, exception.Limit);
        Assert.Equal((uint)1, exception.Current);
        Assert.Equal((uint)2, exception.Required);
        Assert.Equal(ResourceTakeoverPolicy.PreserveForeign, exception.TakeoverPolicy);
        Assert.False(mutationSent);
        Assert.NotNull(reader.DesiredSettings?.Inventory);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
        Assert.Null(reader.AppliedInventory);
    }

    [Fact]
    public async Task ApplySettings_PreserveForeign_DoesNotCleanUpAbsentResources()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport
        {
            CapabilityResponseFactory = messageId => LlrpTestFrames.CapabilitiesResponseWithResourceLimits(
                messageId,
                new LLRPCapabilities(
                    CanDoRFSurvey: false,
                    CanReportBufferFillWarning: false,
                    SupportsClientRequestOpSpec: false,
                    CanDoTagInventoryStateAwareSingulation: false,
                    SupportsEventAndReportHolding: false,
                    MaxNumPriorityLevelsSupported: 1,
                    ClientRequestOpSpecTimeout: 0,
                    MaxNumROSpecs: 2,
                    MaxNumSpecsPerROSpec: 8,
                    MaxNumInventoryParameterSpecsPerAISpec: 8,
                    MaxNumAccessSpecs: 2,
                    MaxNumOpSpecsPerAccessSpec: 8),
                maxNumSelectFiltersPerQuery: 8),
        };
        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        var registry = new LlrpCodecRegistry();
        Llrp101StandardModule.Register(registry);
        var requests = new List<ILlrpMessage>();
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            ILlrpMessage request = registry.DecodeMessage(frame.Span);
            requests.Add(request);
            LLRPStatus success = new(StatusCode.M_Success, string.Empty, null, null);
            switch (header.MessageType)
            {
                case GET_ROSPECS.MessageType:
                    // The foreign ROSpec must remain untouched by PreserveForeign cleanup.
                    transport.EnqueueFrame(LlrpTestFrames.GetRoSpecsResponseFrame(
                        header.MessageId,
                        roSpecs: [CreateForeignRoSpec(77)]));
                    break;
                case GET_ACCESSSPECS.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.GetAccessSpecsResponseFrame(header.MessageId));
                    break;
                case STOP_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        STOP_ROSPEC_RESPONSE.MessageType,
                        header.MessageId,
                        new LLRPStatus(StatusCode.M_FieldError, "Spec is not active", null, null)));
                    break;
                case DISABLE_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        DISABLE_ROSPEC_RESPONSE.MessageType,
                        header.MessageId,
                        success));
                    break;
                case DELETE_ACCESSSPEC.MessageType:
                    transport.EnqueueFrame(registry.EncodeMessage(
                        LlrpProtocolVersion.Version101,
                        new DELETE_ACCESSSPEC_RESPONSE(
                            header.MessageId,
                            new LLRPStatus(StatusCode.M_FieldError, "DeleteAccessSpec: AccessSpecId:14151 not found", null, null))));
                    break;
                case DELETE_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        DELETE_ROSPEC_RESPONSE.MessageType,
                        header.MessageId,
                        new LLRPStatus(StatusCode.M_FieldError, "DeleteRoSpec: ROSpecId:14150 not found", null, null)));
                    break;
                case SET_READER_CONFIG.MessageType:
                    transport.EnqueueFrame(registry.EncodeMessage(
                        LlrpProtocolVersion.Version101,
                        new SET_READER_CONFIG_RESPONSE(header.MessageId, success)));
                    break;
                case ADD_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        ADD_ROSPEC_RESPONSE.MessageType,
                        header.MessageId,
                        success));
                    break;
            }

            return ValueTask.CompletedTask;
        };

        await reader.ApplySettingsAsync(
            new ReaderSettings { Inventory = new InventorySettings { AntennaIds = [1] } },
            ResourceTakeoverPolicy.PreserveForeign,
            timeout.Token);

        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        ILlrpMessage[] mutations = requests
            .Where(static request => request is
                STOP_ROSPEC or
                DISABLE_ROSPEC or
                DELETE_ACCESSSPEC or
                DELETE_ROSPEC or
                SET_READER_CONFIG or
                ADD_ROSPEC)
            .ToArray();
        Assert.Collection(
            mutations,
            request => Assert.IsType<SET_READER_CONFIG>(request),
            request => Assert.Equal(LlrpReader.ManagedInventoryRoSpecId, Assert.IsType<ADD_ROSPEC>(request).ROSpec.ROSpecID));

        Assert.DoesNotContain(
            mutations,
            static request => request is DELETE_ROSPEC delete && delete.ROSpecID == 77);
    }

    [Fact]
    public async Task ApplySettings_PreserveForeign_DoesNotIgnoreUnrelatedStopFieldError()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport
        {
            CapabilityResponseFactory = messageId => LlrpTestFrames.CapabilitiesResponseWithResourceLimits(
                messageId,
                new LLRPCapabilities(
                    CanDoRFSurvey: false,
                    CanReportBufferFillWarning: false,
                    SupportsClientRequestOpSpec: false,
                    CanDoTagInventoryStateAwareSingulation: false,
                    SupportsEventAndReportHolding: false,
                    MaxNumPriorityLevelsSupported: 1,
                    ClientRequestOpSpecTimeout: 0,
                    MaxNumROSpecs: 1,
                    MaxNumSpecsPerROSpec: 8,
                    MaxNumInventoryParameterSpecsPerAISpec: 8,
                    MaxNumAccessSpecs: 1,
                    MaxNumOpSpecsPerAccessSpec: 8),
                maxNumSelectFiltersPerQuery: 8),
        };
        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        ROSpec? deployed = null;
        var registry = new LlrpCodecRegistry();
        Llrp101StandardModule.Register(registry);
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            switch (header.MessageType)
            {
                case GET_ROSPECS.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.GetRoSpecsResponseFrame(header.MessageId, roSpecs: deployed is null ? [] : [deployed]));
                    break;
                case GET_ACCESSSPECS.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.GetAccessSpecsResponseFrame(header.MessageId));
                    break;
                case SET_READER_CONFIG.MessageType:
                    transport.EnqueueFrame(registry.EncodeMessage(LlrpProtocolVersion.Version101,
                        new SET_READER_CONFIG_RESPONSE(header.MessageId, new LLRPStatus(StatusCode.M_Success, string.Empty, null, null))));
                    break;
                case ADD_ROSPEC.MessageType:
                    deployed = Assert.IsType<ADD_ROSPEC>(registry.DecodeMessage(frame.Span)).ROSpec;
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(ADD_ROSPEC_RESPONSE.MessageType, header.MessageId));
                    break;
                case STOP_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        STOP_ROSPEC_RESPONSE.MessageType,
                        header.MessageId,
                        new LLRPStatus(StatusCode.M_FieldError, "Invalid antenna configuration", null, null)));
                    break;
            }

            return ValueTask.CompletedTask;
        };

        await reader.ApplySettingsAsync(new ReaderSettings { Inventory = new InventorySettings { AntennaIds = [1] } }, timeout.Token);
        Assert.NotNull(reader.AppliedInventory);
        // Model an external start of the still-matching confirmed definition.
        // State-aware replacement should only send STOP for a running ROSpec.
        deployed = deployed! with { CurrentState = ROSpecState.Active };
        int beforeReplacement = transport.SentFrames.Count;
        LlrpReaderOperationException exception = await Assert.ThrowsAsync<LlrpReaderOperationException>(
            () => reader.ApplySettingsAsync(
                new ReaderSettings { Inventory = new InventorySettings { AntennaIds = [1] } },
                ResourceTakeoverPolicy.PreserveForeign,
                timeout.Token));

        Assert.Equal("STOP_ROSPEC", exception.Operation);
        Assert.Equal((ushort)101, exception.StatusCode);
        Assert.Contains("Invalid antenna", exception.ErrorDescription, StringComparison.Ordinal);
        Assert.DoesNotContain(
            transport.SentFrames.Skip(beforeReplacement),
            static frame => LlrpMessageHeader.Decode(frame).MessageType == ADD_ROSPEC.MessageType);
    }

    private static ROSpec CreateForeignRoSpec(uint id) => new(
        id,
        Priority: 1,
        ROSpecState.Disabled,
        new ROBoundarySpec(
            new ROSpecStartTrigger(ROSpecStartTriggerType.Immediate, null, null),
            new ROSpecStopTrigger(ROSpecStopTriggerType.Null, 0, null)),
        [new RFSurveySpec(
            AntennaID: 1,
            StartFrequency: 0,
            EndFrequency: 0,
            new RFSurveySpecStopTrigger(RFSurveySpecStopTriggerType.Null, 0, 0),
            [])],
        ROReportSpec: null);

    [Fact]
    public void ReaderIdentity_TrimsProtocolStringPadding()
    {
        var identity = new ReaderIdentity(1, 2, "1.0.0\0\0");

        Assert.Equal("1.0.0", identity.FirmwareVersion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueryConfiguration_SeparatesPeripheralStatusFromWritableConfiguration(bool combined)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();

        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        // Enqueue response for GET_READER_CONFIG
        transport.OnSendAsync = (frame, ct) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            var registry = new LlrpCodecRegistry();
            Llrp101StandardModule.Register(registry);
            if (header.MessageType == GET_READER_CONFIG.MessageType)
            {
                var keepaliveSpec = new KeepaliveSpec(global::LlrpNet.Protocol.Enumerations.V1_0_1.KeepaliveTriggerType.Periodic, 10000);
                var antennaProps = new List<AntennaProperties>
                {
                    new(AntennaConnected: true, AntennaID: 1, AntennaGain: 15),
                    new(AntennaConnected: false, AntennaID: 2, AntennaGain: 25),
                };
                var antennaConfigs = new List<AntennaConfiguration>
                {
                    new(
                        AntennaID: 1,
                        new RFReceiver(80),
                        new RFTransmitter(HopTableID: 7, ChannelIndex: 2, TransmitPower: 60),
                        []
                    )
                };
                var gpoStates = new List<GPOWriteData>
                {
                    new(GPOPortNumber: 2, GPOData: true)
                };
                var gpiStates = new List<GPIPortCurrentState>
                {
                    new(GPIPortNum: 3, Config: true, GPIPortState.High)
                };

                var eventStates = new List<EventNotificationState>
                {
                    new(NotificationEventType.GPI_Event, true),
                    new(NotificationEventType.ROSpec_Event, false)
                };
                var eventSpec = new ReaderEventNotificationSpec(eventStates);

                var response = new GET_READER_CONFIG_RESPONSE(
                    header.MessageId,
                    new LLRPStatus(StatusCode.M_Success, string.Empty, null, null),
                    Identification: null,
                    AntennaPropertiesItems: antennaProps,
                    AntennaConfigurationItems: antennaConfigs,
                    ReaderEventNotificationSpec: eventSpec,
                    ROReportSpec: null,
                    AccessReportSpec: null,
                    LLRPConfigurationStateValue: null,
                    KeepaliveSpec: keepaliveSpec,
                    GPIPortCurrentStateItems: gpiStates,
                    GPOWriteDataItems: gpoStates,
                    EventsAndReports: null,
                    CustomItems: []
                );

                byte[] encoded = registry.EncodeMessage(LlrpProtocolVersion.Version101, response);
                transport.EnqueueFrame(encoded);
            }
            else if (header.MessageType == GET_ROSPECS.MessageType)
            {
                transport.EnqueueFrame(registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new GET_ROSPECS_RESPONSE(header.MessageId, new LLRPStatus(StatusCode.M_Success, string.Empty, null, null), [])));
            }
            else if (header.MessageType == GET_ACCESSSPECS.MessageType)
            {
                transport.EnqueueFrame(registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new GET_ACCESSSPECS_RESPONSE(header.MessageId, new LLRPStatus(StatusCode.M_Success, string.Empty, null, null), [])));
            }
            return ValueTask.CompletedTask;
        };

        ReaderConfiguration config;
        ReaderPeripheralStatus status;
        int before = transport.SentFrames.Count;
        if (combined)
        {
            var snapshot = await reader.QuerySettingsAsync(timeout.Token);
            config = snapshot.Settings.Configuration;
            status = snapshot.Status;
        }
        else
        {
            var snapshot = await reader.QueryConfigurationAsync(timeout.Token);
            config = snapshot.Configuration;
            status = snapshot.Status;
        }
        Assert.Equal(combined ? 3 : 1, transport.SentFrames.Count - before);

        Assert.NotNull(config);
        Assert.Equal(KeepaliveTriggerType.Periodic, config.Keepalive.TriggerType);
        Assert.Equal(10000U, config.Keepalive.IntervalMs);

        Assert.Single(config.Antennas);
        var ant = config.Antennas[0];
        Assert.Equal((ushort)1, ant.AntennaId);
        Assert.Collection(status.Antennas,
            first =>
            {
                Assert.Equal((ushort)1, first.AntennaId);
                Assert.True(first.IsConnected);
                Assert.Equal((short)15, first.Gain);
            },
            second =>
            {
                Assert.Equal((ushort)2, second.AntennaId);
                Assert.False(second.IsConnected);
                Assert.Equal((short)25, second.Gain);
            });
        Assert.NotEqual(default, status.CapturedAtUtc);
        Assert.Null(typeof(ReaderConfiguration).GetProperty("Gpis"));
        Assert.Null(typeof(AntennaConfigurationSettings).GetProperty("IsConnected"));
        Assert.Null(typeof(AntennaConfigurationSettings).GetProperty("Gain"));
        Assert.Equal((ushort)60, ant.TransmitPowerIndex);
        Assert.Equal((ushort)7, ant.HopTableId);
        Assert.Equal((ushort)80, ant.ReceiverSensitivityIndex);
        Assert.Equal((ushort)2, ant.ChannelIndex);

        Assert.Single(config.Gpos);
        Assert.Equal((ushort)2, config.Gpos[0].GpoPortNumber);
        Assert.True(config.Gpos[0].GpoData);

        Assert.Single(status.Gpis);
        Assert.Equal((ushort)3, status.Gpis[0].GpiPortNumber);
        Assert.True(status.Gpis[0].Configured);
        Assert.Equal(GpiState.High, status.Gpis[0].State);

        Assert.True(config.Events.GpiEventEnabled);
        Assert.False(config.Events.RoSpecEventEnabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearSettings_VerifiesConfirmedDefinitionBeforeRemoving(bool drift)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var registry = new LlrpCodecRegistry();
        Llrp101StandardModule.Register(registry);
        ROSpec? deployed = null;
        var requests = new List<ILlrpMessage>();
        var success = new LLRPStatus(StatusCode.M_Success, string.Empty, null, null);
        transport.OnSendAsync = (frame, _) =>
        {
            var request = registry.DecodeMessage(frame.Span);
            requests.Add(request);
            uint id = request.MessageId;
            ILlrpMessage? response = request switch
            {
                GET_ROSPECS => new GET_ROSPECS_RESPONSE(id, success, deployed is null ? [] : [deployed]),
                GET_ACCESSSPECS => new GET_ACCESSSPECS_RESPONSE(id, success, []),
                SET_READER_CONFIG => new SET_READER_CONFIG_RESPONSE(id, success),
                ADD_ROSPEC => new ADD_ROSPEC_RESPONSE(id, success),
                DELETE_ROSPEC => new DELETE_ROSPEC_RESPONSE(id, success),
                _ => null
            };
            if (request is ADD_ROSPEC add)
            {
                deployed = add.ROSpec;
            }
            if (request is DELETE_ROSPEC)
            {
                deployed = null;
            }
            if (response is not null)
            {
                transport.EnqueueFrame(registry.EncodeMessage(LlrpProtocolVersion.Version101, response));
            }
            return ValueTask.CompletedTask;
        };
        await reader.ApplySettingsAsync(new ReaderSettings { Inventory = new InventorySettings() }, timeout.Token);
        Assert.NotNull(reader.AppliedInventory);
        if (drift)
        {
            deployed = deployed! with { Priority = 3 };
            int before = requests.Count;
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.ClearInventorySettingsAsync(timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.DefinitionChanged, resourceConflict.Reason);
            Assert.NotNull(deployed);
            Assert.Equal((byte)3, deployed!.Priority);
            Assert.DoesNotContain(requests.Skip(before), request =>
                request is STOP_ROSPEC or DISABLE_ROSPEC or DELETE_ROSPEC or DELETE_ACCESSSPEC);
        }
        else
        {
            await reader.ClearInventorySettingsAsync(timeout.Token);
            Assert.Null(deployed);
        }
        Assert.Null(reader.AppliedInventory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettingsLifecycle_RejectsSameIdDefinitionDrift(bool running)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var registry = new LlrpCodecRegistry();
        Llrp101StandardModule.Register(registry);
        ROSpec? deployed = null;
        var requests = new List<ILlrpMessage>();
        var success = new LLRPStatus(StatusCode.M_Success, string.Empty, null, null);
        transport.OnSendAsync = (frame, _) =>
        {
            var request = registry.DecodeMessage(frame.Span);
            requests.Add(request);
            uint id = request.MessageId;
            ILlrpMessage? response = request switch
            {
                GET_ROSPECS => new GET_ROSPECS_RESPONSE(id, success, deployed is null ? [] : [deployed]),
                GET_ACCESSSPECS => new GET_ACCESSSPECS_RESPONSE(id, success, []),
                SET_READER_CONFIG => new SET_READER_CONFIG_RESPONSE(id, success),
                ADD_ROSPEC => new ADD_ROSPEC_RESPONSE(id, success),
                DELETE_ROSPEC => new DELETE_ROSPEC_RESPONSE(id, success),
                ENABLE_ROSPEC => new ENABLE_ROSPEC_RESPONSE(id, success),
                START_ROSPEC => new START_ROSPEC_RESPONSE(id, success),
                STOP_ROSPEC => new STOP_ROSPEC_RESPONSE(id, success),
                DISABLE_ROSPEC => new DISABLE_ROSPEC_RESPONSE(id, success),
                _ => null
            };
            if (request is ADD_ROSPEC add)
            {
                deployed = add.ROSpec;
            }
            if (request is START_ROSPEC && deployed is not null)
            {
                deployed = deployed with { CurrentState = ROSpecState.Active };
            }
            if (request is DELETE_ROSPEC)
            {
                deployed = null;
            }
            if (response is not null)
            {
                transport.EnqueueFrame(registry.EncodeMessage(LlrpProtocolVersion.Version101, response));
            }
            return ValueTask.CompletedTask;
        };
        var settings = new InventorySettings();
        if (running)
        {
            await reader.StartInventoryAsync(settings, timeout.Token);
        }
        else
        {
            await reader.ApplySettingsAsync(new ReaderSettings { Inventory = settings }, timeout.Token);
        }
        Assert.NotNull(reader.AppliedInventory);
        deployed = deployed! with { Priority = 3 };
        int before = requests.Count;
        if (running)
        {
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.StopInventoryAsync(timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.DefinitionChanged, resourceConflict.Reason);
        }
        else
        {
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.DefinitionChanged, resourceConflict.Reason);
        }
        Assert.Equal((byte)3, deployed!.Priority);
        Assert.DoesNotContain(requests.Skip(before), request =>
            request is STOP_ROSPEC or DISABLE_ROSPEC or DELETE_ROSPEC or ADD_ROSPEC or ENABLE_ROSPEC or START_ROSPEC);
        Assert.Null(reader.AppliedInventory);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
    }

    [Fact]
    public async Task FailedSettingsStart_RollsBackOnlyAcknowledgedGraph_NotForeignDefaultAccessId()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var registry = new LlrpCodecRegistry();
        Llrp101StandardModule.Register(registry);
        var withAccess = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true }
        }, timeout.Token);
        var foreign = Assert.IsType<AccessSpec>(Assert.Single(withAccess.AccessSpecs)) with { ROSpecID = 77 };
        ROSpec? deployed = null;
        var requests = new List<ILlrpMessage>();
        var status = new LLRPStatus(StatusCode.M_Success, string.Empty, null, null);
        transport.OnSendAsync = (frame, _) =>
        {
            var request = registry.DecodeMessage(frame.Span);
            requests.Add(request);
            uint id = request.MessageId;
            ILlrpMessage? response = request switch
            {
                GET_ROSPECS => new GET_ROSPECS_RESPONSE(id, status, deployed is null ? [] : [deployed]),
                GET_ACCESSSPECS => new GET_ACCESSSPECS_RESPONSE(id, status, [foreign]),
                ADD_ROSPEC => new ADD_ROSPEC_RESPONSE(id, status),
                ENABLE_ROSPEC => new ENABLE_ROSPEC_RESPONSE(id, status),
                START_ROSPEC => new START_ROSPEC_RESPONSE(id, new LLRPStatus(StatusCode.M_FieldError, "Start refused", null, null)),
                STOP_ROSPEC => new STOP_ROSPEC_RESPONSE(id, status),
                DISABLE_ROSPEC => new DISABLE_ROSPEC_RESPONSE(id, status),
                DELETE_ROSPEC => new DELETE_ROSPEC_RESPONSE(id, status),
                DELETE_ACCESSSPEC => new DELETE_ACCESSSPEC_RESPONSE(id, status),
                DISABLE_ACCESSSPEC => new DISABLE_ACCESSSPEC_RESPONSE(id, status),
                _ => null
            };
            if (request is ADD_ROSPEC add)
            {
                deployed = add.ROSpec;
            }
            if (request is ENABLE_ROSPEC && deployed is not null)
            {
                deployed = deployed with { CurrentState = ROSpecState.Inactive };
            }
            if (request is DISABLE_ROSPEC && deployed is not null)
            {
                deployed = deployed with { CurrentState = ROSpecState.Disabled };
            }
            if (request is DELETE_ROSPEC)
            {
                deployed = null;
            }
            if (response is not null)
            {
                transport.EnqueueFrame(registry.EncodeMessage(LlrpProtocolVersion.Version101, response));
            }
            return ValueTask.CompletedTask;
        };
        var error = await Assert.ThrowsAsync<LlrpReaderOperationException>(() =>
            reader.StartInventoryAsync(new InventorySettings(), timeout.Token));
        Assert.Equal("START_ROSPEC", error.Operation);
        Assert.Contains(requests, request => request is DELETE_ROSPEC { ROSpecID: LlrpReader.ManagedInventoryRoSpecId });
        Assert.DoesNotContain(requests, request => request is DELETE_ACCESSSPEC or DISABLE_ACCESSSPEC);
        Assert.Null(reader.AppliedInventory);
        Assert.Null(deployed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task ObservationQueries_PreserveDesiredInventoryAndRequireExplicitTakeoverOnDefinitionDrift(int query)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var registry = new LlrpCodecRegistry();
        Llrp101StandardModule.Register(registry);
        var actualSettings = new InventorySettings
        {
            AntennaIds = [1],
            Session = 2,
            TagPopulationEstimate = 64,
        };
        ROSpec actualRoSpec = Llrp101InventoryCompiler.Compile(
            actualSettings,
            LlrpReader.ManagedInventoryRoSpecId,
            [],
            [],
            supportsStateAwareSingulation: false) with
        {
            CurrentState = ROSpecState.Active,
        };

        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var resources = new ScriptedInventoryResources();
        bool drift = false;
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            resources.Track(registry.DecodeMessage(frame.Span));
            switch (header.MessageType)
            {
                case GET_READER_CONFIG.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.GetReaderConfigResponseFrame(header.MessageId));
                    break;
                case GET_ROSPECS.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.GetRoSpecsResponseFrame(header.MessageId, roSpecs: drift ? [actualRoSpec] : resources.RoSpecs));
                    break;
                case GET_ACCESSSPECS.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.GetAccessSpecsResponseFrame(header.MessageId));
                    break;
                case ADD_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        ADD_ROSPEC_RESPONSE.MessageType,
                        header.MessageId));
                    break;
                case DELETE_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        DELETE_ROSPEC_RESPONSE.MessageType,
                        header.MessageId));
                    break;
                case ENABLE_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        ENABLE_ROSPEC_RESPONSE.MessageType,
                        header.MessageId));
                    break;
                case DISABLE_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        DISABLE_ROSPEC_RESPONSE.MessageType,
                        header.MessageId));
                    break;
                case START_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        START_ROSPEC_RESPONSE.MessageType,
                        header.MessageId));
                    break;
                case STOP_ROSPEC.MessageType:
                    transport.EnqueueFrame(LlrpTestFrames.RoSpecStatusResponse(
                        STOP_ROSPEC_RESPONSE.MessageType,
                        header.MessageId));
                    break;
                case DELETE_ACCESSSPEC.MessageType:
                    transport.EnqueueFrame(registry.EncodeMessage(
                        LlrpProtocolVersion.Version101,
                        new DELETE_ACCESSSPEC_RESPONSE(
                            header.MessageId,
                            new LLRPStatus(StatusCode.M_Success, string.Empty, null, null))));
                    break;
            }

            return ValueTask.CompletedTask;
        };

        var desired = new InventorySettings
        {
            AntennaIds = [1],
            Session = 1,
            TagPopulationEstimate = 32,
        };
        await using InventorySession initial = await reader.StartInventoryAsync(desired, timeout.Token);
        await initial.StopAsync(timeout.Token);
        drift = true;

        switch (query)
        {
            case 0:
                var settingsSnapshot = await reader.QuerySettingsAsync(timeout.Token);
                Assert.Null(settingsSnapshot.Settings.Inventory);
                Assert.Null(settingsSnapshot.Settings.Inventory);
                Assert.Single(settingsSnapshot.Resources.RoSpecs);
                break;

            default:
                await reader.ObserveResourcesAsync(timeout.Token);
                break;
        }
        Assert.Null(reader.AppliedInventory);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        Assert.False(reader.LastResourceSnapshot!.HasManagedInventory);
        Assert.True(reader.LastResourceSnapshot.HasForeignResources);
        Assert.Same(desired, reader.DesiredSettings!.Inventory);

        int beforeRejectedRestart = transport.SentFrames.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
        Assert.Null(reader.AppliedInventory);
        Assert.Same(desired, reader.DesiredSettings!.Inventory);
        Assert.DoesNotContain(transport.SentFrames.Skip(beforeRejectedRestart),
            frame => LlrpMessageHeader.Decode(frame).MessageType is STOP_ROSPEC.MessageType or
                DISABLE_ROSPEC.MessageType or DELETE_ROSPEC.MessageType or ADD_ROSPEC.MessageType or
                DELETE_ACCESSSPEC.MessageType);
        await using InventorySession recovered = await reader.RedeployInventoryAsync(ResourceTakeoverPolicy.ReplaceAll, timeout.Token);
        drift = false;
        Assert.Same(desired, recovered.Settings);
        Assert.Same(desired, reader.DesiredSettings!.Inventory);
        await recovered.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task ApplySettings_SendsSetReaderConfig()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();

        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        bool setConfigSent = false;
        transport.OnSendAsync = (frame, ct) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == SET_READER_CONFIG.MessageType)
            {
                setConfigSent = true;

                var registry = new LlrpCodecRegistry();
                Llrp101StandardModule.Register(registry);
                var setConfigMsg = (SET_READER_CONFIG)registry.DecodeMessage(frame.Span);

                Assert.False(setConfigMsg.ResetToFactoryDefault);
                Assert.NotNull(setConfigMsg.KeepaliveSpec);
                Assert.Equal(global::LlrpNet.Protocol.Enumerations.V1_0_1.KeepaliveTriggerType.Periodic, setConfigMsg.KeepaliveSpec.KeepaliveTriggerType);
                Assert.Equal(5000U, setConfigMsg.KeepaliveSpec.PeriodicTriggerValue);

                Assert.Single(setConfigMsg.AntennaConfigurationItems);
                var antConfig = setConfigMsg.AntennaConfigurationItems[0];
                Assert.Equal((ushort)1, antConfig.AntennaID);
                Assert.NotNull(antConfig.RFTransmitter);
                Assert.Equal((ushort)30, antConfig.RFTransmitter.TransmitPower);
                Assert.Equal((ushort)3, antConfig.RFTransmitter.HopTableID);
                Assert.Equal((ushort)4, antConfig.RFTransmitter.ChannelIndex);

                Assert.Single(setConfigMsg.GPOWriteDataItems);
                Assert.Equal((ushort)2, setConfigMsg.GPOWriteDataItems[0].GPOPortNumber);
                Assert.True(setConfigMsg.GPOWriteDataItems[0].GPOData);

                var response = new SET_READER_CONFIG_RESPONSE(
                    header.MessageId,
                    new LLRPStatus(StatusCode.M_Success, string.Empty, null, null)
                );
                byte[] encoded = registry.EncodeMessage(LlrpProtocolVersion.Version101, response);
                transport.EnqueueFrame(encoded);
            }
            return ValueTask.CompletedTask;
        };

        var config = new ReaderConfiguration
        {
            Keepalive = new KeepaliveConfiguration { TriggerType = KeepaliveTriggerType.Periodic, IntervalMs = 5000 },
            Antennas =
            [
                new AntennaConfigurationSettings
                {
                    AntennaId = 1,
                    TransmitPowerIndex = 30,
                    HopTableId = 3,
                    ChannelIndex = 4,
                },
            ],
            Gpos = [new GpoConfiguration { GpoPortNumber = 2, GpoData = true }]
        };

        await reader.ApplySettingsAsync(new ReaderSettings { Configuration = config }, timeout.Token);
        Assert.True(setConfigSent);
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(ReaderObservedState.Unknown, reader.ObservedState);
    }

    [Fact]
    public void ReaderSettings_C1G2SingulationCompiler_IncludesSingulationAndRFControl()
    {
        var settings = new InventorySettings
        {
            AntennaIds = [1],
            Session = 2,
            TagPopulationEstimate = 128,
            ModeIndex = 1,
            AttachedData = new AttachedDataOptions
            {
                Enabled = true,
                MemoryBank = 2,
                WordCount = 6
            }
        };

        ROSpec roSpec = Llrp101InventoryCompiler.Compile(settings, []);
        Assert.NotNull(roSpec);
        Assert.Single(roSpec.SpecParameterItems);
        var aiSpec = Assert.IsType<AISpec>(roSpec.SpecParameterItems[0]);
        Assert.Single(aiSpec.InventoryParameterSpecItems);
        InventoryParameterSpec invSpec = aiSpec.InventoryParameterSpecItems[0];
        Assert.Single(invSpec.AntennaConfigurationItems);
        AntennaConfiguration antConfig = invSpec.AntennaConfigurationItems[0];
        Assert.Single(antConfig.AirProtocolInventoryCommandSettingsItems);
        var invCmd = Assert.IsType<C1G2InventoryCommand>(antConfig.AirProtocolInventoryCommandSettingsItems[0]);

        Assert.NotNull(invCmd.C1G2SingulationControl);
        Assert.Equal((byte)2, invCmd.C1G2SingulationControl.Session);
        Assert.Equal((ushort)128, invCmd.C1G2SingulationControl.TagPopulation);

        Assert.NotNull(invCmd.C1G2RFControl);
        Assert.Equal((ushort)1, invCmd.C1G2RFControl.ModeIndex);
    }

    [Fact]
    public void ReaderSettingsDefaults_SerializesProfileProvenanceAndSettings()
    {
        var defaults = new ReaderSettingsDefaults
        {
            ProfileId = "llrp.generic",
            Source = ReaderSettingsDefaultSource.Generic,
            Notes = ["Portable baseline."],
            Settings = new ReaderSettings { Inventory = new InventorySettings { AntennaIds = [1] } }
        };

        string json = ReaderSettingsSerializer.SerializeDefaultsToJson(defaults);
        ReaderSettingsDefaults restored = ReaderSettingsSerializer.DeserializeDefaultsFromJson(json);

        Assert.Contains("readerSettingsDefaults", json, StringComparison.Ordinal);
        Assert.Equal(defaults.ProfileId, restored.ProfileId);
        Assert.Equal(defaults.Source, restored.Source);
        Assert.Equal(defaults.Notes, restored.Notes);
        Assert.Equal([(ushort)1], restored.Settings.Inventory!.AntennaIds);
    }

    [Fact]
    public void ReaderSettingsSerializer_DoesNotTreatDefaultsDocumentAsApplicableSettings()
    {
        string json = ReaderSettingsSerializer.SerializeDefaultsToJson(ReaderSettingsDefaults.CreateGeneric());

        JsonException exception = Assert.Throws<JsonException>(() => ReaderSettingsSerializer.DeserializeFromJson(json));

        Assert.Contains("loaded into a draft", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SeuicDefaults_ExposeAndRoundTripCapabilityResolvedStandardInventorySettings()
    {
        var capabilities = new ReaderCapabilities(
            maxNumberOfAntennas: 4,
            canSetAntennaProperties: true,
            hasUtcClockCapability: false,
            generalDeviceParameters: [],
            rawResponse: new ENABLE_EVENTS_AND_REPORTS(1),
            additionalParameters: [],
            txPowers: [new TxPowerEntry(2, 2500), new TxPowerEntry(8, 3000)],
            rxSensitivities: [new RxSensitivityEntry(1, 0)]);
        var context = new ReaderSettingsDefaultContext(
            new ReaderIdentity(SeuicReaderExtension.ManufacturerId, SeuicReaderExtension.Uf40ModelId, "1.0"),
            capabilities,
            LlrpProtocolVersion.Version101);

        ReaderSettingsDefaults defaults = Assert.IsType<ReaderSettingsDefaults>(SeuicReaderExtension.Instance.GetDefaultSettings(context));
        InventorySettings inventory = defaults.Settings.Inventory!;
        InventoryAntennaConfiguration profile = Assert.Single(inventory.AntennaConfigurations, configuration => configuration.AntennaId == 1);

        Assert.Equal("seuic.uf40.llrp-1.0.1", defaults.ProfileId);
        Assert.Equal([(ushort)1, 2, 3, 4], inventory.AntennaIds);
        Assert.Equal((ushort)8, profile.TransmitPowerIndex);
        Assert.Equal((ushort)1, profile.ReceiverSensitivityIndex);
        Assert.Empty(inventory.Extensions);

        string json = ReaderSettingsSerializer.SerializeDefaultsToJson(defaults);
        ReaderSettingsDefaults restored = ReaderSettingsSerializer.DeserializeDefaultsFromJson(json);
        InventoryAntennaConfiguration restoredProfile = Assert.Single(restored.Settings.Inventory!.AntennaConfigurations, configuration => configuration.AntennaId == 1);
        Assert.Equal(profile, restoredProfile);
    }

    [Fact]
    public void ReaderDefaults_SelectFirstModeAndReceiveSensitivityAndHighestTransmitPower()
    {
        var capabilities = new ReaderCapabilities(
            maxNumberOfAntennas: 2,
            canSetAntennaProperties: true,
            hasUtcClockCapability: true,
            generalDeviceParameters: [],
            rawResponse: new ENABLE_EVENTS_AND_REPORTS(1),
            additionalParameters: [],
            txPowers: [new TxPowerEntry(8, 2500), new TxPowerEntry(3, 3000)],
            rxSensitivities: [new RxSensitivityEntry(5, 0), new RxSensitivityEntry(1, 10)],
            txFrequencies: [920_625, 920_875],
            hopTables: [new FrequencyHopTableEntry(7, [920_625, 920_875])],
            rfModes:
            [
                new C1G2RfModeEntry(22, "DR", true, 4, "PR-ASK", "DI", 80_000, 2_000, 12_500, 23_000, 2_100),
                new C1G2RfModeEntry(1, "DR", true, 2, "FM0", "DI", 640_000, 1_500, 6_250, 6_250, 0),
            ]);
        var context = new ReaderSettingsDefaultContext(
            new ReaderIdentity(1_000, 2_000, "test-fw"),
            capabilities,
            LlrpProtocolVersion.Version101);

        ReaderSettingsDefaults defaults = ReaderSettingsDefaults.CreateForReader(context);
        Assert.NotNull(defaults.Settings.Inventory);
        InventorySettings inventory = defaults.Settings.Inventory!;
        InventoryAntennaConfiguration antenna = Assert.Single(inventory.AntennaConfigurations, item => item.AntennaId == 1);
        AntennaConfigurationSettings configurationAntenna = Assert.Single(defaults.Settings.Configuration.Antennas, item => item.AntennaId == 1);

        Assert.Equal([(ushort)1, 2], inventory.AntennaIds);
        Assert.Equal((ushort)22, inventory.ModeIndex);
        Assert.Equal((ushort)12_500, inventory.Tari);
        Assert.Equal((ushort)5, antenna.ReceiverSensitivityIndex);
        Assert.Equal((ushort)3, antenna.TransmitPowerIndex);
        Assert.Equal((ushort)7, antenna.HopTableId);
        Assert.Equal((ushort)1, antenna.ChannelIndex);
        Assert.Equal(antenna.TransmitPowerIndex, configurationAntenna.TransmitPowerIndex);
        Assert.Equal(antenna.ReceiverSensitivityIndex, configurationAntenna.ReceiverSensitivityIndex);
    }

    [Fact]
    public void ReaderSettings_DefaultStartTrigger_CompilesToNull()
    {
        ROSpec roSpec = Llrp101InventoryCompiler.Compile(new InventorySettings { AntennaIds = [1] }, []);

        Assert.Equal(ROSpecStartTriggerType.Null, roSpec.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType);
    }

    [Fact]
    public void ReaderSettings_inventory_command_is_attached_to_explicit_antennas()
    {
        ROSpec roSpec = Llrp101InventoryCompiler.Compile(
            new InventorySettings
            {
                AntennaIds = [1, 2],
                TagPopulationEstimate = 100,
            },
            []);

        var aiSpec = Assert.IsType<AISpec>(Assert.Single(roSpec.SpecParameterItems));
        InventoryParameterSpec inventory = Assert.Single(aiSpec.InventoryParameterSpecItems);
        Assert.Equal(new ushort[] { 1, 2 }, inventory.AntennaConfigurationItems.Select(static antenna => antenna.AntennaID));
        Assert.DoesNotContain(inventory.AntennaConfigurationItems, static antenna => antenna.AntennaID == 0);
        Assert.All(inventory.AntennaConfigurationItems, antenna =>
        {
            var command = Assert.IsType<C1G2InventoryCommand>(Assert.Single(antenna.AirProtocolInventoryCommandSettingsItems));
            Assert.Null(command.C1G2RFControl);
            Assert.Equal((ushort)100, command.C1G2SingulationControl!.TagPopulation);
        });
    }

    [Fact]
    public void ReaderSettings_ExplicitAntennaConfigurations_CompilePerAntennaAiSpec()
    {
        var settings = new InventorySettings
        {
            AntennaIds = [1, 2, 3, 4],
            AntennaConfigurations = [
                new() { AntennaId = 1, ReceiverSensitivityIndex = 1, TransmitPowerIndex = 8, HopTableId = 1, ChannelIndex = 1 },
                new() { AntennaId = 2, ReceiverSensitivityIndex = 1, TransmitPowerIndex = 8, HopTableId = 1, ChannelIndex = 1 },
                new() { AntennaId = 3, ReceiverSensitivityIndex = 1, TransmitPowerIndex = 8, HopTableId = 1, ChannelIndex = 1 },
                new() { AntennaId = 4, ReceiverSensitivityIndex = 1, TransmitPowerIndex = 8, HopTableId = 1, ChannelIndex = 1 }
            ]
        };

        ROSpec roSpec = Llrp101InventoryCompiler.Compile(settings, []);

        var aiSpec = Assert.IsType<AISpec>(Assert.Single(roSpec.SpecParameterItems));
        Assert.Equal([1, 2, 3, 4], aiSpec.AntennaIDs);
        InventoryParameterSpec inventory = Assert.Single(aiSpec.InventoryParameterSpecItems);
        Assert.Collection(
            inventory.AntennaConfigurationItems,
            antenna => AssertExplicitRfConfiguration(antenna, 1),
            antenna => AssertExplicitRfConfiguration(antenna, 2),
            antenna => AssertExplicitRfConfiguration(antenna, 3),
            antenna => AssertExplicitRfConfiguration(antenna, 4));
    }

    [Fact]
    public void ReaderSettings_TriggerCompiler_EmitsPeriodicStartAndDurationStop()
    {
        var settings = new InventorySettings
        {
            AntennaIds = [1],
            StartTrigger = new InventoryStartTrigger
            {
                Type = InventoryStartTriggerType.Periodic,
                OffsetMilliseconds = 100,
                PeriodMilliseconds = 5_000,
                StartAtUtc = DateTimeOffset.UnixEpoch.AddHours(1),
            },
            StopTrigger = new InventoryStopTrigger
            {
                Type = InventoryStopTriggerType.Duration,
                DurationMilliseconds = 30_000,
            },
        };

        ROSpec roSpec = Llrp101InventoryCompiler.Compile(settings, []);
        Assert.Equal(ROSpecStartTriggerType.Periodic, roSpec.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType);
        Assert.Equal((uint)100, roSpec.ROBoundarySpec.ROSpecStartTrigger.PeriodicTriggerValue!.Offset);
        Assert.Equal((uint)5_000, roSpec.ROBoundarySpec.ROSpecStartTrigger.PeriodicTriggerValue.Period);
        Assert.Equal((ulong)3_600_000_000, roSpec.ROBoundarySpec.ROSpecStartTrigger.PeriodicTriggerValue.UTCTimestamp!.Microseconds);
        Assert.Equal(ROSpecStopTriggerType.Duration, roSpec.ROBoundarySpec.ROSpecStopTrigger.ROSpecStopTriggerType);
        Assert.Equal((uint)30_000, roSpec.ROBoundarySpec.ROSpecStopTrigger.DurationTriggerValue);
    }

    private static void AssertExplicitRfConfiguration(AntennaConfiguration antenna, ushort antennaId)
    {
        Assert.Equal(antennaId, antenna.AntennaID);
        Assert.Equal((ushort)1, antenna.RFReceiver!.ReceiverSensitivity);
        Assert.Equal((ushort)1, antenna.RFTransmitter!.HopTableID);
        Assert.Equal((ushort)1, antenna.RFTransmitter.ChannelIndex);
        Assert.Equal((ushort)8, antenna.RFTransmitter.TransmitPower);
        Assert.Empty(antenna.AirProtocolInventoryCommandSettingsItems);
    }

    [Fact]
    public void ReaderSettings_StateAwareSingulation_RequiresCapabilityAndCompilesTarget()
    {
        var settings = new InventorySettings
        {
            AntennaIds = [1],
            StateAwareSingulation = new InventoryStateAwareSingulation
            {
                Target = InventoryTarget.StateB,
                SelectedFlag = InventorySelectedFlag.Clear,
            },
        };

        Assert.Throws<NotSupportedException>(() => Llrp101InventoryCompiler.Compile(settings, []));

        ROSpec roSpec = Llrp101InventoryCompiler.Compile(settings, [], supportsStateAwareSingulation: true);
        var aiSpec = Assert.IsType<AISpec>(Assert.Single(roSpec.SpecParameterItems));
        var inventory = Assert.IsType<InventoryParameterSpec>(Assert.Single(aiSpec.InventoryParameterSpecItems));
        var antenna = Assert.IsType<AntennaConfiguration>(Assert.Single(inventory.AntennaConfigurationItems));
        var command = Assert.IsType<C1G2InventoryCommand>(Assert.Single(antenna.AirProtocolInventoryCommandSettingsItems));
        Assert.True(command.TagInventoryStateAware);
        Assert.Equal(C1G2TagInventoryStateAwareI.State_B, command.C1G2SingulationControl!.C1G2TagInventoryStateAwareSingulationAction!.I);
        Assert.Equal(C1G2TagInventoryStateAwareS.Not_SL, command.C1G2SingulationControl.C1G2TagInventoryStateAwareSingulationAction.S);
    }

    [Fact]
    public void ReaderSettings_StateAwareSingulation_AllIsLlrp11Only()
    {
        var settings = new InventorySettings
        {
            AntennaIds = [1],
            StateAwareSingulation = new InventoryStateAwareSingulation
            {
                Target = InventoryTarget.StateB,
                SelectedFlag = InventorySelectedFlag.All,
            },
        };

        Assert.Throws<NotSupportedException>(() => Llrp101InventoryCompiler.Compile(
            settings, [], supportsStateAwareSingulation: true));

        V11Parameters.ROSpec roSpec = Llrp11InventoryCompiler.Compile(
            settings, [], supportsStateAwareSingulation: true);
        var aiSpec = Assert.IsType<V11Parameters.AISpec>(Assert.Single(roSpec.SpecParameterItems));
        var inventory = Assert.IsType<V11Parameters.InventoryParameterSpec>(Assert.Single(aiSpec.InventoryParameterSpecItems));
        var antenna = Assert.IsType<V11Parameters.AntennaConfiguration>(Assert.Single(inventory.AntennaConfigurationItems));
        var command = Assert.IsType<V11Parameters.C1G2InventoryCommand>(Assert.Single(antenna.AirProtocolInventoryCommandSettingsItems));

        Assert.Equal("State_B", command.C1G2SingulationControl!.C1G2TagInventoryStateAwareSingulationAction!.I.ToString());
        Assert.True(command.C1G2SingulationControl.C1G2TagInventoryStateAwareSingulationAction.SAll);
    }

    [Fact]
    public void ReaderSettings_BatchAfterStop_UsesEndOfRoSpecWithZeroReportInterval()
    {
        var settings = new InventorySettings
        {
            AntennaIds = [1],
            ReportEveryNTags = 0,
            Report = new InventoryReportSettings
            {
                Trigger = InventoryReportTrigger.UponNTagsOrEndOfRoSpec,
            },
        };

        ROSpec v101 = Llrp101InventoryCompiler.Compile(settings, []);
        V11Parameters.ROSpec v11 = Llrp11InventoryCompiler.Compile(settings, []);

        Assert.Equal((ushort)0, v101.ROReportSpec!.N);
        Assert.Equal(ROReportTriggerType.Upon_N_Tags_Or_End_Of_ROSpec, v101.ROReportSpec.ROReportTrigger);
        Assert.Equal((ushort)0, v11.ROReportSpec!.N);
        Assert.Equal("Upon_N_Tags_Or_End_Of_ROSpec", v11.ROReportSpec.ROReportTrigger.ToString());

        settings = settings with { Report = new InventoryReportSettings { Trigger = InventoryReportTrigger.UponNTagsOrEndOfAiSpec } };
        Assert.Throws<ArgumentOutOfRangeException>(() => Llrp101InventoryCompiler.Compile(settings, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => Llrp11InventoryCompiler.Compile(settings, []));
    }

    [Fact]
    public async Task QuerySettings_ParsesPersistedLlrp11ManagedInventory()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using LlrpReader reader = CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        var expected = new InventorySettings
        {
            AntennaIds = [1],
            AntennaConfigurations =
            [
                new InventoryAntennaConfiguration
                {
                    AntennaId = 1,
                    ReceiverSensitivityIndex = 2,
                    TransmitPowerIndex = 3,
                    HopTableId = 4,
                    ChannelIndex = 5,
                },
            ],
            Filters =
            [
                new InventorySelectFilter
                {
                    MemoryBank = 1,
                    BitPointer = 32,
                    Mask = new byte[] { 0xE2, 0x80 },
                    BitLength = 9,
                    StateAwareAction = new InventoryStateAwareFilterAction
                    {
                        Target = InventoryFilterTarget.Session2,
                        Action = InventoryFilterAction.NoOperationAndAssertSelectedOrStateA,
                    },
                },
            ],
            StateAwareSingulation = new InventoryStateAwareSingulation
            {
                Target = InventoryTarget.StateB,
                SelectedFlag = InventorySelectedFlag.All,
            },
            StartTrigger = new InventoryStartTrigger
            {
                Type = InventoryStartTriggerType.Gpi,
                GpiPortNumber = 2,
                GpiState = true,
                TimeoutMilliseconds = 300,
            },
            StopTrigger = new InventoryStopTrigger
            {
                Type = InventoryStopTriggerType.Duration,
                DurationMilliseconds = 400,
            },
            ReportEveryNTags = 6,
            Report = new InventoryReportSettings
            {
                Trigger = InventoryReportTrigger.UponNTagsOrEndOfRoSpec,
                IncludeCrc = true,
                IncludePcBits = true,
            },
        };
        V11Parameters.ROSpec roSpec = Llrp11InventoryCompiler.Compile(
            expected, [], supportsStateAwareSingulation: true) with
        {
            CurrentState = LlrpNet.Protocol.Enumerations.V1_1.ROSpecState.Active,
        };
        var snapshot = new Llrp11ProtocolAdapter().ParseManagedRoSpec(reader, roSpec, Array.Empty<ILlrpParameter>());

        Assert.Equal(InventoryRuntimeState.Running, snapshot.State);
        Assert.Equal(InventorySelectedFlag.All, snapshot.Inventory.StateAwareSingulation!.SelectedFlag);
        Assert.Equal(InventoryTarget.StateB, snapshot.Inventory.StateAwareSingulation.Target);
        Assert.Equal(expected.StartTrigger, snapshot.Inventory.StartTrigger);
        Assert.Equal(expected.StopTrigger, snapshot.Inventory.StopTrigger);
        Assert.Equal(expected.ReportEveryNTags, snapshot.Inventory.ReportEveryNTags);
        Assert.Equal(expected.Report, snapshot.Inventory.Report);
        Assert.Equal(expected.AntennaConfigurations, snapshot.Inventory.AntennaConfigurations);
        InventorySelectFilter filter = Assert.Single(snapshot.Inventory.Filters);
        Assert.Equal((ushort)1, filter.MemoryBank);
        Assert.Equal((ushort)32, filter.BitPointer);
        Assert.Equal((ushort)9, filter.BitLength);
        Assert.Equal(new byte[] { 0xE2, 0x80 }, filter.Mask.ToArray());
        Assert.Equal(InventoryFilterTarget.Session2, filter.StateAwareAction!.Target);
        Assert.Equal(InventoryFilterAction.NoOperationAndAssertSelectedOrStateA, filter.StateAwareAction.Action);
    }

    [Fact]
    public void ReaderSettings_FilterCompiler_PreservesNonByteAlignedAndStateAwareFilters()
    {
        var settings = new InventorySettings
        {
            AntennaIds = [1],
            Filters =
            [
                new InventorySelectFilter
                {
                    MemoryBank = 1,
                    BitPointer = 32,
                    Mask = new byte[] { 0b_1010_0000 },
                    BitLength = 4,
                    StateAwareAction = new InventoryStateAwareFilterAction
                    {
                        Target = InventoryFilterTarget.Session1,
                        Action = InventoryFilterAction.NoOperationAndAssertSelectedOrStateA,
                    },
                }
            ],
            StateAwareSingulation = new InventoryStateAwareSingulation
            {
                Target = InventoryTarget.StateA,
                SelectedFlag = InventorySelectedFlag.Set,
            },
        };

        ROSpec roSpec = Llrp101InventoryCompiler.Compile(settings, [], supportsStateAwareSingulation: true);
        var aiSpec = Assert.IsType<AISpec>(Assert.Single(roSpec.SpecParameterItems));
        var inventory = Assert.IsType<InventoryParameterSpec>(Assert.Single(aiSpec.InventoryParameterSpecItems));
        var antenna = Assert.IsType<AntennaConfiguration>(Assert.Single(inventory.AntennaConfigurationItems));
        var command = Assert.IsType<C1G2InventoryCommand>(Assert.Single(antenna.AirProtocolInventoryCommandSettingsItems));
        Assert.True(command.TagInventoryStateAware);
        C1G2Filter filter = Assert.Single(command.C1G2FilterItems);

        Assert.Equal(4, filter.C1G2TagInventoryMask.TagMask.Count);
        Assert.Equal(C1G2StateAwareTarget.Inventoried_State_For_Session_S1, filter.C1G2TagInventoryStateAwareFilterAction!.Target);
        Assert.Equal(C1G2StateAwareAction.Noop_AssertSLOrA, filter.C1G2TagInventoryStateAwareFilterAction.Action);
        Assert.Null(filter.C1G2TagInventoryStateUnawareFilterAction);
    }

    [Fact]
    public void ReaderSettings_StateAwareFilters_RequireSingulationAndCapability()
    {
        var settings = new InventorySettings
        {
            AntennaIds = [1],
            Filters =
            [
                new InventorySelectFilter
                {
                    MemoryBank = 1,
                    BitPointer = 32,
                    Mask = new byte[] { 0xE2 },
                    StateAwareAction = new InventoryStateAwareFilterAction(),
                },
            ],
        };

        Assert.Throws<ArgumentException>(() => Llrp101InventoryCompiler.Compile(settings, []));

        settings = settings with
        {
            StateAwareSingulation = new InventoryStateAwareSingulation(),
        };
        Assert.Throws<NotSupportedException>(() => Llrp101InventoryCompiler.Compile(settings, []));
        Assert.NotNull(Llrp101InventoryCompiler.Compile(settings, [], supportsStateAwareSingulation: true));
    }

    private static LlrpReader CreateReader(ScriptedLlrpTransport transport)
    {
        return LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .Build();
    }
}
