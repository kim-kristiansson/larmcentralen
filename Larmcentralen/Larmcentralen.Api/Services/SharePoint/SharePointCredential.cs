using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Azure.Core;
using Azure.Identity;
using Larmcentralen.Application.Interfaces;
using Microsoft.Extensions.Options;

namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>Finds the certificate and signs in to Microsoft Graph as the app registration. Keeps the token while it lasts.</summary>
public sealed class SharePointCredential(IOptions<SharePointOptions> options)
{
    private static readonly string[] Scopes = ["https://graph.microsoft.com/.default"];
    private readonly Lock _lock = new();
    private TokenCredential? _credential;

    /// <summary>When the certificate stops working, or null when it isn't found.</summary>
    public DateTime? CertificateExpiresAt
    {
        get
        {
            using var certificate = Find();
            return certificate?.NotAfter.ToUniversalTime();
        }
    }

    public async Task<string> GetTokenAsync(CancellationToken ct)
    {
        try
        {
            return (await Credential().GetTokenAsync(new TokenRequestContext(Scopes), ct)).Token;
        }
        catch (Exception ex) when (ex is AuthenticationFailedException or CryptographicException or ArgumentException)
        {
            throw new SharePointUnavailableException(
                "Inloggningen till Microsoft 365 misslyckades. Kontrollera nätverket, att certifikatet inte har gått ut och att IT inte har stängt av appen.", ex);
        }
    }

    private TokenCredential Credential()
    {
        lock (_lock)
        {
            if (_credential is not null) return _credential;
            var certificate = Find()
                ?? throw new SharePointUnavailableException("Certifikatet för SharePoint finns inte på servern, eller så får API:t inte läsa det.");
            return _credential = new ClientCertificateCredential(options.Value.TenantId.Trim(), options.Value.ClientId.Trim(), certificate);
        }
    }

    /// <summary>In the Windows certificate store: the API's own account first, then the machine.</summary>
    private X509Certificate2? Find()
    {
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            using var store = new X509Store(StoreName.My, location);
            try { store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly); }
            catch (CryptographicException) { continue; }
            var found = store.Certificates.Find(X509FindType.FindByThumbprint, options.Value.CertificateThumbprint.Trim(), validOnly: false);
            if (found.FirstOrDefault(c => c.HasPrivateKey) is { } certificate) return certificate;
        }
        return null;
    }
}
