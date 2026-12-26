import { expect, test } from 'vitest'
import { parseTrial, recommendation } from './trial'

const group = { compared: 5, baseline: 1, candidate: 2, added: 1, removed: 0, unresolved: 0 }
const sample = { tenant: 't', environment: 'dev', game: 'arena', pack: 'rules', schema: 'certael.trial.v1',
  baseline: 'a'.repeat(64), candidate: 'b'.repeat(64), groups: { legitimate: group, abuse: group, unknown: group } }

test('blocks cross-environment reports and inconsistent totals', () => {
  expect(() => parseTrial(JSON.stringify(sample), 't', 'prod')).toThrow()
  const bad = { ...sample, groups: { ...sample.groups, abuse: { ...group, candidate: 5 } } }
  expect(() => parseTrial(JSON.stringify(bad), 't', 'dev')).toThrow()
})
test('prioritizes missing evidence and legitimate flags', () => {
  const data = parseTrial(JSON.stringify(sample), 't', 'dev')
  expect(recommendation(data)).toMatch(/legitimate/)
  data.groups.unknown.unresolved = 1
  expect(recommendation(data)).toMatch(/missing/)
})
