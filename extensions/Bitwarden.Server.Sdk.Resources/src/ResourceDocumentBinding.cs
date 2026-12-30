using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Validates a resource document and removes the members a caller may not set.
/// </summary>
/// <remarks>
/// Reports every error at the first level that fails: the document, then the resource, then its attributes.
/// </remarks>
internal static class ResourceDocumentBinding
{
    // By default, a repeated name parses and then throws ArgumentException when the object is first used.
    private static readonly JsonDocumentOptions NoRepeatedNames = new() { AllowDuplicateProperties = false };

    /// <summary>
    /// Validates and cleans a body, or returns the failure to refuse it with.
    /// </summary>
    public static DocumentFailure? TryBind(
        string body,
        JsonTypeInfo resource,
        string expectedResourceType,
        IReadOnlySet<string> readOnlyDocumentMembers,
        out JsonObject? document)
    {
        document = null;

        if (string.IsNullOrWhiteSpace(body))
        {
            return Malformed(ErrorDetails.EmptyBody);
        }

        JsonNode? root;

        try
        {
            root = JsonNode.Parse(body, documentOptions: NoRepeatedNames);
            ReadText(root);
        }
        catch (Exception malformed) when (malformed is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: the parser accepts half a surrogate pair, and reading it throws.
            return Malformed(ErrorDetails.MalformedJson);
        }

        if (root is not JsonObject rootObject)
        {
            return Unprocessable([Error(ErrorCodes.InvalidShape, ErrorTitles.InvalidShape, ErrorDetails.NotAnObject, "/")]);
        }

        foreach (var member in rootObject.Select(member => member.Key).ToArray())
        {
            if (ResourceEnvelope.IsDataInAnotherCasing(member) || readOnlyDocumentMembers.Contains(member, StringComparer.OrdinalIgnoreCase))
            {
                rootObject.Remove(member);
            }
        }

        if (Missing(rootObject, ResourceEnvelope.Data))
        {
            return Unprocessable([Required(ResourceEnvelope.Data, "/data")]);
        }

        if (rootObject[ResourceEnvelope.Data] is not JsonObject data)
        {
            return Unprocessable([WrongType(ResourceEnvelope.Data, "an object", "/data")]);
        }

        var resourceErrors = ValidateResource(data, expectedResourceType);

        if (resourceErrors.Count > 0)
        {
            return Unprocessable(resourceErrors);
        }

        var attributes = (JsonObject)data[ResourceEnvelope.Attributes]!;
        var attributeErrors = ValidateAttributes(attributes, resource);

        if (attributeErrors.Count > 0)
        {
            return Unprocessable(attributeErrors);
        }

        document = rootObject;
        return null;
    }

    /// <summary>
    /// Cleans one resource's attributes and refuses the first that is missing, of the wrong type or not permitted.
    /// </summary>
    /// <param name="attributes">A resource's <c>attributes</c>, changed in place.</param>
    /// <param name="resource">The resource type's serializer metadata.</param>
    /// <param name="at">A JSON Pointer to <paramref name="attributes"/> in the document.</param>
    /// <exception cref="ResourceContractException">An attribute breaks the resource's contract.</exception>
    internal static void RequireAttributes(JsonObject attributes, JsonTypeInfo resource, string at)
    {
        if (ValidateAttributes(attributes, resource, at) is [var first, ..])
        {
            throw new ResourceContractException(first.Detail ?? first.Title ?? string.Empty, first.Source?.Pointer ?? at);
        }
    }

    /// <summary>
    /// Drops the attributes a caller may not set or left blank, and trims the rest.
    /// </summary>
    /// <param name="attributes">A resource's <c>attributes</c>, changed in place.</param>
    /// <param name="resource">The resource type's serializer metadata.</param>
    internal static void CleanAttributes(JsonObject attributes, JsonTypeInfo resource)
    {
        var known = Known(resource);
        var members = attributes.ToArray();

        // Last to first: removing a member moves every member after it, and only kept ones are after it this way.
        for (var memberIndex = members.Length - 1; memberIndex >= 0; memberIndex--)
        {
            var member = members[memberIndex];

            if (!known.TryGetValue(member.Key, out var property) || IsReadOnly(property))
            {
                attributes.RemoveAt(memberIndex);
                continue;
            }

            var verbatim = IsVerbatim(property);

            if (verbatim ? member.Value is null || member.Value.GetValueKind() == JsonValueKind.Null : IsAbsent(member.Value))
            {
                attributes.Remove(member.Key);
                continue;
            }

            if (!verbatim && member.Value is JsonValue text && text.GetValueKind() == JsonValueKind.String)
            {
                attributes[member.Key] = text.GetValue<string>().Trim();
            }

            RemoveReadOnly(property.PropertyType, member.Value, resource.Options);
        }
    }

