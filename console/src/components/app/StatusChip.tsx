import { CircleCheck, CircleDot, CircleMinus, CircleX, Clock3 } from 'lucide-react'
import type { CaseState } from '@/api'
import { Chip, type ChipColor } from '@/components/base/badges/chip'
import { stateLabels } from '@/lib/cases'
import { sentence } from '@/lib/format'

type Tone = Extract<ChipColor, 'confirmed' | 'review' | 'restriction' | 'context' | 'neutral'>

/** Every tone has its own icon, so state never depends on colour alone. */
const toneIcon = { confirmed: CircleCheck, review: Clock3, restriction: CircleX, context: CircleDot, neutral: CircleMinus }

const caseTone: Record<CaseState, Tone> = { Open: 'context', InReview: 'review', Resolved: 'confirmed', Dismissed: 'neutral' }

export function StateBadge({ state }: { state: CaseState }) {
  const tone = caseTone[state]
  const Icon = toneIcon[tone]
  return <Chip variant="caption" color={tone}><Icon aria-hidden="true" />{stateLabels[state]}</Chip>
}

const stageTone: Record<string, Tone> = {
  enforced: 'confirmed', active: 'confirmed', delivered: 'confirmed', supported: 'confirmed', approved: 'confirmed',
  succeeded: 'confirmed', enabled: 'confirmed', allowed: 'confirmed', signed: 'confirmed',
  canary: 'review', open: 'review', pending: 'review', deprecated: 'review', missing: 'review',
  shadow: 'context', draft: 'context', escalated: 'context',
  retired: 'restriction', revoked: 'restriction', failed: 'restriction', rolledback: 'restriction',
  updaterequired: 'restriction', withdrawn: 'restriction', blocked: 'restriction', disabled: 'restriction',
  expired: 'neutral', dismissed: 'neutral', notallowed: 'neutral',
}

/** Lifecycle stage or delivery state, with a tone looked up from its value. */
export function StageBadge({ value, label }: { value: string; label?: string }) {
  const tone = stageTone[value.toLowerCase()] ?? 'neutral'
  const Icon = toneIcon[tone]
  return <Chip variant="caption" color={tone}><Icon aria-hidden="true" />{label ?? sentence(value)}</Chip>
}
