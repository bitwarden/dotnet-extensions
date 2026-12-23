using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Checks a bulk or search request before its handler runs.
/// </summary>
internal static class BulkChecks
{
    /// <summary>
    /// The most resources a request may name or carry.
    /// </summary>
    public const int MaxResources = 1000;

    internal const string AtomicParameter = "atomic";

    /// <summary>
    /// Whether the standard filter checks a request's filter expression on the operation.
    /// </summary>
    /// <param name="operation">The operation's standard attribute, if it has one.</param>
    public static bool ChecksFilter([NotNullWhen(true)] IStandardOperation? operation) =>
        operation is StandardSearchAttribute or IBulkOperation;

    /// <summary>
    /// Checks one argument, if it is a bulk or search request, and records the atomicity granted on it.
    /// </summary>
    /// <param name="argument">The argument.</param>
    /// <param name="supports">The atomicity modes the operation offers.</param>
    /// <param name="targeting">How the operation lets resources be named.</param>
    /// <param name="query">The request's query, for <c>atomic</c>.</param>
    /// <exception cref="InvalidRequestException">The operation does not accept the request.</exception>
    /// <exception cref="InvalidQueryException"><c>atomic</c> is neither <c>true</c> nor <c>false</c>.</exception>
    public static void Check(object? argument, Atomicity supports, Targeting targeting, IQueryCollection query)
    {
        if (argument is null || !BulkBodies.Contains(argument.GetType()))
        {
            return;
        }

        Targeted(argument, targeting);
        Counted(argument, "Ids", "/ids");
        Counted(argument, "Data", "/data");

        if (Expression(argument) is { } filtered)
        {
            ResourceFields.Require(filtered.Query, filtered.Resource);
        }

        Atomically(argument, Wanted(query, supports), supports);
        Corresponding(argument);
    }

    /// <summary>
    /// The atomicity modes and the targeting an operation offers, or the defaults when it carries no bulk attribute.
    /// </summary>
    /// <param name="metadata">The operation's attributes.</param>
    public static (Atomicity Supports, Targeting Targeting) Declared(IEnumerable<object> metadata) =>
        metadata.OfType<IBulkOperation>().FirstOrDefault() is { } bulk
            ? (bulk.Supports, bulk.Targeting)
            : (Atomicity.AllOrNothing, Targeting.Either);

    /// <summary>
    /// Refuses a request that does not name its resources exactly one way the operation accepts.
    /// </summary>
    private static void Targeted(object argument, Targeting accepted)
    {
        if (!BulkBodies.ChoosesTargeting(argument.GetType()))
        {
            return;
        }

        var named = Member(argument, "Ids") is not null;
        var described = Member(argument, "Filter") is not null;

        if (named && described)
        {
            throw new InvalidRequestException(
                "Name the resources with 'ids' or describe them with 'filter', not both. They "
                + "differ in what happens to a resource that is not there, so a request "
                + "carrying both has not said which answer it wants.",
                "/ids");
        }

        if (!named && !described)
        {
            throw new InvalidRequestException(
                accepted switch
                {
                    Targeting.Ids => "Name the resources to act on with 'ids'.",
                    Targeting.Filter => "Describe the resources to act on with 'filter'.",
                    _ => "Name the resources with 'ids' or describe them with 'filter'.",
                },
                "/ids");
        }

        if (named && !accepted.HasFlag(Targeting.Ids))
        {
            throw new InvalidRequestException(
                "This operation does not accept 'ids'. Describe the resources with 'filter'.",
                "/ids");
        }

        if (described && !accepted.HasFlag(Targeting.Filter))
        {
            throw new InvalidRequestException(
                "This operation does not accept 'filter'. Name the resources with 'ids'.",
                "/filter");
        }
    }

    /// <summary>
    /// Refuses a list of more than <see cref="MaxResources"/>.
    /// </summary>
    private static void Counted(object argument, string member, string pointer)
    {
        if (Member(argument, member) is ICollection { Count: > MaxResources })
        {
            throw new InvalidRequestException($"A bulk request may name or carry at most {MaxResources} resources.", pointer);
        }
    }

    /// <summary>
    /// The atomicity the request asks for in <c>atomic</c>, or the operation's default.
    /// </summary>
    private static Atomicity Wanted(IQueryCollection query, Atomicity supported)
    {
        if (!query.TryGetValue(AtomicParameter, out var values))
        {
            return supported.HasFlag(Atomicity.AllOrNothing)
                ? Atomicity.AllOrNothing
                : Atomicity.BestEffort;
        }

        var value = values.ToString();

        // bool.TryParse accepts surrounding whitespace.
        if (value.Any(char.IsWhiteSpace) || !bool.TryParse(value, out var atomic))
        {
            throw new InvalidQueryException(
                AtomicParameter, value, "must be 'true' for all-or-nothing or 'false' for best-effort");
        }

        return atomic ? Atomicity.AllOrNothing : Atomicity.BestEffort;
    }

    /// <summary>
    /// Refuses a body for each resource unless the request names as many <c>ids</c>.
    /// </summary>
    private static void Corresponding(object argument)
    {
        if (Member(argument, "Data") is not { } data)
        {
            return;
        }

        if (Member(data, nameof(BulkInput<object>.Each)) is not ICollection bodies)
        {
            return;
        }

        if (Member(argument, "Ids") is not ICollection ids)
        {
            throw new InvalidRequestException(
                "A body for each resource goes with 'ids'. A filter names a set this service "
                + "works out, so there is no order for the bodies to follow.",
                "/data");
        }

        if (bodies.Count != ids.Count)
        {
            throw new InvalidRequestException(
                $"{ids.Count} resources were named and {bodies.Count} bodies were sent. Each body "
                + "is for the resource in the same position, so there must be one of each.",
                "/data");
        }
    }

    /// <summary>
    /// Refuses a mode the operation does not offer, and records the mode on the document.
    /// </summary>
    private static void Atomically(object argument, Atomicity wanted, Atomicity supported)
    {
        if (!supported.HasFlag(wanted))
        {
            throw wanted == Atomicity.BestEffort
                ? new InvalidQueryException(AtomicParameter, "false", "must be 'true' on this operation, which is all-or-nothing")
                : new InvalidQueryException(AtomicParameter, "true", "must be 'false' on this operation, which is best-effort");
        }

        argument.GetType()
            .GetProperty(nameof(BulkDelete<Resource>.Atomicity))
            ?.SetValue(argument, wanted);
    }

    /// <summary>
    /// The request's filter expression and the resource it filters, or null when it has none.
    /// </summary>
    private static (Query Query, Type Resource)? Expression(object argument) =>
        Member(argument, "Filter") is Query query
            ? (query, argument.GetType().GetGenericArguments()[0])
            : null;

    /// <summary>
    /// The value of a public property, or null when the object has no such property.
    /// </summary>
    private static object? Member(object target, string name) => target.GetType().GetProperty(name)?.GetValue(target);
}
