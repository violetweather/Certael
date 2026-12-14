import { createServer } from 'node:http'
import { readFile, stat } from 'node:fs/promises'
import { extname, join, normalize, resolve } from 'node:path'

const now = Date.now()
const iso = minutes => new Date(now - minutes * 60_000).toISOString()
const cases = Array.from({ length: 36 }, (_, index) => ({
  caseId: `00000000-0000-4000-8000-${String(index + 1).padStart(12, '0')}`,
  tenantId: 'qa-tenant', gameId: 'arena', environmentId: 'staging',
  playerSubject: `player_${String(8100 + index)}`,
  title: index % 3 === 0 ? 'Circular transfer pattern across reward accounts'
    : index % 3 === 1 ? 'Repeated authoritative reward redemption'
      : 'Impossible progression sequence',
  summary: 'Signed policy threshold recommends manual review of the authoritative event chain.',
  state: index % 4 === 0 ? 'InReview' : 'Open',
  signedPolicyId: 'economy-review', signedPolicyVersion: '2026.07.1',
  assignedTo: index % 3 === 0 ? 'operator.rivera' : null, version: 3,
  createdAt: iso(220 + index), updatedAt: iso(4 + index), resolvedAt: null,
  category: index % 2 === 0 ? 'economy' : 'progression',
  metadata: [{ key: 'region', type: 'Enumeration', value: index % 2 ? 'eu-west' : 'us-central', sensitive: false, searchable: true }],
  highestRisk: 92 - index, highestConfidence: .96 - index / 100,
  ruleIds: [index % 2 ? 'reward-velocity' : 'circular-transfer'],
  signalFamilies: [index % 2 ? 'BehavioralAnomaly' : 'EconomyAnomaly'],
}))

const settings = {
  scope: { tenantId: 'qa-tenant', gameId: 'arena', environmentId: 'staging' },
  categories: [
    { key: 'economy', displayName: 'Economy abuse', description: 'Trades, rewards, lineage, and marketplace findings.', enabled: true, sortOrder: 10, version: 2, updatedAt: iso(30) },
    { key: 'progression', displayName: 'Progression', description: 'Impossible or repeated progression findings.', enabled: true, sortOrder: 20, version: 1, updatedAt: iso(30) },
  ],
  metadataDefinitions: [
    { key: 'region', label: 'Region', type: 'Enumeration', enumerationValues: ['us-central', 'eu-west', 'ap-southeast'], sensitive: false, searchable: true, required: true, enabled: true, version: 2, updatedAt: iso(30) },
    { key: 'marketplace_listing', label: 'Marketplace listing', type: 'Identifier', enumerationValues: [], sensitive: false, searchable: true, required: false, enabled: true, version: 1, updatedAt: iso(30) },
    { key: 'escalated', label: 'Escalated review', type: 'Boolean', enumerationValues: [], sensitive: false, searchable: false, required: false, enabled: true, version: 1, updatedAt: iso(30) },
  ],
}

const detail = item => ({
  case: item,
  evidence: [
    { verdictId: 'verdict-01', findingId: 'finding-01', ruleId: 'circular-transfer', ruleVersion: '4.2.0', signalFamily: 'Economy', trust: 'Authoritative', riskContribution: 0.78, confidence: 0.96, observedAt: iso(12), replayDigest: 'sha256:ec89b6d207798fdb45cf0a9487285b1e', fieldsJson: '{"window":"7d","edgeCount":6,"conserved":true}' },
    { verdictId: 'verdict-02', findingId: 'finding-02', ruleId: 'reward-velocity', ruleVersion: '2.1.3', signalFamily: 'Progression', trust: 'Authoritative', riskContribution: 0.43, confidence: 0.89, observedAt: iso(18), replayDigest: 'sha256:877752e61be77861c4b4121f7f6f09af', fieldsJson: '{"window":"15m","rewards":14}' },
  ],
  notes: [{ noteId: 'note-01', authorSubject: 'operator.rivera', body: 'Transfer sequence aligns with the finding. Awaiting marketplace context before disposition.', createdAt: iso(7) }],
  activity: [
    { activityId: 'activity-01', actorSubject: 'policy:economy-review', activityType: 'CaseOpened', reason: 'Signed manual-review threshold reached', detailsJson: '{"policyVersion":"2026.07.1"}', occurredAt: iso(21) },
    { activityId: 'activity-02', actorSubject: 'operator.rivera', activityType: 'Assigned', reason: 'Queue triage', detailsJson: '{}', occurredAt: iso(8) },
  ],
  actions: [],
})

