using LlrpDevice.Server;
using LlrpDevice.Virtual;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Enumerations.V1_0_1;
using LlrpNet.Protocol.Messages.V1_0_1;
using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpNet.Protocol.Messages;
using LlrpSdk;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;

namespace Interop.Tests;

public sealed class VirtualDeviceSdkInteropTests
{
    private static VirtualLlrpDeviceHost CreateHost(
        LlrpDeviceServerOptions? serverOptions = null,
        VirtualDeviceOptions? deviceOptions = null) =>
        new(new VirtualLlrpDeviceHostOptions
        {
            Server = serverOptions ?? new LlrpDeviceServerOptions { Port = 0 },
            Device = deviceOptions ?? new VirtualDeviceOptions(),
        });

    private static LlrpReader CreateReader(int port) => LlrpReader.CreateBuilder("127.0.0.1")
        .WithPort(port)
        .WithConnectTimeout(TimeSpan.FromSeconds(2))
        .WithRequestTimeout(TimeSpan.FromSeconds(2))
        .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
        .Build();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawReadOnlyQueryAndInvalidFrame_DoNotEndInventory(bool customPlan)
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        await using var session = customPlan
            ? await reader.StartInventoryPlanAsync(
                await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token), timeout.Token)
            : await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        var id = reader.Protocol.NextMessageId();
        byte[] frame = reader.Registry.EncodeMessage(LlrpProtocolVersion.Version101, new GET_ROSPECS(id));
        var response = await reader.Protocol.TransactRawAsync(frame,
            (header, _) => header.MessageId == id && header.MessageType == GET_ROSPECS_RESPONSE.MessageType,
            cancellationToken: timeout.Token);
        Assert.Single(Assert.IsType<GET_ROSPECS_RESPONSE>(reader.Registry.DecodeMessage(response.Span)).ROSpecItems);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);

        await Assert.ThrowsAsync<LlrpProtocolException>(() =>
            reader.Protocol.SendRawAsync(new byte[3], timeout.Token));
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);

        await using var reports = session.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());
        await session.StopAsync(timeout.Token);
    }

    [Theory]
    [InlineData(765u)]
    [InlineData(14150u)]
    public async Task ResourceObservation_DoesNotAdoptOrReplaceScopedPlan(uint roSpecId)
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        var edited = plan with { RoSpec = Assert.IsType<ROSpec>(plan.RoSpec) with { ROSpecID = roSpecId, Priority = 3 } };
        await using var session = await reader.StartInventoryPlanAsync(edited, timeout.Token);

        var observed = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(roSpecId, Assert.IsType<ROSpec>(Assert.Single(observed.RoSpecs)).ROSpecID);
        Assert.True(observed.HasManagedInventory);
        Assert.False(observed.HasForeignResources);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        Assert.True(reader.AppliedInventory!.IsCallerAuthored);
        Assert.Null(reader.DesiredSettings?.Inventory);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);

        await reader.ReleaseInventoryPlanAsync(timeout.Token);
        observed = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.False(observed.HasManagedInventory);
        Assert.True(observed.HasForeignResources);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        await reader.RoSpecs.StopAsync(roSpecId, timeout.Token);
        await reader.RoSpecs.DisableAsync(roSpecId, timeout.Token);
        await reader.RoSpecs.DeleteAsync(roSpecId, timeout.Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reconnect_TreatsRetainedResourcesAsUnclaimed(bool customPlan)
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var settings = new InventorySettings();
        await using var old = customPlan
            ? await reader.StartInventoryPlanAsync(await reader.CompileInventoryPlanAsync(settings, timeout.Token),
                InventoryResourceLifetime.RetainOnStop, timeout.Token)
            : await reader.StartInventoryAsync(settings, timeout.Token);
        await old.StopAsync(timeout.Token);
        Assert.NotNull(reader.AppliedInventory);
        await reader.ReconnectAsync(timeout.Token);
        Assert.True(reader.IsConnected);
        Assert.Null(reader.AppliedInventory);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        var observed = Assert.IsType<ReaderResourceSnapshot>(reader.LastResourceSnapshot);
        Assert.Single(observed.RoSpecs);
        Assert.False(observed.HasManagedInventory);
        Assert.True(observed.HasForeignResources);
        if (!customPlan)
        {
            Assert.Same(settings, reader.DesiredSettings!.Inventory);
        }

        // Explicit takeover works without retaining the old connection's scoped lease.
        await using var next = await reader.StartInventoryAsync(settings, ResourceTakeoverPolicy.ReplaceAll, timeout.Token);
        await old.StopAsync(timeout.Token);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        await next.StopAsync(timeout.Token);
    }
    [Fact]
    public async Task ResourceObservation_CommandsDoNotRefreshOldSnapshot()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        await reader.ApplySettingsAsync(new ReaderSettings { Inventory = new InventorySettings() }, timeout.Token);
        var stopped = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
        Assert.Equal(ROSpecState.Disabled, Assert.IsType<ROSpec>(Assert.Single(stopped.RoSpecs)).CurrentState);

        await using var session = await reader.StartPreparedInventoryAsync(timeout.Token);
        Assert.Equal(ReaderObservedState.Stale, reader.ObservedState);
        Assert.Same(stopped, reader.LastResourceSnapshot);
        Assert.NotNull(reader.AppliedInventory?.SourceSettings);
        var running = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(ROSpecState.Active, Assert.IsType<ROSpec>(Assert.Single(running.RoSpecs)).CurrentState);
        await session.StopAsync(timeout.Token);
        Assert.Equal(ReaderObservedState.Stale, reader.ObservedState);
        await reader.ClearInventorySettingsAsync(timeout.Token);
        Assert.Equal(ReaderObservedState.Stale, reader.ObservedState);
        Assert.Same(running, reader.LastResourceSnapshot);
        Assert.Null(reader.AppliedInventory);
        Assert.Empty((await reader.ObserveResourcesAsync(timeout.Token)).RoSpecs);
        Assert.Equal(ReaderObservedState.Synchronized, reader.ObservedState);
    }
    [Fact]
    public async Task AppliedInventory_RemainsOwnedWhenStopped_AndIsNotReclaimedByObservation()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);

        var settings = new InventorySettings();
        await using var session = await reader.StartInventoryAsync(settings, timeout.Token);
        var applied = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        Assert.Equal(LlrpReader.ManagedInventoryRoSpecId, applied.RoSpecId);
        Assert.False(applied.IsCallerAuthored);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
        await session.StopAsync(timeout.Token);
        Assert.Same(applied, reader.AppliedInventory);
        var observed = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.True(observed.HasManagedInventory);
        Assert.False(observed.HasForeignResources);

        await reader.RoSpecs.DeleteAsync(applied.RoSpecId, timeout.Token);
        Assert.Null(reader.AppliedInventory);
        Assert.Same(settings, reader.DesiredSettings!.Inventory);
        observed = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.False(observed.HasManagedInventory);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
        Assert.Empty(await reader.RoSpecs.GetAllAsync(timeout.Token));
        Assert.Null(reader.AppliedInventory);
        await using var restarted = await reader.StartInventoryAsync(settings, timeout.Token);
        Assert.NotNull(reader.AppliedInventory);
        await using var reports = restarted.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());
        await restarted.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task QuerySettings_DoesNotAdoptUnclaimedDefaultId()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        await reader.RoSpecs.AddAsync(plan.RoSpec, timeout.Token);
        var settings = await reader.QuerySettingsAsync(timeout.Token);
        Assert.False(settings.Resources.HasManagedInventory);
        Assert.Null(settings.Settings.Inventory);
        Assert.Single(settings.Resources.RoSpecs);
        await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
        Assert.Null(reader.AppliedInventory);
        Assert.Null(reader.DesiredSettings);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.True(reader.LastResourceSnapshot!.HasForeignResources);
        Assert.False(reader.LastResourceSnapshot.HasManagedInventory);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
    }
    [Fact]
    public async Task SettingsPreserveForeign_RejectsUnclaimedDefaultIdAndExplicitReplaceAllWorks()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        var foreign = Assert.IsType<ROSpec>(plan.RoSpec) with { Priority = 3 };
        await reader.RoSpecs.AddAsync(foreign, timeout.Token);

        var conflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() =>
            reader.StartInventoryAsync(new InventorySettings(), timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.IdInUse, conflict.Reason);
        Assert.Equal(foreign.ROSpecID, Assert.Single(conflict.RoSpecIds));
        Assert.Empty(conflict.AccessSpecIds);
        Assert.Equal((byte)3, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).Priority);
        var applyConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() =>
            reader.ApplySettingsAsync(new ReaderSettings { Inventory = new InventorySettings() }, timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.IdInUse, applyConflict.Reason);
        Assert.Equal((byte)3, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).Priority);
        Assert.Null(reader.AppliedInventory);

        await using var recovered = await reader.StartInventoryAsync(new InventorySettings(),
            ResourceTakeoverPolicy.ReplaceAll, timeout.Token);
        Assert.NotNull(reader.AppliedInventory);
        Assert.NotEqual((byte)3, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).Priority);
        await recovered.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task RetainedPlan_RestartPreservesEditedGraphAndRejectsStaleStop()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true }
        }, timeout.Token);
        var ro = Assert.IsType<ROSpec>(plan.RoSpec);
        var edited = plan with { RoSpec = ro with { Priority = 3 } };
        await using var first = await reader.StartInventoryPlanAsync(edited, InventoryResourceLifetime.RetainOnStop, timeout.Token);
        var applied = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        await first.StopAsync(timeout.Token);
        Assert.Same(applied, reader.AppliedInventory);
        Assert.Equal(ROSpecState.Disabled, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).CurrentState);
        Assert.Single(await reader.AccessSpecs.GetAllAsync(timeout.Token));
        await reader.StopInventoryAsync(timeout.Token); // idempotent when stopped
        await using var second = await reader.StartPreparedInventoryAsync(timeout.Token);
        await first.StopAsync(timeout.Token);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        Assert.Same(applied, reader.AppliedInventory);
        Assert.Null(second.Settings);
        Assert.Equal((byte)3, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).Priority);
        await using var reports = second.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());
        await second.StopAsync(timeout.Token);
        await reader.ClearInventoryPlanAsync(timeout.Token);
        Assert.Null(reader.AppliedInventory);
        Assert.Empty(await reader.RoSpecs.GetAllAsync(timeout.Token));
        Assert.Empty(await reader.AccessSpecs.GetAllAsync(timeout.Token));
    }

    [Fact]
    public async Task RetainedPlan_ExternalWriteInvalidatesRestartAndClear()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        await using var session = await reader.StartInventoryPlanAsync(plan, InventoryResourceLifetime.RetainOnStop, timeout.Token);
        await session.StopAsync(timeout.Token);
        var ro = Assert.IsType<ROSpec>(plan.RoSpec);
        await reader.RoSpecs.DeleteAsync(ro.ROSpecID, timeout.Token);
        await reader.RoSpecs.AddAsync(ro with { Priority = 3 }, timeout.Token);
        Assert.Null(reader.AppliedInventory);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ClearInventoryPlanAsync(timeout.Token));
        Assert.Equal((byte)3, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).Priority);
        await reader.ReleaseInventoryPlanAsync(timeout.Token);
        await reader.RoSpecs.DeleteAsync(ro.ROSpecID, timeout.Token);
    }

    [Fact]
    public async Task EditedPlan_IsDeployedUnchanged_AndStopReleasesOnlyItsResources()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            ReportEveryNTags = 1,
            AttachedData = new AttachedDataOptions { Enabled = true }
        }, timeout.Token);
        var original = Assert.IsType<ROSpec>(plan.RoSpec);
        var edited = plan with { RoSpec = original with { Priority = 3 } };
        await using var session = await reader.StartInventoryPlanAsync(edited, timeout.Token);
        Assert.Null(session.Settings);
        var applied = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        Assert.True(applied.IsCallerAuthored);
        Assert.Equal(original.ROSpecID, applied.RoSpecId);
        Assert.Single(applied.AccessSpecIds);
        var deployed = Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token)));
        Assert.Equal((byte)3, deployed.Priority);
        Assert.Equal(ROSpecState.Active, deployed.CurrentState);
        Assert.Single(await reader.AccessSpecs.GetAllAsync(timeout.Token));
        var snapshot = await reader.QuerySettingsAsync(timeout.Token);
        Assert.Null(snapshot.Settings.Inventory);
        Assert.Single(snapshot.Resources.RoSpecs);
        Assert.Null(reader.DesiredSettings?.Inventory);
        await using var reports = session.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());
        await session.StopAsync(timeout.Token);
        Assert.Null(reader.AppliedInventory);
        Assert.Empty(await reader.RoSpecs.GetAllAsync(timeout.Token));
        Assert.Empty(await reader.AccessSpecs.GetAllAsync(timeout.Token));
        await using var restarted = await reader.StartInventoryPlanAsync(edited, timeout.Token);
        Assert.Equal((byte)3, Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token))).Priority);
    }

    [Fact]
    public async Task PlanDeployment_RejectsExistingResourcesWithoutReplacingThem()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        await reader.RoSpecs.AddAsync(plan.RoSpec, timeout.Token);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            reader.StartInventoryPlanAsync(plan, timeout.Token));
        var stillPresent = Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token)));
        Assert.Equal(ROSpecState.Disabled, stillPresent.CurrentState);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
    }

    [Fact]
    public async Task PlanDeployment_RejectsVersionMismatchAndInvalidBinding()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings
        {
            AttachedData = new AttachedDataOptions { Enabled = true }
        }, timeout.Token);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            reader.StartInventoryPlanAsync(plan with { ProtocolVersion = LlrpProtocolVersion.Version11 }, timeout.Token));
        var ro = Assert.IsType<ROSpec>(plan.RoSpec);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            reader.StartInventoryPlanAsync(plan with { RoSpec = ro with { ROSpecID = 123 } }, timeout.Token));
        Assert.Empty(await reader.RoSpecs.GetAllAsync(timeout.Token));
        Assert.Empty(await reader.AccessSpecs.GetAllAsync(timeout.Token));
    }

    [Fact]
    public async Task ReleasedPlan_LeavesDeviceGraphAndPreventsStaleSessionCleanup()
    {
        await using var host = CreateHost();
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings(), timeout.Token);
        await using var session = await reader.StartInventoryPlanAsync(plan, timeout.Token);
        var resourceConflict = await Assert.ThrowsAsync<LlrpResourceConflictException>(() =>
            reader.ApplySettingsAsync(new ReaderSettings { Inventory = new InventorySettings() }, timeout.Token));
        Assert.Equal(LlrpResourceConflictReason.ScopedPlanAuthority, resourceConflict.Reason);
        await reader.ReleaseInventoryPlanAsync(timeout.Token);
        await session.StopAsync(timeout.Token);
        var existing = Assert.IsType<ROSpec>(Assert.Single(await reader.RoSpecs.GetAllAsync(timeout.Token)));
        Assert.Equal(ROSpecState.Active, existing.CurrentState);
        // Explicit expert cleanup after authority transfer.
        await reader.RoSpecs.StopAsync(existing.ROSpecID, timeout.Token);
        await reader.RoSpecs.DisableAsync(existing.ROSpecID, timeout.Token);
        await reader.RoSpecs.DeleteAsync(existing.ROSpecID, timeout.Token);
    }

    [Fact]
    public async Task Unknown_message_receives_correlated_unsupported_message_error()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        uint messageId = reader.Protocol.NextMessageId();
        var request = new UnknownMessage(
            LlrpProtocolVersion.Version101,
            messageType: 999,
            messageId,
            payload: []);
        ReadOnlyMemory<byte> responseFrame = await reader.Protocol.TransactRawAsync(
            reader.Registry.EncodeMessage(LlrpProtocolVersion.Version101, request),
            (header, _) => header.MessageId == messageId && header.MessageType == ERROR_MESSAGE.MessageType,
            cancellationToken: timeout.Token);

        V101Messages.ERROR_MESSAGE response = Assert.IsType<V101Messages.ERROR_MESSAGE>(
            reader.Registry.DecodeMessage(responseFrame.Span));
        Assert.Equal(messageId, response.MessageId);
        Assert.Equal(StatusCode.M_UnsupportedMessage, response.LLRPStatus.StatusCode);
    }

    [Fact]
    public async Task DisableActiveRoSpec_is_strict_by_default_and_can_be_relaxed_for_compatibility()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await using (var strictHost = CreateHost())
        {
            await strictHost.StartAsync(timeout.Token);
            await using var reader = CreateReader(strictHost.BoundPort);
            await reader.ConnectAsync(timeout.Token);
            _ = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);

            V101Messages.DISABLE_ROSPEC_RESPONSE strictResponse = await reader.Protocol.TransactAsync<V101Messages.DISABLE_ROSPEC_RESPONSE>(
                new V101Messages.DISABLE_ROSPEC(reader.Protocol.NextMessageId(), 14150),
                cancellationToken: timeout.Token);
            Assert.Equal(StatusCode.M_ParameterError, strictResponse.LLRPStatus.StatusCode);
            Assert.Contains("active", strictResponse.LLRPStatus.ErrorDescription, StringComparison.OrdinalIgnoreCase);
        }

        await using (var compatibilityHost = CreateHost(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                AllowImplicitStopOnDisable = true,
            }))
        {
            await compatibilityHost.StartAsync(timeout.Token);
            await using var reader = CreateReader(compatibilityHost.BoundPort);
            await reader.ConnectAsync(timeout.Token);
            _ = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);

            _ = await reader.Protocol.TransactAsync<V101Messages.DISABLE_ROSPEC_RESPONSE>(
                new V101Messages.DISABLE_ROSPEC(reader.Protocol.NextMessageId(), 14150),
                cancellationToken: timeout.Token);
            V101Messages.GET_ROSPECS_RESPONSE response = await reader.Protocol.TransactAsync<V101Messages.GET_ROSPECS_RESPONSE>(
                new V101Messages.GET_ROSPECS(reader.Protocol.NextMessageId()),
                cancellationToken: timeout.Token);

            Assert.Equal(ROSpecState.Disabled, Assert.Single(response.ROSpecItems).CurrentState);
        }
    }

    [Fact]
    public async Task Llrp11Negotiation_and_inventory_workflow_complete_over_message_level_host()
    {
        await using var host = CreateHost(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                ProtocolVersion = LlrpProtocolVersion.Version11,
                Reports = new LlrpDeviceReportOptions
                {
                    ReportInterval = TimeSpan.FromMilliseconds(20),
                    ReportCount = 2,
                    Repeat = true,
                },
            });
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force11)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(LlrpNet.Core.Protocol.LlrpProtocolVersion.Version11, reader.NegotiatedVersion);
        ReaderCapabilities capabilities = await reader.RefreshCapabilitiesAsync(timeout.Token);
        Assert.Equal((ushort)4, capabilities.MaxNumberOfAntennas);

        await using InventorySession session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        await using IAsyncEnumerator<TagReport> reports = session.ReadReportsAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());
        AssertDefaultTagEpc(Convert.ToHexString(reports.Current.ElectronicProductCode.Span));
        await session.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task InventorySessionAndEventObserver_AreMutuallyExclusive()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        await using InventorySession session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        await using IAsyncEnumerator<TagReport> sessionReports = session.ReadReportsAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);
        Assert.True(await sessionReports.MoveNextAsync());
        EventHandler<TagReportEventArgs> handler = (_, _) => { };
        Assert.Throws<InvalidOperationException>(() => reader.TagsReported += handler);
        await session.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task EventObserverSelectedBeforeInventory_RejectsSessionReader()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        EventHandler<TagReportEventArgs> handler = (_, _) => { };
        reader.TagsReported += handler;
        try
        {
            await reader.ConnectAsync(timeout.Token);
            await using InventorySession session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
            await using var sessionReports = session.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
            await using var readerReports = reader.ReadTagReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await sessionReports.MoveNextAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await readerReports.MoveNextAsync());
            await session.StopAsync(timeout.Token);
        }
        finally
        {
            reader.TagsReported -= handler;
        }
    }

    [Fact]
    public async Task ReaderAsyncObserverSelected_RejectsSessionReader()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        await using InventorySession session = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        await using IAsyncEnumerator<TagReport> reports = reader.ReadTagReportsAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());
        await using var sessionReports = session.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await sessionReports.MoveNextAsync());
        Assert.Throws<InvalidOperationException>(() => reader.TagsReported += (_, _) => { });
        await session.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task DroppedAddRoSpecResponse_ProducesSdkRequestTimeout()
    {
        await using var host = CreateHost(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                DropResponseForMessageTypes = new HashSet<ushort> { ADD_ROSPEC.MessageType }
            });
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromMilliseconds(100))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        await Assert.ThrowsAsync<TimeoutException>(
            () => reader.StartInventoryAsync(new InventorySettings(), timeout.Token));
    }

    [Fact]
    public async Task InjectedAddRoSpecError_ProducesSdkOperationException()
    {
        await using var host = CreateHost(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                ErrorResponseForMessageTypes = new Dictionary<ushort, LlrpDeviceServerErrorResponse>
                {
                    [ADD_ROSPEC.MessageType] = new((ushort)StatusCode.M_ParameterError, "Injected ADD_ROSPEC failure.")
                }
            });
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        LlrpReaderOperationException exception = await Assert.ThrowsAsync<LlrpReaderOperationException>(
            () => reader.StartInventoryAsync(new InventorySettings(), timeout.Token));

        Assert.Equal((ushort)StatusCode.M_ParameterError, exception.StatusCode);
        Assert.Equal("Injected ADD_ROSPEC failure.", exception.ErrorDescription);
    }

    [Fact]
    public async Task ConnectionClose_TriggersAutomaticReconnectWithoutRestoringInventory()
    {
        await using var host = CreateHost(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                CloseConnectionAfterRequestMessageTypes = new HashSet<ushort> { GET_READER_CONFIG.MessageType }
            });
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .WithAutomaticReconnect(new LlrpAutomaticReconnectOptions(
                maximumAttempts: 3,
                initialDelay: TimeSpan.FromMilliseconds(20),
                maximumDelay: TimeSpan.FromMilliseconds(50)))
            .Build();

        var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool faulted = false;
        reader.ConnectionChanged += (_, args) =>
        {
            if (args.CurrentState == ReaderConnectionState.Faulted)
            {
                faulted = true;
            }
            else if (faulted && args.CurrentState == ReaderConnectionState.Ready)
            {
                reconnected.TrySetResult();
            }
        };

        await reader.ConnectAsync(timeout.Token);
        await Assert.ThrowsAnyAsync<Exception>(() => reader.Protocol.TransactAsync<GET_READER_CONFIG_RESPONSE>(
            new GET_READER_CONFIG(
                reader.Protocol.NextMessageId(),
                AntennaID: 0,
                RequestedData: GetReaderConfigRequestedData.All,
                GPIPortNum: 0,
                GPOPortNum: 0,
                CustomItems: []),
            cancellationToken: timeout.Token));
        await reconnected.Task.WaitAsync(timeout.Token);

        Assert.Equal(ReaderConnectionState.Ready, reader.ConnectionState);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
    }

    [Fact]
    public async Task TruncatedResponse_FaultsTheReceiveLoop()
    {
        await using var host = CreateHost(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                TruncateResponseForMessageTypes = new HashSet<ushort> { GET_ROSPECS.MessageType }
            });
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort).WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).Build();
        await reader.ConnectAsync(timeout.Token);

        await Assert.ThrowsAnyAsync<Exception>(() => reader.RoSpecs.GetAllAsync(timeout.Token));
        await Task.Delay(50, timeout.Token);
        Assert.Equal(ReaderConnectionState.Faulted, reader.ConnectionState);
    }

    [Fact]
    public async Task QueryAndApplySettings_RoundTripAgainstVirtualDevice()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        ReaderSettings initialSettings = (await reader.QuerySettingsAsync(timeout.Token)).Settings;
        ReaderConfiguration initial = initialSettings.Configuration;
        Assert.Equal(4, initial.Antennas.Count);
        Assert.Equal(LlrpSdk.KeepaliveTriggerType.None, initial.Keepalive.TriggerType);
        Assert.False(Assert.Single(initial.Gpos).GpoData);

        await reader.ApplySettingsAsync(new ReaderSettings
        {
            Configuration = initial with
            {
                Keepalive = new KeepaliveConfiguration
                {
                    TriggerType = LlrpSdk.KeepaliveTriggerType.Periodic,
                    IntervalMs = 1500
                },
                Gpos = [new GpoConfiguration { GpoPortNumber = 1, GpoData = true }]
            }
        }, timeout.Token);

        ReaderConfiguration updated = (await reader.QuerySettingsAsync(timeout.Token)).Settings.Configuration;
        Assert.Equal(LlrpSdk.KeepaliveTriggerType.Periodic, updated.Keepalive.TriggerType);
        Assert.Equal(1500U, updated.Keepalive.IntervalMs);
        Assert.True(Assert.Single(updated.Gpos).GpoData);
    }

    [Fact]
    public async Task ApplySettings_WithInventory_ContinuesAfterManagedConfigurationWrite()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        ReaderConfiguration configuration = (await reader.QuerySettingsAsync(timeout.Token)).Settings.Configuration;

        await reader.ApplySettingsAsync(new ReaderSettings
        {
            Configuration = configuration,
            Inventory = new InventorySettings { AntennaIds = [1] }
        }, timeout.Token);

        Assert.NotNull(reader.AppliedInventory?.SourceSettings);
        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        ReaderSettingsSnapshot deployed = await reader.QuerySettingsAsync(timeout.Token);
        Assert.Equal(InventoryRuntimeState.Disabled, deployed.Resources.ManagedRoSpecState);
        await reader.StartPreparedInventoryAsync(timeout.Token);
        Assert.Equal(ReaderResourceMode.HighLevelRunning, reader.ResourceMode);
        await reader.StopInventoryAsync(timeout.Token);
        await reader.ClearInventorySettingsAsync(timeout.Token);
    }

    [Fact]
    public async Task CliDefaultAndExpandedPlatformInventory_BothStartAndReportAgainstStrictReader()
    {
        InventoryRunEvidence cliDefault = await StartAndReceiveInventoryReportAsync(new InventorySettings());
        InventoryRunEvidence expandedPlatform = await StartAndReceiveInventoryReportAsync(
            new InventorySettings
            {
                AntennaIds = [1, 2, 3, 4],
                ModeIndex = 20,
                Tari = 12_500,
                AntennaConfigurations =
                [
                    CreateAntennaConfiguration(1),
                    CreateAntennaConfiguration(2),
                    CreateAntennaConfiguration(3),
                    CreateAntennaConfiguration(4),
                ],
            });

        Assert.Equal(cliDefault.Epc, expandedPlatform.Epc);
        Assert.Equal(new ushort[] { 1, 2, 3, 4 }, cliDefault.AntennaIds);
        Assert.Empty(cliDefault.AntennaConfigurationIds);
        Assert.Equal(new ushort[] { 1, 2, 3, 4 }, expandedPlatform.AntennaIds);
        Assert.Equal(new ushort[] { 1, 2, 3, 4 }, expandedPlatform.AntennaConfigurationIds);
        Assert.Equal((ushort)20, expandedPlatform.ModeIndex);
        Assert.Equal((ushort)12_500, expandedPlatform.Tari);
    }

    [Fact]
    public async Task QuerySettings_RehydratesManaged101InventoryFiltersAttachedDataAndState()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        var inventory = new InventorySettings
        {
            Session = 2,
            TagPopulationEstimate = 64,
            Filters =
            [
                new InventorySelectFilter
                {
                    MemoryBank = 1,
                    BitPointer = 32,
                    Mask = new byte[] { 0b_1010_0000 },
                    BitLength = 4,
                    MatchAction = InventorySelectAction.Select,
                    NonMatchAction = InventorySelectAction.DoNothing,
                }
            ],
            AttachedData = new AttachedDataOptions
            {
                Enabled = true,
                MemoryBank = 2,
                WordPointer = 3,
                WordCount = 2,
                AccessPassword = "00000000",
            },
        };

        await reader.ConnectAsync(timeout.Token);
        await reader.StartInventoryAsync(inventory, timeout.Token);
        try
        {
            ReaderSettingsSnapshot snapshot = await reader.QuerySettingsAsync(timeout.Token);
            InventorySettings managed = Assert.IsType<InventorySettings>(snapshot.Settings.Inventory);

            Assert.Equal(InventoryRuntimeState.Running, snapshot.Resources.ManagedRoSpecState);
            Assert.Equal((byte)2, managed.Session);
            Assert.Equal((ushort)64, managed.TagPopulationEstimate);
            InventorySelectFilter filter = Assert.Single(managed.Filters);
            Assert.Equal((ushort)4, filter.BitLength);
            Assert.Equal(new byte[] { 0b_1010_0000 }, filter.Mask);
            Assert.True(managed.AttachedData.Enabled);
            Assert.Equal((ushort)3, managed.AttachedData.WordPointer);
            Assert.Equal((ushort)2, managed.AttachedData.WordCount);
        }
        finally
        {
            await reader.StopInventoryAsync(timeout.Token);
        }
    }

    [Fact]
    public async Task ManagedAndRawSynchronizationFollowResourceContract()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(ReaderResourceMode.Idle, reader.ResourceMode);

        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings(), timeout.Token);

        await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        try
        {
            Assert.Equal(ReaderResourceMode.HighLevelRunning, reader.ResourceMode);
            IReadOnlyList<LlrpNet.Protocol.Parameters.ILlrpParameter> resources = await reader.RoSpecs.GetAllAsync(timeout.Token);
            Assert.Equal(2, resources.Count);
            Assert.Contains(resources, static resource =>
                Assert.IsType<LlrpNet.Protocol.Parameters.V1_0_1.ROSpec>(resource).ROSpecID == 600U);
            Assert.Contains(resources, static resource =>
                Assert.IsType<LlrpNet.Protocol.Parameters.V1_0_1.ROSpec>(resource).ROSpecID == 14150U);
        }
        finally
        {
            await reader.StopInventoryAsync(timeout.Token);
        }

        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        Assert.NotNull(reader.AppliedInventory?.SourceSettings);
        ReaderSettingsSnapshot stopped = await reader.QuerySettingsAsync(timeout.Token);
        Assert.NotNull(stopped.Settings.Inventory);
        Assert.Equal(InventoryRuntimeState.Disabled, stopped.Resources.ManagedRoSpecState);
        await reader.StartPreparedInventoryAsync(timeout.Token);
        Assert.Equal(ReaderResourceMode.HighLevelRunning, reader.ResourceMode);
        await reader.StopInventoryAsync(timeout.Token);
        _ = await reader.Protocol.TransactAsync<GET_ROSPECS_RESPONSE>(
            new GET_ROSPECS(reader.Protocol.NextMessageId()), cancellationToken: timeout.Token);
        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        Assert.NotNull(reader.AppliedInventory?.SourceSettings);
        await using InventorySession recovered = await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        Assert.Equal(ReaderResourceMode.HighLevelRunning, reader.ResourceMode);
        Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        await recovered.StopAsync(timeout.Token);

        await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(ReaderResourceMode.HighLevelConfigured, reader.ResourceMode);
        await reader.ClearInventorySettingsAsync(timeout.Token);
        Assert.Equal(ReaderResourceMode.Idle, reader.ResourceMode);
    }

    [Fact]
    public async Task ExpertRoSpec_StartExistingSessionReceivesReportsAndStopPreservesResource()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);

        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings(), timeout.Token);

        var afterExit = await reader.RoSpecs.GetAllAsync(timeout.Token);
        Assert.Contains(afterExit, static resource =>
            Assert.IsType<ROSpec>(resource).ROSpecID == 600U);

        await using InventorySession session = await reader.StartExistingRoSpecAsync(600, timeout.Token);
        await using IAsyncEnumerator<TagReport> reports = session.ReadReportsAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());
        Assert.Equal(600U, reports.Current.RoSpecId);

        await session.StopAsync(timeout.Token);
        Assert.Equal(InventoryRuntimeState.Disabled, session.State);
        var afterStop = await reader.RoSpecs.GetAllAsync(timeout.Token);
        Assert.Contains(afterStop, static resource =>
            Assert.IsType<ROSpec>(resource).ROSpecID == 600U);
    }

    [Fact]
    public async Task ManagedTakeover_PreserveForeignAndReplaceAllHaveExplicitResourceScopes()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);

        await reader.RoSpecs.AddDefaultAsync(600, new InventorySettings(), timeout.Token);

        await using InventorySession preserved = await reader.StartInventoryAsync(
            new InventorySettings(),
            ResourceTakeoverPolicy.PreserveForeign,
            timeout.Token);
        await preserved.StopAsync(timeout.Token);

        var preservedResources = await reader.RoSpecs.GetAllAsync(timeout.Token);
        Assert.Contains(preservedResources, static resource =>
            Assert.IsType<ROSpec>(resource).ROSpecID == 600U);
        Assert.Contains(preservedResources, static resource =>
            Assert.IsType<ROSpec>(resource).ROSpecID == 14150U);

        await using InventorySession replaced = await reader.StartInventoryAsync(
            new InventorySettings(),
            ResourceTakeoverPolicy.ReplaceAll,
            timeout.Token);
        var replacedResources = await reader.RoSpecs.GetAllAsync(timeout.Token);
        Assert.DoesNotContain(replacedResources, static resource =>
            Assert.IsType<ROSpec>(resource).ROSpecID == 600U);
        Assert.Contains(replacedResources, static resource =>
            Assert.IsType<ROSpec>(resource).ROSpecID == 14150U);
        await replaced.StopAsync(timeout.Token);
    }

    private static void AssertDefaultTagEpc(string epc) =>
        Assert.Contains(
            epc,
            VirtualInventoryDataSources.Default.Tags.Select(
                static tag => Convert.ToHexString(tag.ElectronicProductCode.Span)));

    private static async Task<InventoryRunEvidence> StartAndReceiveInventoryReportAsync(
        InventorySettings settings)
    {
        await using var host = CreateHost(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                UseStrictStandardInventoryProfile = true,
            },
            new VirtualDeviceOptions { Tags = [VirtualInventoryDataSources.Default.Tags[0]] });
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        await using InventorySession session = await reader.StartInventoryAsync(settings, timeout.Token);
        await using IAsyncEnumerator<TagReport> reports = session.ReadReportsAsync(timeout.Token)
            .GetAsyncEnumerator(timeout.Token);
        Assert.True(await reports.MoveNextAsync());

        TagReport report = reports.Current;
        ReaderSettingsSnapshot snapshot = await reader.QuerySettingsAsync(timeout.Token);
        InventorySettings managed = Assert.IsType<InventorySettings>(snapshot.Settings.Inventory);
        Assert.Equal(InventoryRuntimeState.Running, snapshot.Resources.ManagedRoSpecState);
        Assert.DoesNotContain((ushort)0, managed.AntennaIds);
        Assert.DoesNotContain(managed.AntennaConfigurations, static antenna => antenna.AntennaId == 0);

        var evidence = new InventoryRunEvidence(
            Convert.ToHexString(report.ElectronicProductCode.Span),
            managed.AntennaIds.ToArray(),
            managed.AntennaConfigurations.Select(static antenna => antenna.AntennaId).ToArray(),
            managed.ModeIndex,
            managed.Tari);
        await session.StopAsync(timeout.Token);
        return evidence;
    }

    private static InventoryAntennaConfiguration CreateAntennaConfiguration(ushort antennaId) => new()
    {
        AntennaId = antennaId,
        ReceiverSensitivityIndex = 1,
        TransmitPowerIndex = 20,
        HopTableId = 1,
        ChannelIndex = 1,
    };

    private sealed record InventoryRunEvidence(
        string Epc,
        IReadOnlyList<ushort> AntennaIds,
        IReadOnlyList<ushort> AntennaConfigurationIds,
        ushort ModeIndex,
        ushort Tari);

    [Fact]
    public async Task RawDeleteOfActiveManagedResource_EndsSessionAndRequiresExplicitTakeover()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        var desired = new InventorySettings { Session = 1, TagPopulationEstimate = 32 };
        await using InventorySession previous = await reader.StartInventoryAsync(desired, timeout.Token);

        _ = await reader.Protocol.TransactAsync<DELETE_ROSPEC_RESPONSE>(
            new DELETE_ROSPEC(reader.Protocol.NextMessageId(), 14150),
            cancellationToken: timeout.Token);

        Assert.Equal(InventoryRuntimeState.Disabled, previous.State);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        Assert.Same(desired, reader.DesiredSettings!.Inventory);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
        await using InventorySession recovered = await reader.RedeployInventoryAsync(ResourceTakeoverPolicy.ReplaceAll, timeout.Token);
        Assert.Equal(ReaderResourceMode.HighLevelRunning, reader.ResourceMode);
        Assert.Same(desired, recovered.Settings);
        await recovered.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task ExpertDeleteOfManagedRoSpec_RequiresExplicitRedeployment()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = CreateReader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        var desired = new InventorySettings { Session = 2, TagPopulationEstimate = 16 };
        await using InventorySession previous = await reader.StartInventoryAsync(desired, timeout.Token);

        await reader.RoSpecs.StopAsync(14150, timeout.Token);
        await reader.RoSpecs.DeleteAsync(14150, timeout.Token);

        Assert.Equal(InventoryRuntimeState.Disabled, previous.State);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        Assert.Same(desired, reader.DesiredSettings!.Inventory);

        await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Null(reader.AppliedInventory?.SourceSettings);
        Assert.Same(desired, reader.DesiredSettings!.Inventory);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.StartPreparedInventoryAsync(timeout.Token));
        Assert.Empty(await reader.RoSpecs.GetAllAsync(timeout.Token));
        await using InventorySession recovered = await reader.StartInventoryAsync(desired, timeout.Token);
        Assert.Equal(ReaderResourceMode.HighLevelRunning, reader.ResourceMode);
        Assert.Same(desired, recovered.Settings);
        await recovered.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task QuerySettings_DoesNotRequireStateSynchronizationBeforeManagedInventory()
    {
        await using var host = CreateHost();
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(2))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        _ = await reader.QuerySettingsAsync(timeout.Token);
        await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        try
        {
            Assert.Equal(ReaderOperationState.Inventorying, reader.OperationState);
        }
        finally
        {
            await reader.StopInventoryAsync(timeout.Token);
        }
    }

    [Fact]
    public async Task ManagedInventoryAndReadAccess_CompleteAgainstVirtualDevice()
    {
        // Arrival order is not an SDK contract when several EPCs are inventoried.
        var target = VirtualInventoryDataSources.Default.Tags.Single(tag => Convert.ToHexString(tag.ElectronicProductCode.Span) == "E28011710000020D056E9BEE");
        await using var host = CreateHost(deviceOptions: new VirtualDeviceOptions { Tags = [target] });
        await host.StartAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(5))
            .WithRequestTimeout(TimeSpan.FromSeconds(5))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();

        await reader.ConnectAsync(timeout.Token);
        await reader.StartInventoryAsync(new InventorySettings(), timeout.Token);
        try
        {
            await using IAsyncEnumerator<TagReport> reports = reader.ReadTagReportsAsync(timeout.Token)
                .GetAsyncEnumerator(timeout.Token);
            Assert.True(await reports.MoveNextAsync());
            TagReport inventoryReport = reports.Current;
            Assert.Equal("E28011710000020D056E9BEE", Convert.ToHexString(inventoryReport.ElectronicProductCode.Span));
            Assert.Equal(14150U, inventoryReport.RoSpecId);

            TagAccessResult result = await reader.ReadTagMemoryAsync(new ReadTagRequest
            {
                Selection = new TagSelection
                {
                    MemoryBank = TagMemoryBank.ElectronicProductCode,
                    BitPointer = 32,
                    BitLength = 96,
                    Mask = Enumerable.Repeat((byte)0xFF, 12).ToArray(),
                    Data = Convert.FromHexString("E28011710000020D056E9BEE"),
                },
                MemoryBank = TagMemoryBank.User,
                WordPointer = 0,
                WordCount = 2,
            }, TimeSpan.FromSeconds(5), timeout.Token);

            Assert.True(result.Operation.Success);
            Assert.Equal(new ushort[] { 0, 0 }, result.Operation.ReadData);
            Assert.NotNull(result.Tag.AccessSpecId);

            TagAccessResult write = await reader.WriteTagMemoryAsync(new WriteTagRequest
            {
                Selection = new TagSelection
                {
                    MemoryBank = TagMemoryBank.ElectronicProductCode,
                    BitPointer = 32,
                    BitLength = 96,
                    Mask = Enumerable.Repeat((byte)0xFF, 12).ToArray(),
                    Data = Convert.FromHexString("E28011710000020D056E9BEE"),
                },
                MemoryBank = TagMemoryBank.User,
                WordPointer = 1,
                WriteData = [0xABCD, 0x1234],
            }, TimeSpan.FromSeconds(5), timeout.Token);

            Assert.True(write.Operation.Success);
            Assert.Equal((ushort)2, write.Operation.WordsWritten);

            TagAccessResult readAfterWrite = await reader.ReadTagMemoryAsync(new ReadTagRequest
            {
                Selection = new TagSelection
                {
                    MemoryBank = TagMemoryBank.ElectronicProductCode,
                    BitPointer = 32,
                    BitLength = 96,
                    Mask = Enumerable.Repeat((byte)0xFF, 12).ToArray(),
                    Data = Convert.FromHexString("E28011710000020D056E9BEE"),
                },
                MemoryBank = TagMemoryBank.User,
                WordPointer = 1,
                WordCount = 2,
            }, TimeSpan.FromSeconds(5), timeout.Token);

            Assert.True(readAfterWrite.Operation.Success);
            Assert.Equal(new ushort[] { 0xABCD, 0x1234 }, readAfterWrite.Operation.ReadData);
        }
        finally
        {
            await reader.StopInventoryAsync(timeout.Token);
        }
    }
}
