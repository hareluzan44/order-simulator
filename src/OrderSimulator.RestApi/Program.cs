using OrderSimulator.Core;
using OrderSimulator.RestApi.Authentication;
using OrderSimulator.RestApi.Endpoints;
using OrderSimulator.RestApi.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Lifetime mistakes must fail at startup in every environment, not only in Development.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// One per request.
builder.Services.AddScoped<RequestContext>();
builder.Services.AddScoped<OrderProcessor>();

// One for the whole application, so they must be thread-safe.
builder.Services.AddSingleton<StatisticsCollector>();
builder.Services.AddSingleton<IRandomGenerator, RandomGenerator>();
builder.Services.AddSingleton(TimeProvider.System);

// To use JWT instead, replace this registration with AddJwtBearer.
builder.Services
    .AddAuthentication(ApiKeyHandler.SchemeName)
    .AddScheme<ApiKeyOptions, ApiKeyHandler>(ApiKeyHandler.SchemeName,
        options => builder.Configuration.GetSection(ApiKeyOptions.Section).Bind(options));
builder.Services.AddOptions<ApiKeyOptions>(ApiKeyHandler.SchemeName).ValidateOnStart();
builder.Services.AddAuthorization(Policies.Configure);

builder.Services.AddHealthChecks();

// Errors return a generic body. Bad requests get the same 400 in every environment.
builder.Services.AddProblemDetails();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(SwaggerApiKey.Configure);
}

var app = builder.Build();

// The order matters: tracking, error handling, who the caller is, then what they may do.
app.UseMiddleware<RequestTrackingMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    // Before authorization, so the page opens without a key. Calling the API still needs one.
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseMiddleware<RequestUserMiddleware>();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapOrderEndpoints();

app.Run();
