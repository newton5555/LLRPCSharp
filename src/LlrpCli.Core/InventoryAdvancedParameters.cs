using System.Globalization;
using LlrpSdk;
using LlrpSdk.Extensions;
using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Zebra;
using LlrpCli.Commands;

namespace LlrpCli;

internal sealed record InventoryParameterSnapshot(
    string Option, string Kind, string Value, IReadOnlyList<string> Choices, string? Unit, bool Applicable,
    string? Vendor = null, bool? VerifiedSupport = null, string? SupportReason = null);

/// <summary>One definition for each advanced interactive option, its parser and editor metadata.
/// The SDK remains responsible for semantic validation. Credentials are deliberately excluded.</summary>
internal static partial class InventoryAdvancedParameters
{
    private sealed record Definition(
        string Option, string Kind, string[] Choices, string? Unit,
        Func<InventorySettings, string> Read,
        Func<string, Func<InventorySettings, InventorySettings>> Parse,
        Func<InventorySettings, bool>? Applies = null,
        string? Vendor = null, Func<ImpinjInventoryCapabilities, bool>? Verified = null, string? Syntax = null);

    private static readonly Definition[] Definitions =
    [
        Toggle("--state-aware", s => s.StateAwareSingulation is not null,
            (s, v) => s with { StateAwareSingulation = v ? s.StateAwareSingulation ?? new() : null }),
        Choice("--inventory-target", Enum.GetNames<InventoryTarget>(),
            s => (s.StateAwareSingulation?.Target ?? InventoryTarget.StateA).ToString(),
            (s, v) => s with { StateAwareSingulation = s.StateAwareSingulation! with { Target = Enum.Parse<InventoryTarget>(v) } },
            s => s.StateAwareSingulation is not null),
        Choice("--selected-flag", Enum.GetNames<InventorySelectedFlag>(),
            s => (s.StateAwareSingulation?.SelectedFlag ?? InventorySelectedFlag.Set).ToString(),
            (s, v) => s with { StateAwareSingulation = s.StateAwareSingulation! with { SelectedFlag = Enum.Parse<InventorySelectedFlag>(v) } },
            s => s.StateAwareSingulation is not null),
        new("--antenna-rf", "collection", [], null,
            s => s.AntennaConfigurations.Count.ToString(CultureInfo.InvariantCulture), InventoryCollectionParameters.ParseAntenna),
        new("--filter", "collection", [], null,
            s => s.Filters.Count.ToString(CultureInfo.InvariantCulture), InventoryCollectionParameters.ParseFilter),
        Choice("--start-trigger", ["none", "immediate", "periodic", "gpi"],
            s => s.StartTrigger.Type.ToString().ToLowerInvariant(),
            (s, v) =>
            {
                var type = Enum.Parse<InventoryStartTriggerType>(v, ignoreCase: true);
                return s with { StartTrigger = s.StartTrigger.Type == type ? s.StartTrigger : new() { Type = type } };
            }),
        Choice("--stop-trigger", ["none", "duration", "gpi"],
            s => s.StopTrigger.Type == InventoryStopTriggerType.GpiWithTimeout ? "gpi" : s.StopTrigger.Type.ToString().ToLowerInvariant(),
            (s, v) =>
            {
                var type = v == "gpi" ? InventoryStopTriggerType.GpiWithTimeout : Enum.Parse<InventoryStopTriggerType>(v, ignoreCase: true);
                return s with { StopTrigger = s.StopTrigger.Type == type ? s.StopTrigger : new() { Type = type } };
            }),
        Toggle("--attached-data", s => s.AttachedData.Enabled,
            (s, v) => s with { AttachedData = s.AttachedData with { Enabled = v } }),
        Choice("--report-trigger", ["none", "aispec", "rospec"],
            s => s.Report.Trigger switch
            {
                InventoryReportTrigger.UponNTagsOrEndOfAiSpec => "aispec",
                InventoryReportTrigger.UponNTagsOrEndOfRoSpec => "rospec",
                _ => "none",
            },
            (s, v) => s with { Report = s.Report with { Trigger = v switch
            {
                "aispec" => InventoryReportTrigger.UponNTagsOrEndOfAiSpec,
                "rospec" => InventoryReportTrigger.UponNTagsOrEndOfRoSpec,
                _ => InventoryReportTrigger.None,
            } } }),
        Toggle("--report-rospec-id", s => s.Report.IncludeRoSpecId,
            (s, v) => s with { Report = s.Report with { IncludeRoSpecId = v } }),
        Toggle("--report-spec-index", s => s.Report.IncludeSpecIndex,
            (s, v) => s with { Report = s.Report with { IncludeSpecIndex = v } }),
        Toggle("--report-inventory-parameter-spec-id", s => s.Report.IncludeInventoryParameterSpecId,
            (s, v) => s with { Report = s.Report with { IncludeInventoryParameterSpecId = v } }),
        Toggle("--report-antenna-id", s => s.Report.IncludeAntennaId,
            (s, v) => s with { Report = s.Report with { IncludeAntennaId = v } }),
        Toggle("--report-channel-index", s => s.Report.IncludeChannelIndex,
            (s, v) => s with { Report = s.Report with { IncludeChannelIndex = v } }),
        Toggle("--report-peak-rssi", s => s.Report.IncludePeakRssi,
            (s, v) => s with { Report = s.Report with { IncludePeakRssi = v } }),
        Toggle("--report-first-seen", s => s.Report.IncludeFirstSeenTimestamp,
            (s, v) => s with { Report = s.Report with { IncludeFirstSeenTimestamp = v } }),
        Toggle("--report-last-seen", s => s.Report.IncludeLastSeenTimestamp,
            (s, v) => s with { Report = s.Report with { IncludeLastSeenTimestamp = v } }),
        Toggle("--report-seen-count", s => s.Report.IncludeTagSeenCount,
            (s, v) => s with { Report = s.Report with { IncludeTagSeenCount = v } }),
        Toggle("--report-accessspec-id", s => s.Report.IncludeAccessSpecId,
            (s, v) => s with { Report = s.Report with { IncludeAccessSpecId = v } }),
        Toggle("--report-crc", s => s.Report.IncludeCrc,
            (s, v) => s with { Report = s.Report with { IncludeCrc = v } }),
        Toggle("--report-pc-bits", s => s.Report.IncludePcBits,
            (s, v) => s with { Report = s.Report with { IncludePcBits = v } }),
        Number("--start-offset-ms", "uint32", "ms", uint.MaxValue, s => s.StartTrigger.OffsetMilliseconds,
            (s, v) => s with { StartTrigger = s.StartTrigger with { OffsetMilliseconds = v } }, IsPeriodic),
        Number("--start-period-ms", "uint32", "ms", uint.MaxValue, s => s.StartTrigger.PeriodMilliseconds,
            (s, v) => s with { StartTrigger = s.StartTrigger with { PeriodMilliseconds = v } }, IsPeriodic),
        new("--start-at-utc", "datetime", [], "UTC",
            s => s.StartTrigger.StartAtUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? "none",
            ParseUtcStart, IsPeriodic),
        Number("--start-gpi-port", "uint16", null, ushort.MaxValue, s => s.StartTrigger.GpiPortNumber,
            (s, v) => s with { StartTrigger = s.StartTrigger with { GpiPortNumber = (ushort)v } }, IsStartGpi),
        Toggle("--start-gpi-state", s => s.StartTrigger.GpiState,
            (s, v) => s with { StartTrigger = s.StartTrigger with { GpiState = v } }, IsStartGpi),
        Number("--start-timeout-ms", "uint32", "ms", uint.MaxValue, s => s.StartTrigger.TimeoutMilliseconds,
            (s, v) => s with { StartTrigger = s.StartTrigger with { TimeoutMilliseconds = v } }, IsStartGpi),
        Number("--stop-duration-ms", "uint32", "ms", uint.MaxValue, s => s.StopTrigger.DurationMilliseconds,
            (s, v) => s with { StopTrigger = s.StopTrigger with { DurationMilliseconds = v } },
            s => s.StopTrigger.Type == InventoryStopTriggerType.Duration),
        Number("--stop-gpi-port", "uint16", null, ushort.MaxValue, s => s.StopTrigger.GpiPortNumber,
            (s, v) => s with { StopTrigger = s.StopTrigger with { GpiPortNumber = (ushort)v } }, IsStopGpi),
        Toggle("--stop-gpi-state", s => s.StopTrigger.GpiState,
            (s, v) => s with { StopTrigger = s.StopTrigger with { GpiState = v } }, IsStopGpi),
        Number("--stop-timeout-ms", "uint32", "ms", uint.MaxValue, s => s.StopTrigger.TimeoutMilliseconds,
            (s, v) => s with { StopTrigger = s.StopTrigger with { TimeoutMilliseconds = v } }, IsStopGpi),
        Number("--attached-bank", "uint16", null, ushort.MaxValue, s => s.AttachedData.MemoryBank,
            (s, v) => s with { AttachedData = s.AttachedData with { MemoryBank = (ushort)v } }, IsAttached),
        Number("--attached-word-pointer", "uint16", "words", ushort.MaxValue, s => s.AttachedData.WordPointer,
            (s, v) => s with { AttachedData = s.AttachedData with { WordPointer = (ushort)v } }, IsAttached),
        Number("--attached-word-count", "uint16", "words", ushort.MaxValue, s => s.AttachedData.WordCount,
            (s, v) => s with { AttachedData = s.AttachedData with { WordCount = (ushort)v } }, IsAttached),
        ImpinjReport("--impinj-serialized-tid", r => r.IncludeSerializedTid, (r, v) => r with { IncludeSerializedTid = v }, c => c.SupportsSerializedTid),
        ImpinjReport("--impinj-rf-phase", r => r.IncludeRfPhaseAngle, (r, v) => r with { IncludeRfPhaseAngle = v }, c => c.SupportsRfPhaseAngle),
        ImpinjReport("--impinj-peak-rssi", r => r.IncludePeakRssi, (r, v) => r with { IncludePeakRssi = v }, c => c.SupportsPeakRssi),
        ImpinjReport("--impinj-gps", r => r.IncludeGpsCoordinates, (r, v) => r with { IncludeGpsCoordinates = v }, c => c.SupportsGpsCoordinates),
        ImpinjReport("--impinj-rf-doppler", r => r.IncludeRfDopplerFrequency, (r, v) => r with { IncludeRfDopplerFrequency = v }, c => c.SupportsRfDopplerFrequency),
        ImpinjReport("--impinj-tx-power", r => r.IncludeTxPower, (r, v) => r with { IncludeTxPower = v }, c => c.SupportsTxPower),
        ImpinjReport("--impinj-xpc-words", r => r.IncludeXpcWords, (r, v) => r with { IncludeXpcWords = v }, c => c.SupportsXpcWords),
        ImpinjReport("--impinj-cr-handle", r => r.IncludeCrHandle, (r, v) => r with { IncludeCrHandle = v }, c => c.SupportsCrHandle),
        ImpinjReport("--impinj-id", r => r.IncludeId, (r, v) => r with { IncludeId = v }, c => c.SupportsId),
        ImpinjReport("--impinj-enhanced-integra", r => r.IncludeEnhancedIntegra, (r, v) => r with { IncludeEnhancedIntegra = v }, c => c.SupportsEnhancedIntegra),
        ImpinjReport("--impinj-endpoint-ic-verification", r => r.IncludeEndpointIcVerification, (r, v) => r with { IncludeEndpointIcVerification = v }, c => c.SupportsEndpointIcVerification),
        ZebraReport("--zebra-zone-id", r => r.IncludeZoneId, (r, v) => r with { IncludeZoneId = v }),
        ZebraReport("--zebra-zone-name", r => r.IncludeZoneName, (r, v) => r with { IncludeZoneName = v }),
        ZebraReport("--zebra-antenna-physical-port", r => r.IncludeAntennaPhysicalPortConfig, (r, v) => r with { IncludeAntennaPhysicalPortConfig = v }),
        ZebraReport("--zebra-phase", r => r.IncludePhase, (r, v) => r with { IncludePhase = v }),
        ZebraReport("--zebra-gps", r => r.IncludeGps, (r, v) => r with { IncludeGps = v }),
        ZebraReport("--zebra-mlt-report", r => r.IncludeMltReport, (r, v) => r with { IncludeMltReport = v }),
        Choice("--impinj-population-estimation", ["default", "off", "on"],
            s => ReadExtension(s, ImpinjInventoryControlOptions.ExtensionKey, new ImpinjInventoryControlOptions()).EnableTagPopulationEstimation
                switch { true => "on", false => "off", null => "default" },
            (s, v) => UpdateExtension(s, ImpinjInventoryControlOptions.ExtensionKey, new ImpinjInventoryControlOptions(),
                r => r with { EnableTagPopulationEstimation = v == "default" ? null : v == "on" }))
            with { Vendor = "impinj", Verified = c => c.SupportsTagPopulationEstimation },
        ..ImpinjControlDefinitions(),
    ];

