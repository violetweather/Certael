# Case notifications

Route each delivery by the pair `TenantId` and `Name`. Keep names unique within each tenant. After [migration 026 in 0.5.0-alpha.1](platform-upgrade.md#3-bring-the-workers-back), test a case for each tenant and confirm the selected endpoint before resuming delivery.

The event worker can tell your team when something happens to a case. It sends
to Discord, Slack, any HTTPS webhook, or email.

## How it works

1. The worker reads new case activity (`CaseOpened`, `CaseReopened`,
   `StateChanged`, `BoundedActionApproved`, `EvidenceAttached`, `NoteAdded`).
2. For each matching endpoint, it writes a delivery row in PostgreSQL. A delivery
   is unique per endpoint and activity, so a restart never sends twice.
3. It sends due deliveries and retries failures with exponential backoff
   (15 s doubling, capped at 1 hour). Client errors other than 408, 425, and 429
   fail immediately. After `MaximumAttempts`, the delivery is marked `Failed`.

Deliveries appear in the console under **Versions, tenancy, and notifications →
Notifications**, and as `certael_notifications_*` metrics.

## What a message contains

Case ID, title, state, category, game, environment, signed policy, assignee, and
a console link. Operator notes and reasons are never sent. The pseudonymous player
subject is sent only when `IncludePlayerSubject` is `true`. Discord messages
disable all mentions, so case text cannot ping users or roles.

## Configure

Webhook URLs contain credentials. Put each URL in a file (a mounted Secret) and
reference the file. Configuration never holds the URL itself.

```json
{
  "Notifications": {
    "Enabled": true,
    "ConsoleBaseUrl": "https://console.example.com",
    "Endpoints": [
      {
        "Name": "security-discord",
        "Kind": "Discord",
        "TenantId": "studio",
        "EnvironmentId": "production",
        "Events": ["CaseOpened", "BoundedActionApproved"],
        "UrlFile": "/run/secrets/certael-notifications/discord-url"
      },
      {
        "Name": "security-slack",
        "Kind": "Slack",
        "TenantId": "studio",
        "UrlFile": "/run/secrets/certael-notifications/slack-url"
      },
      {
        "Name": "siem",
        "Kind": "Generic",
        "TenantId": "studio",
        "Events": ["CaseOpened", "StateChanged", "BoundedActionApproved"],
        "UrlFile": "/run/secrets/certael-notifications/siem-url",
        "SigningSecretFile": "/run/secrets/certael-notifications/siem-hmac"
      },
      {
        "Name": "oncall-email",
        "Kind": "Email",
        "TenantId": "studio",
        "Email": {
          "SmtpHost": "smtp.example.com",
          "SmtpPort": 587,
          "UseStartTls": true,
          "From": "certael@example.com",
          "To": ["security-oncall@example.com"],
          "UsernameFile": "/run/secrets/certael-notifications/smtp-user",
          "PasswordFile": "/run/secrets/certael-notifications/smtp-password"
        }
      }
    ]
  }
}
```

| Setting | Default | Meaning |
|---|---|---|
| `Events` | `["CaseOpened"]` | Activity types this endpoint receives. |
| `EnvironmentId`, `GameId` | all | Narrow an endpoint to one environment or game. |
| `PollSeconds` | 5 | How often the worker scans and sends. |
| `MaximumAttempts` | 10 | Attempts before a delivery is marked failed. |
| `RetentionDays` | 14 | Delivery rows older than this are purged. |
| `AllowInsecureHttp` | false | Development only. Production URLs must be HTTPS. |

The worker only notifies tenants listed in `EventWorker:AuthorizedTenants`.
Redirects are never followed.

## Verify generic webhooks

Generic endpoints receive the JSON payload with these headers:

| Header | Value |
|---|---|
| `X-Certael-Event` | Activity type, for example `CaseOpened` |
| `X-Certael-Delivery` | Delivery ID (use it to drop duplicates) |
| `X-Certael-Timestamp` | Unix seconds |
| `X-Certael-Signature` | `v1=` + hex HMAC-SHA256 of `"{timestamp}.{body}"` |

Reject requests whose timestamp is more than five minutes old, compute the HMAC
with your secret, and compare in constant time:

```python
import hmac, hashlib, time
def verify(secret: bytes, timestamp: str, body: bytes, signature: str) -> bool:
    if abs(time.time() - int(timestamp)) > 300:
        return False
    expected = "v1=" + hmac.new(secret, timestamp.encode() + b"." + body, hashlib.sha256).hexdigest()
    return hmac.compare_digest(expected, signature)
```
