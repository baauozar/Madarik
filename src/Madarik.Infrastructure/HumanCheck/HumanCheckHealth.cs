namespace Madarik.Infrastructure.HumanCheck;

/// <summary>
/// The last thing the verifier learned about Cloudflare, read by <see cref="HumanCheckHealthCheck"/>: an outage (or a
/// refused secret key) keeps /health/ready Degraded until a verification gets an ordinary answer again. Per server,
/// in memory. Singleton.
/// </summary>
public sealed class HumanCheckHealth
{
    private readonly Lock _gate = new();
    private HumanCheckHealthState _state = HumanCheckHealthState.Reachable;
    private DateTimeOffset? _since;

    public (HumanCheckHealthState State, DateTimeOffset? Since) Current
    {
        get
        {
            lock (_gate)
                return (_state, _since);
        }
    }

    /// <summary>Cloudflare answered (pass or ordinary refusal).</summary>
    public void Answered() => Set(HumanCheckHealthState.Reachable, null);

    /// <summary>Timeout, connection failure, 5xx or <c>internal-error</c>.</summary>
    public void Unreachable(DateTimeOffset at) => Set(HumanCheckHealthState.Unreachable, at);

    /// <summary>Cloudflare refused the secret key: every checked form is refused until it is fixed.</summary>
    public void SecretRefused(DateTimeOffset at) => Set(HumanCheckHealthState.SecretRefused, at);

    private void Set(HumanCheckHealthState state, DateTimeOffset? at)
    {
        lock (_gate)
        {
            if (state == _state)
                return; // keep the time the problem started
            _state = state;
            _since = at;
        }
    }
}

public enum HumanCheckHealthState
{
    Reachable,
    Unreachable,
    SecretRefused
}
