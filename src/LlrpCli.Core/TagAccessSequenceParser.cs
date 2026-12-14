using LlrpSdk;

namespace LlrpCli.Commands;

internal static class TagAccessSequenceParser
{
    internal static string ParseLockTarget(string target) => target.ToLowerInvariant() switch
    {
        "user" or "epc" or "tid" or "access-pwd" or "kill-pwd" or "all" => target.ToLowerInvariant(),
        _ => throw new CliUsageException("Lock target must be user, epc, tid, access-pwd, kill-pwd, or all.")
    };

    internal static TagLockMode ParseLockMode(string? privilege) => (privilege ?? "lock").ToLowerInvariant() switch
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

    internal static LockTagRequest CreateSequenceLock(TagSelection selection, ushort antenna, string accessPassword, string target, string privilege)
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

}
