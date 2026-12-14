import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { OperatorSession } from './api'

const session: OperatorSession = { subject: 'operator:qa', name: 'QA', tenantId: 'tenant one', environmentId: 'staging', scopes: [] }

type Call = { url: string; init?: RequestInit }
let calls: Call[]
let responses: Response[]

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
}

// api.ts caches the antiforgery token at module level; load a fresh copy per test.
async function load() {
  vi.resetModules()
  return await import('./api')
}

beforeEach(() => {
  calls = []
  responses = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    calls.push({ url, init })
    const next = responses.shift()
    if (!next) throw new Error(`Unexpected request to ${url}`)
    return next
  }))
})
afterEach(() => vi.unstubAllGlobals())

describe('request handling', () => {
  it('reads the session with same-origin credentials', async () => {
    const { api } = await load()
    responses.push(json(session))
    await expect(api.session()).resolves.toEqual(session)
    expect(calls[0]!.url).toBe('/bff/session')
    expect(calls[0]!.init?.credentials).toBe('same-origin')
  })

  it('turns a problem response into an ApiError with the server message', async () => {
    const { api, ApiError } = await load()
    responses.push(json({ error: 'Case is locked' }, 409))
    const error = await api.session().catch((value: unknown) => value)
    expect(error).toBeInstanceOf(ApiError)
    expect(error).toMatchObject({ status: 409, message: 'Case is locked' })
  })

  it('falls back to the problem title, then to the status code', async () => {
    const { api } = await load()
    responses.push(json({ title: 'Forbidden' }, 403))
    await expect(api.session()).rejects.toMatchObject({ status: 403, message: 'Forbidden' })
    responses.push(new Response('not json', { status: 502 }))
    await expect(api.session()).rejects.toMatchObject({ status: 502, message: 'Request failed (502)' })
  })

  it('returns undefined for 204 No Content', async () => {
    const { operations } = await load()
    responses.push(json({ requestToken: 'token' }), new Response(null, { status: 204 }))
    await expect(operations.revokeSession('session-1', { reason: 'test' })).resolves.toBeUndefined()
  })
})

describe('case queue query', () => {
  it('always scopes by tenant and environment and defaults the page size', async () => {
    const { api } = await load()
    responses.push(json({ items: [], nextCursor: null, hasMore: false }))
    await api.casePage(session, {})
    const url = new URL(calls[0]!.url, 'http://console')
    expect(url.pathname).toBe('/bff/api/cases/page')
    expect(Object.fromEntries(url.searchParams)).toEqual({ tenantId: 'tenant one', environmentId: 'staging', pageSize: '25' })
  })

  it('sends only the filters that are set', async () => {
    const { api } = await load()
    responses.push(json({ items: [], nextCursor: null, hasMore: false }))
    await api.casePage(session, { state: 'InReview', search: '', ruleId: 'circular-transfer', sortBy: 'Rule',
      sortDirection: 'Ascending', cursor: '25', pageSize: 50 })
    const params = new URL(calls[0]!.url, 'http://console').searchParams
    expect(params.get('state')).toBe('InReview')
    expect(params.has('search')).toBe(false)
    expect(params.get('ruleId')).toBe('circular-transfer')
    expect(params.get('sortBy')).toBe('Rule')
    expect(params.get('sortDirection')).toBe('Ascending')
    expect(params.get('cursor')).toBe('25')
    expect(params.get('pageSize')).toBe('50')
  })

  it('loads one case with its scope', async () => {
    const { api } = await load()
    responses.push(json({}))
    await api.case(session, 'abc')
    expect(calls[0]!.url).toBe('/bff/api/cases/abc?tenantId=tenant+one&environmentId=staging')
  })
})

describe('mutations and CSRF', () => {
  it('fetches the antiforgery token once and sends it on every mutation', async () => {
    const { api } = await load()
    responses.push(json({ requestToken: 'csrf-1' }), json({ ok: true }), json({ ok: true }))
    await api.mutate('case-1', 'notes', { body: 'one' })
    await api.updateMetadata('case-1', { reason: 'two' })
    expect(calls.map(call => call.url)).toEqual(['/bff/antiforgery', '/bff/api/cases/case-1/notes', '/bff/api/cases/case-1/metadata'])
    for (const call of calls.slice(1)) {
      expect((call.init?.headers as Record<string, string>)['X-Certael-CSRF']).toBe('csrf-1')
      expect((call.init?.headers as Record<string, string>)['Content-Type']).toBe('application/json')
    }
    expect(calls[1]!.init?.method).toBe('POST')
    expect(calls[2]!.init?.method).toBe('PUT')
    expect(JSON.parse(calls[1]!.init?.body as string)).toEqual({ body: 'one' })
  })

  it('encodes path segments taken from user input', async () => {
    const { api, operations } = await load()
    responses.push(json({ requestToken: 't' }), json({}), json({}), json({}))
    await api.upsertCategory('a/b', {})
    await operations.configurationAction('Rule Pack', 'id/1', '1.0 beta', 'promote', {})
    await operations.upsertBinding('game 1', 'env/2', {})
    expect(calls.slice(1).map(call => call.url)).toEqual([
      '/bff/api/case-settings/categories/a%2Fb',
      '/bff/api/admin/configurations/Rule%20Pack/id%2F1/1.0%20beta/promote',
      '/bff/api/admin/tenancy/bindings/game%201/env%2F2',
    ])
  })
})

describe('operations queries', () => {
  it('drops empty, null and undefined filters but keeps false and zero', async () => {
    const { operations } = await load()
    responses.push(json({ items: [], nextCursor: null, hasMore: false }))
    await operations.sessions(session, { playerSubject: '', matchId: null, gameId: undefined, activeOnly: false, pageSize: 0 })
    const params = new URL(calls[0]!.url, 'http://console').searchParams
    expect(Object.fromEntries(params)).toEqual({ tenantId: 'tenant one', environmentId: 'staging', activeOnly: 'false', pageSize: '0' })
  })

  it('caps notification deliveries at 100', async () => {
    const { operations } = await load()
    responses.push(json([]))
    await operations.notifications(session)
    expect(new URL(calls[0]!.url, 'http://console').searchParams.get('maximum')).toBe('100')
  })

  it('reports a failed export with its status', async () => {
    const { operations } = await load()
    responses.push(new Response('nope', { status: 403 }))
    await expect(operations.exportPlayer(session, 'player 1')).rejects.toMatchObject({ status: 403, message: 'Export failed (403)' })
    expect(calls[0]!.url).toContain('playerSubject=player+1')
  })
})
