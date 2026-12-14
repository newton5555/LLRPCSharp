using System.Globalization;
using LlrpCli.Commands;
using LlrpNet.Protocol.Impinj.Enumerations.V1_0_1;
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;

namespace LlrpCli;

// The generated enum types below are part of the existing public typed Impinj settings contract.
// No raw protocol messages or parameter compilation is performed in the CLI.
internal static partial class InventoryAdvancedParameters
{
    private static Definition[] ImpinjControlDefinitions() =>
    [
        ControlEnum<ImpinjInventorySearchType>("--impinj-search-mode", c => c.InventorySearchMode,
            (c, v) => c with { InventorySearchMode = v }),
        ControlEnum<ImpinjTagFilterVerificationMode>("--impinj-filter-verification", c => c.TagFilterVerificationMode,
            (c, v) => c with { TagFilterVerificationMode = v }, c => c.SupportsTagFilterVerification),
        ControlEnum<ImpinjEndpointICVerificationMode>("--impinj-endpoint-verification-mode", c => c.EndpointIcVerificationMode,
            (c, v) => c with { EndpointIcVerificationMode = v }, c => c.SupportsEndpointIcVerification),
        ControlEnum<ImpinjRampUpPowerBoostMode>("--impinj-ramp-up-power-boost", c => c.RampUpPowerBoostMode,
            (c, v) => c with { RampUpPowerBoostMode = v }, c => c.SupportsRampUpPowerBoost),
        ControlValue<ImpinjFixedFrequencySettings>("--impinj-fixed-frequency", "default|MODE[,CHANNEL...]",
            c => c.FixedFrequency, (c, v) => c with { FixedFrequency = v },
            v => new(ParseNamed<ImpinjFixedFrequencyMode>(v[0]), v.Skip(1).Select(U16).ToArray()),
            v => Join(v.Mode, v.ChannelList)),
        ControlValue<ImpinjReducedPowerFrequencySettings>("--impinj-reduced-power-frequency", "default|MODE[,CHANNEL...]",
            c => c.ReducedPowerFrequency, (c, v) => c with { ReducedPowerFrequency = v },
            v => new(ParseNamed<ImpinjReducedPowerMode>(v[0]), v.Skip(1).Select(U16).ToArray()),
            v => Join(v.Mode, v.ChannelList)),
        ControlValue<ImpinjLowDutyCycleSettings>("--impinj-low-duty-cycle", "default|MODE,EMPTY_MS,PING_MS",
            c => c.LowDutyCycle, (c, v) => c with { LowDutyCycle = v },
            v => { RequireCount(v, 3); return new(ParseNamed<ImpinjLowDutyCycleMode>(v[0]), U16(v[1]), U16(v[2])); },
            v => $"{v.Mode},{v.EmptyFieldTimeoutMilliseconds},{v.FieldPingIntervalMilliseconds}"),
        ControlValue<ImpinjTruncatedReplyOptions>("--impinj-truncated-reply", "default|GEN2V2_ONLY,EPC_WORDS,BIT_POINTER[,HEX]",
            c => c.TruncatedReply, (c, v) => c with { TruncatedReply = v },
            v =>
            {
                if (v.Length is not (3 or 4)) { throw new CliUsageException("Expected 3 or 4 truncated reply fields."); }
                if (!byte.TryParse(v[1], NumberStyles.None, CultureInfo.InvariantCulture, out byte words))
                {
                    throw new CliUsageException("EPC word count must be a UInt8.");
                }
                return new(ParseOnOff(v[0]), words, U16(v[2]), v.Length == 4 ? v[3] : "");
            },
            v => $"{OnOff(v.Gen2v2TagsOnly)},{v.EpcLengthWords},{v.BitPointer},{v.TagMaskHex}", c => c.SupportsTruncatedReply),
        ControlValue<ImpinjGen2XInventoryOptions>("--impinj-gen2x-inventory", "default|CR,ID,PROTECTION",
            c => c.Gen2XInventory, (c, v) => c with { Gen2XInventory = v },
            v => { RequireCount(v, 3); return new(ParseNamed<ImpinjGen2XCR>(v[0]), ParseNamed<ImpinjGen2XID>(v[1]), ParseNamed<ImpinjGen2XProtection>(v[2])); },
            v => $"{v.Cr},{v.Id},{v.Protection}", c => c.SupportsGen2X),
        ControlValue<ImpinjGen2XTagSelectionOptions>("--impinj-gen2x-selection", "default|APP_ID_HEX,EPC_BITS|none,TBIT",
            c => c.Gen2XTagSelection, (c, v) => c with { Gen2XTagSelection = v },
            v => { RequireCount(v, 3); return new(v[0], v[1].Equals("none", StringComparison.OrdinalIgnoreCase) ? null : U16(v[1]), ParseOnOff(v[2])); },
            v => $"{v.ApplicationIdHex},{v.EpcLengthInBits?.ToString(CultureInfo.InvariantCulture) ?? "none"},{OnOff(v.TBit)}", c => c.SupportsGen2X),
        ImpinjReport("--impinj-optimized-read", r => r.IncludeOptimizedRead,
            (r, v) => r with { IncludeOptimizedRead = v }, c => c.SupportsOptimizedRead),
        new("--impinj-optimized-reads", "collection", [], null,
            s => string.Join(';', ReadReport(s).OptimizedReads.Select(r =>
                $"{r.OpSpecId},{r.MemoryBank},{r.WordPointer},{r.WordCount}")),
            ParseOptimizedReads, Vendor: "impinj", Verified: c => c.SupportsOptimizedRead,
            Syntax: "set,ID,BANK,POINTER,COUNT|remove,ID|clear (existing credentials retained; new reads use zero)"),
    ];

