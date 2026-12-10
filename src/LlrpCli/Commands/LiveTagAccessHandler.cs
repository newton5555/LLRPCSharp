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
                    var result = await TagReadWorkflow.ReadAsync(session.Reader, action, tokens[2..], cancellationToken);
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
                    var result = await TagReadWorkflow.ReadAsync(session.Reader, action, tokens[2..], cancellationToken);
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

    private static string ParseLockTarget(string target) => TagAccessSequenceParser.ParseLockTarget(target);
    private static TagLockMode ParseLockMode(string? privilege) => TagAccessSequenceParser.ParseLockMode(privilege);
    internal static (TagAccessSequenceRequest Request, TimeSpan? Timeout) ParseSequenceRequest(string epc, string[] tokens, int startIndex) =>
        TagAccessSequenceParser.ParseSequenceRequest(epc, tokens, startIndex);

    private static void RequireConfirmation(bool confirmed, string command)
    {
        if (!confirmed)
        {
            throw new CliUsageException($"{command} modifies tag state and requires --yes.");
        }
    }

    internal static (string Bank, ushort WordPointer, ushort WordCount, ushort AntennaId, string? Password, uint? TimeoutSeconds, string? Data, string? Privilege, string? Target, string? KillPassword, bool DryRun, bool Confirm) ParseOptions(string action, string[] tokens, int startIndex) => TagAccessOptionParser.ParseOptions(action, tokens, startIndex);
}
