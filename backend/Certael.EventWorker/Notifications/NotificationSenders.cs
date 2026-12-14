using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Certael.EventWorker.Notifications;

/// <summary>Neutral event payload stored in the delivery outbox and rendered per endpoint kind.</summary>
public sealed record CaseNotificationPayload(
    string Type, Guid DeliveryId, string TenantId, string EnvironmentId, string GameId,
    Guid CaseId, string CaseTitle, string CaseState, string Category, string SignedPolicyId,
    string SignedPolicyVersion, string? AssignedTo, string? PlayerSubject,
    DateTimeOffset OccurredAt, string? ConsoleUrl);

public sealed record NotificationSendResult(bool Delivered, bool Retryable, int? Status, string? Error);

public sealed class NotificationSenders(IHttpClientFactory clients, NotificationOptions options)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<NotificationSendResult> SendAsync(NotificationEndpointOptions endpoint,
        CaseNotificationPayload payload, CancellationToken cancellationToken)
    {
        try
        {
            return endpoint.Kind switch
            {
                NotificationEndpointKind.Email => await SendEmailAsync(endpoint, payload, cancellationToken),
                _ => await SendWebhookAsync(endpoint, payload, cancellationToken)
            };
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
            or SmtpException or IOException or InvalidOperationException)
        {
            if (cancellationToken.IsCancellationRequested) throw;
            return new NotificationSendResult(false, true, null, exception.GetType().Name);
        }
    }

    private async Task<NotificationSendResult> SendWebhookAsync(NotificationEndpointOptions endpoint,
        CaseNotificationPayload payload, CancellationToken cancellationToken)
    {
        Uri url = ReadUrl(endpoint);
        string body = endpoint.Kind switch
        {
            NotificationEndpointKind.Discord => DiscordBody(payload),
            NotificationEndpointKind.Slack => SlackBody(payload),
            _ => JsonSerializer.Serialize(payload, Json)
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.UserAgent.ParseAdd("Certael-Notifications/1.0");
        if (endpoint.Kind == NotificationEndpointKind.Generic)
        {
            string timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                .ToString(CultureInfo.InvariantCulture);
            request.Headers.Add("X-Certael-Event", payload.Type);
            request.Headers.Add("X-Certael-Delivery", payload.DeliveryId.ToString("N"));
            request.Headers.Add("X-Certael-Timestamp", timestamp);
            if (endpoint.SigningSecretFile is { Length: > 0 } secretFile)
            {
                byte[] secret = ReadSecretBytes(secretFile);
                try
                {
                    byte[] signature = HMACSHA256.HashData(secret,
                        Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
                    request.Headers.Add("X-Certael-Signature",
                        "v1=" + Convert.ToHexString(signature).ToLowerInvariant());
                }
                finally { CryptographicOperations.ZeroMemory(secret); }
            }
        }
        using HttpResponseMessage response = await clients.CreateClient("certael-notifications")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        int status = (int)response.StatusCode;
        if (response.IsSuccessStatusCode) return new NotificationSendResult(true, false, status, null);
        bool retryable = status is 408 or 425 or 429 || status >= 500;
        return new NotificationSendResult(false, retryable, status, $"HTTP {status}");
    }

    private static async Task<NotificationSendResult> SendEmailAsync(NotificationEndpointOptions endpoint,
        CaseNotificationPayload payload, CancellationToken cancellationToken)
    {
        EmailEndpointOptions email = endpoint.Email
            ?? throw new InvalidOperationException($"Email endpoint {endpoint.Name} has no Email settings.");
        using var message = new MailMessage
        {
            From = new MailAddress(email.From),
            Subject = $"[Certael] {Label(payload.Type)}: {Truncate(payload.CaseTitle, 120)}",
            Body = PlainText(payload),
            IsBodyHtml = false,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8
        };
        foreach (string recipient in email.To) message.To.Add(recipient);
        using var client = new SmtpClient(email.SmtpHost, email.SmtpPort)
        {
            EnableSsl = email.UseStartTls,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 15_000
        };
        if (email.UsernameFile is { Length: > 0 } usernameFile
            && email.PasswordFile is { Length: > 0 } passwordFile)
            client.Credentials = new NetworkCredential(ReadSecretText(usernameFile),
                ReadSecretText(passwordFile));
        await client.SendMailAsync(message, cancellationToken);
        return new NotificationSendResult(true, false, null, null);
    }

    private Uri ReadUrl(NotificationEndpointOptions endpoint)
    {
        string text = ReadSecretText(endpoint.UrlFile
            ?? throw new InvalidOperationException($"Endpoint {endpoint.Name} requires UrlFile."));
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? url)
            || (url.Scheme != Uri.UriSchemeHttps
                && !(options.AllowInsecureHttp && url.Scheme == Uri.UriSchemeHttp))
            || !string.IsNullOrEmpty(url.UserInfo))
            throw new InvalidOperationException($"Endpoint {endpoint.Name} has an invalid URL.");
        return url;
    }

    private static string DiscordBody(CaseNotificationPayload payload)
    {
        var fields = new JsonArray
        {
            Field("Game", payload.GameId), Field("Environment", payload.EnvironmentId),
            Field("State", payload.CaseState), Field("Category", payload.Category),
            Field("Policy", $"{payload.SignedPolicyId}@{payload.SignedPolicyVersion}")
        };
        if (payload.PlayerSubject is not null) fields.Add(Field("Player", payload.PlayerSubject));
        if (payload.AssignedTo is not null) fields.Add(Field("Assigned to", payload.AssignedTo));
        var embed = new JsonObject
        {
            ["title"] = Truncate($"{Label(payload.Type)}: {payload.CaseTitle}", 256),
            ["description"] = $"Case `{payload.CaseId:N}`",
            ["color"] = payload.Type == "BoundedActionApproved" ? 0xC2410C : 0x0F766E,
            ["timestamp"] = payload.OccurredAt.ToString("O", CultureInfo.InvariantCulture),
            ["fields"] = fields
        };
        if (payload.ConsoleUrl is not null) embed["url"] = payload.ConsoleUrl;
        var root = new JsonObject
        {
            ["username"] = "Certael",
            ["embeds"] = new JsonArray { embed },
            // Never let case text ping users or roles.
            ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() }
        };
        return root.ToJsonString();

        static JsonObject Field(string name, string value) => new()
        {
            ["name"] = name, ["value"] = Truncate(value, 1024), ["inline"] = true
        };
    }

    private static string SlackBody(CaseNotificationPayload payload)
    {
        var lines = new StringBuilder();
        lines.Append('*').Append(SlackEscape(Label(payload.Type))).Append(":* ")
            .Append(SlackEscape(Truncate(payload.CaseTitle, 200))).Append('\n');
        lines.Append("Game `").Append(SlackEscape(payload.GameId)).Append("` · Environment `")
            .Append(SlackEscape(payload.EnvironmentId)).Append("` · State ")
            .Append(SlackEscape(payload.CaseState)).Append('\n');
        lines.Append("Policy `").Append(SlackEscape($"{payload.SignedPolicyId}@{payload.SignedPolicyVersion}"))
            .Append("` · Case `").Append(payload.CaseId.ToString("N")).Append('`');
        if (payload.PlayerSubject is not null)
            lines.Append("\nPlayer `").Append(SlackEscape(payload.PlayerSubject)).Append('`');
        if (payload.ConsoleUrl is not null)
            lines.Append("\n<").Append(payload.ConsoleUrl).Append("|Open in the Certael console>");
        var root = new JsonObject
        {
            ["text"] = $"{Label(payload.Type)}: {Truncate(payload.CaseTitle, 200)}",
            ["blocks"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "section",
                    ["text"] = new JsonObject { ["type"] = "mrkdwn", ["text"] = lines.ToString() }
                }
            },
            ["unfurl_links"] = false
        };
        return root.ToJsonString();
    }

    private static string PlainText(CaseNotificationPayload payload)
    {
        var text = new StringBuilder();
        text.AppendLine($"{Label(payload.Type)}: {payload.CaseTitle}");
        text.AppendLine();
        text.AppendLine($"Case:        {payload.CaseId:N}");
        text.AppendLine($"Game:        {payload.GameId}");
        text.AppendLine($"Environment: {payload.EnvironmentId}");
        text.AppendLine($"State:       {payload.CaseState}");
        text.AppendLine($"Category:    {payload.Category}");
        text.AppendLine($"Policy:      {payload.SignedPolicyId}@{payload.SignedPolicyVersion}");
        if (payload.PlayerSubject is not null) text.AppendLine($"Player:      {payload.PlayerSubject}");
        text.AppendLine($"Occurred:    {payload.OccurredAt:O}");
        if (payload.ConsoleUrl is not null) { text.AppendLine(); text.AppendLine(payload.ConsoleUrl); }
        text.AppendLine();
        text.AppendLine("Certael findings are evidence for review, not a ban decision.");
        return text.ToString();
    }

    public static string Label(string type) => type switch
    {
        "CaseOpened" => "Case opened",
        "CaseReopened" => "Case reopened",
        "StateChanged" => "Case state changed",
        "BoundedActionApproved" => "Bounded action approved",
        "EvidenceAttached" => "Evidence attached",
        "NoteAdded" => "Note added",
        _ => type
    };

    private static string SlackEscape(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    private static string Truncate(string value, int maximum) =>
        value.Length <= maximum ? value : value[..(maximum - 1)] + "…";

    private static string ReadSecretText(string path) => Encoding.UTF8.GetString(ReadSecretBytes(path)).Trim();

    private static byte[] ReadSecretBytes(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is < 1 or > 16 * 1024)
            throw new InvalidOperationException("A notification secret file is missing or invalid.");
        return File.ReadAllBytes(file.FullName);
    }
}
