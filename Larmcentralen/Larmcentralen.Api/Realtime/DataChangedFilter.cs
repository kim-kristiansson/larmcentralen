using Larmcentralen.Api.Security;
using Larmcentralen.Api.Services.SharePoint;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Larmcentralen.Api.Realtime;

/// <summary>
/// After every successful write (anything but GET/HEAD/OPTIONS) made with the admin key, tells the apps that the
/// knowledge base changed. Every write goes through a controller with the admin key (see
/// <see cref="RequireAdminForWritesConvention"/>), so no service has to remember it. The SMS webhook is anonymous and
/// left out: <c>SmsAlarmService</c> says itself when an SMS added something. A write that didn't change the knowledge
/// base (a setting, a connection test) only costs the apps one extra sync.
/// The copy in SharePoint is woken the same way.
/// </summary>
public sealed class DataChangedFilter(ILiveNotifier notifier, SharePointSyncState sharePoint) : IAsyncResultFilter
{
    private static readonly HashSet<string> ReadMethods = new(StringComparer.OrdinalIgnoreCase) { "GET", "HEAD", "OPTIONS" };

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        await next();

        var http = context.HttpContext;
        if (ReadMethods.Contains(http.Request.Method)) return;
        if (http.Response.StatusCode is < 200 or >= 300) return;
        if (context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any()) return;
        if (!http.User.IsInRole(Roles.Admin)) return;
        // A vote, synpunkt or förslag doesn't change what the apps show.
        if (context.ActionDescriptor.EndpointMetadata.OfType<ContributeAttribute>().Any()) return;
        notifier.DataChanged();
        sharePoint.Request();
    }
}
