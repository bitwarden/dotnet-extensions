using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http.Metadata;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Validates a bound model.
/// </summary>
/// <remarks>
/// Must match ASP.NET Core MVC exactly: the rules it infers, their order, its limits, and the keys and messages it
/// reports.
/// </remarks>
internal static class ModelValidation
{
    /// <summary>
    /// The maximum length of a resource's string member that declares none.
    /// </summary>
    internal const int DefaultStringMaxLength = 255;

    /// <summary>
    /// The number of failures after which validation stops.
    /// </summary>
    private const int MaxErrors = 200;

    /// <summary>
    /// The deepest level validated, counting the model itself as level one.
    /// </summary>
    private const int MaxDepth = 32;

    private static readonly ConcurrentDictionary<Type, Member[]> Members = new();

    // ValidationContext refuses a null instance.
    private static readonly object NoValue = new();

    /// <summary>
    /// Validates a model, adding what fails to <paramref name="errors"/>.
    /// </summary>
    /// <param name="model">The bound model.</param>
    /// <param name="prefix">The key it is reported under: empty for a body, <c>Data</c> for a document's resource.</param>
    /// <param name="services">The request's services.</param>
    /// <param name="errors">The list failures are added to.</param>
    /// <param name="parameter">The handler's parameter the model was bound to, or null.</param>
    public static void Validate(object model, string prefix, IServiceProvider services, List<ModelError> errors, RequestParameter? parameter = null)
    {
        Visit(model, model.GetType(), prefix, services, errors, depth: 0, visited: new HashSet<object>(ReferenceEqualityComparer.Instance),
            container: model, parameter: parameter);
    }

    /// <summary>
    /// Validates a model bound from a form or the query, keying each member by the name it is sent under.
    /// </summary>
    public static void ValidateBound(object model, IServiceProvider services, List<ModelError> errors, RequestParameter? parameter = null)
    {
        Visit(model, model.GetType(), string.Empty, services, errors, depth: 0,
            visited: new HashSet<object>(ReferenceEqualityComparer.Instance), container: model, boundNames: true, parameter: parameter);
    }

    /// <summary>
    /// Validates a value against the validation attributes on the handler's parameter it was bound to.
    /// </summary>
    /// <param name="parameter">The parameter.</param>
    /// <param name="value">The bound value, or null.</param>
    /// <param name="key">The key failures are reported under: the name the value is sent under, or empty for a body.</param>
    /// <param name="services">The request's services.</param>
    /// <param name="errors">The list failures are added to.</param>
    public static void ValidateParameter(RequestParameter parameter, object? value, string key, IServiceProvider services, List<ModelError> errors) =>
        RunDeclared(parameter.Validators, value, value ?? NoValue, parameter.DisplayName, parameter.Info.Name, key, services, errors);

    /// <summary>
    /// The name a bound member is sent under: its binding attribute's, or its own.
    /// </summary>
    public static string BoundName(PropertyInfo property)
    {
        var attributes = AttributesOf(property);

        return attributes.OfType<IFromFormMetadata>().FirstOrDefault()?.Name
            ?? attributes.OfType<IFromQueryMetadata>().FirstOrDefault()?.Name
            ?? attributes.OfType<IFromRouteMetadata>().FirstOrDefault()?.Name
            ?? attributes.OfType<IFromHeaderMetadata>().FirstOrDefault()?.Name
            ?? property.Name;
    }

    /// <summary>
    /// Orders failures as MVC's model state lists them.
    /// </summary>
    /// <remarks>
    /// Each level's own keys come before anything below them, shorter names first and then alphabetically. Failures
    /// with the same key keep their order.
    /// </remarks>
    public static IReadOnlyList<ModelError> InModelStateOrder(IReadOnlyList<ModelError> errors)
    {
        var root = new Node();

        foreach (var error in errors)
        {
            var node = root;

            foreach (var segment in Segments(error.Key))
            {
                node = node.Child(segment);
            }

            node.Errors.Add(error);
        }

        var ordered = new List<ModelError>(errors.Count);
        root.Collect(ordered);

        return ordered;
    }

