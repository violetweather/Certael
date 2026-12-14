/** Case workflow rules and view helpers. Pure; covered by cases.test.ts. */
import type { CaseActivity, CaseDetail, CaseMetadataDefinition, CaseMetadataValue, CaseState } from '../api'
import { humanize } from './format'

export type SortBy = 'UpdatedAt' | 'CreatedAt' | 'Risk' | 'Confidence' | 'Rule' | 'Signal'
export type SortDirection = 'Ascending' | 'Descending'

export const stateLabels: Record<CaseState, string> = {
  Open: 'Open', InReview: 'In review', Resolved: 'Resolved', Dismissed: 'Dismissed',
}

export const signalFamilies = ['AuthoritativeContradiction', 'ProtocolViolation', 'BuildIntegrity',
  'RuntimeIntegrity', 'PlatformAttestation', 'BehavioralAnomaly', 'EconomyAnomaly', 'DeveloperReport'] as const

export const sortOptions: { value: SortBy; label: string }[] = [
  { value: 'UpdatedAt', label: 'Recently updated' },
  { value: 'CreatedAt', label: 'Recently opened' },
  { value: 'Risk', label: 'Highest risk' },
  { value: 'Confidence', label: 'Highest confidence' },
  { value: 'Rule', label: 'Rule ID' },
  { value: 'Signal', label: 'Signal family' },
]

export function sortLabel(value: string) {
  return sortOptions.find(option => option.value === value)?.label.toLowerCase() ?? value
}

/** The one forward step an operator can take from each state, with its button label and dialog copy. */
export function nextTransition(current: CaseState): { target: CaseState; label: string; description: string } {
  if (current === 'Open') return { target: 'InReview', label: 'Begin review',
    description: 'Mark this case as actively owned and under review.' }
  if (current === 'InReview') return { target: 'Resolved', label: 'Resolve case',
    description: 'Record the final disposition and why the evidence supports it.' }
  return { target: 'Open', label: 'Reopen case',
    description: 'Return this case to the active queue with an explicit reason.' }
}

export const dispositions = [
  { value: 'ConfirmedAbuse', label: 'Confirmed abuse' },
  { value: 'FalsePositive', label: 'False positive' },
  { value: 'ExpectedBehavior', label: 'Expected behavior' },
  { value: 'InsufficientEvidence', label: 'Insufficient evidence' },
  { value: 'Duplicate', label: 'Duplicate' },
] as const

/** Exact consequence language for each bounded action. Shown before and during confirmation. */
export const boundedActions = [
  { kind: 'RevokeSession', label: 'Revoke active session', targetType: 'session',
    consequence: 'Ends the current protected session; does not ban the player.' },
  { kind: 'RejectAction', label: 'Reject pending action', targetType: 'action',
    consequence: 'Rejects the specified pending authoritative action only.' },
  { kind: 'IncreaseSampling', label: 'Increase sampling', targetType: 'session',
    consequence: 'Temporarily increases signed evidence sampling for the target session.' },
  { kind: 'TemporaryRestriction', label: 'Temporary restriction', targetType: 'session',
    consequence: 'Applies the game-defined temporary restriction; never creates a permanent ban.' },
  { kind: 'RecommendKick', label: 'Recommend kick', targetType: 'session',
    consequence: 'Sends a bounded kick recommendation to the integrating game.' },
] as const

export type BoundedActionKind = typeof boundedActions[number]['kind']

export function boundedAction(kind: string) {
  return boundedActions.find(action => action.kind === kind) ?? boundedActions[0]
}

/** Assignment toggles between the current operator and unassigned. */
export function assignmentIntent(assignedTo: string | null, subject: string) {
  const assignedToMe = assignedTo === subject
  return {
    assignedTo: assignedToMe ? null : subject,
    label: assignedToMe ? 'Unassign' : assignedTo ? 'Take ownership' : 'Assign to me',
    description: assignedToMe
      ? 'Return this case to the unassigned queue with an auditable reason.'
      : 'Record yourself as the accountable operator for this investigation.',
  }
}

export function activityLabel(value: string) {
  const text = humanize(value)
  return text.charAt(0).toUpperCase() + text.slice(1)
}

export interface TimelineEntry { id: string; at: string; title: string; detail: string; kind: 'evidence' | 'activity'; trust?: string | null; digest?: string }

/** Evidence and case activity merged into one chronological sequence (oldest first). */
export function combinedTimeline(detail: Pick<CaseDetail, 'evidence' | 'activity'>): TimelineEntry[] {
  return [
    ...detail.evidence.map(item => ({ id: item.findingId ?? item.verdictId, at: item.observedAt, kind: 'evidence' as const,
      digest: item.replayDigest, trust: item.trust,
      title: item.signalFamily ? activityLabel(item.signalFamily) : 'Verdict created',
      detail: item.ruleId ? `${item.ruleId} · ${item.ruleVersion}` : 'Immutable evidence bundle' })),
    ...detail.activity.map((item: CaseActivity) => ({ id: item.activityId, at: item.occurredAt, kind: 'activity' as const,
      title: activityLabel(item.activityType), detail: item.reason })),
  ].sort((a, b) => Date.parse(a.at) - Date.parse(b.at) || a.id.localeCompare(b.id))
}

/**
 * Metadata values to send for a case: every enabled Boolean definition, plus
 * other definitions that have a non-blank value. Sensitive fields are never searchable.
 */
export function metadataPayload(definitions: CaseMetadataDefinition[], values: Record<string, string>): CaseMetadataValue[] {
  return definitions
    .filter(definition => definition.enabled)
    .filter(definition => definition.type === 'Boolean' || Boolean(values[definition.key]?.trim()))
    .map(definition => ({ key: definition.key, type: definition.type, value: values[definition.key] ?? 'false',
      sensitive: definition.sensitive, searchable: definition.searchable }))
}

/** Enumeration values typed one per line, trimmed, blanks dropped. */
export function parseEnumeration(text: string) {
  return text.split('\n').map(value => value.trim()).filter(Boolean)
}

/** Case IDs accepted from a ?case= deep link. */
export function parseCaseLink(search: string) {
  const value = new URLSearchParams(search).get('case')
  return value && /^[0-9a-f-]{32,36}$/i.test(value) ? value : null
}

/** The visible slice of a client-side paginated list. */
export function pageSlice<T>(items: T[], page: number, pageSize: number) {
  const totalPages = Math.max(1, Math.ceil(items.length / pageSize))
  const current = Math.min(Math.max(1, page), totalPages)
  return { items: items.slice((current - 1) * pageSize, current * pageSize), page: current, totalPages }
}
