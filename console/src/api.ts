export type CaseState = 'Open' | 'InReview' | 'Resolved' | 'Dismissed'
export type CaseDisposition =
  | 'ConfirmedAbuse'
  | 'FalsePositive'
  | 'ExpectedBehavior'
  | 'InsufficientEvidence'
  | 'Duplicate'

export interface OperatorSession {
  subject: string
  name: string | null
  tenantId: string
  environmentId: string
  scopes: string[]
}

export interface CaseSummary {
  caseId: string
  tenantId: string
  gameId: string
  environmentId: string
  playerSubject: string
  title: string
  summary: string
  state: CaseState
  signedPolicyId: string
  signedPolicyVersion: string
  assignedTo: string | null
  version: number
  createdAt: string
  updatedAt: string
  resolvedAt: string | null
  category: string
  metadata: CaseMetadataValue[] | null
  highestRisk: number
  highestConfidence: number
  ruleIds: string[] | null
  signalFamilies: string[] | null
}

export type CaseMetadataType = 'Text' | 'Number' | 'Boolean' | 'DateTime' | 'Enumeration' | 'Identifier'
export interface CaseMetadataValue {
  key: string
  type: CaseMetadataType
  value: string
  sensitive: boolean
  searchable: boolean
}

export interface CaseQueuePage {
  items: CaseSummary[]
  nextCursor: string | null
  hasMore: boolean
}

export interface CaseQueueFilters {
  state?: string
  search?: string
  category?: string
  ruleId?: string
  signalFamily?: string
  sortBy?: 'UpdatedAt' | 'CreatedAt' | 'Risk' | 'Confidence' | 'Rule' | 'Signal'
  sortDirection?: 'Ascending' | 'Descending'
  cursor?: string
  pageSize?: number
}

export interface CaseCategoryDefinition {
  key: string
  displayName: string
  description: string
  enabled: boolean
  sortOrder: number
  version: number
  updatedAt: string
}

export interface CaseMetadataDefinition {
  key: string
  label: string
  type: CaseMetadataType
  enumerationValues: string[]
  sensitive: boolean
  searchable: boolean
  required: boolean
  enabled: boolean
  version: number
  updatedAt: string
}

export interface CaseSettingsSnapshot {
  scope: { tenantId: string; gameId: string; environmentId: string }
  categories: CaseCategoryDefinition[]
  metadataDefinitions: CaseMetadataDefinition[]
}

export interface CaseEvidence {
  verdictId: string
  findingId: string | null
  ruleId: string
  ruleVersion: string
  signalFamily: string | null
  trust: string | null
  riskContribution: number | null
  confidence: number | null
  observedAt: string
  replayDigest: string
  fieldsJson: string
}

export interface CaseNote {
  noteId: string
  authorSubject: string
  body: string
  createdAt: string
}

export interface CaseActivity {
  activityId: string
  actorSubject: string
  activityType: string
  reason: string
  detailsJson: string
  occurredAt: string
}

export interface BoundedAction {
  boundedActionId: string
  kind: string
  targetType: string
  targetId: string
  reason: string
  requestedBy: string
  approvedBy: string
  status: string
  publicResult: string | null
  requestedAt: string
  completedAt: string | null
}

export interface CaseDetail {
  case: CaseSummary
  evidence: CaseEvidence[]
  notes: CaseNote[]
  activity: CaseActivity[]
  actions: BoundedAction[]
}

export class ApiError extends Error {
  constructor(public status: number, message: string) {
    super(message)
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, { credentials: 'same-origin', ...init })
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { error?: string; title?: string } | null
    throw new ApiError(response.status, problem?.error ?? problem?.title ?? `Request failed (${response.status})`)
  }
  if (response.status === 204) return undefined as T
  return await response.json() as T
}

let antiforgeryToken: string | null = null
async function csrf(): Promise<string> {
  if (antiforgeryToken) return antiforgeryToken
  const value = await request<{ requestToken: string }>('/bff/antiforgery')
  antiforgeryToken = value.requestToken
  return antiforgeryToken
}

