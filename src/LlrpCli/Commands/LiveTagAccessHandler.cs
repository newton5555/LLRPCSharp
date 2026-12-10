using LlrpSdk;
using Spectre.Console;

namespace LlrpCli.Commands;

internal sealed class LiveTagAccessHandler(IAnsiConsole console, LiveSessionContext session)
{
    public async Task<DeviceCommandResult> HandleAsync(string[] tokens, CancellationToken cancellationToken)
    {
        if (session.Reader is null || !session.Reader.IsConnected)
        {
            throw new CliUsageException("Not connected. Run 'connect <host>' first.");
        }

        if (tokens.Length < 3)
        {
            throw new CliUsageException("Usage: tag read|write|read-tid|write-epc|lock|kill|erase|sequence <epc|tid:hex> [options]");
        }

        string action = tokens[1].ToLowerInvariant();
        string epc = tokens[2];

        switch (action)
        {
            case "read-tid":
                {
                    var options = ParseOptions(action, tokens, 3);
                    var input = TagAccessCliRequest.Create(epc, "tid", options.WordPointer, options.AntennaId, options.Password, options.TimeoutSeconds);
                    TagAccessResult result = await session.Reader.ReadTidAsync(input.Selection, options.WordCount, input.WordPointer, input.AntennaId, input.AccessPassword, input.Timeout, cancellationToken);
                    TagAccessRenderer.RenderReadResult(console, result);
                    return DeviceCommandResult.Tag(result);
                }

            case "write-epc":
                {
                    if (tokens.Length < 4)
                    {
                        throw new CliUsageException("Usage: tag write-epc <selector> <new-epc> --yes");
                    }
                    var options = ParseOptions(action, tokens, 4);
                    var input = TagAccessCliRequest.Create(epc, "epc", 0, options.AntennaId, options.Password, options.TimeoutSeconds);
                    string newEpc = TagAccessCliRequest.ParseNewEpc(tokens[3]);
                    RequireConfirmation(options.Confirm, "tag write-epc");
                    console.MarkupLine("[yellow]EPC write requires a unique tag. If acknowledgement is lost, inspect the tag before retrying.[/]");
                    TagAccessResult result = await session.Reader.WriteEpcAsync(input.Selection, newEpc, input.AntennaId, input.AccessPassword, input.Timeout, cancellationToken);
                    TagAccessRenderer.RenderOperationResult(console, "WRITE EPC", result);
                    return DeviceCommandResult.Tag(result);
                }

            case "read":
                {
                    var options = ParseOptions(action, tokens, 3);
                    TagAccessCliRequest input = TagAccessCliRequest.Create(epc, options.Bank, options.WordPointer, options.AntennaId, options.Password, options.TimeoutSeconds);
                    ReadTagRequest req = input.ToReadRequest(options.WordCount);
                    TagAccessResult result = await TagAccessOperations.ReadAsync(session.Reader, req, input.Timeout, cancellationToken);
                    TagAccessRenderer.RenderReadResult(console, result);
                    return DeviceCommandResult.Tag(result);
                }

            case "write":
                {
                    var options = ParseOptions(action, tokens, 3);
                    TagAccessCliRequest input = TagAccessCliRequest.Create(epc, options.Bank, options.WordPointer, options.AntennaId, options.Password, options.TimeoutSeconds);
                    WriteTagRequest req = input.ToWriteRequest(TagAccessCliRequest.ParseWords(options.Data ?? string.Empty));
                    if (options.DryRun)
                    {
                        TagAccessRenderer.RenderWriteDryRun(console, req);
                        return DeviceCommandResult.Ok(new { dryRun = true, selector = epc, bank = req.MemoryBank.ToString(), word = req.WordPointer, words = req.WriteData });
                    }
                    RequireConfirmation(options.Confirm, "tag write");
                    TagAccessResult result = await TagAccessOperations.WriteAsync(session.Reader, req, input.Timeout, cancellationToken);
                    TagAccessRenderer.RenderOperationResult(console, "WRITE", result);
                    return DeviceCommandResult.Tag(result);
                }

            case "lock":
                {
                    var options = ParseOptions(action, tokens, 3);
                    TagAccessCliRequest input = TagAccessCliRequest.Create(epc, "user", 0, options.AntennaId, options.Password, options.TimeoutSeconds);
                    TagLockMode lockMode = ParseLockMode(options.Privilege);
                    string target = ParseLockTarget(options.Target ?? "all");

                    LockTagRequest req = new()
                    {
                        Selection = input.CreateSelection(),
                        AntennaId = options.AntennaId,
                        AccessPassword = input.AccessPassword,
                        UserMemoryLockMode = target is "user" or "all" ? lockMode : TagLockMode.NoChange,
                        EpcMemoryLockMode = target is "epc" or "all" ? lockMode : TagLockMode.NoChange,
                        TidMemoryLockMode = target is "tid" or "all" ? lockMode : TagLockMode.NoChange,
                        AccessPasswordLockMode = target is "access-pwd" or "all" ? lockMode : TagLockMode.NoChange,
                        KillPasswordLockMode = target is "kill-pwd" or "all" ? lockMode : TagLockMode.NoChange,
                    };

                    RequireConfirmation(options.Confirm, "tag lock");
                    TagAccessResult result = await TagAccessOperations.LockAsync(session.Reader, req, input.Timeout, cancellationToken);
                    TagAccessRenderer.RenderOperationResult(console, "LOCK", result);
                    return DeviceCommandResult.Tag(result);
                }

            case "kill":
                {
                    var options = ParseOptions(action, tokens, 3);
                    string killPassword = TagAccessCliRequest.NormalizeHex32(options.KillPassword, "--kill-pwd");
                    KillTagRequest req = new()
                    {
                        Selection = TagAccessCliRequest.ParseSelection(epc),
                        AntennaId = options.AntennaId,
                        KillPassword = killPassword,
                    };

                    TimeSpan? timeout = options.TimeoutSeconds is null ? null : TimeSpan.FromSeconds(options.TimeoutSeconds.Value);
                    RequireConfirmation(options.Confirm, "tag kill");
                    TagAccessResult result = await TagAccessOperations.KillAsync(session.Reader, req, timeout, cancellationToken);
                    TagAccessRenderer.RenderOperationResult(console, "KILL", result);
                    return DeviceCommandResult.Tag(result);
                }

            case "erase" or "block-erase":
                {
                    var options = ParseOptions(action, tokens, 3);
                    TagAccessCliRequest input = TagAccessCliRequest.Create(epc, options.Bank, options.WordPointer, options.AntennaId, options.Password, options.TimeoutSeconds);
                    BlockEraseTagRequest req = input.ToBlockEraseRequest(options.WordCount);
                    RequireConfirmation(options.Confirm, "tag erase");
                    TagAccessResult result = await TagAccessOperations.BlockEraseAsync(session.Reader, req, input.Timeout, cancellationToken);
                    TagAccessRenderer.RenderOperationResult(console, "ERASE", result);
                    return DeviceCommandResult.Tag(result);
                }

            case "sequence":
                {
                    (TagAccessSequenceRequest request, TimeSpan? timeout) = ParseSequenceRequest(epc, tokens, 3);
                    if (!tokens.Contains("--yes", StringComparer.OrdinalIgnoreCase) && request.Operations.Any(static operation => operation is not ReadTagRequest))
                    {
                        throw new CliUsageException("tag sequence with write, erase, lock, or kill operations requires --yes.");
                    }
                    TagAccessSequenceResult result = await session.Reader.ExecuteTagAccessSequenceAsync(request, timeout, cancellationToken);
                    TagAccessRenderer.RenderSequenceResult(console, result);
                    return DeviceCommandResult.Sequence(result, request.Operations.Count);
                }

            default:
                throw new CliUsageException("Usage: tag read|write|read-tid|write-epc|lock|kill|erase|sequence <epc|tid:hex> [options]");
        }
    }

