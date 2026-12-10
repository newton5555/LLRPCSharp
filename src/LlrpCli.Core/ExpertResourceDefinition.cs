using System.Text.Json;
using LlrpCli.Commands;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Parameters;
using LlrpSdk;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpCli;

internal sealed record ExpertDefinitionFile(string Format, int SchemaVersion, string ProtocolVersion, string Resource, string ParameterHex);
internal sealed record ExpertDefinitionView(string Resource, string ProtocolVersion, uint? Id, uint? RoSpecId, string? ParameterHex);
internal sealed record ExpertResourceIdentity(uint Id, uint? Target, long State);

internal static class ExpertResourceDefinition
{
    public const string Format = "llrpcsharp.expert-resource";
    private const int MaxHexChars = 131070;
    private const int MaxFileBytes = 256 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string Root(bool ro) => ro ? "rospec" : "accessspec";

    public static ExpertResourceIdentity Identity(LlrpProtocolVersion version, bool ro, ILlrpParameter parameter) =>
        (version, ro, parameter) switch
        {
            (LlrpProtocolVersion.Version101, true, P101.ROSpec r) => new(r.ROSpecID, null, (long)r.CurrentState),
            (LlrpProtocolVersion.Version11, true, P11.ROSpec r) => new(r.ROSpecID, null, (long)r.CurrentState),
            (LlrpProtocolVersion.Version20, true, P20.ROSpec r) => new(r.ROSpecID, null, (long)r.CurrentState),
            (LlrpProtocolVersion.Version101, false, P101.AccessSpec a) => new(a.AccessSpecID, a.ROSpecID, (long)a.CurrentState),
            (LlrpProtocolVersion.Version11, false, P11.AccessSpec a) => new(a.AccessSpecID, a.ROSpecID, (long)a.CurrentState),
            (LlrpProtocolVersion.Version20, false, P20.AccessSpec a) => new(a.AccessSpecID, a.ROSpecID, (long)a.CurrentState),
            _ => throw new CliUsageException("Resource type must match the negotiated protocol version and selected resource."),
        };

    public static async Task<ILlrpParameter> ReadOneAsync(LlrpReader reader, bool ro, uint id, CancellationToken token)
    {
        var rows = await ExpertResourceWorkflow.ReadAsync(reader, ro, token);
        return rows.SingleOrDefault(p => Identity(reader.NegotiatedVersion, ro, p).Id == id)
            ?? throw new CliUsageException("The requested resource ID was not found.");
    }

    public static async Task<ILlrpParameter> CompileAsync(LlrpReader reader, bool ro, string[] args, CancellationToken token)
    {
        if (ro)
        {
            var (id, settings) = ExpertResourceWorkflow.ParseRoAdd(args);
            var plan = await reader.CompileInventoryPlanAsync(settings, token);
            return plan.RoSpec switch
            {
                P101.ROSpec r => r with { ROSpecID = id },
                P11.ROSpec r => r with { ROSpecID = id },
                P20.ROSpec r => r with { ROSpecID = id },
                _ => throw new CliUsageException("Unexpected compiled ROSpec."),
            };
        }
        var (access, target, attached) = ExpertResourceWorkflow.ParseAccessAdd(args);
        var source = await reader.CompileInventoryPlanAsync(new InventorySettings { AttachedData = attached }, token);
        return ExpertResourceWorkflow.Retarget(source.AccessSpecs.Single(), access, target);
    }

    public static ILlrpParameter DisabledCopy(ILlrpParameter parameter) => parameter switch
    {
        P101.ROSpec r => r with { CurrentState = default },
        P11.ROSpec r => r with { CurrentState = default },
        P20.ROSpec r => r with { CurrentState = default },
        P101.AccessSpec a => a with { CurrentState = default },
        P11.AccessSpec a => a with { CurrentState = default },
        P20.AccessSpec a => a with { CurrentState = default },
        _ => throw new CliUsageException("Unsupported resource root."),
    };

    public static string Encode(LlrpReader reader, bool ro, ILlrpParameter parameter)
    {
        var identity = Identity(reader.NegotiatedVersion, ro, parameter);
        if (identity.Id == 0 || identity.State != 0)
        {
            throw new CliUsageException("A local definition must have a nonzero ID and Disabled state.");
        }
        // A standalone AccessSpec can explicitly target ROSpecID 0 (all eligible ROSpecs).
        // Unlike a Plan, it does not own or require a matching local ROSpec.
        PlanParameterTree.EnsureResourceComplexity(reader.NegotiatedVersion, Root(ro), parameter);
        ValidateCapacity(reader, ro, parameter);
        try
        {
            var bytes = reader.Registry.EncodeParameter(reader.NegotiatedVersion, parameter);
            if (bytes.Length * 2L > MaxHexChars)
            {
                throw new CliUsageException("Resource definition exceeds the interactive size limit.");
            }
            return Convert.ToHexString(bytes);
        }
        catch (Exception ex) when (ex is ArgumentException or LlrpProtocolException or InvalidOperationException or NotSupportedException)
        {
            throw new CliUsageException("Invalid resource parameter structure: " + ex.Message);
        }
    }

