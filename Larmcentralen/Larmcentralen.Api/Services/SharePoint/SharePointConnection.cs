using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Microsoft.Extensions.Options;

namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>The connection in use: what was set in the app, or else the configuration. Read from the database once.</summary>
public sealed class SharePointConnection(IServiceScopeFactory scopes, IOptions<SharePointOptions> configuration, bool testDatabase)
{
    private readonly Lock _lock = new();
    private SharePointOptions? _current;

    public SharePointOptions Current
    {
        get
        {
            lock (_lock)
            {
                if (_current is not null) return _current;
                using var scope = scopes.CreateScope();
                return _current = From(scope.ServiceProvider.GetRequiredService<ISharePointSettingsRepository>().Find());
            }
        }
    }

    /// <summary>Why nothing can be set up in the app either (Swedish), or null when it can.</summary>
    public string? Locked => !configuration.Value.Enabled ? "SharePoint är avstängt i serverns inställningar."
        : testDatabase ? "Det här är en testdatabas, så inget skickas till SharePoint."
        : null;

    /// <summary>Why the sync is off (Swedish), or null when it should run.</summary>
    public string? Off => Locked
        ?? (!Current.Complete ? "SharePoint är inte inställt." : !Current.Enabled ? "Kopian till SharePoint är avstängd." : null);

    /// <summary>The row was saved: use it from now on.</summary>
    public void Use(SharePointSettings settings)
    {
        lock (_lock) _current = From(settings);
    }

    private SharePointOptions From(SharePointSettings? saved) => saved?.DriveId is null
        ? configuration.Value
        : new SharePointOptions
        {
            Enabled = saved.Enabled,
            TenantId = saved.TenantId ?? "",
            ClientId = saved.ClientId ?? "",
            CertificateThumbprint = saved.CertificateThumbprint ?? "",
            DriveId = saved.DriveId,
            IntervalSeconds = configuration.Value.IntervalSeconds
        };
}
