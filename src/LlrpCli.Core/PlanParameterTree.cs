using System.Collections;
using System.Globalization;
using System.Reflection;
using LlrpCli.Commands;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Parameters;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Registry;
using LlrpSdk;

namespace LlrpCli;

internal sealed record PlanTreeField(string Path, string Type, string Kind, string? Value, bool Editable, string[] Choices, int? ChildCount);
internal sealed record PlanTreeView(PlanTreeField[] Fields, bool Truncated);

/// <summary>Bounded projection of version-specific protocol records and immutable scalar/list-item edits.
/// Only generated parameter constructor fields are traversed; opaque types and absent nodes remain read-only.
/// The session validates and codec-snapshots every replacement before publishing it.</summary>
internal static class PlanParameterTree
{
    private const int MaxNodes = 256;
    private const int MaxDepth = 16;
    private const int MaxPath = 512;
    private const int MaxListPreview = 64;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private sealed record TreeDocument(LlrpProtocolVersion ProtocolVersion, IReadOnlyDictionary<string, (object Value, Type Declared)> Roots);
    private static TreeDocument FromPlan(InventoryPlan plan) => new(plan.ProtocolVersion,
        new Dictionary<string, (object, Type)>
        {
            ["rospec"] = (plan.RoSpec, typeof(ILlrpParameter)),
            ["accessspecs"] = (plan.AccessSpecs, typeof(IReadOnlyList<ILlrpParameter>)),
        });
    private static InventoryPlan ToPlan(TreeDocument document) => new(document.ProtocolVersion,
        (ILlrpParameter)document.Roots["rospec"].Value,
        (IReadOnlyList<ILlrpParameter>)document.Roots["accessspecs"].Value);
    private static TreeDocument FromResource(LlrpProtocolVersion version, string root, object parameter) =>
        new(version, new Dictionary<string, (object, Type)> { [root] = (parameter, parameter.GetType()) });

    public static PlanTreeView ProjectResource(LlrpProtocolVersion version, string root, ILlrpParameter parameter, string? path) =>
        Project(FromResource(version, root, parameter), path);

    public static ILlrpParameter EditResource(LlrpReader reader, string root, ILlrpParameter parameter, string[] args) =>
        (ILlrpParameter)Edit(reader.Registry, FromResource(reader.NegotiatedVersion, root, parameter), args).Roots[root].Value;

    public static void EnsureResourceComplexity(LlrpProtocolVersion version, string root, ILlrpParameter parameter) =>
        EnsureComplexity(FromResource(version, root, parameter));

    public static PlanTreeView ProjectMessage(LlrpProtocolVersion version, ILlrpMessage message, string? path) =>
        Project(FromResource(version, "message", message), path);

    public static ILlrpMessage EditMessage(ILlrpCodecRegistryReader registry, LlrpProtocolVersion version, ILlrpMessage message, string[] args) =>
        (ILlrpMessage)Edit(registry, FromResource(version, "message", message), args).Roots["message"].Value;

    private sealed record RecordShape(ConstructorInfo Constructor, PropertyInfo[] Fields);
    private static RecordShape? Shape(object value)
    {
        var type = value.GetType();
        if (value is not (ILlrpParameter or ILlrpMessage) || type.Namespace?.StartsWith("LlrpNet.Protocol.", StringComparison.Ordinal) != true)
        {
            return null;
        }
        foreach (var ctor in type.GetConstructors())
        {
            var parameters = ctor.GetParameters();
            if (parameters.Length == 0)
            {
                continue;
            }
            var properties = parameters.Select(p => type.GetProperty(p.Name!, BindingFlags.Public | BindingFlags.Instance)).ToArray();
            if (properties.All(p => p is not null && p.CanRead) &&
                properties.Select(p => p!.PropertyType).SequenceEqual(parameters.Select(p => p.ParameterType)))
            {
                return new(ctor, properties.Select(p => p!).ToArray());
            }
        }
        return null;
    }

