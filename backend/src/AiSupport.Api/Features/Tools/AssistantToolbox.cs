using System.ComponentModel;
using AiSupport.Api.Data;
using AiSupport.Api.Features.WebSearch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace AiSupport.Api.Features.Tools;

// FUNCTION CALLING, the idea: the model can't look anything up or do anything itself; it only produces text. So we
// describe a few functions to it (name, purpose, JSON schema of the arguments). When it decides one is needed, it
// answers with a structured CALL ("search_products", {"query":"trail runner"}) instead of text. OUR code runs the
// function, appends the result to the conversation, and calls the model again, which now answers from the result.
// FunctionInvokingChatClient (Microsoft.Extensions.AI) runs that loop; this class decides WHICH functions exist.
//
// The tools are created PER REQUEST, as closures over scoped services (the request's DbContext, so the tenant filter
// applies) and the ToolContext. Only useful tools are offered: every tool's description is part of the prompt, which
// costs time on every request, and an unusable tool invites wrong calls.
public interface IAssistantToolbox
{
    Task<IReadOnlyList<AITool>> CreateToolsAsync(ToolContext context, CancellationToken cancellationToken);
}

public sealed class AssistantToolbox(AppDbContext db, ProductTools products, OrderTools orders,
    TicketTools tickets, RefundTools refunds, WebSearchTools web) : IAssistantToolbox
{
    public async Task<IReadOnlyList<AITool>> CreateToolsAsync(ToolContext context, CancellationToken cancellationToken)
    {
        var tools = new List<AITool>();

        if (await db.Products.AnyAsync(cancellationToken))
            tools.Add(AIFunctionFactory.Create(products.SearchAsync, Options(ToolNames.SearchProducts, ProductTools.Description)));

        // A lambda, so the ToolContext is captured by the server and is NOT a parameter the model could fill in.
        if (await db.Orders.AnyAsync(cancellationToken))
            tools.Add(AIFunctionFactory.Create(
                ([Description(OrderTools.OrderNumberDescription)] string orderNumber,
                 [Description(OrderTools.EmailDescription)] string email,
                 CancellationToken ct) => orders.CheckStatusAsync(context, orderNumber, email, ct),
                Options(ToolNames.CheckOrderStatus, OrderTools.Description)));

        // A WRITE tool: only if the business switched it on for this assistant.
        if (await db.Assistants.AnyAsync(a => a.Id == context.AssistantId && a.CanCreateTickets, cancellationToken))
            tools.Add(AIFunctionFactory.Create(
                ([Description(TicketTools.NameDescription)] string customerName,
                 [Description(TicketTools.EmailDescription)] string email,
                 [Description(TicketTools.SubjectDescription)] string subject,
                 [Description(TicketTools.ProblemDescription)] string description,
                 CancellationToken ct) => tickets.CreateAsync(context, customerName, email, subject, description, ct),
                Options(ToolNames.CreateSupportTicket, TicketTools.Description)));

        // MONEY (10.3): customer chats only (refunds belong to a verified customer's order), only if switched on, and
        // wrapped in ApprovalRequiredAIFunction: the agent pauses for a person instead of running it. The job that resumes
        // an approved refund gets it even if the switch was turned off since: the approval was given while it was on.
        if (context.Channel == ToolChannel.CustomerChat && await db.Orders.AnyAsync(cancellationToken)
            && (context.ApprovedRefundId is not null
                || await db.Assistants.AnyAsync(a => a.Id == context.AssistantId && a.CanRequestRefunds, cancellationToken)))
            tools.Add(new ApprovalRequiredAIFunction(AIFunctionFactory.Create(
                ([Description(RefundTools.OrderNumberDescription)] string orderNumber,
                 [Description(RefundTools.EmailDescription)] string email,
                 [Description(RefundTools.ReasonDescription)] string reason,
                 CancellationToken ct) => refunds.ExecuteAsync(context, orderNumber, ct),
                Options(ToolNames.RequestRefund, RefundTools.Description))));

        // Phase 13: live web search, only if switched on, and only on the websites the business listed. The list is read
        // here, on the server, and captured by the lambda: the model chooses WHAT to search for, never WHERE.
        var webDomains = await db.Assistants
            .Where(a => a.Id == context.AssistantId && a.CanSearchWeb)
            .Select(a => a.WebSearchDomains)
            .SingleOrDefaultAsync(cancellationToken);
        if (webDomains is { Count: > 0 })
            tools.Add(AIFunctionFactory.Create(
                ([Description(WebSearchTools.QueryDescription)] string query, CancellationToken ct) => web.SearchAsync(webDomains, query, ct),
                Options(ToolNames.SearchWeb, WebSearchTools.Description)));

        return tools;
    }

    // MarshalResult: hand back the tool's own result object (by default it's serialized to JSON right away), so the
    // ToolInvoker can read its audit-only fields before serializing it for the model.
    private static AIFunctionFactoryOptions Options(string name, string description) => new()
    {
        Name = name,
        Description = description,
        MarshalResult = (result, _, _) => ValueTask.FromResult(result),
    };
}
