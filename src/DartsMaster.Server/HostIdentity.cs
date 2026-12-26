using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DartsMaster.Application.Net;

namespace DartsMaster.Server;

/// <summary>Permanent key of the host with a self-signed certificate.</summary>
public sealed class HostIdentity : IDisposable
{
    private HostIdentity(X509Certificate2 certificate)
    {
        Certificate = certificate;
        Fingerprint = Application.Net.Fingerprint.Of(certificate);
    }

    public X509Certificate2 Certificate { get; }

    public byte[] Fingerprint { get; }

    /// <summary>Reads the key or creates a new one the first time.</summary>
    /// <param name="path">File with certificate and private key in PEM format.</param>
    /// <param name="write">Writes the file so that only the user can read it.</param>
    public static HostIdentity LoadOrCreate(string path, Action<string, string> write)
    {
        if (!File.Exists(path))
        {
            write(path, CreatePem());
        }

        var pem = File.ReadAllText(path);
        using var certificate = X509Certificate2.CreateFromPem(pem, pem);

        // Windows cannot use an in-memory key for TLS, hence the detour via PKCS#12.
        return new HostIdentity(X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null));
    }

    public void Dispose() => Certificate.Dispose();

    private static string CreatePem()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Darts-Master Host", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());

        // Devices check the key, not the validity period, which is therefore generous.
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(30));
        return $"{certificate.ExportCertificatePem()}\n{key.ExportPkcs8PrivateKeyPem()}\n";
    }
}