    private static string ParseLockTarget(string target) => target.ToLowerInvariant() switch
    {
        "user" or "epc" or "tid" or "access-pwd" or "kill-pwd" or "all" => target.ToLowerInvariant(),
        _ => throw new CliUsageException("Lock target must be user, epc, tid, access-pwd, kill-pwd, or all.")
    };

    private static TagLockMode ParseLockMode(string? privilege) => (privilege ?? "lock").ToLowerInvariant() switch
    {
        "accessible" or "unlock" => TagLockMode.Accessible,
        "always-accessible" or "perma-unlock" => TagLockMode.AlwaysAccessible,
        "secured" or "lock" => TagLockMode.SecuredWrite,
        "perma-lock" or "always-not-writable" => TagLockMode.AlwaysNotWritable,
        "no-change" => TagLockMode.NoChange,
        _ => throw new CliUsageException("Privilege mode must be unlock, perma-unlock, lock, perma-lock, or no-change.")
    };

    internal static (TagAccessSequenceRequest Request, TimeSpan? Timeout) ParseSequenceRequest(string epc, string[] tokens, int startIndex)
    {
        string? password = null;
        ushort antenna = 0;
        uint? timeoutSeconds = null;
        var operationSpecs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int index = startIndex; index < tokens.Length; index++)
        {
            string option = tokens[index].ToLowerInvariant();
            if (option is not ("--read" or "--write" or "--erase" or "--lock" or "--kill" or "--op") && !seen.Add(option))
            {
                throw new CliUsageException($"Duplicate option '{tokens[index]}'.");
            }
            switch (option)
            {
                case "--read":
                case "--write":
                case "--erase":
                case "--lock":
                case "--kill":
                    if (index + 1 >= tokens.Length)
                    {
                        throw new CliUsageException($"Missing value for option '{tokens[index]}'.");
                    }
                    operationSpecs.Add($"{option[2..]}:{tokens[index + 1]}");
                    index++;
                    break;
                case "--op":
                    if (index + 1 >= tokens.Length)
                    {
                        throw new CliUsageException("Missing value for option '--op'.");
                    }
                    operationSpecs.Add(tokens[index + 1]);
                    index++;
                    break;
                case "--password":
                    password = NextValue(tokens, index, "--password");
                    index++;
                    break;
                case "--antenna" when index + 1 < tokens.Length && ushort.TryParse(tokens[index + 1], out ushort parsedAntenna):
                    antenna = parsedAntenna;
                    index++;
                    break;
                case "--timeout" when index + 1 < tokens.Length && uint.TryParse(tokens[index + 1], out uint parsedTimeout) && parsedTimeout > 0:
                    timeoutSeconds = parsedTimeout;
                    index++;
                    break;
                case "--yes":
                    break;
                default: throw new CliUsageException($"Invalid tag sequence option '{tokens[index]}'.");
            }
        }

