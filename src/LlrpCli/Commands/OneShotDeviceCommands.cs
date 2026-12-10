using System.Text.Json;
using LlrpSdk;
using Spectre.Console;

namespace LlrpCli.Commands;

/// <summary>One-shot adapter for device operations already implemented by the shell handlers.</summary>
internal static class OneShotDeviceCommands
{
    internal const string Help = "Additional device commands: tag <action> <host> <selector> [options]; configuration <get|set|show|validate|apply|save> <host> [arguments]; gpi <list|status> <host>; gpo <list|set> <host> [port on|off --yes]. Common options: --port N --llrp VERSION --vendor MODE --output json|table.";

    public static bool Matches(string name) => name.ToLowerInvariant() is "tag" or "configuration" or "gpi" or "gpo";

    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        string group = args[0].ToLowerInvariant();
        string format = "json";
        string commandName = args.Count >= 2 ? group + " " + args[1].ToLowerInvariant() : group;
        if (args.Count == 2 && args[1] is "--help" or "-h")
        {
            output.WriteLine(Help);
            output.WriteLine(CommandCatalog.Require(group).Usage);
            return 0;
        }

        try
        {
            if (args.Count < 3)
            {
                throw new CliUsageException("Expected a device action and host. " + Help);
            }
            string action = args[1].ToLowerInvariant();
            string host = args[2];
            int port = 5084;
            string version = "auto", vendor = "auto";
            var tokens = new List<string> { group, action };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Common options may appear after host; keep action-specific option/value pairs intact.
            for (int i = 3; i < args.Count; i++)
            {
                string token = args[i];
                string name = token.ToLowerInvariant();
                if (name is "--port" or "--llrp" or "--vendor" or "--output")
                {
                    if (!seen.Add(name) || i + 1 == args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new CliUsageException($"Missing or duplicate value for {name}.");
                    }
                    string value = args[++i];
                    switch (name)
                    {
                        case "--port":
                            if (!int.TryParse(value, out port) || port is < 1 or > 65535)
                            {
                                throw new CliUsageException("--port must be between 1 and 65535.");
                            }
                            break;
                        case "--llrp": version = value; break;
                        case "--vendor": vendor = value; break;
                        case "--output":
                            format = value.ToLowerInvariant();
                            if (format is not ("json" or "table"))
                            {
                                format = "json";
                                throw new CliUsageException("--output must be json or table.");
                            }
                            break;
                    }
                }
                else
                {
                    tokens.Add(token);
                    // Preserve recognized action option values as a pair; a value cannot become a common option.
                    if (name is "--bank" or "--word" or "--count" or "--antenna" or "--password" or "--timeout" or "--data" or "--target" or "--privilege" or "--kill-pwd" or "--read" or "--write" or "--lock" or "--erase" or "--kill" or "--op" or "--power-index" or "--sensitivity-index" or "--hop-table" or "--channel")
                    {
                        if (i + 1 == args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        {
                            throw new CliUsageException($"Missing value for {name}.");
                        }
                        tokens.Add(args[++i]);
                    }
                }
            }
            if (string.IsNullOrWhiteSpace(host) || host.StartsWith("-", StringComparison.Ordinal))
            {
                throw new CliUsageException("A reader host is required.");
            }
            if (group == "configuration" && action is not ("get" or "set" or "show" or "validate" or "apply" or "save"))
            {
                throw new CliUsageException("One-shot configuration supports get, set, show, validate, apply and save; edit is interactive only.");
            }
            if (group == "tag" && action is not ("read" or "read-tid" or "write" or "write-epc" or "lock" or "kill" or "erase" or "block-erase" or "sequence"))
            {
                throw new CliUsageException("Unknown tag action.");
            }
            if (group == "gpi" && action is not ("list" or "status") || group == "gpo" && action is not ("list" or "set"))
            {
                throw new CliUsageException("Unknown GPIO action.");
            }
            // Syntax and confirmation for quick configuration must fail before opening a connection.
            if (group == "configuration" && action == "set") { ConfigurationPatch.ParseSet(tokens.Skip(2).ToArray()); }
            if (group == "configuration" && action == "get") { ConfigurationPatch.ParseGet(tokens.Skip(2).ToArray()); }
            if (!CliConnectionOptions.TryCreate(host, port, version, vendor, out var options, out var optionsError))
            {
                throw new CliUsageException(optionsError);
            }

            using var rendered = new StringWriter();
            var console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Out = new AnsiConsoleOutput(format == "json" ? TextWriter.Null : rendered),
                Ansi = AnsiSupport.No,
            });
            DeviceCommandResult result;
            await using (var reader = options.CreateReaderBuilder().WithConnectTimeout(TimeSpan.FromSeconds(5)).Build())
            {
                await reader.ConnectAsync(cancellationToken);
                var session = new LiveSessionContext { Reader = reader };
                string[] command = tokens.ToArray();
                result = group switch
                {
                    "tag" => await new LiveTagAccessHandler(console, session).HandleAsync(command, cancellationToken),
                    "configuration" => await new LiveConfigurationHandler(console, session).HandleAsync(command, cancellationToken),
                    _ => await new LiveGpioHandler(console, session).HandleAsync(command, cancellationToken),
                };
            }

            if (format == "json")
            {
                return DeviceJson.Write(output, commandName, result);
            }
            else
            {
                output.Write(rendered.ToString());
            }
            return result.ExitCode;
        }
        catch (CliUsageException exception)
        {
            return Failure(2, "usage", exception.Message);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException or JsonException)
        {
            return Failure(3, "validation", exception.Message);
        }
        catch (LlrpResourceConflictException exception)
        {
            if (format == "json") { return DeviceJson.Exception(output, commandName, exception); }
            return Failure(1, "resource_conflict", exception.Message);
        }
        catch (Exception exception)
        {
            if (format == "json") { return DeviceJson.Exception(output, commandName, exception); }
            return Failure(1, "runtime", exception.Message);
        }

        int Failure(int code, string kind, string message, object? detail = null)
        {
            if (format == "json")
            {
                return DeviceJson.Failure(output, commandName, code, kind, message, detail);
            }
            else
            {
                error.WriteLine(message);
            }
            return code;
        }
    }
}
