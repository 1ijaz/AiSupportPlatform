using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AiSupport.Api.Features.KnowledgeBase;

// Stops MVC from reading the request form on its own before the action runs.
// MVC's form value providers read the whole form for EVERY form request, even when no parameter needs it, and turn
// a read failure (e.g. "request body too large") into a generic 400 with a technical message. Removing them lets
// the action read the form itself and answer properly (413 + a readable message). This is the pattern Microsoft's
// docs recommend for upload endpoints.
[AttributeUsage(AttributeTargets.Method)]
public sealed class DisableFormValueModelBindingAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        context.ValueProviderFactories.RemoveType<FormValueProviderFactory>();
        context.ValueProviderFactories.RemoveType<FormFileValueProviderFactory>();
        context.ValueProviderFactories.RemoveType<JQueryFormValueProviderFactory>();
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
