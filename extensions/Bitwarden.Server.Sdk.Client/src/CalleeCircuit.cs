namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// One callee's circuit breaker, shared by every client of it in the process: after
/// <see cref="BitwardenClientOptions.BreakAfter"/> failures in a row the callee isn't called for
/// <see cref="BitwardenClientOptions.BreakFor"/>, then one call is let through as a probe, whose outcome closes the
/// circuit or opens it again.
/// </summary>
/// <remarks>
/// A failure is the callee not being there (<see cref="Transient"/>) or not answering within the call's deadline.
/// Every answer the callee gave, a refusal or a <c>500</c> included, is a success.
/// </remarks>
/// <param name="breakAfter">Failures in a row that open the circuit; 0 never opens it.</param>
/// <param name="breakFor">How long it stays open before a probe.</param>
/// <param name="time">The clock.</param>
internal sealed class CalleeCircuit(int breakAfter, TimeSpan breakFor, TimeProvider time)
{
    private readonly Lock _lock = new();
    private int _failures;

    // Changes whenever the circuit opens, closes or probes, so an outcome from before then is ignored.
    private long _generation;

    private DateTimeOffset? _openUntil;
    private bool _probing;

    /// <summary>
    /// How long the circuit stays open.
    /// </summary>
    public TimeSpan BreakFor => breakFor;

    /// <summary>
    /// Failures in a row that open it.
    /// </summary>
    public int BreakAfter => breakAfter;

    /// <summary>
    /// Whether a call may go: always while closed; once, as the probe, when an open circuit's time is up; otherwise not.
    /// </summary>
    /// <param name="entry">What the call's outcome is reported with.</param>
    public bool TryEnter(out long entry)
    {
        lock (_lock)
        {
            entry = _generation;

            if (_openUntil is not { } until)
            {
                return true;
            }

            if (_probing || time.GetUtcNow() < until)
            {
                return false;
            }

            _probing = true;
            entry = ++_generation;
            return true;
        }
    }

    /// <summary>
    /// The callee answered: a probe closes the circuit, and any other call starts the count of failures again.
    /// </summary>
    /// <param name="entry">What <see cref="TryEnter"/> gave the call.</param>
    public void Succeeded(long entry)
    {
        lock (_lock)
        {
            if (entry != _generation)
            {
                return;
            }

            _failures = 0;

            if (_probing)
            {
                _probing = false;
                _openUntil = null;
                _generation++;
            }
        }
    }

    /// <summary>
    /// The callee wasn't there: a probe's failure opens the circuit again, and enough in a row open it.
    /// </summary>
    /// <param name="entry">What <see cref="TryEnter"/> gave the call.</param>
    public void Failed(long entry)
    {
        lock (_lock)
        {
            if (breakAfter <= 0 || entry != _generation)
            {
                return;
            }

            if (_probing || ++_failures >= breakAfter)
            {
                _failures = 0;
                _probing = false;
                _openUntil = time.GetUtcNow() + breakFor;
                _generation++;
            }
        }
    }

    /// <summary>
    /// The caller gave up: says nothing about the callee, but frees the probe for the next call.
    /// </summary>
    /// <param name="entry">What <see cref="TryEnter"/> gave the call.</param>
    public void Abandoned(long entry)
    {
        lock (_lock)
        {
            if (entry == _generation)
            {
                _probing = false;
            }
        }
    }
}
