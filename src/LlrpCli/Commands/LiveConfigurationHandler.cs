using LlrpSdk;
using Spectre.Console;

namespace LlrpCli.Commands;

internal sealed class LiveConfigurationHandler(IAnsiConsole console, LiveSessionContext session)
{
    public const string Usage = "configuration get <field> | set <field> <value> --yes | show [--json] | edit | validate <file> | apply <file> --yes | save <file>";

    public async Task<DeviceCommandResult> HandleAsync(string[] tokens, CancellationToken cancellationToken)
    {
        var reader = session.Reader;
        if (reader?.IsConnected != true)
        {
            throw new CliUsageException("Not connected. Run 'connect <host>' first.");
        }

        string action = tokens.Length > 1 ? tokens[1].ToLowerInvariant() : "";
        switch (action)
        {
            case "get":
                var select = ConfigurationPatch.ParseGet(tokens[2..]);
                var observed = await reader.QueryConfigurationAsync(cancellationToken);
                var data = select(observed.Configuration);
                console.WriteLine(System.Text.Json.JsonSerializer.Serialize(data, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { WriteIndented = true }));
                return DeviceCommandResult.Ok(data);
            case "set":
                var patch = ConfigurationPatch.ParseSet(tokens[2..]);
                var before = await reader.QueryConfigurationAsync(cancellationToken);
                var merged = patch(before.Configuration);
                var check = await reader.ValidateConfigurationAsync(merged, cancellationToken);
                SettingsRenderer.RenderValidation(console, check);
                if (!check.IsValid)
                {
                    return DeviceCommandResult.Validation(check);
                }
                await reader.ApplyConfigurationAsync(merged, cancellationToken);
                console.MarkupLine("[green]Configuration write acknowledged; other supported readback fields retained. Inventory resources were not redeployed.[/]");
                return DeviceCommandResult.Ok(new { applied = true, diagnostics = check.Diagnostics });
            case "show" when tokens.Length == 2 || tokens.Length == 3 && tokens[2].Equals("--json", StringComparison.OrdinalIgnoreCase):
                var snapshot = await reader.QueryConfigurationAsync(cancellationToken);
                var settings = new ReaderSettings { Configuration = snapshot.Configuration };
                // The canonical serializer preserves vendor configuration contributors.
                SettingsRenderer.RenderJson(console, reader, settings);
                using (var document = System.Text.Json.JsonDocument.Parse(ReaderSettingsSerializer.SerializeToJson(settings, ManagedSettingsWorkflow.GetSerializationContributors(reader))))
                {
                    return DeviceCommandResult.Ok(document.RootElement.Clone());
                }
            case "edit" when tokens.Length == 2:
                var source = await reader.QueryConfigurationAsync(cancellationToken);
                var result = await new SettingsEditor(console, reader, SettingsEditorScope.Configuration)
                    .EditAsync(new ReaderSettings { Configuration = source.Configuration }, cancellationToken);
                if (result.Action == EditorResultAction.SaveToFile)
                {
                    string path = console.Prompt(new TextPrompt<string>("Configuration file path:"));
                    ManagedSettingsWorkflow.Save(reader, path, result.Settings);
                }
                else if (result.Action == EditorResultAction.Apply)
                {
                    var diagnostics = await reader.ValidateConfigurationAsync(result.Settings.Configuration, cancellationToken);
                    SettingsRenderer.RenderValidation(console, diagnostics);
                    if (diagnostics.IsValid && console.Confirm("Apply device configuration only?", defaultValue: false))
                    {
                        await reader.ApplyConfigurationAsync(result.Settings.Configuration, cancellationToken);
                    }
                }
                return DeviceCommandResult.Ok();
            case "save" when tokens.Length == 3:
                var current = await reader.QueryConfigurationAsync(cancellationToken);
                ManagedSettingsWorkflow.Save(reader, tokens[2], new ReaderSettings { Configuration = current.Configuration });
                console.MarkupLine($"[green]Configuration saved to {Markup.Escape(tokens[2])}.[/]");
                return DeviceCommandResult.Ok(new { file = tokens[2] });
            case "validate" when tokens.Length == 3:
                var validated = await reader.ValidateConfigurationAsync(LoadConfiguration(reader, tokens[2]), cancellationToken);
                SettingsRenderer.RenderValidation(console, validated);
                return DeviceCommandResult.Validation(validated);
            case "apply" when tokens.Length == 4 && tokens[3].Equals("--yes", StringComparison.OrdinalIgnoreCase):
                var configuration = LoadConfiguration(reader, tokens[2]);
                var validation = await reader.ValidateConfigurationAsync(configuration, cancellationToken);
                SettingsRenderer.RenderValidation(console, validation);
                if (!validation.IsValid)
                {
                    return DeviceCommandResult.Validation(validation);
                }
                await reader.ApplyConfigurationAsync(configuration, cancellationToken);
                console.MarkupLine("[green]Reader configuration applied; inventory resources were not redeployed.[/]");
                return DeviceCommandResult.Ok(new { applied = true, diagnostics = validation.Diagnostics });
            default:
                throw new CliUsageException(Usage);
        }
    }

    internal static ReaderConfiguration LoadConfiguration(LlrpReader reader, string path)
    {
        var settings = ManagedSettingsWorkflow.Load(reader, path);
        if (settings.Inventory is not null)
        {
            throw new CliUsageException("Use a configuration-only settings file (Inventory must be null). Use 'settings apply' for a complete configuration and inventory scheme.");
        }
        return settings.Configuration;
    }
}
