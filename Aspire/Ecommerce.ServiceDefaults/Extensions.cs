using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ServiceDiscovery;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using OpenTelemetry.Resources;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Microsoft.Extensions.Hosting
{
    public static class Extensions
    {
        private const string HealthEndpointPath = "/health";
        private const string AlivenessEndpointPath = "/alive";

        public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
        {
            builder.ConfigureOpenTelemetry();

            builder.AddDefaultHealthChecks();

            builder.Services.AddServiceDiscovery();

            builder.Services.ConfigureHttpClientDefaults(http =>
            {
                http.AddStandardResilienceHandler();
                http.AddServiceDiscovery();
            });

            return builder;
        }

        public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
        {
            var serviceName = builder.Environment.ApplicationName;
            var serviceVersion = typeof(Extensions).Assembly.GetName().Version?.ToString() ?? "unknown";
            var environment = builder.Environment.EnvironmentName;
            var hostName = Environment.GetEnvironmentVariable("HOSTNAME") ?? Environment.MachineName;
            var ratioEnv = builder.Configuration["OTEL_SAMPLING_RATIO"];
            var ratio = double.TryParse(ratioEnv, out var r) ? Math.Clamp(r, 0.0, 1.0) : 0.1;

            builder.Logging.AddOpenTelemetry(logging =>
            {
                logging.IncludeFormattedMessage = true;
                logging.IncludeScopes = true;
            });

            builder.Services.AddOpenTelemetry()
                .ConfigureResource(rb =>
                    rb.AddService(serviceName: serviceName, serviceVersion: serviceVersion)
                      .AddAttributes(new KeyValuePair<string, object>[]
                      {
                          new ("deployment.environment", environment),
                          new ("host.name", hostName)
                      }))
                .WithMetrics(metrics =>
                {
                    metrics.AddAspNetCoreInstrumentation()
                        .AddHttpClientInstrumentation()
                        .AddRuntimeInstrumentation()
                        ;
                })
                .WithTracing(tracing =>
                {
                    tracing
                        .SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(ratio)))
                        .AddSource(serviceName)
                        .AddAspNetCoreInstrumentation(options =>
                        {
                            options.RecordException = true;
                            options.Filter = context =>
                                !context.Request.Path.StartsWithSegments(HealthEndpointPath)
                                && !context.Request.Path.StartsWithSegments(AlivenessEndpointPath);
                            options.EnrichWithHttpRequest = (activity, request) =>
                            {
                                var userId = request.HttpContext.User?.Identity?.IsAuthenticated == true
                                    ? request.HttpContext.User?.FindFirst("sub")?.Value
                                    : null;
                                var tenantId = request.Headers.ContainsKey("X-Tenant-Id")
                                    ? request.Headers["X-Tenant-Id"].ToString()
                                    : null;
                                if (!string.IsNullOrEmpty(userId)) activity.SetTag("user.id", userId);
                                if (!string.IsNullOrEmpty(tenantId)) activity.SetTag("tenant.id", tenantId);
                                activity.SetTag("host.name", hostName);
                                activity.SetTag("service.version", serviceVersion);
                                activity.SetTag("deployment.environment", environment);
                            };
                            options.EnrichWithHttpResponse = (activity, response) =>
                            {
                                activity.SetTag("http.response.status_code", response.StatusCode);
                            };
                            options.EnrichWithException = (activity, ex) =>
                            {
                                activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
                                {
                                    { "exception.type", ex.GetType().FullName },
                                    { "exception.message", ex.Message },
                                    { "exception.stacktrace", ex.StackTrace ?? string.Empty }
                                }));
                            };
                        })
                        .AddGrpcClientInstrumentation()
                        .AddHttpClientInstrumentation(options =>
                        {
                            options.RecordException = true;
                        })
                        .AddSqlClientInstrumentation(options =>
                        {
                            options.SetDbStatementForText = true;
                            options.RecordException = true;
                            options.EnableConnectionLevelAttributes = true;
                        })
                        .AddProcessor(new DbStatementSanitizingProcessor());
                });

            builder.AddOpenTelemetryExporters();

            return builder;
        }

        private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
        {
            var useOtlpExporter = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

            if (useOtlpExporter)
            {
                builder.Services.AddOpenTelemetry().UseOtlpExporter();
            }

            return builder;
        }

        public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
        {
            builder.Services.AddHealthChecks()
                .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

            return builder;
        }

        public static WebApplication MapDefaultEndpoints(this WebApplication app)
        {
            if (app.Environment.IsDevelopment())
            {
                app.MapHealthChecks(HealthEndpointPath);
                app.MapHealthChecks(AlivenessEndpointPath, new HealthCheckOptions
                {
                    Predicate = r => r.Tags.Contains("live")
                });
            }

            return app;
        }

        internal sealed class DbStatementSanitizingProcessor : BaseProcessor<Activity>
        {
            private static readonly Regex LiteralRegex = new(@"'[^']*'|\b\d+\b", RegexOptions.Compiled);

            public override void OnEnd(Activity activity)
            {
                if (activity == null) return;
                var statement = activity.GetTagItem("db.statement") as string;
                if (!string.IsNullOrEmpty(statement))
                {
                    var sanitized = LiteralRegex.Replace(statement, "?");
                    if (sanitized.Length > 200) sanitized = sanitized.Substring(0, 200) + "...";
                    activity.SetTag("db.statement", sanitized);
                }
            }
        }
    }
}
