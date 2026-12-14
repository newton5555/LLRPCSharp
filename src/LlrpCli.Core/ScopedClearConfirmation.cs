using LlrpNet.Protocol.Parameters;
using LlrpSdk;

namespace LlrpCli.Commands;

internal sealed record ScopedClearPreview(string Action, string Confirmation, ExpertResourceRow[] Resources, ExpertResourceRow[] Related,
    string Message);

internal static class ScopedClearConfirmation
{
    public static async Task<ScopedClearPreview?> ConfirmAsync(LlrpReader reader, bool plan, PlanSessionView? planView,
        string[] args, OperationConfirmation confirmations, CancellationToken token)
    {
        string action = plan ? "plan.clear" : "inventory.clear";
        var parsed = OperationConfirmation.Parse(args);
        if (parsed.Values.Length != 0 || parsed.Authorization is not null)
        {
            throw new CliUsageException("Use " + action.Replace('.', ' ') + " [--confirm TOKEN]; --yes does not authorize resource removal.");
        }
        if (plan && (planView?.Definition is null || planView.Authority == "review_required"))
        {
            throw new InvalidOperationException("No local Plan or unresolved Plan authority; inspect and release before clearing.");
        }
        string connectionId = reader.ConnectionId;
        var claim = reader.AppliedInventory;
        if (claim is not null && claim.IsCallerAuthored != plan)
        {
            throw new InvalidOperationException("Use the clear workflow that owns the current deployment.");
        }
        if (claim is null)
        {
            confirmations.Invalidate();
            if (parsed.Token is not null)
            {
                throw new CliUsageException("Deployment disappeared; confirmation is stale.");
            }
            // The SDK still checks any internal scoped authority before clearing.
            return null;
        }
        if (plan && (planView?.ConfirmedDeployment != true || planView.AppliedRoSpecId != claim.RoSpecId))
        {
            throw new InvalidOperationException("No matching confirmed Plan deployment.");
        }
        var snapshot = await reader.ObserveResourcesAsync(token);
        if (reader.ConnectionId != connectionId || !ReferenceEquals(reader.AppliedInventory, claim) ||
            reader.ObservedState != ReaderObservedState.Synchronized)
        {
            throw new InvalidOperationException("Deployment changed or observation is not synchronized.");
        }
        var roots = snapshot.RoSpecs.Where(p => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, true, p).Id == claim.RoSpecId).ToArray();
        var accesses = snapshot.AccessSpecs.Where(p => claim.AccessSpecIds.Contains(ExpertResourceDefinition.Identity(reader.NegotiatedVersion, false, p).Id)).ToArray();
        var related = snapshot.AccessSpecs.Where(p =>
        {
            var id = ExpertResourceDefinition.Identity(reader.NegotiatedVersion, false, p);
            return id.Target == claim.RoSpecId && !claim.AccessSpecIds.Contains(id.Id);
        }).ToArray();
        if (roots.Length != 1 || accesses.Length != claim.AccessSpecIds.Count || accesses.Length + related.Length > 128)
        {
            throw new InvalidOperationException("Managed graph missing or too large; inspect resources before clearing.");
        }
        string[] Encode(IEnumerable<ILlrpParameter> items, bool ro) => items
            .OrderBy(p => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, ro, p).Id)
            .Select(p => Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, p))).ToArray();
        var binding = new { planView, claim.RoSpecId, claim.AccessSpecIds, claim.ConfirmedAtUtc, reader.OperationState,
            Ro = Encode(roots, true), Access = Encode(accesses, false), Related = Encode(related, false) };
        if (parsed.Token is null)
        {
            var challenge = confirmations.Issue(connectionId, action, parsed.Values, OperationRisk.Review, binding);
            var rows = ExpertResourceWorkflow.Project(reader, true, roots).Items.Concat(ExpertResourceWorkflow.Project(reader, false, accesses).Items).ToArray();
            return new(action, challenge.Token, rows, ExpertResourceWorkflow.Project(reader, false, related).Items,
                "Review managed resources to remove. Local inventory intent is retained; Plan clear also discards its definition. SDK checks ownership before removal.");
        }
        if (!confirmations.Consume(connectionId, action, parsed.Values, OperationRisk.Review, binding, parsed.Token))
        {
            throw new CliUsageException("Clear confirmation is stale, used or mismatched; request a fresh preview.");
        }
        token.ThrowIfCancellationRequested();
        return null;
    }
}
