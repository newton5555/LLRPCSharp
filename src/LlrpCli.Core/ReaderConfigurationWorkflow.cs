using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlrpCli.Commands;
using LlrpSdk;

namespace LlrpCli;

internal sealed record ConfigurationReadView(
    JsonElement Settings, DateTimeOffset CapturedAtUtc,
    IReadOnlyList<AntennaStatus> Antennas, IReadOnlyList<ConfigurationGpiRow> Gpis,
    string[] VendorStatusKeys, VendorConfigurationParameter[] VendorParameters, ConfigurationParameterMetadata Metadata);
internal sealed record ConfigurationGpiRow(ushort Port, bool Configured, string State);
internal sealed record ConfigurationChange(string Path, JsonElement? Before, JsonElement? After);
internal sealed record ConfigurationMutation(
    string Outcome, string? Confirmation, JsonElement Before, JsonElement Candidate,
    ConfigurationChange[] Changes, SettingsDiagnosticSnapshot[] Diagnostics,
    JsonElement? Readback, string Message)
{
    public bool Success => Outcome is "preview" or "unchanged" or "verified";
}

/// <summary>Temporary preview, exact confirmation, and readback. No session-wide configuration draft.</summary>
internal static class ReaderConfigurationWorkflow
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public static Task<ReaderConfigurationSnapshot> ReadAsync(LlrpReader reader, CancellationToken token) =>
        reader.QueryConfigurationAsync(token);

    public static JsonElement ProjectSettings(LlrpReader reader, ReaderConfiguration configuration)
    {
        using var document = JsonDocument.Parse(ReaderSettingsSerializer.SerializeToJson(
            new ReaderSettings { Configuration = configuration }, ManagedSettingsWorkflow.GetSerializationContributors(reader)));
        return document.RootElement.Clone();
    }

    public static ConfigurationReadView ProjectRead(LlrpReader reader, ReaderConfigurationSnapshot snapshot) =>
        new(ProjectSettings(reader, snapshot.Configuration), snapshot.Status.CapturedAtUtc,
            snapshot.Status.Antennas, snapshot.Status.Gpis.Select(g =>
                new ConfigurationGpiRow(g.GpiPortNumber, g.Configured, g.State.ToString())).ToArray(),
            snapshot.Status.Extensions.Keys.Order(StringComparer.Ordinal).ToArray(),
            VendorConfigurationParameters.Capture(reader, snapshot.Configuration),
            ConfigurationParameterMetadata.Capture(snapshot, reader.Capabilities));

    public static async Task<JsonElement> GetAsync(LlrpReader reader, string[] args, CancellationToken token)
    {
        if (VendorConfigurationParameters.IsVendor(args.FirstOrDefault()))
        {
            var selectVendor = VendorConfigurationParameters.ParseGet(reader, args);
            return JsonSerializer.SerializeToElement(selectVendor(await ReadAsync(reader, token)), WebJson);
        }
        var select = ConfigurationPatch.ParseGet(args);
        return JsonSerializer.SerializeToElement(select((await ReadAsync(reader, token)).Configuration), WebJson);
    }

    public static ReaderConfiguration Load(LlrpReader reader, string path)
    {
        var settings = ManagedSettingsWorkflow.Load(reader, path);
        if (settings.Inventory is not null)
        {
            throw new CliUsageException("Use a configuration-only settings file (Inventory must be null). Use 'settings apply' for a complete configuration and inventory scheme.");
        }
        return settings.Configuration;
    }

    public static async Task SaveAsync(LlrpReader reader, string path, CancellationToken token)
    {
        var snapshot = await ReadAsync(reader, token);
        token.ThrowIfCancellationRequested();
        ManagedSettingsWorkflow.Save(reader, path, new ReaderSettings { Configuration = snapshot.Configuration });
    }

    public static Task<SettingsValidationResult> ValidateFileAsync(LlrpReader reader, string path, CancellationToken token) =>
        reader.ValidateConfigurationAsync(Load(reader, path), token);

    public static Task<ConfigurationMutation> SetAsync(LlrpReader reader, string[] args, CancellationToken token)
    {
        var (values, confirmation) = ParseConfirmation(args);
        // Reuse the legacy patch parser, without changing its public grammar.
        var patch = VendorConfigurationParameters.IsVendor(values.FirstOrDefault())
            ? VendorConfigurationParameters.ParseSet(reader, values)
            : ConfigurationPatch.ParseSet([.. values, "--yes"]);
        return MutateAsync(reader, "configuration.set", values, patch, confirmation, token);
    }

    public static Task<ConfigurationMutation> ApplyFileAsync(LlrpReader reader, string[] args, CancellationToken token)
    {
        var (values, confirmation) = ParseConfirmation(args);
        if (values.Length != 1)
        {
            throw new CliUsageException("configuration apply <file> [--confirm TOKEN]");
        }
        var candidate = Load(reader, values[0]);
        return MutateAsync(reader, "configuration.apply", values, _ => candidate, confirmation, token);
    }

    internal static (string[] Values, string? Confirmation) ParseConfirmation(string[] args)
    {
        int index = Array.FindIndex(args, a => a.Equals("--confirm", StringComparison.OrdinalIgnoreCase));
        if (args.Any(a => a.Equals("--yes", StringComparison.OrdinalIgnoreCase)) ||
            index >= 0 && (index != args.Length - 2 || args[^1].Length != 64 || !args[^1].All(Uri.IsHexDigit)))
        {
            throw new CliUsageException("Review the preview first, then repeat the exact operation with --confirm TOKEN.");
        }
        return index < 0 ? (args, null) : (args[..index], args[^1].ToUpperInvariant());
    }

    internal static string Confirmation(string connectionId, string action, string[] args, JsonElement before, JsonElement candidate)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new { connectionId, action, args, before, candidate }, WebJson);
        return Convert.ToHexString(SHA256.HashData(data));
    }

    private static ConfigurationChange[] Diff(JsonElement before, JsonElement after)
    {
        var changes = new List<ConfigurationChange>();
        Walk("configuration", before.GetProperty("settings").GetProperty("configuration"),
            after.GetProperty("settings").GetProperty("configuration"));
        return changes.ToArray();

        void Walk(string path, JsonElement? a, JsonElement? b)
        {
            if (a.HasValue && b.HasValue && JsonElement.DeepEquals(a.Value, b.Value))
            {
                return;
            }
            if (a is { ValueKind: JsonValueKind.Object } left && b is { ValueKind: JsonValueKind.Object } right)
            {
                foreach (string name in left.EnumerateObject().Select(p => p.Name)
                    .Union(right.EnumerateObject().Select(p => p.Name)).Order(StringComparer.Ordinal))
                {
                    Walk(path + "." + name, left.TryGetProperty(name, out var av) ? av : null,
                        right.TryGetProperty(name, out var bv) ? bv : null);
                }
            }
            else
            {
                changes.Add(new(path, a, b));
            }
        }
    }

    private static async Task<ConfigurationMutation> MutateAsync(
        LlrpReader reader, string action, string[] args,
        Func<ReaderConfiguration, ReaderConfiguration> patch, string? confirmation, CancellationToken token)
    {
        string connectionId = reader.ConnectionId;
        var source = await ReadAsync(reader, token);
        var before = ProjectSettings(reader, source.Configuration);
        var desired = patch(source.Configuration);
        var validation = await reader.ValidateConfigurationAsync(desired, token);
        validation.ThrowIfInvalid();
        var candidate = ProjectSettings(reader, desired);
        var diagnostics = validation.Diagnostics.Select(SettingsDiagnosticSnapshot.Capture).ToArray();
        var changes = Diff(before, candidate);
        var expected = Confirmation(connectionId, action, args, before, candidate);
        ConfigurationMutation Result(string outcome, string message, string? confirm = null, JsonElement? readback = null) =>
            new(outcome, confirm, before, candidate, changes, diagnostics, readback, message);
        if (confirmation is not null && confirmation != expected)
        {
            return Result("stale", "Configuration, connection, or arguments changed. Review a fresh preview.");
        }
        if (changes.Length == 0)
        {
            return Result("unchanged", "Configuration already matches; no write sent.");
        }
        if (confirmation is null)
        {
            return Result("preview", "Review the full supported configuration write; repeat the command with --confirm TOKEN.", expected);
        }

        // Confirmed command performs a fresh read above. A further change between that read
        // and SET_READER_CONFIG remains possible; this is not atomic compare-and-set.
        token.ThrowIfCancellationRequested();
        if (reader.ConnectionId != connectionId)
        {
            return Result("stale", "Reader connection changed. Review a fresh preview.");
        }
        try
        {
            await reader.ApplyConfigurationAsync(desired, token);
        }
        catch (Exception)
        {
            // No blind retry when a device write cannot be confirmed.
            return Result("write_unconfirmed", "Configuration write not confirmed; refresh before considering another attempt.");
        }
        var verification = await WriteReadback.VerifyAsync<JsonElement>(
            async () => ProjectSettings(reader, (await ReadAsync(reader, token)).Configuration),
            actual => Diff(candidate, actual).Length == 0);
        return verification.Outcome switch
        {
            "verified" => Result("verified", "Configuration write acknowledged and readback verified.", readback: verification.Value),
            "readback_mismatch" => Result("readback_mismatch", "Write acknowledged, but observed configuration differs from candidate.", readback: verification.Value),
            _ => Result("readback_unavailable", "Write acknowledged; verification unavailable. Refresh configuration before retrying."),
        };
    }
}
