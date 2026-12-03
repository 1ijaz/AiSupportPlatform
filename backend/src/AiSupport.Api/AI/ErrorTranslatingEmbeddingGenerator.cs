using Microsoft.Extensions.AI;

namespace AiSupport.Api.AI;

// The embedding twin of ErrorTranslatingChatClient: IEmbeddingGenerator middleware that turns provider failures
// into AiUnavailableException, so callers (the ingestion job, search) handle one exception type for any provider.
public sealed class ErrorTranslatingEmbeddingGenerator(IEmbeddingGenerator<string, Embedding<float>> innerGenerator)
    : DelegatingEmbeddingGenerator<string, Embedding<float>>(innerGenerator)
{
    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GenerateAsync(values, options, cancellationToken);
        }
        catch (Exception ex) when (AiErrorTranslation.Translate(ex, cancellationToken) is { } translated)
        {
            throw translated;
        }
    }
}
