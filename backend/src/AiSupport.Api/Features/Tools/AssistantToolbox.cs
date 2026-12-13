using AiSupport.Api.Data;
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

public sealed class AssistantToolbox(AppDbContext db, ProductTools products) : IAssistantToolbox
{
    public async Task<IReadOnlyList<AITool>> CreateToolsAsync(ToolContext context, CancellationToken cancellationToken)
    {
        var tools = new List<AITool>();

        if (await db.Products.AnyAsync(cancellationToken))
            tools.Add(AIFunctionFactory.Create(products.SearchAsync, ToolNames.SearchProducts, ProductTools.Description));

        return tools;
    }
}
