import { describe, expect, it } from 'vitest'
import type { CaseMetadataDefinition } from '../api'
import {
  activityLabel, assignmentIntent, boundedAction, boundedActions, combinedTimeline, metadataPayload, nextTransition,
  pageSlice, parseCaseLink, parseEnumeration, sortLabel,
} from './cases'

describe('case workflow', () => {
  it('moves open to review, review to resolved, and anything else back to open', () => {
    expect(nextTransition('Open')).toMatchObject({ target: 'InReview', label: 'Begin review' })
    expect(nextTransition('InReview')).toMatchObject({ target: 'Resolved', label: 'Resolve case' })
    expect(nextTransition('Resolved')).toMatchObject({ target: 'Open', label: 'Reopen case' })
    expect(nextTransition('Dismissed')).toMatchObject({ target: 'Open', label: 'Reopen case' })
  })

  it('toggles assignment between the operator and nobody', () => {
    expect(assignmentIntent(null, 'me')).toMatchObject({ assignedTo: 'me', label: 'Assign to me' })
    expect(assignmentIntent('someone', 'me')).toMatchObject({ assignedTo: 'me', label: 'Take ownership' })
    expect(assignmentIntent('me', 'me')).toMatchObject({ assignedTo: null, label: 'Unassign' })
  })

  it('keeps the exact consequence wording for every bounded action', () => {
    expect(boundedAction('RevokeSession').consequence).toBe('Ends the current protected session; does not ban the player.')
    expect(boundedAction('TemporaryRestriction').consequence).toContain('never creates a permanent ban')
    expect(boundedAction('unknown').kind).toBe('RevokeSession')
    expect(boundedActions.filter(action => action.targetType === 'action').map(action => action.kind)).toEqual(['RejectAction'])
  })
})

describe('timeline', () => {
  it('merges evidence and activity in chronological order', () => {
    const entries = combinedTimeline({
      evidence: [{ verdictId: 'v1', findingId: 'f1', ruleId: 'rule', ruleVersion: '1.0', signalFamily: 'EconomyAnomaly',
        trust: null, riskContribution: null, confidence: null, observedAt: '2026-01-02T00:00:00Z', replayDigest: 'd', fieldsJson: '{}' },
      { verdictId: 'v2', findingId: null, ruleId: '', ruleVersion: '', signalFamily: null,
        trust: null, riskContribution: null, confidence: null, observedAt: '2026-01-04T00:00:00Z', replayDigest: 'd', fieldsJson: '{}' }],
      activity: [{ activityId: 'a1', actorSubject: 'op', activityType: 'CaseOpened', reason: 'threshold',
        detailsJson: '{}', occurredAt: '2026-01-03T00:00:00Z' }],
    })
    expect(entries.map(entry => [entry.id, entry.title, entry.kind])).toEqual([
      ['f1', 'Economy anomaly', 'evidence'], ['a1', 'Case opened', 'activity'], ['v2', 'Verdict created', 'evidence'],
    ])
    expect(entries[0]!.detail).toBe('rule · 1.0')
    expect(entries[2]!.detail).toBe('Immutable evidence bundle')
  })

  it('labels activity types in sentence case', () => {
    expect(activityLabel('BoundedActionApproved')).toBe('Bounded action approved')
  })
})

describe('metadata', () => {
  const definition = (key: string, type: CaseMetadataDefinition['type'], extra: Partial<CaseMetadataDefinition> = {}): CaseMetadataDefinition => ({
    key, label: key, type, enumerationValues: [], sensitive: false, searchable: true, required: false, enabled: true,
    version: 1, updatedAt: '', ...extra })

  it('sends booleans always, other fields only when they have a value', () => {
    const payload = metadataPayload([definition('flag', 'Boolean'), definition('region', 'Enumeration'),
      definition('note', 'Text'), definition('off', 'Text', { enabled: false })], { region: 'eu-west', note: '   ', off: 'x' })
    expect(payload).toEqual([
      { key: 'flag', type: 'Boolean', value: 'false', sensitive: false, searchable: true },
      { key: 'region', type: 'Enumeration', value: 'eu-west', sensitive: false, searchable: true },
    ])
  })

  it('parses enumeration values one per line', () => {
    expect(parseEnumeration(' us-central \n\neu-west\n  ')).toEqual(['us-central', 'eu-west'])
  })
})

describe('navigation helpers', () => {
  it('accepts only case IDs from a deep link', () => {
    expect(parseCaseLink('?case=00000000-0000-4000-8000-000000000001')).toBe('00000000-0000-4000-8000-000000000001')
    expect(parseCaseLink('?case=../../etc')).toBeNull()
    expect(parseCaseLink('')).toBeNull()
  })

  it('pages a list and clamps the page number', () => {
    const items = Array.from({ length: 30 }, (_, index) => index)
    expect(pageSlice(items, 2, 25)).toEqual({ items: [25, 26, 27, 28, 29], page: 2, totalPages: 2 })
    expect(pageSlice(items, 9, 25).page).toBe(2)
    expect(pageSlice([], 1, 25)).toEqual({ items: [], page: 1, totalPages: 1 })
  })

  it('describes the sort order in lowercase for the queue summary', () => {
    expect(sortLabel('Risk')).toBe('highest risk')
    expect(sortLabel('Other')).toBe('Other')
  })
})