        if (operationSpecs.Count == 0)
        {
            throw new CliUsageException("tag sequence requires at least one --read/--write/--erase/--lock/--kill (or --op) operation.");
        }

        TagAccessCliRequest baseRequest = TagAccessCliRequest.Create(epc, "epc", 0, antenna, password, timeoutSeconds);
        TagSelection selection = baseRequest.CreateSelection();
        var operations = new List<TagAccessRequest>(operationSpecs.Count);
        foreach (string specification in operationSpecs)
        {
            operations.Add(ParseSequenceOperation(specification, selection, antenna, baseRequest.AccessPassword));
        }

        return (new TagAccessSequenceRequest { Operations = operations }, baseRequest.Timeout);
    }

    private static string NextValue(string[] tokens, int index, string option)
    {
        if (index + 1 >= tokens.Length)
        {
            throw new CliUsageException($"Missing value for option '{option}'.");
        }
        return tokens[index + 1];
    }

    private static TagAccessRequest ParseSequenceOperation(
        string specification,
        TagSelection selection,
        ushort antenna,
        string accessPassword)
    {
        string[] parts = specification.Split(':', StringSplitOptions.TrimEntries);
        string kind = parts[0].ToLowerInvariant();
        return kind switch
        {
            "read" when parts.Length == 4 => new ReadTagRequest
            {
                Selection = selection,
                AntennaId = antenna,
                AccessPassword = accessPassword,
                MemoryBank = TagAccessCliRequest.ParseBank(parts[1]),
                WordPointer = ParseUshort(parts[2], "word"),
                WordCount = ParseUshort(parts[3], "count")
            },
            "write" when parts.Length == 4 => new WriteTagRequest
            {
                Selection = selection,
                AntennaId = antenna,
                AccessPassword = accessPassword,
                MemoryBank = TagAccessCliRequest.ParseBank(parts[1]),
                WordPointer = ParseUshort(parts[2], "word"),
                WriteData = TagAccessCliRequest.ParseWords(parts[3])
            },
            "erase" when parts.Length == 4 => new BlockEraseTagRequest
            {
                Selection = selection,
                AntennaId = antenna,
                AccessPassword = accessPassword,
                MemoryBank = TagAccessCliRequest.ParseBank(parts[1]),
                WordPointer = ParseUshort(parts[2], "word"),
                WordCount = ParseUshort(parts[3], "count")
            },
            "lock" when parts.Length == 3 => CreateSequenceLock(selection, antenna, accessPassword, parts[1], parts[2]),
            "kill" when parts.Length == 2 => new KillTagRequest
            {
                Selection = selection,
                AntennaId = antenna,
                KillPassword = TagAccessCliRequest.NormalizeHex32(parts[1], "kill password")
            },
            _ => throw new CliUsageException($"Invalid tag sequence operation '{specification}'. Use read:bank:word:count, write:bank:word:hex, erase:bank:word:count, lock:target:privilege, or kill:password."),
        };
    }

    private static LockTagRequest CreateSequenceLock(TagSelection selection, ushort antenna, string accessPassword, string target, string privilege)
    {
        TagLockMode mode = ParseLockMode(privilege);
        string normalizedTarget = ParseLockTarget(target);
        return new LockTagRequest
        {
            Selection = selection,
            AntennaId = antenna,
            AccessPassword = accessPassword,
            UserMemoryLockMode = normalizedTarget is "user" or "all" ? mode : TagLockMode.NoChange,
            EpcMemoryLockMode = normalizedTarget is "epc" or "all" ? mode : TagLockMode.NoChange,
            TidMemoryLockMode = normalizedTarget is "tid" or "all" ? mode : TagLockMode.NoChange,
            AccessPasswordLockMode = normalizedTarget is "access-pwd" or "all" ? mode : TagLockMode.NoChange,
            KillPasswordLockMode = normalizedTarget is "kill-pwd" or "all" ? mode : TagLockMode.NoChange,
        };
    }

    private static ushort ParseUshort(string value, string name) => ushort.TryParse(value, out ushort parsed)
        ? parsed
        : throw new CliUsageException($"Sequence {name} must be a UInt16 value.");

    private static void RequireConfirmation(bool confirmed, string command)
    {
        if (!confirmed)
        {
            throw new CliUsageException($"{command} modifies tag state and requires --yes.");
        }
    }

    internal static (string Bank, ushort WordPointer, ushort WordCount, ushort AntennaId, string? Password, uint? TimeoutSeconds, string? Data, string? Privilege, string? Target, string? KillPassword, bool DryRun, bool Confirm) ParseOptions(string action, string[] tokens, int startIndex)
    {
        string bank = "user"; ushort word = 0; ushort count = action == "read-tid" ? (ushort)6 : (ushort)0; ushort antenna = 0; string? password = null; uint? timeout = null; string? data = null; string? privilege = null; string? target = null; string? killPassword = null; bool dryRun = false; bool confirm = false;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = startIndex; index < tokens.Length; index++)
        {
            string option = tokens[index].ToLowerInvariant();
            bool allowed = option is "--antenna" or "--timeout" ||
                (action is "read" or "write" or "read-tid" or "write-epc" or "lock" or "erase" or "block-erase") && option == "--password" ||
                (action is "write" or "write-epc" or "lock" or "kill" or "erase" or "block-erase") && option == "--yes" ||
                (action is "read" or "write" or "erase" or "block-erase") && (option is "--bank" or "--word") ||
                (action is "read" or "read-tid" or "erase" or "block-erase") && option == "--count" ||
                action == "read-tid" && option == "--word" ||
                action == "write" && (option is "--data" or "--dry-run") ||
                action == "lock" && (option is "--target" or "--privilege") ||
                action == "kill" && option == "--kill-pwd";
            if (!allowed)
            {
                throw new CliUsageException($"Option '{tokens[index]}' is not supported by tag {action}.");
            }
            if (!seen.Add(option))
            {
                throw new CliUsageException($"Duplicate option '{tokens[index]}'.");
            }
            if (tokens[index].Equals("--dry-run", StringComparison.OrdinalIgnoreCase))
            {
                dryRun = true;
                continue;
            }
            if (tokens[index].Equals("--yes", StringComparison.OrdinalIgnoreCase))
            {
                confirm = true;
                continue;
            }

            if (index + 1 >= tokens.Length)
            {
                throw new CliUsageException($"Missing value for option '{tokens[index]}'.");
            }

            string value = tokens[index + 1];
            switch (tokens[index].ToLowerInvariant())
            {
                case "--bank": bank = value; index++; break;
                case "--word" when ushort.TryParse(value, out word): index++; break;
                case "--count" when ushort.TryParse(value, out count) && count > 0: index++; break;
                case "--antenna" when ushort.TryParse(value, out antenna): index++; break;
                case "--password": password = value; index++; break;
                case "--timeout" when uint.TryParse(value, out uint seconds) && seconds > 0: timeout = seconds; index++; break;
                case "--data": data = value; index++; break;
                case "--privilege": privilege = value; index++; break;
                case "--target": target = value; index++; break;
                case "--kill-pwd": killPassword = value; index++; break;
                default: throw new CliUsageException($"Invalid option '{tokens[index]}'.");
            }
        }

        return (bank, word, count, antenna, password, timeout, data, privilege, target, killPassword, dryRun, confirm);
    }
}