export const api = {
  session: () => request<OperatorSession>('/bff/session'),
  casePage: (session: OperatorSession, filters: CaseQueueFilters) => {
    const query = new URLSearchParams({
      tenantId: session.tenantId,
      environmentId: session.environmentId,
      pageSize: String(filters.pageSize ?? 25),
    })
    if (filters.state) query.set('state', filters.state)
    if (filters.search) query.set('search', filters.search)
    if (filters.category) query.set('category', filters.category)
    if (filters.ruleId) query.set('ruleId', filters.ruleId)
    if (filters.signalFamily) query.set('signalFamily', filters.signalFamily)
    if (filters.sortBy) query.set('sortBy', filters.sortBy)
    if (filters.sortDirection) query.set('sortDirection', filters.sortDirection)
    if (filters.cursor) query.set('cursor', filters.cursor)
    return request<CaseQueuePage>(`/bff/api/cases/page?${query}`)
  },
  case: (session: OperatorSession, caseId: string) => {
    const query = new URLSearchParams({ tenantId: session.tenantId, environmentId: session.environmentId })
    return request<CaseDetail>(`/bff/api/cases/${caseId}?${query}`)
  },
  mutate: async <T>(caseId: string, path: string, body: object) => request<T>(
    `/bff/api/cases/${caseId}/${path}`,
    {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Certael-CSRF': await csrf() },
      body: JSON.stringify(body),
    },
  ),
  updateMetadata: async (caseId: string, body: object) => request<CaseSummary>(
    `/bff/api/cases/${caseId}/metadata`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', 'X-Certael-CSRF': await csrf() },
      body: JSON.stringify(body),
    }),
  caseSettings: (session: OperatorSession, gameId: string) => {
    const query = new URLSearchParams({ tenantId: session.tenantId, gameId, environmentId: session.environmentId })
    return request<CaseSettingsSnapshot>(`/bff/api/case-settings?${query}`)
  },
  upsertCategory: async (key: string, body: object) => request<CaseCategoryDefinition>(
    `/bff/api/case-settings/categories/${encodeURIComponent(key)}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', 'X-Certael-CSRF': await csrf() },
      body: JSON.stringify(body),
    }),
  upsertMetadataDefinition: async (key: string, body: object) => request<CaseMetadataDefinition>(
    `/bff/api/case-settings/metadata/${encodeURIComponent(key)}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', 'X-Certael-CSRF': await csrf() },
      body: JSON.stringify(body),
    }),
}

// ---- Operator platform views -------------------------------------------------

export interface Page<T> { items: T[]; nextCursor: string | null; hasMore: boolean }

export interface OperatorOverview {
  generatedAt: string
  openCases: number
  inReviewCases: number
  casesOpenedLast24Hours: number
  activeSessions: number
  activeAgentSessions: number
  findingsLast24Hours: number
  economyFindingsLast24Hours: number
  relationshipFindingsLast24Hours: number
  failedAuditEventsLast24Hours: number
  openPlayerReports: number
  failedNotificationsLast24Hours: number
  casesOpenedByDay: { day: string; count: number }[]
  findingsBySignalFamily: { label: string; count: number }[]
}

export interface EconomyFinding {
  findingId: string; gameId: string; environmentId: string; ruleId: string; ruleVersion: string
  profileId: string; profileVersion: string; profileStage: string; eventCount: number
  authoritativeFieldsJson: string; windowStart: string; windowEnd: string; replayDigest: string
  createdAt: string
}

export interface RelationshipFinding {
  findingId: string; gameId: string; environmentId: string; ruleId: string; ruleVersion: string
  profileId: string; profileVersion: string; profileStage: string; windowDays: number
  eventCount: number; baselineVersion: string; threshold: string; replayDigest: string; createdAt: string
}

export interface RelationshipGraphEdge {
  sourceSubject: string; targetSubject: string; edgeKind: string; totalWeight: number
  eventCount: number; lastObservedAt: string
}
export interface RelationshipGraph {
  gameId: string; environmentId: string; since: string; focusSubject: string | null
  edges: RelationshipGraphEdge[]; truncated: boolean
}

export type DeploymentStage = 'Draft' | 'Shadow' | 'Canary' | 'Enforced' | 'Retired'

