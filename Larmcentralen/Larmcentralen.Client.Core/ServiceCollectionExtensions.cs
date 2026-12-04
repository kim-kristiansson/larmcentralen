using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Storage;
using Larmcentralen.Client.Core.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Larmcentralen.Client.Core;

public static class ServiceCollectionExtensions
{
    private const string HttpClientName = "LarmApi";
    public const string ApiKeyHeader = "X-Api-Key";

    /// <summary>
    /// Registers the API client, local store, recent alarms, the knowledge base, the incoming alarms (Aviseringar),
    /// the live connection to the API (LiveUpdates), this device's own choices and what operators send about the
    /// instruktioner (OperatorFeedback, with its offline outbox), and the pictures in them (Pictures).
    /// A host can register its own <see cref="INetworkStatus"/>; the default assumes the network is up.
    /// </summary>
    public static IServiceCollection AddLarmcentralenClient(
        this IServiceCollection services, string databasePath, Action<ApiClientOptions>? configure = null)
    {
        var options = new ApiClientOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);

        services.AddHttpClient(HttpClientName, http =>
        {
            http.BaseAddress = options.BaseAddress;
            http.Timeout = options.Timeout;
            if (!string.IsNullOrWhiteSpace(options.ApiKey))
                http.DefaultRequestHeaders.Add(ApiKeyHeader, options.ApiKey);
        });

        // One long-lived client for a desktop app. KnowledgeBase is a singleton and owns the connection state.
        services.TryAddSingleton(sp => new LarmApiClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName)));
        services.TryAddSingleton(_ => new LocalStore(databasePath));
        services.TryAddSingleton(_ => new PictureStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "bilder")));
        services.TryAddSingleton<RecentAlarms>();
        services.TryAddSingleton<INetworkStatus, AlwaysOnlineNetworkStatus>();
        services.TryAddSingleton<KnowledgeBase>();
        services.TryAddSingleton<Pictures>();
        services.TryAddSingleton<AlarmFeed>();
        services.TryAddSingleton<LiveUpdates>();
        services.TryAddSingleton<DevicePreferences>();
        services.TryAddSingleton<OperatorFeedback>();
        return services;
    }
}