    public static string Usage { get; } = InventoryPatch.Usage + " " + string.Join(" ",
        Definitions.Select(d => $"[{d.Option} {(d.Option switch
        {
            "--antenna-rf" => InventoryCollectionParameters.AntennaUsage,
            "--filter" => InventoryCollectionParameters.FilterUsage,
            "--start-at-utc" => "ISO-8601-with-offset|none",
            _ => d.Syntax ?? (d.Choices.Length > 0 ? string.Join('|', d.Choices) : "N"),
        })}]"));

    public static InventoryParameterSnapshot[] Capture(InventorySettings settings, LlrpReader? reader = null)
    {
        ImpinjInventoryCapabilities? capabilities = reader?.Identity is { } identity && IsActive(reader, "impinj")
            ? ImpinjInventoryCapabilityCatalog.Get(new ReaderExtensionMatchContext(
                identity.ManufacturerId, identity.ModelId, identity.FirmwareVersion, reader.NegotiatedVersion))
            : null;
        return Definitions.Where(d => IsActive(reader, d.Vendor)).Select(d =>
        {
            bool? verified = capabilities is not null && d.Verified is not null ? d.Verified(capabilities) : null;
            return new InventoryParameterSnapshot(d.Option, d.Kind, d.Read(settings), d.Choices, d.Unit,
                d.Applies?.Invoke(settings) ?? true, d.Vendor, verified, verified is null ? null : capabilities?.Reason);
        }).ToArray();
    }

    public static Func<InventorySettings, InventorySettings> Parse(string[] args, LlrpReader? reader = null)
    {
        if (args.Length == 0 || args.Length % 2 != 0)
        {
            throw new CliUsageException(Usage);
        }

        var standard = new List<string>();
        var advanced = new Dictionary<string, Func<InventorySettings, InventorySettings>>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i += 2)
        {
            var option = args[i];
            if (!seen.Add(option))
            {
                throw new CliUsageException("Duplicate inventory option. " + Usage);
            }

            var definition = Definitions.FirstOrDefault(d => d.Option.Equals(option, StringComparison.OrdinalIgnoreCase));
            if (definition is null)
            {
                standard.Add(option);
                standard.Add(args[i + 1]);
            }
            else
            {
                if (!IsActive(reader, definition.Vendor))
                {
                    throw new CliUsageException($"{definition.Option} requires the {definition.Vendor} reader extension, which is inactive.");
                }
                advanced.Add(definition.Option, definition.Parse(args[i + 1]));
            }
        }

        var basicPatch = standard.Count == 0 ? (Func<InventorySettings, InventorySettings>)(s => s) : InventoryPatch.Parse(standard.ToArray());
        return source =>
        {
            var next = basicPatch(source);
            // Apply discriminator fields first, independent of argument order.
            foreach (var definition in Definitions)
            {
                if (!advanced.TryGetValue(definition.Option, out var patch))
                {
                    continue;
                }
                if (definition.Applies?.Invoke(next) == false)
                {
                    throw new CliUsageException($"{definition.Option} is not applicable to the selected inventory settings.");
                }
                next = patch(next);
            }
            return next;
        };
    }

    private static bool IsActive(LlrpReader? reader, string? vendor) => vendor switch
    {
        null => true,
        "impinj" => reader?.Extensions.Get<ImpinjReaderExtension>() is not null,
        "zebra" => reader?.Extensions.Get<ZebraReaderExtension>() is not null,
        _ => false,
    };

    private static T ReadExtension<T>(InventorySettings settings, string key, T fallback) where T : class
    {
        if (!settings.Extensions.TryGetValue(key, out object? value) || value is null)
        {
            return fallback;
        }
        return value as T ?? throw new CliUsageException($"Inventory extension {key} does not have its expected typed value.");
    }

    private static InventorySettings UpdateExtension<T>(InventorySettings settings, string key, T fallback,
        Func<T, T> update) where T : class
    {
        var values = new Dictionary<string, object?>(settings.Extensions, StringComparer.Ordinal);
        values[key] = update(ReadExtension(settings, key, fallback));
        return settings with { Extensions = new System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>(values) };
    }

    private static Definition ImpinjReport(string option, Func<ImpinjInventoryReportOptions, bool> read,
        Func<ImpinjInventoryReportOptions, bool, ImpinjInventoryReportOptions> update,
        Func<ImpinjInventoryCapabilities, bool> verified) =>
        Toggle(option, s => read(ReadExtension(s, ImpinjInventoryReportOptions.ExtensionKey, new ImpinjInventoryReportOptions())),
            (s, v) => UpdateExtension(s, ImpinjInventoryReportOptions.ExtensionKey, new ImpinjInventoryReportOptions(),
                r => update(r, v))) with { Vendor = "impinj", Verified = c => c.SupportsTagReportContentSelector && verified(c) };

    private static Definition ZebraReport(string option, Func<ZebraInventoryReportOptions, bool> read,
        Func<ZebraInventoryReportOptions, bool, ZebraInventoryReportOptions> update) =>
        Toggle(option, s => read(ReadExtension(s, ZebraInventoryReportOptions.ExtensionKey, new ZebraInventoryReportOptions())),
            (s, v) => UpdateExtension(s, ZebraInventoryReportOptions.ExtensionKey, new ZebraInventoryReportOptions(),
                r => update(r, v))) with { Vendor = "zebra" };

    private static Func<InventorySettings, InventorySettings> ParseUtcStart(string value)
    {
        DateTimeOffset? utc = null;
        if (!value.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            string normalized = value.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ? value[..^1] + "+00:00" : value;
            if (!DateTimeOffset.TryParseExact(normalized, ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
            {
                throw new CliUsageException("--start-at-utc requires ISO-8601 seconds and an explicit UTC offset or Z, or none.");
            }
            utc = timestamp.ToUniversalTime();
            if (utc.Value.Ticks % TimeSpan.TicksPerMicrosecond != 0)
            {
                throw new CliUsageException("--start-at-utc must use at most microsecond precision.");
            }
        }
        return s => s with { StartTrigger = s.StartTrigger with { StartAtUtc = utc } };
    }

    private static bool IsPeriodic(InventorySettings s) => s.StartTrigger.Type == InventoryStartTriggerType.Periodic;
    private static bool IsStartGpi(InventorySettings s) => s.StartTrigger.Type == InventoryStartTriggerType.Gpi;
    private static bool IsStopGpi(InventorySettings s) => s.StopTrigger.Type == InventoryStopTriggerType.GpiWithTimeout;
    private static bool IsAttached(InventorySettings s) => s.AttachedData.Enabled;

    private static Definition Choice(string option, string[] choices, Func<InventorySettings, string> read,
        Func<InventorySettings, string, InventorySettings> set, Func<InventorySettings, bool>? applies = null) =>
        new(option, "choice", choices, null, read, value =>
        {
            var choice = choices.FirstOrDefault(c => c.Equals(value, StringComparison.OrdinalIgnoreCase))
                ?? throw new CliUsageException($"{option} must be {string.Join('|', choices)}.");
            return s => set(s, choice);
        }, applies);

    private static Definition Toggle(string option, Func<InventorySettings, bool> read,
        Func<InventorySettings, bool, InventorySettings> set, Func<InventorySettings, bool>? applies = null) =>
        Choice(option, ["off", "on"], s => read(s) ? "on" : "off", (s, v) => set(s, v == "on"), applies)
            with { Kind = "boolean" };

    private static Definition Number(string option, string kind, string? unit, uint maximum,
        Func<InventorySettings, uint> read, Func<InventorySettings, uint, InventorySettings> set,
        Func<InventorySettings, bool>? applies = null) =>
        new(option, kind, [], unit, s => read(s).ToString(CultureInfo.InvariantCulture), value =>
        {
            if (!uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out uint number) || number > maximum)
            {
                throw new CliUsageException($"{option} must be an unsigned integer no greater than {maximum}.");
            }
            return s => set(s, number);
        }, applies);
}
