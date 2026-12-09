using LlrpSdk.Tests.Support;

namespace LlrpSdk.Tests;

public sealed class ResourceCoordinatorTests
{
    [Fact]
    public async Task ScopedAuthority_IsIndependentOfSessionAndKeepsLifetime()
    {
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var resources = new ResourceCoordinator((RoSpecService)reader.RoSpecs, (AccessSpecService)reader.AccessSpecs, () => new Llrp101ProtocolAdapter());
        var (authority, generation) = resources.BeginScopedDeployment(resources.CurrentGeneration, 7, [8u],
            InventoryResourceLifetime.RetainOnStop);
        var controller = new InventoryController(reader, 4);
        var first = controller.Create(null, 7, [8u], InventoryRuntimeState.Running);
        controller.Activate(first);
        controller.Complete(first);
        var second = controller.Create(null, 7, [8u], InventoryRuntimeState.Running);
        controller.Activate(second);
        Assert.Same(authority, resources.ScopedAuthority);
        Assert.Equal(7u, authority.RoSpecId);
        Assert.Equal(8u, Assert.Single(authority.AccessSpecIds));
        Assert.Equal(InventoryResourceLifetime.RetainOnStop, authority.Lifetime);
        Assert.True(resources.IsCurrentGeneration(generation));
        resources.InvalidateDeployment();
        Assert.Same(authority, resources.ScopedAuthority);
        Assert.False(resources.IsCurrentGeneration(generation));
        var conflict = Assert.Throws<LlrpResourceConflictException>(resources.EnsureUnclaimed);
        Assert.Equal(LlrpResourceConflictReason.ScopedPlanAuthority, conflict.Reason);
        Assert.Equal(7u, Assert.Single(conflict.RoSpecIds));
        Assert.Equal(8u, Assert.Single(conflict.AccessSpecIds));
        Assert.True(resources.ReleaseScoped(authority));
        Assert.Null(resources.ScopedAuthority);
        controller.CompleteCurrent();
    }

    [Fact]
    public async Task Reset_RejectsLateClaimAndOldReleaseCannotAffectSuccessor()
    {
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var resources = new ResourceCoordinator((RoSpecService)reader.RoSpecs, (AccessSpecService)reader.AccessSpecs, () => new Llrp101ProtocolAdapter());
        long beforeReset = resources.CurrentGeneration;
        var (old, generation) = resources.BeginScopedDeployment(beforeReset, 7, [], InventoryResourceLifetime.RemoveOnStop);
        resources.ResetConnectionAuthority();
        Assert.False(resources.IsCurrentGeneration(generation));
        Assert.Null(resources.ScopedAuthority);
        Assert.Throws<InvalidOperationException>(() => resources.BeginScopedDeployment(generation, 7, [], InventoryResourceLifetime.RemoveOnStop));
        var (next, nextGeneration) = resources.BeginScopedDeployment(resources.CurrentGeneration, 7, [], InventoryResourceLifetime.RetainOnStop);
        Assert.False(resources.ReleaseScoped(old));
        Assert.Same(next, resources.ScopedAuthority);
        Assert.True(resources.IsCurrentGeneration(nextGeneration));
        Assert.True(resources.ReleaseScoped(next));
        Assert.False(resources.IsCurrentGeneration(nextGeneration));
        Assert.Null(resources.ScopedAuthority);
    }
}
