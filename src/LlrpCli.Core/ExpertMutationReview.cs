using LlrpCli.Commands;
using LlrpSdk;

namespace LlrpCli;

internal sealed record ExpertPendingMutation(string Resource, uint Id, string Action);
internal sealed record ExpertReviewView(ExpertPendingMutation? Pending, bool ReviewRequired, string ObservedState,
    ExpertResourceList RoSpecs, ExpertResourceList AccessSpecs, string Message);

/// <summary>Connection-scoped conservative guard for expert mutations with uncertain outcomes.</summary>
internal sealed class ExpertMutationReview
{
    private ExpertPendingMutation? pending;
    public bool NeedsReview => pending is not null;

    public void EnsureReady()
    {
        if (pending is not null)
        {
            throw new InvalidOperationException("Previous expert mutation requires review. Run resources review, then resources review --yes after inspection.");
        }
    }

    public void RequireReview(string resource, uint id, string action) => pending = new(resource, id, action);
    public void Reset() => pending = null;

    public async Task<T> ExecuteAsync<T>(string resource, uint id, string action, Func<Task<T>> operation)
    {
        EnsureReady();
        try
        {
            return await operation();
        }
        catch
        {
            // A rejected or interrupted multi-stage action may have partially changed the reader.
            // Do not infer the resulting state or retry automatically.
            pending = new(resource, id, action);
            throw;
        }
    }

    public Task ExecuteAsync(string resource, uint id, string action, Func<Task> operation) =>
        ExecuteAsync(resource, id, action, async () => { await operation(); return true; });

    public async Task<ExpertReviewView> ReviewAsync(LlrpReader reader, bool acknowledge, CancellationToken token)
    {
        var before = pending;
        var snapshot = await reader.ObserveResourcesAsync(token);
        var ro = ExpertResourceWorkflow.Project(reader, true, snapshot.RoSpecs);
        var access = ExpertResourceWorkflow.Project(reader, false, snapshot.AccessSpecs);
        token.ThrowIfCancellationRequested();
        if (reader.ObservedState != ReaderObservedState.Synchronized)
        {
            throw new InvalidOperationException("Resource observation is not synchronized; review remains required.");
        }
        if (acknowledge)
        {
            pending = null;
        }
        return new(before, NeedsReview, reader.ObservedState.ToString(), ro, access,
            before is null ? "Resource observation refreshed; no pending expert review"
            : acknowledge ? "Expert review acknowledged; no device mutation was performed"
            : "Inspect current resources; use resources review --yes to acknowledge. No outcome inferred.");
    }
}
