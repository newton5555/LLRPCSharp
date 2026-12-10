using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LlrpCli.Commands;
using LlrpNet.Protocol.Impinj.Enumerations.V1_0_1;
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Zebra;

namespace LlrpCli;

internal sealed record VendorConfigurationParameter(
    string Vendor, string Field, string Syntax, JsonElement Value, string[] Choices,
    bool Reported, bool Writable, bool? VerifiedSupport = null);

/// <summary>Typed adapters for the existing SDK vendor models, not raw protocol messages.</summary>
internal static class VendorConfigurationParameters
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
    public const string GetUsage = " | get impinj|zebra [field] | get impinj facts";
    public const string SetUsage = " | set impinj gpi-debounce PORT MS | link-monitor on|off THRESHOLD | report-buffer MODE | access-spec WORDS|keep RETRIES|keep ORDER|keep | advanced-gpo PORT MODE MS | set zebra radio-power on|off | transmit-delay N | autonomous on|off | persistence CONFIG TAGS EVENTS (on|off) | nxp-quiet on|off";

    public static bool IsVendor(string? name) => name is not null &&
        (name.Equals("impinj", StringComparison.OrdinalIgnoreCase) || name.Equals("zebra", StringComparison.OrdinalIgnoreCase));

    private static bool Active(LlrpReader reader, string vendor) => vendor switch
    {
        "impinj" => reader.Extensions.Get<ImpinjReaderExtension>() is not null,
        "zebra" => reader.Extensions.Get<ZebraReaderExtension>() is not null,
        _ => false,
    };

    private static void RequireActive(LlrpReader reader, string vendor)
    {
        if (!Active(reader, vendor))
        {
            throw new CliUsageException($"The {vendor} reader extension is not active.");
        }
    }

    public static VendorConfigurationParameter[] Capture(LlrpReader reader, ReaderConfiguration configuration)
    {
        var fields = new List<VendorConfigurationParameter>();
        void Add(string vendor, string field, string syntax, object? value, string[] choices, bool reported) =>
            fields.Add(new(vendor, field, syntax, JsonSerializer.SerializeToElement(value, JsonOptions), choices, reported, true));
        if (Active(reader, "impinj"))
        {
            var c = Read<ImpinjReaderConfiguration>(configuration, ImpinjReaderConfiguration.ExtensionKey) ?? new();
            Add("impinj", "gpi-debounce", "PORT MS", c.GpiDebounce, [], c.GpiDebounce.Count > 0);
            Add("impinj", "link-monitor", "on|off THRESHOLD", c.LinkMonitor, ["on", "off"], c.LinkMonitor is not null);
            Add("impinj", "report-buffer", "MODE", c.ReportBufferMode, Enum.GetNames<ImpinjReportBufferMode>(), c.ReportBufferMode.HasValue);
            Add("impinj", "access-spec", "WORDS|keep RETRIES|keep ORDER|keep", c.AccessSpec, ["keep", .. Enum.GetNames<ImpinjAccessSpecOrderingMode>()], c.AccessSpec is not null);
            Add("impinj", "advanced-gpo", "PORT MODE MS", c.AdvancedGpos, Enum.GetNames<ImpinjAdvancedGPOMode>(), c.AdvancedGpos.Count > 0);
        }
        if (Active(reader, "zebra"))
        {
            var c = Read<ZebraReaderConfiguration>(configuration, ZebraReaderConfiguration.ExtensionKey) ?? new();
            Add("zebra", "radio-power", "on|off", c.RadioPowerState, ["on", "off"], c.RadioPowerState.HasValue);
            Add("zebra", "transmit-delay", "0..255", c.RadioTransmitDelay, [], c.RadioTransmitDelay.HasValue);
            Add("zebra", "autonomous", "on|off", c.AutonomousModeState, ["on", "off"], c.AutonomousModeState.HasValue);
            Add("zebra", "persistence", "CONFIG TAGS EVENTS (on|off)",
                new { c.SaveConfiguration, c.SaveTagData, c.SaveTagEventData }, ["on", "off"],
                c.SaveConfiguration.HasValue && c.SaveTagData.HasValue && c.SaveTagEventData.HasValue);
            Add("zebra", "nxp-quiet", "on|off", c.EnableNxpSetAndResetQuietCommands, ["on", "off"], c.EnableNxpSetAndResetQuietCommands.HasValue);
        }
        return fields.ToArray();
    }

    public static Func<ReaderConfigurationSnapshot, object?> ParseGet(LlrpReader reader, string[] args)
    {
        string vendor = args[0].ToLowerInvariant();
        RequireActive(reader, vendor);
        if (args.Length == 1)
        {
            return snapshot => Capture(reader, snapshot.Configuration).Where(p => p.Vendor == vendor).ToArray();
        }
        if (args.Length == 2 && vendor == "impinj" && args[1].Equals("facts", StringComparison.OrdinalIgnoreCase))
        {
            return snapshot => snapshot.Status.Extensions.TryGetValue(ImpinjReaderFacts.ExtensionKey, out var facts)
                ? JsonSerializer.SerializeToElement(facts, JsonOptions) : null;
        }
        if (args.Length != 2 || !FieldNames(vendor).Contains(args[1], StringComparer.OrdinalIgnoreCase))
        {
            throw new CliUsageException("Unknown vendor configuration field.");
        }
        return snapshot => Capture(reader, snapshot.Configuration).Single(p =>
            p.Vendor == vendor && p.Field.Equals(args[1], StringComparison.OrdinalIgnoreCase));
    }

    private static string[] FieldNames(string vendor) => vendor == "impinj"
        ? ["gpi-debounce", "link-monitor", "report-buffer", "access-spec", "advanced-gpo"]
        : ["radio-power", "transmit-delay", "autonomous", "persistence", "nxp-quiet"];

    public static Func<ReaderConfiguration, ReaderConfiguration> ParseSet(LlrpReader reader, string[] args)
    {
        string vendor = args[0].ToLowerInvariant();
        RequireActive(reader, vendor);
        if (args.Length < 3)
        {
            throw new CliUsageException("Supply the vendor field and its value.");
        }
        string field = args[1].ToLowerInvariant();
        string[] values = args[2..];
        if (vendor == "impinj")
        {
            Func<ImpinjReaderConfiguration, ImpinjReaderConfiguration> patch = (field, values.Length) switch
            {
                ("gpi-debounce", 2) => Debounce(PositivePort(values[0]), U32(values[1])),
                ("link-monitor", 2) => Link(OnOff(values[0]), U16(values[1])),
                ("report-buffer", 1) => Buffer(Named<ImpinjReportBufferMode>(values[0])),
                ("access-spec", 3) => Access(values),
                ("advanced-gpo", 3) => AdvancedGpo(PositivePort(values[0]), Named<ImpinjAdvancedGPOMode>(values[1]), U32(values[2])),
                _ => throw new CliUsageException("Unknown Impinj configuration field or argument count. " + SetUsage),
            };
            return source => Update(source, ImpinjReaderConfiguration.ExtensionKey, new ImpinjReaderConfiguration(), patch);
        }
        Func<ZebraReaderConfiguration, ZebraReaderConfiguration> zebraPatch = (field, values.Length) switch
        {
            ("radio-power", 1) => ZebraToggle(values[0], (c, v) => c with { RadioPowerState = v }),
            ("transmit-delay", 1) => ZebraDelay(values[0]),
            ("autonomous", 1) => ZebraToggle(values[0], (c, v) => c with { AutonomousModeState = v }),
            ("persistence", 3) => Persistence(OnOff(values[0]), OnOff(values[1]), OnOff(values[2])),
            ("nxp-quiet", 1) => ZebraToggle(values[0], (c, v) => c with { EnableNxpSetAndResetQuietCommands = v }),
            _ => throw new CliUsageException("Unknown Zebra configuration field or argument count. " + SetUsage),
        };
        return source => Update(source, ZebraReaderConfiguration.ExtensionKey, new ZebraReaderConfiguration(), zebraPatch);
    }

    private static Func<ImpinjReaderConfiguration, ImpinjReaderConfiguration> Debounce(ushort port, uint ms) =>
        c => c with { GpiDebounce = c.GpiDebounce.Where(p => p.GpiPortNumber != port)
            .Append(new ImpinjGpiDebounceSetting(port, ms)).OrderBy(p => p.GpiPortNumber).ToArray() };
    private static Func<ImpinjReaderConfiguration, ImpinjReaderConfiguration> Link(bool enabled, ushort threshold) =>
        c => c with { LinkMonitor = new(enabled, threshold) };
    private static Func<ImpinjReaderConfiguration, ImpinjReaderConfiguration> Buffer(ImpinjReportBufferMode mode) =>
        c => c with { ReportBufferMode = mode };
    private static Func<ImpinjReaderConfiguration, ImpinjReaderConfiguration> AdvancedGpo(ushort port, ImpinjAdvancedGPOMode mode, uint ms) =>
        c => c with { AdvancedGpos = c.AdvancedGpos.Where(p => p.GpoPortNumber != port)
            .Append(new ImpinjAdvancedGpoSetting(port, mode, ms)).OrderBy(p => p.GpoPortNumber).ToArray() };

    private static Func<ImpinjReaderConfiguration, ImpinjReaderConfiguration> Access(string[] values)
    {
        bool Keep(string s) => s.Equals("keep", StringComparison.OrdinalIgnoreCase);
        ushort? words = Keep(values[0]) ? null : U16(values[0]);
        ushort? retries = Keep(values[1]) ? null : U16(values[1]);
        ImpinjAccessSpecOrderingMode? ordering = Keep(values[2]) ? null : Named<ImpinjAccessSpecOrderingMode>(values[2]);
        if (words is null && retries is null && ordering is null)
        {
            throw new CliUsageException("Supply at least one AccessSpec setting.");
        }
        return c => c with { AccessSpec = new(words ?? c.AccessSpec?.BlockWriteWordCount,
            retries ?? c.AccessSpec?.OpSpecRetryCount, ordering ?? c.AccessSpec?.OrderingMode) };
    }

    private static Func<ZebraReaderConfiguration, ZebraReaderConfiguration> ZebraToggle(string text, Func<ZebraReaderConfiguration, bool, ZebraReaderConfiguration> set)
    {
        bool value = OnOff(text);
        return c => set(c, value);
    }
    private static Func<ZebraReaderConfiguration, ZebraReaderConfiguration> ZebraDelay(string text)
    {
        if (!byte.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out byte value))
        {
            throw new CliUsageException("Transmit delay must be an unsigned 8-bit integer.");
        }
        return c => c with { RadioTransmitDelay = value };
    }
    // SDK compiles the three persistence flags into one parameter. Require all three,
    // so no unreported sibling is silently filled in by SDK defaults.
    private static Func<ZebraReaderConfiguration, ZebraReaderConfiguration> Persistence(bool config, bool tags, bool events) =>
        c => c with { SaveConfiguration = config, SaveTagData = tags, SaveTagEventData = events };

    private static T? Read<T>(ReaderConfiguration source, string key) where T : class =>
        !source.Extensions.TryGetValue(key, out var raw) || raw is null ? null :
            raw as T ?? throw new CliUsageException($"Invalid typed configuration extension: {key}.");

    private static ReaderConfiguration Update<T>(ReaderConfiguration source, string key, T fallback, Func<T,T> patch) where T : class
    {
        var extensions = new Dictionary<string, object?>(source.Extensions, StringComparer.Ordinal)
        {
            [key] = patch(Read<T>(source, key) ?? fallback),
        };
        return source with { Extensions = new System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>(extensions) };
    }
    private static T Named<T>(string text) where T : struct, Enum =>
        Enum.GetNames<T>().FirstOrDefault(n => n.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } name
            ? Enum.Parse<T>(name) : throw new CliUsageException("Expected one of " + string.Join('|', Enum.GetNames<T>()));
    private static bool OnOff(string text) => text.ToLowerInvariant() switch
    {
        "on" => true, "off" => false, _ => throw new CliUsageException("Expected on or off."),
    };
    private static ushort U16(string text) => ushort.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ushort value)
        ? value : throw new CliUsageException("Expected an unsigned 16-bit integer.");
    private static uint U32(string text) => uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out uint value)
        ? value : throw new CliUsageException("Expected an unsigned 32-bit integer.");
    private static ushort PositivePort(string text) => U16(text) is var value && value > 0
        ? value : throw new CliUsageException("Port must be positive.");
}