    private static Type? ElementType(Type declared) => declared.IsArray ? declared.GetElementType() :
        declared.IsGenericType && declared.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)
            ? declared.GetGenericArguments()[0] : null;

    private static bool Scalar(Type type) => type.IsEnum || Type.GetTypeCode(type) is
        TypeCode.Boolean or TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or
        TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64;

    private static string[] Segments(string path)
    {
        if (path.Length is 0 or > MaxPath)
        {
            throw new CliUsageException("Invalid or oversized Plan field path.");
        }
        var parts = path.Split('.');
        if (parts.Length > MaxDepth || parts.Any(string.IsNullOrEmpty))
        {
            throw new CliUsageException("Invalid parameter tree path.");
        }
        return parts;
    }

    private static int Index(string value, int length) =>
        int.TryParse(value, NumberStyles.None, Invariant, out int index) && index >= 0 && index < length
            ? index : throw new CliUsageException("Collection index is out of range (zero-based).");

    private static (object Value, Type Declared) Root(TreeDocument document, string name) =>
        document.Roots.TryGetValue(name, out var value) ? value : throw new CliUsageException("Unknown parameter root: " + name);

    private static (object? Value, Type Declared) Resolve(object? value, Type declared, string[] parts, int at)
    {
        if (at == parts.Length)
        {
            return (value, declared);
        }
        if (value is null)
        {
            throw new CliUsageException("Absent Plan nodes cannot be traversed.");
        }
        if (ElementType(declared) is Type element && value is IEnumerable collection)
        {
            var items = collection.Cast<object?>().ToArray();
            return Resolve(items[Index(parts[at], items.Length)], element, parts, at + 1);
        }
        var field = Shape(value)?.Fields.SingleOrDefault(p => p.Name == parts[at])
            ?? throw new CliUsageException("Unknown or opaque Plan field: " + parts[at]);
        return Resolve(field.GetValue(value), field.PropertyType, parts, at + 1);
    }

    public static PlanTreeView Project(InventoryPlan plan, string? path) => Project(FromPlan(plan), path);

    private static PlanTreeView Project(TreeDocument document, string? path)
    {
        var fields = new List<PlanTreeField>();
        bool truncated = false;
        if (path is null)
        {
            foreach (var (name, root) in document.Roots)
            {
                Walk(root.Value, root.Declared, name, 0);
            }
        }
        else
        {
            var parts = Segments(path);
            var root = Root(document, parts[0]);
            var selected = Resolve(root.Value, root.Declared, parts, 1);
            Walk(selected.Value, selected.Declared, path, parts.Length - 1);
        }
        return new(fields.ToArray(), truncated);

        void Walk(object? value, Type declared, string current, int depth)
        {
            if (fields.Count >= MaxNodes || depth >= MaxDepth || current.Length > MaxPath)
            {
                truncated = true;
                return;
            }
            if (value is null)
            {
                fields.Add(new(current, declared.Name, "absent", null, false, [], null));
                return;
            }
            Type actual = value.GetType();
            if (Scalar(actual))
            {
                fields.Add(new(current, actual.Name, actual.IsEnum ? "enum" : actual == typeof(bool) ? "boolean" : "integer",
                    Convert.ToString(value, Invariant), true, actual.IsEnum ? Enum.GetNames(actual) : [], null));
                return;
            }
            if (ElementType(declared) is Type element && value is IEnumerable collection)
            {
                var items = collection.Cast<object?>().ToArray();
                fields.Add(new(current, element.Name + "[]", "collection", null, false, [], items.Length));
                for (int i = 0; i < Math.Min(items.Length, MaxListPreview) && fields.Count < MaxNodes; i++)
                {
                    Walk(items[i], element, current + "." + i.ToString(Invariant), depth + 1);
                }
                if (items.Length > MaxListPreview || fields.Count >= MaxNodes)
                {
                    truncated = true;
                }
                return;
            }
            if (Shape(value) is RecordShape shape)
            {
                fields.Add(new(current, actual.Name, value is ILlrpMessage ? "message" : "parameter", null, false, [], shape.Fields.Length));
                foreach (var field in shape.Fields)
                {
                    Walk(field.GetValue(value), field.PropertyType, current + "." + field.Name, depth + 1);
                }
                return;
            }
            fields.Add(new(current, actual.Name, "opaque", null, false, [], null));
        }
    }

    public static InventoryPlan SetScalar(InventoryPlan plan, string path, string text) =>
        ToPlan(SetScalar(FromPlan(plan), path, text));

    private static TreeDocument SetScalar(TreeDocument document, string path, string text) =>
        Rewrite(document, path, (value, _, _) =>
        {
            if (value is null || !Scalar(value.GetType()))
            {
                throw new CliUsageException("Select an existing scalar field or scalar collection item.");
            }
            return ParseScalar(value.GetType(), text);
        });

    /// <summary>Apply one bounded ordered transaction to a local candidate. The caller validates once at the end.</summary>
    public static InventoryPlan Edit(LlrpReader reader, InventoryPlan plan, string[] args) =>
        ToPlan(Edit(reader.Registry, FromPlan(plan), args));

    private static TreeDocument Edit(ILlrpCodecRegistryReader registry, TreeDocument document, string[] args)
    {
        if (args.Length == 0 || args.Length > 160)
        {
            throw new CliUsageException("Supply one to 32 edits separated by --then.");
        }
        var groups = new List<string[]>();
        int start = 0;
        for (int i = 0; i <= args.Length; i++)
        {
            if (i != args.Length && args[i] != "--then")
            {
                continue;
            }
            if (i == start || groups.Count == 32)
            {
                throw new CliUsageException("Supply one to 32 nonempty edits separated by --then.");
            }
            groups.Add(args[start..i]);
            start = i + 1;
        }
        var candidate = document;
        foreach (var group in groups)
        {
            if (group.Length < 2)
            {
                throw new CliUsageException("Each edit requires a path.");
            }
            var source = candidate;
            string path = group[1];
            candidate = (group[0], group.Length) switch
            {
                ("set", 3) => SetScalar(source, path, group[2]),
                ("replace", 3) => Rewrite(source, path, (_, declared, _) => ParseItem(registry, source, declared, group[2])),
                ("unset", 2) => Rewrite(source, path, (_, _, nullable) => nullable ? null :
                    throw new CliUsageException("Only an optional reference field can be unset.")),
                ("insert", 4) => ChangeCollection(source, path, (items, element) =>
                {
                    if (items.Count >= 1024)
                    {
                        throw new CliUsageException("Interactive collection limit reached.");
                    }
                    items.Insert(Index(group[2], items.Count + 1), ParseItem(registry, source, element, group[3]));
                }),
                ("remove", 3) => ChangeCollection(source, path, (items, _) => items.RemoveAt(Index(group[2], items.Count))),
                ("move", 4) => ChangeCollection(source, path, (items, _) =>
                {
                    int from = Index(group[2], items.Count);
                    int to = Index(group[3], items.Count);
                    object? item = items[from];
                    items.RemoveAt(from);
                    items.Insert(to, item);
                }),
                _ => throw new CliUsageException("Expected set/replace PATH VALUE, unset PATH, insert PATH INDEX VALUE, remove PATH INDEX, or move PATH FROM TO."),
            };
            EnsureComplexity(candidate);
        }
        return candidate;
    }

    // Count expanded nodes rather than unique CLR references, so repeated subtree copies
    // cannot grow exponentially before the final wire-size check.
    internal static void EnsureComplexity(InventoryPlan plan) => EnsureComplexity(FromPlan(plan));

    private static void EnsureComplexity(TreeDocument document)
    {
        int remaining = 65536;
        foreach (var root in document.Roots.Values)
        {
            Visit(root.Value, root.Declared, 0);
        }

        void Visit(object? value, Type declared, int depth)
        {
            if (depth > 32 || --remaining < 0)
            {
                throw new CliUsageException("Plan exceeds interactive graph complexity limits.");
            }
            if (value is null)
            {
                return;
            }
            if (ElementType(declared) is Type element && value is IEnumerable list)
            {
                foreach (var item in list)
                {
                    Visit(item, element, depth + 1);
                }
            }
            else if (Shape(value) is RecordShape shape)
            {
                foreach (var field in shape.Fields)
                {
                    Visit(field.GetValue(value), field.PropertyType, depth + 1);
                }
            }
        }
    }

    private static object ParseItem(ILlrpCodecRegistryReader registry, TreeDocument source, Type declared, string text)
    {
        if (Scalar(declared))
        {
            return ParseScalar(declared, text);
        }
        if (!typeof(ILlrpParameter).IsAssignableFrom(declared))
        {
            throw new CliUsageException("Only scalar values or typed protocol parameters can be inserted or replaced.");
        }
        ILlrpParameter parameter;
        if (text.StartsWith('@'))
        {
            var parts = Segments(text[1..]);
            var root = Root(source, parts[0]);
            parameter = Resolve(root.Value, root.Declared, parts, 1).Value as ILlrpParameter
                ?? throw new CliUsageException("Copy source must be an existing protocol parameter.");
        }
        else if (text.StartsWith("hex:", StringComparison.Ordinal))
        {
            string hex = text[4..];
            if (hex.Length is < 8 or > 131070 || hex.Length % 2 != 0 || !hex.All(Uri.IsHexDigit))
            {
                throw new CliUsageException("Invalid parameter hex.");
            }
            try
            {
                var bytes = Convert.FromHexString(hex);
                var decoded = registry.DecodeParameter(source.ProtocolVersion, bytes);
                if (decoded.BytesConsumed != bytes.Length ||
                    !bytes.AsSpan().SequenceEqual(registry.EncodeParameter(source.ProtocolVersion, decoded.Parameter)))
                {
                    throw new CliUsageException("Parameter must round-trip exactly with no trailing bytes.");
                }
                parameter = decoded.Parameter;
            }
            catch (Exception ex) when (ex is ArgumentException or LlrpProtocolException or InvalidOperationException or NotSupportedException)
            {
                throw new CliUsageException("Invalid parameter for the active registry: " + ex.Message);
            }
        }
        else
        {
            throw new CliUsageException("Use @existing.path or hex:PARAMETER_BYTES for a protocol parameter.");
        }
        if (!declared.IsInstanceOfType(parameter))
        {
            throw new CliUsageException("Parameter is incompatible with the selected field or collection.");
        }
        return parameter;
    }

    private static TreeDocument ChangeCollection(TreeDocument document, string path, Action<List<object?>, Type> change) =>
        Rewrite(document, path, (value, declared, _) =>
        {
            if (ElementType(declared) is not Type element || value is not IEnumerable collection)
            {
                throw new CliUsageException("Select an existing collection.");
            }
            var items = collection.Cast<object?>().ToList();
            change(items, element);
            var next = Array.CreateInstance(element, items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                next.SetValue(items[i], i);
            }
            return next;
        });

    private static TreeDocument Rewrite(TreeDocument document, string path, Func<object?, Type, bool, object?> transform)
    {
        var parts = Segments(path);
        var root = Root(document, parts[0]);
        var changed = Replace(root.Value, root.Declared, parts, 1, false, transform)
            ?? throw new CliUsageException("Plan roots cannot be unset.");
        var roots = new Dictionary<string, (object, Type)>(document.Roots)
        {
            [parts[0]] = (changed, root.Declared),
        };
        return document with { Roots = roots };
    }

    private static object? Replace(object? value, Type declared, string[] parts, int at, bool nullable,
        Func<object?, Type, bool, object?> transform)
    {
        if (at == parts.Length)
        {
            return transform(value, declared, nullable);
        }
        if (value is null)
        {
            throw new CliUsageException("Absent Plan nodes cannot be traversed.");
        }
        if (ElementType(declared) is Type element && value is IEnumerable collection)
        {
            var items = collection.Cast<object?>().ToArray();
            int index = Index(parts[at], items.Length);
            var next = Array.CreateInstance(element, items.Length);
            for (int i = 0; i < items.Length; i++)
            {
                next.SetValue(i == index ? Replace(items[i], element, parts, at + 1, false, transform) : items[i], i);
            }
            return next;
        }
        var shape = Shape(value) ?? throw new CliUsageException("Cannot edit opaque Plan parameters.");
        int fieldIndex = Array.FindIndex(shape.Fields, p => p.Name == parts[at]);
        if (fieldIndex < 0)
        {
            throw new CliUsageException("Unknown Plan field: " + parts[at]);
        }
        var values = shape.Fields.Select(p => p.GetValue(value)).ToArray();
        var property = shape.Fields[fieldIndex];
        bool optional = !property.PropertyType.IsValueType &&
            new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable;
        values[fieldIndex] = Replace(values[fieldIndex], property.PropertyType, parts, at + 1, optional, transform);
        return shape.Constructor.Invoke(values);
    }

    private static object ParseScalar(Type type, string text)
    {
        if (type.IsEnum)
        {
            string? name = Enum.GetNames(type).FirstOrDefault(n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
            return name is not null ? Enum.Parse(type, name) :
                throw new CliUsageException("Expected a named enum value: " + string.Join(", ", Enum.GetNames(type)));
        }
        if (type == typeof(bool))
        {
            return text.ToLowerInvariant() switch
            {
                "on" or "true" => true, "off" or "false" => false,
                _ => throw new CliUsageException("Expected true/false or on/off."),
            };
        }
        try
        {
            return Convert.ChangeType(text, type, Invariant);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
        {
            throw new CliUsageException("Value does not fit " + type.Name + ".");
        }
    }
}
