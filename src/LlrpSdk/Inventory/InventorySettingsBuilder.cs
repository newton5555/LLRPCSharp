using System.Collections.ObjectModel;

namespace LlrpSdk;

/// <summary>Lightweight helper that builds the canonical <see cref="InventorySettings"/> record.</summary>
public sealed class InventorySettingsBuilder
{
    private InventorySettings settings;
    private readonly Dictionary<string, object?> extensions;

    public InventorySettingsBuilder()
        : this(new InventorySettings())
    {
    }

    internal InventorySettingsBuilder(InventorySettings source)
    {
        ArgumentNullException.ThrowIfNull(source);
        settings = source;
        extensions = new Dictionary<string, object?>(source.Extensions, StringComparer.Ordinal);
    }

    public InventorySettingsBuilder Antennas(params ushort[] antennaIds)
    {
        ArgumentNullException.ThrowIfNull(antennaIds);
        settings = settings with { AntennaIds = Array.AsReadOnly(antennaIds.ToArray()) };
        return this;
    }

    public InventorySettingsBuilder Session(byte value)
    {
        settings = settings with { Session = value };
        return this;
    }

    public InventorySettingsBuilder Population(ushort value)
    {
        settings = settings with { TagPopulationEstimate = value };
        return this;
    }

    public InventorySettingsBuilder Mode(ushort modeIndex, ushort tari = 0)
    {
        settings = settings with { ModeIndex = modeIndex, Tari = tari };
        return this;
    }

    public InventorySettingsBuilder Priority(byte value)
    {
        settings = settings with { Priority = value };
        return this;
    }

    /// <summary>Sets the complete RF transmitter tuple for an inventory antenna; indexes are reader-specific.</summary>
    public InventorySettingsBuilder TransmitPower(ushort antennaId, ushort powerIndex, ushort hopTableId, ushort channelIndex)
    {
        return ConfigureAntenna(antennaId, value => value with
        {
            TransmitPowerIndex = powerIndex,
            HopTableId = hopTableId,
            ChannelIndex = channelIndex,
        });
    }

    /// <summary>Sets an inventory antenna's receiver sensitivity index.</summary>
    public InventorySettingsBuilder ReceiveSensitivity(ushort antennaId, ushort sensitivityIndex) =>
        ConfigureAntenna(antennaId, value => value with { ReceiverSensitivityIndex = sensitivityIndex });

    private InventorySettingsBuilder ConfigureAntenna(ushort antennaId, Func<InventoryAntennaConfiguration, InventoryAntennaConfiguration> configure)
    {
        var antennas = settings.AntennaConfigurations.ToList();
        int index = antennas.FindIndex(item => item.AntennaId == antennaId);
        var value = index >= 0 ? antennas[index] : new InventoryAntennaConfiguration { AntennaId = antennaId };
        if (index < 0)
        {
            antennas.Add(configure(value));
        }
        else
        {
            antennas[index] = configure(value);
        }
        settings = settings with { AntennaConfigurations = Array.AsReadOnly(antennas.ToArray()) };
        return this;
    }

    /// <summary>Uses explicit START_ROSPEC rather than an automatic trigger.</summary>
    public InventorySettingsBuilder StartExplicitly()
    {
        settings = settings with { StartTrigger = new InventoryStartTrigger() };
        return this;
    }

    /// <summary>Starts when the ROSpec is enabled.</summary>
    public InventorySettingsBuilder StartImmediately()
    {
        settings = settings with { StartTrigger = new InventoryStartTrigger { Type = InventoryStartTriggerType.Immediate } };
        return this;
    }

    /// <summary>Arms a periodic start trigger.</summary>
    public InventorySettingsBuilder StartPeriodically(uint periodMilliseconds, uint offsetMilliseconds = 0, DateTimeOffset? startAtUtc = null)
    {
        settings = settings with { StartTrigger = new InventoryStartTrigger
        {
            Type = InventoryStartTriggerType.Periodic,
            PeriodMilliseconds = periodMilliseconds,
            OffsetMilliseconds = offsetMilliseconds,
            StartAtUtc = startAtUtc,
        } };
        return this;
    }

