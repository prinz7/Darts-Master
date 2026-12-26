using System.Security.Cryptography;
using System.Text;
using DartsMaster.Application.Net;

namespace DartsMaster.Server;

/// <summary>Manages the single valid pairing code: usable once, ten minutes, at most five failed attempts.</summary>
public sealed class PairingDesk(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private const int MaxFailures = 5;

    private readonly Lock _lock = new();
    private PairingCode? _code;
    private DateTimeOffset _expiresAt;
    private int _failures;

    /// <summary>Creates a new code. Any earlier one becomes invalid.</summary>
    public (PairingCode Code, DateTimeOffset ExpiresAt) Open(byte[] fingerprint)
    {
        lock (_lock)
        {
            _code = PairingCode.Create(fingerprint);
            _expiresAt = clock.GetUtcNow() + Lifetime;
            _failures = 0;
            return (_code, _expiresAt);
        }
    }

    /// <summary>Consumes the code if the secret is correct.</summary>
    public bool TryRedeem(string secret)
    {
        lock (_lock)
        {
            if (_code is null || clock.GetUtcNow() >= _expiresAt)
            {
                _code = null;
                return false;
            }

            if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(_code.Secret)))
            {
                _code = null;
                return true;
            }

            if (++_failures >= MaxFailures)
            {
                _code = null;
            }

            return false;
        }
    }
}
