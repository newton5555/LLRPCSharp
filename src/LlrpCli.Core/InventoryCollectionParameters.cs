using System.Globalization;
using LlrpCli.Commands;
using LlrpSdk;

namespace LlrpCli;

internal sealed record InventoryFilterSnapshot(
    int Index, ushort MemoryBank, ushort BitPointer, string MaskHex, ushort BitLength,
    string MatchAction, string NonMatchAction, InventoryStateAwareFilterSnapshot? StateAwareAction);
internal sealed record InventoryStateAwareFilterSnapshot(string Target, string Action);
internal sealed record InventorySingulationSnapshot(string Target, string SelectedFlag);
internal sealed record InventoryCollectionMetadata(
    bool? SupportsStateAwareSingulation, uint? MaxFilters,
    string[] FilterMatchActions, string[] FilterTargets, string[] FilterActions,
    ushort[] ReceiveSensitivityIndexes, ushort[] TransmitPowerIndexes, ushort[] HopTableIds,
    bool? HasUtcClockCapability);

/// <summary>Local ordered collection patches; validation and compilation belong to the SDK.</summary>
internal static class InventoryCollectionParameters
{
    public const string AntennaUsage = "set,ID,RX,TX,HOP,CHANNEL|remove,ID|clear (indexes: keep|none|N; ID 0=all)";
    public const string FilterUsage = "add,BANK,POINTER,HEX,BITS,MATCH,NONMATCH|set,INDEX,BANK,POINTER,HEX,BITS,MATCH,NONMATCH|remove,INDEX|move,FROM,TO|clear (aware form: replace MATCH,NONMATCH with aware,TARGET,ACTION; 1-based indexes)";

    public static InventoryFilterSnapshot[] CaptureFilters(InventorySettings settings) =>
        settings.Filters.Select((f, index) => new InventoryFilterSnapshot(index + 1, f.MemoryBank,
            f.BitPointer, Convert.ToHexString(f.Mask.Span), f.BitLength, f.MatchAction.ToString(),
            f.NonMatchAction.ToString(), f.StateAwareAction is { } a
                ? new InventoryStateAwareFilterSnapshot(a.Target.ToString(), a.Action.ToString()) : null)).ToArray();

    public static InventorySingulationSnapshot? CaptureSingulation(InventorySettings settings) =>
        settings.StateAwareSingulation is { } s ? new(s.Target.ToString(), s.SelectedFlag.ToString()) : null;

    public static InventoryCollectionMetadata CaptureMetadata(ReaderCapabilities? capabilities) =>
        new(capabilities?.CanDoTagInventoryStateAwareSingulation, capabilities?.ResourceLimits.MaxNumSelectFiltersPerQuery,
            Enum.GetNames<InventorySelectAction>(), Enum.GetNames<InventoryFilterTarget>(), Enum.GetNames<InventoryFilterAction>(),
            capabilities?.RxSensitivities.Select(r => r.Index).Distinct().Order().Take(256).ToArray() ?? [],
            capabilities?.TxPowers.Select(t => t.Index).Distinct().Order().Take(256).ToArray() ?? [],
            capabilities?.HopTables.Select(h => (ushort)h.HopTableId).Distinct().Order().ToArray() ?? [],
            capabilities?.HasUtcClockCapability);

