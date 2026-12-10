using System.Globalization;
using LlrpNet.Protocol.Parameters;
using LlrpSdk;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpCli.Commands;

internal sealed record ExpertResourceRow(uint Id, uint? RoSpecId, string State, string Type, bool ManagedOrReserved);
internal sealed record ExpertResourceList(string Resource, int Total, ExpertResourceRow[] Items, string ObservedState);
internal sealed record ExpertResourceMutation(string Resource, string Action, uint Id, uint? RoSpecId, bool ManagedOrReserved, string ObservedState, string Message);

internal static class ExpertResourceWorkflow
{
    public static Task<IReadOnlyList<ILlrpParameter>> ReadAsync(LlrpReader reader, bool ro, CancellationToken token) =>
        ro ? reader.RoSpecs.GetAllAsync(token) : reader.AccessSpecs.GetAllAsync(token);

    public static bool ManagedOrReserved(LlrpReader reader, bool ro, uint id) => ro
        ? id == LlrpReader.ManagedInventoryRoSpecId || reader.AppliedInventory?.RoSpecId == id
        : id == LlrpReader.ManagedInventoryAttachedDataAccessSpecId || reader.AppliedInventory?.AccessSpecIds.Contains(id) == true;

    public static ExpertResourceList Project(LlrpReader reader, bool ro, IReadOnlyList<ILlrpParameter> items) =>
        new(ro ? "ROSpec" : "AccessSpec", items.Count, items.Take(128).Select(item =>
        {
            (uint id, uint? target, string state) = item switch
            {
                P101.ROSpec r => (r.ROSpecID, (uint?)null, r.CurrentState.ToString()),
                P11.ROSpec r => (r.ROSpecID, (uint?)null, r.CurrentState.ToString()),
                P20.ROSpec r => (r.ROSpecID, (uint?)null, r.CurrentState.ToString()),
                P101.AccessSpec a => (a.AccessSpecID, (uint?)a.ROSpecID, a.CurrentState.ToString()),
                P11.AccessSpec a => (a.AccessSpecID, (uint?)a.ROSpecID, a.CurrentState.ToString()),
                P20.AccessSpec a => (a.AccessSpecID, (uint?)a.ROSpecID, a.CurrentState.ToString()),
                _ => throw new InvalidOperationException("Unexpected resource protocol type."),
            };
            return new ExpertResourceRow(id, target, state, item.GetType().Name, ManagedOrReserved(reader, ro, id));
        }).ToArray(), reader.ObservedState.ToString());

    public static uint ParseSessionTarget(string[] args, bool confirm)
    {
        if (args.Length != (confirm ? 2 : 1) || !uint.TryParse(args[0], out uint id) || id == 0 ||
            confirm && !args[1].Equals("--yes", StringComparison.OrdinalIgnoreCase))
        {
            throw new CliUsageException(confirm ? "Supply a nonzero ROSpec ID and --yes." : "Supply a nonzero ROSpec ID.");
        }
        return id;
    }

    public static Task<InventorySession> OpenSessionAsync(LlrpReader reader, uint id, bool observationOnly, CancellationToken token)
    {
        if (id == 0)
        {
            throw new CliUsageException("A nonzero ROSpec ID is required.");
        }
        return observationOnly ? reader.AttachInventoryAsync(id, token) : reader.StartExistingRoSpecAsync(id, token);
    }

    public static Task CloseSessionAsync(InventorySession session, uint id, bool detach, CancellationToken token)
    {
        var required = detach ? InventorySessionMode.ObservationOnly : InventorySessionMode.AttachedControl;
        if (session.Mode != required || session.RoSpecId != id)
        {
            throw new InvalidOperationException("Session mode or ROSpec ID does not match the requested operation.");
        }
        return session.StopAsync(token);
    }

    public static Task AddRoAsync(LlrpReader reader, uint id, InventorySettings settings, CancellationToken token) =>
        reader.RoSpecs.AddDefaultAsync(id, settings, token);

    public static async Task AddAccessAsync(LlrpReader reader, uint id, uint target, AttachedDataOptions attached, CancellationToken token)
    {
        var plan = await reader.CompileInventoryPlanAsync(new InventorySettings { AttachedData = attached }, token);
        await reader.AccessSpecs.AddAsync(Retarget(plan.AccessSpecs.Single(), id, target), token);
    }

    public static Task ControlAsync(LlrpReader reader, bool ro, string action, uint id, CancellationToken token)
    {
        if (id == 0)
        {
            throw new CliUsageException("A nonzero resource ID is required.");
        }
        return (ro, action) switch
        {
            (true, "enable") => reader.RoSpecs.EnableAsync(id, token),
            (true, "disable") => reader.RoSpecs.DisableAsync(id, token),
            (true, "start") => reader.RoSpecs.StartAsync(id, token),
            (true, "stop") => reader.RoSpecs.StopAsync(id, token),
            (true, "delete") => reader.RoSpecs.DeleteAsync(id, token),
            (false, "enable") => reader.AccessSpecs.EnableAsync(id, token),
            (false, "disable") => reader.AccessSpecs.DisableAsync(id, token),
            (false, "delete") => reader.AccessSpecs.DeleteAsync(id, token),
            _ => throw new CliUsageException("Unsupported expert operation."),
        };
    }

