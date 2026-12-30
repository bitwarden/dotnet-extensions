using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// Refuses a call to a callee whose circuit is open (<see cref="CalleeCircuit"/>) with a
/// <see cref="ServiceUnavailableException"/>, and reports each attempt's outcome to the circuit.
/// </summary>
/// <remarks>
/// Must be the innermost handler: it counts each attempt, and never a failure to obtain the call's tokens.
/// </remarks>
/// <param name="service">The callee, as its client registers it.</param>
/// <param name="circuit">The callee's circuit.</param>
internal sealed class CircuitBreakerHandler(string service, CalleeCircuit circuit) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!circuit.TryEnter(out var entry))
        {
            throw new ServiceUnavailableException(
                service,
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"failed {circuit.BreakAfter} calls in a row and is not called again for up to {circuit.BreakFor.TotalSeconds:0.###} seconds"));
        }

        HttpResponseMessage response;

        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException failure) when (Transient.Is(failure))
        {
            circuit.Failed(entry);
            throw;
        }
        catch (OperationCanceledException) when (ServiceFaultHandler.DeadlinePassed(request))
        {
            circuit.Failed(entry);
            throw;
        }
        catch
        {
            circuit.Abandoned(entry);
            throw;
        }

        if (Transient.Is(response))
        {
            circuit.Failed(entry);
        }
        else
        {
            circuit.Succeeded(entry);
        }

        return response;
    }
}