    /// <summary>
    /// Validates a complex value's members, then, if they pass, its own rules.
    /// </summary>
    /// <remarks>
    /// <c>container</c> is the object the type's own attributes validate against, or null for a member's value, whose
    /// member runs them.
    /// </remarks>
    private static bool Visit(
        object model,
        Type type,
        string key,
        IServiceProvider services,
        List<ModelError> errors,
        int depth,
        HashSet<object> visited,
        object? container = null,
        bool boundNames = false,
        RequestParameter? parameter = null)
    {
        if (errors.Count >= MaxErrors)
        {
            return false;
        }

        if (!visited.Add(model))
        {
            return true;
        }

        // The model at depth 0 is level one, so what this value holds is at level depth + 2.
        var tooDeep = depth + 2 > MaxDepth;

        var errorsBefore = errors.Count;

        if (DictionaryTypes.IsDictionary(type))
        {
            foreach (var (entryKey, value) in Entries(model))
            {
                if (errors.Count >= MaxErrors)
                {
                    break;
                }

                if (value is not null && IsComplex(value.GetType()))
                {
                    if (tooDeep)
                    {
                        throw TooDeep($"{key}[{entryKey}]");
                    }

                    Visit(value, value.GetType(), $"{key}[{entryKey}]", services, errors, depth + 1, visited, container: model);
                }
            }
        }
        else if (model is IEnumerable sequence && model is not string)
        {
            var itemIndex = 0;

            foreach (var item in sequence)
            {
                if (errors.Count >= MaxErrors)
                {
                    break;
                }

                if (item is not null && IsComplex(item.GetType()))
                {
                    if (tooDeep)
                    {
                        throw TooDeep($"{key}[{itemIndex}]");
                    }

                    Visit(item, item.GetType(), $"{key}[{itemIndex}]", services, errors, depth + 1, visited, container: model);
                }

                itemIndex++;
            }
        }
        else
        {
            foreach (var member in MembersOf(type))
            {
                if (errors.Count >= MaxErrors)
                {
                    break;
                }

                var value = member.Property.GetValue(model);
                var memberName = boundNames ? BoundName(member.Property) : member.Property.Name;
                var memberKey = string.IsNullOrEmpty(key) ? memberName : $"{key}.{memberName}";
                var childrenPassed = true;

                if (tooDeep)
                {
                    throw TooDeep(memberKey);
                }

                if (value is not null && member.Complex)
                {
                    childrenPassed = Visit(value, value.GetType(), memberKey, services, errors, depth + 1, visited);
                }

                if (childrenPassed)
                {
                    RunDeclared(member.Validators, value, model, member.DisplayName, member.Property.Name, memberKey, services, errors);
                }
            }
        }

        if (errors.Count > errorsBefore)
        {
            return false;
        }

        if (parameter is not null)
        {
            ValidateParameter(parameter, model, key, services, errors);
        }

        if (container is not null)
        {
            RunOwn(model, container, type, key, services, errors, parameter);
        }

        if (model is IValidatableObject validatable)
        {
            var context = new ValidationContext(model, services, items: null)
            {
                DisplayName = parameter?.DisplayName ?? type.Name,
                MemberName = parameter?.Info.Name,
            };

            foreach (var failure in validatable.Validate(context) ?? [])
            {
                if (failure is not null)
                {
                    AddFailure(errors, key, failure, failure.MemberNames?.ToList() ?? []);
                }
            }
        }

        return errors.Count == errorsBefore;
    }

    /// <summary>
    /// Runs the validation attributes a member or parameter carries against its value.
    /// </summary>
    private static void RunDeclared(
        IReadOnlyList<ValidationAttribute> validators,
        object? value,
        object container,
        string displayName,
        string? memberName,
        string key,
        IServiceProvider services,
        List<ModelError> errors)
    {
        foreach (var validator in validators)
        {
            var context = new ValidationContext(container, services, items: null)
            {
                DisplayName = displayName,
                MemberName = memberName,
            };

            if (validator.GetValidationResult(value, context) is { } failure)
            {
                var others = failure.MemberNames?
                    .Where(name => !string.Equals(name, memberName, StringComparison.Ordinal))
                    .ToList() ?? [];

                AddFailure(errors, key, failure, others);
            }
        }
    }

