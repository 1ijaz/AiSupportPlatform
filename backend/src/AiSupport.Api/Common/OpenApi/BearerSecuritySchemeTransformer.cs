using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace AiSupport.Api.Common.OpenApi;

// Tells the OpenAPI document "this API uses Bearer (JWT) tokens", so Scalar shows an auth box:
// paste the accessToken from /api/auth/login once, and every "Send" includes it.
public sealed class BearerSecuritySchemeTransformer : IOpenApiDocumentTransformer
{
    public const string SchemeName = "Bearer";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",       // → header "Authorization: Bearer <token>"
            BearerFormat = "JWT",
            Description = "Paste the accessToken returned by /api/auth/login or /api/auth/register.",
        };

        // Applies to all operations; endpoints marked [AllowAnonymous] simply ignore the header.
        document.Security =
        [
            new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeName, document)] = [] },
        ];
        return Task.CompletedTask;
    }
}
