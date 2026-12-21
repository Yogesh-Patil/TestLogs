using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Commerce.ServiceDefaults;

public static class ObservabilityExtensions
{
    private static readonly double[] LatencyBuckets =
    [
        0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75,
        1.0, 1.5, 2.5, 5.0, 10.0
    ];

    public static IServiceCollection AddCommerceObservability(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string serviceName,
        string[] activitySources,
        string[]? meters = null)
    {
        var section = configuration.GetSection("Observability");
        if (!section.GetValue("Enabled", true))
        {
            return services;
        }

        var serviceVersion = GetInformationalVersion(Assembly.GetEntryAssembly());
        var deploymentEnvironment = section["Environment"] ?? environment.EnvironmentName;
        var endpoint = new Uri(section["OtlpEndpoint"] ?? "http://localhost:4317");

        var builder = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceVersion: serviceVersion)
                .AddAttributes(new Dictionary<string, object>
                {
                    ["deployment.environment.name"] = deploymentEnvironment
                }));

        builder.WithTracing(tracing =>
        {
            if (activitySources.Length > 0)
            {
                tracing.AddSource(activitySources);
            }

            tracing.AddProcessor(new BaggageSpanProcessor());
            tracing.AddAspNetCoreInstrumentation(options =>
            {
                options.Filter = context => !TelemetryAttributes.IsInfrastructurePath(context.Request.Path);
                options.RecordException = true;
            });
            tracing.AddHttpClientInstrumentation(options => options.RecordException = true);
            tracing.AddSqlClientInstrumentation(options =>
            {
                // Query parameter values are never recorded by the instrumentation defaults.
                options.RecordException = true;
            });
            tracing.AddOtlpExporter(options => ConfigureOtlp(options, endpoint));
        });

        builder.WithMetrics(metrics =>
        {
            metrics.AddAspNetCoreInstrumentation();
            metrics.AddHttpClientInstrumentation();
            metrics.AddRuntimeInstrumentation();

            if (meters is { Length: > 0 })
            {
                metrics.AddMeter(meters);
            }

            metrics.AddView("http.server.request.duration",
                new ExplicitBucketHistogramConfiguration { Boundaries = LatencyBuckets, RecordMinMax = true });
            metrics.AddView("http.client.request.duration",
                new ExplicitBucketHistogramConfiguration { Boundaries = LatencyBuckets, RecordMinMax = true });
            metrics.AddView("commerce.orders.creation.duration",
                new ExplicitBucketHistogramConfiguration { Boundaries = LatencyBuckets, RecordMinMax = true });

            metrics.AddOtlpExporter(options => ConfigureOtlp(options, endpoint));
        });

        builder.WithLogging(logging =>
        {
            logging.AddProcessor(new BaggageLogRecordProcessor());
            logging.AddOtlpExporter(options => ConfigureOtlp(options, endpoint));
        });

        services.Configure<OpenTelemetryLoggerOptions>(options =>
        {
            options.IncludeFormattedMessage = true;
            options.IncludeScopes = false;
            options.ParseStateValues = true;
        });

        return services;
    }

    private static void ConfigureOtlp(OtlpExporterOptions options, Uri endpoint)
    {
        options.Endpoint = endpoint;
        options.Protocol = OtlpExportProtocol.Grpc;
    }

    private static string GetInformationalVersion(Assembly? assembly)
    {
        var version = assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(version) ? "1.0.0" : version.Split('+', 2)[0];
    }
}

/// <summary>Copies allowlisted baggage onto every span at export time.</summary>
internal sealed class BaggageSpanProcessor : BaseProcessor<Activity>
{
    public override void OnEnd(Activity activity)
    {
        foreach (var key in TelemetryAttributes.BaggageKeys)
        {
            var value = activity.GetBaggageItem(key);
            if (!string.IsNullOrEmpty(value))
            {
                activity.SetTag(key, value);
            }
        }
    }
}

/// <summary>Copies allowlisted baggage onto log records so logs remain searchable by business ID.</summary>
internal sealed class BaggageLogRecordProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        var activity = Activity.Current;
        if (activity is null)
        {
            return;
        }

        List<KeyValuePair<string, object?>>? attributes = null;
        foreach (var key in TelemetryAttributes.BaggageKeys)
        {
            var value = activity.GetBaggageItem(key);
            if (string.IsNullOrEmpty(value) || data.Attributes?.Any(a => a.Key == key) == true)
            {
                continue;
            }

            attributes ??= data.Attributes is null ? [] : [.. data.Attributes];
            attributes.Add(new KeyValuePair<string, object?>(key, value));
        }

        if (attributes is not null)
        {
            data.Attributes = attributes;
        }
    }
}