    private static ImpinjInventoryControlOptions ReadControl(InventorySettings s) =>
        ReadExtension(s, ImpinjInventoryControlOptions.ExtensionKey, new ImpinjInventoryControlOptions());

    private static ImpinjInventoryReportOptions ReadReport(InventorySettings s) =>
        ReadExtension(s, ImpinjInventoryReportOptions.ExtensionKey, new ImpinjInventoryReportOptions());

    private static InventorySettings UpdateControl(InventorySettings s, Func<ImpinjInventoryControlOptions, ImpinjInventoryControlOptions> update) =>
        UpdateExtension(s, ImpinjInventoryControlOptions.ExtensionKey, new ImpinjInventoryControlOptions(), update);

    private static Definition ControlEnum<T>(string option,
        Func<ImpinjInventoryControlOptions, T?> get,
        Func<ImpinjInventoryControlOptions, T?, ImpinjInventoryControlOptions> set,
        Func<ImpinjInventoryCapabilities, bool>? verified = null) where T : struct, Enum =>
        Choice(option, ["default", .. Enum.GetNames<T>()], s => get(ReadControl(s))?.ToString() ?? "default",
            (s, value) => UpdateControl(s, c => set(c, value == "default" ? null : Enum.Parse<T>(value))))
            with { Vendor = "impinj", Verified = verified };

    private static Definition ControlValue<T>(string option, string syntax,
        Func<ImpinjInventoryControlOptions, T?> get,
        Func<ImpinjInventoryControlOptions, T?, ImpinjInventoryControlOptions> set,
        Func<string[], T> parse, Func<T, string> display,
        Func<ImpinjInventoryCapabilities, bool>? verified = null) where T : class =>
        new(option, "structured", [], null,
            s => get(ReadControl(s)) is { } value ? display(value) : "default",
            value =>
            {
                T? parsed = value.Equals("default", StringComparison.OrdinalIgnoreCase)
                    ? null : parse(value.Split(',', StringSplitOptions.TrimEntries));
                return s => UpdateControl(s, c => set(c, parsed));
            }, Vendor: "impinj", Verified: verified, Syntax: syntax);

    private static Func<InventorySettings, InventorySettings> ParseOptimizedReads(string value)
    {
        var p = value.Split(',', StringSplitOptions.TrimEntries);
        string verb = p[0].ToLowerInvariant();
        if (verb == "clear" && p.Length == 1)
        {
            return s => UpdateExtension(s, ImpinjInventoryReportOptions.ExtensionKey, new ImpinjInventoryReportOptions(),
                r => r with { OptimizedReads = [] });
        }
        if (verb == "remove" && p.Length == 2)
        {
            ushort id = U16(p[1]);
            return s => UpdateExtension(s, ImpinjInventoryReportOptions.ExtensionKey, new ImpinjInventoryReportOptions(), r =>
            {
                if (!r.OptimizedReads.Any(x => x.OpSpecId == id))
                {
                    throw new CliUsageException("Optimized read ID does not exist.");
                }
                return r with { OptimizedReads = r.OptimizedReads.Where(x => x.OpSpecId != id).ToArray() };
            });
        }
        if (verb != "set" || p.Length != 5)
        {
            throw new CliUsageException("--impinj-optimized-reads requires set,ID,BANK,POINTER,COUNT, remove,ID, or clear. Passwords are not accepted.");
        }
        ushort opSpecId = U16(p[1]);
        TagMemoryBank bank = ParseNamed<TagMemoryBank>(p[2]);
        ushort pointer = U16(p[3]), count = U16(p[4]);
        return s => UpdateExtension(s, ImpinjInventoryReportOptions.ExtensionKey, new ImpinjInventoryReportOptions(), r =>
        {
            var reads = r.OptimizedReads.ToList();
            int index = reads.FindIndex(x => x.OpSpecId == opSpecId);
            uint credential = index < 0 ? 0 : reads[index].AccessPassword;
            var read = new ImpinjOptimizedReadOperation(opSpecId, bank, pointer, count, credential);
            if (index < 0)
            {
                reads.Add(read);
            }
            else
            {
                reads[index] = read;
            }
            return r with { OptimizedReads = reads.ToArray() };
        });
    }

    private static string Join<T>(T mode, IEnumerable<ushort> channels) => string.Join(',', new[] { mode?.ToString() ?? "" }
        .Concat(channels.Select(n => n.ToString(CultureInfo.InvariantCulture))));

    private static T ParseNamed<T>(string value) where T : struct, Enum =>
        Enum.GetNames<T>().FirstOrDefault(n => n.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } name
            ? Enum.Parse<T>(name) : throw new CliUsageException($"Expected one of {string.Join('|', Enum.GetNames<T>())}.");

    private static ushort U16(string value) =>
        ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ushort number)
            ? number : throw new CliUsageException("Expected an unsigned 16-bit integer.");

    private static void RequireCount(string[] values, int count)
    {
        if (values.Length != count) { throw new CliUsageException($"Expected {count} comma-separated fields."); }
    }

    private static string OnOff(bool value) => value ? "on" : "off";
    private static bool ParseOnOff(string value) => value.ToLowerInvariant() switch
    {
        "on" => true,
        "off" => false,
        _ => throw new CliUsageException("Expected on or off."),
    };
}
