using LlrpNet.Core.Protocol;
using LlrpNet.Protocol;
using LlrpNet.Protocol.Choices.V1_0_1;
using LlrpNet.Protocol.Enumerations.V1_0_1;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Parameters;
using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpNet.Protocol.Registry;
using LlrpSdk.Tests.Support;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpSdk.Tests;

public sealed class LlrpReaderTagAccessAndEventTests
{
    private static readonly LlrpCodecRegistry Registry;

    [Theory]
    [InlineData("read")]
    [InlineData("sequence")]
    [InlineData("epc")]
    public async Task InvalidAccessTimeout_RejectsBeforeAdmission(string operation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        var claim = reader.AppliedInventory;
        var target = TagSelection.ByEpc("11223344");
        int before = transport.SentFrames.Count;
        foreach (var invalid in new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(-2),
            TimeSpan.FromMilliseconds(uint.MaxValue), TimeSpan.FromDays(60) })
        {
            // A pre-cancelled token distinguishes local validation from operation-gate admission.
            foreach (var token in new[] { timeout.Token, new CancellationToken(true) })
            {
                Task Invoke() => operation switch
                {
                    "read" => reader.ReadTidAsync(target, timeout: invalid, cancellationToken: token),
                    "epc" => reader.WriteEpcAsync(target, "ABCD", timeout: invalid, cancellationToken: token),
                    _ => reader.ExecuteTagAccessSequenceAsync(new TagAccessSequenceRequest
                    {
                        Operations = [new ReadTagRequest { Selection = target, WordCount = 1 }],
                    }, invalid, token),
                };
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>("timeout", Invoke);
                Assert.Equal(before, transport.SentFrames.Count);
                Assert.Same(claim, reader.AppliedInventory);
                Assert.False(session.IsCompleted);
            }
        }
    }

    static LlrpReaderTagAccessAndEventTests()
    {
        Registry = new LlrpCodecRegistry();
        new Llrp101ProtocolAdapter().RegisterStandardCodecs(Registry);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrepareInventory_DeploysDisabledGraphWithoutDeviceConfiguration(bool replaceAll)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = InventorySettings.Create(b => b.WithTid().StartImmediately());
        int before = transport.SentFrames.Count;
        if (replaceAll)
        {
            await reader.PrepareInventoryAsync(settings, ResourceTakeoverPolicy.ReplaceAll, timeout.Token);
        }
        else
        {
            await reader.PrepareInventoryAsync(settings, timeout.Token);
        }
        var claim = reader.AppliedInventory;
        Assert.NotNull(claim);
        Assert.Same(settings, claim.SourceSettings);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ROSpecState.Disabled, Assert.Single(resources.RoSpecs).CurrentState);
        Assert.Equal(AccessSpecState.Disabled, Assert.Single(resources.AccessSpecs).CurrentState);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.SET_READER_CONFIG or V101.GET_READER_CONFIG or V101.ENABLE_ROSPEC or V101.ENABLE_ACCESSSPEC or V101.START_ROSPEC);
        before = transport.SentFrames.Count;
        await using var session = await reader.StartPreparedInventoryAsync(timeout.Token);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.ADD_ROSPEC or V101.ADD_ACCESSSPEC or V101.DELETE_ROSPEC or V101.DELETE_ACCESSSPEC or V101.SET_READER_CONFIG or V101.START_ROSPEC);
        await reader.StopInventoryAsync(timeout.Token);
        Assert.True(session.IsCompleted);
        Assert.Equal(ROSpecState.Disabled, Assert.Single(resources.RoSpecs).CurrentState);
        await reader.ClearInventorySettingsAsync(timeout.Token);
        Assert.Empty(resources.RoSpecs);
        Assert.Empty(resources.AccessSpecs);
    }

    [Fact]
    public async Task PrepareInventory_RejectsActiveSessionWithoutChangingIntentOrSendingMessages()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        var desired = reader.DesiredSettings;
        var claim = reader.AppliedInventory;
        int before = transport.SentFrames.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reader.PrepareInventoryAsync(new InventorySettings(), timeout.Token));
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.Same(desired, reader.DesiredSettings);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(session.IsCompleted);
    }

    [Fact]
    public async Task WithTid_ProjectsOnlyConfirmedTidReports()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var session = await reader.StartInventoryAsync(InventorySettings.Create(b => b.WithTid(2)), timeout.Token);
        uint id = Assert.Single(session.AccessSpecIds);
        await using var reports = reader.ReadTagReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        var next = reports.MoveNextAsync().AsTask();
        var read = new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, [0xE200, 0x0123]);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.RO_ACCESS_REPORT(2000,
            [CreateTagReportData(id, read), CreateTagReportData(999, read)], [], [])));
        Assert.True(await next.WaitAsync(timeout.Token));
        Assert.Equal("E2000123", reports.Current.TidHex);
        Assert.True(await reports.MoveNextAsync());
        Assert.Empty(reports.Current.Tid);
        Assert.Single(reports.Current.AccessOperationResults);
        await reader.StopInventoryAsync(timeout.Token);
    }

    [Fact]
    public void TagSelectionFactories_UseExpectedBankPointerAndMask()
    {
        var epc = TagSelection.ByEpc("e2801191");
        Assert.Equal(TagMemoryBank.ElectronicProductCode, epc.MemoryBank);
        Assert.Equal((ushort)32, epc.BitPointer);
        Assert.Equal((ushort)32, epc.BitLength);
        Assert.Equal("E2801191", Convert.ToHexString(epc.Data.Span));
        Assert.Equal("FFFFFFFF", Convert.ToHexString(epc.Mask.Span));
        var tid = TagSelection.ByTid("E200");
        Assert.Equal(TagMemoryBank.Tid, tid.MemoryBank);
        Assert.Equal((ushort)0, tid.BitPointer);
        Assert.Equal((ushort)16, tid.BitLength);
        Assert.Equal("FFFF", Convert.ToHexString(tid.Mask.Span));
        Assert.Equal("00", Convert.ToHexString(TagSelection.MatchAll().Mask.Span));
        Assert.Throws<ArgumentException>(() => TagSelection.ByEpc(""));
        Assert.Throws<ArgumentException>(() => TagSelection.ByTid("ABC"));
        Assert.Throws<FormatException>(() => TagSelection.ByEpc("ZZ"));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    public async Task WriteEpcAsync_PreservesPcAndReportsFailures(bool resize, bool failRead, bool partialWrite)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var inventory = await reader.StartInventoryAsync(InventorySettings.Create(b => b.WithTid()), timeout.Token);
        var claim = reader.AppliedInventory;
        uint? accessId = null;
        ILlrpParameter? operation = null;
        int reads = 0, writes = 0;
        ushort pc = 0x34A5;
        ushort[] expected = resize ? [0x14A5, 0x1234, 0x5678] : [0x1234, 0x5678, 0xABCD, 0x0001, 0x0002, 0x0003];
        transport.OnSendAsync = async (frame, token) =>
        {
            var message = Registry.DecodeMessage(frame.Span);
            await responder(frame, token);
            if (message is V101.ADD_ACCESSSPEC add)
            {
                accessId = add.AccessSpec.AccessSpecID;
                operation = Assert.Single(add.AccessSpec.AccessCommand.AccessCommandOpSpecItems);
                Assert.Equal(AccessSpecStopTriggerType.Operation_Count, add.AccessSpec.AccessSpecStopTrigger.AccessSpecStopTrigger_2);
                Assert.Equal((ushort)1, add.AccessSpec.AccessSpecStopTrigger.OperationCountValue);
                var target = Assert.Single(Assert.IsType<C1G2TagSpec>(add.AccessSpec.AccessCommand.AirProtocolTagSpec).C1G2TargetTagItems);
                Assert.Equal((byte)TagMemoryBank.Tid, target.MB);
                if (operation is C1G2Read read)
                {
                    reads++;
                    Assert.Equal((byte)TagMemoryBank.ElectronicProductCode, read.MB);
                    Assert.Equal((ushort)1, read.WordPointer);
                    Assert.Equal((ushort)1, read.WordCount);
                }
                else
                {
                    writes++;
                    Assert.Equal(1, reads);
                    var (bank, pointer, data) = operation switch
                    {
                        C1G2Write write => (write.MB, write.WordPointer, write.WriteData),
                        C1G2BlockWrite write => (write.MB, write.WordPointer, write.WriteData),
                        _ => throw new InvalidOperationException("Expected write."),
                    };
                    Assert.Equal((byte)TagMemoryBank.ElectronicProductCode, bank);
                    Assert.Equal((ushort)(resize ? 1 : 2), pointer);
                    Assert.Equal(expected, data);
                }
            }
            if (message is V101.ENABLE_ACCESSSPEC enable && enable.AccessSpecID == accessId)
            {
                ILlrpParameter result = operation is C1G2Read
                    ? new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, failRead ? [] : [pc])
                    : operation is C1G2BlockWrite
                        ? new C1G2BlockWriteOpSpecResult(C1G2BlockWriteResultType.Success, 1, (ushort)(expected.Length - (partialWrite ? 1 : 0)))
                        : new C1G2WriteOpSpecResult(C1G2WriteResultType.Success, 1, (ushort)(expected.Length - (partialWrite ? 1 : 0)));
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.RO_ACCESS_REPORT(1900, [CreateTagReportData(accessId, result)], [], [])));
            }
        };
        string epc = resize ? "12345678" : "12345678ABCD000100020003";
        var result = await reader.WriteEpcAsync(TagSelection.ByTid("E2001234"), epc, cancellationToken: timeout.Token);
        Assert.Equal(!failRead && !partialWrite, result.Success);
        Assert.Equal(result.Operation.Success, result.Success);
        Assert.Equal(result.Operation.Error, result.Error);
        Assert.Equal(1, reads);
        Assert.Equal(failRead ? 0 : 1, writes);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(inventory.IsCompleted);
        Assert.Equal(AccessSpecState.Active, Assert.Single(resources.AccessSpecs).CurrentState);
        transport.OnSendAsync = responder;
    }

    [Fact]
    public async Task WriteEpcAsync_RejectsInvalidInputWithoutWireOperations()
    {
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync();
        int before = transport.SentFrames.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => reader.WriteEpcAsync(TagSelection.MatchAll(), "1234"));
        await Assert.ThrowsAsync<ArgumentException>(() => reader.WriteEpcAsync(TagSelection.ByEpc("1234"), "123456"));
        await Assert.ThrowsAsync<ArgumentException>(() => reader.WriteEpcAsync(TagSelection.ByEpc("1234"), new string('A', 120)));
        Assert.Equal(before, transport.SentFrames.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadTidAsync_UsesOneShotTidAccessAndPreservesInventory(bool running)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var session = running
            ? await reader.StartInventoryAsync(InventorySettings.Create(b => b.WithTid(6)), timeout.Token)
            : null;
        var claim = reader.AppliedInventory;
        var selection = MatchAllSelection();
        uint? temporaryId = null;
        transport.OnSendAsync = async (frame, token) =>
        {
            var message = Registry.DecodeMessage(frame.Span);
            await responder(frame, token);
            if (message is V101.ADD_ACCESSSPEC add)
            {
                temporaryId = add.AccessSpec.AccessSpecID;
                var access = add.AccessSpec;
                Assert.Equal((ushort)1, access.AntennaID);
                Assert.Equal(AccessSpecStopTriggerType.Operation_Count, access.AccessSpecStopTrigger.AccessSpecStopTrigger_2);
                Assert.Equal((ushort)1, access.AccessSpecStopTrigger.OperationCountValue);
                Assert.Equal(AccessReportTriggerType.End_Of_AccessSpec, access.AccessReportSpec!.AccessReportTrigger);
                var read = Assert.IsType<C1G2Read>(Assert.Single(access.AccessCommand.AccessCommandOpSpecItems));
                Assert.Equal((byte)TagMemoryBank.Tid, read.MB);
                Assert.Equal((ushort)1, read.WordPointer);
                Assert.Equal((ushort)2, read.WordCount);
                Assert.Equal(0x12345678u, read.AccessPassword);
            }
            if (message is V101.ENABLE_ACCESSSPEC enable && enable.AccessSpecID == temporaryId)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.RO_ACCESS_REPORT(1900,
                        [CreateTagReportData(temporaryId, new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, [0x1234, 0x5678]))], [], [])));
            }
        };
        var result = await reader.ReadTidAsync(selection, words: 2, wordPointer: 1, antennaId: 1,
            accessPassword: "12345678", cancellationToken: timeout.Token);
        Assert.True(result.Operation.Success);
        Assert.Equal(new ushort[] { 0x1234, 0x5678 }, result.ReadData);
        Assert.Equal("12345678", result.ReadDataHex);
        Assert.True(result.Success);
        Assert.NotNull(temporaryId);
        Assert.DoesNotContain(resources.AccessSpecs, item => item.AccessSpecID == temporaryId);
        Assert.Same(claim, reader.AppliedInventory);
        if (session is not null)
        {
            Assert.False(session.IsCompleted);
            Assert.Equal(InventoryRuntimeState.Running, session.State);
            var attached = Assert.Single(resources.AccessSpecs);
            Assert.Equal(AccessSpecState.Active, attached.CurrentState);
            Assert.Equal(AccessSpecStopTriggerType.Null, attached.AccessSpecStopTrigger.AccessSpecStopTrigger_2);
        }
        else
        {
            Assert.Empty(resources.RoSpecs);
            Assert.Empty(resources.AccessSpecs);
        }
        transport.OnSendAsync = responder;
    }

    [Fact]
    public async Task RequestTagReportsAsync_PollsTagReportsFromReader()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();

        byte[] epc = [0xE2, 0x80, 0x11, 0x91, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01];
        var airProtocolData = new List<IAirProtocolTagData>();
        var customItems = new List<ILlrpParameter>();
        var opSpecResults = new List<ILlrpParameter>();
        var tagReportData = new TagReportData(
            new EPC_96(epc),
            ROSpecID: null,
            SpecIndex: null,
            InventoryParameterSpecID: null,
            AntennaID: null,
            PeakRSSI: null,
            ChannelIndex: null,
            FirstSeenTimestampUTC: null,
            FirstSeenTimestampUptime: null,
            LastSeenTimestampUTC: null,
            LastSeenTimestampUptime: null,
            TagSeenCount: null,
            AirProtocolTagDataItems: airProtocolData,
            AccessSpecID: null,
            AccessCommandOpSpecResultItems: opSpecResults,
            CustomItems: customItems);

        transport.OnSendAsync = (copy, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(copy.Span);
            if (header.MessageType == V101.GET_REPORT.MessageType)
            {
                var reportMsg = new V101.RO_ACCESS_REPORT(header.MessageId, TagReportDataItems: [tagReportData], RFSurveyReportDataItems: [], CustomItems: []);
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, reportMsg));
            }
            return ValueTask.CompletedTask;
        };

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        IReadOnlyList<TagReport> reports = await reader.RequestTagReportsAsync(timeout.Token);

        Assert.Single(reports);
        Assert.Equal("E28011910000000000000001", Convert.ToHexString(reports[0].ElectronicProductCode.Span));
    }

    [Fact]
    public async Task SetGpoAsync_SendsConfigurationToReader()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        var sentMessageTypes = new List<ushort>();

        transport.OnSendAsync = (copy, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(copy.Span);
            sentMessageTypes.Add(header.MessageType);
            if (header.MessageType == V101.GET_READER_CONFIG.MessageType)
            {
                var response = new V101.GET_READER_CONFIG_RESPONSE(
                    header.MessageId,
                    new LLRPStatus(StatusCode.M_Success, "Success", null, null),
                    Identification: null,
                    AntennaPropertiesItems: [],
                    AntennaConfigurationItems: [],
                    ReaderEventNotificationSpec: null,
                    ROReportSpec: null,
                    AccessReportSpec: null,
                    LLRPConfigurationStateValue: null,
                    KeepaliveSpec: null,
                    GPIPortCurrentStateItems: [],
                    GPOWriteDataItems: [],
                    EventsAndReports: null,
                    CustomItems: []);
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, response));
            }
            else if (header.MessageType == V101.GET_ROSPECS.MessageType)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.GET_ROSPECS_RESPONSE(header.MessageId, new LLRPStatus(StatusCode.M_Success, "Success", null, null), [])));
            }
            else if (header.MessageType == V101.GET_ACCESSSPECS.MessageType)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.GET_ACCESSSPECS_RESPONSE(header.MessageId, new LLRPStatus(StatusCode.M_Success, "Success", null, null), [])));
            }
            else if (header.MessageType == V101.SET_READER_CONFIG.MessageType)
            {
                var configResponse = new V101.SET_READER_CONFIG_RESPONSE(header.MessageId, new LLRPStatus(StatusCode.M_Success, "Success", null, null));
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, configResponse));
            }
            return ValueTask.CompletedTask;
        };

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        await reader.SetGpoAsync(portNumber: 1, state: true, timeout.Token);

        byte[] sentFrame = transport.SentFrames.Last();
        ILlrpMessage sentMsg = Registry.DecodeMessage(sentFrame);
        var write = Assert.IsType<V101.SET_READER_CONFIG>(sentMsg);
        var output = Assert.Single(write.GPOWriteDataItems);
        Assert.Equal((ushort)1, output.GPOPortNumber);
        Assert.True(output.GPOData);
        Assert.False(write.ResetToFactoryDefault);
        Assert.Null(write.ReaderEventNotificationSpec);
        Assert.Null(write.KeepaliveSpec);
        Assert.Null(write.EventsAndReports);
        Assert.Empty(write.AntennaPropertiesItems);
        Assert.Empty(write.AntennaConfigurationItems);
        Assert.Empty(write.GPIPortCurrentStateItems);
        Assert.Empty(write.CustomItems);
        Assert.Null(write.ROReportSpec);
        Assert.Null(write.AccessReportSpec);
        Assert.DoesNotContain(V101.GET_READER_CONFIG.MessageType, sentMessageTypes);
        Assert.DoesNotContain(V101.GET_ROSPECS.MessageType, sentMessageTypes);
        Assert.DoesNotContain(V101.GET_ACCESSSPECS.MessageType, sentMessageTypes);
        Assert.Null(reader.DesiredSettings);
        Assert.DoesNotContain(V101.DELETE_ACCESSSPEC.MessageType, sentMessageTypes);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, sentMessageTypes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SetGpoAsync_PreservesActiveInventoryAndUpdatesIntentOnlyOnSuccess(bool reject)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var inventory = new InventorySettings();
        await using var session = await reader.StartInventoryAsync(inventory, timeout.Token);
        var claim = reader.AppliedInventory;
        var desired = Assert.IsType<ReaderSettings>(reader.DesiredSettings);
        int before = transport.SentFrames.Count;
        transport.OnSendAsync = async (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.SET_READER_CONFIG write)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.SET_READER_CONFIG_RESPONSE(write.MessageId, new LLRPStatus(
                        reject ? StatusCode.M_FieldError : StatusCode.M_Success, string.Empty, null, null))));
                return;
            }
            await responder(frame, token);
        };
        if (reject)
        {
            await Assert.ThrowsAsync<LlrpReaderOperationException>(() => reader.SetGpoAsync(1, true, timeout.Token));
            Assert.Same(desired, reader.DesiredSettings);
        }
        else
        {
            await reader.SetGpoAsync(1, true, timeout.Token);
            var updated = Assert.IsType<ReaderSettings>(reader.DesiredSettings);
            Assert.Same(inventory, updated.Inventory);
            var gpo = Assert.Single(updated.Configuration.Gpos);
            Assert.Equal((ushort)1, gpo.GpoPortNumber);
            Assert.True(gpo.GpoData);
            Assert.Equal(desired.Configuration with { Gpos = updated.Configuration.Gpos }, updated.Configuration);
        }
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(session.IsCompleted);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        Assert.IsType<V101.SET_READER_CONFIG>(Registry.DecodeMessage(Assert.Single(transport.SentFrames.Skip(before))));
        await session.StopAsync(timeout.Token);
    }
    [Fact]
    public async Task UnsolicitedEvents_TriggersGpiAndKeepaliveAndBufferOverflow()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);

        var gpiEventTcs = new TaskCompletionSource<GpiChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        var antennaEventTcs = new TaskCompletionSource<AntennaChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        var keepaliveTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var warningTcs = new TaskCompletionSource<ReportBufferWarningEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        var overflowTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        reader.GpiChanged += (_, args) => gpiEventTcs.TrySetResult(args);
        reader.AntennaChanged += (_, args) => antennaEventTcs.TrySetResult(args);
        reader.KeepaliveReceived += (_, _) => keepaliveTcs.TrySetResult(true);
        reader.ReportBufferWarning += (_, args) => warningTcs.TrySetResult(args);
        reader.ReportBufferOverflow += (_, _) => overflowTcs.TrySetResult(true);

        await reader.ConnectAsync(timeout.Token);

        // Enqueue KEEPALIVE frame
        var keepaliveMsg = new V101.KEEPALIVE(100);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, keepaliveMsg));

        bool keepaliveReceived = await keepaliveTcs.Task.WaitAsync(timeout.Token);
        Assert.True(keepaliveReceived);

        // Enqueue READER_EVENT_NOTIFICATION frame with GPI, antenna, report-buffer warning and overflow.
        var eventData = new ReaderEventNotificationData(
            new Uptime(1000),
            null,
            new GPIEvent(2, true),
            null,
            new ReportBufferLevelWarningEvent(80),
            new ReportBufferOverflowErrorEvent(),
            null, null, null, new AntennaEvent(AntennaEventType.Antenna_Connected, 3), null, null, []);
        var notificationMsg = new V101.READER_EVENT_NOTIFICATION(101, eventData);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, notificationMsg));

        GpiChangedEventArgs gpiArgs = await gpiEventTcs.Task.WaitAsync(timeout.Token);
        Assert.Equal(2, gpiArgs.PortNumber);
        Assert.True(gpiArgs.State);

        AntennaChangedEventArgs antennaArgs = await antennaEventTcs.Task.WaitAsync(timeout.Token);
        Assert.Equal(3, antennaArgs.AntennaId);
        Assert.True(antennaArgs.IsConnected);

        ReportBufferWarningEventArgs warningArgs = await warningTcs.Task.WaitAsync(timeout.Token);
        Assert.Equal((byte)80, warningArgs.PercentageFull);

        bool overflowReceived = await overflowTcs.Task.WaitAsync(timeout.Token);
        Assert.True(overflowReceived);
    }

    [Fact]
    public async Task ReaderExceptionEvent_IsExposedWithContext()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        var exceptionTcs = new TaskCompletionSource<ReaderExceptionEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ReaderExceptionOccurred += (_, args) => exceptionTcs.TrySetResult(args);

        await reader.ConnectAsync(timeout.Token);

        var eventData = new ReaderEventNotificationData(
            new Uptime(1000),
            null,
            null,
            null,
            null,
            null,
            new ReaderExceptionEvent(
                "RF module failure",
                new ROSpecID(55501),
                new SpecIndex(1),
                new InventoryParameterSpecID(2),
                new AntennaID(3),
                null,
                null,
                []),
            null, null, null, null, null, []);
        var notificationMsg = new V101.READER_EVENT_NOTIFICATION(102, eventData);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, notificationMsg));

        ReaderExceptionEventArgs args = await exceptionTcs.Task.WaitAsync(timeout.Token);
        Assert.Equal("RF module failure", args.Message);
        Assert.Equal(55501U, args.ROSpecId);
        Assert.Equal((ushort)1, args.SpecIndex);
        Assert.Equal((ushort)2, args.InventoryParameterSpecId);
        Assert.Equal((ushort)3, args.AntennaId);
        Assert.Null(args.AccessSpecId);
        Assert.Null(args.OpSpecId);
    }

    [Fact]
    public async Task KeepaliveTimeout_IsOptInAndDoesNotDisconnectTheReader()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        await using var reader = new LlrpReaderBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithKeepaliveTimeout(TimeSpan.FromMilliseconds(75))
            .Build();
        var timedOut = new TaskCompletionSource<KeepaliveTimeoutEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.KeepaliveTimedOut += (_, args) => timedOut.TrySetResult(args);

        await reader.ConnectAsync(timeout.Token);
        KeepaliveTimeoutEventArgs args = await timedOut.Task.WaitAsync(timeout.Token);

        Assert.Equal(TimeSpan.FromMilliseconds(75), args.Timeout);
        Assert.True(reader.IsConnected);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task StartAcknowledgement_DoesNotOverwriteEarlierEndEvent(bool plan, bool restart)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings();
        var graph = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        Task<InventorySession> StartNew() => plan
            ? reader.StartInventoryPlanAsync(graph, InventoryResourceLifetime.RetainOnStop, timeout.Token)
            : reader.StartInventoryAsync(settings, timeout.Token);
        if (restart)
        {
            await using var first = await StartNew();
            await first.StopAsync(timeout.Token);
        }

        var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.KeepaliveReceived += (_, _) => processed.TrySetResult();
        transport.OnSendAsync = async (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.START_ROSPEC start)
            {
                var eventData = new ReaderEventNotificationData(
                    new Uptime(1000), null, null,
                    new ROSpecEvent(ROSpecEventType.End_Of_ROSpec, start.ROSpecID, 0),
                    null, null, null, null, null, null, null, null, []);
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.READER_EVENT_NOTIFICATION(931, eventData)));
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(932)));
                await processed.Task.WaitAsync(timeout.Token);
            }
            await responder(frame, token);
        };
        await using var session = restart ? await reader.StartPreparedInventoryAsync(timeout.Token) : await StartNew();
        Assert.NotNull(reader.AppliedInventory);
        Assert.Equal(InventoryRuntimeState.Enabled, session.State);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        Assert.Equal(!plan, session.IsCompleted);
        transport.OnSendAsync = responder;
        if (plan)
        {
            await session.StopAsync(timeout.Token);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoSpecEvent_InvalidatesResourceObservation(bool plan)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings();
        await using var session = plan
            ? await reader.StartInventoryPlanAsync(await reader.CompileInventoryPlanAsync(settings, timeout.Token),
                InventoryResourceLifetime.RetainOnStop, timeout.Token)
            : await reader.StartInventoryAsync(settings, timeout.Token);
        var snapshot = await reader.ObserveResourcesAsync(timeout.Token);
        var claim = reader.AppliedInventory;
        var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.KeepaliveReceived += (_, _) => processed.TrySetResult();
        var eventData = new ReaderEventNotificationData(
            new Uptime(1000), null, null,
            new ROSpecEvent(ROSpecEventType.End_Of_ROSpec, 14150, 0),
            null, null, null, null, null, null, null, null, []);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.READER_EVENT_NOTIFICATION(921, eventData)));
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(922)));
        await processed.Task.WaitAsync(timeout.Token);
        Assert.Equal(ReaderObservedState.Stale, reader.ObservedState);
        Assert.Same(snapshot, reader.LastResourceSnapshot);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.Equal(InventoryRuntimeState.Enabled, session.State);
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ConfigurationApi_DoesNotTouchInventory(bool plan, bool reject)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings();
        var graph = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        await using var session = plan
            ? await reader.StartInventoryPlanAsync(graph, InventoryResourceLifetime.RemoveOnStop, timeout.Token)
            : await reader.StartInventoryAsync(settings, timeout.Token);
        var claim = reader.AppliedInventory;
        var desired = reader.DesiredSettings;
        var observed = reader.ResourceObservation;

        transport.OnSendAsync = async (frame, token) =>
        {
            var message = Registry.DecodeMessage(frame.Span);
            if (message is V101.GET_READER_CONFIG get)
            {
                transport.EnqueueFrame(LlrpTestFrames.GetReaderConfigResponseFrame(get.MessageId));
                return;
            }
            if (message is V101.SET_READER_CONFIG set)
            {
                var status = new LLRPStatus(reject ? StatusCode.M_FieldError : StatusCode.M_Success, string.Empty, null, null);
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.SET_READER_CONFIG_RESPONSE(set.MessageId, status)));
                return;
            }
            await responder(frame, token);
        };
        int before = transport.SentFrames.Count;
        var actual = (await reader.QueryConfigurationAsync(timeout.Token)).Configuration;
        Assert.NotNull(actual);
        Assert.Same(desired, reader.DesiredSettings);
        Assert.IsType<V101.GET_READER_CONFIG>(Registry.DecodeMessage(Assert.Single(transport.SentFrames.Skip(before))));
        before = transport.SentFrames.Count;
        var configuration = actual with
        {
            Keepalive = new KeepaliveConfiguration { TriggerType = KeepaliveTriggerType.Periodic, IntervalMs = 5000 },
        };
        if (reject)
        {
            await Assert.ThrowsAsync<LlrpReaderOperationException>(() => reader.ApplyConfigurationAsync(configuration, timeout.Token));
            Assert.Same(desired, reader.DesiredSettings);
        }
        else
        {
            await reader.ApplyConfigurationAsync(configuration, timeout.Token);
            Assert.Same(configuration, reader.DesiredSettings!.Configuration);
            Assert.Same(desired?.Inventory, reader.DesiredSettings.Inventory);
        }
        var write = Assert.IsType<V101.SET_READER_CONFIG>(Registry.DecodeMessage(Assert.Single(transport.SentFrames.Skip(before))));
        Assert.False(write.ResetToFactoryDefault);
        Assert.Empty(write.GPIPortCurrentStateItems);
        Assert.Empty(write.AntennaPropertiesItems);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.Same(observed, reader.ResourceObservation);
        Assert.False(session.IsCompleted);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        before = transport.SentFrames.Count;
        var invalid = configuration with { Keepalive = new KeepaliveConfiguration { TriggerType = KeepaliveTriggerType.Periodic } };
        await Assert.ThrowsAsync<SettingsValidationException>(() => reader.ApplyConfigurationAsync(invalid, timeout.Token));
        Assert.Equal(before, transport.SentFrames.Count);
        transport.OnSendAsync = responder;
        await session.StopAsync(timeout.Token);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettingsObservation_DetectsAccessStateMismatchWithoutRepair(bool stopped)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        };
        await using var session = await reader.StartInventoryAsync(settings, timeout.Token);
        var claim = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        uint accessId = Assert.Single(claim.AccessSpecIds);
        if (stopped)
        {
            await session.StopAsync(timeout.Token);
            resources.Track(new V101.ENABLE_ACCESSSPEC(0, accessId));
        }
        else
        {
            resources.Track(new V101.DISABLE_ACCESSSPEC(0, accessId));
        }

        int before = transport.SentFrames.Count;
        var snapshot = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.True(snapshot.HasManagedInventory);
        Assert.Equal(stopped ? InventoryRuntimeState.Disabled : InventoryRuntimeState.Running, snapshot.ManagedRoSpecState);
        Assert.Equal(stopped, snapshot.ManagedAccessSpecStates[accessId]);
        Assert.True(snapshot.HasManagedAccessStateMismatch);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.Same(settings, reader.AppliedInventory?.SourceSettings);
        Assert.Equal(stopped, session.IsCompleted);
        Assert.Equal(stopped ? ReaderOperationState.Idle : ReaderOperationState.Inventorying, reader.OperationState);
        Assert.All(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => Assert.True(message is V101.GET_ROSPECS or V101.GET_ACCESSSPECS));
        Assert.Equal(stopped ? AccessSpecState.Active : AccessSpecState.Disabled,
            Assert.Single(resources.AccessSpecs).CurrentState);

        // A later consistent observation reports no mismatch without mutation.
        if (stopped)
        {
            resources.Track(new V101.DISABLE_ACCESSSPEC(0, accessId));
        }
        else
        {
            resources.Track(new V101.ENABLE_ACCESSSPEC(0, accessId));
        }
        await reader.ObserveResourcesAsync(timeout.Token);
        Assert.False(reader.LastResourceSnapshot!.HasManagedAccessStateMismatch);
        Assert.Equal(!stopped, reader.LastResourceSnapshot.ManagedAccessSpecStates[accessId]);
        Assert.Same(claim, reader.AppliedInventory);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task StartPreflight_RetriesInvalidatedReadWithoutRepeatingWrites(int path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings();
        var plan = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        bool attached = path >= 2;
        if (attached)
        {
            await reader.RoSpecs.AddDefaultAsync(600, settings, timeout.Token);
        }

        int reads = 0;
        int before = transport.SentFrames.Count;
        transport.OnSendAsync = async (frame, token) =>
        {
            await responder(frame, token);
            if (Registry.DecodeMessage(frame.Span) is V101.GET_ROSPECS && ++reads == (path == 3 ? 2 : 1))
            {
                var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                EventHandler<EventArgs> handler = (_, _) => processed.TrySetResult();
                reader.KeepaliveReceived += handler;
                try
                {
                    if (path == 3)
                    {
                        resources.EndExecution(600);
                    }
                    var data = new ReaderEventNotificationData(new Uptime(1000), null, null,
                        new ROSpecEvent(ROSpecEventType.End_Of_ROSpec, path == 3 ? 600u : 999u, 0),
                        null, null, null, null, null, null, null, null, []);
                    transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                        new V101.READER_EVENT_NOTIFICATION(1320, data)));
                    transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(1321)));
                    await processed.Task.WaitAsync(timeout.Token);
                }
                finally
                {
                    reader.KeepaliveReceived -= handler;
                }
            }
        };
        var session = path switch
        {
            0 => await reader.StartInventoryAsync(settings, timeout.Token),
            1 => await reader.StartInventoryPlanAsync(plan, InventoryResourceLifetime.RemoveOnStop, timeout.Token),
            _ => await reader.StartExistingRoSpecAsync(600, timeout.Token),
        };
        Assert.Equal(path == 3, session.IsCompleted);
        Assert.Equal(path == 3 ? ReaderOperationState.Idle : ReaderOperationState.Inventorying, reader.OperationState);
        var sent = transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)).ToArray();
        Assert.Equal(attached ? 3 : 2, sent.Count(message => message is V101.GET_ROSPECS));
        Assert.Equal(attached ? 0 : 1, sent.Count(message => message is V101.ADD_ROSPEC));
        Assert.Single(sent.OfType<V101.ENABLE_ROSPEC>());
        Assert.Single(sent.OfType<V101.START_ROSPEC>());
        transport.OnSendAsync = responder;
        await session.StopAsync(timeout.Token);
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RetainedPlan_ExternalRestartRequiresExplicitStop(bool observeFirst, bool clear)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        var old = await reader.StartInventoryPlanAsync(plan, InventoryResourceLifetime.RetainOnStop, timeout.Token);
        var claim = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        await old.StopAsync(timeout.Token);
        resources.Track(new V101.ENABLE_ROSPEC(0, claim.RoSpecId));
        resources.Track(new V101.START_ROSPEC(0, claim.RoSpecId));
        int before = transport.SentFrames.Count;
        if (observeFirst)
        {
            await reader.ObserveResourcesAsync(timeout.Token);
            Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
            Assert.Equal(ReaderResourceMode.HighLevelRunning, reader.ResourceMode);
        }

        if (clear)
        {
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.ClearInventoryPlanAsync(timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.ResourceNotDisabled, resourceConflict.Reason);
        }
        else
        {
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.ResourceNotDisabled, resourceConflict.Reason);
        }
        Assert.Same(claim, reader.AppliedInventory);
        Assert.True(old.IsCompleted);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        Assert.All(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => Assert.True(message is V101.GET_ROSPECS or V101.GET_ACCESSSPECS));
        before = transport.SentFrames.Count;
        await old.StopAsync(timeout.Token);
        Assert.Equal(before, transport.SentFrames.Count);

        await reader.StopInventoryAsync(timeout.Token);
        Assert.Equal(ROSpecState.Disabled, Assert.Single(resources.RoSpecs).CurrentState);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Same(claim, reader.AppliedInventory);
        await using var next = await reader.StartPreparedInventoryAsync(timeout.Token);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(next.IsCompleted);
        await next.StopAsync(timeout.Token);
        await reader.ClearInventoryPlanAsync(timeout.Token);
        Assert.Empty(resources.RoSpecs);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlanObservation_PreservesCleanupHandleAfterExternalDisable(bool retain)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        var session = await reader.StartInventoryPlanAsync(plan,
            retain ? InventoryResourceLifetime.RetainOnStop : InventoryResourceLifetime.RemoveOnStop, timeout.Token);
        var claim = reader.AppliedInventory;

        resources.EndExecution(session.RoSpecId);
        await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(InventoryRuntimeState.Enabled, session.State);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.False(session.IsCompleted);
        Assert.Same(claim, reader.AppliedInventory);

        resources.Track(new V101.DISABLE_ROSPEC(0, session.RoSpecId));
        await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(InventoryRuntimeState.Disabled, session.State);
        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        Assert.False(session.IsCompleted);
        Assert.Same(claim, reader.AppliedInventory);

        await session.StopAsync(timeout.Token);
        Assert.True(session.IsCompleted);
        if (retain)
        {
            Assert.Same(claim, reader.AppliedInventory);
            Assert.Single(resources.RoSpecs);
            await reader.ClearInventoryPlanAsync(timeout.Token);
        }
        Assert.Empty(resources.RoSpecs);
        Assert.Null(reader.AppliedInventory);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    public async Task Observation_RetriesOnlyInvalidatedResourcePair(int query, bool continuous)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings
        {
            StartTrigger = new InventoryStartTrigger { Type = InventoryStartTriggerType.Periodic, PeriodMilliseconds = 5000 },
            StopTrigger = new InventoryStopTrigger { Type = InventoryStopTriggerType.Duration, DurationMilliseconds = 100 },
        };
        await using var session = await reader.StartInventoryAsync(settings, timeout.Token);
        var claim = reader.AppliedInventory;
        var original = await reader.ObserveResourcesAsync(timeout.Token);
        int roReads = 0, accessReads = 0, configReads = 0;
        uint messageId = 1200;
        transport.OnSendAsync = async (frame, token) =>
        {
            var header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == V101.GET_READER_CONFIG.MessageType)
            {
                configReads++;
                transport.EnqueueFrame(LlrpTestFrames.GetReaderConfigResponseFrame(header.MessageId));
                return;
            }
            if (header.MessageType == V101.GET_ROSPECS.MessageType)
            {
                roReads++;
                await responder(frame, token);
                if (roReads == 1 || continuous)
                {
                    var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    EventHandler<EventArgs> handler = (_, _) => processed.TrySetResult();
                    reader.KeepaliveReceived += handler;
                    try
                    {
                        resources.Track(new V101.START_ROSPEC(0, session.RoSpecId));
                        var data = new ReaderEventNotificationData(new Uptime(1000), null, null,
                            new ROSpecEvent(ROSpecEventType.Start_Of_ROSpec, session.RoSpecId, 0),
                            null, null, null, null, null, null, null, null, []);
                        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                            new V101.READER_EVENT_NOTIFICATION(messageId++, data)));
                        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(messageId++)));
                        await processed.Task.WaitAsync(timeout.Token);
                    }
                    finally
                    {
                        reader.KeepaliveReceived -= handler;
                    }
                }
                return;
            }
            if (header.MessageType == V101.GET_ACCESSSPECS.MessageType)
            {
                accessReads++;
            }
            await responder(frame, token);
        };
        async Task Query()
        {
            switch (query)
            {
                case 0: await reader.QuerySettingsAsync(timeout.Token); break;
                default: await reader.ObserveResourcesAsync(timeout.Token); break;
            }
        }
        try
        {
            if (continuous)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(Query);
                Assert.Equal(3, roReads);
                Assert.Equal(3, accessReads);
                Assert.Equal(ReaderObservedState.Stale, reader.ObservedState);
                Assert.Same(original, reader.LastResourceSnapshot);
            }
            else
            {
                await Query();
                Assert.Equal(2, roReads);
                Assert.Equal(2, accessReads);
                Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
                Assert.Equal(ROSpecState.Active, Assert.IsType<ROSpec>(Assert.Single(reader.LastResourceSnapshot!.RoSpecs)).CurrentState);
            }
            Assert.Equal(query == 0 ? 1 : 0, configReads);
            Assert.Same(claim, reader.AppliedInventory);
            Assert.False(session.IsCompleted);
            Assert.Equal(InventoryRuntimeState.Running, session.State);
        }
        finally
        {
            transport.OnSendAsync = responder;
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AttachedStart_ReadbackDoesNotResurrectEndedRun(bool notify)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings(), timeout.Token);
        var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.KeepaliveReceived += (_, _) => processed.TrySetResult();
        transport.OnSendAsync = async (frame, token) =>
        {
            await responder(frame, token);
            if (Registry.DecodeMessage(frame.Span) is V101.START_ROSPEC start)
            {
                resources.EndExecution(start.ROSpecID);
                if (notify)
                {
                    var data = new ReaderEventNotificationData(new Uptime(1000), null, null,
                        new ROSpecEvent(ROSpecEventType.End_Of_ROSpec, start.ROSpecID, 0),
                        null, null, null, null, null, null, null, null, []);
                    transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                        new V101.READER_EVENT_NOTIFICATION(981, data)));
                    transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(982)));
                    await processed.Task.WaitAsync(timeout.Token);
                }
            }
        };
        var session = await reader.StartExistingRoSpecAsync(600, timeout.Token);
        Assert.True(session.IsCompleted);
        Assert.Equal(InventoryRuntimeState.Enabled, session.State);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ReaderResourceMode.Idle, reader.ResourceMode);
        Assert.Null(reader.AppliedInventory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AttachedReplacement_DoesNotStopDifferentDefinition(bool observeFirst)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings(), timeout.Token);
        var session = await reader.StartExistingRoSpecAsync(600, timeout.Token);
        var original = Assert.Single(resources.RoSpecs);
        resources.Track(new V101.ADD_ROSPEC(0, original with { Priority = 3 }));
        int before = transport.SentFrames.Count;
        if (observeFirst)
        {
            await reader.ObserveResourcesAsync(timeout.Token);
            Assert.True(session.IsCompleted);
            await session.StopAsync(timeout.Token);
        }
        else
        {
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => session.StopAsync(timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.DefinitionChanged, resourceConflict.Reason);
        }
        Assert.True(session.IsCompleted);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.STOP_ROSPEC or V101.DELETE_ROSPEC or V101.DISABLE_ROSPEC);
        Assert.Equal(ROSpecState.Active, Assert.Single(resources.RoSpecs).CurrentState);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AttachedObservation_EndsSessionWhenResourceIsNotRunning(int change)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings(), timeout.Token);
        var session = await reader.StartExistingRoSpecAsync(600, timeout.Token);
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(ReaderResourceMode.AttachedInventory, reader.ResourceMode);
        if (change == 0)
        {
            resources.EndExecution(600);
        }
        else if (change == 1)
        {
            resources.Track(new V101.DISABLE_ROSPEC(0, 600));
        }
        else
        {
            resources.Track(new V101.DELETE_ROSPEC(0, 600));
        }

        var observed = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.True(session.IsCompleted);
        Assert.Equal(change == 0 ? InventoryRuntimeState.Enabled : InventoryRuntimeState.Disabled, session.State);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ReaderResourceMode.Idle, reader.ResourceMode);
        Assert.Null(reader.AppliedInventory);
        Assert.False(observed.HasManagedInventory);
        int before = transport.SentFrames.Count;
        await session.StopAsync(timeout.Token);
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.Equal(change == 2 ? 0 : 1, resources.RoSpecs.Length);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlanTagAccess_BorrowsRunningGraphAndRestoresOnlyPreviouslyEnabledAccess(bool cancelRequest)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = new CancellationTokenSource();
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        }, timeout.Token);
        var access = Assert.IsType<AccessSpec>(Assert.Single(plan.AccessSpecs)) with
        {
            AccessSpecStopTrigger = new AccessSpecStopTrigger(AccessSpecStopTriggerType.Null, 0),
        };
        plan = plan with { AccessSpecs = [access, access with { AccessSpecID = 600 }] };
        await using var session = await reader.StartInventoryPlanAsync(plan, timeout.Token);
        var claim = reader.AppliedInventory!;
        resources.Track(new V101.DISABLE_ACCESSSPEC(0, 600));
        uint? temporaryId = null;
        transport.OnSendAsync = async (frame, token) =>
        {
            var message = Registry.DecodeMessage(frame.Span);
            await responder(frame, token);
            if (message is V101.ADD_ACCESSSPEC add)
            {
                temporaryId = add.AccessSpec.AccessSpecID;
                Assert.Equal(session.RoSpecId, add.AccessSpec.ROSpecID);
                Assert.All(resources.AccessSpecs.Where(item => claim.AccessSpecIds.Contains(item.AccessSpecID)),
                    item => Assert.Equal(AccessSpecState.Disabled, item.CurrentState));
            }
            if (message is V101.ENABLE_ACCESSSPEC enable && enable.AccessSpecID == temporaryId)
            {
                if (cancelRequest)
                {
                    cancel.Cancel();
                }
                else
                {
                    var report = new V101.RO_ACCESS_REPORT(1600,
                        [CreateTagReportData(temporaryId, new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, [0x1234]))],
                        [], []);
                    transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, report));
                }
            }
        };
        int before = transport.SentFrames.Count;
        var request = new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 };
        if (cancelRequest)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                reader.ReadTagMemoryAsync(request, cancellationToken: cancel.Token));
        }
        else
        {
            var result = await reader.ReadTagMemoryAsync(request, cancellationToken: timeout.Token);
            Assert.True(result.Operation.Success);
            Assert.Equal((ushort)0x1234, Assert.Single(result.Operation.ReadData));
        }
        Assert.NotNull(temporaryId);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(session.IsCompleted);
        Assert.Equal(InventoryRuntimeState.Running, session.State);
        Assert.Equal(2, resources.AccessSpecs.Length);
        Assert.Equal(AccessSpecState.Active, resources.AccessSpecs.Single(item => item.AccessSpecID == access.AccessSpecID).CurrentState);
        Assert.Equal(AccessSpecState.Disabled, resources.AccessSpecs.Single(item => item.AccessSpecID == 600).CurrentState);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            item => item is V101.ADD_ROSPEC or V101.STOP_ROSPEC or V101.START_ROSPEC or V101.DISABLE_ROSPEC or V101.DELETE_ROSPEC);
        transport.OnSendAsync = responder;
        await session.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task PlanTagAccess_RejectsEnabledFiniteAccessWithoutMutation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        }, timeout.Token);
        // A deliberately caller-authored finite operation, not ordinary attached data.
        var finite = Assert.IsType<AccessSpec>(Assert.Single(plan.AccessSpecs)) with
        {
            AccessSpecStopTrigger = new AccessSpecStopTrigger(AccessSpecStopTriggerType.Operation_Count, 1),
        };
        plan = plan with { AccessSpecs = [finite] };
        await using var session = await reader.StartInventoryPlanAsync(plan, timeout.Token);
        var claim = reader.AppliedInventory;
        int before = transport.SentFrames.Count;
        var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() =>
            reader.ReadTagMemoryAsync(new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
                cancellationToken: timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.FiniteAccessSpec, resourceConflict.Reason);
        Assert.All(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            item => Assert.True(item is V101.GET_ROSPECS or V101.GET_ACCESSSPECS));
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(session.IsCompleted);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultiAccessPlan_DeploysObservesAndCleansEveryDefinition(bool retain)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        }, timeout.Token);
        var access = Assert.IsType<AccessSpec>(Assert.Single(plan.AccessSpecs));
        plan = plan with { AccessSpecs = [access, access with { AccessSpecID = 600 }] };
        var session = await reader.StartInventoryPlanAsync(plan,
            retain ? InventoryResourceLifetime.RetainOnStop : InventoryResourceLifetime.RemoveOnStop, timeout.Token);
        var claim = reader.AppliedInventory;
        Assert.Equal(2, resources.AccessSpecs.Length);
        Assert.All(resources.AccessSpecs, item => Assert.Equal(AccessSpecState.Active, item.CurrentState));
        var observed = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.True(observed.HasManagedInventory);
        Assert.False(observed.HasForeignResources);
        Assert.False(observed.HasManagedAccessStateMismatch);
        resources.Track(new V101.DISABLE_ACCESSSPEC(0, 600));
        observed = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.True(observed.HasManagedInventory);
        Assert.True(observed.HasManagedAccessStateMismatch);
        Assert.Same(claim, reader.AppliedInventory);
        await session.StopAsync(timeout.Token);
        if (retain)
        {
            Assert.All(resources.AccessSpecs, item => Assert.Equal(AccessSpecState.Disabled, item.CurrentState));
            var next = await reader.StartPreparedInventoryAsync(timeout.Token);
            Assert.Same(claim, reader.AppliedInventory);
            Assert.All(resources.AccessSpecs, item => Assert.Equal(AccessSpecState.Active, item.CurrentState));
            await next.StopAsync(timeout.Token);
            await reader.ClearInventoryPlanAsync(timeout.Token);
        }
        Assert.Empty(resources.AccessSpecs);
        Assert.Empty(resources.RoSpecs);
        Assert.Null(reader.AppliedInventory);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ClearSettings_RejectsRoDefinitionChangedDuringCleanup(int changeAtQuery)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        int queries = 0;
        transport.OnSendAsync = (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.GET_ROSPECS && ++queries == changeAtQuery)
            {
                var existing = Assert.Single(resources.RoSpecs);
                resources.Track(new V101.ADD_ROSPEC(0, existing with { Priority = 3 }));
            }
            return responder(frame, token);
        };
        int before = transport.SentFrames.Count;
        var conflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.ClearInventorySettingsAsync(timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.DefinitionChanged, conflict.Reason);
        Assert.Equal((byte)3, Assert.Single(resources.RoSpecs).Priority);
        var sent = transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)).ToArray();
        Assert.DoesNotContain(sent, message => message is V101.DELETE_ROSPEC or V101.DISABLE_ROSPEC);
        if (changeAtQuery == 2) { Assert.DoesNotContain(sent, message => message is V101.STOP_ROSPEC); }
        Assert.True(session.IsCompleted);
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
    }

    [Fact]
    public async Task ClearSettings_RejectsAccessDefinitionChangedBeforeDelete()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.StartInventoryAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        }, timeout.Token);
        int queries = 0;
        transport.OnSendAsync = (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.GET_ACCESSSPECS && ++queries == 3)
            {
                var existing = Assert.Single(resources.AccessSpecs);
                resources.Track(new V101.ADD_ACCESSSPEC(0, existing with { AntennaID = 1 }));
            }
            return responder(frame, token);
        };
        int before = transport.SentFrames.Count;
        var conflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.ClearInventorySettingsAsync(timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.DefinitionChanged, conflict.Reason);
        Assert.Equal((ushort)1, Assert.Single(resources.AccessSpecs).AntennaID);
        Assert.Single(resources.RoSpecs);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.DELETE_ACCESSSPEC or V101.DELETE_ROSPEC);
        Assert.Null(reader.AppliedInventory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replacement_RejectsDefinitionChangeAfterPreflight(bool plan)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.PrepareInventoryAsync(new InventorySettings(), timeout.Token);
        var compiled = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        int queries = 0;
        transport.OnSendAsync = (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.GET_ACCESSSPECS && ++queries == 1)
            {
                var old = Assert.Single(resources.RoSpecs);
                resources.Track(new V101.ADD_ROSPEC(0, old with { Priority = 3 }));
            }
            return responder(frame, token);
        };
        int before = transport.SentFrames.Count;
        var error = await Assert.ThrowsAsync<LlrpResourceConflictException>(async () =>
        {
            if (plan) { await reader.StartInventoryPlanAsync(compiled, timeout.Token); }
            else { await reader.PrepareInventoryAsync(new InventorySettings(), timeout.Token); }
        });
        Assert.Equal(LlrpResourceConflictReason.DefinitionChanged, error.Reason);
        Assert.Equal((byte)3, Assert.Single(resources.RoSpecs).Priority);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.STOP_ROSPEC or V101.DISABLE_ROSPEC or V101.DELETE_ROSPEC or V101.ADD_ROSPEC);
        Assert.Null(reader.AppliedInventory);
    }

    [Fact]
    public async Task TemporaryAccess_RejectsDefinitionReplacementAfterDisable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = new CancellationTokenSource();
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.StartAsync(new InventorySettings(), timeout.Token);
        var enabled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        uint id = 0;
        transport.OnSendAsync = async (frame, token) =>
        {
            var message = Registry.DecodeMessage(frame.Span);
            await responder(frame, token);
            if (message is V101.ENABLE_ACCESSSPEC enable)
            {
                id = enable.AccessSpecID;
                enabled.TrySetResult();
            }
            if (message is V101.DISABLE_ACCESSSPEC disable && disable.AccessSpecID == id)
            {
                var old = Assert.Single(resources.AccessSpecs);
                resources.Track(new V101.ADD_ACCESSSPEC(0, old with { AntennaID = 1 }));
            }
        };
        var task = reader.ExecuteTagAccessAsync(new ReadTagRequest
        {
            Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1,
        }, cancellationToken: cancel.Token);
        await enabled.Task.WaitAsync(timeout.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal((ushort)1, Assert.Single(resources.AccessSpecs).AntennaID);
        Assert.DoesNotContain(transport.SentFrames.Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.DELETE_ACCESSSPEC delete && delete.AccessSpecID == id);
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
    }

    [Theory]
    [InlineData(false, "ro")]
    [InlineData(false, "access")]
    [InlineData(false, "start")]
    [InlineData(true, "ro")]
    [InlineData(true, "access")]
    [InlineData(true, "start")]
    public async Task Deployment_AppliedButUnacknowledgedMutationRollsBackOnlyAcknowledgedGraph(bool plan, string phase)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        };
        var compiled = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        transport.OnSendAsync = (frame, token) =>
        {
            var message = Registry.DecodeMessage(frame.Span);
            bool lose = phase switch
            {
                "ro" => message is V101.ADD_ROSPEC,
                "access" => message is V101.ADD_ACCESSSPEC,
                "start" => message is V101.START_ROSPEC,
                _ => false,
            };
            if (lose)
            {
                // The reader executes the mutation, but the response never arrives.
                resources.Track(message);
                cancel.Cancel();
                return ValueTask.CompletedTask;
            }
            return responder(frame, token);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            if (plan) { await reader.StartInventoryPlanAsync(compiled, cancel.Token); }
            else { await reader.StartInventoryAsync(settings, cancel.Token); }
        });
        var sent = transport.SentFrames.Select(frame => Registry.DecodeMessage(frame)).ToArray();
        Assert.DoesNotContain(sent, message => message is V101.DELETE_ROSPEC { ROSpecID: 0 }
            or V101.DELETE_ACCESSSPEC { AccessSpecID: 0 });
        if (phase == "ro")
        {
            Assert.Single(resources.RoSpecs);
            Assert.Empty(resources.AccessSpecs);
            Assert.Empty(sent.OfType<V101.DELETE_ROSPEC>());
        }
        else if (phase == "access")
        {
            Assert.Equal(ROSpecState.Disabled, Assert.Single(resources.RoSpecs).CurrentState);
            Assert.Single(resources.AccessSpecs);
            Assert.Empty(sent.OfType<V101.DELETE_ACCESSSPEC>());
            Assert.Empty(sent.OfType<V101.DELETE_ROSPEC>());
        }
        else
        {
            Assert.Empty(resources.RoSpecs);
            Assert.Empty(resources.AccessSpecs);
            Assert.Single(sent.OfType<V101.DELETE_ROSPEC>());
            Assert.Single(sent.OfType<V101.DELETE_ACCESSSPEC>());
        }
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        if (plan) { await reader.ReleaseInventoryPlanAsync(timeout.Token); }
    }

    [Fact]
    public async Task MultiAccessPlan_RollsBackAcknowledgedResourcesOnly()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        }, timeout.Token);
        var access = Assert.IsType<AccessSpec>(Assert.Single(plan.AccessSpecs));
        plan = plan with { AccessSpecs = [access, access with { AccessSpecID = 600 }] };
        transport.OnSendAsync = (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.ADD_ACCESSSPEC { AccessSpec.AccessSpecID: 600 } add)
            {
                // Simulate an ID becoming occupied by another client during deployment.
                resources.Track(new V101.ADD_ACCESSSPEC(0, add.AccessSpec));
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.ADD_ACCESSSPEC_RESPONSE(add.MessageId, new LLRPStatus(StatusCode.M_FieldError, string.Empty, null, null))));
                return ValueTask.CompletedTask;
            }
            return responder(frame, token);
        };
        int before = transport.SentFrames.Count;
        await Assert.ThrowsAsync<LlrpReaderOperationException>(() => reader.StartInventoryPlanAsync(plan, timeout.Token));
        Assert.Equal(ROSpecState.Disabled, Assert.Single(resources.RoSpecs).CurrentState);
        Assert.Equal(600u, Assert.Single(resources.AccessSpecs).AccessSpecID);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.DELETE_ROSPEC);
        Assert.Null(reader.AppliedInventory);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.DELETE_ACCESSSPEC { AccessSpecID: 600 or 0 });
        await reader.ReleaseInventoryPlanAsync(timeout.Token);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettingsToPlan_ReplacesOnlyConfirmedStoppedGraph(bool attached)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings { AttachedData = new AttachedDataOptions { Enabled = attached, WordCount = 1 } };
        var old = await reader.StartInventoryAsync(settings, timeout.Token);
        await old.StopAsync(timeout.Token);
        var previous = reader.AppliedInventory!;
        var compiled = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        var plan = compiled with { RoSpec = Assert.IsType<ROSpec>(compiled.RoSpec) with { Priority = 3 } };
        int before = transport.SentFrames.Count;
        var session = await reader.StartInventoryPlanAsync(plan, timeout.Token);
        var claim = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        Assert.NotSame(previous, claim);
        Assert.True(claim.IsCallerAuthored);
        Assert.Null(claim.SourceSettings);
        Assert.Null(reader.DesiredSettings?.Inventory);
        Assert.Equal((byte)3, Assert.Single(resources.RoSpecs).Priority);
        Assert.Equal(attached ? 1 : 0, resources.AccessSpecs.Length);
        var sent = transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)).ToArray();
        Assert.Equal(previous.RoSpecId, Assert.Single(sent.OfType<V101.DELETE_ROSPEC>()).ROSpecID);
        if (attached)
        {
            Assert.Equal(Assert.Single(previous.AccessSpecIds), Assert.Single(sent.OfType<V101.DELETE_ACCESSSPEC>()).AccessSpecID);
        }
        else
        {
            Assert.Empty(sent.OfType<V101.DELETE_ACCESSSPEC>());
        }
        before = transport.SentFrames.Count;
        await old.StopAsync(timeout.Token);
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.False(session.IsCompleted);
        await session.StopAsync(timeout.Token);
        Assert.Empty(resources.RoSpecs);
        Assert.Empty(resources.AccessSpecs);
        await using var restored = await reader.StartInventoryAsync(settings, timeout.Token);
        Assert.False(reader.AppliedInventory!.IsCallerAuthored);
        Assert.Same(settings, restored.Settings);
    }

    [Fact]
    public async Task SettingsToPlan_PartialDeletionDoesNotDeployNewGraph()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings { AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 } };
        var old = await reader.StartInventoryAsync(settings, timeout.Token);
        await old.StopAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        transport.OnSendAsync = (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.DELETE_ROSPEC delete)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.DELETE_ROSPEC_RESPONSE(delete.MessageId, new LLRPStatus(StatusCode.M_FieldError, string.Empty, null, null))));
                return ValueTask.CompletedTask;
            }
            return responder(frame, token);
        };
        int before = transport.SentFrames.Count;
        await Assert.ThrowsAsync<LlrpReaderOperationException>(() => reader.StartInventoryPlanAsync(plan, timeout.Token));
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.ADD_ROSPEC or V101.ADD_ACCESSSPEC or V101.START_ROSPEC);
        Assert.Empty(resources.AccessSpecs);
        Assert.Equal(ROSpecState.Disabled, Assert.Single(resources.RoSpecs).CurrentState);
        Assert.True(old.IsCompleted);
        Assert.Null(reader.AppliedInventory);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        Assert.Equal(ReaderObservedState.Stale, reader.ObservedState);
        before = transport.SentFrames.Count;
        var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.StartInventoryAsync(settings, timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.ScopedPlanAuthority, resourceConflict.Reason);
        Assert.Equal(before, transport.SentFrames.Count);
        await reader.ReleaseInventoryPlanAsync(timeout.Token);
        transport.OnSendAsync = responder;
        await reader.DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll, timeout.Token);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SettingsToPlan_RejectsUnsafeReplacementWithoutMutation(int conflict)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings();
        var old = await reader.StartInventoryAsync(settings, timeout.Token);
        await old.StopAsync(timeout.Token);
        var claim = reader.AppliedInventory!;
        var ro = Assert.Single(resources.RoSpecs);
        if (conflict == 0)
        {
            resources.Track(new V101.ADD_ROSPEC(0, ro with { ROSpecID = 600 }));
        }
        else if (conflict == 1)
        {
            resources.Track(new V101.ADD_ROSPEC(0, ro with { Priority = 3 }));
        }
        else
        {
            resources.Track(new V101.ENABLE_ROSPEC(0, claim.RoSpecId));
            resources.Track(new V101.START_ROSPEC(0, claim.RoSpecId));
        }
        var plan = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        int before = transport.SentFrames.Count;
        var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.StartInventoryPlanAsync(plan, timeout.Token));
        Assert.Equal(conflict switch { 0 => LlrpResourceConflictReason.ForeignResources, 1 => LlrpResourceConflictReason.AuthorityChanged, _ => LlrpResourceConflictReason.ResourceNotDisabled }, resourceConflict.Reason);
        Assert.All(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => Assert.True(message is V101.GET_ROSPECS or V101.GET_ACCESSSPECS));
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
        if (conflict == 1)
        {
            Assert.Null(reader.AppliedInventory);
        }
        else
        {
            Assert.Same(claim, reader.AppliedInventory);
        }
    }
    [Theory]
    [InlineData(InventoryStartTriggerType.Immediate, false)]
    [InlineData(InventoryStartTriggerType.Immediate, true)]
    [InlineData(InventoryStartTriggerType.Periodic, false)]
    [InlineData(InventoryStartTriggerType.Periodic, true)]
    [InlineData(InventoryStartTriggerType.Gpi, false)]
    [InlineData(InventoryStartTriggerType.Gpi, true)]
    public async Task TriggeredPlan_UsesWireTriggerAndPreservesLifecycle(InventoryStartTriggerType trigger, bool retain)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        var settings = new InventorySettings
        {
            StartTrigger = new InventoryStartTrigger { Type = trigger, PeriodMilliseconds = 5000, GpiPortNumber = 1, GpiState = true },
            StopTrigger = new InventoryStopTrigger { Type = InventoryStopTriggerType.Duration, DurationMilliseconds = 100 },
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        };
        var plan = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        uint messageId = 1450;
        async Task Notify(uint id, ROSpecEventType kind)
        {
            var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler<EventArgs> handler = (_, _) => processed.TrySetResult();
            reader.KeepaliveReceived += handler;
            try
            {
                var data = new ReaderEventNotificationData(new Uptime(1000), null, null,
                    new ROSpecEvent(kind, id, 0), null, null, null, null, null, null, null, null, []);
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.READER_EVENT_NOTIFICATION(messageId++, data)));
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(messageId++)));
                await processed.Task.WaitAsync(timeout.Token);
            }
            finally
            {
                reader.KeepaliveReceived -= handler;
            }
        }

        // Model Immediate starting during ENABLE, with notification before the caller receives the response.
        transport.OnSendAsync = async (frame, token) =>
        {
            await responder(frame, token);
            if (trigger == InventoryStartTriggerType.Immediate && Registry.DecodeMessage(frame.Span) is V101.ENABLE_ROSPEC enable)
            {
                resources.Track(new V101.START_ROSPEC(0, enable.ROSpecID));
                await Notify(enable.ROSpecID, ROSpecEventType.Start_Of_ROSpec);
            }
        };

        int before = transport.SentFrames.Count;
        var session = await reader.StartInventoryPlanAsync(plan, retain ? InventoryResourceLifetime.RetainOnStop : InventoryResourceLifetime.RemoveOnStop, timeout.Token);
        var claim = reader.AppliedInventory;
        Assert.NotNull(claim);
        Assert.Null(session.Settings);
        Assert.Equal(trigger == InventoryStartTriggerType.Immediate ? InventoryRuntimeState.Running : InventoryRuntimeState.Enabled, session.State);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        var sent = transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)).ToList();
        Assert.DoesNotContain(sent, item => item is V101.START_ROSPEC);
        Assert.True(sent.FindIndex(item => item is V101.ENABLE_ACCESSSPEC) < sent.FindIndex(item => item is V101.ENABLE_ROSPEC));
        if (trigger != InventoryStartTriggerType.Immediate)
        {
            resources.Track(new V101.START_ROSPEC(0, session.RoSpecId));
            await Notify(session.RoSpecId, ROSpecEventType.Start_Of_ROSpec);
        }
        Assert.Equal(InventoryRuntimeState.Running, session.State);
        resources.EndExecution(session.RoSpecId);
        await Notify(session.RoSpecId, ROSpecEventType.End_Of_ROSpec);
        await reader.ObserveResourcesAsync(timeout.Token);
        Assert.False(session.IsCompleted);
        Assert.Equal(InventoryRuntimeState.Enabled, session.State);
        Assert.Equal(trigger == InventoryStartTriggerType.Immediate ? ReaderOperationState.Idle : ReaderOperationState.Inventorying, reader.OperationState);
        Assert.Same(claim, reader.AppliedInventory);
        await session.StopAsync(timeout.Token);
        if (retain)
        {
            before = transport.SentFrames.Count;
            var next = await reader.StartPreparedInventoryAsync(timeout.Token);
            Assert.Same(claim, reader.AppliedInventory);
            Assert.Equal(trigger == InventoryStartTriggerType.Immediate ? InventoryRuntimeState.Running : InventoryRuntimeState.Enabled, next.State);
            sent = transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)).ToList();
            Assert.DoesNotContain(sent, item => item is V101.START_ROSPEC or V101.ADD_ROSPEC);
            Assert.True(sent.FindIndex(item => item is V101.ENABLE_ACCESSSPEC) < sent.FindIndex(item => item is V101.ENABLE_ROSPEC));
            await next.StopAsync(timeout.Token);
            await reader.ClearInventoryPlanAsync(timeout.Token);
        }
        Assert.Empty(resources.RoSpecs);
        Assert.Empty(resources.AccessSpecs);
        Assert.Null(reader.AppliedInventory);
    }
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    [InlineData(true, 2)]
    public async Task TriggeredInventory_ObservationsPreserveArmedSession(bool gpi, int query)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        transport.OnSendAsync = async (frame, token) =>
        {
            var header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == V101.GET_READER_CONFIG.MessageType)
            {
                transport.EnqueueFrame(LlrpTestFrames.GetReaderConfigResponseFrame(header.MessageId));
                return;
            }
            await responder(frame, token);
        };
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings
        {
            StartTrigger = gpi
                ? new InventoryStartTrigger { Type = InventoryStartTriggerType.Gpi, GpiPortNumber = 1, GpiState = true }
                : new InventoryStartTrigger { Type = InventoryStartTriggerType.Periodic, PeriodMilliseconds = 5000 },
            StopTrigger = new InventoryStopTrigger { Type = InventoryStopTriggerType.Duration, DurationMilliseconds = 100 },
        };
        await using var session = await reader.StartInventoryAsync(settings, timeout.Token);
        var claim = reader.AppliedInventory;
        uint messageId = 950;
        async Task Observe()
        {
            switch (query)
            {
                case 0: await reader.QuerySettingsAsync(timeout.Token); break;
                default: await reader.ObserveResourcesAsync(timeout.Token); break;
            }
            Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        }
        async Task Notify(ROSpecEventType kind)
        {
            var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler<EventArgs> handler = (_, _) => processed.TrySetResult();
            reader.KeepaliveReceived += handler;
            try
            {
                var data = new ReaderEventNotificationData(new Uptime(1000), null, null,
                    new ROSpecEvent(kind, session.RoSpecId, 0),
                    null, null, null, null, null, null, null, null, []);
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.READER_EVENT_NOTIFICATION(messageId++, data)));
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(messageId++)));
                await processed.Task.WaitAsync(timeout.Token);
            }
            finally
            {
                reader.KeepaliveReceived -= handler;
            }
        }
        void AssertArmed()
        {
            Assert.Equal(InventoryRuntimeState.Enabled, session.State);
            Assert.False(session.IsCompleted);
            Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
            Assert.Equal(ReaderResourceMode.HighLevelRunning, reader.ResourceMode);
            Assert.Same(claim, reader.AppliedInventory);
        }
        await Observe();
        AssertArmed();
        for (int i = 0; i < 2; i++)
        {
            resources.Track(new V101.START_ROSPEC(0, session.RoSpecId));
            await Notify(ROSpecEventType.Start_Of_ROSpec);
            Assert.Equal(InventoryRuntimeState.Running, session.State);
            resources.EndExecution(session.RoSpecId);
            await Notify(ROSpecEventType.End_Of_ROSpec);
            await Observe();
            AssertArmed();
        }
        // External runtime change, with no execution notification.
        resources.Track(new V101.DISABLE_ROSPEC(0, session.RoSpecId));
        await Observe();
        Assert.True(session.IsCompleted);
        Assert.Equal(InventoryRuntimeState.Disabled, session.State);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.Same(settings, reader.AppliedInventory?.SourceSettings);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndedSettingsInventory_ExplicitStopDisablesInactiveGraph(bool preempted)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var session = await reader.StartInventoryAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        }, timeout.Token);
        var claim = reader.AppliedInventory;
        resources.EndExecution(session.RoSpecId);
        var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.KeepaliveReceived += (_, _) => processed.TrySetResult();
        var data = new ReaderEventNotificationData(new Uptime(1000), null, null,
            new ROSpecEvent(preempted ? ROSpecEventType.Preemption_Of_ROSpec : ROSpecEventType.End_Of_ROSpec,
                session.RoSpecId, preempted ? 77u : 0u),
            null, null, null, null, null, null, null, null, []);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.READER_EVENT_NOTIFICATION(941, data)));
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(942)));
        await processed.Task.WaitAsync(timeout.Token);
        Assert.Equal(InventoryRuntimeState.Enabled, session.State);
        Assert.True(session.IsCompleted);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Same(claim, reader.AppliedInventory);
        int before = transport.SentFrames.Count;
        await reader.StopInventoryAsync(timeout.Token);
        Assert.Equal(ROSpecState.Disabled, Assert.Single(resources.RoSpecs).CurrentState);
        Assert.Equal(AccessSpecState.Disabled, Assert.Single(resources.AccessSpecs).CurrentState);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.STOP_ROSPEC);
        await using var restarted = await reader.StartPreparedInventoryAsync(timeout.Token);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.Equal(InventoryRuntimeState.Running, restarted.State);
        await restarted.StopAsync(timeout.Token);
    }
    [Fact]
    public async Task ManagedRoSpecEndEvent_StopsCompatibilityInventoryWithoutSession()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.StartAsync(new InventorySettings(), timeout.Token);

        var eventData = new ReaderEventNotificationData(
            new Uptime(1000), null, null,
            new ROSpecEvent(ROSpecEventType.End_Of_ROSpec, 14150, 0),
            null, null, null, null, null, null, null, null, []);
        transport.EnqueueFrame(Registry.EncodeMessage(
            LlrpProtocolVersion.Version101,
            new V101.READER_EVENT_NOTIFICATION(101, eventData)));

        await Task.Delay(50, timeout.Token);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        Assert.NotNull(reader.AppliedInventory?.SourceSettings);
    }

    [Fact]
    public async Task InventorySession_AcceptsReportsWithoutRoSpecId_WhenManagedInventoryIsRunning()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        InventorySession session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        await using var sessionLifetime = session;
        await using IAsyncEnumerator<TagReport> reports = session.ReadReportsAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);

        // ROReportSpec may omit ROSpecID. This must still route to the only SDK-owned
        // high-level session while the resource domain is exclusive.
        transport.EnqueueFrame(Registry.EncodeMessage(
            LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(
                301,
                TagReportDataItems: [CreateTagReportData(null)],
                RFSurveyReportDataItems: [],
                CustomItems: [])));

        Assert.True(await reports.MoveNextAsync().AsTask().WaitAsync(timeout.Token));
        Assert.Equal("E28011910000000000000001", Convert.ToHexString(reports.Current.ElectronicProductCode.Span));
        Assert.Equal(14150U, session.RoSpecId);
    }

    [Fact]
    public async Task StartAsync_WithAttachedData_ManagesStandardReadAccessSpecLifecycle()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.StartAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions
            {
                Enabled = true,
                MemoryBank = 2,
                WordPointer = 0,
                WordCount = 6,
                AccessPassword = "00000000",
            },
        }, timeout.Token);
        await reader.StopInventoryAsync(timeout.Token);

        ILlrpMessage[] requests = transport.SentFrames
            .Select(frame => Registry.DecodeMessage(frame))
            .ToArray();
        var addAccessSpec = Assert.IsType<V101.ADD_ACCESSSPEC>(requests.Single(message => message is V101.ADD_ACCESSSPEC));
        var accessSpec = Assert.IsType<AccessSpec>(addAccessSpec.AccessSpec);
        Assert.Equal((uint)14150, accessSpec.ROSpecID);
        var command = Assert.IsType<AccessCommand>(accessSpec.AccessCommand);
        var read = Assert.IsType<C1G2Read>(Assert.Single(command.AccessCommandOpSpecItems));
        Assert.Equal((byte)2, read.MB);
        Assert.Equal((ushort)6, read.WordCount);

        uint accessSpecId = accessSpec.AccessSpecID;
        Assert.Contains(requests, message => message is V101.ENABLE_ACCESSSPEC enable && enable.AccessSpecID == accessSpecId);
        Assert.Contains(requests, message => message is V101.DISABLE_ACCESSSPEC disable && disable.AccessSpecID == accessSpecId);
        Assert.DoesNotContain(requests, message => message is V101.DELETE_ACCESSSPEC delete && delete.AccessSpecID == 0);
        Assert.DoesNotContain(requests, message => message is V101.DELETE_ROSPEC delete && delete.ROSpecID == 0);
        Assert.Contains(requests, message => message is V101.START_ROSPEC start && start.ROSpecID == 14150);

        await reader.ClearInventorySettingsAsync(timeout.Token);
        requests = transport.SentFrames.Select(frame => Registry.DecodeMessage(frame)).ToArray();
        Assert.Contains(requests, message => message is V101.DELETE_ACCESSSPEC delete && delete.AccessSpecID == accessSpecId);
        Assert.Contains(requests, message => message is V101.DELETE_ROSPEC delete && delete.ROSpecID == 14150);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainedDeployment_RestartsWithoutRebuildingGraph(bool plan)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings { AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 } };
        var graph = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        var ro = Assert.IsType<ROSpec>(graph.RoSpec);
        graph = graph with { RoSpec = ro with { Priority = 3 } };
        await using var first = plan
            ? await reader.StartInventoryPlanAsync(graph, InventoryResourceLifetime.RetainOnStop, timeout.Token)
            : await reader.StartInventoryAsync(settings, timeout.Token);
        var claim = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        int before = transport.SentFrames.Count;
        await first.StopAsync(timeout.Token);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.Equal(ROSpecState.Disabled, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).CurrentState);
        Assert.Equal(AccessSpecState.Disabled, Assert.IsType<AccessSpec>(Assert.Single(await reader.AccessSpecs.GetAllAsync(timeout.Token))).CurrentState);
        await using var next = await reader.StartPreparedInventoryAsync(timeout.Token);
        await first.StopAsync(timeout.Token);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.Equal(InventoryRuntimeState.Running, next.State);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        Assert.Equal(plan ? (byte)3 : (byte)0, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).Priority);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.ADD_ROSPEC or V101.ADD_ACCESSSPEC or V101.DELETE_ROSPEC or V101.DELETE_ACCESSSPEC);
        await next.StopAsync(timeout.Token);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedDeployment_RollsBackConfirmedResources(bool plan)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings { AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 } };
        var graph = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
        transport.OnSendAsync = async (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.START_ROSPEC start)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.START_ROSPEC_RESPONSE(start.MessageId,
                        new LLRPStatus(StatusCode.M_FieldError, "Start refused", null, null))));
                return;
            }
            await responder(frame, token);
        };
        var failure = await Assert.ThrowsAsync<LlrpReaderOperationException>(() => plan
            ? reader.StartInventoryPlanAsync(graph, timeout.Token)
            : reader.StartInventoryAsync(settings, timeout.Token));
        Assert.Equal("START_ROSPEC", failure.Operation);
        Assert.Empty(await reader.RoSpecs.GetAllAsync(timeout.Token));
        Assert.Empty(await reader.AccessSpecs.GetAllAsync(timeout.Token));
        Assert.Null(reader.AppliedInventory);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        if (plan)
        {
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.StartInventoryAsync(settings, timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.ScopedPlanAuthority, resourceConflict.Reason);
            await reader.ReleaseInventoryPlanAsync(timeout.Token);
        }
        transport.OnSendAsync = responder;
        await using var next = await reader.StartInventoryAsync(settings, timeout.Token);
        Assert.Equal(InventoryRuntimeState.Running, next.State);
        await next.StopAsync(timeout.Token);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedReplacement_PreservesConfirmedInventory(bool apply)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings { Session = 2 };
        await using var session = await reader.StartInventoryAsync(settings, timeout.Token);
        if (!apply)
        {
            await session.StopAsync(timeout.Token);
        }
        var applied = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        var previousMode = reader.ResourceMode;
        var previousOperation = reader.OperationState;
        var next = new InventorySettings { AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 } };
        var plan = await reader.CompileInventoryPlanAsync(next, timeout.Token);
        var foreign = Assert.IsType<AccessSpec>(Assert.Single(plan.AccessSpecs)) with { ROSpecID = 77 };
        transport.OnSendAsync = async (frame, token) =>
        {
            var message = Registry.DecodeMessage(frame.Span);
            if (message is V101.GET_ACCESSSPECS get)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.GET_ACCESSSPECS_RESPONSE(get.MessageId,
                        new LLRPStatus(StatusCode.M_Success, string.Empty, null, null), [foreign])));
                return;
            }
            await responder(frame, token);
        };
        int before = transport.SentFrames.Count;
        if (apply)
        {
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() =>
                reader.ApplySettingsAsync(new ReaderSettings { Inventory = next }, timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.IdInUse, resourceConflict.Reason);
        }
        else
        {
            var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.StartInventoryAsync(next, timeout.Token));
            Assert.Equal(LlrpResourceConflictReason.IdInUse, resourceConflict.Reason);
        }
        Assert.Same(applied, reader.AppliedInventory);
        Assert.Same(settings, reader.AppliedInventory?.SourceSettings);
        Assert.Same(next, reader.DesiredSettings!.Inventory);
        Assert.Equal(previousMode, reader.ResourceMode);
        Assert.Equal(previousOperation, reader.OperationState);
        Assert.Equal(!apply, session.IsCompleted);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        Assert.All(transport.SentFrames.Skip(before), frame =>
            Assert.Contains(LlrpMessageHeader.Decode(frame).MessageType,
                new[] { V101.GET_ROSPECS.MessageType, V101.GET_ACCESSSPECS.MessageType }));
        transport.OnSendAsync = responder;
        if (apply)
        {
            await session.StopAsync(timeout.Token);
        }
    }
    [Fact]
    public async Task AppliedSourceSettings_DisappearWhenAuthorityIsRevoked()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings { Session = 2 };
        await using var session = await reader.StartInventoryAsync(settings, timeout.Token);
        Assert.Same(settings, reader.AppliedInventory?.SourceSettings);
        await session.StopAsync(timeout.Token);
        Assert.Same(settings, reader.AppliedInventory?.SourceSettings);

        // No explicit resource observation is needed to discard the old source.
        await reader.RoSpecs.DeleteAsync(session.RoSpecId, timeout.Token);
        Assert.Null(reader.AppliedInventory);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
    }

    [Fact]
    public async Task ObservationOnlyAttachment_DetachesWithoutDeviceCommandsAndRoutesAccessReports()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        }, timeout.Token);
        var ro = Assert.IsType<ROSpec>(plan.RoSpec) with { ROSpecID = 600 };
        var access = Assert.IsType<AccessSpec>(Assert.Single(plan.AccessSpecs)) with { ROSpecID = 600, AccessSpecID = 601 };
        await reader.RoSpecs.AddAsync(ro, timeout.Token);
        await reader.AccessSpecs.AddAsync(access, timeout.Token);
        await reader.RoSpecs.EnableAsync(600, timeout.Token);
        await reader.AccessSpecs.EnableAsync(601, timeout.Token);
        await reader.RoSpecs.StartAsync(600, timeout.Token);
        int before = transport.SentFrames.Count;
        var session = await reader.AttachInventoryAsync(600, timeout.Token);
        Assert.Equal(InventorySessionMode.ObservationOnly, session.Mode);
        Assert.Equal(600u, session.RoSpecId);
        Assert.Equal(601u, Assert.Single(session.AccessSpecIds));
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        Assert.All(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            item => Assert.True(item is V101.GET_ROSPECS or V101.GET_ACCESSSPECS));

        await using var reports = session.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        var next = reports.MoveNextAsync().AsTask();
        var wrong = CreateTagReportData(602) with { ROSpecID = new ROSpecID(999) };
        var correct = CreateTagReportData(601) with { ROSpecID = new ROSpecID(600) };
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(1700, [wrong, correct], [], [])));
        Assert.True(await next.WaitAsync(timeout.Token));
        Assert.Equal(600u, reports.Current.RoSpecId);
        Assert.Equal(601u, reports.Current.AccessSpecId);

        before = transport.SentFrames.Count;
        await session.DisposeAsync();
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.True(session.IsCompleted);
        Assert.Equal(InventoryRuntimeState.Running, session.State);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ROSpecState.Active, Assert.Single(resources.RoSpecs).CurrentState);
        Assert.Equal(AccessSpecState.Active, Assert.Single(resources.AccessSpecs).CurrentState);
        Assert.False(await reports.MoveNextAsync());
        await reader.RoSpecs.StopAsync(600, timeout.Token);
    }

    [Fact]
    public async Task ExecutionControlAttachment_RejectsConfirmedSettingsBeforeMutation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        await session.StopAsync(timeout.Token);
        var claim = reader.AppliedInventory;
        int before = transport.SentFrames.Count;
        var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() => reader.StartExistingRoSpecAsync(session.RoSpecId, timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.ConfirmedDeploymentExists, resourceConflict.Reason);
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.Same(claim, reader.AppliedInventory);
        await using var restarted = await reader.StartPreparedInventoryAsync(timeout.Token);
        Assert.Same(claim, reader.AppliedInventory);
    }

    [Theory]
    [InlineData(InventoryStartTriggerType.Immediate)]
    [InlineData(InventoryStartTriggerType.Periodic)]
    [InlineData(InventoryStartTriggerType.Gpi)]
    public async Task ExecutionControlAttachment_DoesNotOverrideAutomaticTrigger(InventoryStartTriggerType trigger)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings
        {
            StartTrigger = new InventoryStartTrigger { Type = trigger, PeriodMilliseconds = 1000, GpiPortNumber = 1, GpiState = true },
        }, timeout.Token);
        int before = transport.SentFrames.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.StartExistingRoSpecAsync(600, timeout.Token));
        Assert.All(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => Assert.True(message is V101.GET_ROSPECS or V101.GET_ACCESSSPECS));
        Assert.Null(reader.AppliedInventory);
    }
    [Fact]
    public async Task ObservationOnlyAttachment_RejectsInactiveAndEndsOnDefinitionChange()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings(), timeout.Token);
        int before = transport.SentFrames.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.AttachInventoryAsync(600, timeout.Token));
        Assert.All(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            item => Assert.True(item is V101.GET_ROSPECS or V101.GET_ACCESSSPECS));
        await reader.RoSpecs.EnableAsync(600, timeout.Token);
        await reader.RoSpecs.StartAsync(600, timeout.Token);
        var session = await reader.AttachInventoryAsync(600, timeout.Token);
        resources.Track(new V101.ADD_ROSPEC(0, Assert.Single(resources.RoSpecs) with { Priority = 3 }));
        await reader.ObserveResourcesAsync(timeout.Token);
        Assert.True(session.IsCompleted);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        before = transport.SentFrames.Count;
        await session.StopAsync(timeout.Token);
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.Equal(ROSpecState.Active, Assert.Single(resources.RoSpecs).CurrentState);
    }
    [Fact]
    public async Task AttachedSession_DoesNotInventSettingsIntent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings { Session = 2 }, timeout.Token);
        await using var session = await reader.StartExistingRoSpecAsync(600, timeout.Token);
        Assert.Null(session.Settings);
        Assert.Null(reader.AppliedInventory);
        await session.StopAsync(timeout.Token);
    }
    [Fact]
    public async Task RedeployInventory_PreserveForeignRejectsUnclaimedDefinition()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings();
        await using var old = await reader.StartInventoryAsync(settings, timeout.Token);
        await old.StopAsync(timeout.Token);
        var replacement = Assert.Single(resources.RoSpecs) with { Priority = 3 };
        await reader.RoSpecs.DeleteAsync(old.RoSpecId, timeout.Token);
        resources.Track(new V101.ADD_ROSPEC(0, replacement));
        int before = transport.SentFrames.Count;

        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
        Assert.Equal(before, transport.SentFrames.Count);
        var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() =>
            reader.RedeployInventoryAsync(ResourceTakeoverPolicy.PreserveForeign, timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.IdInUse, resourceConflict.Reason);
        Assert.All(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => Assert.True(message is V101.GET_ROSPECS or V101.GET_ACCESSSPECS));
        Assert.Equal(replacement, Assert.Single(resources.RoSpecs));
        Assert.Null(reader.AppliedInventory);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);

        resources.Track(new V101.DELETE_ROSPEC(0, old.RoSpecId));
        before = transport.SentFrames.Count;
        await using var next = await reader.RedeployInventoryAsync(ResourceTakeoverPolicy.PreserveForeign, timeout.Token);
        Assert.Same(settings, next.Settings);
        Assert.NotNull(reader.AppliedInventory);
        Assert.DoesNotContain(transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.DELETE_ROSPEC { ROSpecID: 0 } or V101.DELETE_ACCESSSPEC { AccessSpecID: 0 });
        Assert.Equal(ROSpecState.Active, Assert.Single(resources.RoSpecs).CurrentState);
        await next.StopAsync(timeout.Token);
    }

    [Theory]
    [InlineData(ResourceTakeoverPolicy.PreserveForeign)]
    [InlineData(ResourceTakeoverPolicy.ReplaceAll)]
    public async Task RedeployInventory_WithoutRetainedIntentDoesNotSendCommands(ResourceTakeoverPolicy policy)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        int before = transport.SentFrames.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.RedeployInventoryAsync(policy, timeout.Token));
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.Null(reader.AppliedInventory);
    }
    [Fact]
    public async Task StartInventory_ReplaceAllClearsExistingResourcesBeforeDeployment()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using InventorySession session = await reader.StartInventoryAsync(
            new InventorySettings(),
            ResourceTakeoverPolicy.ReplaceAll,
            timeout.Token);

        ILlrpMessage[] requests = transport.SentFrames
            .Select(frame => Registry.DecodeMessage(frame))
            .ToArray();
        int deleteAccessSpecsIndex = Array.FindIndex(
            requests,
            static message => message is V101.DELETE_ACCESSSPEC { AccessSpecID: 0 });
        int deleteRoSpecsIndex = Array.FindIndex(
            requests,
            static message => message is V101.DELETE_ROSPEC { ROSpecID: 0 });
        int addManagedRoSpecIndex = Array.FindIndex(
            requests,
            static message => message is V101.ADD_ROSPEC);

        Assert.True(deleteAccessSpecsIndex >= 0);
        Assert.True(deleteRoSpecsIndex > deleteAccessSpecsIndex);
        Assert.True(addManagedRoSpecIndex > deleteRoSpecsIndex);
        Assert.DoesNotContain(requests, static message => message is V101.STOP_ROSPEC { ROSpecID: 0 });
    }

    [Fact]
    public async Task DeleteAllResources_PartialFailureRevokesAuthority()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings { AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 } };
        var session = await reader.StartInventoryAsync(settings, timeout.Token);
        var snapshot = await reader.ObserveResourcesAsync(timeout.Token);
        transport.OnSendAsync = (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.DELETE_ROSPEC { ROSpecID: 0 } delete)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.DELETE_ROSPEC_RESPONSE(delete.MessageId, new LLRPStatus(StatusCode.M_FieldError, string.Empty, null, null))));
                return ValueTask.CompletedTask;
            }
            return responder(frame, token);
        };

        await Assert.ThrowsAsync<LlrpReaderOperationException>(() =>
            reader.DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll, timeout.Token));
        Assert.Empty(resources.AccessSpecs);
        Assert.Single(resources.RoSpecs);
        Assert.Null(reader.AppliedInventory);
        Assert.True(session.IsCompleted);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        Assert.Equal(ReaderObservedState.Stale, reader.ObservedState);
        Assert.Same(snapshot, reader.LastResourceSnapshot);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
    }

    [Fact]
    public async Task DeleteAllResources_RequiresExplicitPlanRelease()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        await using var session = await reader.StartInventoryPlanAsync(plan, timeout.Token);
        var claim = reader.AppliedInventory;
        int before = transport.SentFrames.Count;
        var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() =>
            reader.DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll, timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.ScopedPlanAuthority, resourceConflict.Reason);
        Assert.Equal(before, transport.SentFrames.Count);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(session.IsCompleted);

        await reader.ReleaseInventoryPlanAsync(timeout.Token);
        await reader.DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll, timeout.Token);
        Assert.Empty(resources.RoSpecs);
        Assert.Null(reader.AppliedInventory);
        Assert.True(session.IsCompleted);
    }
    [Fact]
    public async Task DeleteAllResources_RequiresReplaceAllAndClearsResourcesWithoutQueryingThem()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            reader.DeleteAllResourcesAsync(ResourceTakeoverPolicy.PreserveForeign, timeout.Token));
        await reader.DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll, timeout.Token);

        ILlrpMessage[] requests = transport.SentFrames
            .Select(frame => Registry.DecodeMessage(frame))
            .ToArray();
        Assert.Contains(requests, static message =>
            message is V101.DELETE_ACCESSSPEC { AccessSpecID: 0 });
        Assert.Contains(requests, static message =>
            message is V101.DELETE_ROSPEC { ROSpecID: 0 });
        Assert.DoesNotContain(requests, static message => message is V101.GET_ROSPECS);
    }

    [Fact]
    public void WriteTagRequest_UsesBlockWriteOnlyWhenCapabilityAllowsIt()
    {
        var request = new WriteTagRequest
        {
            Selection = new TagSelection
            {
                BitLength = 1,
                Mask = new byte[] { 0 },
                Data = new byte[] { 0 },
            },
            WriteData = [0x1111, 0x2222],
        };

        var blockAccessSpec = Llrp101TagAccessCompiler.Compile(1, 14150, request, useBlockWrite: true);
        var standardAccessSpec = Llrp101TagAccessCompiler.Compile(2, 14150, request, useBlockWrite: false);

        Assert.IsType<C1G2BlockWrite>(Assert.Single(blockAccessSpec.AccessCommand.AccessCommandOpSpecItems));
        Assert.IsType<C1G2Write>(Assert.Single(standardAccessSpec.AccessCommand.AccessCommandOpSpecItems));
    }

    [Fact]
    public void TagReportTranslator_ProjectsEveryStandardC1G2OperationResult()
    {
        var report = new V101.RO_ACCESS_REPORT(
            1,
            TagReportDataItems:
            [
                CreateTagReportData(null,
                    new C1G2BlockWriteOpSpecResult(C1G2BlockWriteResultType.Success, 1, 2),
                    new C1G2LockOpSpecResult(C1G2LockResultType.Success, 2),
                    new C1G2KillOpSpecResult(C1G2KillResultType.No_Response_From_Tag, 3),
                    new C1G2BlockEraseOpSpecResult(C1G2BlockEraseResultType.Success, 4)),
            ],
            RFSurveyReportDataItems: [],
            CustomItems: []);

        TagReport tag = Assert.Single(Llrp101TagReportTranslator.Translate(report)).Report;
        IReadOnlyList<TagAccessOperationResult> results = tag.AccessOperationResults!;
        Assert.Collection(
            results,
            result => { Assert.True(result.Success); Assert.Equal((ushort)2, result.WordsWritten); },
            result => { Assert.True(result.Success); Assert.Null(result.WordsWritten); },
            result => { Assert.False(result.Success); Assert.Equal("No_Response_From_Tag", result.Error); },
            result => Assert.True(result.Success));
    }

    [Fact]
    public void TagAccessSequence_CompilesOperationsIntoOneAccessSpec()
    {
        var selection = new TagSelection
        {
            BitLength = 1,
            Mask = new byte[] { 0 },
            Data = new byte[] { 0 },
        };
        AccessSpec accessSpec = Llrp101TagAccessCompiler.CompileSequence(
            9,
            14150,
            [
                new ReadTagRequest { Selection = selection, MemoryBank = TagMemoryBank.Tid, WordCount = 2 },
                new WriteTagRequest { Selection = selection, MemoryBank = TagMemoryBank.User, WriteData = [0x1234] },
            ]);

        Assert.Collection(
            accessSpec.AccessCommand.AccessCommandOpSpecItems,
            item => Assert.Equal((ushort)1, Assert.IsType<C1G2Read>(item).OpSpecID),
            item => Assert.Equal((ushort)2, Assert.IsType<C1G2Write>(item).OpSpecID));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("foreign")]
    [InlineData("duplicate")]
    public async Task ExecuteTagAccessSequenceAsync_ReusesStoppedManagedInventoryAndReturnsAllOperationResults(string badReport)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        uint? sequenceAccessSpecId = null;
        var resources = new ScriptedInventoryResources();
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            var status = new LLRPStatus(StatusCode.M_Success, string.Empty, null, null);
            resources.Track(Registry.DecodeMessage(frame.Span));
            ILlrpMessage? response = header.MessageType switch
            {
                V101.GET_ROSPECS.MessageType => new V101.GET_ROSPECS_RESPONSE(header.MessageId, status, resources.RoSpecs),
                V101.GET_ACCESSSPECS.MessageType => new V101.GET_ACCESSSPECS_RESPONSE(header.MessageId, status, resources.AccessSpecs),
                V101.ADD_ROSPEC.MessageType => new V101.ADD_ROSPEC_RESPONSE(header.MessageId, status),
                V101.ENABLE_ROSPEC.MessageType => new V101.ENABLE_ROSPEC_RESPONSE(header.MessageId, status),
                V101.START_ROSPEC.MessageType => new V101.START_ROSPEC_RESPONSE(header.MessageId, status),
                V101.DISABLE_ROSPEC.MessageType => new V101.DISABLE_ROSPEC_RESPONSE(header.MessageId, status),
                V101.STOP_ROSPEC.MessageType => new V101.STOP_ROSPEC_RESPONSE(header.MessageId, status),
                V101.DELETE_ROSPEC.MessageType => new V101.DELETE_ROSPEC_RESPONSE(header.MessageId, status),
                V101.ADD_ACCESSSPEC.MessageType => new V101.ADD_ACCESSSPEC_RESPONSE(header.MessageId, status),
                V101.ENABLE_ACCESSSPEC.MessageType => new V101.ENABLE_ACCESSSPEC_RESPONSE(header.MessageId, status),
                V101.DISABLE_ACCESSSPEC.MessageType => new V101.DISABLE_ACCESSSPEC_RESPONSE(header.MessageId, status),
                V101.DELETE_ACCESSSPEC.MessageType => new V101.DELETE_ACCESSSPEC_RESPONSE(header.MessageId, status),
                _ => null,
            };
            if (header.MessageType == V101.ADD_ACCESSSPEC.MessageType)
            {
                var add = Assert.IsType<V101.ADD_ACCESSSPEC>(Registry.DecodeMessage(frame.Span));
                sequenceAccessSpecId = add.AccessSpec.AccessSpecID;
            }
            if (response is not null)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, response));
            }
            if (header.MessageType == V101.ENABLE_ACCESSSPEC.MessageType && sequenceAccessSpecId is uint accessSpecId)
            {
                // A contradictory ROSpec or duplicate requested OpSpec result must not
                // complete the current access operation, even with the same AccessSpec ID.
                if (badReport == "foreign")
                {
                    var foreign = CreateTagReportData(accessSpecId,
                        new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, [0x9999]),
                        new C1G2WriteOpSpecResult(C1G2WriteResultType.Success, 2, 1))
                        with { ROSpecID = new ROSpecID(uint.MaxValue) };
                    transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                        new V101.RO_ACCESS_REPORT(97, [foreign], [], [])));
                }
                else if (badReport == "duplicate")
                {
                    var duplicate = CreateTagReportData(accessSpecId,
                        new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, [0x9999]),
                        new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, [0x1234]),
                        new C1G2WriteOpSpecResult(C1G2WriteResultType.Success, 2, 1));
                    transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                        new V101.RO_ACCESS_REPORT(98, [duplicate], [], [])));
                }
                var report = new V101.RO_ACCESS_REPORT(
                    99,
                    [CreateTagReportData(accessSpecId,
                        new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, [0x1234]),
                        new C1G2WriteOpSpecResult(C1G2WriteResultType.Success, 2, 1))],
                    [],
                    []);
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, report));
            }
            return ValueTask.CompletedTask;
        };

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var inventory = new InventorySettings { Session = 2, TagPopulationEstimate = 64 };
        await reader.StartAsync(inventory, timeout.Token);
        await reader.StopInventoryAsync(timeout.Token);

        TagAccessSequenceResult result = await reader.ExecuteTagAccessSequenceAsync(
            new TagAccessSequenceRequest
            {
                Operations =
                [
                    new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
                    new WriteTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.User, WriteData = [0x1234] },
                ],
            },
            cancellationToken: timeout.Token);

        Assert.Collection(
            result.Operations,
            operation => { Assert.Equal((ushort)1, operation.OpSpecID); Assert.Equal([0x1234], operation.ReadData); },
            operation => { Assert.Equal((ushort)2, operation.OpSpecID); Assert.Equal((ushort)1, operation.WordsWritten); });
        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        Assert.Same(inventory, reader.AppliedInventory?.SourceSettings);
        ILlrpMessage[] requests = transport.SentFrames.Select(frame => Registry.DecodeMessage(frame)).ToArray();
        Assert.Single(requests.OfType<V101.ADD_ROSPEC>());
        Assert.DoesNotContain(requests, static message =>
            message is V101.DELETE_ROSPEC { ROSpecID: 0 });
        Assert.DoesNotContain(requests, static message =>
            message is V101.DELETE_ACCESSSPEC { AccessSpecID: 0 });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledTagAccess_CleansTemporaryInventory(bool sequence)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = new CancellationTokenSource();
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        var enabled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.OnSendAsync = async (frame, token) =>
        {
            await responder(frame, token);
            if (Registry.DecodeMessage(frame.Span) is V101.ENABLE_ACCESSSPEC)
            {
                enabled.TrySetResult();
            }
        };
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var request = new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 };
        Task access = sequence
            ? reader.ExecuteTagAccessSequenceAsync(new TagAccessSequenceRequest { Operations = [request] }, cancellationToken: cancel.Token)
            : reader.ExecuteTagAccessAsync(request, cancellationToken: cancel.Token);
        await enabled.Task.WaitAsync(timeout.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => access);
        Assert.Empty(await reader.RoSpecs.GetAllAsync(timeout.Token));
        Assert.Empty(await reader.AccessSpecs.GetAllAsync(timeout.Token));
        Assert.Null(reader.AppliedInventory);
        Assert.Null(reader.DesiredSettings);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnconfirmedTagAccessAdd_AbsentResourceRestoresInventory(bool attached)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = new CancellationTokenSource();
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        if (attached)
        {
            await reader.StartAsync(new InventorySettings
            {
                AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
            }, timeout.Token);
        }
        var initial = reader.AppliedInventory;
        transport.OnSendAsync = async (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.ADD_ACCESSSPEC)
            {
                // No mutation and no acknowledgement: cancellation interrupts the request.
                cancel.Cancel();
                return;
            }
            await responder(frame, token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ExecuteTagAccessAsync(
            new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
            cancellationToken: cancel.Token));

        if (attached)
        {
            Assert.Same(initial, reader.AppliedInventory);
            Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
            Assert.Equal(AccessSpecState.Active, Assert.IsType<AccessSpec>(Assert.Single(await reader.AccessSpecs.GetAllAsync(timeout.Token))).CurrentState);
            await reader.StopInventoryAsync(timeout.Token);
        }
        else
        {
            Assert.Null(reader.AppliedInventory);
            Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
            Assert.Empty(await reader.RoSpecs.GetAllAsync(timeout.Token));
            Assert.Empty(await reader.AccessSpecs.GetAllAsync(timeout.Token));
        }
    }
    [Fact]
    public async Task UnconfirmedTagAccessAdd_PresentResourceIsNotDeleted()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = new CancellationTokenSource();
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        uint temporaryId = 0;
        transport.OnSendAsync = async (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.ADD_ACCESSSPEC add)
            {
                temporaryId = add.AccessSpec.AccessSpecID;
                // Apply on the reader, but cancel the caller before the acknowledgement.
                cancel.Cancel();
                await responder(frame, CancellationToken.None);
                return;
            }
            await responder(frame, token);
        };
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ExecuteTagAccessAsync(
            new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
            cancellationToken: cancel.Token));

        Assert.NotEqual(0u, temporaryId);
        var remaining = Assert.IsType<AccessSpec>(Assert.Single(await reader.AccessSpecs.GetAllAsync(timeout.Token)));
        Assert.Equal(temporaryId, remaining.AccessSpecID);
        Assert.Equal(AccessSpecState.Disabled, remaining.CurrentState);
        Assert.Equal(ROSpecState.Disabled, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).CurrentState);
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        Assert.DoesNotContain(transport.SentFrames.Select(frame => Registry.DecodeMessage(frame)),
            message => message is V101.DELETE_ACCESSSPEC delete && delete.AccessSpecID == temporaryId);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnconfirmedAttachedDataSuspend_RestoresOnlyWhenDisabled(bool applied)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = new CancellationTokenSource();
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await reader.StartAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true, WordCount = 1 },
        }, timeout.Token);
        var initial = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        int start = transport.SentFrames.Count;
        transport.OnSendAsync = async (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.DISABLE_ACCESSSPEC disable &&
                disable.AccessSpecID == initial.AccessSpecIds.Single())
            {
                cancel.Cancel();
                if (applied)
                {
                    await responder(frame, CancellationToken.None);
                }
                return;
            }
            await responder(frame, token);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ExecuteTagAccessAsync(
            new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
            cancellationToken: cancel.Token));
        Assert.Same(initial, reader.AppliedInventory);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        var attached = Assert.IsType<AccessSpec>(Assert.Single(await reader.AccessSpecs.GetAllAsync(timeout.Token)));
        Assert.Equal(AccessSpecState.Active, attached.CurrentState);
        var requests = transport.SentFrames.Skip(start).Select(frame => Registry.DecodeMessage(frame)).ToArray();
        Assert.Equal(applied ? 1 : 0, requests.OfType<V101.ENABLE_ACCESSSPEC>().Count(item => item.AccessSpecID == initial.AccessSpecIds.Single()));
        Assert.Empty(requests.OfType<V101.ADD_ACCESSSPEC>());
        transport.OnSendAsync = responder;
        await reader.StopInventoryAsync(timeout.Token);
    }
    [Fact]
    public async Task ExpertResourceWrite_FromInheritedExecutionContext_InvalidatesConfirmedDeployment()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? deferredWrite = null;
        transport.OnSendAsync = async (frame, token) =>
        {
            if (Registry.DecodeMessage(frame.Span) is V101.GET_ROSPECS && deferredWrite is null)
            {
                // A transport or extension callback can capture the ambient execution
                // context of an SDK-internal resource query and use it much later.
                deferredWrite = Task.Run(async () =>
                {
                    await release.Task.WaitAsync(timeout.Token);
                    await reader.RoSpecs.DeleteAsync(LlrpReader.ManagedInventoryRoSpecId, timeout.Token);
                }, timeout.Token);
            }
            await responder(frame, token);
        };
        var session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        Assert.NotNull(reader.AppliedInventory);
        Assert.NotNull(deferredWrite);
        release.TrySetResult();
        await deferredWrite.WaitAsync(timeout.Token);
        Assert.Null(reader.AppliedInventory);
        Assert.True(session.IsCompleted);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TagAccess_DisconnectInterruptsReportWait(bool fault)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var enabled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted)
            {
                faulted.TrySetResult();
            }
        };
        transport.OnSendAsync = async (frame, token) =>
        {
            await responder(frame, token);
            if (Registry.DecodeMessage(frame.Span) is V101.ENABLE_ACCESSSPEC)
            {
                enabled.TrySetResult();
            }
        };
        var access = reader.ExecuteTagAccessAsync(
            new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
            timeout: TimeSpan.FromMinutes(1), cancellationToken: timeout.Token);
        await enabled.Task.WaitAsync(timeout.Token);
        Task ended;
        if (fault)
        {
            transport.EnqueueFailure(new IOException("simulated connection loss"));
            ended = faulted.Task;
        }
        else
        {
            ended = reader.DisconnectAsync(timeout.Token);
        }
        await ended.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
        await Assert.ThrowsAsync<LlrpNet.Core.Session.LlrpSessionDisconnectedException>(() => access);
        Assert.Equal(fault ? ReaderConnectionState.Faulted : ReaderConnectionState.Disconnected, reader.ConnectionState);
        Assert.Equal(ReaderObservedState.Unknown, reader.ObservedState);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Null(reader.AppliedInventory);
    }
    [Fact]
    public async Task TagAccessCleanup_PrecedesQueuedInventoryStart()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = new CancellationTokenSource();
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        var enabled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.OnSendAsync = async (frame, token) =>
        {
            await responder(frame, token);
            if (Registry.DecodeMessage(frame.Span) is V101.ENABLE_ACCESSSPEC)
            {
                enabled.TrySetResult();
            }
        };
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var request = new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 };
        var access = reader.ExecuteTagAccessAsync(request, cancellationToken: cancel.Token);
        await enabled.Task.WaitAsync(timeout.Token);
        var settings = new InventorySettings { Session = 2 };
        var next = reader.StartInventoryAsync(settings, timeout.Token);
        Assert.False(next.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => access);
        await using var session = await next;
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
        Assert.NotNull(reader.AppliedInventory);
        var requests = transport.SentFrames.Select(frame => Registry.DecodeMessage(frame)).ToArray();
        int firstDelete = Array.FindIndex(requests, message => message is V101.DELETE_ROSPEC);
        int lastAdd = Array.FindLastIndex(requests, message => message is V101.ADD_ROSPEC);
        Assert.True(firstDelete >= 0 && firstDelete < lastAdd);
        Assert.DoesNotContain(requests.Skip(lastAdd + 1), message => message is V101.STOP_ROSPEC or V101.DELETE_ROSPEC);
        Assert.Empty(await reader.AccessSpecs.GetAllAsync(timeout.Token));
        await session.StopAsync(timeout.Token);
    }
    [Fact]
    public async Task ExecuteTagAccessSequence_RejectsAdvertisedOpSpecLimitBeforeResourceMutation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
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
                    MaxNumSpecsPerROSpec: 1,
                    MaxNumInventoryParameterSpecsPerAISpec: 1,
                    MaxNumAccessSpecs: 1,
                    MaxNumOpSpecsPerAccessSpec: 1),
                maxNumSelectFiltersPerQuery: 1),
        };
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        LlrpResourceCapacityException exception = await Assert.ThrowsAsync<LlrpResourceCapacityException>(() =>
            reader.ExecuteTagAccessSequenceAsync(
                new TagAccessSequenceRequest
                {
                    Operations =
                    [
                        new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
                        new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.User, WordCount = 1 },
                    ],
                },
                cancellationToken: timeout.Token));

        Assert.Equal("OpSpec", exception.ResourceType);
        Assert.Equal((uint)1, exception.Limit);
        Assert.DoesNotContain(
            transport.SentFrames,
            static frame => LlrpMessageHeader.Decode(frame).MessageType is V101.ADD_ROSPEC.MessageType or V101.ADD_ACCESSSPEC.MessageType);
    }

    [Fact]
    public async Task ExecuteTagAccess_RejectsZeroAccessSpecCapacityBeforeCreatingInventory()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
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
                    MaxNumSpecsPerROSpec: 1,
                    MaxNumInventoryParameterSpecsPerAISpec: 1,
                    MaxNumAccessSpecs: 0,
                    MaxNumOpSpecsPerAccessSpec: 1),
                maxNumSelectFiltersPerQuery: 1),
        };
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            if (header.MessageType == V101.GET_ACCESSSPECS.MessageType)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(
                    LlrpProtocolVersion.Version101,
                    new V101.GET_ACCESSSPECS_RESPONSE(
                        header.MessageId,
                        new LLRPStatus(StatusCode.M_Success, string.Empty, null, null),
                        [])));
            }
            return ValueTask.CompletedTask;
        };
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        LlrpResourceCapacityException exception = await Assert.ThrowsAsync<LlrpResourceCapacityException>(() =>
            reader.ExecuteTagAccessAsync(
                new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
                cancellationToken: timeout.Token));

        Assert.Equal("AccessSpec", exception.ResourceType);
        Assert.Equal((uint)0, exception.Limit);
        Assert.DoesNotContain(
            transport.SentFrames,
            static frame => LlrpMessageHeader.Decode(frame).MessageType is V101.ADD_ROSPEC.MessageType or V101.ADD_ACCESSSPEC.MessageType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TagAccess_EnablesTemporaryAccessSpecBeforeStartingInventory(bool stoppedManagedInventory)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        var resources = ConfigureManagementSuccessResponses(transport);
        var responder = transport.OnSendAsync!;
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        if (stoppedManagedInventory)
        {
            await reader.StartAsync(new InventorySettings(), timeout.Token);
            await reader.StopInventoryAsync(timeout.Token);
        }
        int before = transport.SentFrames.Count;
        uint? temporaryId = null;
        transport.OnSendAsync = async (frame, token) =>
        {
            var message = Registry.DecodeMessage(frame.Span);
            await responder(frame, token);
            if (message is V101.ADD_ACCESSSPEC add)
            {
                temporaryId = add.AccessSpec.AccessSpecID;
            }
            if (message is V101.ENABLE_ACCESSSPEC && temporaryId is uint accessSpecId)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
                    new V101.RO_ACCESS_REPORT(1910,
                        [CreateTagReportData(accessSpecId, new C1G2ReadOpSpecResult(C1G2ReadResultType.Success, 1, [0x1234]))], [], [])));
            }
        };
        TagAccessResult result = await reader.ReadTagMemoryAsync(
            new ReadTagRequest { Selection = MatchAllSelection(), MemoryBank = TagMemoryBank.Tid, WordCount = 1 },
            timeout: TimeSpan.FromSeconds(2), cancellationToken: timeout.Token);
        Assert.True(result.Operation.Success);
        var requests = transport.SentFrames.Skip(before).Select(frame => Registry.DecodeMessage(frame)).ToArray();
        int enableRo = Array.FindIndex(requests, message => message is V101.ENABLE_ROSPEC);
        int addAccess = Array.FindIndex(requests, message => message is V101.ADD_ACCESSSPEC);
        int enableAccess = Array.FindIndex(requests, message => message is V101.ENABLE_ACCESSSPEC);
        int startRo = Array.FindIndex(requests, message => message is V101.START_ROSPEC);
        Assert.True(enableRo >= 0 && addAccess > enableRo && enableAccess > addAccess && startRo > enableAccess,
            $"Tag access ordered ENABLE_ROSPEC={enableRo}, ADD_ACCESSSPEC={addAccess}, ENABLE_ACCESSSPEC={enableAccess}, START_ROSPEC={startRo}");
        if (stoppedManagedInventory)
        {
            Assert.Same(reader.AppliedInventory?.SourceSettings, reader.DesiredSettings?.Inventory);
            await reader.ClearInventorySettingsAsync(timeout.Token);
        }
        Assert.Empty(resources.RoSpecs);
        Assert.Empty(resources.AccessSpecs);
    }

    private static ScriptedInventoryResources ConfigureManagementSuccessResponses(ScriptedLlrpTransport transport)
    {
        var resources = new ScriptedInventoryResources();
        transport.OnSendAsync = (frame, _) =>
        {
            LlrpMessageHeader header = LlrpMessageHeader.Decode(frame.Span);
            var status = new LLRPStatus(StatusCode.M_Success, string.Empty, null, null);
            resources.Track(Registry.DecodeMessage(frame.Span));
            ILlrpMessage? response = header.MessageType switch
            {
                V101.GET_ROSPECS.MessageType => new V101.GET_ROSPECS_RESPONSE(header.MessageId, status, resources.RoSpecs),
                V101.GET_ACCESSSPECS.MessageType => new V101.GET_ACCESSSPECS_RESPONSE(header.MessageId, status, resources.AccessSpecs),
                V101.ADD_ROSPEC.MessageType => new V101.ADD_ROSPEC_RESPONSE(header.MessageId, status),
                V101.ENABLE_ROSPEC.MessageType => new V101.ENABLE_ROSPEC_RESPONSE(header.MessageId, status),
                V101.START_ROSPEC.MessageType => new V101.START_ROSPEC_RESPONSE(header.MessageId, status),
                V101.DISABLE_ROSPEC.MessageType => new V101.DISABLE_ROSPEC_RESPONSE(header.MessageId, status),
                V101.STOP_ROSPEC.MessageType => new V101.STOP_ROSPEC_RESPONSE(header.MessageId, status),
                V101.DELETE_ROSPEC.MessageType => new V101.DELETE_ROSPEC_RESPONSE(header.MessageId, status),
                V101.ADD_ACCESSSPEC.MessageType => new V101.ADD_ACCESSSPEC_RESPONSE(header.MessageId, status),
                V101.ENABLE_ACCESSSPEC.MessageType => new V101.ENABLE_ACCESSSPEC_RESPONSE(header.MessageId, status),
                V101.DISABLE_ACCESSSPEC.MessageType => new V101.DISABLE_ACCESSSPEC_RESPONSE(header.MessageId, status),
                V101.DELETE_ACCESSSPEC.MessageType => new V101.DELETE_ACCESSSPEC_RESPONSE(header.MessageId, status),
                _ => null,
            };
            if (response is not null)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, response));
            }
            return ValueTask.CompletedTask;
        };
        return resources;
    }

    private static TagSelection MatchAllSelection() => new()
    {
        BitLength = 1,
        Mask = new byte[] { 0 },
        Data = new byte[] { 0 },
    };

    [Fact]
    public async Task ThrowingReportContributor_DoesNotFaultConnectionOrPublishPartialFields()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .UseReaderExtension(new ThrowingReportExtension())
            .UseReaderExtension(new GoodReportExtension())
            .Build();
        await reader.ConnectAsync(timeout.Token);
        await using var reports = reader.ReadTagReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(600, [CreateTagReportData(null), CreateTagReportData(null)], [], [])));
        for (int i = 0; i < 2; i++)
        {
            Assert.True(await reports.MoveNextAsync());
            Assert.Equal("E28011910000000000000001", reports.Current.EpcHex);
            Assert.False(reports.Current.Extensions.ContainsKey("test.partial"));
            Assert.Equal(42, reports.Current.Extensions["test.good"]);
        }
        Assert.True(reader.IsConnected);
        await reader.ObserveResourcesAsync(timeout.Token);
    }

    private sealed class ThrowingReportExtension : LlrpSdk.Extensions.IReaderExtension, LlrpSdk.Extensions.ITagReportContributor
    {
        public string Id => "test.throwing-report";
        public string? MutualExclusionGroup => null;
        public bool Matches(LlrpSdk.Extensions.ReaderExtensionMatchContext context) => true;
        public void Contribute(LlrpSdk.Extensions.TagReportContributionContext context, LlrpSdk.Extensions.TagReportExtensionBuilder extensions)
        {
            extensions.Add("test.partial", 1);
            throw new InvalidOperationException("Injected report contributor failure");
        }
    }

    private sealed class GoodReportExtension : LlrpSdk.Extensions.IReaderExtension, LlrpSdk.Extensions.ITagReportContributor
    {
        public string Id => "test.good-report";
        public string? MutualExclusionGroup => null;
        public bool Matches(LlrpSdk.Extensions.ReaderExtensionMatchContext context) => true;
        public void Contribute(LlrpSdk.Extensions.TagReportContributionContext context, LlrpSdk.Extensions.TagReportExtensionBuilder extensions) =>
            extensions.Add("test.good", 42);
    }

    private static TagReportData CreateTagReportData(uint? accessSpecId, params ILlrpParameter[] results) => new(
        new EPC_96(new byte[] { 0xE2, 0x80, 0x11, 0x91, 0, 0, 0, 0, 0, 0, 0, 1 }),
        ROSpecID: null,
        SpecIndex: null,
        InventoryParameterSpecID: null,
        AntennaID: null,
        PeakRSSI: null,
        ChannelIndex: null,
        FirstSeenTimestampUTC: null,
        FirstSeenTimestampUptime: null,
        LastSeenTimestampUTC: null,
        LastSeenTimestampUptime: null,
        TagSeenCount: null,
        AirProtocolTagDataItems: [],
        AccessSpecID: accessSpecId is uint id ? new AccessSpecID(id) : null,
        AccessCommandOpSpecResultItems: results,
        CustomItems: []);

    [Fact]
    public void TagSelection_BitLengthZero_UsesEveryPackedBit()
    {
        var selection = new TagSelection
        {
            BitLength = 0,
            Mask = new byte[] { 0xE2, 0x80 },
            Data = new byte[] { 0xE2, 0x80 },
        };
        AccessSpec accessSpec = Llrp101TagAccessCompiler.CompileSequence(
            9,
            14150,
            [new ReadTagRequest { Selection = selection, MemoryBank = TagMemoryBank.Tid, WordCount = 1 }]);

        C1G2TargetTag target = Assert.Single(
            Assert.IsType<C1G2TagSpec>(accessSpec.AccessCommand.AirProtocolTagSpec).C1G2TargetTagItems);
        Assert.Equal(16, target.TagMask.Count);
        Assert.Equal(16, target.TagData.Count);
    }

    [Fact]
    public async Task CompletedInventoryEnumerator_CannotReleaseSuccessorReportOwnership()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);

        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);

        var first = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        await using var oldReports = first.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(301, [CreateTagReportData(null)], [], [])));
        Assert.True(await oldReports.MoveNextAsync().AsTask().WaitAsync(timeout.Token));
        await first.StopAsync(timeout.Token);

        await using var second = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        await using var newReports = second.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(302, [CreateTagReportData(null)], [], [])));
        Assert.True(await newReports.MoveNextAsync().AsTask().WaitAsync(timeout.Token));

        // The first iterator's finally executes after the second session claimed its outlet.
        await oldReports.DisposeAsync();
        await using var conflicting = second.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await conflicting.MoveNextAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnstartedReportEnumeration_DoesNotClaimReportOutlet(bool sessionOutlet)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);

        var unused = sessionOutlet
            ? session.ReadReportsAsync(timeout.Token)
            : reader.ReadTagReportsAsync(timeout.Token);
        // Even obtaining and disposing an enumerator without MoveNext must not claim it.
        await unused.GetAsyncEnumerator(timeout.Token).DisposeAsync();

        EventHandler<TagReportEventArgs> observer = (_, _) => { };
        reader.TagsReported += observer;
        reader.TagsReported -= observer;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReusedReportEnumerable_RejectsSecondActiveEnumerator(bool sessionOutlet)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        await using var session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);

        var stream = sessionOutlet
            ? session.ReadReportsAsync(timeout.Token)
            : reader.ReadTagReportsAsync(timeout.Token);
        await using var first = stream.GetAsyncEnumerator(timeout.Token);
        Task<bool> firstMove = first.MoveNextAsync().AsTask();
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(401, [CreateTagReportData(null)], [], [])));
        Assert.True(await firstMove.WaitAsync(timeout.Token));

        await using var concurrent = stream.GetAsyncEnumerator(timeout.Token);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(402, [CreateTagReportData(null)], [], [])));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await concurrent.MoveNextAsync());
        await first.DisposeAsync();

        // A finished enumeration must allow the same enumerable to be used again.
        await using var next = stream.GetAsyncEnumerator(timeout.Token);
        Assert.True(await next.MoveNextAsync().AsTask().WaitAsync(timeout.Token));
    }

    [Fact]
    public async Task QueuedStopFromOldSession_DoesNotStopSuccessor()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var first = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);

        var stopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var respond = transport.OnSendAsync!;
        int pause = 1;
        transport.OnSendAsync = async (frame, token) =>
        {
            if (LlrpMessageHeader.Decode(frame.Span).MessageType == V101.STOP_ROSPEC.MessageType &&
                Interlocked.Exchange(ref pause, 0) == 1)
            {
                stopEntered.TrySetResult();
                await releaseStop.Task.WaitAsync(token);
            }
            await respond(frame, token);
        };

        Task stop = reader.StopInventoryAsync(timeout.Token);
        await stopEntered.Task.WaitAsync(timeout.Token);
        // Queue the successor first, then a second stop from the still-current old session.
        Task<InventorySession> startNext = reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        Task delayedStop = first.StopAsync(timeout.Token);
        releaseStop.TrySetResult();
        await stop.WaitAsync(timeout.Token);
        await using var second = await startNext.WaitAsync(timeout.Token);
        await delayedStop.WaitAsync(timeout.Token);

        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        Assert.Equal(InventoryRuntimeState.Running, second.State);
    }

    [Fact]
    public async Task SlowKeepaliveObserver_DoesNotBlockAcknowledgements()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.KeepaliveReceived += (_, _) =>
        {
            entered.TrySetResult();
            release.Wait(timeout.Token);
        };
        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(911)));
        try
        {
            await entered.Task.WaitAsync(timeout.Token);
            transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(912)));
            using var ackTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var first = await transport.ReadSentFrameAsync(V101.KEEPALIVE_ACK.MessageType, ackTimeout.Token);
            var second = await transport.ReadSentFrameAsync(V101.KEEPALIVE_ACK.MessageType, ackTimeout.Token);
            Assert.Equal(911u, LlrpMessageHeader.Decode(first).MessageId);
            Assert.Equal(912u, LlrpMessageHeader.Decode(second).MessageId);
        }
        finally
        {
            release.Set();
        }
    }
    [Fact]
    public async Task SlowTagObserver_DoesNotBlockKeepalive()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.TagsReported += (_, _) =>
        {
            entered.TrySetResult();
            release.Wait(timeout.Token);
        };
        await reader.ConnectAsync(timeout.Token);
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(901, [CreateTagReportData(null)], [], [])));
        try
        {
            await entered.Task.WaitAsync(timeout.Token);
            transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(902)));
            using var ackTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var ack = await transport.ReadSentFrameAsync(V101.KEEPALIVE_ACK.MessageType, ackTimeout.Token);
            Assert.Equal(902u, LlrpMessageHeader.Decode(ack).MessageId);
        }
        finally
        {
            release.Set();
        }
    }
    [Fact]
    public async Task SessionReports_UseIndependentTagReportCapacity()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new ScriptedLlrpTransport();
        ConfigureManagementSuccessResponses(transport);
        await using var reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithIncomingMessageCapacity(32)
            .WithTagReportCapacity(2)
            .WithReaderEventCapacity(8)
            .Build();
        await reader.ConnectAsync(timeout.Token);
        await using var session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.KeepaliveReceived += (_, _) => processed.TrySetResult();
        var tag = CreateTagReportData(null) with { ROSpecID = new ROSpecID(session.RoSpecId) };
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(2010, [tag, tag, tag], [], [])));
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(2011)));
        await processed.Task.WaitAsync(timeout.Token);
        Assert.Equal(1, session.DroppedReportCount);
        Assert.Equal(0, reader.DroppedReaderEventCount);
        await session.StopAsync(timeout.Token);
        await using var reports = session.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());
        Assert.True(await reports.MoveNextAsync());
        Assert.False(await reports.MoveNextAsync());
    }

    [Fact]
    public async Task ReaderEvents_UseIndependentCapacityWithoutBlockingKeepalive()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var release = new ManualResetEventSlim();
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithIncomingMessageCapacity(32)
            .WithTagReportCapacity(8)
            .WithReaderEventCapacity(1)
            .Build();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.KeepaliveReceived += (_, _) =>
        {
            entered.TrySetResult();
            release.Wait(timeout.Token);
        };
        await reader.ConnectAsync(timeout.Token);
        try
        {
            transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(2020)));
            await entered.Task.WaitAsync(timeout.Token);
            for (uint id = 2021; id <= 2023; id++)
            {
                transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, new V101.KEEPALIVE(id)));
            }
            for (int i = 0; i < 4; i++)
            {
                await transport.ReadSentFrameAsync(V101.KEEPALIVE_ACK.MessageType, timeout.Token);
            }
            while (reader.DroppedReaderEventCount < 2)
            {
                await Task.Delay(10, timeout.Token);
            }
            Assert.Equal(2, reader.DroppedReaderEventCount);
            Assert.Equal(0, reader.DroppedTagReportCount);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task TagReportsDropped_RaisesWhenConnectionReportBufferIsFull()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        var options = new LlrpReaderBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .WithIncomingMessageCapacity(32)
            .WithTagReportCapacity(2)
            .WithReaderEventCapacity(8)
            .BuildOptions();
        await using var reader = new LlrpReader(options);
        var dropped = new TaskCompletionSource<TagReportOverflowEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        reader.TagReportsDropped += (_, args) => dropped.TrySetResult(args);

        await reader.ConnectAsync(timeout.Token);
        await using IAsyncEnumerator<TagReport> reports = reader.ReadTagReportsAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);

        // Claim the reader outlet by consuming one report before filling its buffer.
        Task<bool> firstMove = reports.MoveNextAsync().AsTask();
        transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101,
            new V101.RO_ACCESS_REPORT(99, [CreateTagReportData(null)], [], [])));
        Assert.True(await firstMove.WaitAsync(timeout.Token));

        for (int index = 0; index < 3; index++)
        {
            var report = new V101.RO_ACCESS_REPORT(
                (uint)(100 + index),
                TagReportDataItems:
                [
                    CreateTagReportData(null),
                ],
                RFSurveyReportDataItems: [],
                CustomItems: []);
            transport.EnqueueFrame(Registry.EncodeMessage(LlrpProtocolVersion.Version101, report));
        }

        TagReportOverflowEventArgs args = await dropped.Task.WaitAsync(timeout.Token);
        Assert.Equal(2, args.BufferCapacity);
        Assert.Equal(1, args.TotalDropped);
    }
}
