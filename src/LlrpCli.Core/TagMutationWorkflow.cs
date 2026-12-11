using LlrpCli;
using LlrpSdk;

namespace LlrpCli.Commands;

internal sealed record TagOperationPreview(int Index, string Operation, string Payload);
internal sealed record TagMutationInput(string Action, TagSelection Selection, ushort Antenna, TimeSpan? Timeout,
    TagAccessRequest[] Operations, string? NewEpc, bool DryRun, bool Modifies, TagOperationPreview[] Preview);
internal sealed record TagOperationView(ushort OpSpecId, bool Success, string ReadDataHex, int TotalWords, bool Truncated, ushort? WordsWritten, string? Error);
internal sealed record TagMutationView(string Action, string Selector, ushort RequestedAntenna, string Outcome, string? Confirmation,
    TagOperationPreview[] Requested, string? Epc, string? Tid, ushort? Antenna, int ExpectedCount, TagOperationView[] Results,
    bool ReviewRequired, string Message, string? Authorization = null, string? Risk = null)
{
    public bool Success => Outcome is "preview" or "dry_run" or "acknowledged" or "read_complete" or "reviewed" or "review_required";
}

internal static class TagMutationWorkflow
{
    internal static TagMutationInput Parse(string action, string[] args)
    {
        if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
        {
            throw new CliUsageException("An explicit EPC or tid:HEX target is required.");
        }
        if (args.Length > 160 || args.Sum(a => (long)a.Length) > 65536)
        {
            throw new CliUsageException("Tag operation exceeds interactive input limits.");
        }
        string target = args[0];
        TagAccessRequest[] operations;
        string? newEpc = null;
        bool dryRun = false;
        TimeSpan? timeout;
        TagSelection selection;
        ushort antenna;
        if (action == "sequence")
        {
            var parsed = TagAccessSequenceParser.ParseSequenceRequest(target, args, 1);
            operations = parsed.Request.Operations.ToArray();
            if (operations.Length is 0 or > 32)
            {
                throw new CliUsageException("Interactive tag sequence requires 1 to 32 operations.");
            }
            timeout = parsed.Timeout;
            selection = operations[0].Selection;
            antenna = operations[0].AntennaId;
        }
        else
        {
            if (action == "write-epc" && args.Length < 2)
            {
                throw new CliUsageException("A new EPC is required.");
            }
            var options = TagAccessOptionParser.ParseOptions(action, args, action == "write-epc" ? 2 : 1);
            var input = TagAccessCliRequest.Create(target, action == "write-epc" ? "epc" : options.Bank,
                options.WordPointer, options.AntennaId, options.Password, options.TimeoutSeconds);
            selection = input.Selection;
            antenna = input.AntennaId;
            timeout = input.Timeout;
            dryRun = options.DryRun;
            if (action == "write-epc")
            {
                newEpc = TagAccessCliRequest.ParseNewEpc(args[1]);
                // The SDK owns PC adjustment and the compound operation.
                operations = [input.ToWriteRequest(TagAccessCliRequest.ParseWords(newEpc))];
            }
            else
            {
                operations = [action switch
                {
                    "write" => input.ToWriteRequest(TagAccessCliRequest.ParseWords(options.Data ?? "")),
                    "erase" => input.ToBlockEraseRequest(options.WordCount),
                    "lock" => TagAccessSequenceParser.CreateSequenceLock(selection, antenna, input.AccessPassword,
                        options.Target ?? throw new CliUsageException("Explicit --target is required."), options.Privilege ?? throw new CliUsageException("Explicit --privilege is required.")),
                    "kill" => input.ToKillRequest(TagAccessCliRequest.NormalizeHex32(options.KillPassword ??
                        throw new CliUsageException("Explicit --kill-pwd is required."), "--kill-pwd")),
                    _ => throw new CliUsageException("Unsupported tag operation."),
                }];
            }
        }
        foreach (var op in operations)
        {
            if (op is ReadTagRequest { WordCount: 0 } or BlockEraseTagRequest { WordCount: 0 } ||
                op is WriteTagRequest write && write.WriteData.Count > 4096)
            {
                throw new CliUsageException("Invalid word count or oversized write payload.");
            }
        }
        var preview = operations.Select((op, i) => new TagOperationPreview(i + 1,
            action == "write-epc" ? "write-epc" : op switch
            {
                ReadTagRequest => "read", WriteTagRequest => "write", BlockEraseTagRequest => "erase",
                LockTagRequest => "lock", KillTagRequest => "kill", _ => "unknown",
            },
            action == "write-epc" ? "New EPC: " + newEpc : op switch
            {
                ReadTagRequest r => $"{r.MemoryBank} word {r.WordPointer}, count {r.WordCount}",
                WriteTagRequest w => $"{w.MemoryBank} word {w.WordPointer}, data {Hex(w.WriteData)}",
                BlockEraseTagRequest e => $"{e.MemoryBank} word {e.WordPointer}, count {e.WordCount}",
                LockTagRequest l => $"User={l.UserMemoryLockMode}, EPC={l.EpcMemoryLockMode}, TID={l.TidMemoryLockMode}, Access={l.AccessPasswordLockMode}, Kill={l.KillPasswordLockMode}",
                KillTagRequest => "Irreversible tag deactivation",
                _ => "",
            })).ToArray();
        return new(action, selection, antenna, timeout, operations, newEpc, dryRun,
            operations.Any(op => op is not ReadTagRequest), preview);
    }