const digest = seed => seed.repeat(64).slice(0, 64)
const page = items => ({ items, nextCursor: null, hasMore: false })
const operationsFixture = (url, method) => {
  if (method !== 'GET' && url.pathname.startsWith('/bff/api/')) return {}
  switch (url.pathname) {
    case '/bff/api/overview': return {
      generatedAt: iso(0), openCases: 27, inReviewCases: 9, casesOpenedLast24Hours: 6, activeSessions: 1843,
      activeAgentSessions: 1211, findingsLast24Hours: 412, economyFindingsLast24Hours: 31,
      relationshipFindingsLast24Hours: 7, failedAuditEventsLast24Hours: 0, openPlayerReports: 14,
      failedNotificationsLast24Hours: 1,
      casesOpenedByDay: Array.from({ length: 14 }, (_, index) => ({
        day: new Date(now - (13 - index) * 86_400_000).toISOString().slice(0, 10) + 'T00:00:00Z', count: (index * 7) % 9 })),
      findingsBySignalFamily: [{ label: 'AuthoritativeContradiction', count: 211 }, { label: 'EconomyAnomaly', count: 96 },
        { label: 'ProtocolViolation', count: 64 }, { label: 'DeveloperReport', count: 22 }, { label: 'RuntimeIntegrity', count: 19 }],
    }
    case '/bff/api/economy/findings': return page(Array.from({ length: 8 }, (_, index) => ({
      findingId: `10000000-0000-4000-8000-${String(index).padStart(12, '0')}`, gameId: 'arena', environmentId: 'staging',
      ruleId: index % 2 ? 'reward-velocity' : 'circular-transfer', ruleVersion: '4.2.0', profileId: 'economy-review',
      profileVersion: '2026.07.1', profileStage: index % 3 ? 'Enforced' : 'Shadow', eventCount: 6 + index,
      authoritativeFieldsJson: '{"asset":"gold","net":"0"}', windowStart: iso(400), windowEnd: iso(10 + index),
      replayDigest: digest('ec89b6d2'), createdAt: iso(10 + index) })))
    case '/bff/api/relationships/findings': return page([{ findingId: '20000000-0000-4000-8000-000000000001',
      gameId: 'arena', environmentId: 'staging', ruleId: 'win-trading', ruleVersion: '1.0.0', profileId: 'collusion',
      profileVersion: '1', profileStage: 'Canary', windowDays: 30, eventCount: 42, baselineVersion: '2026.07',
      threshold: 'p99.5', replayDigest: digest('877752e6'), createdAt: iso(55) }])
    case '/bff/api/relationships/graph': return { gameId: 'arena', environmentId: 'staging', since: iso(43_200),
      focusSubject: url.searchParams.get('playerSubject') || null, truncated: false,
      edges: Array.from({ length: 18 }, (_, index) => ({ sourceSubject: `player_${8100 + (index % 6)}`,
        targetSubject: `player_${8106 + (index % 5)}`, edgeKind: ['Match', 'Trade', 'Gift', 'Party'][index % 4],
        totalWeight: 3 + index * 4, eventCount: 2 + index, lastObservedAt: iso(index * 30) })) }
    case '/bff/api/admin/configurations': return [
      { kind: 'RulePack', artifactId: 'arena-rules', version: '3.1.0', gameId: 'arena', environmentId: 'staging', stage: 'Enforced', canaryPercentage: 0, approvalCount: 2, digest: digest('A1B2C3D4'), signingKeyId: 'rules-2026-q3', active: true, createdAt: iso(9000), createdBy: 'release-bot', updatedAt: iso(3000), updatedBy: 'operator.rivera' },
      { kind: 'RulePack', artifactId: 'arena-rules', version: '3.2.0', gameId: 'arena', environmentId: 'staging', stage: 'Canary', canaryPercentage: 10, approvalCount: 1, digest: digest('B1B2C3D4'), signingKeyId: 'rules-2026-q3', active: false, createdAt: iso(600), createdBy: 'release-bot', updatedAt: iso(60), updatedBy: 'operator.chen' },
      { kind: 'ProtectionProfile', artifactId: 'competitive', version: '1.0.0', gameId: 'arena', environmentId: 'staging', stage: 'Shadow', canaryPercentage: 0, approvalCount: 0, digest: digest('C1B2C3D4'), signingKeyId: 'rules-2026-q3', active: false, createdAt: iso(120), createdBy: 'release-bot', updatedAt: iso(120), updatedBy: 'release-bot' }]
    case '/bff/api/admin/agent-policies': return [
      { policyId: 'arena-ranked-required', gameId: 'arena', environmentId: 'staging', requirementMode: 'Required', heartbeatSeconds: 15, reportSeconds: 60, disconnectGraceSeconds: 30, minimumAgentVersion: '0.4.0', expiresAt: new Date(now + 30 * 86_400_000).toISOString(), stage: 'Enforced', canaryPercentage: 0, approvalCount: 2, digest: digest('D1B2C3D4'), createdAt: iso(9000), createdBy: 'release-bot', updatedAt: iso(4000), updatedBy: 'operator.rivera' }]
    case '/bff/api/admin/agent-builds': return [
      { gameId: 'arena', environmentId: 'staging', buildId: 'arena-2026.10.18-win64', registeredAt: iso(2000), registeredBy: 'ci-release', revokedAt: null, revokedBy: null, hasSignedManifest: true },
      { gameId: 'arena', environmentId: 'staging', buildId: 'arena-2026.10.02-win64', registeredAt: iso(26000), registeredBy: 'ci-release', revokedAt: iso(1990), revokedBy: 'operator.rivera', hasSignedManifest: true }]
    case '/bff/api/admin/sessions': return page(Array.from({ length: 12 }, (_, index) => ({
      sessionId: `3a9f${String(index).padStart(28, '0')}`, gameId: 'arena', environmentId: 'staging', playerSubject: `player_${8100 + index}`,
      matchId: `match-${400 + (index % 3)}`, authoritativeServerId: 'arena-eu-04', buildId: 'arena-2026.10.18-win64', signingKeyId: 'ticket-2026-10',
      protectionProfileId: 'competitive', createdAt: iso(index * 5), expiresAt: new Date(now + 20 * 60_000).toISOString(), absoluteExpiresAt: null,
      revokedAt: index === 4 ? iso(1) : null, status: index === 4 ? 'Revoked' : 'Active' })))
    case '/bff/api/audit/page': return page(Array.from({ length: 10 }, (_, index) => ({
      auditId: `40000000-0000-4000-8000-${String(index).padStart(12, '0')}`, operatorSubject: index % 2 ? 'operator.rivera' : 'operator.chen',
      operation: ['agent-policy.approve', 'configuration.promote', 'session.revoke.operator', 'privacy.player.delete', 'agent-build.revoke'][index % 5],
      resourceType: ['agent-policy', 'signed-configuration', 'session', 'player-subject', 'agent-build'][index % 5], resourceId: `resource-${index}`,
      reason: 'Reviewed against the release checklist.', beforeDigest: null, afterDigest: digest('f00dfeed'),
      requestId: `0HN${index}QA`, occurredAt: iso(index * 17), succeeded: index !== 3, sourceNetwork: '10.0.4.12', workloadIdentity: 'console' })))
    case '/bff/api/player-reports': return page(Array.from({ length: 6 }, (_, index) => ({
      reportId: `50000000-0000-4000-8000-${String(index).padStart(12, '0')}`, gameId: 'arena', environmentId: 'staging',
      reportedSubject: 'player_8104', reporterDigest: digest(`9c1e${index}`), matchId: `match-${400 + index}`,
      category: index % 2 ? 'aim-assist' : 'wallhack', description: index === 0 ? 'Tracked me through two walls.' : null,
      submittedBy: 'arena-eu-04', state: index === 5 ? 'Escalated' : 'Open', linkedCaseId: index === 5 ? cases[0].caseId : null,
      triagedBy: index === 5 ? 'certael-player-reports' : null, triageReason: null, triagedAt: null, createdAt: iso(index * 9), expiresAt: iso(-43_200) })))
    case '/bff/api/status/compatibility': return { product: 'core', version: '0.5.0-alpha.1', protocolVersion: 1,
      state: 'Supported', reason: 'SUPPORTED', recommendedVersion: null, manifestRevision: 7,
      manifestExpiresAt: new Date(now + 40 * 86_400_000).toISOString(), allowsNewProtectedSession: true }
    case '/bff/api/notifications/deliveries': return [
      { deliveryId: '60000000-0000-4000-8000-000000000001', endpointName: 'security-discord', eventType: 'CaseOpened', sourceId: 'activity-01', state: 'Delivered', attempts: 1, nextAttemptAt: iso(30), lastStatus: 204, lastError: null, createdAt: iso(30), deliveredAt: iso(30) },
      { deliveryId: '60000000-0000-4000-8000-000000000002', endpointName: 'oncall-email', eventType: 'CaseOpened', sourceId: 'activity-01', state: 'Failed', attempts: 10, nextAttemptAt: iso(5), lastStatus: null, lastError: 'SmtpException', createdAt: iso(30), deliveredAt: null }]
    case '/bff/api/admin/tenancy': return {
      tenant: { tenantId: 'qa-tenant', displayName: 'QA Studio', enabled: true },
      games: [{ gameId: 'arena', displayName: 'Arena', enabled: true, version: 1, updatedAt: iso(9000), updatedBy: 'operator.rivera' }],
      environments: [{ environmentId: 'staging', displayName: 'Staging', tier: 'Staging', enabled: true, version: 1, updatedAt: iso(9000), updatedBy: 'operator.rivera' },
        { environmentId: 'production', displayName: 'Production', tier: 'Production', enabled: true, version: 1, updatedAt: iso(9000), updatedBy: 'operator.rivera' }],
      bindings: [{ gameId: 'arena', environmentId: 'staging', enabled: true, version: 1, updatedAt: iso(9000), updatedBy: 'operator.rivera' }] }
    default: return null
  }
}

