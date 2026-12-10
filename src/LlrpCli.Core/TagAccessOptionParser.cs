namespace LlrpCli.Commands;

internal static class TagAccessOptionParser
{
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
