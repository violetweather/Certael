export const labels = ['legitimate', 'abuse', 'unknown'] as const
type Counts = { compared: number; baseline: number; candidate: number; added: number; removed: number; unresolved: number }
type Report = {
  schema: string; tenant: string; environment: string; game: string; pack: string
  baseline: string; candidate: string; groups: Record<(typeof labels)[number], Counts>
}

export function parseTrial(raw: string, tenant: string, environment: string): Report {
  const data = JSON.parse(raw) as Report
  const validName = (s: string) => typeof s === 'string' && /^[a-z][a-z0-9._-]{0,127}$/.test(s)
  const digest = (s: string) => typeof s === 'string' && /^[a-f0-9]{64}$/.test(s)
  if (data.schema !== 'certael.trial.v1' || data.tenant !== tenant || data.environment !== environment ||
    !validName(data.pack) || !validName(data.game) || !digest(data.baseline) || !digest(data.candidate))
    throw new Error('Unexpected report scope')
  let total = 0
  for (const label of labels) {
    const { compared, baseline, candidate, added, removed, unresolved } = data.groups[label]
    if (![compared, baseline, candidate, added, removed, unresolved].every(n => Number.isSafeInteger(n) && n >= 0) ||
        removed > baseline || baseline + added > compared || candidate !== baseline + added - removed)
      throw new Error('Inconsistent counts')
    total += compared + unresolved
  }
  if (total < 1 || total > 10000) throw new Error('Unexpected total')
  return data
}

export function recommendation({ groups }: Report) {
  if (labels.some(label => groups[label].unresolved > 0)) return 'Resolve missing fields or uncovered actions before rollout.'
  if (groups.legitimate.added) return 'Hold rollout. Review the additional flags on legitimate actions.'
  if (groups.abuse.removed) return 'Hold rollout. The candidate missed previously flagged abuse.'
  if (!groups.legitimate.compared || !groups.abuse.compared) return 'Include examples of both legitimate actions and confirmed abuse.'
  return 'No regression in the labeled sample. Continue in shadow mode and review player impact.'
}
