namespace Madarik.Infrastructure.Resilience;

public sealed class ExternalServiceCircuitBreaker
{
    private readonly int _failureThreshold;
    private readonly TimeSpan _openDuration;
    private int _consecutiveFailures;
    private DateTime _circuitOpenedUntilUtc = DateTime.MinValue;
    private readonly object _syncLock = new();

    private readonly TimeProvider _clock;

    public ExternalServiceCircuitBreaker(int failureThreshold = 3, int breakDurationSeconds = 60, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _failureThreshold = Math.Max(1, failureThreshold);
        _openDuration = TimeSpan.FromSeconds(Math.Max(5, breakDurationSeconds));
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    public bool IsCircuitOpen
    {
        get
        {
            lock (_syncLock)
            {
                return Now < _circuitOpenedUntilUtc;
            }
        }
    }

    /// <param name="isServiceFault">
    /// Which exceptions say the service is unhealthy (default: all). Others (for example one recipient refused) mean the
    /// service answered, so they reset the count instead of opening the circuit.
    /// </param>
    public async Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default, Func<Exception, bool>? isServiceFault = null)
    {
        lock (_syncLock)
        {
            if (Now < _circuitOpenedUntilUtc)
            {
                throw new CircuitOpenException(_circuitOpenedUntilUtc);
            }
        }

        try
        {
            await operation(ct);

            lock (_syncLock)
            {
                _consecutiveFailures = 0;
                _circuitOpenedUntilUtc = DateTime.MinValue;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && isServiceFault is not null && !isServiceFault(ex))
        {
            lock (_syncLock)
            {
                _consecutiveFailures = 0;
            }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Cancellation (shutdown, aborted request) says nothing about the remote service's health.
            lock (_syncLock)
            {
                _consecutiveFailures++;
                if (_consecutiveFailures >= _failureThreshold)
                {
                    _circuitOpenedUntilUtc = Now.Add(_openDuration);
                }
            }
            throw;
        }
    }
}

/// <summary>Thrown without calling the service while the circuit is open; callers can wait instead of counting a failure.</summary>
public sealed class CircuitOpenException(DateTime openUntilUtc)
    : InvalidOperationException($"Circuit Breaker is OPEN until {openUntilUtc:HH:mm:ss} UTC to protect server threads.")
{
    public DateTime OpenUntilUtc { get; } = openUntilUtc;
}
