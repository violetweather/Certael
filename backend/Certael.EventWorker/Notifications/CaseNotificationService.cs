using System.Diagnostics.Metrics;
using System.Text.Json;
using Certael.Persistence.Postgres;
using Microsoft.Extensions.Options;

namespace Certael.EventWorker.Notifications;

/// <summary>
/// Turns new case activity into durable deliveries, then sends due deliveries with
/// bounded exponential retry. Deliveries survive restarts and are never duplicated
/// for the same endpoint and activity.
/// </summary>
public sealed class CaseNotificationService(
    PostgresNotificationStore store,
    PostgresTenantCatalog catalog,
    IHttpClientFactory clients,
    IOptions<NotificationOptions> configuredOptions,
    IOptions<EventWorkerOptions> workerOptions,
    ILogger<CaseNotificationService> logger) : BackgroundService
{
    private static readonly Meter Meter = new("Certael.EventWorker.Notifications", "1.0.0");
    private static readonly Counter<long> Enqueued = Meter.CreateCounter<long>("certael.notifications.enqueued");
    private static readonly Counter<long> Delivered = Meter.CreateCounter<long>("certael.notifications.delivered");
    private static readonly Counter<long> Retried = Meter.CreateCounter<long>("certael.notifications.retried");
    private static readonly Counter<long> Failed = Meter.CreateCounter<long>("certael.notifications.failed");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        NotificationOptions options = configuredOptions.Value;
        if (!options.Enabled)
        {
            logger.LogInformation("Case notifications are disabled.");
            return;
        }
        Validate(options);
        var senders = new NotificationSenders(clients, options);
        var authorized = workerOptions.Value.AuthorizedTenants.ToHashSet(StringComparer.Ordinal);
        Dictionary<string, NotificationEndpointOptions[]> byTenant = options.Endpoints
            .Where(endpoint => authorized.Contains(endpoint.TenantId))
            .GroupBy(endpoint => endpoint.TenantId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        var routes = options.DeliveryRoutes();
        DateTimeOffset purgeAt = DateTimeOffset.MinValue;

        // Wait for the dispatch service to apply migrations before the first scan.
        await Task.Delay(TimeSpan.FromSeconds(Math.Min(options.PollSeconds, 5)), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                IReadOnlyList<string> tenants = await catalog.ListEventProcessingTenantsAsync(
                    byTenant.Keys.ToHashSet(StringComparer.Ordinal), stoppingToken);
                bool purge = DateTimeOffset.UtcNow >= purgeAt;
                foreach (string tenant in tenants)
                {
                    await EnqueueAsync(tenant, byTenant[tenant], options, stoppingToken);
                    await DeliverAsync(tenant, routes, senders, options, stoppingToken);
                    if (purge) await store.PurgeExpiredAsync(tenant, stoppingToken);
                }
                if (purge) purgeAt = DateTimeOffset.UtcNow.AddHours(1);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Case notification cycle failed; retrying.");
            }
            await Task.Delay(TimeSpan.FromSeconds(options.PollSeconds), stoppingToken);
        }
    }

    private async Task EnqueueAsync(string tenant, NotificationEndpointOptions[] endpoints,
        NotificationOptions options, CancellationToken cancellationToken)
    {
        NotificationScan scan = await store.ScanCaseActivityAsync(tenant, options.NotifierName,
            options.ScanBatchSize, cancellationToken);
        if (scan.Activity.Count == 0) return;
        var deliveries = new List<NotificationDelivery>();
        foreach (CaseActivityNotification activity in scan.Activity)
        {
            foreach (NotificationEndpointOptions endpoint in endpoints)
            {
                if (!endpoint.EffectiveEvents.Contains(activity.ActivityType, StringComparer.Ordinal)
                    || (!string.IsNullOrEmpty(endpoint.EnvironmentId)
                        && endpoint.EnvironmentId != activity.EnvironmentId)
                    || (!string.IsNullOrEmpty(endpoint.GameId) && endpoint.GameId != activity.GameId))
                    continue;
                Guid deliveryId = Guid.CreateVersion7();
                var payload = new CaseNotificationPayload(activity.ActivityType, deliveryId, tenant,
                    activity.EnvironmentId, activity.GameId, activity.CaseId, activity.CaseTitle,
                    activity.CaseState, activity.Category, activity.SignedPolicyId,
                    activity.SignedPolicyVersion, activity.AssignedTo,
                    endpoint.IncludePlayerSubject ? activity.PlayerSubject : null,
                    activity.OccurredAt, CaseUrl(options.ConsoleBaseUrl, activity.CaseId));
                deliveries.Add(new NotificationDelivery(deliveryId, endpoint.Name,
                    activity.ActivityType, activity.ActivityId,
                    JsonSerializer.Serialize(payload, NotificationSenders.Json)));
            }
        }
        // Compare-and-set on the starting cursor guards against a concurrent worker.
        CaseActivityNotification last = scan.Activity[^1];
        bool advanced = await store.EnqueueAsync(tenant, options.NotifierName, scan.StartAt,
            scan.StartId, last.OccurredAt, last.ActivityId, deliveries,
            TimeSpan.FromDays(options.RetentionDays), cancellationToken);
        if (advanced && deliveries.Count > 0)
            Enqueued.Add(deliveries.Count, new KeyValuePair<string, object?>("certael.tenant", tenant));
    }

    private async Task DeliverAsync(string tenant,
        IReadOnlyDictionary<(string Tenant, string Name), NotificationEndpointOptions> endpoints, NotificationSenders senders,
        NotificationOptions options, CancellationToken cancellationToken)
    {
        IReadOnlyList<PendingNotification> due = await store.ClaimDueAsync(tenant,
            options.DeliveryBatchSize, TimeSpan.FromSeconds(options.RequestTimeoutSeconds * 3),
            cancellationToken);
        foreach (PendingNotification delivery in due)
        {
            var tags = new KeyValuePair<string, object?>[]
            {
                new("certael.tenant", tenant), new("certael.endpoint", delivery.EndpointName)
            };
            if (!endpoints.TryGetValue((tenant, delivery.EndpointName), out NotificationEndpointOptions? endpoint))
            {
                await store.RecordAttemptAsync(tenant, delivery.DeliveryId, false, true, null,
                    "Endpoint is no longer configured.", DateTimeOffset.UtcNow, cancellationToken);
                Failed.Add(1, tags);
                continue;
            }
            CaseNotificationPayload payload = JsonSerializer.Deserialize<CaseNotificationPayload>(
                delivery.PayloadJson, NotificationSenders.Json)
                ?? throw new InvalidOperationException("Notification payload is empty.");
            NotificationSendResult result = await senders.SendAsync(endpoint, payload, cancellationToken);
            int attempt = delivery.Attempts + 1;
            bool terminal = !result.Delivered && (!result.Retryable || attempt >= options.MaximumAttempts);
            DateTimeOffset next = DateTimeOffset.UtcNow + Backoff(attempt);
            await store.RecordAttemptAsync(tenant, delivery.DeliveryId, result.Delivered, terminal,
                result.Status, result.Error, next, cancellationToken);
            if (result.Delivered) Delivered.Add(1, tags);
            else if (terminal)
            {
                Failed.Add(1, tags);
                logger.LogWarning("Notification {DeliveryId} to {Endpoint} failed permanently: {Error}",
                    delivery.DeliveryId, delivery.EndpointName, result.Error);
            }
            else Retried.Add(1, tags);
        }
    }

    private static TimeSpan Backoff(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(3600, 15 * Math.Pow(2, Math.Clamp(attempt - 1, 0, 12))));

    private static string? CaseUrl(string? baseUrl, Guid caseId) =>
        string.IsNullOrWhiteSpace(baseUrl) ? null
            : $"{baseUrl.TrimEnd('/')}/?case={caseId:D}";

    private static void Validate(NotificationOptions options)
    {
        if (options.PollSeconds is < 1 or > 3600 || options.ScanBatchSize is < 1 or > 1000
            || options.DeliveryBatchSize is < 1 or > 500 || options.MaximumAttempts is < 1 or > 100
            || options.RetentionDays is < 1 or > 90 || options.RequestTimeoutSeconds is < 1 or > 60
            || string.IsNullOrWhiteSpace(options.NotifierName))
            throw new InvalidOperationException("Notifications configuration is invalid.");
        if (options.ConsoleBaseUrl is { Length: > 0 } console
            && (!Uri.TryCreate(console, UriKind.Absolute, out Uri? consoleUri)
                || consoleUri.Scheme != Uri.UriSchemeHttps && !options.AllowInsecureHttp))
            throw new InvalidOperationException("Notifications:ConsoleBaseUrl must be an HTTPS URL.");
        var names = new HashSet<(string Tenant, string Name)>();
        foreach (NotificationEndpointOptions endpoint in options.Endpoints)
        {
            bool valid = !string.IsNullOrWhiteSpace(endpoint.Name) && endpoint.Name.Length <= 64
                && endpoint.Name.All(character => char.IsAsciiLetterOrDigit(character)
                    || character is '.' or '_' or '-')
                && names.Add((endpoint.TenantId, endpoint.Name)) && !string.IsNullOrWhiteSpace(endpoint.TenantId)
                && Enum.IsDefined(endpoint.Kind)
                && (endpoint.Kind == NotificationEndpointKind.Email
                    ? endpoint.Email is { SmtpHost.Length: > 0, From.Length: > 0, To.Length: > 0 }
                    : !string.IsNullOrWhiteSpace(endpoint.UrlFile));
            if (!valid)
                throw new InvalidOperationException($"Notification endpoint '{endpoint.Name}' is invalid.");
        }
    }
}
