using Microsoft.Extensions.Options;

namespace AiSupport.Api.Features.WebSearch;

public static class WebSearchRegistration
{
    public static IServiceCollection AddWebSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<WebSearchSettings>()
            .Bind(configuration.GetSection(WebSearchSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // One NAMED client ("searxng") serves both the typed search client and the health check.
        services.AddHttpClient<IWebSearchClient, SearxngWebSearchClient>(SearxngWebSearchClient.HttpClientName, (sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<WebSearchSettings>>().Value;
            var endpoint = settings.SearxngEndpoint.ToString();
            client.BaseAddress = new Uri(endpoint.EndsWith('/') ? endpoint : endpoint + "/");
            // Per-search timeouts are applied in the client; this is only the outer safety net.
            client.Timeout = TimeSpan.FromSeconds(settings.SearchTimeoutSeconds + 5);
        });
        // 13.2: one fetcher for the whole app (it owns a connection pool with the SSRF-safe connect step); robots.txt
        // files are cached in memory.
        services.AddMemoryCache();
        services.AddSingleton<IWebPageFetcher, SafeWebFetcher>();
        return services;
    }
}
