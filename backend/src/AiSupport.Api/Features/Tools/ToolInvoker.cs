using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.Extensions.AI;

namespace AiSupport.Api.Features.Tools;

// Results that say how they went, for the audit log. Not shown to the model ([JsonIgnore] on the implementations).
public interface IToolOutcome
{
    ToolCallOutcome Outcome { get; }
    string Summary { get; }
    string? Reference => null;   // the order number / ticket reference the call was about (10.2)
}

// Runs every tool call of one request (FunctionInvokingChatClient.FunctionInvoker): the place where the platform, not
// the model, has the last word. It
//   - refuses to run the same call twice in one request (a looping small model),
//   - times each call and writes it to the AUDIT LOG (ToolCall) with personal data masked,
//   - never lets a tool's exception details reach the model.
public sealed class ToolInvoker(AppDbContext db, ILogger<ToolInvoker> logger)
{
    // What the model gets instead of running the same call twice in one request. Measured in 9.1: three identical
    // searches in one answer, each followed by the same text.
    public const string RepeatedCallResult =
        "You already called this tool with these arguments; the result is above. Answer the customer now.";

    // How results are written for the model: compact, no null fields, and no \u escapes for quotes or accents (this JSON
    // goes into a prompt, not into HTML). Every character is prompt time on a CPU.
    public static readonly JsonSerializerOptions ResultJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> For(ToolContext context)
    {
        var calls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return async (invocation, cancellationToken) =>
        {
            var name = invocation.Function.Name;
            var arguments = JsonSerializer.Serialize(invocation.Arguments, AIJsonUtilities.DefaultOptions);
            if (!calls.Add(name + arguments))
            {
                await RecordAsync(context, name, invocation.Arguments, ToolCallOutcome.Repeated, null, 0);
                return RepeatedCallResult;
            }

            var stopwatch = Stopwatch.StartNew();
            object? result;
            try
            {
                result = await invocation.Function.InvokeAsync(invocation.Arguments, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Tool {Tool} failed", name);
                await RecordAsync(context, name, invocation.Arguments, ToolCallOutcome.Failed, null, stopwatch.ElapsedMilliseconds);
                throw;   // FunctionInvokingChatClient tells the model it failed, without details (IncludeDetailedErrors = false)
            }

            var outcome = result as IToolOutcome;
            await RecordAsync(context, name, invocation.Arguments, outcome?.Outcome ?? ToolCallOutcome.Succeeded,
                outcome?.Summary, stopwatch.ElapsedMilliseconds, outcome?.Reference);
            // Now as JSON for the model; the audit-only fields are [JsonIgnore]d.
            return result is null or string ? result : JsonSerializer.SerializeToElement(result, result.GetType(), ResultJson);
        };
    }

    // Public for calls that never reach a function: refund requests stopped for approval, or answered by policy (10.3).
    public async Task RecordAsync(ToolContext context, string name, IEnumerable<KeyValuePair<string, object?>> arguments,
        ToolCallOutcome outcome, string? summary, long durationMs, string? reference = null)
    {
        var entry = new ToolCall(context.AssistantId, context.ConversationId, context.Channel.ToString(), name,
            MaskArguments(arguments), outcome, summary, (int)Math.Min(durationMs, int.MaxValue), reference);
        try
        {
            db.ToolCalls.Add(entry);
            // Not cancellable: if the customer pressed Stop, what the tool did must still be on record.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Stop tracking the failed row, or every later SaveChanges of this request would try (and fail) again.
            db.Entry(entry).State = Microsoft.EntityFrameworkCore.EntityState.Detached;
            // Losing an audit entry must not break the customer's answer; it's logged loudly instead.
            logger.LogError(ex, "Could not write the audit entry for tool {Tool}", name);
        }
    }

    // Arguments as JSON, with anything that looks like an email address reduced to "a***@example.com": enough to recognise
    // a case in the log, not enough to be a list of customers' addresses.
    public static string MaskArguments(IEnumerable<KeyValuePair<string, object?>> arguments)
    {
        var masked = new JsonObject();
        foreach (var (key, value) in arguments)
        {
            var node = JsonSerializer.SerializeToNode(value, AIJsonUtilities.DefaultOptions);
            if (node is JsonValue v && v.TryGetValue<string>(out var text) && (key.Contains("email", StringComparison.OrdinalIgnoreCase) || text.Contains('@')))
                node = JsonValue.Create(MaskEmail(text));
            masked[key] = node;
        }
        return masked.ToJsonString();
    }

    public static string MaskEmail(string text)
    {
        text = text.Trim();
        var at = text.IndexOf('@');
        if (at <= 0)
            return text.Length == 0 ? text : "***";
        return $"{text[0]}***{text[at..]}";
    }
}
