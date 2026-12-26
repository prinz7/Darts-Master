using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using DartsMaster.Application;
using DartsMaster.Application.Net;
using DartsMaster.Application.Sync;

namespace DartsMaster.RemoteClient;

/// <summary>
/// Encrypted connection to a host. Only the known key is trusted,
/// the certificates of the operating system play no role.
/// </summary>
public sealed class HostConnection : ISyncStore, IDisposable
{
    private readonly HttpClient _http;
    private readonly AppError _mismatchError;
    private bool _isMismatch;
    private int _protocol = Protocol.Max;

    /// <param name="address">Name or IP address.</param>
    /// <param name="port">Port of the host.</param>
    /// <param name="isTrusted">Checks the fingerprint of the host.</param>
    /// <param name="mismatchError">Error reported for a wrong fingerprint.</param>
    public HostConnection(string address, int port, Func<byte[], bool> isTrusted, AppError mismatchError)
    {
        _mismatchError = mismatchError;
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            UseProxy = false,
            AllowAutoRedirect = false,
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                {
                    if (certificate is null)
                    {
                        return false;
                    }

                    using var copy = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
                    var fingerprint = Application.Net.Fingerprint.Of(copy);
                    _isMismatch = !isTrusted(fingerprint);
                    HostFingerprint = _isMismatch ? null : fingerprint;
                    return !_isMismatch;
                },
            },
        };
        var host = IPAddress.TryParse(address, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{ip}]" : address;
        if (!Uri.TryCreate($"https://{host}:{port}/", UriKind.Absolute, out var uri))
        {
            throw new AppException(AppError.HostUnreachable, address);
        }

        _http = new HttpClient(handler) { BaseAddress = uri, Timeout = TimeSpan.FromMinutes(2) };
    }

    /// <summary>Full fingerprint, available once connected.</summary>
    public byte[]? HostFingerprint { get; private set; }

    public static HostConnection ToPaired(RemoteHost host)
    {
        var expected = Convert.FromHexString(host.Fingerprint);
        var connection = new HostConnection(host.Address, host.Port, f => f.AsSpan().SequenceEqual(expected), AppError.HostIdentityChanged);
        connection._http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        return connection;
    }

    /// <summary>Exchanges versions and determines the common protocol.</summary>
    public async Task<HandshakeInfo> HandshakeAsync(HandshakeInfo own, CancellationToken cancellation)
    {
        HandshakeInfo host;
        try
        {
            using var response = await SendAsync(HttpMethod.Post, HandshakeInfo.Path, own, cancellation);
            host = await ReadAsync<HandshakeInfo>(response, cancellation);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or AppException { Error: AppError.HostUnreachable, InnerException: null })
        {
            throw new AppException(AppError.NotADartsMasterHost, null, e);
        }

        _protocol = Protocol.Negotiate(own, host);
        return host;
    }

    public async Task<PairResponse> PairAsync(PairRequest request, CancellationToken cancellation)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/v{_protocol}/pair", request, cancellation);
        return await ReadAsync<PairResponse>(response, cancellation);
    }

    public async Task<SyncManifest> GetManifestAsync(CancellationToken cancellation = default)
    {
        using var response = await SendAsync<object>(HttpMethod.Get, $"/api/v{_protocol}/sync/manifest", null, cancellation);
        return await ReadAsync<SyncManifest>(response, cancellation);
    }

    public async Task<SyncBundle> ExportAsync(SyncRequest request, CancellationToken cancellation = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/v{_protocol}/sync/export", request, cancellation);
        return await ReadAsync<SyncBundle>(response, cancellation);
    }

    public async Task<int> ImportAsync(SyncBundle bundle, CancellationToken cancellation = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/v{_protocol}/sync/import", bundle, cancellation);
        return await ReadAsync<int>(response, cancellation);
    }

    public async Task MarkDoneAsync(CancellationToken cancellation) =>
        (await SendAsync<object>(HttpMethod.Post, $"/api/v{_protocol}/sync/done", null, cancellation)).Dispose();

    public void Dispose() => _http.Dispose();

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellation) =>
        await response.Content.ReadFromJsonAsync<T>(Json.Options, cancellation) ?? throw new System.Text.Json.JsonException();

    private async Task<HttpResponseMessage> SendAsync<T>(HttpMethod method, string path, T? body, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json.Options);
        }

        HttpResponseMessage response;
        try
        {
            _isMismatch = false;
            response = await _http.SendAsync(request, cancellation);
        }
        catch (HttpRequestException e)
        {
            throw new AppException(_isMismatch ? _mismatchError : AppError.HostUnreachable, null, e);
        }
        catch (TaskCanceledException e) when (!cancellation.IsCancellationRequested)
        {
            throw new AppException(AppError.HostUnreachable, null, e);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw new AppException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => AppError.DeviceUnknown,
                HttpStatusCode.Forbidden => AppError.PairingRejected,
                _ => AppError.HostUnreachable,
            }, $"HTTP {(int)response.StatusCode}");
        }
    }
}
