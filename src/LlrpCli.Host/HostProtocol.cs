using System.Text.Json;

namespace LlrpCli.Host;

/// <summary>Private, versioned transport. Not the SDK or one-shot CLI JSON contract.</summary>
internal sealed class HostProtocol
{
    public const int Version = 2;
    public const int MaxCommandChars = 16384;
    private long lastId;

    internal sealed record TagQuery(long Epoch, long After);
    internal sealed record Request(long Id, string? Command, bool IsCancel, TagQuery? Tags = null, string? Capture = null, string? Decode = null);
    internal sealed record StatusData(string Kind, bool Simulated, bool Connected, string Endpoint,
        string Inventory, bool Frames, ReaderStatusSnapshot? Reader = null);

    internal sealed record CapabilitiesData(string Kind, ReaderCapabilitiesSnapshot Capabilities);

    internal sealed record InventoryIntentData(string Kind, string Action, InventoryIntentSnapshot Intent,
        InventoryIntentSnapshot? Applied, bool Pending, bool? IsValid = null,
        SettingsDiagnosticSnapshot[]? Diagnostics = null);
    internal sealed record SettingsValidationData(string Kind, string Action, bool IsValid,
        SettingsDiagnosticSnapshot[] Diagnostics);

    internal sealed record InventoryStatusData(string Kind, ReaderStatusSnapshot Status,
        InventoryIntentSnapshot? Intent, InventoryIntentSnapshot? Applied, bool Pending, bool? IsCallerAuthored,
        string? ObservedManagedState, string? SessionState, bool? SessionCompleted, long? DroppedReports, string? SessionMode, uint? SessionRoSpecId);
    internal sealed record InventoryReportsData(string Kind, int Total, InventoryReportSnapshot[] Reports);

    // IDs are positive and strictly increasing for command requests; cancellation
    // references an existing ID and never allocates a new one.
    public Request Parse(string line, bool allowViews = false)
    {
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("Expected a request object.");
        }
        var fields = root.EnumerateObject().ToArray();
        // Local views read Host projections. They never consume a command ID,
        // enter command dispatch, cancel work or change reader state.
        if (allowViews && fields.Length == 3 && root.TryGetProperty("view", out var view) &&
            view.GetString() == "tags" && root.TryGetProperty("epoch", out var epoch) &&
            epoch.TryGetInt64(out long generation) && generation > 0 &&
            root.TryGetProperty("after", out var after) && after.TryGetInt64(out long revision) && revision >= 0)
        {
            return new(0, null, false, new(generation, revision));
        }
        if (allowViews && fields.Length == 2 && root.TryGetProperty("view", out var kind) &&
            kind.GetString() == "capture" && root.TryGetProperty("action", out var action) &&
            action.GetString() is "start" or "stop" or "poll" or "clear")
        {
            return new(0, null, false, Capture: action.GetString());
        }
        if (allowViews && fields.Length == 2 && root.TryGetProperty("view", out var local) &&
            local.GetString() == "decode" && root.TryGetProperty("hex", out var raw) &&
            raw.GetString() is { Length: >= 20 and <= 8192 } hex && hex.Length % 2 == 0 &&
            hex.All(char.IsAsciiHexDigit))
        {
            return new(0, null, false, Decode: hex);
        }
        if (fields.Length == 1 && root.TryGetProperty("cancel", out var cancel) &&
            cancel.TryGetInt64(out long target) && target > 0)
        {
            return new(target, null, true);
        }
        if (fields.Length != 2 || !root.TryGetProperty("id", out var idValue) ||
            !idValue.TryGetInt64(out long id) || id <= lastId ||
            !root.TryGetProperty("command", out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw new FormatException("Invalid request or non-increasing request ID.");
        }
        string command = value.GetString()!.Trim();
        if (command.Length == 0 || command.Length > MaxCommandChars || command.Any(char.IsControl))
        {
            throw new FormatException("Invalid command length or control character.");
        }
        lastId = id;
        return new(id, command, false);
    }

    public static object Hello(bool simulated, IReadOnlyDictionary<string, string> hints,
        IReadOnlyList<InteractiveCommandSpec>? operations = null) =>
        new
        {
            type = "hello", protocol = Version, simulated, wireCapture = !simulated, commands = hints.Keys, hints,
            operations = operations?.Select(spec => new
            {
                spec.Id, spec.Path, spec.Aliases, spec.Usage, spec.Description,
                spec.RequiresConnection, spec.Cancellable, spec.AcceptsArguments, spec.RiskPolicy, spec.Parameters,
            }),
        };

    public static object Result(long id, string code, string text, object? data = null, string? messageId = null, string? protocolVersion = null) =>
        protocolVersion is not null ? new { type = "result", id, code, text, data, messageId, protocolVersion } :
        messageId is null ? new { type = "result", id, code, text, data } :
            new { type = "result", id, code, text, data, messageId };

    public static object InvalidRequest() => new { type = "protocol_error", text = "Invalid host request" };
}