export interface AgentPolicy {
  policyId: string; gameId: string; environmentId: string; requirementMode: string
  heartbeatSeconds: number; reportSeconds: number; disconnectGraceSeconds: number
  minimumAgentVersion: string; expiresAt: string; stage: DeploymentStage; canaryPercentage: number
  approvalCount: number; digest: string; createdAt: string; createdBy: string; updatedAt: string
  updatedBy: string
}

export interface AgentBuild {
  gameId: string; environmentId: string; buildId: string; registeredAt: string; registeredBy: string
  revokedAt: string | null; revokedBy: string | null; hasSignedManifest: boolean
}

export interface SignedConfiguration {
  kind: string; artifactId: string; version: string; gameId: string; environmentId: string
  stage: DeploymentStage; canaryPercentage: number; approvalCount: number; digest: string
  signingKeyId: string; active: boolean; createdAt: string; createdBy: string; updatedAt: string
  updatedBy: string
}

export interface SessionRecord {
  sessionId: string; gameId: string; environmentId: string; playerSubject: string; matchId: string
  authoritativeServerId: string; buildId: string; signingKeyId: string; protectionProfileId: string
  createdAt: string; expiresAt: string; absoluteExpiresAt: string | null; revokedAt: string | null
  status: 'Active' | 'Expired' | 'Revoked'
}

export interface AuditRecord {
  auditId: string; operatorSubject: string; operation: string; resourceType: string
  resourceId: string; reason: string; beforeDigest: string | null; afterDigest: string | null
  requestId: string; occurredAt: string; succeeded: boolean; sourceNetwork: string | null
  workloadIdentity: string | null
}

export type PlayerReportState = 'Open' | 'Escalated' | 'Dismissed'
export interface PlayerReport {
  reportId: string; gameId: string; environmentId: string; reportedSubject: string
  reporterDigest: string; matchId: string | null; category: string; description: string | null
  submittedBy: string; state: PlayerReportState; linkedCaseId: string | null
  triagedBy: string | null; triageReason: string | null; triagedAt: string | null
  createdAt: string; expiresAt: string
}

export interface CompatibilityStatus {
  product: string; version: string; protocolVersion: number; state: string; reason: string
  recommendedVersion: string | null; manifestRevision: number; manifestExpiresAt?: string
  allowsNewProtectedSession: boolean
}

export interface NotificationDelivery {
  deliveryId: string; endpointName: string; eventType: string; sourceId: string; state: string
  attempts: number; nextAttemptAt: string; lastStatus: number | null; lastError: string | null
  createdAt: string; deliveredAt: string | null
}

export interface TenancySnapshot {
  tenant: { tenantId: string; displayName: string | null; enabled: boolean } | null
  games: { gameId: string; displayName: string; enabled: boolean; version: number; updatedAt: string; updatedBy: string }[]
  environments: { environmentId: string; displayName: string; tier: string; enabled: boolean; version: number; updatedAt: string; updatedBy: string }[]
  bindings: { gameId: string; environmentId: string; enabled: boolean; version: number; updatedAt: string; updatedBy: string }[]
}

export type Query = Record<string, string | number | boolean | undefined | null>

function scoped(session: OperatorSession, extra: Query = {}) {
  const query = new URLSearchParams({ tenantId: session.tenantId, environmentId: session.environmentId })
  for (const [key, value] of Object.entries(extra))
    if (value !== undefined && value !== null && value !== '') query.set(key, String(value))
  return query
}

async function send<T>(method: 'POST' | 'PUT', path: string, body: object) {
  return request<T>(path, {
    method,
    headers: { 'Content-Type': 'application/json', 'X-Certael-CSRF': await csrf() },
    body: JSON.stringify(body),
  })
}

