using System.Collections.Concurrent;
using LlrpCli.Commands;
using LlrpCli.Terminal;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Diagnostics;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using Spectre.Console;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;

namespace LlrpCli.Tests;

public sealed class ExpertMonitorWorkflowTests
{
    [Theory]
    [InlineData("rospec", "add", "--id", "0", "--yes")]
    [InlineData("rospec", "add", "--id", "1", "--id", "2", "--yes")]
    [InlineData("rospec", "delete", "bad", "--yes")]
    [InlineData("rospec", "delete", "0", "--yes")]
    [InlineData("rospec", "start", "1")]
    [InlineData("accessspec", "add", "--id", "2", "--rospec", "0", "--yes")]
    [InlineData("accessspec", "add", "--id", "2", "--rospec", "1", "--count", "0", "--yes")]
    [InlineData("accessspec", "delete", "--yes")]
    [InlineData("accessspec", "list", "ignored")]
    public async Task Expert_RejectsAmbiguousOrUnconfirmedCommandsWithoutWireTraffic(params string[] args)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = Host();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var expert = new LiveExpertHandler(ConsoleFor(output), new LiveSessionContext { Reader = reader });
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => expert.HandleAsync(args, timeout.Token));
        Assert.Empty(received);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, LlrpProtocolVersionPolicy.Force101)]
    [InlineData(LlrpProtocolVersion.Version11, LlrpProtocolVersionPolicy.Force11)]
    [InlineData(LlrpProtocolVersion.Version20, LlrpProtocolVersionPolicy.Force20)]
    public async Task Expert_AddListAndDeleteReadOnlyAccessSpec(LlrpProtocolVersion version, LlrpProtocolVersionPolicy policy)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = Host(version);
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).WithProtocolVersionPolicy(policy).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var expert = new LiveExpertHandler(ConsoleFor(output), new LiveSessionContext { Reader = reader });
        await expert.HandleAsync(["rospec", "add", "--id", "100", "--yes"], timeout.Token);
        await expert.HandleAsync(["accessspec", "add", "--id", "101", "--rospec", "100", "--bank", "tid", "--word", "1", "--count", "3", "--yes"], timeout.Token);
        var resources = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        var ids = Assert.Single(resources.AccessSpecs) switch
        {
            P101.AccessSpec access => (access.AccessSpecID, access.ROSpecID),
            LlrpNet.Protocol.Parameters.V1_1.AccessSpec access => (access.AccessSpecID, access.ROSpecID),
            LlrpNet.Protocol.Parameters.V2_0.AccessSpec access => (access.AccessSpecID, access.ROSpecID),
            _ => throw new InvalidOperationException("Unexpected AccessSpec type."),
        };
        Assert.Equal((101u, 100u), ids);
        await expert.HandleAsync(["accessspec", "list"], timeout.Token);
        Assert.Contains("101", output.ToString());
        await expert.HandleAsync(["accessspec", "delete", "101", "--yes"], timeout.Token);
        await expert.HandleAsync(["rospec", "delete", "100", "--yes"], timeout.Token);
        var after = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Empty(after.RoSpecs);
        Assert.Empty(after.AccessSpecs);
    }

    [Theory]
    [InlineData("add", false)]
    [InlineData("draft add", false)]
    [InlineData("run", false)]
    [InlineData("stop", false)]
    [InlineData("draft add", true)]
    public async Task ExpertMutationFailureRequiresObservationAndExplicitReview(string action, bool loseConnection)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        ushort message = action switch
        {
            "run" => V101.START_ROSPEC.MessageType,
            "stop" => V101.STOP_ROSPEC.MessageType,
            _ => V101.ADD_ROSPEC.MessageType,
        };
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101,
                CloseConnectionAfterRequestMessageTypes = loseConnection ? new HashSet<ushort> { message } : new HashSet<ushort>(),
                ErrorResponseForMessageTypes = loseConnection ? new Dictionary<ushort, LlrpDeviceServerErrorResponse>()
                    : new Dictionary<ushort, LlrpDeviceServerErrorResponse> { [message] = new(100, "injected expert rejection") },
            },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).Build();
        await reader.ConnectAsync(token);
        var review = new ExpertMutationReview();
        var draft = new ExpertDefinitionSession(true);
        await draft.NewAsync(reader, ["--id", "700"], false, token);
        var original = draft.Show(reader);
        InventorySession? controlled = null;
        if (action is "run" or "stop")
        {
            await draft.AddAsync(reader, token);
            if (action == "stop")
            {
                controlled = await ExpertResourceWorkflow.OpenSessionAsync(reader, 700, false, token);
            }
        }
        received.Clear();
        Func<Task> operation = action switch
        {
            "add" => () => ExpertResourceWorkflow.MutateAsync(reader, true, "add", ["--id", "700", "--yes"], token, review),
            "draft add" => () => draft.AddAsync(reader, token, review),
            "run" => () => review.ExecuteAsync("ROSpec", 700, "run", () => ExpertResourceWorkflow.OpenSessionAsync(reader, 700, false, token)),
            _ => () => review.ExecuteAsync("ROSpec", 700, "controlled stop", () => ExpertResourceWorkflow.CloseSessionAsync(controlled!, 700, false, token)),
        };
        await Assert.ThrowsAnyAsync<Exception>(operation);
        Assert.True(review.NeedsReview);
        Assert.Equal(1, received.Count(m => m == message));
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await review.ExecuteAsync("ROSpec", 700, "retry", () => Task.CompletedTask));
        Assert.Empty(received);
        if (reader.IsConnected)
        {
            Assert.Equal(original, draft.Show(reader));
            var preview = await review.ReviewAsync(reader, false, token);
            Assert.True(preview.ReviewRequired);
            Assert.Equal(700u, preview.Pending!.Id);
            Assert.Equal("Synchronized", preview.ObservedState);
            var acknowledged = await review.ReviewAsync(reader, true, token);
            Assert.False(acknowledged.ReviewRequired);
            Assert.False(review.NeedsReview);
            Assert.DoesNotContain(message, received);
            Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        }
        else
        {
            Assert.True(draft.HasDefinition);
            review.Reset();
            Assert.False(review.NeedsReview);
        }
    }

    [Fact]
    public async Task IndependentDefinitionsEditAndRoundTripLocallyBeforeExplicitAdd()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = Host();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).Build();
        await reader.ConnectAsync(token);
        var ro = new ExpertDefinitionSession(true);
        var access = new ExpertDefinitionSession(false);
        received.Clear();
        await ro.NewAsync(reader, ["--id", "700"], false, token);
        await access.NewAsync(reader, ["--id", "701", "--rospec", "700", "--count", "3"], false, token);
        var originalAccess = access.Show(reader);
        Assert.Equal(700u, originalAccess.RoSpecId);
        Assert.Throws<CliUsageException>(() => ro.Edit(reader, ["set", "rospec.ROSpecID", "0"], token));
        ro.Edit(reader, ["set", "rospec.Priority", "2"], token);
        access.Edit(reader, ["set", "accessspec.ROSpecID", "0"], token);
        Assert.Equal(0u, access.Show(reader).RoSpecId);
        access.Edit(reader, ["set", "accessspec.ROSpecID", "700"], token);
        Assert.Equal(originalAccess, access.Show(reader));
        var originalRo = ro.Show(reader);
        Assert.Throws<CliUsageException>(() => ro.Edit(reader, ["set", "accessspec.AccessSpecID", "3"], token));
        Assert.Equal(originalRo, ro.Show(reader));
        await Assert.ThrowsAsync<CliUsageException>(() => ro.NewAsync(reader, ["--id", "800"], false, token));
        Assert.Equal(originalRo, ro.Show(reader));

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            ro.Export(reader, path, false, token);
            string saved = File.ReadAllText(path);
            Assert.Throws<IOException>(() => ro.Export(reader, path, false, token));
            Assert.Equal(saved, File.ReadAllText(path));
            Assert.Throws<CliUsageException>(() => access.Import(reader, path, true, token));
            Assert.Equal(originalAccess, access.Show(reader));
            ro.Reset();
            ro.Import(reader, path, false, token);
            Assert.Equal(originalRo, ro.Show(reader));
            var doc = System.Text.Json.JsonSerializer.Deserialize<ExpertDefinitionFile>(saved,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(doc with { ParameterHex = doc.ParameterHex + "00" },
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
            Assert.Throws<CliUsageException>(() => ro.Import(reader, path, true, token));
            Assert.Equal(originalRo, ro.Show(reader));
            Assert.Empty(received);

            await ro.AddAsync(reader, token);
            await access.AddAsync(reader, token);
            Assert.Equal(1, received.Count(m => m == V101.ADD_ROSPEC.MessageType));
            Assert.Equal(1, received.Count(m => m == V101.ADD_ACCESSSPEC.MessageType));
            Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
            Assert.Null(reader.AppliedInventory);
            var observed = await ExpertResourceDefinition.ReadOneAsync(reader, true, 700, token);
            var actual = PlanParameterTree.ProjectResource(reader.NegotiatedVersion, "rospec", observed, "rospec.Priority");
            Assert.Equal("2", Assert.Single(actual.Fields).Value);
            await reader.RoSpecs.EnableAsync(700, token);
            await reader.RoSpecs.StartAsync(700, token);
            received.Clear();
            await ro.CopyAsync(reader, 700, true, token);
            Assert.Equal(originalRo, ro.Show(reader));
            Assert.DoesNotContain(V101.STOP_ROSPEC.MessageType, received);
            Assert.DoesNotContain(V101.DISABLE_ROSPEC.MessageType, received);
            Assert.Equal("Active", Assert.IsType<P101.ROSpec>(await ExpertResourceDefinition.ReadOneAsync(reader, true, 700, token)).CurrentState.ToString());
            await reader.RoSpecs.StopAsync(700, token);
            await reader.AccessSpecs.DeleteAsync(701, token);
            await reader.RoSpecs.DisableAsync(700, token);
            await reader.RoSpecs.DeleteAsync(700, token);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ExpertRunAndObservationHaveDistinctWireAuthority()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = Host();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        await ExpertResourceWorkflow.AddRoAsync(reader, 600, new InventorySettings(), token);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExpertResourceWorkflow.OpenSessionAsync(reader, 600, true, token));
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.ENABLE_ROSPEC.MessageType, received);

        received.Clear();
        var controlled = await ExpertResourceWorkflow.OpenSessionAsync(reader, 600, false, token);
        Assert.Equal(InventorySessionMode.AttachedControl, controlled.Mode);
        Assert.Equal(600u, controlled.RoSpecId);
        Assert.Null(reader.AppliedInventory);
        Assert.Contains(V101.START_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await ExpertResourceWorkflow.CloseSessionAsync(controlled, 600, true, token));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await ExpertResourceWorkflow.CloseSessionAsync(controlled, 601, false, token));
        Assert.Empty(received);
        await ExpertResourceWorkflow.CloseSessionAsync(controlled, 600, false, token);
        Assert.True(controlled.IsCompleted);
        Assert.Contains(V101.STOP_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        Assert.Single(await reader.RoSpecs.GetAllAsync(token));

        await ExpertResourceWorkflow.ControlAsync(reader, true, "start", 600, token);
        received.Clear();
        var observed = await ExpertResourceWorkflow.OpenSessionAsync(reader, 600, true, token);
        Assert.Equal(InventorySessionMode.ObservationOnly, observed.Mode);
        Assert.Null(reader.AppliedInventory);
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.ENABLE_ROSPEC.MessageType, received);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await ExpertResourceWorkflow.CloseSessionAsync(observed, 600, false, token));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await ExpertResourceWorkflow.CloseSessionAsync(observed, 601, true, token));
        Assert.Empty(received);
        await ExpertResourceWorkflow.CloseSessionAsync(observed, 600, true, token);
        Assert.True(observed.IsCompleted);
        Assert.Empty(received);
        var active = Assert.IsType<P101.ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(token)));
        Assert.Equal("Active", active.CurrentState.ToString());

        var second = await ExpertResourceWorkflow.OpenSessionAsync(reader, 600, true, token);
        received.Clear();
        await second.StopAsync(token);
        await reader.DisconnectAsync(token);
        Assert.DoesNotContain(V101.STOP_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DISABLE_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        await reader.ConnectAsync(token);
        active = Assert.IsType<P101.ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(token)));
        Assert.Equal("Active", active.CurrentState.ToString());
        await ExpertResourceWorkflow.ControlAsync(reader, true, "stop", 600, token);
        await ExpertResourceWorkflow.ControlAsync(reader, true, "disable", 600, token);
        await ExpertResourceWorkflow.ControlAsync(reader, true, "delete", 600, token);
    }

    [Theory]
    [InlineData("live", "frames")]
    [InlineData("frames", "1", "2")]
    [InlineData("frames", "--type", "RO_ACCESS_REPORT", "--type", "KEEPALIVE")]
    [InlineData("live", "--type", "RO_ACCESS_REPORT")]
    [InlineData("none", "1")]
    [InlineData("frames", "--type")]
    public void Monitor_RejectsIgnoredOrConflictingArguments(params string[] args) =>
        Assert.Throws<CliUsageException>(() => LiveMonitorHandler.ParseMonitorArguments(args, 0));

    [Fact]
    public void Monitor_UsesReportedSeenCountAndDoesNotInventMissingRssi()
    {
        var stats = new ConcurrentDictionary<string, LiveMonitorHandler.TagStat>();
        var report = new TagReport(new byte[] { 0x12, 0x34 }, null, null, null, null, null, null, null, null, 7, null);
        LiveMonitorHandler.ObserveTagReport(stats, report);
        LiveMonitorHandler.ObserveTagReport(stats, report with { SeenCount = 3 });
        var item = Assert.Single(stats).Value;
        Assert.Equal(10, item.ReadCount);
        Assert.Null(item.AntennaId);
        Assert.Null(item.PeakRssi);
    }

    [Fact]
    public void Monitor_DefersBoundedFrameHistory()
    {
        var session = new LiveSessionContext();
        session.BeginMonitor(LiveMonitorMode.Live, "KEEPALIVE");
        var frame = new CapturedFrame(LlrpFrameDirection.Receive, DateTimeOffset.UtcNow, []);
        for (int i = 0; i < LiveSessionContext.MaxDeferredFrames + 5; i++) { Assert.True(session.TryDeferFrameDuringLiveMonitor(frame)); }
        Assert.Equal(5, session.DeferredFramesDropped);
        Assert.Equal(LiveSessionContext.MaxDeferredFrames, session.EndMonitor().Count);
        Assert.Null(session.ActiveMonitorMode);
        Assert.Null(session.MonitorFilterType);
        Assert.False(session.TryDeferFrameDuringLiveMonitor(frame));
    }

    [Fact]
    public async Task Monitor_CancelledScopeDoesNotStopInventory_AndCanReenter()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = Host();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var console = ConsoleFor(output);
        var context = new LiveSessionContext { Reader = reader };
        var monitor = new LiveMonitorHandler(console, context);
        var inventory = new LiveInventoryHandler(console, context, monitor);
        await inventory.HandleAsync(["inventory", "start", "--defaults", "--monitor", "none"], timeout.Token);
        var active = context.InventorySession;
        received.Clear();
        for (int i = 0; i < 2; i++)
        {
            using var scope = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            scope.CancelAfter(150);
            await monitor.MonitorAsync(LiveMonitorMode.Live, null, null, scope.Token).WaitAsync(timeout.Token);
            Assert.Null(context.ActiveMonitorMode);
            Assert.Same(active, context.InventorySession);
            Assert.False(active!.IsCompleted);
        }
        Assert.DoesNotContain(V101.STOP_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DISABLE_ROSPEC.MessageType, received);
        await inventory.HandleAsync(["inventory", "stop"], timeout.Token);
        await inventory.HandleAsync(["inventory", "clear", "--yes"], timeout.Token);
    }

    [Fact]
    public async Task Monitor_FramesEndsWhenConnectionCloses()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = Host();
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var context = new LiveSessionContext { Reader = reader };
        var monitor = new LiveMonitorHandler(ConsoleFor(output), context);
        Task running = monitor.MonitorAsync(LiveMonitorMode.Frames, null, null, timeout.Token);
        Assert.Equal(LiveMonitorMode.Frames, context.ActiveMonitorMode);
        await reader.DisconnectAsync(timeout.Token);
        await running.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
        Assert.Null(context.ActiveMonitorMode);
        Assert.Contains("reader disconnected", output.ToString());
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, LlrpProtocolVersionPolicy.Force101)]
    [InlineData(LlrpProtocolVersion.Version11, LlrpProtocolVersionPolicy.Force11)]
    [InlineData(LlrpProtocolVersion.Version20, LlrpProtocolVersionPolicy.Force20)]
    public async Task InteractiveDeletionBindsTargetAndRelatedResourcesAndCannotReplay(LlrpProtocolVersion version, LlrpProtocolVersionPolicy policy)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = Host(version);
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).WithProtocolVersionPolicy(policy).Build();
        await reader.ConnectAsync(token);
        var ledger = new OperationConfirmation();
        var review = new ExpertMutationReview();
        await reader.RoSpecs.AddDefaultAsync(700, new InventorySettings(), token);
        await reader.RoSpecs.AddDefaultAsync(800, new InventorySettings(), token);
        await ExpertResourceWorkflow.AddAccessAsync(reader, 701, 700, new AttachedDataOptions
        {
            Enabled = true, MemoryBank = 2, WordCount = 3,
        }, token);
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => ExpertResourceDeletion.RunAsync(reader, true, ["700", "--yes"], ledger, review, token));
        await Assert.ThrowsAsync<CliUsageException>(() => ExpertResourceDeletion.RunAsync(reader, true, ["0"], ledger, review, token));
        Assert.Empty(received);
        var preview = await ExpertResourceDeletion.RunAsync(reader, true, ["700"], ledger, review, token);
        Assert.Equal("preview", preview.Outcome);
        Assert.Equal(700u, preview.Target.Id);
        Assert.Equal(701u, Assert.Single(preview.Related).Id);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        await reader.AccessSpecs.DeleteAsync(701, token);
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => ExpertResourceDeletion.RunAsync(reader, true,
            ["700", "--confirm", preview.Confirmation!], ledger, review, token));
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        preview = await ExpertResourceDeletion.RunAsync(reader, true, ["700"], ledger, review, token);
        await reader.RoSpecs.EnableAsync(700, token);
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => ExpertResourceDeletion.RunAsync(reader, true,
            ["700", "--confirm", preview.Confirmation!], ledger, review, token));
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        await reader.RoSpecs.DisableAsync(700, token);
        preview = await ExpertResourceDeletion.RunAsync(reader, true, ["700"], ledger, review, token);
        received.Clear();
        var done = await ExpertResourceDeletion.RunAsync(reader, true, ["700", "--confirm", preview.Confirmation!], ledger, review, token);
        Assert.Equal("acknowledged", done.Outcome);
        Assert.Single(received, m => m == V101.DELETE_ROSPEC.MessageType);
        Assert.False(review.NeedsReview);
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => ExpertResourceDeletion.RunAsync(reader, true,
            ["800", "--confirm", preview.Confirmation!], ledger, review, token));
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        var remaining = await reader.ObserveResourcesAsync(token);
        Assert.Equal(800u, ExpertResourceDefinition.Identity(version, true, Assert.Single(remaining.RoSpecs)).Id);
        await reader.RoSpecs.DeleteAsync(800, token);
    }

    [Fact]
    public async Task EmbeddedAccessReviewBindsExactGraphAndRequiresStrongPhrase()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        await using var host = Host();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).Build();
        await reader.ConnectAsync(token);
        var root = Assert.IsType<P101.AccessSpec>(await ExpertResourceDefinition.CompileAsync(reader, false,
            ["--id", "701", "--rospec", "700", "--count", "3"], token));
        Assert.Equal("Direct", EmbeddedAccessConfirmation.Describe(root).Risk);
        var modified = root with { AccessCommand = root.AccessCommand with
            { AccessCommandOpSpecItems = [new P101.C1G2Write(1, 0, 3, 0, [123])] } };
        Assert.Equal("Review", EmbeddedAccessConfirmation.Describe(modified).Risk);
        var opaque = root with { AccessCommand = root.AccessCommand with
            { AccessCommandOpSpecItems = [new P101.C1G2Kill(1, 0)] } };
        Assert.Equal("Strong", EmbeddedAccessConfirmation.Describe(opaque).Risk);
        var ledger = new OperationConfirmation();
        string[] args = ["700"];
        var input = new ConfirmationArguments(args, null, null);
        received.Clear();
        Assert.Null(EmbeddedAccessConfirmation.Confirm(reader, "rospec.start", input, [root], null, ledger, token));
        var preview = Assert.IsType<EmbeddedAccessPreview>(EmbeddedAccessConfirmation.Confirm(reader, "rospec.start", input, [modified], null, ledger, token));
        Assert.Equal("Review", preview.Risk);
        Assert.Throws<CliUsageException>(() => EmbeddedAccessConfirmation.Confirm(reader, "rospec.start",
            input with { Token = preview.Confirmation }, [modified with { ROSpecID = 0 }], null, ledger, token));
        preview = Assert.IsType<EmbeddedAccessPreview>(EmbeddedAccessConfirmation.Confirm(reader, "rospec.start", input, [opaque], null, ledger, token));
        Assert.NotNull(preview.Authorization);
        Assert.Throws<CliUsageException>(() => EmbeddedAccessConfirmation.Confirm(reader, "rospec.start",
            input with { Token = preview.Confirmation }, [opaque], null, ledger, token));
        preview = Assert.IsType<EmbeddedAccessPreview>(EmbeddedAccessConfirmation.Confirm(reader, "rospec.start", input, [opaque], null, ledger, token));
        Assert.Null(EmbeddedAccessConfirmation.Confirm(reader, "rospec.start",
            input with { Token = preview.Confirmation, Authorization = preview.Authorization }, [opaque], null, ledger, token));
        Assert.Empty(received);
    }

    private static VirtualLlrpDeviceHost Host(LlrpProtocolVersion version = LlrpProtocolVersion.Version101) => new(new VirtualLlrpDeviceHostOptions
    {
        Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = version },
    });

    private static IAnsiConsole ConsoleFor(TextWriter output) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No,
    });
}
