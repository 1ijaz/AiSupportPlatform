using System.ComponentModel.DataAnnotations;

namespace AiSupport.Api.AI;

// AI settings ("Ai" section). Switching model = changing ChatModel in configuration, no code change.
// Kept flat on purpose: DataAnnotations validation doesn't look inside nested objects.
public sealed class AiSettings
{
    public const string SectionName = "Ai";

    // Where the Ollama server listens. Ollama's default port is 11434.
    [Required, Url]
    public string OllamaEndpoint { get; init; } = "http://localhost:11434";

    // The Ollama model tag used for chat, e.g. "qwen3.5:2b". Must be pulled first: `ollama pull <tag>`.
    [Required]
    public string ChatModel { get; init; } = "";

    // 0 = most predictable (always the likeliest next token); higher = more varied/creative.
    // Customer support wants consistent, factual answers, so we keep it low.
    [Range(0.0, 2.0)]
    public float Temperature { get; init; } = 0.3f;

    // Upper limit on the reply length in TOKENS (roughly ¾ of a word each). Caps cost and waiting time:
    // on a CPU every token takes tens of milliseconds.
    [Range(16, 4096)]
    public int MaxOutputTokens { get; init; } = 512;

    // "Thinking" models (Qwen 3.5, Gemma 4) can write hidden reasoning before answering. Better on hard
    // questions, but on a CPU it can multiply the waiting time, so it's off by default.
    public bool EnableThinking { get; init; }

    // How long one request may take before we give up. Generous: on a CPU, the FIRST request after a
    // while also has to load the model from disk into RAM.
    [Range(10, 900)]
    public int RequestTimeoutSeconds { get; init; } = 300;

    // How long Ollama keeps the chat model in memory after a request (Ollama's own default is 5 minutes). Loading
    // it again took ~40 s on this machine, which the next customer would wait for. 0 = use Ollama's default.
    [Range(0, 1440)]
    public int KeepAliveMinutes { get; init; } = 60;

    // Load the chat model when the API starts, so the first customer doesn't wait for it.
    public bool WarmUpOnStart { get; init; } = true;

    // ── Embeddings (Phase 6) ──
    // The Ollama model that turns text into vectors, e.g. "nomic-embed-text". Separate from ChatModel: embedding
    // models are small and specialised; they can't chat, and chat models make poor embeddings.
    [Required]
    public string EmbeddingModel { get; init; } = "";

    // Length of each vector the model produces (768 for nomic-embed-text). The vector database collection is created
    // with this size, so changing the model means re-embedding every document.
    [Range(32, 8192)]
    public int EmbeddingDimensions { get; init; } = 768;

    // Some embedding models are trained with a "task prefix" that tells them what the text is for. nomic-embed-text
    // expects "search_document: " on stored chunks and "search_query: " on questions; leaving them out measurably
    // lowers retrieval quality. Other models (e.g. all-minilm) want none: set both to "".
    public string EmbeddingDocumentPrefix { get; init; } = "";
    public string EmbeddingQueryPrefix { get; init; } = "";

    public Uri OllamaUri => new(OllamaEndpoint);
}