const send = (response, status, body) => {
  response.writeHead(status, { ...securityHeaders, 'content-type': 'application/json', 'cache-control': 'no-store' })
  response.end(body === undefined ? '' : JSON.stringify(body))
}

// The same security headers Certael.Console.Bff intends for every console response.
const securityHeaders = {
  'x-content-type-options': 'nosniff',
  'referrer-policy': 'no-referrer',
  'permissions-policy': 'camera=(), microphone=(), geolocation=()',
  'content-security-policy': "default-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'",
}
const contentTypes = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8', '.woff2': 'font/woff2', '.svg': 'image/svg+xml', '.png': 'image/png',
  '.json': 'application/json', '.map': 'application/json' }

// Optional: serve a production build (CERTAEL_FIXTURE_DIST=dist) with BFF-equivalent headers,
// so QA and end-to-end tests run the real bundle under the real Content-Security-Policy.
const distRoot = process.env.CERTAEL_FIXTURE_DIST ? resolve(process.env.CERTAEL_FIXTURE_DIST) : null
const serveStatic = async (url, response) => {
  const relative = normalize(decodeURIComponent(url.pathname)).replace(/^([/\\])+/, '')
  let file = join(distRoot, relative)
  if (!file.startsWith(distRoot)) file = join(distRoot, 'index.html')
  const info = await stat(file).catch(() => null)
  if (!info || !info.isFile()) file = join(distRoot, 'index.html')
  const body = await readFile(file)
  const html = extname(file) === '.html'
  response.writeHead(200, { ...securityHeaders, 'content-type': contentTypes[extname(file)] ?? 'application/octet-stream',
    'cache-control': html ? 'no-cache' : 'public,max-age=31536000,immutable' })
  response.end(body)
}

