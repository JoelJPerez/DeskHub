using DeskHub.Infrastructure.MultiTenancy;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace DeskHub.Api.Hosting;

/// <summary>Documento OpenAPI con el esquema Bearer y el header X-Tenant en los endpoints de un tenant.</summary>
public static class OpenApiSetup
{
    public static IServiceCollection AddDeskHubOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = "DeskHub API",
                    Version = "v1",
                    Description = "Helpdesk SaaS multi-tenant. Los endpoints de un helpdesk requieren el subdominio o el header X-Tenant.",
                };

                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "Access token obtenido en /api/auth/login.",
                };
                document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] }];
                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                var path = "/" + (context.Description.RelativePath ?? string.Empty);
                if (path.StartsWith("/api/", StringComparison.Ordinal) && !path.StartsWith("/api/platform", StringComparison.Ordinal))
                {
                    operation.Parameters ??= [];
                    operation.Parameters.Add(new OpenApiParameter
                    {
                        Name = TenantHostResolver.HeaderName,
                        In = ParameterLocation.Header,
                        Required = false,
                        Description = "Identificador del helpdesk, si no se usa el subdominio (por ejemplo, acme).",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    });
                }

                return Task.CompletedTask;
            });
        });
}
