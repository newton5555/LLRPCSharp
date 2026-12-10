using LlrpSdk;

namespace LlrpCli.Commands;

internal static class InventoryPatch
{
    public const string Usage = "inventory set [--antennas all|1,2] [--session 0..3] [--population N] [--mode N] [--tari N] [--report-every N] [--priority 0..7]";

    public static Func<InventorySettings, InventorySettings> Parse(string[] args)
    {
        if (args.Length == 0) { throw new CliUsageException(Usage); }
        var updates = new List<Func<InventorySettings, InventorySettings>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i += 2)
        {
            string name = args[i].ToLowerInvariant();
            if (i + 1 >= args.Length || !seen.Add(name))
            {
                throw new CliUsageException("Missing or duplicate inventory option. " + Usage);
            }
            string value = args[i + 1];
            if (name == "--antennas")
            {
                var ids = SettingsEditor.ParseAntennaIds(value);
                updates.Add(s => s with
                {
                    AntennaIds = ids,
                    AntennaConfigurations = ids.Contains((ushort)0) ? s.AntennaConfigurations
                        : s.AntennaConfigurations.Where(a => a.AntennaId == 0 || ids.Contains(a.AntennaId)).ToArray(),
                });
                continue;
            }
            if (!ushort.TryParse(value, out ushort n)) { throw new CliUsageException(Usage); }
            updates.Add(name switch
            {
                "--session" when n <= 3 => s => s with { Session = (byte)n },
                "--population" when n > 0 => s => s with { TagPopulationEstimate = n },
                "--mode" => s => s with { ModeIndex = n },
                "--tari" => s => s with { Tari = n },
                "--report-every" => s => s with { ReportEveryNTags = n },
                "--priority" when n <= 7 => s => s with { Priority = (byte)n },
                _ => throw new CliUsageException(Usage),
            });
        }
        return source => updates.Aggregate(source, (current, update) => update(current));
    }
}
