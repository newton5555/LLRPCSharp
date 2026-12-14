using System.Collections.Concurrent;
using LlrpCli.Commands;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class InteractivePlanTests
{
    [Fact]
    public async Task LocalDefinitionAndRetainedAuthorityStaySeparate()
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
        var plan = new InventoryPlanSession();
        var settings = await intent.GetAsync(reader, token);
        received.Clear();
        await plan.CompileAsync(reader, settings, false, token);
        var original = plan.Show(reader).Definition!;
        Assert.Empty(received);
        await Assert.ThrowsAsync<CliUsageException>(() => plan.CompileAsync(reader, settings, false, token));
        await intent.SetAsync(reader, ["--session", "3"], token);
        Assert.Equal(original.RoSpecHex, plan.Show(reader).Definition!.RoSpecHex);
        Assert.Empty(received);

        await plan.StartAsync(reader, InventoryResourceLifetime.RemoveOnStop, token);
        Assert.True(plan.Show(reader).ConfirmedDeployment);
        await plan.StopAsync(reader, token);
        Assert.Empty((await reader.ObserveResourcesAsync(token)).RoSpecs);
        Assert.Equal(original.RoSpecHex, plan.Show(reader).Definition!.RoSpecHex);

        await plan.StartAsync(reader, InventoryResourceLifetime.RetainOnStop, token);
        await plan.StopAsync(reader, token);
        var retained = await reader.ObserveResourcesAsync(token);
        Assert.Single(retained.RoSpecs);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.CompileAsync(reader, settings, true, token));
        await plan.StartAsync(reader, InventoryResourceLifetime.RetainOnStop, token);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.ADD_ACCESSSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        await plan.StopAsync(reader, token);
        received.Clear();
        await plan.ReleaseAsync(reader, token);
        Assert.Empty(received);
        Assert.False(plan.Show(reader).ConfirmedDeployment);
        Assert.Equal(original.RoSpecHex, plan.Show(reader).Definition!.RoSpecHex);
        Assert.Single((await reader.ObserveResourcesAsync(token)).RoSpecs);
        await Assert.ThrowsAsync<LlrpResourceConflictException>(() => plan.StartAsync(reader, InventoryResourceLifetime.RemoveOnStop, token));
        Assert.Equal("review_required", plan.Show(reader).Authority);
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.ClearAsync(reader, token));
        await plan.ReleaseAsync(reader, token);
        await plan.ClearAsync(reader, token);
        Assert.Null(plan.Show(reader).Definition);
        Assert.Single((await reader.ObserveResourcesAsync(token)).RoSpecs);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
    }

    [Fact]
    public async Task PlanFilesRoundTripLocallyAndRejectInvalidGraphWithoutChangingDefinition()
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
        await intent.SetAsync(reader, ["--attached-data", "on", "--attached-bank", "2", "--attached-word-count", "4"], token);
        var settings = await intent.GetAsync(reader, token);
        var local = new InventoryPlanSession();
        received.Clear();
        await local.CompileAsync(reader, settings, false, token);
        var before = local.Show(reader).Definition!;
        Assert.Single(before.AccessSpecHex);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            local.Export(reader, path, false, token);
            var original = File.ReadAllText(path);
            Assert.Throws<IOException>(() => local.Export(reader, path, false, token));
            Assert.Equal(original, File.ReadAllText(path));
            local.Export(reader, path, true, token);
            Assert.Equal(original, File.ReadAllText(path));
            Assert.Throws<CliUsageException>(() => local.Import(reader, path, false, token));
            local.Import(reader, path, true, token);
            local.Validate(reader);
            Assert.Equal(before.RoSpecHex, local.Show(reader).Definition!.RoSpecHex);
            Assert.Equal(before.AccessSpecHex, local.Show(reader).Definition!.AccessSpecHex);

            var doc = System.Text.Json.JsonSerializer.Deserialize<PlanFileDocument>(original,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            foreach (var bad in new[]
            {
                doc with { ProtocolVersion = "Version20" },
                doc with { SchemaVersion = 2 },
                doc with { RoSpecHex = doc.RoSpecHex + "00" },
                doc with { RoSpecHex = doc.AccessSpecHex[0] },
                doc with { AccessSpecHex = [doc.AccessSpecHex[0], doc.AccessSpecHex[0]] },
                doc with { AccessSpecHex = [doc.RoSpecHex] },
            })
            {
                File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(bad,
                    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
                Assert.Throws<CliUsageException>(() => local.Import(reader, path, true, token));
                Assert.Equal(before.RoSpecHex, local.Show(reader).Definition!.RoSpecHex);
                Assert.Equal(before.AccessSpecHex, local.Show(reader).Definition!.AccessSpecHex);
            }
            var plan = PlanFileCodec.Decode(reader, doc);
            var ro = Assert.IsType<LlrpNet.Protocol.Parameters.V1_0_1.ROSpec>(plan.RoSpec);
            var access = Assert.IsType<LlrpNet.Protocol.Parameters.V1_0_1.AccessSpec>(plan.AccessSpecs[0]);
            Assert.Throws<CliUsageException>(() => PlanFileCodec.ValidateStructure(reader, plan with { RoSpec = ro with { ROSpecID = 0 } }));
            Assert.Throws<CliUsageException>(() => PlanFileCodec.ValidateStructure(reader, plan with { AccessSpecs = [access with { ROSpecID = 0 }] }));
            File.WriteAllText(path, original.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"schemaVersion\": 1"));
            Assert.Throws<CliUsageException>(() => local.Import(reader, path, true, token));
            Assert.Empty(received);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TypedTreeEditsAreLocalAndFailedReplacementPreservesDefinition()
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
        var plan = new InventoryPlanSession();
        var settings = await intent.GetAsync(reader, token);
        received.Clear();
        await plan.CompileAsync(reader, settings, false, token);
        var before = plan.Show(reader).Definition!;
        var priority = Assert.Single(plan.Tree(reader, "rospec.Priority").Fields);
        Assert.True(priority.Editable);
        Assert.Equal("Byte", priority.Type);
        string newPriority = priority.Value == "1" ? "2" : "1";
        plan.SetField(reader, priority.Path, newPriority, token);
        Assert.Equal(newPriority, Assert.Single(plan.Tree(reader, priority.Path).Fields).Value);
        Assert.NotEqual(before.RoSpecHex, plan.Show(reader).Definition!.RoSpecHex);
        var edited = plan.Show(reader).Definition!;
        var state = Assert.Single(plan.Tree(reader, "rospec.CurrentState").Fields);
        Assert.Equal("enum", state.Kind);
        Assert.Contains("Disabled", state.Choices);
        Assert.Throws<CliUsageException>(() => plan.SetField(reader, "rospec.Priority", "256", token));
        Assert.Throws<CliUsageException>(() => plan.SetField(reader, "rospec.ROSpecID", "0", token));
        Assert.Throws<CliUsageException>(() => plan.SetField(reader, "rospec.CurrentState", "99", token));
        Assert.Throws<CliUsageException>(() => plan.SetField(reader, "rospec", "1", token));
        Assert.Equal(edited.RoSpecHex, plan.Show(reader).Definition!.RoSpecHex);
        var antennas = plan.Tree(reader, "rospec.SpecParameterItems.0.AntennaIDs");
        var first = Assert.Single(antennas.Fields, f => f.Path.EndsWith(".AntennaIDs.0"));
        string next = first.Value == "1" ? "2" : "1";
        plan.SetField(reader, first.Path, next, token);
        Assert.Equal(next, Assert.Single(plan.Tree(reader, first.Path).Fields).Value);
        Assert.Throws<CliUsageException>(() => plan.SetField(reader, "rospec.SpecParameterItems.0.AntennaIDs.999", "1", token));
        plan.Validate(reader);
        Assert.Empty(received);
        Assert.Equal(settings, await intent.GetAsync(reader, token));
    }

    [Fact]
    public async Task CompoundAndStructuralEditsValidateOnlyFinalCandidateAndNeverDeploy()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
            Device = new LlrpDevice.Virtual.VirtualDeviceOptions
            {
                Capabilities = LlrpDevice.Virtual.VirtualDeviceOptions.CreateDefaultCapabilities() with
                {
                    MaxNumInventoryParameterSpecsPerAISpec = 1,
                },
            },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        await intent.SetAsync(reader, ["--attached-data", "on", "--attached-bank", "2", "--attached-word-count", "4"], token);
        var settings = await intent.GetAsync(reader, token);
        var plan = new InventoryPlanSession();
        received.Clear();
        await plan.CompileAsync(reader, settings, false, token);
        var before = plan.Show(reader).Definition!;
        Assert.Single(before.AccessSpecHex);
        string Value(string path) => Assert.Single(plan.Tree(reader, path).Fields).Value!;
        string originalId = Value("rospec.ROSpecID");
        string nextId = originalId == "42" ? "43" : "42";
        Assert.Throws<CliUsageException>(() => plan.Edit(reader, ["set", "rospec.ROSpecID", nextId], token));
        Assert.Equal(before.RoSpecHex, plan.Show(reader).Definition!.RoSpecHex);
        plan.Edit(reader, ["set", "rospec.ROSpecID", nextId, "--then", "set", "accessspecs.0.ROSpecID", nextId], token);
        Assert.Equal(nextId, Value("rospec.ROSpecID"));
        Assert.Equal(nextId, Value("accessspecs.0.ROSpecID"));
        var paired = plan.Show(reader).Definition!;
        Assert.Throws<CliUsageException>(() => plan.Edit(reader,
            ["set", "rospec.Priority", "2", "--then", "set", "accessspecs.0.ROSpecID", "0"], token));
        Assert.Equal(paired.RoSpecHex, plan.Show(reader).Definition!.RoSpecHex);
        Assert.Equal(paired.AccessSpecHex, plan.Show(reader).Definition!.AccessSpecHex);

        string oldAccessId = Value("accessspecs.0.AccessSpecID");
        string newAccessId = oldAccessId == "42" ? "43" : "42";
        Assert.Throws<CliUsageException>(() => plan.Edit(reader, ["insert", "accessspecs", "1", "@accessspecs.0"], token));
        plan.Edit(reader, ["insert", "accessspecs", "1", "@accessspecs.0", "--then", "set", "accessspecs.1.AccessSpecID", newAccessId], token);
        Assert.Equal(2, plan.Show(reader).Definition!.AccessSpecCount);
        plan.Edit(reader, ["move", "accessspecs", "1", "0"], token);
        Assert.Equal(newAccessId, Value("accessspecs.0.AccessSpecID"));
        Assert.Equal(oldAccessId, Value("accessspecs.1.AccessSpecID"));
        plan.Edit(reader, ["remove", "accessspecs", "0"], token);
        Assert.Equal(paired.AccessSpecHex, plan.Show(reader).Definition!.AccessSpecHex);
        plan.Edit(reader, ["insert", "accessspecs", "0", "hex:" + paired.AccessSpecHex[0], "--then", "remove", "accessspecs", "1"], token);
        Assert.Equal(paired.AccessSpecHex, plan.Show(reader).Definition!.AccessSpecHex);

        const string antennas = "rospec.SpecParameterItems.0.AntennaIDs";
        plan.Edit(reader, ["set", antennas + ".0", "1", "--then", "insert", antennas, "1", "2"], token);
        Assert.Equal("1", Value(antennas + ".0"));
        Assert.Equal("2", Value(antennas + ".1"));
        plan.Edit(reader, ["move", antennas, "1", "0"], token);
        Assert.Equal("2", Value(antennas + ".0"));
        plan.Edit(reader, ["remove", antennas, "0"], token);
        Assert.Equal("1", Value(antennas + ".0"));

        var report = reader.Registry.DecodeParameter(reader.NegotiatedVersion,
            Convert.FromHexString(plan.Show(reader).Definition!.RoSpecHex)).Parameter;
        var ro = Assert.IsType<LlrpNet.Protocol.Parameters.V1_0_1.ROSpec>(report);
        Assert.NotNull(ro.ROReportSpec);
        string reportHex = Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, ro.ROReportSpec!));
        plan.Edit(reader, ["unset", "rospec.ROReportSpec"], token);
        Assert.Equal("absent", Assert.Single(plan.Tree(reader, "rospec.ROReportSpec").Fields).Kind);
        plan.Edit(reader, ["replace", "rospec.ROReportSpec", "hex:" + reportHex], token);
        Assert.Equal("parameter", plan.Tree(reader, "rospec.ROReportSpec").Fields[0].Kind);
        Assert.Throws<CliUsageException>(() => plan.Edit(reader, ["unset", "rospec.ROBoundarySpec"], token));
        var previous = plan.Show(reader).Definition!;
        Assert.Throws<CliUsageException>(() => plan.SetField(reader, antennas + ".0", "65535", token));
        Assert.Throws<CliUsageException>(() => plan.Edit(reader, ["remove", "rospec.SpecParameterItems", "0"], token));
        const string inventoryParameters = "rospec.SpecParameterItems.0.InventoryParameterSpecItems";
        Assert.Throws<CliUsageException>(() => plan.Edit(reader, ["insert", inventoryParameters, "1", "@" + inventoryParameters + ".0"], token));
        Assert.Equal(previous.RoSpecHex, plan.Show(reader).Definition!.RoSpecHex);
        Assert.Throws<CliUsageException>(() => plan.Edit(reader, ["replace", "rospec.ROReportSpec", "@accessspecs.0"], token));
        plan.Validate(reader);
        Assert.Empty(received);
        Assert.Equal(settings, await intent.GetAsync(reader, token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedDeploymentRequiresExplicitReviewAndNeverRetries(bool loseConnection)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101,
                CloseConnectionAfterRequestMessageTypes = loseConnection
                    ? new HashSet<ushort> { V101.ADD_ROSPEC.MessageType } : new HashSet<ushort>(),
                ErrorResponseForMessageTypes = loseConnection ? new Dictionary<ushort, LlrpDeviceServerErrorResponse>()
                    : new Dictionary<ushort, LlrpDeviceServerErrorResponse>
                    {
                        [V101.ADD_ROSPEC.MessageType] = new(100, "injected Plan add rejection"),
                    },
            },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var settings = (await reader.GetDefaultSettingsAsync(token)).Settings.Inventory!;
        var plan = new InventoryPlanSession();
        await plan.CompileAsync(reader, settings, false, token);
        var original = plan.Show(reader).Definition!.RoSpecHex;
        received.Clear();
        await Assert.ThrowsAnyAsync<Exception>(() => plan.StartAsync(reader, InventoryResourceLifetime.RemoveOnStop, token));
        Assert.True(plan.NeedsReview);
        Assert.True(plan.HasDefinition);
        Assert.Equal(1, received.Count(m => m == V101.ADD_ROSPEC.MessageType));
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.StartAsync(reader, InventoryResourceLifetime.RemoveOnStop, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.CompileAsync(reader, settings, true, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.ClearAsync(reader, token));
        Assert.Empty(received);
        if (reader.IsConnected)
        {
            var view = plan.Show(reader);
            Assert.Equal("review_required", view.Authority);
            Assert.False(view.ConfirmedDeployment);
            Assert.Equal(original, view.Definition!.RoSpecHex);
            await plan.ReleaseAsync(reader, token);
            Assert.Empty(received);
            Assert.False(plan.NeedsReview);
            Assert.Equal("none", plan.Show(reader).Authority);
        }
        else
        {
            plan.Reset();
            Assert.False(plan.HasDefinition);
            Assert.False(plan.NeedsReview);
        }
    }
}
