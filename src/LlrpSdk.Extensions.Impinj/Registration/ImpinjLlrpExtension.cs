using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Impinj.Enumerations.V1_0_1;
using LlrpNet.Protocol.Impinj.Messages.V1_0_1;
using LlrpNet.Protocol.Impinj.Parameters.V1_0_1;
using LlrpNet.Protocol.Registry;
using LlrpSdk;
using LlrpSdk.Extensions;

namespace LlrpSdk.Extensions.Impinj;

/// <summary>Registers the generated Impinj LLRP 1.0.1 custom codecs before a reader connects.</summary>
public sealed class ImpinjProtocolModule : ILlrpProtocolModule
{
    /// <summary>Gets the singleton Impinj protocol module.</summary>
    public static ImpinjProtocolModule Instance { get; } = new();

    /// <inheritdoc />
    public string Id => "impinj-llrp-1.0.1";

    /// <inheritdoc />
    public void Register(LlrpCodecRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        LlrpNet.Protocol.Impinj.Registry.V1_0_1.ImpinjProtocolModule.Register(registry);
    }
}

/// <summary>Marks a connected LLRP 1.0.1 reader as an Impinj reader.</summary>
public sealed class ImpinjReaderExtension :
    IReaderExtension,
    IReaderSettingsContributor,
    IReaderSettingsDefaultsContributor,
    IInventoryContributor,
    IInventorySettingsContributor,
    IReaderSettingsSerializationContributor,
    ITagReportContributor
{
    /// <summary>Gets the IANA manufacturer identifier assigned to Impinj.</summary>
    public const uint ManufacturerId = 25882;

    /// <summary>Gets the singleton reader extension.</summary>
    public static ImpinjReaderExtension Instance { get; } = new();

    /// <inheritdoc />
    public string Id => "impinj-reader-llrp-1.0.1";

    /// <inheritdoc />
    public string? MutualExclusionGroup => "reader-vendor";

    /// <inheritdoc />
    public bool Matches(ReaderExtensionMatchContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.ManufacturerId == ManufacturerId &&
            context.ProtocolVersion == LlrpProtocolVersion.Version101;
    }

    /// <inheritdoc />
    public ReaderSettingsDefaults? GetDefaultSettings(ReaderSettingsDefaultContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReaderSettingsDefaults generic = ReaderSettingsDefaults.CreateForReader(context);
        ReaderExtensionMatchContext reader = new(
            context.Identity.ManufacturerId,
            context.Identity.ModelId,
            context.Identity.FirmwareVersion,
            context.ProtocolVersion);
        bool isVerifiedR420 = context.Identity.ModelId == 2_001_002 &&
            context.Identity.FirmwareVersion.StartsWith("6.4.1.", StringComparison.Ordinal);

        var configurationExtensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [ImpinjReaderConfiguration.ExtensionKey] = CreateDefaultReaderConfiguration(isVerifiedR420),
        };
        var inventoryExtensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            // Keep the typed extension present in the returned document even when every optional control is
            // disabled. This makes the vendor settings surface discoverable without emitting unsupported items.
            [ImpinjInventoryReportOptions.ExtensionKey] = CreateDefaultReportOptions(reader),
            [ImpinjInventoryControlOptions.ExtensionKey] = new ImpinjInventoryControlOptions(),
        };

        ReaderSettings settings = generic.Settings with
        {
            Configuration = generic.Settings.Configuration with
            {
                Extensions = configurationExtensions,
            },
            Inventory = generic.Settings.Inventory is { } inventory
                ? inventory with { Extensions = inventoryExtensions }
                : null,
        };

        string profileId = isVerifiedR420
            ? "impinj.r420.llrp-1.0.1"
            : "impinj.generic.llrp-1.0.1";
        string profileNote = isVerifiedR420
            ? "Applied the verified Impinj Speedway R420 6.4.1.x defaults; optional report fields are enabled only when the capability catalog confirms them."
            : "No verified Impinj model/firmware profile matched; vendor optional controls remain disabled and the reader remains authoritative.";

        return generic with
        {
            ProfileId = profileId,
            Source = ReaderSettingsDefaultSource.ReaderProfile,
            Notes = generic.Notes.Append(profileNote).ToArray(),
            Settings = settings,
        };
    }

    private static ImpinjReaderConfiguration CreateDefaultReaderConfiguration(bool isVerifiedR420)
    {
        if (!isVerifiedR420)
        {
            return new ImpinjReaderConfiguration();
        }

        return new ImpinjReaderConfiguration
        {
            GpiDebounce = Enumerable.Range(1, 4)
                .Select(static port => new ImpinjGpiDebounceSetting(checked((ushort)port), 0))
                .ToArray(),
            LinkMonitor = new ImpinjLinkMonitorSettings(false, 0),
            ReportBufferMode = ImpinjReportBufferMode.Normal,
            AccessSpec = new ImpinjAccessSpecSettings(1, 0, ImpinjAccessSpecOrderingMode.FIFO),
        };
    }

    private static ImpinjInventoryReportOptions CreateDefaultReportOptions(ReaderExtensionMatchContext reader)
    {
        ImpinjInventoryCapabilities capabilities = ImpinjInventoryCapabilityCatalog.Get(reader);
        return new ImpinjInventoryReportOptions
        {
            IncludeSerializedTid = capabilities.SupportsSerializedTid,
            IncludeRfPhaseAngle = capabilities.SupportsRfPhaseAngle,
            IncludePeakRssi = capabilities.SupportsPeakRssi,
        };
    }

    /// <inheritdoc />
    public async System.Threading.Tasks.Task InitializeConnectionAsync(
        IReaderConnection connection,
        System.Threading.CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var enableMsg = new IMPINJ_ENABLE_EXTENSIONS(connection.NextMessageId(), []);
        var response = await connection.TransactAsync<IMPINJ_ENABLE_EXTENSIONS_RESPONSE>(enableMsg, timeout: null, cancellationToken)
            .ConfigureAwait(false);
        // A correctly typed response is not proof that the reader enabled the extension.
        var status = response.LLRPStatus;
        if (status.StatusCode != global::LlrpNet.Protocol.Enumerations.V1_0_1.StatusCode.M_Success)
        {
            throw new LlrpReaderOperationException(nameof(IMPINJ_ENABLE_EXTENSIONS),
                checked((ushort)status.StatusCode), status.ErrorDescription, status);
        }
    }

    /// <inheritdoc />
    public bool CanHandle(ReaderSettingsExtensionScope scope, string key, object? value)
    {
        return (scope, key) switch
        {
            (ReaderSettingsExtensionScope.Configuration, ImpinjReaderConfiguration.ExtensionKey) =>
                value is null or ImpinjReaderConfiguration,

            (ReaderSettingsExtensionScope.Inventory, ImpinjInventoryReportOptions.ExtensionKey) =>
                value is null or ImpinjInventoryReportOptions,
            (ReaderSettingsExtensionScope.Inventory, ImpinjInventoryControlOptions.ExtensionKey) =>
                value is null or ImpinjInventoryControlOptions,
            _ => false,
        };
    }

    /// <inheritdoc />
    public JsonNode Serialize(ReaderSettingsExtensionScope scope, string key, object? value)
    {
        ArgumentNullException.ThrowIfNull(value);
        object typed = (scope, key) switch
        {
            (ReaderSettingsExtensionScope.Configuration, ImpinjReaderConfiguration.ExtensionKey)
                when value is ImpinjReaderConfiguration configuration => configuration,

            (ReaderSettingsExtensionScope.Inventory, ImpinjInventoryReportOptions.ExtensionKey)
                when value is ImpinjInventoryReportOptions report => report,
            (ReaderSettingsExtensionScope.Inventory, ImpinjInventoryControlOptions.ExtensionKey)
                when value is ImpinjInventoryControlOptions control => control,
            _ => throw new NotSupportedException($"Impinj does not own settings extension '{key}' at {scope}."),
        };
        return new JsonObject
        {
            ["version"] = 1,
            ["value"] = JsonSerializer.SerializeToNode(typed, typed.GetType(), JsonOptions)
        };
    }

    /// <inheritdoc />
    public object? Deserialize(ReaderSettingsExtensionScope scope, string key, JsonNode value)
    {
        JsonObject document = value.AsObject();
        if (document["version"]?.GetValue<int>() != 1 || document["value"] is null)
        {
            throw new JsonException($"Impinj settings extension '{key}' must declare version 1 and a value.");
        }
        return (scope, key) switch
        {
            (ReaderSettingsExtensionScope.Configuration, ImpinjReaderConfiguration.ExtensionKey) =>
                document["value"]!.Deserialize<ImpinjReaderConfiguration>(JsonOptions)
                    ?? throw new JsonException("Impinj configuration cannot be null."),

            (ReaderSettingsExtensionScope.Inventory, ImpinjInventoryReportOptions.ExtensionKey) =>
                document["value"]!.Deserialize<ImpinjInventoryReportOptions>(JsonOptions)
                    ?? throw new JsonException("Impinj inventory report options cannot be null."),
            (ReaderSettingsExtensionScope.Inventory, ImpinjInventoryControlOptions.ExtensionKey) =>
                document["value"]!.Deserialize<ImpinjInventoryControlOptions>(JsonOptions)
                    ?? throw new JsonException("Impinj inventory control options cannot be null."),
            _ => throw new NotSupportedException($"Impinj does not own settings extension '{key}' at {scope}."),
        };
    }

    private static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <inheritdoc />
    public IReadOnlyList<global::LlrpNet.Protocol.Parameters.ILlrpParameter> BuildQueryParameters() =>
    [
        new ImpinjRequestedData(ImpinjRequestedDataType.All_Configuration, [])
    ];

    /// <inheritdoc />
    public void ContributeQuery(ReaderSettingsContributionContext context, ReaderConfigurationReadbackBuilder extensions)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(extensions);

        ImpinjSubRegulatoryRegion? region = context.CustomItems.OfType<ImpinjSubRegulatoryRegion>().FirstOrDefault();
        ImpinjReaderTemperature? temperature = context.CustomItems.OfType<ImpinjReaderTemperature>().FirstOrDefault();
        ImpinjLinkMonitorConfiguration? linkMonitor = context.CustomItems.OfType<ImpinjLinkMonitorConfiguration>().FirstOrDefault();
        ImpinjReportBufferConfiguration? reportBuffer = context.CustomItems.OfType<ImpinjReportBufferConfiguration>().FirstOrDefault();
        ImpinjAccessSpecConfiguration? accessSpec = context.CustomItems.OfType<ImpinjAccessSpecConfiguration>().FirstOrDefault();

        var debounce = context.CustomItems
            .OfType<ImpinjGPIDebounceConfiguration>()
            .Select(static item => new ImpinjGpiDebounceSetting(item.GPIPortNum, item.GPIDebounceTimerMSec))
            .OrderBy(static item => item.GpiPortNumber)
            .ToArray();

        var configuration = new ImpinjReaderConfiguration
        {
            GpiDebounce = debounce,
            LinkMonitor = linkMonitor is null ? null : new ImpinjLinkMonitorSettings(
                linkMonitor.LinkMonitorMode == ImpinjLinkMonitorMode.Enabled, linkMonitor.LinkDownThreshold),
            ReportBufferMode = reportBuffer?.ReportBufferMode,
            AccessSpec = accessSpec is null ? null : new ImpinjAccessSpecSettings(
                accessSpec.ImpinjBlockWriteWordCount?.WordCount,
                accessSpec.ImpinjOpSpecRetryCount?.RetryCount,
                accessSpec.ImpinjAccessSpecOrdering?.OrderingMode),
            AdvancedGpos = context.CustomItems.OfType<ImpinjAdvancedGPOConfiguration>()
                .Select(static item => new ImpinjAdvancedGpoSetting(item.GPOPortNum, item.GPOMode, item.GPOPulseDurationMSec))
                .OrderBy(static item => item.GpoPortNumber).ToArray(),
        };

        extensions.AddConfiguration(ImpinjReaderConfiguration.ExtensionKey, configuration);
        extensions.AddStatus(ImpinjReaderFacts.ExtensionKey, new ImpinjReaderFacts
        {
            RegulatoryRegion = region?.RegulatoryRegion,
            TemperatureCelsius = temperature?.Temperature,
        });

    }

    /// <inheritdoc />
    public IReadOnlyList<global::LlrpNet.Protocol.Parameters.ILlrpParameter> BuildApplyParameters(
        ReaderConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.Extensions.ContainsKey(ImpinjReaderFacts.ExtensionKey))
        {
            throw new ArgumentException("Impinj reader facts are observations, not writable configuration. Remove impinj.facts.", nameof(configuration));
        }
        if (!configuration.Extensions.TryGetValue(ImpinjReaderConfiguration.ExtensionKey, out object? value) || value is null)
        {
            return [];
        }
        if (value is not ImpinjReaderConfiguration settings)
        {
            throw new ArgumentException(
                $"ReaderConfiguration.Extensions['{ImpinjReaderConfiguration.ExtensionKey}'] must be an {nameof(ImpinjReaderConfiguration)} instance.");
        }

        var parameters = new List<global::LlrpNet.Protocol.Parameters.ILlrpParameter>();
        foreach (ImpinjGpiDebounceSetting debounce in settings.GpiDebounce)
        {
            parameters.Add(new ImpinjGPIDebounceConfiguration(debounce.GpiPortNumber, debounce.DebounceMilliseconds, []));
        }
        if (settings.LinkMonitor is { } linkMonitor)
        {
            parameters.Add(new ImpinjLinkMonitorConfiguration(linkMonitor.Enabled ? ImpinjLinkMonitorMode.Enabled : ImpinjLinkMonitorMode.Disabled, linkMonitor.LinkDownThreshold, []));
        }
        if (settings.ReportBufferMode is { } reportBuffer)
        {
            parameters.Add(new ImpinjReportBufferConfiguration(reportBuffer, []));
        }
        if (settings.AccessSpec is { } accessSpec)
        {
            parameters.Add(new ImpinjAccessSpecConfiguration(
                accessSpec.BlockWriteWordCount is { } wordCount ? new ImpinjBlockWriteWordCount(wordCount, []) : null,
                accessSpec.OpSpecRetryCount is { } retryCount ? new ImpinjOpSpecRetryCount(retryCount, []) : null,
                accessSpec.OrderingMode is { } orderingMode ? new ImpinjAccessSpecOrdering(orderingMode, []) : null,
                []));
        }
        foreach (ImpinjAdvancedGpoSetting gpo in settings.AdvancedGpos)
        {
            parameters.Add(new ImpinjAdvancedGPOConfiguration(gpo.GpoPortNumber, gpo.Mode, gpo.PulseDurationMilliseconds, []));
        }
        return parameters;
    }

    /// <inheritdoc />
    public void Contribute(InventoryContributionContext context, InventoryExtensionBuilder extensions)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(extensions);
        if (context.Settings.Extensions.TryGetValue(ImpinjInventoryControlOptions.ExtensionKey, out object? controlValue) &&
            controlValue is not null)
        {
            if (controlValue is not ImpinjInventoryControlOptions controls)
            {
                throw new ArgumentException(
                    $"InventorySettings.Extensions['{ImpinjInventoryControlOptions.ExtensionKey}'] must be an " +
                    $"{nameof(ImpinjInventoryControlOptions)} instance.");
            }
            var controlReader = new ReaderExtensionMatchContext(
                context.Identity.ManufacturerId, context.Identity.ModelId, context.Identity.FirmwareVersion, context.ProtocolVersion);
            foreach (global::LlrpNet.Protocol.Parameters.ILlrpParameter item in
                ImpinjInventoryControlConfigurator.BuildCustomItems(
                    controlReader,
                    controls,
                    context.Settings.Filters.Count))
            {
                extensions.AddC1G2InventoryCommandCustomItem(item);
            }
        }

        if (!context.Settings.Extensions.TryGetValue(ImpinjInventoryReportOptions.ExtensionKey, out object? value) || value is null)
        {
            return;
        }
        if (value is not ImpinjInventoryReportOptions options)
        {
            throw new ArgumentException(
                $"InventorySettings.Extensions['{ImpinjInventoryReportOptions.ExtensionKey}'] must be an " +
                $"{nameof(ImpinjInventoryReportOptions)} instance.");
        }

        var reader = new ReaderExtensionMatchContext(
            context.Identity.ManufacturerId,
            context.Identity.ModelId,
            context.Identity.FirmwareVersion,
            context.ProtocolVersion);
        foreach (global::LlrpNet.Protocol.Parameters.ILlrpParameter item in
            ImpinjInventoryReportConfigurator.BuildCustomItems(reader, options))
        {
            extensions.AddRoReportSpecCustomItem(item);
        }
    }

    /// <inheritdoc />
    public void ContributeQuery(InventorySettingsContributionContext context, InventorySettingsExtensionBuilder extensions)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(extensions);
        ImpinjTagReportContentSelector? selector = context.RoReportSpecCustomItems
            .OfType<ImpinjTagReportContentSelector>()
            .SingleOrDefault();
        if (selector is null)
        {
            // Continue: inventory-command extensions are independent of report extensions.
        }
        else if (selector.CustomItems.Count != 0)
        {
            throw new InvalidOperationException(
                "The SDK-reserved ROSpec contains Impinj report options that the current high-level model cannot represent.");
        }

        else
        {
            var reader = new ReaderExtensionMatchContext(
                context.Identity.ManufacturerId,
                context.Identity.ModelId,
                context.Identity.FirmwareVersion,
                context.ProtocolVersion);
            ImpinjInventoryCapabilities capabilities = ImpinjInventoryCapabilityCatalog.Get(reader);
            var optimizedReads = selector.ImpinjEnableOptimizedRead?.C1G2ReadItems
                .Select(static operation => new ImpinjOptimizedReadOperation(
                    operation.OpSpecID,
                    (TagMemoryBank)operation.MB,
                    operation.WordPointer,
                    operation.WordCount,
                    operation.AccessPassword))
                .ToArray() ?? [];
            bool unverified =
                (selector.ImpinjEnableSerializedTID is not null && !capabilities.SupportsSerializedTid) ||
                (selector.ImpinjEnableRFPhaseAngle is not null && !capabilities.SupportsRfPhaseAngle) ||
                (selector.ImpinjEnablePeakRSSI is not null && !capabilities.SupportsPeakRssi) ||
                (selector.ImpinjEnableGPSCoordinates is not null && !capabilities.SupportsGpsCoordinates) ||
                (selector.ImpinjEnableOptimizedRead is not null && !capabilities.SupportsOptimizedRead) ||
                (selector.ImpinjEnableRFDopplerFrequency is not null && !capabilities.SupportsRfDopplerFrequency) ||
                (selector.ImpinjEnableTxPower is not null && !capabilities.SupportsTxPower) ||
                (selector.ImpinjEnableXPCWords is not null && !capabilities.SupportsXpcWords) ||
                (selector.ImpinjEnableCRHandle is not null && !capabilities.SupportsCrHandle) ||
                (selector.ImpinjEnableID is not null && !capabilities.SupportsId) ||
                (selector.ImpinjEnableEnhancedIntegra is not null && !capabilities.SupportsEnhancedIntegra) ||
                (selector.ImpinjEnableEndpointICVerification is not null && !capabilities.SupportsEndpointIcVerification);
            extensions.Add(ImpinjInventoryReportOptions.ExtensionKey, new ImpinjInventoryReportOptions
            {
                IncludeSerializedTid = selector.ImpinjEnableSerializedTID?.SerializedTIDMode == ImpinjSerializedTIDMode.Enabled,
                IncludeRfPhaseAngle = selector.ImpinjEnableRFPhaseAngle?.RFPhaseAngleMode == ImpinjRFPhaseAngleMode.Enabled,
                IncludePeakRssi = selector.ImpinjEnablePeakRSSI?.PeakRSSIMode == ImpinjPeakRSSIMode.Enabled,
                IncludeGpsCoordinates = selector.ImpinjEnableGPSCoordinates?.GPSCoordinatesMode == ImpinjGPSCoordinatesMode.Enabled,
                IncludeOptimizedRead = selector.ImpinjEnableOptimizedRead?.OptimizedReadMode == ImpinjOptimizedReadMode.Enabled,
                OptimizedReads = optimizedReads,
                IncludeRfDopplerFrequency = selector.ImpinjEnableRFDopplerFrequency?.RFDopplerFrequencyMode == ImpinjRFDopplerFrequencyMode.Enabled,
                IncludeTxPower = selector.ImpinjEnableTxPower?.TxPowerReportingMode == ImpinjTxPowerReportingModeEnum.Enabled,
                IncludeXpcWords = selector.ImpinjEnableXPCWords?.XPCWordsMode == ImpinjXPCWordsMode.Enabled,
                IncludeCrHandle = selector.ImpinjEnableCRHandle?.CRHandleMode == ImpinjCRHandleMode.Enabled,
                IncludeId = selector.ImpinjEnableID?.IDMode == ImpinjIDMode.Enabled,
                IncludeEnhancedIntegra = selector.ImpinjEnableEnhancedIntegra?.EnhancedIntegraMode == ImpinjEnhancedIntegraMode.Enabled,
                IncludeEndpointIcVerification = selector.ImpinjEnableEndpointICVerification?.EndpointICVerificationReportMode == ImpinjEndpointICVerificationReportMode.Enabled,
                AllowUnverifiedFields = unverified,
            });
        }

        ImpinjFixedFrequencyList? fixedFrequency = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjFixedFrequencyList>().SingleOrDefault();
        ImpinjReducedPowerFrequencyList? reducedPower = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjReducedPowerFrequencyList>().SingleOrDefault();
        ImpinjLowDutyCycle? lowDutyCycle = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjLowDutyCycle>().SingleOrDefault();
        ImpinjInventorySearchMode? searchMode = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjInventorySearchMode>().SingleOrDefault();
        ImpinjEnableTagPopulationEstimationAlgorithm? population = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjEnableTagPopulationEstimationAlgorithm>().SingleOrDefault();
        ImpinjTagFilterVerificationConfiguration? filterVerification = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjTagFilterVerificationConfiguration>().SingleOrDefault();
        ImpinjTruncatedReplyConfiguration? truncatedReply = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjTruncatedReplyConfiguration>().SingleOrDefault();
        ImpinjGen2XInventoryConfig? gen2XInventory = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjGen2XInventoryConfig>().SingleOrDefault();
        ImpinjGen2XTagSelectionConfig? gen2XSelection = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjGen2XTagSelectionConfig>().SingleOrDefault();
        ImpinjEndpointICVerificationConfig? endpointVerification = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjEndpointICVerificationConfig>().SingleOrDefault();
        ImpinjRampUpPowerBoost? rampUpPowerBoost = context.C1G2InventoryCommandCustomItems
            .OfType<ImpinjRampUpPowerBoost>().SingleOrDefault();

        if (gen2XSelection is not null &&
            gen2XSelection.CustomItems.Any(static item => item is not ImpinjGen2XTagSelectionEpcLength))
        {
            throw new InvalidOperationException(
                "The SDK-reserved ROSpec contains a Gen2X selection parameter that cannot be represented losslessly.");
        }

        bool hasInventoryControls = fixedFrequency is not null ||
            reducedPower is not null ||
            lowDutyCycle is not null ||
            searchMode is not null ||
            population is not null ||
            filterVerification is not null ||
            truncatedReply is not null ||
            gen2XInventory is not null ||
            gen2XSelection is not null ||
            endpointVerification is not null ||
            rampUpPowerBoost is not null;
        if (hasInventoryControls)
        {
            ImpinjGen2XTagSelectionEpcLength? epcLength = gen2XSelection?.CustomItems
                .OfType<ImpinjGen2XTagSelectionEpcLength>().SingleOrDefault();
            var reader = new ReaderExtensionMatchContext(
                context.Identity.ManufacturerId,
                context.Identity.ModelId,
                context.Identity.FirmwareVersion,
                context.ProtocolVersion);
            ImpinjInventoryCapabilities capabilities = ImpinjInventoryCapabilityCatalog.Get(reader);
            bool requiresUnverifiedOverride =
                (population is not null && !capabilities.SupportsTagPopulationEstimation) ||
                (filterVerification is not null && !capabilities.SupportsTagFilterVerification) ||
                (truncatedReply is not null && !capabilities.SupportsTruncatedReply) ||
                ((gen2XInventory is not null || gen2XSelection is not null) && !capabilities.SupportsGen2X) ||
                (endpointVerification is not null && !capabilities.SupportsEndpointIcVerification) ||
                (rampUpPowerBoost is not null && !capabilities.SupportsRampUpPowerBoost);

            extensions.Add(ImpinjInventoryControlOptions.ExtensionKey, new ImpinjInventoryControlOptions
            {
                FixedFrequency = fixedFrequency is null
                    ? null
                    : new ImpinjFixedFrequencySettings(fixedFrequency.FixedFrequencyMode, fixedFrequency.ChannelList),
                ReducedPowerFrequency = reducedPower is null
                    ? null
                    : new ImpinjReducedPowerFrequencySettings(reducedPower.ReducedPowerMode, reducedPower.ChannelList),
                LowDutyCycle = lowDutyCycle is null
                    ? null
                    : new ImpinjLowDutyCycleSettings(
                        lowDutyCycle.LowDutyCycleMode,
                        lowDutyCycle.EmptyFieldTimeout,
                        lowDutyCycle.FieldPingInterval),
                InventorySearchMode = searchMode?.InventorySearchMode,
                EnableTagPopulationEstimation = population is null
                    ? null
                    : population.TagPopulationEstimationMode == ImpinjTagPopulationEstimationMode.Enabled,
                TagFilterVerificationMode = filterVerification?.TagFilterVerificationMode,
                TruncatedReply = truncatedReply is null
                    ? null
                    : new ImpinjTruncatedReplyOptions(
                        truncatedReply.Gen2v2TagsOnly,
                        truncatedReply.EPCLength,
                        truncatedReply.Pointer,
                        ImpinjBitEncoding.ToHex(truncatedReply.TagMask, nameof(truncatedReply.TagMask))),
                Gen2XInventory = gen2XInventory is null
                    ? null
                    : new ImpinjGen2XInventoryOptions(
                        gen2XInventory.CR,
                        gen2XInventory.ID,
                        gen2XInventory.Protection),
                Gen2XTagSelection = gen2XSelection is null
                    ? null
                    : new ImpinjGen2XTagSelectionOptions(
                        ImpinjBitEncoding.ToHex(gen2XSelection.AppID, nameof(gen2XSelection.AppID)),
                        epcLength?.EpcLengthInBits,
                        epcLength?.TBit ?? false),
                EndpointIcVerificationMode = endpointVerification?.EndpointICVerificationMode,
                RampUpPowerBoostMode = rampUpPowerBoost?.RampUpPowerBoostMode,
                AllowUnverifiedFeatures = requiresUnverifiedOverride,
            });
        }
    }

    /// <inheritdoc />
    public void Contribute(TagReportContributionContext context, TagReportExtensionBuilder extensions)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(extensions);

        foreach (global::LlrpNet.Protocol.Parameters.ILlrpParameter item in context.CustomItems)
        {
            switch (item)
            {
                case ImpinjSerializedTID serializedTid:
                    extensions.Add("impinj.serializedTid", serializedTid.TID);
                    break;
                case ImpinjRFPhaseAngle phaseAngle:
                    extensions.Add("impinj.rfPhaseAngle", phaseAngle.PhaseAngle);
                    break;
                case ImpinjPeakRSSI peakRssi:
                    extensions.Add("impinj.peakRssi", peakRssi.RSSI);
                    break;
                case ImpinjGPSCoordinates coordinates:
                    extensions.Add("impinj.gpsCoordinates", new ImpinjGpsCoordinates(coordinates.Latitude, coordinates.Longitude));
                    break;
                case ImpinjRFDopplerFrequency doppler:
                    extensions.Add("impinj.rfDopplerFrequency", new ImpinjRfDopplerFrequency(doppler.DopplerFrequency));
                    break;
                case ImpinjTxPower txPower:
                    extensions.Add("impinj.txPower", txPower.TxPower);
                    break;
                case ImpinjXPCWords xpcWords:
                    extensions.Add("impinj.xpcWords", xpcWords.XPCWords);
                    break;
                case ImpinjCRHandle crHandle:
                    extensions.Add("impinj.crHandle", crHandle.CRHandle);
                    break;
                case ImpinjID id:
                    extensions.Add("impinj.id", new ImpinjBitVector(id.ID));
                    break;
                case ImpinjEnhancedIntegraReport integra:
                    extensions.Add("impinj.enhancedIntegra", new ImpinjEnhancedIntegraResult(integra.Result, integra.OpSpecID));
                    break;
                case ImpinjEndpointICVerificationReport endpoint:
                    extensions.Add("impinj.endpointIcVerification", new ImpinjEndpointIcVerification(
                        endpoint.EndpointICVerificationOn, endpoint.EndpointICIdentifier));
                    break;
            }
        }
    }
}

/// <summary>Configures an <see cref="LlrpReaderBuilder"/> for Impinj LLRP 1.0.1 custom data.</summary>
public static class ImpinjLlrpReaderBuilderExtensions
{
    /// <summary>
    /// Registers Impinj codecs before connection and activates the Impinj reader extension after standard initialization.
    /// </summary>
    /// <param name="builder">The reader builder to configure.</param>
    /// <returns>The same builder.</returns>
    public static LlrpReaderBuilder UseImpinj(this LlrpReaderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .UseProtocolModule(ImpinjProtocolModule.Instance)
            .UseReaderExtension(ImpinjReaderExtension.Instance);
    }
}
