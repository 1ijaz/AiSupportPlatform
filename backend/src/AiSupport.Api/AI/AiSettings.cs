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

    public Uri OllamaUri => new(OllamaEndpoint);
}
