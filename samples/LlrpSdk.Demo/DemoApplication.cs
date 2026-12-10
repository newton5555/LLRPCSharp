using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Zebra;
using LlrpSdk.Extensions.Seuic;

namespace LlrpSdk.Demo;

/// <summary>Small executable developer examples, not another interactive CLI.</summary>
public static class DemoApplication
{
    private const string Usage = """
        LlrpSdk.Demo <scenario> <host> <port> [scenario arguments] [--yes]
          info                         Read identity, capabilities and configuration
          inventory --yes              Deploy, read reports for one second, clear
          inventory-tid --yes          Continuous standard attached TID reads
          prepared --yes               Prepare, start, stop and clear
          plan --yes                   Compile/edit a version-specific Plan, run and remove
          read-tid <epc> --yes         One-shot standard TID access
          read-user <epc> --yes        Read two User Bank words
          write-user <epc> <8-hex> --yes Write two User Bank words and verify
          write-epc <epc> <new-epc> --yes Write EPC (non-atomic) and verify by TID
          sequence <epc> --yes         Read TID and User Bank in one AccessSpec
          gpo <port> <on|off> --yes     Set output and read back
          events                       Observe keepalive/GPI events for one second
          expert --yes                 Add/run/stop/delete an explicit ROSpec on an empty reader
          keepalive <ms> --yes          Read/merge/validate/apply device configuration
          impinj-plan                   Compile a typed Impinj report selector (no deployment)
          zebra-plan                    Compile a typed Zebra report selector (no deployment)
        Explicit host and port are required. Mutating scenarios require --yes.
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        if (args.Length == 1 && args[0] is "--help" or "-h")
        {
            output.WriteLine(Usage);
            return 0;
        }

        if (!TryParse(args, out string scenario, out int port, out string? value))
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            // Register candidates; only matching extensions activate. Auto negotiates the protocol.
            await using var reader = LlrpReader.CreateBuilder(args[1])
                .WithPort(port)
                .WithConnectTimeout(TimeSpan.FromSeconds(5))
                .WithRequestTimeout(TimeSpan.FromSeconds(5))
                .UseImpinj()
                .UseZebra()
                .UseSeuic()
                .Build();
            await reader.ConnectAsync(cancellationToken);
            output.WriteLine($"Connected: {reader.NegotiatedVersion}");
            switch (scenario)
            {
                case "info":
                    await Workflows.ShowInfoAsync(reader, output, cancellationToken);
                    break;
                case "inventory":
                case "prepared":
                case "inventory-tid":
                    await Workflows.RunInventoryAsync(reader, scenario == "prepared", output, cancellationToken, attachedTid: scenario == "inventory-tid");
                    break;
                case "plan":
                    await Workflows.RunPlanAsync(reader, output, cancellationToken);
                    break;
                case "read-tid":
                    if (!await Workflows.ReadTidAsync(reader, value!, output, cancellationToken))
                    {
                        return 1;
                    }
                    break;
                case "read-user":
                case "write-user":
                case "write-epc":
                case "sequence":
                    if (!await Workflows.TagAccessAsync(reader, scenario, value!, args.Length == 6 ? args[4] : null, output, cancellationToken))
                    {
                        return 1;
                    }
                    break;
                case "gpo":
                    await Workflows.SetGpoAsync(reader, ushort.Parse(value!, System.Globalization.CultureInfo.InvariantCulture), args[4] == "on", output, cancellationToken);
                    break;
                case "events":
                    await Workflows.ObserveEventsAsync(reader, output, cancellationToken);
                    break;
                case "expert":
                    await Workflows.RunExpertAsync(reader, output, cancellationToken);
                    break;
                case "keepalive":
                    await Workflows.ChangeKeepaliveAsync(reader, uint.Parse(value!, System.Globalization.CultureInfo.InvariantCulture), output, cancellationToken);
                    break;
                case "impinj-plan":
                case "zebra-plan":
                    await Workflows.CompileVendorPlanAsync(reader, scenario == "impinj-plan", output, cancellationToken);
                    break;
            }
            await reader.DisconnectAsync(cancellationToken);
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            error.WriteLine("Cancelled.");
            return 1;
        }
        catch (Exception exception)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static bool TryParse(string[] args, out string scenario, out int port, out string? value)
    {
        scenario = args.FirstOrDefault()?.ToLowerInvariant() ?? "";
        port = 0;
        value = null;
        if (args.Length < 3 || string.IsNullOrWhiteSpace(args[1]) || !int.TryParse(args[2], out port) || port is < 1 or > 65535)
        {
            return false;
        }
        if (scenario is "info" or "impinj-plan" or "zebra-plan" or "events") { return args.Length == 3; }
        if (scenario is "inventory" or "inventory-tid" or "prepared" or "plan" or "expert") { return args.Length == 4 && args[3] == "--yes"; }
        if (scenario is "write-user" or "write-epc" or "gpo")
        {
            if (args.Length != 6 || args[5] != "--yes") { return false; }
            value = args[3];
            if (scenario == "gpo") { return ushort.TryParse(value, out ushort pin) && pin > 0 && args[4] is "on" or "off"; }
            int length = args[4].Length;
            return IsHex(value, 16382, 2) && (scenario == "write-user" ? length == 8 : length is >= 4 and <= 116)
                && IsHex(args[4], 116, 4);
        }
        if (args.Length != 5 || args[4] != "--yes") { return false; }
        value = args[3];
        if (scenario == "keepalive") { return uint.TryParse(value, out uint ms) && ms > 0; }
        return scenario is "read-tid" or "read-user" or "sequence" && IsHex(value, 16382, 2);
    }

    private static bool IsHex(string value, int maxLength, int alignment)
    {
        if (value.Length == 0 || value.Length > maxLength || value.Length % alignment != 0) { return false; }
        try { return Convert.FromHexString(value).Length > 0; }
        catch (FormatException) { return false; }
    }
}
