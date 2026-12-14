# Player reports

After the [0.5.0-alpha.1 API reaches 028](platform-upgrade.md#validate-before-reopening-play), submit a staging report, confirm it appears once in the correct studio and verify a [test notification](notifications.md) before enabling real delivery.

Players can report suspected cheaters. Your **authenticated game server** relays
each report to Certael; clients never call Certael directly.

## Rules

- A report is an untrusted claim. Certael stores it as `ClientOnly` evidence.
- The verdict engine caps client-only evidence, so reports alone can reach a
  **manual-review case** at most. They never trigger a restriction or a ban.
- One reporter can report one player once per match. Repeats return
  `duplicate: true` and do not count twice.
- Players cannot report themselves.
- Reporter identities are stored only as a domain-separated SHA-256 digest.
  Operators can count distinct reporters without seeing who reported whom.

## Submit a report

```http
POST /v1/player-reports
Authorization: Bearer <certificate-bound workload token with player-reports:submit>

{
  "tenantId": "studio",
  "gameId": "arena",
  "environmentId": "production",
  "reportedSubject": "player_8104",
  "reporterSubject": "player_7720",
  "matchId": "match-400",
  "category": "wallhack",
  "description": "Tracked me through two walls."
}
```

`category` is your own identifier (letters, digits, `.`, `_`, `-`; up to 64
characters). `description` is optional free text up to 2,000 characters; treat it
as player-written content.

Response:

```json
{ "reportId": "…", "duplicate": false, "escalated": true, "caseId": "…" }
```

Validate in your game server that the reporter really took part in the match
before relaying the report. Certael cannot know that.

## Escalation

When `EscalationThreshold` distinct players report the same subject within
`EscalationWindowHours`, Certael:

1. builds a replayable evidence bundle (one `DeveloperReport` finding per report,
   rule ID `player-report.<category>`);
2. opens a case, or adds evidence to the open case for that player and policy;
3. marks the contributing reports `Escalated` and links them to the case.

| Setting | Default |
|---|---|
| `PlayerReports:AutoEscalate` | `true` |
| `PlayerReports:EscalationThreshold` | `5` distinct reporters |
| `PlayerReports:EscalationWindowHours` | `24` |
| `PlayerReports:RetentionDays` | `30` |
| `PlayerReports:PolicyId`, `PolicyVersion` | `default`, `1` |

Each report contributes `ceil(50 / threshold)` risk, so the threshold lands
exactly on the manual-review band.

## Triage in the console

**Player reports** lists reports by state, category, and player. Operators with
`player-reports:triage` can dismiss a report (it stops counting toward
escalation) or link it to an existing case. Every triage writes an audit event.

## Privacy

`POST /v1/admin/privacy/delete-player` deletes reports about the player and
reports the player submitted. Reports expire after `RetentionDays`.