    internal static void ValidateCapacity(LlrpReader reader, bool ro, ILlrpParameter parameter)
    {
        var limits = reader.Capabilities?.ResourceLimits;
        var maxAntennas = reader.Capabilities?.MaxNumberOfAntennas;
        void CheckCount(int count, uint? maximum, string label)
        {
            if (count == 0 || maximum.HasValue && (uint)count > maximum.Value)
            {
                throw new CliUsageException(label + " violates required cardinality or advertised capacity.");
            }
        }
        if (ro)
        {
            if (limits?.MaxNumROSpecs == 0)
            {
                throw new CliUsageException("Reader advertises no ROSpec capacity.");
            }
            var specs = parameter switch
            {
                P101.ROSpec r => r.SpecParameterItems,
                P11.ROSpec r => r.SpecParameterItems,
                P20.ROSpec r => r.SpecParameterItems,
                _ => throw new CliUsageException("Expected ROSpec root."),
            };
            CheckCount(specs.Count, limits?.MaxNumSpecsPerROSpec, "ROSpec Spec count");
            foreach (var spec in specs)
            {
                (IReadOnlyList<ushort> Antennas, int Count)? ai = spec switch
                {
                    P101.AISpec a => (a.AntennaIDs, a.InventoryParameterSpecItems.Count),
                    P11.AISpec a => (a.AntennaIDs, a.InventoryParameterSpecItems.Count),
                    P20.AISpec a => (a.AntennaIDs, a.InventoryParameterSpecItems.Count),
                    _ => null,
                };
                if (ai is { } value)
                {
                    CheckCount(value.Count, limits?.MaxNumInventoryParameterSpecsPerAISpec, "AISpec inventory parameter count");
                    if (value.Antennas.Count == 0 || maxAntennas is > 0 && value.Antennas.Any(a => a > maxAntennas))
                    {
                        throw new CliUsageException("AISpec antenna list violates advertised range.");
                    }
                }
            }
        }
        else
        {
            if (limits?.MaxNumAccessSpecs == 0)
            {
                throw new CliUsageException("Reader advertises no AccessSpec capacity.");
            }
            (ushort antenna, int count) = parameter switch
            {
                P101.AccessSpec a => (a.AntennaID, a.AccessCommand.AccessCommandOpSpecItems.Count),
                P11.AccessSpec a => (a.AntennaID, a.AccessCommand.AccessCommandOpSpecItems.Count),
                P20.AccessSpec a => (a.AntennaID, a.AccessCommand.AccessCommandOpSpecItems.Count),
                _ => throw new CliUsageException("Expected AccessSpec root."),
            };
            CheckCount(count, limits?.MaxNumOpSpecsPerAccessSpec, "AccessSpec operation count");
            if (maxAntennas is > 0 && antenna > maxAntennas)
            {
                throw new CliUsageException("AccessSpec antenna exceeds advertised range.");
            }
        }
    }

    public static ILlrpParameter Decode(LlrpReader reader, bool ro, string hex)
    {
        if (hex is null || hex.Length is < 8 or > MaxHexChars || hex.Length % 2 != 0 || !hex.All(Uri.IsHexDigit))
        {
            throw new CliUsageException("Invalid or oversized resource definition hex.");
        }
        try
        {
            byte[] bytes = Convert.FromHexString(hex);
            var decoded = reader.Registry.DecodeParameter(reader.NegotiatedVersion, bytes);
            if (decoded.BytesConsumed != bytes.Length ||
                !Encode(reader, ro, decoded.Parameter).Equals(hex, StringComparison.OrdinalIgnoreCase))
            {
                throw new CliUsageException("Resource parameter must round-trip exactly without trailing bytes.");
            }
            return decoded.Parameter;
        }
        catch (Exception ex) when (ex is ArgumentException or LlrpProtocolException or InvalidOperationException or NotSupportedException)
        {
            throw new CliUsageException("Invalid resource definition: " + ex.Message);
        }
    }

