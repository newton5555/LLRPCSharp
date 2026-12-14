using LlrpSdk;

namespace LlrpCli.Commands;

/// <summary>Parses small configuration changes without inventing reader RF defaults.</summary>
internal static class ConfigurationPatch
{
    private static readonly IReadOnlyDictionary<string, (Func<EventNotificationConfiguration, bool> Get, Func<EventNotificationConfiguration, bool, EventNotificationConfiguration> Set)> Events =
        new Dictionary<string, (Func<EventNotificationConfiguration, bool>, Func<EventNotificationConfiguration, bool, EventNotificationConfiguration>)>(StringComparer.OrdinalIgnoreCase)
        {
            ["hopping"] = (e => e.HoppingEventEnabled, (e, v) => e with { HoppingEventEnabled = v }),
            ["gpi"] = (e => e.GpiEventEnabled, (e, v) => e with { GpiEventEnabled = v }),
            ["rospec"] = (e => e.RoSpecEventEnabled, (e, v) => e with { RoSpecEventEnabled = v }),
            ["buffer-warning"] = (e => e.ReportBufferWarningEnabled, (e, v) => e with { ReportBufferWarningEnabled = v }),
            ["reader-exception"] = (e => e.ReaderExceptionEventEnabled, (e, v) => e with { ReaderExceptionEventEnabled = v }),
            ["rf-survey"] = (e => e.RfSurveyEventEnabled, (e, v) => e with { RfSurveyEventEnabled = v }),
            ["aispec"] = (e => e.AiSpecEventEnabled, (e, v) => e with { AiSpecEventEnabled = v }),
            ["antenna"] = (e => e.AntennaEventEnabled, (e, v) => e with { AntennaEventEnabled = v }),
            ["connection-attempt"] = (e => e.ConnectionAttemptEventEnabled, (e, v) => e with { ConnectionAttemptEventEnabled = v }),
            ["connection-close"] = (e => e.ConnectionCloseEventEnabled, (e, v) => e with { ConnectionCloseEventEnabled = v }),
        };

    internal static string[] EventNames => Events.Keys.ToArray();

    public const string GetUsage = "configuration get keepalive|hold-events|events | get antenna <id> | get event <name>";
    public const string SetUsage = "configuration set keepalive <ms|off> | set hold-events on|off | set event <name> on|off | set antenna <id> [--power-index N] [--sensitivity-index N] [--hop-table N] [--channel N] (all set commands require --yes)";

    public static Func<ReaderConfiguration, object?> ParseGet(string[] args) =>
        args.FirstOrDefault()?.ToLowerInvariant() switch
        {
            "keepalive" when args.Length == 1 => c => new { trigger = c.Keepalive.TriggerType.ToString(), intervalMs = c.Keepalive.IntervalMs },
            "hold-events" when args.Length == 1 => c => new { enabled = c.HoldEventsAndReportsUponReconnect },
            "events" when args.Length == 1 => c => Events.ToDictionary(e => e.Key, e => e.Value.Get(c.Events)),
            "event" when args.Length == 2 => ParseEventGet(args[1]),
            "antenna" when args.Length == 2 => ParseAntennaGet(args[1]),
            _ => throw new CliUsageException(GetUsage),
        };

    private static Func<ReaderConfiguration, object?> ParseEventGet(string name)
    {
        var entry = GetEvent(name);
        return c => new { name, enabled = entry.Get(c.Events) };
    }

    private static Func<ReaderConfiguration, object?> ParseAntennaGet(string idText)
    {
        ushort id = PositiveId(idText);
        return c => new { antennaId = id, reported = c.Antennas.Any(a => a.AntennaId == id), configuration = c.Antennas.SingleOrDefault(a => a.AntennaId == id) };
    }

