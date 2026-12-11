using LlrpSdk;

namespace LlrpCli.Commands;

internal sealed record ResourceDeletionView(string Outcome, ExpertResourceRow Target, ExpertResourceRow[] Related,
    string? Confirmation, string Message);

internal static class ExpertResourceDeletion
{
    public static async Task<ResourceDeletionView> RunAsync(LlrpReader reader, bool ro, string[] args,
        OperationConfirmation confirmations, ExpertMutationReview review, CancellationToken token)
    {
        review.EnsureReady();
        var parsed = OperationConfirmation.Parse(args);
        uint id = ExpertResourceWorkflow.ParseSessionTarget(parsed.Values, false);
        if (parsed.Authorization is not null)
        {
            throw new CliUsageException("Individual deletion uses --confirm, not --authorize.");
        }
        var snapshot = await reader.ObserveResourcesAsync(token);
        if (reader.ObservedState != ReaderObservedState.Synchronized)
        {
            throw new InvalidOperationException("Resource observation is not synchronized; cannot confirm deletion.");
        }
        var resources = ro ? snapshot.RoSpecs : snapshot.AccessSpecs;
        var target = resources.SingleOrDefault(p => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, ro, p).Id == id)
            ?? throw new CliUsageException("The requested resource ID was not found.");
        var targetRow = ExpertResourceWorkflow.Project(reader, ro, [target]).Items.Single();
        var related = ro ? snapshot.AccessSpecs.Where(p => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, false, p).Target == id).ToArray() : [];
        if (related.Length > 128)
        {
            throw new CliUsageException("Too many related AccessSpecs for a bounded deletion preview.");
        }
        var relatedRows = ExpertResourceWorkflow.Project(reader, false, related).Items;
        string connectionId = reader.ConnectionId;
        string operation = ExpertResourceDefinition.Root(ro) + ".delete";
        var binding = new
        {
            Target = Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, target)),
            Related = related.OrderBy(p => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, false, p).Id)
                .Select(p => Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, p))).ToArray(),
            targetRow.ManagedOrReserved,
            RelatedAuthority = relatedRows.OrderBy(row => row.Id).Select(row => row.ManagedOrReserved).ToArray(),
            reader.OperationState,
            Applied = reader.AppliedInventory?.RoSpecId,
        };
        if (parsed.Token is null)
        {
            var challenge = confirmations.Issue(connectionId, operation, parsed.Values, OperationRisk.Review, binding);
            return new("preview", targetRow, relatedRows, challenge.Token,
                "Review the exact resource and any linked AccessSpecs. Confirm to delete only the selected resource; device-side cascades may occur.");
        }
        if (!confirmations.Consume(connectionId, operation, parsed.Values, OperationRisk.Review, binding, parsed.Token))
        {
            throw new CliUsageException("Deletion confirmation is stale, used or mismatched. Request a fresh preview.");
        }
        token.ThrowIfCancellationRequested();
        if (reader.ConnectionId != connectionId)
        {
            throw new InvalidOperationException("Reader connection changed; request a fresh preview.");
        }
        await review.ExecuteAsync(targetRow.Type, id, "delete", () => ExpertResourceWorkflow.ControlAsync(reader, ro, "delete", id, token));
        return new("acknowledged", targetRow, relatedRows, null,
            "Selected resource deletion acknowledged; refresh resources to inspect resulting state.");
    }
}
