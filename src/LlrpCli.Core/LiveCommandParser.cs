using LlrpCli.Commands;

namespace LlrpCli;

internal static class LiveCommandParser
{
    public const string ConnectUsage = "connect <host> [port] [--llrp auto|1.0.1|1.1|2.0] [--vendor auto|impinj|zebra|seuic|none]";

    public static string[] Tokenize(string text)
    {
        var list = new List<string>();
        var sb = new System.Text.StringBuilder();
        bool inQuotes = false;
        bool hasToken = false;

        foreach (char c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken)
                {
                    list.Add(sb.ToString());
                    sb.Clear();
                    hasToken = false;
                }
            }
            else
            {
                sb.Append(c);
                hasToken = true;
            }
        }

        if (inQuotes) { throw new CliUsageException("Unclosed double quote."); }
        if (hasToken)
        {
            list.Add(sb.ToString());
        }

        return list.ToArray();
    }

    public static CliConnectionOptions ParseConnect(string[] tokens)
    {
        if (tokens.Length < 2)
        {
            throw new CliUsageException(ConnectUsage);
        }

        string host = tokens[1];
        int port = 5084;
        string llrpVersion = "auto";
        string vendor = "auto";
        int nextToken = 2;

        if (tokens.Length > nextToken && int.TryParse(tokens[nextToken], out int parsedPort))
        {
            port = parsedPort;
            nextToken++;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (nextToken < tokens.Length)
        {
            string option = tokens[nextToken];
            if (!seen.Add(option)) { throw new CliUsageException("Duplicate connection option."); }
            if (option.Equals("--llrp", StringComparison.OrdinalIgnoreCase) && nextToken + 1 < tokens.Length)
            {
                llrpVersion = tokens[nextToken + 1];
                nextToken += 2;
            }
            else if (option.Equals("--vendor", StringComparison.OrdinalIgnoreCase) && nextToken + 1 < tokens.Length)
            {
                vendor = tokens[nextToken + 1];
                nextToken += 2;
            }
            else
            {
                throw new CliUsageException(ConnectUsage);
            }
        }

        if (!CliConnectionOptions.TryCreate(host, port, llrpVersion, vendor, out CliConnectionOptions options, out string error))
        {
            throw new CliUsageException(error);
        }

        return options;
    }
}
