# Tenants, games, and environments

After [upgrading to 0.5.0-alpha.1](platform-upgrade.md), verify each existing game and environment before enabling registry enforcement. For [multi-region operation](multi-region-continuity.md), map each permitted workload certificate to its tenant before starting the new coordinator. Verify each studio separately after control migration 003.

Certael scopes every record to a tenant and an environment from the caller's
token. The tenancy registry adds an explicit list of which games exist and where
each one may run.

## Objects

| Object | Managed by | Route |
|---|---|---|
| Tenant | Platform operator | `GET/PUT /v1/platform/tenants[/{tenantId}]` |
| Game | Tenant operator | `PUT /v1/admin/tenancy/games/{gameId}` |
| Environment (Development, Staging, Production) | Tenant operator | `PUT /v1/admin/tenancy/environments/{environmentId}` |
| Binding (game allowed in environment) | Tenant operator | `PUT /v1/admin/tenancy/bindings/{gameId}/{environmentId}` |
| Snapshot | Tenant operator | `GET /v1/admin/tenancy` |

Writes use optimistic versions: send `expectedVersion: 0` to create, or the
current version to update. A stale version returns `409`. Every write needs a
`reason` and is audited.

## Scopes

- `tenancy:read`, `tenancy:write` for tenant operators. The caller's
  `tenant_id` and `environment_id` claims select the tenant; the environment in
  the URL can be any environment of that tenant.
- `platform:tenants` for platform operators, and only when the caller's
  `tenant_id` equals `Tenancy:PlatformTenantId`. Leave that setting empty to turn
  platform routes off.

## Enforce the registry

Set `Tenancy:EnforceRegistry=true` to refuse ticket issuance unless the tenant,
game, environment, and binding all exist and are enabled. Refusals return
`403 GAME_ENVIRONMENT_NOT_REGISTERED` and increment
`certael.session.operations{operation=issue,outcome=unregistered}`.

Turn it on after you register every live game, or new sessions will fail.

## Worker processing

The tenant record also controls the workers: `enabled`,
`eventProcessingEnabled`, and `analyticsProcessingEnabled`. A worker processes a
tenant only when it is both listed in its `AuthorizedTenants` setting and enabled
in the catalog.
