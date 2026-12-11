using System.Globalization;
using LlrpCli.Commands;
using LlrpSdk;

namespace LlrpCli;

internal sealed record GpioInputPort(ushort Port, bool Configured, string State);
internal sealed record GpioOutputPort(ushort Port, bool State);
internal sealed record GpioPortsView(
    string Direction, DateTimeOffset CapturedAtUtc, object Ports);
internal sealed record GpioMutation(
    string Outcome, ushort Port, bool Requested, bool? Before, bool? Readback,
    string? Confirmation, string Message)
{
    public bool Success => Outcome is "preview" or "unchanged" or "verified";
}

/// <summary>Read live peripheral status and write just one GPO port using the SDK.</summary>
internal static class GpioWorkflow
{
    public static Task<ReaderConfigurationSnapshot> ReadAsync(LlrpReader reader, CancellationToken token) =>
        ReaderConfigurationWorkflow.ReadAsync(reader, token);

    public static GpioPortsView Project(ReaderConfigurationSnapshot snapshot, bool input) =>
        new(input ? "input" : "output", snapshot.Status.CapturedAtUtc,
            input
                ? (object)snapshot.Status.Gpis.Select(p => new GpioInputPort(p.GpiPortNumber, p.Configured, p.State.ToString())).ToArray()
                : snapshot.Configuration.Gpos.Select(p => new GpioOutputPort(p.GpoPortNumber, p.GpoData)).ToArray());

    // Keep the legacy explicit-write entrypoint; do not alter its grammar or JSON result.
    public static Task SetPortAsync(LlrpReader reader, ushort port, bool state, CancellationToken token) =>
        reader.SetGpoAsync(port, state, token);

    public static async Task<GpioMutation> SetAsync(LlrpReader reader, string[] args, CancellationToken token, OperationConfirmation? ledger = null)
    {
        ledger ??= OperationConfirmation.For(reader);
        var (values, confirmation) = ReaderConfigurationWorkflow.ParseConfirmation(args);
        if (values.Length != 2 || !ushort.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out ushort port)
            || port == 0 || values[1].ToLowerInvariant() is not ("on" or "off"))
        {
            throw new CliUsageException("gpo set <port> on|off [--confirm TOKEN]");
        }
        bool requested = values[1].Equals("on", StringComparison.OrdinalIgnoreCase);
        string connectionId = reader.ConnectionId;
        bool? before = GetState(await ReadAsync(reader, token), port);
        var binding = new { before, requested };
        GpioMutation Result(string outcome, string message, string? confirm = null, bool? readback = null) =>
            new(outcome, port, requested, before, readback, confirm, message);

        if (confirmation is not null && !ledger.Consume(connectionId, "gpo.set", values, OperationRisk.Review, binding, confirmation))
        {
            return Result("stale", "GPO port state, arguments or connection changed. Review a fresh preview.");
        }
        if (before == requested)
        {
            ledger.Invalidate();
            return Result("unchanged", "Reported GPO already matches; no write sent.", readback: before);
        }
        if (confirmation is null)
        {
            return Result("preview", before.HasValue
                ? "Review the targeted GPO write; repeat the command with --confirm TOKEN."
                : "Port state was not reported; hardware availability is unknown. Review the targeted GPO write.", ledger.Issue(connectionId, "gpo.set", values, OperationRisk.Review, binding).Token);
        }

        token.ThrowIfCancellationRequested();
        if (reader.ConnectionId != connectionId)
        {
            return Result("stale", "Reader connection changed. Review a fresh preview.");
        }
        try
        {
            await SetPortAsync(reader, port, requested, token);
        }
        catch (Exception)
        {
            return Result("write_unconfirmed", "GPO write not confirmed; refresh port status before considering another attempt.");
        }
        var verification = await WriteReadback.VerifyAsync<bool>(
            async () => GetState(await ReadAsync(reader, token), port), actual => actual == requested);
        return verification.Outcome switch
        {
            "verified" => Result("verified", "GPO write acknowledged and readback verified.", readback: verification.Value),
            "readback_mismatch" => Result("readback_mismatch", "GPO write acknowledged, but reported state differs.", readback: verification.Value),
            _ => Result("readback_unavailable", "GPO write acknowledged; readback unavailable. Refresh before retrying."),
        };
    }

    private static bool? GetState(ReaderConfigurationSnapshot snapshot, ushort port) =>
        snapshot.Configuration.Gpos.SingleOrDefault(p => p.GpoPortNumber == port)?.GpoData;
}
