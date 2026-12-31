using System.Linq.Expressions;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender;

/// <summary>
/// The pairings of destination and message type one outbox has a route for in this build.
/// </summary>
internal static class OutboxRoutes
{
    /// <summary>
    /// <typeparamref name="TContext"/>'s routes, one per pairing of destination and message type.
    /// </summary>
    public static Dictionary<(string Destination, string MessageType), OutboxRoute> Of<TContext>(IEnumerable<OutboxRegistration> registrations) =>
        registrations
            .Where(registration => registration.Context == typeof(TContext))
            .Select(registration => registration.Route)
            .DistinctBy(route => (route.Destination, route.MessageType))
            .ToDictionary(route => (route.Destination, route.MessageType));

    /// <summary>
    /// <c>row =&gt; (row.Destination == d1 &amp;&amp; row.MessageType == t1) || ...</c>, one term per
    /// route: only a registered pairing of destination and type, never another destination's type.
    /// Built as an expression, so it becomes SQL on every engine. With <paramref name="negate"/>,
    /// the rows this build has no route for.
    /// </summary>
    public static Expression<Func<OutboxMessage, bool>> Routed(IEnumerable<(string Destination, string MessageType)> routes, bool negate = false)
    {
        // The members come from lambdas, not looked up by name, so trimming keeps them.
        Expression<Func<OutboxMessage, string>> destinationOf = row => row.Destination;
        Expression<Func<OutboxMessage, string>> messageTypeOf = row => row.MessageType;
        var row = destinationOf.Parameters[0];
        var destination = destinationOf.Body;
        var messageType = Expression.MakeMemberAccess(row, ((MemberExpression)messageTypeOf.Body).Member);
        Expression? body = null;
        foreach (var (routeDestination, routeMessageType) in routes)
        {
            var matchesRoute = Expression.AndAlso(
                Expression.Equal(destination, Expression.Constant(routeDestination)),
                Expression.Equal(messageType, Expression.Constant(routeMessageType)));
            body = body is null ? matchesRoute : Expression.OrElse(body, matchesRoute);
        }
        body ??= Expression.Constant(false);
        return Expression.Lambda<Func<OutboxMessage, bool>>(negate ? Expression.Not(body) : body, row);
    }
}
