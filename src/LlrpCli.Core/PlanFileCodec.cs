using System.Text.Json;
using LlrpCli.Commands;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Parameters;
using LlrpSdk;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpCli;

internal sealed record PlanFileDocument(string Format, int SchemaVersion, string ProtocolVersion,
    string RoSpecHex, string[] AccessSpecHex);

/// <summary>Exact version-specific parameter bytes; no reader identity, deployment state or executable commands.</summary>
internal static class PlanFileCodec
{
    internal const int MaxDefinitionBytes = 128 * 1024;
    internal const int MaxFileBytes = 512 * 1024;
    internal const int MaxAccessSpecs = 256;
    private const string Format = "llrpcsharp.inventory-plan";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static PlanFileDocument Encode(LlrpReader reader, InventoryPlan plan)
    {
        if (plan.ProtocolVersion != reader.NegotiatedVersion)
        {
            throw new CliUsageException("Plan protocol version must match the current reader.");
        }
        if (plan.AccessSpecs.Count > MaxAccessSpecs)
        {
            throw new CliUsageException("Plan exceeds the interactive AccessSpec count limit.");
        }
        PlanParameterTree.EnsureComplexity(plan);
        ValidateStructure(reader, plan);
        byte[] EncodeRoot(ILlrpParameter parameter)
        {
            try
            {
                return reader.Registry.EncodeParameter(plan.ProtocolVersion, parameter);
            }
            catch (Exception ex) when (ex is ArgumentException or LlrpProtocolException or InvalidOperationException or NotSupportedException)
            {
                throw new CliUsageException("Invalid Plan parameter structure: " + ex.Message);
            }
        }
        var ro = EncodeRoot(plan.RoSpec);
        var access = plan.AccessSpecs.Select(EncodeRoot).ToArray();
        if (ro.Length + access.Sum(a => (long)a.Length) > MaxDefinitionBytes)
        {
            throw new CliUsageException("Plan exceeds the interactive definition size limit.");
        }
        return new(Format, 1, plan.ProtocolVersion.ToString(), Convert.ToHexString(ro),
            access.Select(a => Convert.ToHexString(a)).ToArray());
    }

    public static InventoryPlan Decode(LlrpReader reader, PlanFileDocument doc)
    {
        if (doc.Format != Format || doc.SchemaVersion != 1 || doc.ProtocolVersion != reader.NegotiatedVersion.ToString())
        {
            throw new CliUsageException("Unsupported Plan format, schema, or protocol version.");
        }
        if (doc.RoSpecHex is null || doc.AccessSpecHex is null || doc.AccessSpecHex.Length > MaxAccessSpecs)
        {
            throw new CliUsageException("Invalid Plan roots or AccessSpec count.");
        }
        long remaining = MaxDefinitionBytes;
        ILlrpParameter DecodeRoot(string? hex)
        {
            if (hex is null || hex.Length < 8 || hex.Length % 2 != 0 ||
                hex.Length / 2 > remaining || !hex.All(Uri.IsHexDigit))
            {
                throw new CliUsageException("Invalid or oversized Plan parameter hex.");
            }
            var bytes = Convert.FromHexString(hex);
            remaining -= bytes.Length;
            try
            {
                var decoded = reader.Registry.DecodeParameter(reader.NegotiatedVersion, bytes);
                if (decoded.BytesConsumed != bytes.Length ||
                    !bytes.AsSpan().SequenceEqual(reader.Registry.EncodeParameter(reader.NegotiatedVersion, decoded.Parameter)))
                {
                    throw new CliUsageException("Plan parameter must round-trip exactly, without trailing bytes.");
                }
                return decoded.Parameter;
            }
            catch (Exception ex) when (ex is ArgumentException or LlrpProtocolException or InvalidOperationException or NotSupportedException)
            {
                throw new CliUsageException("Plan parameter cannot be decoded and encoded with the active registry: " + ex.Message);
            }
        }
        var plan = new InventoryPlan(reader.NegotiatedVersion, DecodeRoot(doc.RoSpecHex),
            doc.AccessSpecHex.Select(DecodeRoot).ToArray());
        ValidateStructure(reader, plan);
        return plan;
    }