    public static Func<ReaderConfiguration, ReaderConfiguration> ParseSet(string[] args)
    {
        if (args.Length < 3 || !args[^1].Equals("--yes", StringComparison.OrdinalIgnoreCase))
        {
            throw new CliUsageException(SetUsage);
        }
        string[] values = args[..^1];
        switch (values[0].ToLowerInvariant())
        {
            case "keepalive" when values.Length == 2:
                bool off = values[1].Equals("off", StringComparison.OrdinalIgnoreCase);
                uint interval = 0;
                if (!off && (!uint.TryParse(values[1], out interval) || interval == 0))
                {
                    throw new CliUsageException("Keepalive must be a positive interval in milliseconds or off.");
                }
                return c => c with { Keepalive = new KeepaliveConfiguration { TriggerType = off ? KeepaliveTriggerType.None : KeepaliveTriggerType.Periodic, IntervalMs = interval } };
            case "hold-events" when values.Length == 2:
                bool hold = ParseOnOff(values[1]);
                return c => c with { HoldEventsAndReportsUponReconnect = hold };
            case "event" when values.Length == 3:
                var entry = GetEvent(values[1]);
                bool enabled = ParseOnOff(values[2]);
                return c => c with { Events = entry.Set(c.Events, enabled) };
            case "antenna" when values.Length >= 4:
                return ParseAntennaSet(values);
            default:
                throw new CliUsageException(SetUsage);
        }
    }

    private static Func<ReaderConfiguration, ReaderConfiguration> ParseAntennaSet(string[] args)
    {
        ushort id = PositiveId(args[1]);
        var values = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        for (int i = 2; i < args.Length; i += 2)
        {
            string name = args[i].ToLowerInvariant();
            if (name is not ("--power-index" or "--sensitivity-index" or "--hop-table" or "--channel")
                || i + 1 >= args.Length || !ushort.TryParse(args[i + 1], out ushort value) || !values.TryAdd(name, value))
            {
                throw new CliUsageException("Invalid, missing or duplicate antenna option. " + SetUsage);
            }
        }
        return c =>
        {
            var existing = c.Antennas.SingleOrDefault(a => a.AntennaId == id) ?? new AntennaConfigurationSettings { AntennaId = id };
            ushort? Pick(string name, ushort? original) => values.TryGetValue(name, out ushort value) ? value : original;
            var changed = existing with
            {
                ReceiverSensitivityIndex = Pick("--sensitivity-index", existing.ReceiverSensitivityIndex),
                TransmitPowerIndex = Pick("--power-index", existing.TransmitPowerIndex),
                HopTableId = Pick("--hop-table", existing.HopTableId),
                ChannelIndex = Pick("--channel", existing.ChannelIndex),
            };
            if ((changed.TransmitPowerIndex.HasValue || changed.HopTableId.HasValue || changed.ChannelIndex.HasValue)
                && !(changed.TransmitPowerIndex.HasValue && changed.HopTableId.HasValue && changed.ChannelIndex.HasValue))
            {
                throw new CliUsageException("RF transmitter requires power-index, hop-table and channel together. Supply missing values explicitly; no defaults are guessed.");
            }
            return c with { Antennas = c.Antennas.Where(a => a.AntennaId != id).Append(changed).OrderBy(a => a.AntennaId).ToArray() };
        };
    }

    private static (Func<EventNotificationConfiguration, bool> Get, Func<EventNotificationConfiguration, bool, EventNotificationConfiguration> Set) GetEvent(string name) =>
        Events.TryGetValue(name, out var entry) ? entry : throw new CliUsageException("Unknown event. Available: " + string.Join(", ", Events.Keys));

    private static ushort PositiveId(string value) => ushort.TryParse(value, out ushort id) && id > 0
        ? id : throw new CliUsageException("Antenna ID must be a positive UInt16.");

    private static bool ParseOnOff(string value) => value.ToLowerInvariant() switch
    {
        "on" => true, "off" => false, _ => throw new CliUsageException("Expected on or off."),
    };
}
