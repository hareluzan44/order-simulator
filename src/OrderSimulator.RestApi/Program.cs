using OrderSimulator.Core;

var builder = WebApplication.CreateBuilder(args);

// Lifetime mistakes must fail at startup in every environment, not only in Development.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

builder.Services.AddSingleton<StatisticsCollector>();
builder.Services.AddSingleton<IRandomGenerator, RandomGenerator>();

builder.Services.AddHealthChecks();

var app = builder.Build();

app.MapHealthChecks("/health");

app.Run();
