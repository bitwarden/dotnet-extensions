namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Diagnostics;

public class ObservationDiagnosticFactoryTests(ObserveModeRunFixture run) : IClassFixture<ObserveModeRunFixture>
{
    [Fact]
    public void ObserveMode_EmitsOneRowPerUse_AndEnforcesNothing()
    {
        var diagnostics = run.Diagnostics;

        Assert.Empty(diagnostics.Where(d => d.Id != DiagnosticDescriptors.Observation.Id));

        var usages = ToolHost.ObservationRows(diagnostics, ObservationConstants.UsageRow);
        Assert.Collection(usages,
            row =>
            {
                Assert.Equal(SampleProjectFixture.Type, row[ObservationConstants.Type]);
                Assert.Equal("injection", row[ObservationConstants.UsageKind]);
                Assert.Null(row[ObservationConstants.Member]);
                Assert.Equal(SampleProjectFixture.ConsumerSite, row[ObservationConstants.Site]);
                Assert.Equal("1", row[ObservationConstants.Count]);
                Assert.Equal("src/Api/Consumer.cs", row[ObservationConstants.File]);
                Assert.Equal("false", row[ObservationConstants.Excepted]);
            },
            row =>
            {
                Assert.Equal("member", row[ObservationConstants.UsageKind]);
                Assert.Equal(SampleProjectFixture.GatedMember, row[ObservationConstants.Member]);
                Assert.Equal(SampleProjectFixture.ConsumerSite, row[ObservationConstants.Site]);
            });
    }

    [Fact]
    public void ObserveMode_EmitsTheSealedMemberSetAndTheOwner()
    {
        var diagnostics = run.Diagnostics;

        Assert.Equal(
            SampleProjectFixture.DeclaredMembers.OrderBy(m => m, StringComparer.Ordinal),
            ToolHost.ObservationRows(diagnostics, ObservationConstants.DeclaredMemberRow).Select(r => r[ObservationConstants.Member]));

        var row = Assert.Single(ToolHost.ObservationRows(diagnostics, ObservationConstants.RestrictedTypeRow));
        Assert.Equal(SampleProjectFixture.Type, row[ObservationConstants.Type]);
        Assert.Equal("PM-1", row[ObservationConstants.Tracking]);
        Assert.Equal("unowned", row[ObservationConstants.Owner]);
    }

    [Fact]
    public async Task ObserveMode_ReportsAnExceptedUseSeparately_AndKeepsItOutOfTheBudget()
    {
        var excepted = SampleProjectFixture.MinimalConsumer.Replace(
            "public class Consumer",
            """
            [Bitwarden.Server.Sdk.RestrictedDependencies.RestrictedDependencyException(typeof(IUserService),
                Owner = "team-billing", Reason = "PM-12345", Expires = "2099-12-31")]
            public class Consumer
            """);

        var diagnostics = await ToolHost.RunAsync(observe: true, enableObservations: true, consumer: excepted);

        // A class-level exception covers injection, locator, concrete and escape uses inside the
        // class. A member use needs an exception on the member itself, so it stays in the budget.
        var usages = ToolHost.ObservationRows(diagnostics, ObservationConstants.UsageRow);
        Assert.Equal("true", ToolHost.SingleUsageOfKind(usages, "injection")[ObservationConstants.Excepted]);
        Assert.Equal("false", ToolHost.SingleUsageOfKind(usages, "member")[ObservationConstants.Excepted]);

        var exception = Assert.Single(ToolHost.ObservationRows(diagnostics, ObservationConstants.ExceptionRow));
        Assert.Equal(SampleProjectFixture.Type, exception[ObservationConstants.Type]);
        Assert.Equal("team-billing", exception[ObservationConstants.Owner]);
        Assert.Equal("PM-12345", exception[ObservationConstants.Reason]);
        Assert.Equal("2099-12-31", exception[ObservationConstants.Expires]);
        Assert.Equal("true", exception[ObservationConstants.Valid]);
        Assert.Equal("false", exception[ObservationConstants.Expired]);
    }

    [Fact]
    public async Task ObserveMode_MarksATrackedOnlyMemberUse()
    {
        var consumer = SampleProjectFixture.ConsumerWithOpenBody + """
                public Guid? Run(User user) => _userService.GetProperUserId(new Principal());
            }
            """;

        var diagnostics = await ToolHost.RunAsync(observe: true, enableObservations: true, consumer: consumer);

        var usages = ToolHost.ObservationRows(diagnostics, ObservationConstants.UsageRow);
        Assert.Equal("true", ToolHost.SingleUsageOfKind(usages, "member")[ObservationConstants.Tracked]);
        Assert.Equal("false", ToolHost.SingleUsageOfKind(usages, "injection")[ObservationConstants.Tracked]);
    }
}
