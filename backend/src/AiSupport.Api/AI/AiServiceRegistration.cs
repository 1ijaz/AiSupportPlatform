using AiSupport.Api.AI.Embeddings;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace AiSupport.Api.AI;

// THE ONLY PLACE THAT KNOWS WHICH AI PROVIDER WE USE.
// Everything else asks DI for Microsoft.Extensions.AI's IChatClient: "send these messages, give me a reply".
// Moving to OpenAI / Azure OpenAI / another local runtime means replacing the OllamaApiClient line below;
// services, controllers and tests don't change. That's the point of the provider abstraction.
public static class AiServiceRegistration
{
    public static IServiceCollection AddAiServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiSettings>()
            .Bind(configuration.GetSection(AiSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // One named HttpClient for everything Ollama: chat requests and the health check.
        services.AddHttpClient(OllamaHealthCheck.HttpClientName, (sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<AiSettings>>().Value;
            client.BaseAddress = settings.OllamaUri;
            client.Timeout = TimeSpan.FromSeconds(settings.RequestTimeoutSeconds);
        });

        // The chat pipeline. The FIRST Use… call is the OUTERMOST layer (like app.Use… middleware):
        //   UseLogging            → logs each call (message CONTENTS only at Trace level, which is off by default)
        //   ErrorTranslating...   → Ollama/HTTP errors become AiUnavailableException (→ 503)
        //   OllamaApiClient       → talks HTTP to Ollama (implements IChatClient)
        // Singleton: the client is thread-safe and holds no per-request state.
        services.AddChatClient(sp =>
            {
                var settings = sp.GetRequiredService<IOptions<AiSettings>>().Value;
                var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient(OllamaHealthCheck.HttpClientName);
                return new OllamaApiClient(http, settings.ChatModel);
            })
            .UseLogging()
            .Use(inner => new ErrorTranslatingChatClient(inner));

        // The embedding pipeline, built the same way. A second OllamaApiClient (cheap: it shares the HttpClient
        // configuration) whose default model is the EMBEDDING model.
        services.AddEmbeddingGenerator(sp =>
            {
                var settings = sp.GetRequiredService<IOptions<AiSettings>>().Value;
                var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient(OllamaHealthCheck.HttpClientName);
                return new OllamaApiClient(http, settings.EmbeddingModel);
            })
            .UseLogging()
            .Use(inner => new ErrorTranslatingEmbeddingGenerator(inner));
        services.AddSingleton<ITextEmbedder, TextEmbedder>();
        services.AddHostedService<OllamaWarmUp>();

        return services;
    }

    // Default request options for every chat call, built from configuration.
    public static ChatOptions CreateChatOptions(AiSettings settings) => new()
    {
        Temperature = settings.Temperature,
        MaxOutputTokens = settings.MaxOutputTokens,
        // Mapped by OllamaSharp to Ollama's "think" flag: None = answer directly, no hidden reasoning.
        Reasoning = new ReasoningOptions { Effort = settings.EnableThinking ? ReasoningEffort.Medium : ReasoningEffort.None },
        // Provider-specific: OllamaSharp starts from this request object, so Ollama's keep_alive can be set per call.
        RawRepresentationFactory = settings.KeepAliveMinutes > 0
            ? _ => new OllamaSharp.Models.Chat.ChatRequest { KeepAlive = $"{settings.KeepAliveMinutes}m" }
            : null,
    };
}