    public static ILlrpParameter Load(LlrpReader reader, bool ro, string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > MaxFileBytes)
        {
            throw new CliUsageException("Resource file exceeds the size limit.");
        }
        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
        {
            throw new CliUsageException("Resource file changed during read.");
        }
        try
        {
            using var json = JsonDocument.Parse(bytes);
            var fields = new HashSet<string>(["format", "schemaVersion", "protocolVersion", "resource", "parameterHex"], StringComparer.Ordinal);
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                json.RootElement.EnumerateObject().Any(p => !fields.Remove(p.Name)) || fields.Count != 0)
            {
                throw new CliUsageException("Resource file requires exactly five known fields.");
            }
            var doc = json.RootElement.Deserialize<ExpertDefinitionFile>(JsonOptions);
            if (doc is null || doc.Format != Format || doc.SchemaVersion != 1 ||
                doc.ProtocolVersion != reader.NegotiatedVersion.ToString() || doc.Resource != Root(ro))
            {
                throw new CliUsageException("Resource file format, schema, protocol or resource type does not match.");
            }
            return Decode(reader, ro, doc.ParameterHex);
        }
        catch (JsonException ex)
        {
            throw new CliUsageException("Invalid resource file: " + ex.Message);
        }
    }

    public static void Save(LlrpReader reader, bool ro, ILlrpParameter parameter, string file, bool overwrite)
    {
        var doc = new ExpertDefinitionFile(Format, 1, reader.NegotiatedVersion.ToString(), Root(ro), Encode(reader, ro, parameter));
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(doc, JsonOptions);
        string destination = Path.GetFullPath(file);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temporary, destination, overwrite);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}

internal sealed class ExpertDefinitionSession(bool ro)
{
    private ILlrpParameter? definition;
    private string? connectionId;
    public bool HasDefinition => definition is not null;

    public void Reset()
    {
        definition = null;
        connectionId = null;
    }

    private void EnsureConnection(LlrpReader reader)
    {
        if (!reader.IsConnected || connectionId is not null && connectionId != reader.ConnectionId)
        {
            throw new InvalidOperationException("Resource definition belongs to a different or disconnected reader.");
        }
    }

    private ILlrpParameter Require(LlrpReader reader)
    {
        EnsureConnection(reader);
        return definition ?? throw new CliUsageException("No local resource definition. Use draft new, copy or import.");
    }

    private void EnsureReplacement(LlrpReader reader, bool replace)
    {
        EnsureConnection(reader);
        if (HasDefinition && !replace)
        {
            throw new CliUsageException("Local resource definition exists; use --replace explicitly.");
        }
    }

    private void Set(LlrpReader reader, ILlrpParameter next, CancellationToken token)
    {
        var copy = ExpertResourceDefinition.Decode(reader, ro, ExpertResourceDefinition.Encode(reader, ro, next));
        token.ThrowIfCancellationRequested();
        EnsureConnection(reader);
        definition = copy;
        connectionId = reader.ConnectionId;
    }

    public async Task NewAsync(LlrpReader reader, string[] args, bool replace, CancellationToken token)
    {
        EnsureReplacement(reader, replace);
        Set(reader, await ExpertResourceDefinition.CompileAsync(reader, ro, args, token), token);
    }

    public async Task CopyAsync(LlrpReader reader, uint id, bool replace, CancellationToken token)
    {
        EnsureReplacement(reader, replace);
        var observed = await ExpertResourceDefinition.ReadOneAsync(reader, ro, id, token);
        Set(reader, ExpertResourceDefinition.DisabledCopy(observed), token);
    }

    public void Import(LlrpReader reader, string file, bool replace, CancellationToken token)
    {
        EnsureReplacement(reader, replace);
        Set(reader, ExpertResourceDefinition.Load(reader, ro, file), token);
    }

    public void Export(LlrpReader reader, string file, bool overwrite, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ExpertResourceDefinition.Save(reader, ro, Require(reader), file, overwrite);
    }

    public void Edit(LlrpReader reader, string[] args, CancellationToken token) =>
        Set(reader, PlanParameterTree.EditResource(reader, ExpertResourceDefinition.Root(ro), Require(reader), args), token);

    public PlanTreeView Tree(LlrpReader reader, string? path) =>
        PlanParameterTree.ProjectResource(reader.NegotiatedVersion, ExpertResourceDefinition.Root(ro), Require(reader), path);

    public ExpertDefinitionView Show(LlrpReader reader)
    {
        EnsureConnection(reader);
        var identity = definition is null ? null : ExpertResourceDefinition.Identity(reader.NegotiatedVersion, ro, definition);
        return new(ExpertResourceDefinition.Root(ro), reader.NegotiatedVersion.ToString(), identity?.Id, identity?.Target,
            definition is null ? null : ExpertResourceDefinition.Encode(reader, ro, definition));
    }

    public async Task<ExpertResourceIdentity> AddAsync(LlrpReader reader, CancellationToken token, ExpertMutationReview? review = null)
    {
        var parameter = Require(reader);
        // Revalidate immediately before adding; SDK remains the ownership/transport authority.
        var candidate = ExpertResourceDefinition.Decode(reader, ro, ExpertResourceDefinition.Encode(reader, ro, parameter));
        var identity = ExpertResourceDefinition.Identity(reader.NegotiatedVersion, ro, candidate);
        token.ThrowIfCancellationRequested();
        Task Add() => ro ? reader.RoSpecs.AddAsync(candidate, token) : reader.AccessSpecs.AddAsync(candidate, token);
        if (review is null)
        {
            await Add();
        }
        else
        {
            await review.ExecuteAsync(ExpertResourceDefinition.Root(ro), identity.Id, "draft add", Add);
        }
        return identity;
    }
}