    internal static string Selector(TagSelection selection) =>
        (selection.MemoryBank == TagMemoryBank.Tid ? "tid:" : "epc:") + Convert.ToHexString(selection.Data.Span);
    private static string Hex(IEnumerable<ushort> words) =>
        string.Concat(words.Select(w => w.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)));

    internal static async Task<TagAccessSequenceResult> ExecuteAsync(LlrpReader reader, TagMutationInput input, CancellationToken token)
    {
        if (input.Action == "sequence")
        {
            return await reader.ExecuteTagAccessSequenceAsync(new TagAccessSequenceRequest { Operations = input.Operations }, input.Timeout, token);
        }
        var request = input.Operations.Single();
        var result = input.Action == "write-epc"
            ? await reader.WriteEpcAsync(input.Selection, input.NewEpc!, input.Antenna, request.AccessPassword, input.Timeout, token)
            : await (request switch
            {
                WriteTagRequest w => TagAccessOperations.WriteAsync(reader, w, input.Timeout, token),
                LockTagRequest l => TagAccessOperations.LockAsync(reader, l, input.Timeout, token),
                KillTagRequest k => TagAccessOperations.KillAsync(reader, k, input.Timeout, token),
                BlockEraseTagRequest e => TagAccessOperations.BlockEraseAsync(reader, e, input.Timeout, token),
                _ => throw new CliUsageException("Unsupported tag operation."),
            });
        return new(result.Tag, [result.Operation]);
    }

    internal static TagOperationView[] Project(TagAccessSequenceResult result) => result.Operations.Take(32).Select(op =>
        new TagOperationView(op.OpSpecID, op.Success, Hex(op.ReadData.Take(512)), op.ReadData.Count,
            op.ReadData.Count > 512, op.WordsWritten, op.Error)).ToArray();
}

/// <summary>One-use explicit confirmation bound to connection, action, and exact arguments.
/// A failed mutation requires deliberate inspection before another mutation; never retries.</summary>
internal sealed class TagMutationSession(OperationConfirmation? ledger = null)
{
    private readonly OperationConfirmation confirmations = ledger ?? new();
    private TagMutationView? uncertain;
    public bool NeedsReview => uncertain is not null;
    public void InvalidatePreview() => confirmations.Invalidate();
    public void Reset() { InvalidatePreview(); uncertain = null; }

    public TagMutationView Review(bool acknowledge)
    {
        InvalidatePreview();
        var previous = uncertain;
        if (acknowledge)
        {
            uncertain = null;
        }
        return previous is null
            ? new("review", "", 0, "reviewed", null, [], null, null, null, 0, [], false, "No unresolved tag mutation.")
            : previous with { Outcome = acknowledge ? "reviewed" : "review_required", ReviewRequired = !acknowledge,
                Confirmation = null, Message = acknowledge
                    ? "Inspection acknowledged; previous outcome is still not verified. No tag operation performed."
                    : "Inspect the actual tag and reader resources before acknowledging. Previous outcome is not verified." };
    }

