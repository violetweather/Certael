import { useState } from 'react'
import type { DeploymentStage } from '@/api'
import { ReasonDialog } from '@/components/app/ReasonDialog'
import { NumberField } from '@/components/base/number-field/number-field'
import { Select, SelectItem } from '@/components/base/select/select'

const stages: DeploymentStage[] = ['Shadow', 'Canary', 'Enforced']

/** Promotion with stage choice; Canary also takes a deterministic session percentage. */
export function PromoteDialog({ name, onConfirm }: {
  name: string; onConfirm: (stage: DeploymentStage, canary: number, reason: string) => Promise<unknown>
}) {
  const [stage, setStage] = useState<DeploymentStage>('Shadow')
  const [canary, setCanary] = useState(5)
  return <ReasonDialog trigger="Promote" title={`Promote ${name}`} confirm={`Promote to ${stage.toLowerCase()}`}
    success={`${name} promoted to ${stage.toLowerCase()}.`} target={name}
    description="Shadow records outcomes only. Canary applies to a deterministic share of sessions. Enforced applies to all sessions."
    extra={<div className="grid gap-4 sm:grid-cols-2">
      <Select label="Stage" className="w-full" selectedKey={stage} onSelectionChange={key => setStage(key as DeploymentStage)}>
        {stages.map(value => <SelectItem key={value} id={value}>{value}</SelectItem>)}
      </Select>
      {stage === 'Canary' && <NumberField label="Canary percentage" minValue={1} maxValue={99} value={canary}
        onChange={value => setCanary(Math.min(99, Math.max(1, Number.isFinite(value) ? value : 1)))} />}
    </div>}
    onConfirm={reason => onConfirm(stage, stage === 'Canary' ? canary : 0, reason)} />
}