    public static Func<InventorySettings, InventorySettings> ParseAntenna(string value)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length == 1 && parts[0].Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            return s => s with { AntennaConfigurations = [] };
        }
        if (parts.Length == 2 && parts[0].Equals("remove", StringComparison.OrdinalIgnoreCase))
        {
            ushort id = ParseU16(parts[1], "antenna ID");
            return s =>
            {
                if (!s.AntennaConfigurations.Any(a => a.AntennaId == id))
                {
                    throw new CliUsageException("Antenna RF configuration does not exist.");
                }
                return s with { AntennaConfigurations = s.AntennaConfigurations.Where(a => a.AntennaId != id).ToArray() };
            };
        }
        if (parts.Length != 6 || !parts[0].Equals("set", StringComparison.OrdinalIgnoreCase))
        {
            throw new CliUsageException("--antenna-rf " + AntennaUsage);
        }

        ushort antennaId = ParseU16(parts[1], "antenna ID");
        var rx = ParseIndex(parts[2]);
        var tx = ParseIndex(parts[3]);
        var hop = ParseIndex(parts[4]);
        var channel = ParseIndex(parts[5]);
        return s =>
        {
            var list = s.AntennaConfigurations.ToList();
            int index = list.FindIndex(a => a.AntennaId == antennaId);
            var previous = index >= 0 ? list[index] : new InventoryAntennaConfiguration { AntennaId = antennaId };
            var next = previous with
            {
                ReceiverSensitivityIndex = rx(previous.ReceiverSensitivityIndex),
                TransmitPowerIndex = tx(previous.TransmitPowerIndex),
                HopTableId = hop(previous.HopTableId),
                ChannelIndex = channel(previous.ChannelIndex),
            };
            if (index >= 0)
            {
                list[index] = next;
            }
            else
            {
                list.Add(next);
            }
            return s with { AntennaConfigurations = list.ToArray() };
        };
    }

    public static Func<InventorySettings, InventorySettings> ParseFilter(string value)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        string verb = parts[0].ToLowerInvariant();
        if (verb == "clear" && parts.Length == 1)
        {
            return s => s with { Filters = [] };
        }
        if (verb == "remove" && parts.Length == 2)
        {
            int index = ParseIndex1(parts[1]);
            return s => EditFilters(s, list =>
            {
                RequireIndex(list, index);
                list.RemoveAt(index);
            });
        }
        if (verb == "move" && parts.Length == 3)
        {
            int from = ParseIndex1(parts[1]), to = ParseIndex1(parts[2]);
            return s => EditFilters(s, list =>
            {
                RequireIndex(list, from);
                RequireIndex(list, to);
                var filter = list[from];
                list.RemoveAt(from);
                list.Insert(to, filter);
            });
        }
        bool replace = verb == "set";
        int offset = replace ? 2 : 1;
        if (verb is not ("add" or "set") || parts.Length < offset + 6 || parts.Length > offset + 7)
        {
            throw new CliUsageException("--filter " + FilterUsage);
        }
        int target = replace ? ParseIndex1(parts[1]) : -1;
        ushort bank = ParseU16(parts[offset], "filter memory bank");
        ushort pointer = ParseU16(parts[offset + 1], "filter bit pointer");
        byte[] mask;
        try { mask = Convert.FromHexString(parts[offset + 2]); }
        catch (FormatException) { throw new CliUsageException("Filter mask must contain complete hexadecimal bytes."); }
        ushort bits = ParseU16(parts[offset + 3], "filter bit length");
        var item = new InventorySelectFilter { MemoryBank = bank, BitPointer = pointer, Mask = mask, BitLength = bits };
        if (parts.Length == offset + 7 && parts[offset + 4].Equals("aware", StringComparison.OrdinalIgnoreCase))
        {
            item = item with
            {
                StateAwareAction = new InventoryStateAwareFilterAction
                {
                    Target = ParseEnum<InventoryFilterTarget>(parts[offset + 5]),
                    Action = ParseEnum<InventoryFilterAction>(parts[offset + 6]),
                },
            };
        }
        else if (parts.Length == offset + 6)
        {
            item = item with
            {
                MatchAction = ParseEnum<InventorySelectAction>(parts[offset + 4]),
                NonMatchAction = ParseEnum<InventorySelectAction>(parts[offset + 5]),
            };
        }
        else
        {
            throw new CliUsageException("--filter " + FilterUsage);
        }
        return s => EditFilters(s, list =>
        {
            if (replace)
            {
                RequireIndex(list, target);
                list[target] = item;
            }
            else
            {
                list.Add(item);
            }
        });
    }

    private static InventorySettings EditFilters(InventorySettings source, Action<List<InventorySelectFilter>> edit)
    {
        var list = source.Filters.ToList();
        edit(list);
        return source with { Filters = list.ToArray() };
    }

    private static void RequireIndex(List<InventorySelectFilter> list, int index)
    {
        if (index < 0 || index >= list.Count)
        {
            throw new CliUsageException("Filter index is outside the current 1-based list.");
        }
    }

    private static int ParseIndex1(string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 1)
        {
            throw new CliUsageException("Filter index must be a positive integer.");
        }
        return index - 1;
    }

    private static Func<ushort?, ushort?> ParseIndex(string value)
    {
        if (value.Equals("keep", StringComparison.OrdinalIgnoreCase))
        {
            return current => current;
        }
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return _ => null;
        }
        ushort index = ParseU16(value, "RF index");
        return _ => index;
    }

    private static ushort ParseU16(string value, string name) =>
        ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ushort number)
            ? number : throw new CliUsageException($"{name} must be a UInt16 value.");

    private static T ParseEnum<T>(string value) where T : struct, Enum
    {
        string name = Enum.GetNames<T>().FirstOrDefault(n => n.Equals(value, StringComparison.OrdinalIgnoreCase))
            ?? throw new CliUsageException($"Expected one of {string.Join('|', Enum.GetNames<T>())}.");
        return Enum.Parse<T>(name);
    }
}
