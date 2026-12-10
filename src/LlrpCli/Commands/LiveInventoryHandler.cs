using LlrpCli.Rendering;
using LlrpSdk;
using Spectre.Console;

namespace LlrpCli.Commands;

/// <summary>
/// Owns SDK-managed inventory and its Live Shell tag-report stream.
/// </summary>
internal sealed class LiveInventoryHandler(
    IAnsiConsole console,
    LiveSessionContext session,
    LiveMonitorHandler monitor)
{
    public async Task HandleAsync(string[] tokens, CancellationToken cancellationToken)
    {
        if (tokens.Length < 2)
        {
            RenderUsage();
            return;
        }

        switch (tokens[1].ToLowerInvariant())
        {
            case "get":
                if (tokens.Length != 2) { throw new CliUsageException("Usage: inventory get"); }
                if (!EnsureConnected()) { return; }
                var currentDraft = await ResolveDraftSourceAsync(session.Reader!, cancellationToken);
                console.MarkupLine(session.InventoryDraft is not null ? "[yellow]Local draft (not deployed).[/]" : "[grey]Current submitted intent or SDK defaults; not device readback.[/]");
                SettingsRenderer.RenderJson(console, session.Reader!, new ReaderSettings { Inventory = currentDraft });
                break;

            case "set":
                var patch = InventoryPatch.Parse(tokens[2..]);
                if (!EnsureConnected()) { return; }
                var draftReader = session.Reader!;
                var nextDraft = patch(await ResolveDraftSourceAsync(draftReader, cancellationToken));
                var draftValidation = await draftReader.ValidateInventoryAsync(nextDraft, cancellationToken);
                SettingsRenderer.RenderValidation(console, draftValidation);
                if (!draftValidation.IsValid) { return; }
                session.InventoryDraft = nextDraft;
                console.MarkupLine("[green]Local inventory draft updated. Run 'inventory prepare' to deploy; device resources unchanged.[/]");
                break;

            case "save":
                if (tokens.Length != 3) { throw new CliUsageException("Usage: inventory save <file>"); }
                if (!EnsureConnected()) { return; }
                var saveReader = session.Reader!;
                ManagedSettingsWorkflow.Save(saveReader, tokens[2], new ReaderSettings { Inventory = await ResolveDraftSourceAsync(saveReader, cancellationToken) });
                console.MarkupLine("[green]Inventory intent saved. Device resources unchanged.[/]");
                break;

            case "show":
                if (tokens.Length != 2) { throw new CliUsageException("Usage: inventory show"); }
                if (!EnsureConnected()) { return; }
                var shown = session.Reader!.AppliedInventory?.SourceSettings ?? session.Reader.DesiredSettings?.Inventory;
                if (shown is null)
                {
                    console.MarkupLine("[yellow]No submitted Settings inventory intent. Use 'inventory edit' or 'inventory prepare --defaults'.[/]");
                    return;
                }
                console.MarkupLine("[grey]Submitted inventory intent, not a device readback.[/]");
                SettingsRenderer.RenderJson(console, session.Reader, new ReaderSettings { Inventory = shown });
                break;

            case "validate":
                if (tokens.Length != 3) { throw new CliUsageException("Usage: inventory validate <file>"); }
                if (!EnsureConnected()) { return; }
                var validatedInventory = ManagedSettingsWorkflow.Load(session.Reader!, tokens[2]).Inventory
                    ?? throw new CliUsageException("Inventory source must contain Inventory intent.");
                SettingsRenderer.RenderValidation(console, await session.Reader!.ValidateInventoryAsync(validatedInventory, cancellationToken));
                break;

            case "edit":
                if (tokens.Length != 2) { throw new CliUsageException("Usage: inventory edit"); }
                if (!EnsureConnected()) { return; }
                var editReader = session.Reader!;
                var initial = await ResolveDraftSourceAsync(editReader, cancellationToken);
                var edit = await new SettingsEditor(console, editReader, SettingsEditorScope.Inventory)
                    .EditAsync(new ReaderSettings { Inventory = initial }, cancellationToken);
                if (edit.Action == EditorResultAction.SaveToFile)
                {
                    string path = console.Prompt(new TextPrompt<string>("Inventory settings file path:"));
                    ManagedSettingsWorkflow.Save(editReader, path, edit.Settings);
                }
                else if (edit.Action == EditorResultAction.Apply)
                {
                    var diagnostics = await editReader.ValidateInventoryAsync(edit.Settings.Inventory!, cancellationToken);
                    SettingsRenderer.RenderValidation(console, diagnostics);
                    if (diagnostics.IsValid && console.Confirm("Prepare Inventory only, without changing device configuration or starting inventory?", defaultValue: false))
                    {
                        await editReader.PrepareInventoryAsync(edit.Settings.Inventory!, cancellationToken);
                        session.InventoryDraft = null;
                    }
                }
                break;

            case "prepare":
            case "start":
                {
                    bool prepare = tokens[1].Equals("prepare", StringComparison.OrdinalIgnoreCase);
                    ValidateStartOptions(tokens);
                    bool hasSource = tokens.Any(static token => token.Equals("--defaults", StringComparison.OrdinalIgnoreCase))
                        || tokens.Any(static token => token.Equals("--settings", StringComparison.OrdinalIgnoreCase));
                    bool replaceAll = tokens.Any(static token => token.Equals("--replace-all", StringComparison.OrdinalIgnoreCase));
                    bool useDraft = prepare && !hasSource && session.InventoryDraft is not null;
                    if (prepare && ((!hasSource && !useDraft) || tokens.Any(static token =>
                        token.Equals("--monitor", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("--monitor-duration", StringComparison.OrdinalIgnoreCase))))
                    {
                        throw new CliUsageException("Usage: inventory prepare [--defaults|--settings <file>] [--replace-all]");
                    }

                    // Parse everything before observing, deploying or otherwise mutating a reader.
                    LiveMonitorMode monitorMode = prepare ? LiveMonitorMode.None : ParseStartMonitorMode(tokens);
                    int? monitorDurationSeconds = ParseStartMonitorDurationSeconds(tokens);
                    if (monitorDurationSeconds is not null && monitorMode == LiveMonitorMode.None)
                    {
                        throw new CliUsageException("inventory start --monitor-duration requires --monitor live or --monitor frames.");
                    }
                    if (!EnsureConnected())
                    {
                        return;
                    }

                    if (!prepare && !hasSource && session.InventoryDraft is not null)
                    {
                        throw new CliUsageException("A local inventory draft is pending. Run 'inventory prepare' before starting, or specify an explicit source.");
                    }
                    LlrpReader reader = session.Reader!;
                    await reader.ObserveResourcesAsync(cancellationToken).ConfigureAwait(false);
                    if (reader.OperationState == ReaderOperationState.Inventorying)
                    {
                        console.MarkupLine("[yellow]Inventory is already running or armed. Stop it before preparing or starting another run.[/]");
                        return;
                    }

                    if (hasSource || useDraft)
                    {
                        ReaderSettings requested = useDraft
                            ? new ReaderSettings { Inventory = session.InventoryDraft }
                            : await OneShotInventorySourceAsync(reader, tokens, cancellationToken).ConfigureAwait(false);
                        InventorySettings inventory = requested.Inventory ?? throw new CliUsageException(
                            "Inventory source must contain Inventory intent.");
                        SettingsValidationResult validation = await reader.ValidateInventoryAsync(inventory, cancellationToken).ConfigureAwait(false);
                        if (!validation.IsValid)
                        {
                            SettingsRenderer.RenderValidation(console, validation);
                            return;
                        }
                        var policy = replaceAll ? ResourceTakeoverPolicy.ReplaceAll : ResourceTakeoverPolicy.PreserveForeign;
                        await reader.PrepareInventoryAsync(inventory, policy, cancellationToken).ConfigureAwait(false);
                        session.InventoryDraft = null;
                        console.MarkupLine("[green]Inventory prepared; device configuration was not applied.[/]");
                    }
                    else if (replaceAll && reader.DesiredSettings?.Inventory is null)
                    {
                        throw new CliUsageException("No retained Inventory intent. Use 'inventory start --defaults' or '--settings <file>'.");
                    }
                    else if (!replaceAll && reader.AppliedInventory is null)
                    {
                        throw new CliUsageException("No confirmed prepared Inventory. Use 'inventory prepare --defaults' or 'inventory start --defaults'.");
                    }

                    if (prepare)
                    {
                        break;
                    }
                    session.InventorySession = !hasSource && replaceAll
                        ? await reader.RedeployInventoryAsync(ResourceTakeoverPolicy.ReplaceAll, cancellationToken).ConfigureAwait(false)
                        : await reader.StartPreparedInventoryAsync(cancellationToken).ConfigureAwait(false);
                    if (session.InventorySession.Settings is { } intent)
                    {
                        RenderStartedSummary(intent);
                    }
                    await monitor.MonitorAsync(monitorMode, monitorDurationSeconds, filterType: null, cancellationToken);
                    break;
                }

            case "restart":
                ValidateStartOptions(tokens);
                if (tokens.Any(static token => token.Equals("--defaults", StringComparison.OrdinalIgnoreCase) ||
                    token.Equals("--settings", StringComparison.OrdinalIgnoreCase) ||
                    token.Equals("--replace-all", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new CliUsageException("inventory restart reuses a confirmed prepared Settings graph; do not specify a source or takeover.");
                }
                var restartMode = ParseStartMonitorMode(tokens);
                var restartDuration = ParseStartMonitorDurationSeconds(tokens);
                if (restartDuration is not null && restartMode == LiveMonitorMode.None)
                {
                    throw new CliUsageException("inventory restart --monitor-duration requires an active monitor.");
                }
                if (!EnsureConnected()) { return; }
                if (session.InventoryDraft is not null)
                {
                    throw new CliUsageException("A local inventory draft is pending. Stop inventory and prepare it before restarting.");
                }
                if (session.Reader!.AppliedInventory is not { IsCallerAuthored: false })
                {
                    throw new CliUsageException("No confirmed Settings inventory to restart.");
                }
                await StopAsync(cancellationToken);
                session.InventorySession = await session.Reader.StartPreparedInventoryAsync(cancellationToken);
                await monitor.MonitorAsync(restartMode, restartDuration, filterType: null, cancellationToken);
                break;

            case "reports":
                if (tokens.Length != 2) { throw new CliUsageException("Usage: inventory reports"); }
                if (!EnsureConnected()) { return; }
                var reports = await session.Reader!.RequestTagReportsAsync(cancellationToken);
                var table = new Table().Border(TableBorder.Rounded);
                table.AddColumns("EPC", "TID", "Antenna", "RSSI", "Seen");
                foreach (var report in reports)
                {
                    table.AddRow(report.EpcHex, report.TidHex, report.AntennaId?.ToString() ?? "-", report.PeakRssi?.ToString() ?? "-", report.SeenCount?.ToString() ?? "-");
                }
                console.Write(table);
                console.MarkupLine($"[grey]{reports.Count} report(s) returned.[/]");
                break;

            case "clear":
                if (tokens.Length != 3 || !tokens[2].Equals("--yes", StringComparison.OrdinalIgnoreCase))
                {
                    throw new CliUsageException("Usage: inventory clear --yes");
                }
                if (!EnsureConnected()) { return; }
                await session.Reader!.ClearInventorySettingsAsync(cancellationToken);
                session.InventorySession = null;
                session.InventoryDraft = null;
                console.MarkupLine("[green]Managed Settings inventory cleared.[/]");
                break;

            case "stop":
                if (tokens.Length != 2)
                {
                    throw new CliUsageException("Usage: inventory stop");
                }
                if (!EnsureConnected())
                {
                    return;
                }
                await StopAsync(cancellationToken);
                console.MarkupLine("[bold springgreen2]✔ SDK-managed inventory stopped.[/]");
                break;

            case "status":
                bool refresh = tokens.Length == 3 && tokens[2].Equals("--refresh", StringComparison.OrdinalIgnoreCase);
                if (tokens.Length > 3 || (tokens.Length == 3 && !refresh))
                {
                    throw new CliUsageException("Usage: inventory status [--refresh]");
                }
                if (!EnsureConnected())
                {
                    return;
                }
                if (refresh)
                {
                    await session.Reader!.ObserveResourcesAsync(cancellationToken).ConfigureAwait(false);
                }
                RenderStatus();
                break;

            default:
                RenderUsage();
                break;
        }
    }

    private async Task<InventorySettings> ResolveDraftSourceAsync(LlrpReader reader, CancellationToken cancellationToken) =>
        session.InventoryDraft ?? reader.AppliedInventory?.SourceSettings ?? reader.DesiredSettings?.Inventory
            ?? (await reader.GetDefaultSettingsAsync(cancellationToken)).Settings.Inventory
            ?? throw new CliUsageException("No Inventory intent available.");

    private bool EnsureConnected()
    {
        if (session.Reader is not null && session.Reader.IsConnected)
        {
            return true;
        }

        console.MarkupLine("[yellow]Not connected. Run 'connect <host>' first.[/]");
        return false;
    }

    private static async Task<ReaderSettings> OneShotInventorySourceAsync(
        LlrpReader reader,
        string[] tokens,
        CancellationToken cancellationToken)
    {
        for (int index = 2; index + 1 < tokens.Length; index++)
        {
            if (tokens[index].Equals("--settings", StringComparison.OrdinalIgnoreCase)
                && index + 1 < tokens.Length)
            {
                return ManagedSettingsWorkflow.Load(reader, tokens[index + 1]);
            }
        }

        ReaderSettingsDefaults defaults = await reader.GetDefaultSettingsAsync(cancellationToken).ConfigureAwait(false);
        return defaults.Settings;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (session.Reader?.IsConnected == true &&
            (session.Reader.AppliedInventory is not null || session.InventorySession is { IsCompleted: false }))
        {
            await session.Reader.StopInventoryAsync(cancellationToken).ConfigureAwait(false);
        }
        session.InventorySession = null;
    }

    private static LiveMonitorMode ParseStartMonitorMode(string[] tokens)
    {
        // --replace-all is a boolean option, so options are not necessarily aligned as
        // name/value pairs. Scan for --monitor rather than assuming a fixed stride.
        for (int index = 2; index < tokens.Length; index++)
        {
            if (tokens[index].Equals("--monitor", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= tokens.Length)
                {
                    throw new CliUsageException("Usage: inventory start [--defaults|--settings <file>] [--replace-all] [--monitor live|frames|none] [--monitor-duration seconds]");
                }
                return ParseMonitorMode(tokens[index + 1]);
            }
        }
        return LiveMonitorMode.Live;
    }

    private static void ValidateStartOptions(string[] tokens)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool useDefaults = false;
        bool useSettings = false;
        for (int index = 2; index < tokens.Length;)
        {
            string option = tokens[index];
            if (option.Equals("--replace-all", StringComparison.OrdinalIgnoreCase))
            {
                if (!seen.Add(option))
                {
                    throw new CliUsageException($"{option} may only be specified once.");
                }
                index++;
                continue;
            }
            bool knownOption = option.Equals("--monitor", StringComparison.OrdinalIgnoreCase)
                || option.Equals("--monitor-duration", StringComparison.OrdinalIgnoreCase)
                || option.Equals("--defaults", StringComparison.OrdinalIgnoreCase)
                || option.Equals("--settings", StringComparison.OrdinalIgnoreCase);
            if (!knownOption)
            {
                throw new CliUsageException("Usage: inventory start [--defaults|--settings <file>] [--replace-all] [--monitor live|frames|none] [--monitor-duration seconds]");
            }
            if (option.Equals("--defaults", StringComparison.OrdinalIgnoreCase))
            {
                if (!seen.Add(option))
                {
                    throw new CliUsageException($"{option} may only be specified once.");
                }
                useDefaults = true;
                index++;
                continue;
            }
            if (index + 1 >= tokens.Length || tokens[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new CliUsageException("Usage: inventory start [--defaults|--settings <file>] [--replace-all] [--monitor live|frames|none] [--monitor-duration seconds]");
            }
            if (!seen.Add(option))
            {
                throw new CliUsageException($"{option} may only be specified once.");
            }

            if (option.Equals("--settings", StringComparison.OrdinalIgnoreCase))
            {
                useSettings = true;
            }
            index += 2;
        }

        if (useDefaults && useSettings)
        {
            throw new CliUsageException("inventory start accepts either --defaults or --settings, not both.");
        }
    }

    private static int? ParseStartMonitorDurationSeconds(string[] tokens)
    {
        for (int index = 2; index + 1 < tokens.Length; index++)
        {
            if (tokens[index].Equals("--monitor-duration", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= tokens.Length || !int.TryParse(tokens[index + 1], out int seconds) || seconds <= 0)
                {
                    throw new CliUsageException("--monitor-duration must be a positive whole number of seconds.");
                }

                return seconds;
            }
        }

        return null;
    }

    private static LiveMonitorMode ParseMonitorMode(string value) => value.ToLowerInvariant() switch
    {
        "live" => LiveMonitorMode.Live,
        "frames" => LiveMonitorMode.Frames,
        "none" => LiveMonitorMode.None,
        _ => throw new CliUsageException("--monitor must be live, frames, or none.")
    };

    private void RenderStartedSummary(InventorySettings settings)
    {
        string scope = settings.AntennaIds.Count == 1 && settings.AntennaIds[0] == 0 ? "All antennas" : $"Antenna {string.Join(',', settings.AntennaIds)}";
        string attachedInfo = settings.AttachedData.Enabled
            ? $"AttachedData [Bank={settings.AttachedData.MemoryBank}, Ptr={settings.AttachedData.WordPointer}, Len={settings.AttachedData.WordCount}]"
            : "No AttachedData";

        console.MarkupLine($"[bold springgreen2]✔ SDK-managed inventory started.[/] ({scope}, Session={settings.Session}, Pop={settings.TagPopulationEstimate}, Mode={settings.ModeIndex}, Tari={settings.Tari}, {Markup.Escape(attachedInfo)})");
    }

    private void RenderStatus()
    {
        if (session.Reader is null)
        {
            return;
        }
        if (session.InventoryDraft is not null)
        {
            console.MarkupLine("[yellow]Local inventory draft pending. Run 'inventory get' to inspect it.[/]");
        }
        bool isRunning = session.Reader.OperationState == ReaderOperationState.Inventorying;
        string statusText = isRunning ? "[springgreen2]Inventory is running or armed.[/]" : $"[yellow]SDK-managed inventory is not running (state: {session.Reader.OperationState}).[/]";
        console.MarkupLine(statusText);

        if (session.Reader.AppliedInventory?.SourceSettings is { } settings)
        {
            string scope = settings.AntennaIds.Count == 1 && settings.AntennaIds[0] == 0 ? "All" : string.Join(',', settings.AntennaIds);
            console.MarkupLine($"  [dim]Antenna:[/] {scope} | [dim]Session:[/] {settings.Session} | [dim]Pop:[/] {settings.TagPopulationEstimate} | [dim]Mode:[/] {settings.ModeIndex} | [dim]Tari:[/] {settings.Tari}");
            if (settings.AttachedData.Enabled)
            {
                console.MarkupLine($"  [dim]AttachedData:[/] Bank={settings.AttachedData.MemoryBank}, Ptr={settings.AttachedData.WordPointer}, Len={settings.AttachedData.WordCount}");
            }

            console.MarkupLine("  [dim]Source:[/] Reader-deployed high-level settings. Use 'settings show' to inspect it.");
        }
        else
        {
            console.MarkupLine("  [yellow]No confirmed high-level Inventory. Run 'inventory prepare --defaults' or 'inventory start --defaults'.[/]");
        }
    }

    private void RenderUsage()
    {
        console.MarkupLine("[red]Usage:[/] inventory get | set <options> | save <file> | show | edit | validate <file> | prepare [[--defaults|--settings <file>]] [[--replace-all]] | start [[--defaults|--settings <file>]] [[--replace-all]] [[--monitor live|frames|none]] [[--monitor-duration seconds]] | stop | restart | reports | clear --yes | status [[--refresh]]");
    }

}
