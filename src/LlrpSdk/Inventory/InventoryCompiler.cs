using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Parameters;
using LlrpSdk.Extensions;

namespace LlrpSdk;

/// <summary>Compiles high-level inventory intent and extension contributions without sending wire commands.</summary>
/// <remarks>The caller owns the operation gate and supplies the negotiated adapter and initialized metadata.</remarks>
internal sealed class InventoryCompiler(
    ConnectionCoordinator connection,
    Func<ILlrpProtocolAdapter> adapterFactory,
    Func<ReaderMetadataSnapshot?> metadataFactory,
    Func<IReaderExtensionCollection> extensionsFactory,
    Func<IEnumerable<IReaderExtension>> registeredExtensionsFactory)
{
    internal ILlrpParameter CompileRoSpec(InventorySettings settings, uint roSpecId = LlrpReader.ManagedInventoryRoSpecId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var metadata = RequireMetadata();
        return CompileRoSpec(settings, roSpecId, metadata, adapterFactory());
    }

    private ILlrpParameter CompileRoSpec(InventorySettings settings, uint roSpecId,
        ReaderMetadataSnapshot metadata, ILlrpProtocolAdapter adapter)
    {
        settings = InventorySettingsNormalizer.ExpandAllAntennas(settings, metadata.Capabilities.MaxNumberOfAntennas);
        if (settings.StartTrigger.StartAtUtc is not null && metadata.Capabilities.HasUtcClockCapability != true)
        {
            throw new InvalidOperationException(
                "A periodic inventory UTC start requires a reader that advertises UTC clock capability.");
        }
        return adapter.CompileInventory(settings, roSpecId,
            BuildInventoryCustomItems(settings, metadata, adapter.Version),
            metadata.Capabilities.CanDoTagInventoryStateAwareSingulation == true);
    }

    private ReaderMetadataSnapshot RequireMetadata() => metadataFactory() ?? throw new InvalidOperationException(
        "Inventory compilation requires initialized reader metadata.");

    internal InventoryPlan CompilePlan(InventorySettings settings)
    {
        var metadata = RequireMetadata();
        var adapter = adapterFactory();
        ILlrpParameter roSpec = CompileRoSpec(settings, LlrpReader.ManagedInventoryRoSpecId, metadata, adapter);
        IReadOnlyList<ILlrpParameter> accessSpecs = settings.AttachedData.Enabled
            ? Array.AsReadOnly(new[] { CompileAttachedDataCore(
                LlrpReader.ManagedInventoryAttachedDataAccessSpecId, LlrpReader.ManagedInventoryRoSpecId, settings.AttachedData, adapter) })
            : Array.Empty<ILlrpParameter>();
        return new InventoryPlan(adapter.Version, roSpec, accessSpecs);
    }

    internal ILlrpParameter CompileAttachedData(uint accessSpecId, uint roSpecId, AttachedDataOptions options) =>
        CompileAttachedDataCore(accessSpecId, roSpecId, options, adapterFactory());

    private static ILlrpParameter CompileAttachedDataCore(uint accessSpecId, uint roSpecId, AttachedDataOptions options, ILlrpProtocolAdapter adapter)
    {
        if (options.MemoryBank > (ushort)TagMemoryBank.User)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Attached-data memory bank must be between 0 and 3.");
        }
        if (options.WordCount == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Attached-data word count must be positive.");
        }
        if (options.AccessPassword.Length != 8 ||
            !uint.TryParse(options.AccessPassword, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            throw new ArgumentException("Attached-data access password must be an eight-digit hexadecimal value.", nameof(options));
        }

        var request = new ReadTagRequest
        {
            Selection = new TagSelection
            {
                MemoryBank = TagMemoryBank.ElectronicProductCode,
                BitPointer = 32,
                BitLength = 1,
                Mask = new byte[] { 0 },
                Data = new byte[] { 0 },
            },
            AccessPassword = options.AccessPassword,
            MemoryBank = (TagMemoryBank)options.MemoryBank,
            WordPointer = options.WordPointer,
            WordCount = options.WordCount,
        };
        return adapter.CompileAttachedRead(accessSpecId, roSpecId, request);
    }

    private InventoryCustomItems BuildInventoryCustomItems(InventorySettings settings, ReaderMetadataSnapshot metadata, LlrpProtocolVersion version)
    {
        using var callbackScope = connection.EnterExtensionCallback();

        SettingsExtensionActivation.EnsureActive(ReaderSettingsExtensionScope.Inventory,
            settings.Extensions, registeredExtensionsFactory(), extensionsFactory());
        var values = new InventoryExtensionBuilder();
        var context = new InventoryContributionContext(
            settings,
            metadata.Identity,
            metadata.Capabilities,
            version);
        var contributorIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (IInventoryContributor contributor in extensionsFactory().OfType<IInventoryContributor>())
        {
            if (string.IsNullOrWhiteSpace(contributor.Id))
            {
                throw new InvalidOperationException("An inventory contributor must declare a non-empty Id.");
            }

            if (!contributorIds.Add(contributor.Id))
            {
                throw new InvalidOperationException($"More than one inventory contributor uses Id '{contributor.Id}'.");
            }

            contributor.Contribute(context, values);
        }

        return new InventoryCustomItems(values.RoReportSpecCustomItems, values.C1G2InventoryCommandCustomItems);
    }
}