export const operations = {
  overview: (session: OperatorSession) => request<OperatorOverview>(`/bff/api/overview?${scoped(session)}`),
  economyFindings: (session: OperatorSession, filters: Query) =>
    request<Page<EconomyFinding>>(`/bff/api/economy/findings?${scoped(session, filters)}`),
  relationshipFindings: (session: OperatorSession, filters: Query) =>
    request<Page<RelationshipFinding>>(`/bff/api/relationships/findings?${scoped(session, filters)}`),
  relationshipGraph: (session: OperatorSession, filters: Query) =>
    request<RelationshipGraph>(`/bff/api/relationships/graph?${scoped(session, filters)}`),
  agentPolicies: (session: OperatorSession) =>
    request<AgentPolicy[]>(`/bff/api/admin/agent-policies?${scoped(session)}`),
  agentPolicyAction: (policyId: string, action: 'approve' | 'promote' | 'retire', body: object) =>
    send<AgentPolicy>('POST', `/bff/api/admin/agent-policies/${encodeURIComponent(policyId)}/${action}`, body),
  agentBuilds: (session: OperatorSession) =>
    request<AgentBuild[]>(`/bff/api/admin/agent-builds?${scoped(session)}`),
  revokeAgentBuild: (body: object) => send<void>('POST', '/bff/api/admin/agent-builds/revoke', body),
  configurations: (session: OperatorSession, kind?: string) =>
    request<SignedConfiguration[]>(`/bff/api/admin/configurations?${scoped(session, { kind })}`),
  configurationAction: (kind: string, artifactId: string, version: string,
    action: 'approve' | 'promote' | 'retire', body: object) =>
    send<SignedConfiguration>('POST', `/bff/api/admin/configurations/${encodeURIComponent(kind)}/${encodeURIComponent(artifactId)}/${encodeURIComponent(version)}/${action}`, body),
  configurationRollback: (kind: string, body: object) =>
    send<SignedConfiguration>('POST', `/bff/api/admin/configurations/${encodeURIComponent(kind)}/rollback`, body),
  sessions: (session: OperatorSession, filters: Query) =>
    request<Page<SessionRecord>>(`/bff/api/admin/sessions?${scoped(session, filters)}`),
  revokeSession: (sessionId: string, body: object) =>
    send<void>('POST', `/bff/api/admin/sessions/${encodeURIComponent(sessionId)}/revoke`, body),
  audit: (session: OperatorSession, filters: Query) =>
    request<Page<AuditRecord>>(`/bff/api/audit/page?${scoped(session, filters)}`),
  exportPlayer: async (session: OperatorSession, playerSubject: string) => {
    const response = await fetch(`/bff/api/admin/privacy/export-player?${scoped(session, { playerSubject })}`,
      { credentials: 'same-origin' })
    if (!response.ok) throw new ApiError(response.status, `Export failed (${response.status})`)
    return await response.blob()
  },
  deletePlayer: (body: object) =>
    send<Record<string, number | boolean>>('POST', '/bff/api/admin/privacy/delete-player', body),
  compatibility: () => request<CompatibilityStatus>('/bff/api/status/compatibility'),
  checkCompatibility: (body: object) => send<CompatibilityStatus>('POST', '/bff/api/admin/compatibility/check', body),
  notifications: (session: OperatorSession) =>
    request<NotificationDelivery[]>(`/bff/api/notifications/deliveries?${scoped(session, { maximum: 100 })}`),
  playerReports: (session: OperatorSession, filters: Query) =>
    request<Page<PlayerReport>>(`/bff/api/player-reports?${scoped(session, filters)}`),
  triageReport: (reportId: string, body: object) =>
    send<PlayerReport>('POST', `/bff/api/player-reports/${reportId}/triage`, body),
  tenancy: (session: OperatorSession) => request<TenancySnapshot>(`/bff/api/admin/tenancy?${scoped(session)}`),
  upsertGame: (gameId: string, body: object) =>
    send<unknown>('PUT', `/bff/api/admin/tenancy/games/${encodeURIComponent(gameId)}`, body),
  upsertEnvironment: (environmentId: string, body: object) =>
    send<unknown>('PUT', `/bff/api/admin/tenancy/environments/${encodeURIComponent(environmentId)}`, body),
  upsertBinding: (gameId: string, environmentId: string, body: object) =>
    send<unknown>('PUT', `/bff/api/admin/tenancy/bindings/${encodeURIComponent(gameId)}/${encodeURIComponent(environmentId)}`, body),
}
