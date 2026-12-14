using Certael.EventWorker;
using Certael.EventWorker.Notifications;
using Certael.Persistence.Postgres;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Net;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
string postgres = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required.");
string natsUrl = builder.Configuration["Nats:Url"]
    ?? throw new InvalidOperationException("Nats:Url is required.");

builder.Services.AddSingleton(NpgsqlDataSource.Create(postgres));
builder.Services.AddSingleton<PostgresTenantCatalog>();
builder.Services.AddSingleton(_ => new NatsClient(new NatsOpts
{
    Url = natsUrl,
    Name = "certael-event-worker"
}));
builder.Services.AddSingleton<INatsJSContext>(service =>
    service.GetRequiredService<NatsClient>().CreateJetStreamContext());
builder.Services.AddSingleton<IOutboxPublisher, JetStreamOutboxPublisher>();
builder.Services.Configure<EventWorkerOptions>(builder.Configuration.GetSection("EventWorker"));
builder.Services.AddHostedService<EventDispatchService>();

builder.Services.Configure<NotificationOptions>(builder.Configuration.GetSection("Notifications"));
builder.Services.AddSingleton<PostgresNotificationStore>();
builder.Services.AddHttpClient("certael-notifications", client =>
{
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(
        builder.Configuration.GetValue("Notifications:RequestTimeoutSeconds", 10), 1, 60));
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    // Webhook targets must answer directly; a redirect could leak the payload elsewhere.
    AllowAutoRedirect = false,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
});
builder.Services.AddHostedService<CaseNotificationService>();

if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource.AddService("certael-event-worker"))
        .WithMetrics(metrics => metrics.AddMeter("Certael.EventWorker").AddMeter("Certael.EventWorker.Notifications")
            .AddRuntimeInstrumentation().AddOtlpExporter());
}

await builder.Build().RunAsync();