    /// <summary>Arms a GPI start trigger.</summary>
    public InventorySettingsBuilder StartOnGpi(ushort portNumber, bool state = true, uint timeoutMilliseconds = 0)
    {
        settings = settings with { StartTrigger = new InventoryStartTrigger
        {
            Type = InventoryStartTriggerType.Gpi,
            GpiPortNumber = portNumber,
            GpiState = state,
            TimeoutMilliseconds = timeoutMilliseconds,
        } };
        return this;
    }

    /// <summary>Ends each execution after the specified duration in milliseconds.</summary>
    public InventorySettingsBuilder StopAfter(uint durationMilliseconds)
    {
        settings = settings with { StopTrigger = new InventoryStopTrigger
        {
            Type = InventoryStopTriggerType.Duration,
            DurationMilliseconds = durationMilliseconds,
        } };
        return this;
    }

    /// <summary>Uses no automatic stop condition.</summary>
    public InventorySettingsBuilder StopManually()
    {
        settings = settings with { StopTrigger = new InventoryStopTrigger() };
        return this;
    }
    public InventorySettingsBuilder ReportEveryTag() => ReportEvery(1);

    public InventorySettingsBuilder ReportEvery(ushort tagCount)
    {
        settings = settings with
        {
            ReportEveryNTags = tagCount,
            Report = settings.Report with { Trigger = InventoryReportTrigger.UponNTagsOrEndOfAiSpec },
        };
        return this;
    }

    public InventorySettingsBuilder BatchAfterStop()
    {
        settings = settings with
        {
            ReportEveryNTags = 0,
            Report = settings.Report with { Trigger = InventoryReportTrigger.UponNTagsOrEndOfRoSpec },
        };
        return this;
    }

    /// <summary>Includes continuous TID reads in inventory reports, not a one-shot tag access operation.</summary>
    public InventorySettingsBuilder WithTid(
        ushort words = 6,
        ushort wordPointer = 0,
        string accessPassword = "00000000") =>
        ReadAttachedData(TagMemoryBank.Tid, wordPointer, words, accessPassword);

    public InventorySettingsBuilder ReadAttachedData(
        TagMemoryBank memoryBank,
        ushort wordPointer,
        ushort words,
        string accessPassword = "00000000")
    {
        settings = settings with
        {
            AttachedData = new AttachedDataOptions
            {
                Enabled = true,
                MemoryBank = (ushort)memoryBank,
                WordPointer = wordPointer,
                WordCount = words,
                AccessPassword = accessPassword,
            },
        };
        return this;
    }

    public InventorySettingsBuilder WithoutAttachedData()
    {
        settings = settings with { AttachedData = new AttachedDataOptions() };
        return this;
    }

    /// <summary>Sets one typed extension value. Vendor packages provide fluent wrappers over this method.</summary>
    public InventorySettingsBuilder SetExtension(string key, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        extensions[key] = value;
        return this;
    }

    /// <summary>Removes one typed extension value while editing settings.</summary>
    public InventorySettingsBuilder RemoveExtension(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        extensions.Remove(key);
        return this;
    }

    /// <summary>Gets an existing typed extension value while editing settings.</summary>
    public bool TryGetExtension<T>(string key, out T? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (extensions.TryGetValue(key, out object? candidate) && candidate is T typed)
        {
            value = typed;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>Builds the immutable canonical settings record.</summary>
    public InventorySettings Build() => settings with
    {
        Extensions = extensions.Count == 0
            ? EmptyExtensions
            : new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>(extensions, StringComparer.Ordinal)),
    };

    private static IReadOnlyDictionary<string, object?> EmptyExtensions { get; } =
        new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>());
}