    public static async Task<ExpertResourceMutation> MutateAsync(LlrpReader reader, bool ro, string action, string[] args, CancellationToken token, ExpertMutationReview? review = null)
    {
        if (args.Length < 2 || !args[^1].Equals("--yes", StringComparison.OrdinalIgnoreCase))
        {
            throw new CliUsageException("Explicit --yes and a nonzero resource ID are required.");
        }
        uint id;
        uint? target = null;
        bool managed;
        string name = ro ? "ROSpec" : "AccessSpec";
        Task Execute(uint targetId, Func<Task> operation) => review is null
            ? operation() : review.ExecuteAsync(name, targetId, action, operation);
        if (action == "add" && ro)
        {
            var parsed = ParseRoAdd(args[..^1]);
            id = parsed.Id;
            managed = ManagedOrReserved(reader, true, id);
            await Execute(id, () => AddRoAsync(reader, id, parsed.Settings, token));
        }
        else if (action == "add")
        {
            var parsed = ParseAccessAdd(args[..^1]);
            id = parsed.Id;
            target = parsed.RoId;
            managed = ManagedOrReserved(reader, false, id);
            await Execute(id, () => AddAccessAsync(reader, id, parsed.RoId, parsed.Settings, token));
        }
        else
        {
            if (args.Length != 2 || !uint.TryParse(args[0], out id) || id == 0)
            {
                throw new CliUsageException("Explicit nonzero resource ID required.");
            }
            managed = ManagedOrReserved(reader, ro, id);
            await Execute(id, () => ControlAsync(reader, ro, action, id, token));
        }
        return new(name, action, id, target, managed, reader.ObservedState.ToString(),
            $"{name} {id}: {action} acknowledged" + (managed ? "; managed/reserved resource authority may be invalidated" : "") +
            (reader.ObservedState == ReaderObservedState.Stale ? "; observation stale, refresh resources" : ""));
    }

    internal static (uint Id, InventorySettings Settings) ParseRoAdd(string[] args)
    {
        var options = ParsePairs(args, "--id", "--antennas", "--mode", "--tari", "--session", "--population");
        uint id = RequiredId(options, "--id");
        var patch = args.Chunk(2).Where(pair => !pair[0].Equals("--id", StringComparison.OrdinalIgnoreCase)).SelectMany(pair => pair).ToArray();
        return (id, patch.Length == 0 ? new InventorySettings() : InventoryPatch.Parse(patch)(new InventorySettings()));
    }

    internal static (uint Id, uint RoId, AttachedDataOptions Settings) ParseAccessAdd(string[] args)
    {
        var options = ParsePairs(args, "--id", "--rospec", "--bank", "--word", "--count");
        uint id = RequiredId(options, "--id");
        uint roId = RequiredId(options, "--rospec");
        ushort word = options.TryGetValue("--word", out string? pointer) ? ParseUInt16(pointer, "--word") : (ushort)0;
        ushort count = options.TryGetValue("--count", out string? words) ? ParseUInt16(words, "--count") : (ushort)6;
        if (count == 0) { throw new CliUsageException("--count must be greater than zero."); }
        return (id, roId, new AttachedDataOptions
        {
            Enabled = true,
            MemoryBank = (ushort)TagAccessCliRequest.ParseBank(options.GetValueOrDefault("--bank", "tid")),
            WordPointer = word,
            WordCount = count,
        });
    }

    internal static ILlrpParameter Retarget(ILlrpParameter parameter, uint id, uint roId) => parameter switch
    {
        P101.AccessSpec p => p with { AccessSpecID = id, ROSpecID = roId },
        P11.AccessSpec p => p with { AccessSpecID = id, ROSpecID = roId },
        P20.AccessSpec p => p with { AccessSpecID = id, ROSpecID = roId },
        _ => throw new InvalidOperationException("Unexpected AccessSpec protocol type."),
    };

    private static Dictionary<string, string> ParsePairs(string[] args, params string[] allowed)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !allowed.Contains(args[i], StringComparer.OrdinalIgnoreCase)
                || args[i + 1].StartsWith("--", StringComparison.Ordinal) || !result.TryAdd(args[i], args[i + 1]))
            {
                throw new CliUsageException("Unknown, missing or duplicate resource option.");
            }
        }
        return result;
    }

    private static uint RequiredId(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out string? value) && uint.TryParse(value, out uint id) && id > 0
            ? id : throw new CliUsageException($"{name} requires an explicit non-zero resource ID.");

    public static ushort ParseUInt16(string value, string option)
    {
        NumberStyles styles = NumberStyles.None;
        ReadOnlySpan<char> digits = value.AsSpan();
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            styles = NumberStyles.AllowHexSpecifier;
            digits = digits[2..];
        }

        if (digits.IsEmpty
            || !ushort.TryParse(digits, styles, CultureInfo.InvariantCulture, out ushort result))
        {
            throw new CliUsageException($"Option '{option}' requires a UInt16 value.");
        }

        return result;
    }
    public static TagMemoryBank ParseBank(string bank) => bank.ToLowerInvariant() switch
    {
        "reserved" or "0" => TagMemoryBank.Reserved,
        "epc" or "electronicproductcode" or "1" => TagMemoryBank.ElectronicProductCode,
        "tid" or "2" => TagMemoryBank.Tid,
        "user" or "3" => TagMemoryBank.User,
        _ => throw new CliUsageException("Memory bank must be reserved (0), epc (1), tid (2), or user (3)."),
    };
}
