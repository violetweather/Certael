import { useMutation, useQueryClient } from '@tanstack/react-query'
import { TriangleAlert } from 'lucide-react'
import { api, type BoundedAction, type CaseDetail, type OperatorSession } from '@/api'
import { FormError } from '@/components/app/states'
import { Button } from '@/components/base/buttons/button'
import { Modal, ModalBody, ModalFooter, ModalHeader } from '@/components/base/modal/modal'
import { toast } from '@/components/base/toast/toast'
import { boundedAction } from '@/lib/cases'

/** Second confirmation for a bounded action: consequence, exact target and reason, then approve. */
export default function BoundedActionDialog({ detail, session, kind, targetId, reason, isOpen, onOpenChange, onDone }: {
  detail: CaseDetail; session: OperatorSession; kind: string; targetId: string; reason: string
  isOpen: boolean; onOpenChange: (open: boolean) => void; onDone: () => void
}) {
  const client = useQueryClient()
  const action = boundedAction(kind)
  const mutation = useMutation({
    mutationFn: () => api.mutate<BoundedAction>(detail.case.caseId, 'actions', {
      tenantId: session.tenantId, environmentId: session.environmentId, kind,
      targetType: kind === 'RejectAction' ? 'action' : 'session', targetId, reason,
      expectedVersion: detail.case.version,
    }),
    onSuccess: async () => {
      onOpenChange(false)
      onDone()
      toast.success('Bounded action approved and recorded.')
      await client.invalidateQueries({ queryKey: ['case', detail.case.caseId] })
    },
  })
  return <Modal isOpen={isOpen} onOpenChange={onOpenChange} role="alertdialog"
    isDismissable={!mutation.isPending} isKeyboardDismissDisabled={mutation.isPending}>
    <ModalHeader icon={TriangleAlert} tone="danger" title={`Approve ${action.label.toLowerCase()}`}
      description={`${action.consequence} This approval and its reason become immutable case activity.`} />
    <ModalBody className="grid gap-4">
      <dl className="m-0 grid gap-3 rounded-lg border border-separator-border bg-background-secondary-default p-3">
        <div className="grid gap-1"><dt className="eyebrow">Target</dt><dd className="machine m-0 break-all text-body-regular text-text-primary">{targetId}</dd></div>
        <div className="grid gap-1"><dt className="eyebrow">Reason</dt><dd className="m-0 text-body-regular text-text-primary [overflow-wrap:anywhere]">{reason}</dd></div>
      </dl>
      {mutation.isError && <FormError error={mutation.error} />}
    </ModalBody>
    <ModalFooter>
      <Button variant="secondary" autoFocus onClick={() => onOpenChange(false)} disabled={mutation.isPending}>Keep reviewing</Button>
      <Button variant="danger" disabled={mutation.isPending} onClick={() => mutation.mutate()}>
        {mutation.isPending ? 'Approving…' : `Approve ${action.label.toLowerCase()}`}</Button>
    </ModalFooter>
  </Modal>
}
