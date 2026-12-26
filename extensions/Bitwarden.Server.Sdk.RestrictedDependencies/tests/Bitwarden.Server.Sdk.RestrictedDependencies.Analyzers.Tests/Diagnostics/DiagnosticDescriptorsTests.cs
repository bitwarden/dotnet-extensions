using System.Reflection;
using Microsoft.CodeAnalysis;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Diagnostics;

public class DiagnosticDescriptorsTests
{
    [Fact]
    public void All_ContainsEveryDeclaredDescriptor()
    {
        var declared = typeof(DiagnosticDescriptors)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(DiagnosticDescriptor))
            .Select(field => ((DiagnosticDescriptor)field.GetValue(null)!).Id);

        Assert.Equal(
            declared.OrderBy(id => id, StringComparer.Ordinal),
            DiagnosticDescriptors.All.Select(descriptor => descriptor.Id).OrderBy(id => id, StringComparer.Ordinal));
    }

    [Fact]
    public void MustRemainErrors_ExemptsOnlyTheExpiryWarningAndTheObservationChannel()
    {
        Assert.Equal(
            new[] { DiagnosticDescriptors.ExceptionExpired.Id, DiagnosticDescriptors.Observation.Id }.OrderBy(id => id, StringComparer.Ordinal),
            DiagnosticDescriptors.All
                .Select(descriptor => descriptor.Id)
                .Except(DiagnosticDescriptors.MustRemainErrors.Select(descriptor => descriptor.Id))
                .OrderBy(id => id, StringComparer.Ordinal));
    }

    [Fact]
    public void MustRemainErrors_AreAllErrorsByDefault()
    {
        Assert.All(
            DiagnosticDescriptors.MustRemainErrors,
            descriptor => Assert.Equal(DiagnosticSeverity.Error, descriptor.DefaultSeverity));
    }

    [Fact]
    public void MustRemainErrors_AreNotConfigurable()
    {
        Assert.All(
            DiagnosticDescriptors.MustRemainErrors,
            descriptor => Assert.Contains(WellKnownDiagnosticTags.NotConfigurable, descriptor.CustomTags));
    }

    [Fact]
    public void PublicIds_MatchTheDescriptors()
    {
        Assert.Equal(
            DiagnosticDescriptors.All.Select(descriptor => descriptor.Id).OrderBy(id => id, StringComparer.Ordinal),
            DiagnosticConstants.All.OrderBy(id => id, StringComparer.Ordinal));
    }

    [Fact]
    public void PublicMustRemainErrors_MatchTheDescriptors()
    {
        Assert.Equal(
            DiagnosticDescriptors.MustRemainErrors.Select(descriptor => descriptor.Id).OrderBy(id => id, StringComparer.Ordinal),
            DiagnosticConstants.MustRemainErrors.OrderBy(id => id, StringComparer.Ordinal));
    }
}
