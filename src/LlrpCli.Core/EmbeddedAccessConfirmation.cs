using LlrpNet.Protocol.Parameters;
using LlrpSdk;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpCli.Commands;

internal sealed record EmbeddedAccessRisk(uint Id, uint Target, string Risk, string[] Operations);
internal sealed record EmbeddedAccessPreview(string Action, string Risk, string Confirmation, string? Authorization,
    EmbeddedAccessRisk[] Resources, string Message);

internal static class EmbeddedAccessConfirmation
{
    internal static OperationRisk Classify(ILlrpParameter op) => op switch
    {
        P101.C1G2Read or P11.C1G2Read or P20.C1G2Read => OperationRisk.Direct,
        P101.C1G2Write or P11.C1G2Write or P20.C1G2Write or
            P101.C1G2BlockWrite or P11.C1G2BlockWrite or P20.C1G2BlockWrite or
            P101.C1G2BlockErase or P11.C1G2BlockErase or P20.C1G2BlockErase => OperationRisk.Review,
        P101.C1G2Lock l when l.C1G2LockPayloadItems.Count > 0 && l.C1G2LockPayloadItems.All(p => (long)p.Privilege is 0 or 3) => OperationRisk.Review,
        P11.C1G2Lock l when l.C1G2LockPayloadItems.Count > 0 && l.C1G2LockPayloadItems.All(p => (long)p.Privilege is 0 or 3) => OperationRisk.Review,
        P20.C1G2Lock l when l.C1G2LockPayloadItems.Count > 0 && l.C1G2LockPayloadItems.All(p => (long)p.Privilege is 0 or 3) => OperationRisk.Review,
        // Kill, permanent lock and unsupported/custom operation shapes are never assumed reversible.
        _ => OperationRisk.Strong,
    };

    internal static EmbeddedAccessRisk Describe(ILlrpParameter root)
    {
        var (id, target, ops, opaque) = root switch
        {
            P101.AccessSpec a => (a.AccessSpecID, a.ROSpecID, a.AccessCommand.AccessCommandOpSpecItems,
                a.CustomItems.Count != 0 || a.AccessCommand.CustomItems.Count != 0 || a.AccessCommand.AirProtocolTagSpec is not P101.C1G2TagSpec),
            P11.AccessSpec a => (a.AccessSpecID, a.ROSpecID, a.AccessCommand.AccessCommandOpSpecItems,
                a.CustomItems.Count != 0 || a.AccessCommand.CustomItems.Count != 0 || a.AccessCommand.AirProtocolTagSpec is not P11.C1G2TagSpec),
            P20.AccessSpec a => (a.AccessSpecID, a.ROSpecID, a.AccessCommand.AccessCommandOpSpecItems,
                a.CustomItems.Count != 0 || a.AccessCommand.CustomItems.Count != 0 || a.AccessCommand.AirProtocolTagSpec is not P20.C1G2TagSpec),
            _ => throw new CliUsageException("Unsupported AccessSpec root."),
        };
        var risk = opaque || ops.Count == 0 ? OperationRisk.Strong : ops.Max(Classify);
        string[] names = ops.Select(p => p.GetType().Name).Take(128).ToArray();
        if (opaque) { names = [.. names, "Unknown/custom effects"]; }
        return new(id, target, risk.ToString(), names);
    }

    internal static async Task<EmbeddedAccessPreview?> ConfirmObservedAsync(LlrpReader reader, bool ro, uint id,
        string action, ConfirmationArguments parsed, OperationConfirmation confirmations, CancellationToken token)
    {
        var snapshot = await reader.ObserveResourcesAsync(token);
        if (reader.ObservedState != ReaderObservedState.Synchronized)
        {
            throw new InvalidOperationException("Resource observation is not synchronized.");
        }
        var roots = snapshot.AccessSpecs.Where(p =>
        {
            var identity = ExpertResourceDefinition.Identity(reader.NegotiatedVersion, false, p);
            return ro ? identity.Target == id || identity.Target == 0 : identity.Id == id;
        }).ToArray();
        var target = (ro ? snapshot.RoSpecs : snapshot.AccessSpecs)
            .SingleOrDefault(p => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, ro, p).Id == id);
        // Leave missing-target error classification and authority checks to SDK.
        return Confirm(reader, action, parsed, roots, target is null ? null :
            Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, target)), confirmations, token);
    }

    internal static EmbeddedAccessPreview? Confirm(LlrpReader reader, string action, ConfirmationArguments parsed,
        IReadOnlyList<ILlrpParameter> roots, object? context, OperationConfirmation confirmations, CancellationToken token)
    {
        if (roots.Count > 128)
        {
            throw new CliUsageException("Too many AccessSpecs to review safely.");
        }
        var rows = roots.Select(Describe).OrderBy(r => r.Id).ToArray();
        var risk = rows.Length == 0 ? OperationRisk.Direct : rows.Max(r => Enum.Parse<OperationRisk>(r.Risk));
        if (risk == OperationRisk.Direct)
        {
            confirmations.Invalidate();
            if (parsed.Token is not null) { throw new CliUsageException("No current risky operation to confirm."); }
            return null;
        }
        // Exact definition bytes and the requested operation bind approval, including wildcard associations.
        var binding = new { context, reader.OperationState, Applied = reader.AppliedInventory?.RoSpecId,
            Definitions = roots.OrderBy(p => Describe(p).Id).Select(p =>
                Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, p))).ToArray() };
        string? phrase = risk == OperationRisk.Strong ? "IRREVERSIBLE " + action : null;
        if (parsed.Token is null)
        {
            var c = confirmations.Issue(reader.ConnectionId, action, parsed.Values, risk, binding, phrase);
            return new(action, risk.ToString(), c.Token, phrase, rows,
                "Review embedded access operations. They may execute repeatedly or on multiple matching tags. Confirm only the intended resource graph.");
        }
        if (!confirmations.Consume(reader.ConnectionId, action, parsed.Values, risk, binding, parsed.Token, parsed.Authorization))
        {
            throw new CliUsageException("Embedded access confirmation stale, used or mismatched.");
        }
        token.ThrowIfCancellationRequested();
        return null;
    }
}
