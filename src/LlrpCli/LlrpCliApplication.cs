using System.Text;
using LlrpCli.Commands;
using LlrpNet.Core.Protocol;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LlrpCli;

/// <summary>
/// Hosts the Live Shell, one-shot inventory, and protocol tools independently from process-global console state.
/// </summary>
public sealed class LlrpCliApplication
{
    /// <summary>
    /// Executes one CLI invocation.
    /// </summary>
    /// <param name="args">Command-line arguments excluding the executable name.</param>
    /// <param name="output">Standard output destination.</param>
    /// <param name="error">Standard error destination.</param>
    /// <returns>Zero on success, one for runtime failure, two for usage errors, or three for validation failure.</returns>
    public int Run(
        IReadOnlyList<string> args,
        TextWriter output,
        TextWriter error) => Run(args, output, error, CancellationToken.None);

    internal int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Count == 1 && args[0] == "--version")
        {
            output.WriteLine(CliVersion.Display);
            return 0;
        }

        if (args.Count > 0 && OneShotDeviceCommands.Matches(args[0]))
        {
            return OneShotDeviceCommands.RunAsync(args, output, error, cancellationToken).GetAwaiter().GetResult();
        }

        string? deviceCommand = args.Count > 0 && args[0].ToLowerInvariant() is ("status" or "caps" or "inventory")
            ? args[0].ToLowerInvariant() : null;
        bool jsonDevice = deviceCommand is not null && !args.Any(a => a is "--help" or "-h")
            && !args.Select((a, i) => (a, i)).Any(pair => pair.a.Equals("--output", StringComparison.OrdinalIgnoreCase)
                && pair.i + 1 < args.Count && args[pair.i + 1].Equals("table", StringComparison.OrdinalIgnoreCase));

        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output),
            // Keep interactive terminal colors, but make redirected/script output stable and machine-readable.
            Ansi = ReferenceEquals(output, Console.Out) ? AnsiSupport.Detect : AnsiSupport.No,
        });

        var app = new CommandApp(new TypeRegistrar(console, output));
        app.SetDefaultCommand<LiveCommand>()
            .WithDescription("Launch interactive live LLRP session.");

        app.Configure(config =>
        {
            config.ConfigureConsole(console);
            config.SetApplicationName("llrp");
            config.UseStrictParsing();
            config.PropagateExceptions();

            config.AddCommand<InspectCommand>("inspect")
                .WithDescription("Inspect metadata and header fields of one LLRP hex frame.");

            config.AddCommand<DecodeCommand>("decode")
                .WithDescription("Decode one LLRP hex frame into parameter tree or JSON format.");

            config.AddCommand<ValidateCommand>("validate")
                .WithDescription("Validate the length and structural integrity of an LLRP frame.");

            config.AddCommand<EncodeCommand>("encode")
                .WithDescription("Encode standard LLRP messages into hexadecimal format.");

            config.AddCommand<InventoryCommand>("inventory")
                .WithDescription("Connect, prepare inventory, scan tags, and clean managed resources.");

            config.AddCommand<StatusCommand>("status")
                .WithDescription("Connect, report negotiated identity/version/extension status, and disconnect.");

            config.AddCommand<CapsCommand>("caps")
                .WithDescription("Connect, fetch GET_READER_CAPABILITIES, and disconnect.");

        });

        try
        {
            if (deviceCommand is not null && !args.Any(a => a is "--help" or "-h"))
            {
                for (int i = 1; i < args.Count; i++)
                {
                    string option = args[i].ToLowerInvariant();
                    if (option != "--port" && !(deviceCommand == "inventory" && option == "--duration")) { continue; }
                    if (i + 1 >= args.Count || !int.TryParse(args[i + 1], out int number)
                        || number <= 0 || option == "--port" && number > 65535)
                    {
                        throw new CliUsageException(option == "--port" ? "--port must be between 1 and 65535." : "--duration must be a positive whole number of seconds.");
                    }
                    i++;
                }
            }
            int exitCode = app.RunAsync(args, cancellationToken).GetAwaiter().GetResult();
            if (exitCode == 0 && args.Count == 1 && args[0] is "--help" or "-h")
            {
                output.WriteLine(OneShotDeviceCommands.Help);
            }
            return exitCode;
        }
        catch (CommandParseException exception)
        {
            if (jsonDevice) { return DeviceJson.Failure(output, deviceCommand!, 2, "usage", exception.Message); }
            error.WriteLine(exception.Message);
            error.WriteLine("Run 'llrp --help' for usage.");
            return 2;
        }
        catch (CliUsageException exception)
        {
            if (jsonDevice) { return DeviceJson.Exception(output, deviceCommand!, exception); }
            error.WriteLine(exception.Message);
            error.WriteLine("Run 'llrp --help' for usage.");
            return 2;
        }
        catch (Exception exception) when (
            exception is FormatException
                or OverflowException
                or ArgumentException
                or LlrpProtocolException)
        {
            if (jsonDevice) { return DeviceJson.Failure(output, deviceCommand!, 3, "validation", exception.Message); }
            error.WriteLine($"Invalid LLRP input: {exception.Message}");
            return 3;
        }
        catch (Exception exception)
        {
            if (jsonDevice) { return DeviceJson.Exception(output, deviceCommand!, exception); }
            error.WriteLine(exception.Message);
            return 1;
        }
    }

    private sealed class TypeRegistrar(IAnsiConsole console, TextWriter output) : ITypeRegistrar
    {
        public void Register(Type service, Type implementation) { }
        public void RegisterInstance(Type service, object implementation) { }
        public void RegisterLazy(Type service, Func<object> factory) { }
        public ITypeResolver Build() => new TypeResolver(console, output);
    }

    private sealed class TypeResolver(IAnsiConsole console, TextWriter output) : ITypeResolver
    {
        public object? Resolve(Type? type)
        {
            if (type == null)
            {
                return null;
            }
            if (type == typeof(IAnsiConsole))
            {
                return console;
            }
            if (type == typeof(TextWriter))
            {
                return output;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                Type itemType = type.GetGenericArguments()[0];
                return Array.CreateInstance(itemType, 0);
            }
            if (type.IsInterface || type.IsAbstract)
            {
                return null;
            }
            try
            {
                if (type.GetConstructor(new[] { typeof(IAnsiConsole), typeof(TextWriter) }) != null)
                {
                    return Activator.CreateInstance(type, console, output);
                }
                if (type.GetConstructor(new[] { typeof(IAnsiConsole) }) != null)
                {
                    return Activator.CreateInstance(type, console);
                }
                return Activator.CreateInstance(type);
            }
            catch
            {
                return null;
            }
        }
    }
}