    internal static OperationRisk RiskOf(IEnumerable<TagAccessRequest> operations)
    {
        static bool Permanent(TagLockMode mode) => mode is TagLockMode.AlwaysAccessible or TagLockMode.AlwaysNotWritable;
        return operations.Any(op => op is KillTagRequest || op is LockTagRequest l &&
            (Permanent(l.UserMemoryLockMode) || Permanent(l.EpcMemoryLockMode) || Permanent(l.TidMemoryLockMode) ||
             Permanent(l.AccessPasswordLockMode) || Permanent(l.KillPasswordLockMode))) ? OperationRisk.Strong : OperationRisk.Review;
    }

    public async Task<TagMutationView> RunAsync(LlrpReader reader, string action, string[] args, CancellationToken token)
    {
        var parsed = OperationConfirmation.Parse(args);
        var values = parsed.Values;
        var supplied = parsed.Token;
        var input = TagMutationWorkflow.Parse(action, values);
        string selector = TagMutationWorkflow.Selector(input.Selection);
        TagMutationView View(string outcome, string? challenge, string message, TagAccessSequenceResult? result = null) =>
            new(action, selector, input.Antenna, outcome, challenge, input.Preview, result?.Tag.EpcHex, result?.Tag.TidHex,
                result?.Tag.AntennaId, input.Operations.Length, result is null ? [] : TagMutationWorkflow.Project(result),
                NeedsReview, message);
        if (input.Modifies && NeedsReview)
        {
            throw new InvalidOperationException("Unresolved tag mutation. Inspect the tag; run tag review, then tag review --yes.");
        }
        if (input.DryRun)
        {
            if (supplied is not null)
            {
                throw new CliUsageException("Dry run never accepts confirmation.");
            }
            InvalidatePreview();
            return View("dry_run", null, "Dry run; no tag operation performed.");
        }
        OperationRisk risk = input.Modifies ? RiskOf(input.Operations) : OperationRisk.Direct;
        string? authorization = risk == OperationRisk.Strong ? "IRREVERSIBLE " + selector : null;
        var binding = new { reader.OperationState, Applied = reader.AppliedInventory?.RoSpecId };
        if (input.Modifies && supplied is null)
        {
            var challenge = confirmations.Issue(reader.ConnectionId, "tag." + action, values, risk, binding, authorization);
            return View("preview", challenge.Token, "Review target and payload. Selection matches bits, not guaranteed unique. Confirm only with an isolated intended tag; no automatic retry.") with
            {
                Authorization = challenge.Authorization, Risk = risk.ToString(),
            };
        }
        if (input.Modifies)
        {
            if (!confirmations.Consume(reader.ConnectionId, "tag." + action, values, risk, binding, supplied, parsed.Authorization))
            {
                throw new CliUsageException("Confirmation is missing, stale, used or mismatched. Request a new preview; strong operations require the exact authorization phrase.");
            }
        }
        else
        {
            InvalidatePreview();
            if (supplied is not null)
            {
                throw new CliUsageException("Read-only sequence does not require confirmation.");
            }
        }
        token.ThrowIfCancellationRequested();
        TagAccessSequenceResult result;
        try
        {
            result = await TagMutationWorkflow.ExecuteAsync(reader, input, token);
        }
        catch
        {
            if (input.Modifies)
            {
                uncertain = View("unconfirmed", null, "Tag mutation outcome uncertain; inspect before retrying.") with { ReviewRequired = true };
            }
            throw;
        }
        bool complete = result.Operations.Count == input.Operations.Length && result.Operations.All(op => op.Success) &&
            result.Operations.Select(op => (int)op.OpSpecID).Order().SequenceEqual(Enumerable.Range(1, input.Operations.Length));
        if (input.Modifies && !complete)
        {
            uncertain = View("incomplete", null, "Mutation failed or incomplete; some changes may have occurred. Inspect before retrying.", result) with { ReviewRequired = true };
            return uncertain;
        }
        return View(complete ? input.Modifies ? "acknowledged" : "read_complete" : "incomplete", null,
            complete ? input.Modifies ? "Operation result acknowledged; no independent tag readback or uniqueness proof." : "Read sequence complete."
            : "Read sequence incomplete.", result);
    }
}
