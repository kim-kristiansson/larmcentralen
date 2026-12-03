using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>The certificates the API can sign in to SharePoint with.</summary>
public interface ISharePointCertificates
{
    /// <summary>The certificate with its private key, or null when it isn't here. The caller disposes it.</summary>
    X509Certificate2? Find(string thumbprint);

    /// <summary>Makes one and keeps it. The caller disposes it.</summary>
    X509Certificate2 Create();
}

/// <summary>
/// The Windows certificate store. Like scripts/sharepoint/1-New-Certificate.ps1: the private key is made for the API's
/// own account, can't be exported and never leaves the computer.
/// </summary>
public sealed class WindowsSharePointCertificates : ISharePointCertificates
{
    private const int Months = 12;

    /// <summary>The API's own account first, then the machine.</summary>
    public X509Certificate2? Find(string thumbprint)
    {
        if (string.IsNullOrWhiteSpace(thumbprint)) return null;
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            using var store = new X509Store(StoreName.My, location);
            try { store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly); }
            catch (CryptographicException) { continue; }
            var found = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint.Trim(), validOnly: false);
            if (found.FirstOrDefault(c => c.HasPrivateKey) is { } certificate) return certificate;
        }
        return null;
    }

    public X509Certificate2 Create()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The certificate is kept in the Windows certificate store.");

        using var key = CngKey.Create(CngAlgorithm.Rsa, $"Larmcentralen SharePoint {Guid.NewGuid():N}", new CngKeyCreationParameters
        {
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing,
            Parameters = { new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None) }
        });
        using var rsa = new RSACng(key);
        var request = new CertificateRequest("CN=Larmcentralen SharePoint Sync", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        var now = DateTimeOffset.UtcNow;
        var certificate = request.CreateSelfSigned(now.AddMinutes(-10), now.AddMonths(Months));

        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        store.Add(certificate);
        return certificate;
    }
}