    /// <summary>
    /// Runs a type's own validation attributes against the model itself, or an item in a list or dictionary.
    /// </summary>
    private static void RunOwn(
        object model, object container, Type type, string key, IServiceProvider services, List<ModelError> errors, RequestParameter? parameter)
    {
        foreach (var validator in type.GetCustomAttributes(inherit: true).OfType<ValidationAttribute>())
        {
            var context = new ValidationContext(container, services, items: null)
            {
                DisplayName = parameter?.DisplayName ?? type.Name,
                MemberName = parameter?.Info.Name,
            };

            if (validator.GetValidationResult(model, context) is { } failure)
            {
                AddFailure(errors, key, failure, failure.MemberNames?.ToList() ?? []);
            }
        }
    }

    /// <summary>
    /// Records a failure under each member it names, or under <paramref name="key"/> when it names none.
    /// </summary>
    private static void AddFailure(List<ModelError> errors, string key, ValidationResult failure, List<string> memberNames)
    {
        var message = failure.ErrorMessage ?? string.Empty;

        if (memberNames.Count == 0)
        {
            Add(errors, new ModelError(key, message));
        }

        foreach (var memberName in memberNames)
        {
            Add(errors, new ModelError(Join(key, memberName), message));
        }
    }

    /// <summary>
    /// Records a failure, unless <see cref="MaxErrors"/> have been recorded already.
    /// </summary>
    private static void Add(List<ModelError> errors, ModelError error)
    {
        if (errors.Count < MaxErrors)
        {
            errors.Add(error);
        }
    }

    private static string Join(string prefix, string name) =>
        string.IsNullOrEmpty(prefix) ? name : string.IsNullOrEmpty(name) ? prefix : $"{prefix}.{name}";

    private static Member[] MembersOf(Type type) => Members.GetOrAdd(type, Describe);

