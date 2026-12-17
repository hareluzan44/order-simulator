using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OrderSimulator.Core.Statistics;

namespace OrderSimulator.RestApi.Observability;

public static class Telemetry
{
    /// <summary>Sends logs, traces and metrics to a monitoring system. Off unless an address is configured.</summary>
    public static void AddTelemetryExport(this IServiceCollection services, IConfiguration configuration)
    {
        // The standard OpenTelemetry setting, which the exporter also reads itself.
        if (string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            return;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("order-simulator"))
            .WithLogging(null, logging =>
            {
                logging.IncludeFormattedMessage = true;
                logging.IncludeScopes = true; // the correlation ID is in a scope
            })
            .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation())
            .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddMeter(StatisticsCollector.MeterName))
            .UseOtlpExporter();
    }
}
