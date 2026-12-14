import { describe, expect, it } from 'vitest'
import { compactJson, formatInstant, formatWindow, humanize, initials, relativeFromNow, relativeTime, sentence, shortDigest, shortId } from './format'

describe('identifiers', () => {
  it('keeps the last 12 hex characters of an ID in uppercase', () => {
    expect(shortId('00000000-0000-4000-8000-0000000000ab')).toBe('0000000000AB')
    expect(shortId('finding-01')).toBe('FINDING01')
  })

  it('shortens long digests and strips base64 padding', () => {
    expect(shortDigest('sha256:ec89b6d207798fdb45cf0a9487285b1e')).toBe('sha256:ec…85b1e')
    expect(shortDigest('abc==')).toBe('abc')
  })
})

describe('time', () => {
  const now = Date.parse('2026-11-14T12:00:00Z')
  it('formats aligned UTC instants', () => {
    expect(formatInstant('2026-10-20T06:30:19.123Z')).toBe('2026-10-20 06:30:19')
  })

  it('describes age coarsely', () => {
    expect(relativeTime('2026-11-14T11:59:50Z', now)).toBe('now')
    expect(relativeTime('2026-11-14T11:55:00Z', now)).toBe('5m ago')
    expect(relativeTime('2026-11-14T09:00:00Z', now)).toBe('3h ago')
    expect(relativeTime('2026-11-12T12:00:00Z', now)).toBe('2d ago')
    expect(relativeTime('2026-11-15T12:00:00Z', now)).toBe('now')
  })

  it('describes future times for retries', () => {
    expect(relativeFromNow('2026-11-14T12:20:00Z', now)).toBe('in 20m')
    expect(relativeFromNow('2026-11-14T15:00:00Z', now)).toBe('in 3h')
    expect(relativeFromNow('2026-11-14T11:00:00Z', now)).toBe('1h ago')
  })

  it('prints a same-day window with the date once', () => {
    const text = formatWindow('2026-10-20T00:02:00Z', '2026-10-20T06:32:00Z')
    expect(text).toMatch(/00:02 to 06:32 UTC$/)
    expect(text.match(/2026/g)).toHaveLength(1)
  })

  it('prints both dates for a window across days', () => {
    expect(formatWindow('2026-10-19T23:00:00Z', '2026-10-20T01:00:00Z').match(/2026/g)).toHaveLength(2)
  })
})

describe('text', () => {
  it('turns API enums into sentence case words', () => {
    expect(humanize('ConfirmedAbuse')).toBe('confirmed abuse')
    expect(sentence('EconomyAnomaly')).toBe('Economy anomaly')
  })

  it('flattens authoritative fields and tolerates bad JSON', () => {
    expect(compactJson('{"asset":"gold","net":0}')).toBe('asset=gold · net=0')
    expect(compactJson('{}')).toBe('No fields')
    expect(compactJson('not json')).toBe('not json')
    expect(compactJson('[1,2]')).toBe('[1,2]')
  })

  it('builds two-letter initials', () => {
    expect(initials('Morgan Rivera')).toBe('MR')
    expect(initials('operator.rivera')).toBe('OR')
    expect(initials('qa')).toBe('QA')
  })
})
