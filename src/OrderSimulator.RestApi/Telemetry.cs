using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OrderSimulator.Core;

namespace OrderSimulator.RestApi;

public static class Telemetry
{
    /// <summary>Sends traces and metrics to a monitoring system. Off unless an address is configured.</summary>
    public static void AddTelemetryExport(this IServiceCollection services, IConfiguration configuration)
    {
        // The standard OpenTelemetry setting, which the exporter also reads itself.
        if (string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            return;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("order-simulator"))
            .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation())
            .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddMeter(StatisticsCollector.MeterName))
            .UseOtlpExporter();
    }
}
