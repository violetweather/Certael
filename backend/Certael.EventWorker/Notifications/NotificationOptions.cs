namespace Certael.EventWorker.Notifications;

public enum NotificationEndpointKind { Generic, Discord, Slack, Email }

public sealed record NotificationOptions
{
    public bool Enabled { get; init; }
    public string NotifierName { get; init; } = "case-notifications-v1";
    public int PollSeconds { get; init; } = 5;
    public int ScanBatchSize { get; init; } = 200;
    public int DeliveryBatchSize { get; init; } = 50;
    public int MaximumAttempts { get; init; } = 10;
    public int RetentionDays { get; init; } = 14;
    public int RequestTimeoutSeconds { get; init; } = 10;
    /// <summary>Optional console base URL used to build case links, for example https://console.example.com.</summary>
    public string? ConsoleBaseUrl { get; init; }
    /// <summary>Development only: allow plain HTTP webhook URLs.</summary>
    public bool AllowInsecureHttp { get; init; }
    public Dictionary<(string Tenant, string Name), NotificationEndpointOptions> DeliveryRoutes() =>
        Endpoints.ToDictionary(endpoint => (endpoint.TenantId, endpoint.Name));

    public NotificationEndpointOptions[] Endpoints { get; init; } = [];
}

public sealed record NotificationEndpointOptions
{
    public string Name { get; init; } = "";
    public NotificationEndpointKind Kind { get; init; } = NotificationEndpointKind.Generic;
    public string TenantId { get; init; } = "";
    /// <summary>Null or empty matches every environment of the tenant.</summary>
    public string? EnvironmentId { get; init; }
    public string? GameId { get; init; }
    /// <summary>
    /// Case activity types: CaseOpened, CaseReopened, StateChanged, BoundedActionApproved,
    /// EvidenceAttached, NoteAdded. Empty means CaseOpened only. (Configuration binding
    /// appends to array initializers, so the default lives in <see cref="EffectiveEvents"/>.)
    /// </summary>
    public string[] Events { get; init; } = [];
    public IReadOnlyList<string> EffectiveEvents => Events.Length == 0 ? ["CaseOpened"] : Events;
    /// <summary>Path to a file containing the webhook URL. Webhook URLs embed credentials, so keep them out of configuration.</summary>
    public string? UrlFile { get; init; }
    /// <summary>Generic endpoints: path to a file containing the HMAC-SHA256 signing secret.</summary>
    public string? SigningSecretFile { get; init; }
    /// <summary>Include the pseudonymous player subject. Off by default to keep chat channels minimal.</summary>
    public bool IncludePlayerSubject { get; init; }
    public EmailEndpointOptions? Email { get; init; }
}

public sealed record EmailEndpointOptions
{
    public string SmtpHost { get; init; } = "";
    public int SmtpPort { get; init; } = 587;
    public bool UseStartTls { get; init; } = true;
    public string From { get; init; } = "";
    public string[] To { get; init; } = [];
    public string? UsernameFile { get; init; }
    public string? PasswordFile { get; init; }
}