    public static void ValidateStructure(LlrpReader reader, InventoryPlan plan)
    {
        (uint id, long state, long trigger) = plan.RoSpec switch
        {
            P101.ROSpec r when plan.ProtocolVersion == LlrpProtocolVersion.Version101 =>
                (r.ROSpecID, (long)r.CurrentState, (long)r.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType),
            P11.ROSpec r when plan.ProtocolVersion == LlrpProtocolVersion.Version11 =>
                (r.ROSpecID, (long)r.CurrentState, (long)r.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType),
            P20.ROSpec r when plan.ProtocolVersion == LlrpProtocolVersion.Version20 =>
                (r.ROSpecID, (long)r.CurrentState, (long)r.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType),
            _ => throw new CliUsageException("Plan must contain a version-matching ROSpec root."),
        };
        if (id == 0 || state != 0 || trigger is < 0 or > 3)
        {
            throw new CliUsageException("Plan ROSpec requires a nonzero ID, disabled state and supported standard start trigger.");
        }
        var seen = new HashSet<uint>();
        foreach (var root in plan.AccessSpecs)
        {
            (uint accessId, uint target, long accessState) = root switch
            {
                P101.AccessSpec a when plan.ProtocolVersion == LlrpProtocolVersion.Version101 => (a.AccessSpecID, a.ROSpecID, (long)a.CurrentState),
                P11.AccessSpec a when plan.ProtocolVersion == LlrpProtocolVersion.Version11 => (a.AccessSpecID, a.ROSpecID, (long)a.CurrentState),
                P20.AccessSpec a when plan.ProtocolVersion == LlrpProtocolVersion.Version20 => (a.AccessSpecID, a.ROSpecID, (long)a.CurrentState),
                _ => throw new CliUsageException("Plan must contain version-matching AccessSpec roots."),
            };
            if (accessId == 0 || target != id || accessState != 0 || !seen.Add(accessId))
            {
                throw new CliUsageException("Each AccessSpec must be disabled, have a unique nonzero ID, and target the Plan ROSpec.");
            }
        }
        var limits = reader.Capabilities?.ResourceLimits;
        if (limits?.MaxNumROSpecs == 0 ||
            limits?.MaxNumAccessSpecs is uint max && (uint)plan.AccessSpecs.Count > max)
        {
            throw new CliUsageException("Plan exceeds the reader's advertised resource capacity.");
        }

        ExpertResourceDefinition.ValidateCapacity(reader, true, plan.RoSpec);
        foreach (var root in plan.AccessSpecs)
        {
            ExpertResourceDefinition.ValidateCapacity(reader, false, root);
        }
    }

    public static InventoryPlan Load(LlrpReader reader, string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxFileBytes)
        {
            throw new CliUsageException("Plan file exceeds the size limit.");
        }
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
        {
            throw new CliUsageException("Plan file changed during read.");
        }
        try
        {
            using var json = JsonDocument.Parse(bytes);
            var expected = new HashSet<string>(["format", "schemaVersion", "protocolVersion", "roSpecHex", "accessSpecHex"], StringComparer.Ordinal);
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                json.RootElement.EnumerateObject().Any(p => !expected.Remove(p.Name)) || expected.Count != 0)
            {
                throw new CliUsageException("Plan file requires exactly the five schema fields; unknown or duplicate fields are not supported.");
            }
            var document = json.RootElement.Deserialize<PlanFileDocument>(Options)
                ?? throw new CliUsageException("Missing Plan document.");
            return Decode(reader, document);
        }
        catch (JsonException ex)
        {
            throw new CliUsageException("Invalid Plan JSON: " + ex.Message);
        }
    }

    public static void Save(LlrpReader reader, InventoryPlan plan, string path, bool overwrite)
    {
        var document = Encode(reader, plan);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, Options);
        // Keep the original destination intact until the complete temporary file is written.
        string destination = Path.GetFullPath(path);
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temp, destination, overwrite);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