createServer((request, response) => {
  const url = new URL(request.url, 'http://127.0.0.1')
  if (distRoot && !url.pathname.startsWith('/bff/')) {
    serveStatic(url, response).catch(() => { response.writeHead(500); response.end() })
    return
  }
  if (url.pathname === '/bff/session') return send(response, 200, {
    subject: 'operator:qa', name: 'Morgan Rivera', tenantId: 'qa-tenant',
    environmentId: 'staging', scopes: ['evidence:read', 'cases:read', 'cases:write', 'cases:act',
      'overview:read', 'economy:read', 'agent-policies:read', 'agent-policies:approve', 'agent-builds:read',
      'agent-builds:revoke', 'configurations:read', 'configurations:approve', 'configurations:promote',
      'sessions:read', 'sessions:revoke:operator', 'audit:read', 'notifications:read', 'player-reports:read',
      'player-reports:triage', 'privacy:export', 'privacy:delete', 'tenancy:read', 'tenancy:write',
      'compatibility:read'],
  })
  if (url.pathname === '/bff/antiforgery') return send(response, 200, { requestToken: 'qa-browser-token' })
  if (url.pathname === '/bff/api/cases/page') {
    const state = url.searchParams.get('state')
    const search = url.searchParams.get('search')?.toLowerCase()
    const category = url.searchParams.get('category')?.toLowerCase()
    const rule = url.searchParams.get('ruleId')?.toLowerCase()
    const signal = url.searchParams.get('signalFamily')
    const filtered = cases.filter(item => (!state || item.state === state)
      && (!search || `${item.title} ${item.playerSubject} ${JSON.stringify(item.metadata)}`.toLowerCase().includes(search))
      && (!category || item.category.toLowerCase().includes(category))
      && (!rule || item.ruleIds.some(value => value.toLowerCase().includes(rule)))
      && (!signal || item.signalFamilies.includes(signal)))
    const pageSize = Number(url.searchParams.get('pageSize') ?? 25)
    const start = Number(url.searchParams.get('cursor') ?? 0)
    const items = filtered.slice(start, start + pageSize)
    return send(response, 200, { items, nextCursor: start + items.length < filtered.length ? String(start + items.length) : null,
      hasMore: start + items.length < filtered.length })
  }
  if (url.pathname === '/bff/api/case-settings' && request.method === 'GET') return send(response, 200, settings)
  if (url.pathname.startsWith('/bff/api/case-settings/') && request.method === 'PUT') return send(response, 200, { ok: true })
  if (/^\/bff\/api\/cases\/[^/]+\/metadata$/.test(url.pathname) && request.method === 'PUT') return send(response, 200, cases[0])
  const match = url.pathname.match(/^\/bff\/api\/cases\/([^/]+)$/)
  if (match) {
    const item = cases.find(value => value.caseId === match[1])
    return item ? send(response, 200, detail(item)) : send(response, 404, { title: 'Case not found' })
  }
  const routed = operationsFixture(url, request.method)
  if (routed) return send(response, 200, routed)
  return send(response, 404, { title: 'Fixture route not found' })
}).listen(Number(process.env.CERTAEL_FIXTURE_PORT ?? 7184), '127.0.0.1')
