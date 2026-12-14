import { lazy, Suspense, useState } from 'react'
import { CircleAlert, LockKeyhole, ShieldCheck } from 'lucide-react'
import type { CaseDetail, OperatorSession } from '@/api'
import { PermissionMessage } from '@/components/app/states'
import { Button } from '@/components/base/buttons/button'
import { Input } from '@/components/base/input/input'
import { Select, SelectItem } from '@/components/base/select/select'
import { Textarea } from '@/components/base/textarea/textarea'
import { boundedAction, boundedActions, type BoundedActionKind } from '@/lib/cases'

const loadDialog = () => import('./BoundedActionDialog')
const BoundedActionDialog = lazy(loadDialog)

/**
 * Restrictive actions take four steps: the case must be in review, the
 * operator needs the delegated cases:act scope, the form names the target and
 * a reason next to the exact consequence, and a second dialog confirms it.
 */
export function BoundedActionPanel({ detail, session }: { detail: CaseDetail; session: OperatorSession }) {
  const [kind, setKind] = useState<BoundedActionKind>('RevokeSession')
  const [targetId, setTargetId] = useState('')
  const [reason, setReason] = useState('')
  const [confirming, setConfirming] = useState(false)
  const permitted = session.scopes.includes('cases:act')
  const action = boundedAction(kind)
  return <section aria-labelledby="bounded-action-heading">
    <div className="flex min-h-14 items-center justify-between border-b border-separator-border px-4">
      <h2 id="bounded-action-heading" className="m-0 text-headline-medium">Bounded action</h2>
      <LockKeyhole aria-hidden="true" className="size-4 text-foreground-icon-secondary" />
    </div>
    {detail.case.state !== 'InReview'
      ? <p className="m-0 p-4 text-body-regular text-text-secondary">Move the case into review before approving a restrictive action.</p>
      : !permitted ? <PermissionMessage scope="cases:act" />
      : <form className="grid gap-4 p-4" onSubmit={event => { event.preventDefault(); if (targetId.trim() && reason.trim()) setConfirming(true) }}
          onPointerEnter={() => void loadDialog()}>
        <Select label="Action" className="w-full" selectedKey={kind} onSelectionChange={key => setKind(key as BoundedActionKind)}>
          {boundedActions.map(option => <SelectItem key={option.kind} id={option.kind}>{option.label}</SelectItem>)}
        </Select>
        <p className="m-0 flex items-start gap-2 rounded-lg border border-status-review/40 bg-status-review/8 p-3 text-body-regular text-text-secondary">
          <CircleAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-status-review" />
          <span className="grid gap-0.5"><strong className="text-body-medium text-text-primary">Consequence</strong>{action.consequence}</span>
        </p>
        <Input label="Target identifier" value={targetId} onChange={setTargetId} isRequired maxLength={128}
          fieldClassName="[&_input]:font-mono" hint={action.targetType === 'action' ? 'The pending authoritative action ID.' : 'The protected session ID.'} />
        <Textarea label="Required reason" value={reason} onChange={setReason} isRequired maxLength={2048} rows={3}
          placeholder="Explain why this bounded action is necessary." />
        <p className="m-0 flex items-center gap-2 text-caption-1-medium text-text-secondary">
          <ShieldCheck aria-hidden="true" className="size-4 text-status-confirmed" />
          Authorized by delegated <span className="machine text-text-primary">cases:act</span> scope
        </p>
        <Button type="submit" variant="secondary" className="w-full" disabled={!targetId.trim() || !reason.trim()}>Review action</Button>
      </form>}
    {confirming && <Suspense fallback={null}>
      <BoundedActionDialog detail={detail} session={session} kind={kind} targetId={targetId.trim()} reason={reason.trim()}
        isOpen={confirming} onOpenChange={setConfirming} onDone={() => setReason('')} />
    </Suspense>}
  </section>
}
