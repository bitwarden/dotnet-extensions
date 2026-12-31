using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Which entity property each sortable or filterable resource field is stored as.
/// </summary>
/// <remarks>
/// Every field of a resource is resolved against an entity at once, and a failure names each one that
/// reaches no property.
/// </remarks>
internal static class StoredFields
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, string>> Filterable = new();
    private static readonly ConcurrentDictionary<(Type Resource, Type Entity, string Kind), IReadOnlyDictionary<string, PropertyInfo>> Resolved = new();

    /// <summary>
    /// The sortable fields of a resource, resolved to the entity's properties.
    /// </summary>
    public static IReadOnlyDictionary<string, PropertyInfo> SortableOn(Type resource, Type entity) =>
        Resolved.GetOrAdd((resource, entity, "sortable"), key => Resolve(
            key.Resource,
            key.Entity,
            SortableFields.Of(key.Resource).ToDictionary(field => field.Name, field => field.Stored, StringComparer.OrdinalIgnoreCase),
            "sortable",
            "Sortable"));

    /// <summary>
    /// The filterable fields of a resource, resolved to the entity's properties.
    /// </summary>
    public static IReadOnlyDictionary<string, PropertyInfo> FilterableOn(Type resource, Type entity) =>
        Resolved.GetOrAdd((resource, entity, "filterable"), key => Resolve(
            key.Resource,
            key.Entity,
            FilterableOf(key.Resource),
            "filterable",
            "Filterable"));

    /// <summary>
    /// The published names of a resource's filterable fields, and what each is stored as.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FilterableOf(Type resource) => Filterable.GetOrAdd(resource, ReadFilterable);

    /// <summary>
    /// A property of the entity by name, as the convention finds it: the same name, any case.
    /// </summary>
    public static PropertyInfo? Named(Type entity, string name) =>
        entity.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

    /// <summary>
    /// The entity property a field of a sort or a query is stored as.
    /// </summary>
    /// <remarks>
    /// By name only when <paramref name="declared"/> is null.
    /// </remarks>
    /// <param name="declared">The resource's fields resolved to the entity's properties, or null for a sort or query built by hand.</param>
    /// <param name="entity">The row being sorted or filtered.</param>
    /// <param name="field">The field the sort or query names.</param>
    /// <param name="undeclared">The message when the resource does not declare the field.</param>
    /// <param name="unnamed">The message when the entity has no property of the field's name.</param>
    /// <returns>The property the field is stored as.</returns>
    /// <exception cref="InvalidOperationException">The field resolves to no property.</exception>
    public static PropertyInfo Property(
        IReadOnlyDictionary<string, PropertyInfo>? declared,
        Type entity,
        string field,
        Func<string> undeclared,
        Func<string> unnamed)
    {
        if (declared is not null)
        {
            return declared.TryGetValue(field, out var property)
                ? property
                : throw new InvalidOperationException(undeclared());
        }

        return Named(entity, field) ?? throw new InvalidOperationException(unnamed());
    }

    /// <summary>
    /// The name a caller sends: an explicit JSON name, or the property's in camelCase.
    /// </summary>
    public static string Published(PropertyInfo property) =>
        property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
        ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);

    /// <summary>
    /// Whether the serializer ever writes the property.
    /// </summary>
    public static bool IsPublished(PropertyInfo property) =>
        property.GetCustomAttribute<JsonIgnoreAttribute>(inherit: true)?.Condition
            is not (JsonIgnoreCondition.Always or JsonIgnoreCondition.WhenWriting);

    /// <summary>
    /// Refuses a sortable or filterable property that the serializer never writes.
    /// </summary>
    /// <param name="resource">The resource.</param>
    /// <param name="property">The property it declares.</param>
    /// <param name="kind">What it is declared as: <c>sortable</c> or <c>filterable</c>.</param>
    /// <exception cref="InvalidOperationException">The property is not published.</exception>
    private static void RequirePublished(Type resource, PropertyInfo property, string kind)
    {
        if (!IsPublished(property))
        {
            throw new InvalidOperationException(
                $"'{resource.Name}' declares '{property.Name}' {kind}, but [JsonIgnore] keeps it out of the resource.");
        }
    }

    /// <summary>
    /// Each property a resource declares sortable or filterable, with the attribute that declares it.
    /// </summary>
    /// <typeparam name="TAttribute">The attribute: <see cref="SortableAttribute"/> or <see cref="FilterableAttribute"/>.</typeparam>
    /// <param name="resource">The resource.</param>
    /// <param name="kind">What the attribute declares: <c>sortable</c> or <c>filterable</c>.</param>
    /// <param name="named">Reads the property an attribute names, or null when it names none.</param>
    /// <returns>The properties marked themselves, then those the resource names.</returns>
    /// <exception cref="InvalidOperationException">
    /// A property names a field, the resource names none or one it does not have, or a declared property is
    /// not published.
    /// </exception>
    public static IReadOnlyList<(PropertyInfo Property, TAttribute Attribute)> Declared<TAttribute>(
        Type resource,
        string kind,
        Func<TAttribute, string?> named)
        where TAttribute : Attribute
    {
        var attribute = char.ToUpperInvariant(kind[0]) + kind[1..];
        var properties = resource
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(property => property.Name, StringComparer.Ordinal);
        var declarations = new List<(PropertyInfo, TAttribute)>();

        foreach (var property in properties.Values)
        {
            foreach (var declared in property.GetCustomAttributes<TAttribute>())
            {
                if (named(declared) is { } field)
                {
                    throw new InvalidOperationException(
                        $"'{resource.Name}.{property.Name}' is marked [{attribute}(\"{field}\")]. "
                        + $"A property marks itself {kind}; only the resource may name a field.");
                }

                RequirePublished(resource, property, kind);
                declarations.Add((property, declared));
            }
        }

        foreach (var declared in resource.GetCustomAttributes<TAttribute>())
        {
            if (named(declared) is not { } field)
            {
                throw new InvalidOperationException(
                    $"'{resource.Name}' is marked [{attribute}] without naming a field. On a resource "
                    + $"the attribute names an inherited property, as in [{attribute}(nameof(CreatedAt))].");
            }

            if (!properties.TryGetValue(field, out var property))
            {
                throw new InvalidOperationException(
                    $"'{resource.Name}' is marked [{attribute}(\"{field}\")], but has no such property.");
            }

            RequirePublished(resource, property, kind);
            declarations.Add((property, declared));
        }

        return declarations;
    }

    private static Dictionary<string, PropertyInfo> Resolve(
        Type resource,
        Type entity,
        IReadOnlyDictionary<string, string> fields,
        string kind,
        string attribute)
    {
        var resolved = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();

        foreach (var (published, stored) in fields)
        {
            if (Named(entity, stored) is { } property)
            {
                resolved[published] = property;
            }
            else
            {
                missing.Add($"'{published}' (looked for '{entity.Name}.{stored}')");
            }
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"'{resource.Name}' declares {kind} fields that '{entity.Name}' has no property for: "
                + $"{string.Join(", ", missing)}. Where a field is stored under another name, say so on "
                + $"the resource: [{attribute}(MappedTo = nameof({entity.Name}.ThePropertyName))].");
        }

        if (resolved.FirstOrDefault(field => IsCollection(field.Value.PropertyType)) is { Key: { } collection })
        {
            throw new InvalidOperationException(
                $"'{resource.Name}' declares '{collection}' {kind}, but '{entity.Name}' stores it as a collection.");
        }

        return resolved;
    }

    private static bool IsCollection(Type type) =>
        type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type);

    private static IReadOnlyDictionary<string, string> ReadFilterable(Type resource)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (property, declared) in Declared<FilterableAttribute>(resource, "filterable", declared => declared.Field))
        {
            if (!fields.TryAdd(Published(property), declared.MappedTo ?? property.Name))
            {
                throw new InvalidOperationException(
                    $"'{resource.Name}' declares '{Published(property)}' filterable more than once.");
            }
        }

        return fields;
    }
}