    private static Member[] Describe(Type type)
    {
        var isResource = typeof(Resource).IsAssignableFrom(type);

        // NullabilityInfoContext is not thread-safe.
        var nullability = new NullabilityInfoContext();

        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetIndexParameters().Length == 0 && property.GetMethod is { IsPublic: true })
            .Select(property => new Member(
                property,
                DisplayNameOf(property),
                ValidatorsOf(property, isResource, nullability),
                IsComplex(property.PropertyType)))
            .ToArray();
    }

    /// <summary>
    /// A member's declared and implied validators, in the order they run.
    /// </summary>
    private static ValidationAttribute[] ValidatorsOf(PropertyInfo property, bool isResource, NullabilityInfoContext nullability)
    {
        var declared = AttributesOf(property)
            .Concat(property.PropertyType.GetCustomAttributes(inherit: true))
            .OfType<ValidationAttribute>()
            .ToList();

        // MVC's implicit [Required] accepts an empty string.
        if (!property.PropertyType.IsValueType
            && !declared.OfType<RequiredAttribute>().Any()
            && nullability.Create(property).ReadState == NullabilityState.NotNull)
        {
            declared.Add(new RequiredAttribute { AllowEmptyStrings = true });
        }

        if (isResource && property.PropertyType == typeof(string))
        {
            if (!declared.Any(attribute => attribute is StringLengthAttribute or MaxLengthAttribute or EncryptedAttribute))
            {
                declared.Add(new StringLengthAttribute(DefaultStringMaxLength));
            }
        }

        return RequiredFirst(declared);
    }

    /// <summary>
    /// Orders validators as MVC runs them: <c>[Required]</c> first, wherever it is declared.
    /// </summary>
    public static ValidationAttribute[] RequiredFirst(IEnumerable<ValidationAttribute> validators) =>
        [.. validators.OrderBy(validator => validator is RequiredAttribute ? 0 : 1)];

    /// <summary>
    /// A property's attributes, with those of the property it overrides and the constructor parameter that sets it.
    /// </summary>
    public static Attribute[] AttributesOf(PropertyInfo property)
    {
        var parameter = SettingParameter(property);

        // PropertyInfo.GetCustomAttributes ignores its inherit argument.
        return
        [
            .. Attribute.GetCustomAttributes(property, inherit: true),
            .. parameter is null ? [] : Attribute.GetCustomAttributes(parameter, inherit: true),
        ];
    }

    /// <summary>
    /// The parameter of a positional record's constructor that sets the property, or null when there is none.
    /// </summary>
    private static ParameterInfo? SettingParameter(PropertyInfo property)
    {
        // A derived record's own parameter hides its base's, even though the base declares the property.
        for (var type = property.ReflectedType; type is not null; type = type.BaseType)
        {
            var parameter = type.GetConstructors() is [var constructor]
                ? constructor.GetParameters().FirstOrDefault(candidate =>
                    candidate.Name == property.Name && candidate.ParameterType == property.PropertyType)
                : null;

            if (parameter is not null)
            {
                return parameter;
            }
        }

        return null;
    }

    private static string DisplayNameOf(PropertyInfo property)
    {
        var attributes = AttributesOf(property);

        return attributes.OfType<DisplayAttribute>().FirstOrDefault()?.GetName()
            ?? attributes.OfType<DisplayNameAttribute>().FirstOrDefault()?.DisplayName
            ?? property.Name;
    }

    /// <summary>
    /// Whether a value of the type has members to validate.
    /// </summary>
    private static bool IsComplex(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        return !RequestParameters.IsSimple(underlying)
            && underlying != typeof(object)
            && underlying != typeof(Uri)
            && underlying != typeof(Type)
            && underlying != typeof(JsonElement)
            && underlying != typeof(Query)
            && underlying != typeof(JsonDocument)
            && !typeof(JsonNode).IsAssignableFrom(underlying)
            && !typeof(Stream).IsAssignableFrom(underlying)
            && !typeof(Delegate).IsAssignableFrom(underlying)
            && underlying != typeof(CancellationToken)
            && !IsDictionaryOfSimple(underlying);
    }

    private static bool IsDictionaryOfSimple(Type type)
    {
        if (!DictionaryTypes.IsDictionary(type))
        {
            return false;
        }

        var value = DictionaryTypes.ValueTypeOf(type) ?? typeof(object);
        return value == type || !IsComplex(value);
    }

    private static IEnumerable<(object? Key, object? Value)> Entries(object dictionary)
    {
        if (dictionary is IDictionary untyped)
        {
            foreach (DictionaryEntry entry in untyped)
            {
                yield return (entry.Key, entry.Value);
            }

            yield break;
        }

        foreach (var entry in (IEnumerable)dictionary)
        {
            var pair = entry.GetType();

            yield return (pair.GetProperty("Key")?.GetValue(entry), pair.GetProperty("Value")?.GetValue(entry));
        }
    }

    /// <summary>
    /// Splits a key as MVC's model state does: after each dot and before each opening bracket, skipping empty segments.
    /// </summary>
    private static List<string> Segments(string key)
    {
        var segments = new List<string>();
        var start = 0;

        // A dictionary's key is the caller's, so the number of dots and brackets in it has no limit of its own.
        for (var index = 0; index < key.Length && segments.Count < MaxDepth - 1; index++)
        {
            if (key[index] is not ('.' or '['))
            {
                continue;
            }

            if (index > start)
            {
                segments.Add(key[start..index]);
            }

            start = key[index] == '.' ? index + 1 : index;
        }

        if (start < key.Length)
        {
            segments.Add(key[start..]);
        }

        return segments;
    }

    private static InvalidOperationException TooDeep(string key) =>
        new($"Validation exceeded the maximum depth of {MaxDepth} at '{key}'. The model is nested too deeply.");

    private sealed record Member(PropertyInfo Property, string DisplayName, ValidationAttribute[] Validators, bool Complex);

    private sealed class Node
    {
        private readonly List<(string Segment, Node Node)> _children = [];

        public List<ModelError> Errors { get; } = [];

        public Node Child(string segment)
        {
            foreach (var (existing, node) in _children)
            {
                if (string.Equals(existing, segment, StringComparison.OrdinalIgnoreCase))
                {
                    return node;
                }
            }

            var created = new Node();
            var insertAt = _children.FindIndex(child => Compare(child.Segment, segment) > 0);
            _children.Insert(insertAt < 0 ? _children.Count : insertAt, (segment, created));

            return created;
        }

        public void Collect(List<ModelError> into)
        {
            var pending = new Queue<Node>([this]);

            while (pending.TryDequeue(out var node))
            {
                into.AddRange(node.Errors);

                foreach (var (_, child) in node._children)
                {
                    pending.Enqueue(child);
                }
            }
        }

        private static int Compare(string left, string right) =>
            left.Length != right.Length
                ? left.Length - right.Length
                : string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
