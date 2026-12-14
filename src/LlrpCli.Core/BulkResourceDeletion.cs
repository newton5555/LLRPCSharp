using LlrpNet.Protocol.Parameters;
using LlrpSdk;

namespace LlrpCli.Commands;

internal sealed record BulkDeletionView(string Outcome, ExpertResourceRow[] Resources, string? Confirmation,
    string? Authorization, bool ReviewRequired, string Message);

internal static class BulkResourceDeletion
{
    public static async Task<BulkDeletionView> RunAsync(LlrpReader reader, string[] args,
        OperationConfirmation confirmations, ExpertMutationReview review, CancellationToken token)
    {
        review.EnsureReady();
        var parsed = OperationConfirmation.Parse(args);
        if (parsed.Values.Length != 0)
        {
            throw new CliUsageException("Use resources delete-all [--authorize PHRASE --confirm TOKEN].");
        }
        if (reader.OperationState != ReaderOperationState.Idle || reader.AppliedInventory?.IsCallerAuthored == true)
        {
            throw new InvalidOperationException("Stop inventory and clear or release the Plan before bulk deletion.");
        }
        var connection = reader.ConnectionId;
        var snapshot = await reader.ObserveResourcesAsync(token);
        if (reader.ConnectionId != connection || reader.ObservedState != ReaderObservedState.Synchronized ||
            reader.OperationState != ReaderOperationState.Idle || reader.AppliedInventory?.IsCallerAuthored == true)
        {
            throw new InvalidOperationException("Current reader graph or authority is not ready for bulk deletion.");
        }
        if (snapshot.RoSpecs.Count + (long)snapshot.AccessSpecs.Count > 128)
        {
            throw new CliUsageException("Resource graph exceeds the bounded bulk deletion preview; use targeted operations.");
        }
        var rows = ExpertResourceWorkflow.Project(reader, true, snapshot.RoSpecs).Items
            .Concat(ExpertResourceWorkflow.Project(reader, false, snapshot.AccessSpecs).Items).ToArray();
        if (rows.Length == 0)
        {
            confirmations.Invalidate();
            if (parsed.Token is not null)
            {
                throw new CliUsageException("Resource graph changed; confirmation is stale.");
            }
            return new("unchanged", [], null, null, false, "No standard resources observed; no deletion sent.");
        }
        string[] Encode(IReadOnlyList<ILlrpParameter> roots, bool ro) => roots
            .OrderBy(p => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, ro, p).Id)
            .Select(p => Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, p))).ToArray();
        var binding = new { Ro = Encode(snapshot.RoSpecs, true), Access = Encode(snapshot.AccessSpecs, false),
            reader.OperationState, Applied = reader.AppliedInventory?.RoSpecId, Authority = reader.AppliedInventory?.ConfirmedAtUtc };
        const string action = "resources.delete-all";
        const string phrase = "DELETE ALL RESOURCES";
        if (parsed.Token is null)
        {
            var challenge = confirmations.Issue(connection, action, parsed.Values, OperationRisk.Strong, binding, phrase);
            return new("preview", rows, challenge.Token, phrase, false,
                "This removes ALL standard ROSpec and AccessSpec definitions, including foreign resources. Snapshot is not a device lock. No deletion sent.");
        }
        if (!confirmations.Consume(connection, action, parsed.Values, OperationRisk.Strong, binding, parsed.Token, parsed.Authorization))
        {
            throw new CliUsageException("Strong confirmation stale, used or mismatched; request a new preview.");
        }
        token.ThrowIfCancellationRequested();
        await review.ExecuteAsync("All standard resources", 0, "delete-all",
            () => reader.DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll, token));
        // Explicit observation/ack is required even after acknowledgment because the SDK revokes the claim.
        review.RequireReview("All standard resources", 0, "delete-all");
        return new("acknowledged", rows, null, null, true,
            "Bulk deletion acknowledged. Inspect resources with resources review, then acknowledge inspection. No automatic restart.");
    }
}
