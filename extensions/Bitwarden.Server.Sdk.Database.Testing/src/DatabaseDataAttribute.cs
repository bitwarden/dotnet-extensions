using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Runs a theory once per database provider, resolving its parameters from services that
/// <typeparamref name="TServices"/> registers against that provider's database.
/// </summary>
/// <remarks>
/// <para>
/// Databases come from <see cref="TestDatabases.LoadConfiguration"/> for the test's assembly. A
/// provider that isn't configured, or is disabled, gives a skipped row. Each row is labelled with its
/// provider.
/// </para>
/// <para>
/// A provider whose services can't be built — its container won't start, a migration fails — fails
/// its own row with that error, and the other providers' rows still run.
/// </para>
/// <para>
/// Parameters are resolved inside a scope that lasts as long as the test, so scoped services such as
/// a <c>DbContext</c> can be parameters. The services are built by
/// <see cref="TestDatabaseTarget.CreateServicesAsync{TServices}(bool)"/>, which describes what they
/// hold and when databases are migrated.
/// </para>
/// <para>
/// To avoid repeating <typeparamref name="TServices"/> on every test, name the closed attribute in a
/// global using, such as
/// <c>global using DatabaseData = Bitwarden.Server.Sdk.Database.Testing.DatabaseDataAttribute&lt;OrderTestServices&gt;;</c>,
/// and write <c>[DatabaseData]</c>.
/// </para>
/// </remarks>
/// <typeparam name="TServices">Registers the schema and anything else the tests resolve.</typeparam>
/// <example>
/// <code>
/// [Theory]
/// [DatabaseData&lt;OrderTestServices&gt;]
/// public async Task CreateAsync_StoresTheOrder(IOrderRepository orders, TestDatabase database) { ... }
///
/// [Theory]
/// [DatabaseData&lt;OrderTestServices&gt;(Isolated = true)]
/// public async Task Purge_DeletesEveryOrder(IOrderRepository orders) { ... }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DatabaseDataAttribute<TServices> : DataAttribute, IBeforeAfterTestAttribute
    where TServices : IDatabaseTestServices
{
    // xUnit fails the whole theory when building one row throws, so a provider that fails gets a row
    // carrying this trait instead, and the error is rethrown from Before for that row alone.
    internal const string FailureTrait = "DatabaseDataFailure";

    private static readonly ConcurrentDictionary<string, ExceptionDispatchInfo> s_failures = new();

    /// <summary>
    /// Whether each row gets new databases of its own, dropped when the theory finishes, instead of
    /// sharing the provider's database with every other test.
    /// </summary>
    public bool Isolated { get; set; }

    /// <inheritdoc />
    public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(
        MethodInfo testMethod,
        DisposalTracker disposalTracker)
    {
        var configuration = TestDatabases.LoadConfiguration(testMethod.DeclaringType!.Assembly);
        return GetDataAsync(TestDatabases.Get(configuration), testMethod, disposalTracker);
    }

    /// <summary>
    /// Returns <see langword="false"/>: rows hold live services and may start a container, so they're
    /// built when the theory runs rather than during discovery.
    /// </summary>
    public override bool SupportsDiscoveryEnumeration() => false;

    internal async ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetDataAsync(
        IEnumerable<TestDatabaseTarget> targets,
        MethodInfo testMethod,
        DisposalTracker disposalTracker)
    {
        var rows = new List<ITheoryDataRow>();

        foreach (var target in targets)
        {
            if (target.SkipReason is not null)
            {
                rows.Add(new TheoryDataRow { Label = target.ToString(), Skip = target.SkipReason });
                continue;
            }

            try
            {
                var services = await target.CreateServicesAsync<TServices>(Isolated);
                var scope = services.CreateAsyncScope();
                // Disposed in reverse order: the scope, then the services, which drop isolated databases.
                disposalTracker.Add(services);
                disposalTracker.Add(scope);

                var data = testMethod.GetParameters()
                    .Select(p => scope.ServiceProvider.GetRequiredService(p.ParameterType))
                    .ToArray();
                rows.Add(new TheoryDataRow(data) { Label = target.ToString() });
            }
            catch (Exception ex)
            {
                rows.Add(Failed(target, testMethod, ex));
            }
        }

        return rows;
    }

    void IBeforeAfterTestAttribute.Before(MethodInfo methodUnderTest, IXunitTest test) => ThrowIfFailed(test.Traits);

    void IBeforeAfterTestAttribute.After(MethodInfo methodUnderTest, IXunitTest test)
    {
    }

    /// <summary>
    /// Rethrows the error a failed row was built with, keeping its original stack trace, before the
    /// test method runs with the row's placeholder arguments.
    /// </summary>
    internal static void ThrowIfFailed(IReadOnlyDictionary<string, IReadOnlyCollection<string>> traits)
    {
        if (traits.TryGetValue(FailureTrait, out var ids)
            && ids.FirstOrDefault() is { } id
            && s_failures.TryRemove(id, out var failure))
        {
            failure.Throw();
        }
    }

    private static TheoryDataRow Failed(TestDatabaseTarget target, MethodInfo testMethod, Exception exception)
    {
        var id = Guid.NewGuid().ToString("N");
        s_failures[id] = ExceptionDispatchInfo.Capture(exception);

        // Never reach the test method: Before throws first.
        var placeholders = testMethod.GetParameters()
            .Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)
            .ToArray();

        return new TheoryDataRow(placeholders) { Label = target.ToString() }.WithTrait(FailureTrait, id);
    }
}
