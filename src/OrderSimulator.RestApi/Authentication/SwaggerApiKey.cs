using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace OrderSimulator.RestApi.Authentication;

/// <summary>Adds the Authorize button, so Swagger UI sends the API key with each request.</summary>
public static class SwaggerApiKey
{
    public static void Configure(SwaggerGenOptions options)
    {
        options.AddSecurityDefinition(ApiKeyHandler.SchemeName, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = ApiKeyHandler.HeaderName,
            Description = "Paste a demo key from the README.",
        });

        options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(ApiKeyHandler.SchemeName, document)] = [],
        });
    }
}