    /// <summary>
    /// The failure for a value of the right JSON kind that its type cannot hold, such as <c>"abc"</c> for a
    /// <see cref="Guid"/>.
    /// </summary>
    /// <param name="path">The deserializer's JSON path to the value, or null.</param>
    internal static DocumentFailure Unconvertible(string? path)
    {
        var pointer = Endpoints.RequestPointer.For(path ?? string.Empty);
        var field = pointer
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(segment => !int.TryParse(segment, out _)) ?? ResourceEnvelope.Data;

        return Unprocessable([Error(ErrorCodes.InvalidValue, ErrorTitles.InvalidValue, UnreadableValue(field), pointer)]);
    }

    /// <summary>
    /// Reads every name and string in a value, at any depth.
    /// </summary>
    /// <exception cref="ArgumentException">An object repeats a name.</exception>
    /// <exception cref="InvalidOperationException">One of them holds half a surrogate pair.</exception>
    internal static void ReadText(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject members:
                foreach (var member in members)
                {
                    ReadText(member.Value);
                }

                break;
            case JsonArray items:
                foreach (var item in items)
                {
                    ReadText(item);
                }

                break;
            case JsonValue text when text.GetValueKind() == JsonValueKind.String:
                text.GetValue<string>();
                break;
        }
    }

    /// <summary>
    /// Checks the members of the resource object itself.
    /// </summary>
    private static List<Error> ValidateResource(JsonObject data, string expectedResourceType)
    {
        var errors = new List<Error>();

        if (Missing(data, ResourceEnvelope.Type))
        {
            errors.Add(Required(ResourceEnvelope.Type, "/data/type"));
        }
        else if (data[ResourceEnvelope.Type] is not JsonValue type || type.GetValueKind() != JsonValueKind.String)
        {
            errors.Add(WrongType(ResourceEnvelope.Type, "a string", "/data/type"));
        }
        else if (!string.Equals(type.GetValue<string>(), expectedResourceType, StringComparison.Ordinal))
        {
            errors.Add(new Error
            {
                Status = StatusCodes.Status422UnprocessableEntity.ToString(),
                Code = ErrorCodes.InvalidResourceType,
                Title = ErrorTitles.InvalidResourceType,
                Detail = ErrorDetails.InvalidResourceType(expectedResourceType, type.GetValue<string>()),
                Source = new ErrorSource { Pointer = "/data/type" },
            });
        }

        if (Missing(data, ResourceEnvelope.Attributes))
        {
            errors.Add(Required(ResourceEnvelope.Attributes, "/data/attributes"));
        }
        else if (data[ResourceEnvelope.Attributes] is not JsonObject)
        {
            errors.Add(WrongType(ResourceEnvelope.Attributes, "an object", "/data/attributes"));
        }

        return errors;
    }

    /// <summary>
    /// Drops the read-only members of a nested object, at any depth and inside lists and dictionaries.
    /// </summary>
    private static void RemoveReadOnly(Type type, JsonNode? value, JsonSerializerOptions options)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;

        if (value is JsonArray items)
        {
            if (ElementType(target) is { } element)
            {
                foreach (var item in items)
                {
                    RemoveReadOnly(element, item, options);
                }
            }

            return;
        }

        if (value is JsonObject entries && DictionaryValueType(target) is { } entryType)
        {
            foreach (var entry in entries)
            {
                RemoveReadOnly(entryType, entry.Value, options);
            }

            return;
        }

        if (value is not JsonObject members || ObjectInfo(target, options) is not { } info)
        {
            return;
        }

        var comparison = NameComparison(options);
        var readOnly = info.Properties
            .Where(IsReadOnly)
            .Select(property => property.Name)
            .ToHashSet(StringComparer.FromComparison(comparison));
        var kept = members.Where(member => !readOnly.Contains(member.Key)).ToArray();

        // Refilled, not removed from one at a time: each removal moves every member after it.
        if (kept.Length < members.Count)
        {
            members.Clear();

            foreach (var member in kept)
            {
                members.Add(member);
            }
        }

        foreach (var property in info.Properties)
        {
            foreach (var sent in kept.Where(member => string.Equals(member.Key, property.Name, comparison)))
            {
                RemoveReadOnly(property.PropertyType, sent.Value, options);
            }
        }
    }

    /// <summary>
    /// Checks each attribute, dropping the ones a caller may not set.
    /// </summary>
    private static List<Error> ValidateAttributes(
        JsonObject attributes,
        JsonTypeInfo resource,
        string at = $"/{ResourceEnvelope.Data}/{ResourceEnvelope.Attributes}")
    {
        var errors = new List<Error>();

        CleanAttributes(attributes, resource);

        var known = Known(resource);

        foreach (var member in attributes.ToArray())
        {
            var property = known[member.Key];

            var (acceptable, expected) = Accepts(property.PropertyType, attributes[member.Key]);

            if (!acceptable)
            {
                errors.Add(WrongType(member.Key, expected, $"{at}/{member.Key}"));
                continue;
            }

            // PostgreSQL cannot store a null character.
            if (FirstNullCharacter(attributes[member.Key]) is { } nullCharacterAt)
            {
                errors.Add(Error(
                    ErrorCodes.InvalidValue, ErrorTitles.InvalidValue, HoldsNullCharacter(member.Key), $"{at}/{member.Key}{nullCharacterAt}"));
            }

            // The deserializer throws for an unrecognized value, so it is caught here, inside a list too.
            foreach (var (permitted, within) in UnrecognizedValues(property.PropertyType, attributes[member.Key]))
            {
                errors.Add(new Error
                {
                    Status = StatusCodes.Status422UnprocessableEntity.ToString(),
                    Code = ErrorCodes.InvalidValue,
                    Title = ErrorTitles.InvalidValue,
                    Detail = ErrorDetails.NotAPermittedValue(member.Key, permitted),
                    Source = new ErrorSource { Pointer = $"{at}/{member.Key}{within}" },
                });
            }

            // The deserializer throws for a missing required member, so it is caught here.
            errors.AddRange(MissingRequired(property.PropertyType, attributes[member.Key], resource.Options, $"{at}/{member.Key}"));
        }

        foreach (var property in resource.Properties)
        {
            if ((property.IsRequired || !property.IsSetNullable)
                && IsSettable(property)
                && !IsReadOnly(property)
                && property.Name != ResourceEnvelope.Id
                && property.Name != ResourceEnvelope.Type
                && !attributes.ContainsKey(property.Name))
            {
                errors.Add(Required(property.Name, $"{at}/{property.Name}"));
            }
        }

        return errors;
    }

    /// <summary>
    /// A pointer suffix to the first string in a value that holds a null character: empty for the value itself, or null
    /// when none does.
    /// </summary>
    private static string? FirstNullCharacter(JsonNode? value)
    {
        switch (value)
        {
            case JsonObject members:
                foreach (var member in members)
                {
                    if (FirstNullCharacter(member.Value) is { } within)
                    {
                        return $"/{EscapeForPointer(member.Key)}{within}";
                    }
                }

                return null;
            case JsonArray items:
                for (var itemIndex = 0; itemIndex < items.Count; itemIndex++)
                {
                    if (FirstNullCharacter(items[itemIndex]) is { } within)
                    {
                        return $"/{itemIndex}{within}";
                    }
                }

                return null;
            case JsonValue text when text.GetValueKind() == JsonValueKind.String && text.GetValue<string>().Contains('\0'):
                return string.Empty;
            default:
                return null;
        }
    }

    private static string EscapeForPointer(string name) => name.Replace("~", "~0").Replace("/", "~1");

    /// <summary>
    /// Every unrecognized enumerated value under a member, each with a pointer suffix: empty for a single value,
    /// or its index in a list.
    /// </summary>
    private static IEnumerable<(IReadOnlyList<string> Permitted, string At)> UnrecognizedValues(
        Type type,
        JsonNode? value)
    {
        if (value is JsonArray items)
        {
            var element = ElementType(type);

            if (element is null)
            {
                yield break;
            }

            for (var itemIndex = 0; itemIndex < items.Count; itemIndex++)
            {
                if (Unrecognized(element, items[itemIndex]) is { } permitted)
                {
                    yield return (permitted, $"/{itemIndex}");
                }
            }

            yield break;
        }

        if (Unrecognized(type, value) is { } single)
        {
            yield return (single, string.Empty);
        }
    }

    /// <summary>
    /// An error for each member that a value's type requires and the value leaves out, at any depth.
    /// </summary>
    private static IEnumerable<Error> MissingRequired(Type type, JsonNode? value, JsonSerializerOptions options, string at)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;

        if (value is JsonArray items)
        {
            if (ElementType(target) is not { } element)
            {
                yield break;
            }

            for (var itemIndex = 0; itemIndex < items.Count; itemIndex++)
            {
                foreach (var error in MissingRequired(element, items[itemIndex], options, $"{at}/{itemIndex}"))
                {
                    yield return error;
                }
            }

            yield break;
        }

        if (value is not JsonObject members || ObjectInfo(target, options) is not { } info)
        {
            yield break;
        }

        var comparison = NameComparison(options);

        foreach (var property in info.Properties)
        {
            var sent = members.FirstOrDefault(member => string.Equals(member.Key, property.Name, comparison));

            if (sent.Key is null)
            {
                if (property.IsRequired)
                {
                    yield return Required(property.Name, $"{at}/{property.Name}");
                }

                continue;
            }

            foreach (var error in MissingRequired(property.PropertyType, sent.Value, options, $"{at}/{property.Name}"))
            {
                yield return error;
            }
        }
    }

    /// <summary>
    /// The serializer's metadata for a type written as an object with members of its own, or null.
    /// </summary>
    private static JsonTypeInfo? ObjectInfo(Type type, JsonSerializerOptions options)
    {
        if (IsDictionary(type) || type == typeof(JsonElement) || typeof(JsonNode).IsAssignableFrom(type))
        {
            return null;
        }

        var info = options.GetTypeInfo(type);

        return info.Kind == JsonTypeInfoKind.Object ? info : null;
    }

    private static StringComparison NameComparison(JsonSerializerOptions options) =>
        options.PropertyNameCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// A sequence type's element type, or null if it is not a sequence.
    /// </summary>
    private static Type? ElementType(Type type)
    {
        if (type.IsArray)
        {
            return type.GetElementType();
        }

        return type.IsGenericType && type.GetGenericArguments().Length == 1
            ? type.GetGenericArguments()[0]
            : null;
    }

    /// <summary>
    /// A generic dictionary type's value type, or null if it is not one.
    /// </summary>
    private static Type? DictionaryValueType(Type type) =>
        type.GetInterfaces().Append(type)
            .FirstOrDefault(candidate => candidate.IsGenericType && IsDictionaryDefinition(candidate.GetGenericTypeDefinition()))
            ?.GetGenericArguments()[1];

    /// <summary>
    /// The permitted values, when a value is not one of them; otherwise null.
    /// </summary>
    private static IReadOnlyList<string>? Unrecognized(Type type, JsonNode? value)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;

        if (!target.IsEnum || value is not JsonValue text || text.GetValueKind() != JsonValueKind.String)
        {
            return null;
        }

        return EnumValues.Recognises(target, text.GetValue<string>())
            ? null
            : EnumValues.Of(target);
    }

    private static Dictionary<string, JsonPropertyInfo> Known(JsonTypeInfo resource) =>
        resource.Properties.ToDictionary(property => property.Name, StringComparer.Ordinal);

    /// <summary>
    /// Returns true when the deserializer sets the property itself or passes it to the constructor.
    /// </summary>
    private static bool IsSettable(JsonPropertyInfo property) =>
        property.Set is not null || property.AssociatedParameter is not null;

    private static bool IsReadOnly(JsonPropertyInfo property) =>
        property.AttributeProvider?.GetCustomAttributes(typeof(ReadOnlyAttribute), inherit: true).Length > 0;

    private static bool IsVerbatim(JsonPropertyInfo property) =>
        property.AttributeProvider?.GetCustomAttributes(typeof(VerbatimAttribute), inherit: true).Length > 0;

    /// <summary>
    /// A member is absent if it is missing, null, or an empty or blank string.
    /// </summary>
    private static bool IsAbsent(JsonNode? value) =>
        value is null
        || value.GetValueKind() == JsonValueKind.Null
        || (value is JsonValue text
            && text.GetValueKind() == JsonValueKind.String
            && string.IsNullOrWhiteSpace(text.GetValue<string>()));

    private static bool Missing(JsonObject container, string member) =>
        !container.TryGetPropertyValue(member, out var value) || IsAbsent(value);

    /// <summary>
    /// Returns true when a JSON value can become the given type, with the type's name for an error message.
    /// </summary>
    private static (bool Acceptable, string Expected) Accepts(Type type, JsonNode? value)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        var kind = value?.GetValueKind() ?? JsonValueKind.Null;

        if (target == typeof(object) || target == typeof(JsonElement) || typeof(JsonNode).IsAssignableFrom(target))
        {
            return (true, "any JSON value");
        }

        if (target == typeof(bool))
        {
            return (kind is JsonValueKind.True or JsonValueKind.False, "a boolean");
        }

        if (target.IsEnum || target == typeof(string) || target == typeof(Guid)
            || target == typeof(DateTimeOffset) || target == typeof(DateTime) || target == typeof(TimeSpan)
            || target == typeof(DateOnly) || target == typeof(TimeOnly) || target == typeof(Uri)
            || target == typeof(Version) || target == typeof(char) || target == typeof(byte[]))
        {
            return (kind == JsonValueKind.String, "a string");
        }

        if (target.IsPrimitive || target == typeof(decimal) || target == typeof(Half)
            || target == typeof(Int128) || target == typeof(UInt128))
        {
            return (kind == JsonValueKind.Number, "a number");
        }

        // Before the sequence check, because a dictionary is a sequence too.
        if (IsDictionary(target))
        {
            return (kind == JsonValueKind.Object, "an object");
        }

        if (typeof(IEnumerable).IsAssignableFrom(target))
        {
            return (kind == JsonValueKind.Array, "an array");
        }

        return (kind == JsonValueKind.Object, "an object");
    }

    private static bool IsDictionary(Type type) =>
        typeof(System.Collections.IDictionary).IsAssignableFrom(type)
        || type.GetInterfaces().Append(type).Any(candidate =>
            candidate.IsGenericType && IsDictionaryDefinition(candidate.GetGenericTypeDefinition()));

    private static bool IsDictionaryDefinition(Type definition) =>
        definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>);

    /// <summary>
    /// Detail for a value of the right JSON kind that the member's type cannot hold.
    /// </summary>
    private static string UnreadableValue(string field) => $"The '{field}' field has an invalid value.";

    private static string HoldsNullCharacter(string field) => $"The '{field}' field must not contain a null character.";

    private static DocumentFailure Malformed(string detail) =>
        new(StatusCodes.Status400BadRequest,
            [Error(ErrorCodes.MalformedJson, ErrorTitles.MalformedJson, detail, "/", StatusCodes.Status400BadRequest)]);

    private static DocumentFailure Unprocessable(IReadOnlyList<Error> errors) =>
        new(StatusCodes.Status422UnprocessableEntity, errors);

    private static Error Required(string field, string pointer) =>
        Error(ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, ErrorDetails.FieldRequired(field), pointer);

    private static Error WrongType(string field, string expected, string pointer) =>
        Error(ErrorCodes.InvalidType, ErrorTitles.InvalidType, ErrorDetails.InvalidType(field, expected), pointer);

    private static Error Error(string code, string title, string detail, string pointer, int status = StatusCodes.Status422UnprocessableEntity) =>
        new()
        {
            Status = status.ToString(),
            Code = code,
            Title = title,
            Detail = detail,
            Source = new ErrorSource { Pointer = pointer },
        };
}
