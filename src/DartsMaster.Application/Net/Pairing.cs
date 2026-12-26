using System.Security.Cryptography;

namespace DartsMaster.Application.Net;

/// <summary>
/// Pairing code: 16 characters of the host's fingerprint (80 bits) and 4 characters of one-time secret (20 bits).
/// It lets the device recognise the real host before revealing the secret.
/// </summary>
public sealed record PairingCode(string FingerprintPrefix, string Secret)
{
    // Crockford Base32: without I, L, O and U so that no characters can be confused.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int PrefixLength = 16;
    private const int SecretLength = 4;

    public static PairingCode Create(byte[] fingerprint) =>
        new(Encode(fingerprint.AsSpan(0, PrefixLength * 5 / 8)), RandomNumberGenerator.GetString(Alphabet, SecretLength));

    public static bool TryParse(string? text, out PairingCode code)
    {
        var chars = (text ?? "").ToUpperInvariant()
            .Where(c => !char.IsWhiteSpace(c) && c != '-')
            .Select(c => c switch { 'O' => '0', 'I' or 'L' => '1', _ => c })
            .ToArray();
        var clean = new string(chars);
        var isValid = clean.Length == PrefixLength + SecretLength && clean.All(Alphabet.Contains);
        code = isValid ? new PairingCode(clean[..PrefixLength], clean[PrefixLength..]) : new PairingCode("", "");
        return isValid;
    }

    public bool Matches(byte[] fingerprint) => Encode(fingerprint.AsSpan(0, PrefixLength * 5 / 8)) == FingerprintPrefix;

    public override string ToString() => string.Join('-', (FingerprintPrefix + Secret).Chunk(4).Select(c => new string(c)));

    private static string Encode(ReadOnlySpan<byte> bytes)
    {
        var result = new char[bytes.Length * 8 / 5];
        for (var i = 0; i < result.Length; i++)
        {
            var value = 0;
            for (var bit = i * 5; bit < (i * 5) + 5; bit++)
            {
                value = (value << 1) | ((bytes[bit / 8] >> (7 - (bit % 8))) & 1);
            }

            result[i] = Alphabet[value];
        }

        return new string(result);
    }
}

public sealed record PairRequest(string Secret, string DeviceId, string DeviceName, string Platform);

public sealed record PairResponse(string Token, string HostName);

public static class Fingerprint
{
    /// <summary>SHA-256 of the public key. Survives a renewal of the certificate.</summary>
    public static byte[] Of(System.Security.Cryptography.X509Certificates.X509Certificate2 certificate) =>
        SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo());

    public static string HashToken(string token) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
