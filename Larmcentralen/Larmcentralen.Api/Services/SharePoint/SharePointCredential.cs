using System.Security.Cryptography;
using Azure.Core;
using Azure.Identity;
using Larmcentralen.Application.Interfaces;

namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>Gives a Microsoft Graph token for a connection.</summary>
public delegate Task<string> SharePointSignIn(SharePointOptions options, CancellationToken ct);

/// <summary>Signs in to Microsoft Graph as the app registration, with the certificate. Keeps the token while it lasts.</summary>
public sealed class SharePointCredential(ISharePointCertificates certificates)
{
    private static readonly string[] Scopes = ["https://graph.microsoft.com/.default"];
    private readonly Lock _lock = new();
    private (SharePointOptions Options, TokenCredential Credential)? _last;

    public async Task<string> GetTokenAsync(SharePointOptions options, CancellationToken ct)
    {
        try
        {
            return (await Credential(options).GetTokenAsync(new TokenRequestContext(Scopes), ct)).Token;
        }
        catch (Exception ex) when (ex is AuthenticationFailedException or CryptographicException or ArgumentException)
        {
            throw new SharePointUnavailableException(
                "Inloggningen till Microsoft 365 misslyckades. Kontrollera nätverket, att certifikatet inte har gått ut och att IT inte har stängt av appen.", ex);
        }
    }

    /// <summary>A new one for every new connection, also one that is only tested: an old token doesn't have new access.</summary>
    private TokenCredential Credential(SharePointOptions options)
    {
        lock (_lock)
        {
            if (_last is { } last && ReferenceEquals(last.Options, options)) return last.Credential;
            var certificate = certificates.Find(options.CertificateThumbprint)
                ?? throw new SharePointUnavailableException("Certifikatet för SharePoint finns inte på servern, eller så får API:t inte läsa det.");
            var credential = new ClientCertificateCredential(options.TenantId.Trim(), options.ClientId.Trim(), certificate);
            _last = (options, credential);
            return credential;
        }
    }
}
