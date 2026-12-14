import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { api, type CaseDetail, type CaseDisposition, type CaseState, type CaseSummary, type OperatorSession } from '@/api'
import { FormError } from '@/components/app/states'
import { Button } from '@/components/base/buttons/button'
import { Modal, ModalBody, ModalFooter, ModalHeader } from '@/components/base/modal/modal'
import { Select, SelectItem } from '@/components/base/select/select'
import { Textarea } from '@/components/base/textarea/textarea'
import { toast } from '@/components/base/toast/toast'
import { assignmentIntent, dispositions, nextTransition } from '@/lib/cases'

interface DialogProps { detail: CaseDetail; session: OperatorSession; isOpen: boolean; onOpenChange: (open: boolean) => void }

function useCaseMutation<T>(caseId: string, request: () => Promise<T>, done: () => void, message: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: request,
    onSuccess: async () => {
      done()
      toast.success(message)
      await client.invalidateQueries({ queryKey: ['case', caseId] })
      await client.invalidateQueries({ queryKey: ['cases'] })
    },
  })
}

export function AssignmentDialog({ detail, session, isOpen, onOpenChange }: DialogProps) {
  const [reason, setReason] = useState('')
  const intent = assignmentIntent(detail.case.assignedTo, session.subject)
  const mutation = useCaseMutation(detail.case.caseId, () => api.mutate<CaseSummary>(detail.case.caseId, 'assignment', {
    tenantId: session.tenantId, environmentId: session.environmentId, assignedTo: intent.assignedTo,
    reason, expectedVersion: detail.case.version,
  }), () => onOpenChange(false), 'Case assignment recorded.')
  return <Modal isOpen={isOpen} onOpenChange={onOpenChange} isDismissable={!mutation.isPending}>
    <form className="contents" onSubmit={event => { event.preventDefault(); if (reason.trim()) mutation.mutate() }}>
      <ModalHeader title={intent.label} description={intent.description} />
      <ModalBody className="grid gap-4">
        <Textarea label="Reason" value={reason} onChange={setReason} isRequired maxLength={2048} rows={3} autoFocus />
        {mutation.isError && <FormError error={mutation.error} />}
      </ModalBody>
      <ModalFooter>
        <Button variant="secondary" onClick={() => onOpenChange(false)}>Cancel</Button>
        <Button type="submit" disabled={!reason.trim() || mutation.isPending}>{mutation.isPending ? 'Recording…' : intent.label}</Button>
      </ModalFooter>
    </form>
  </Modal>
}

export function TransitionDialog({ detail, session, isOpen, onOpenChange }: DialogProps) {
  const [reason, setReason] = useState('')
  const [disposition, setDisposition] = useState<CaseDisposition>('ConfirmedAbuse')
  const current: CaseState = detail.case.state
  const transition = nextTransition(current)
  const mutation = useCaseMutation(detail.case.caseId, () => api.mutate(detail.case.caseId, 'transition', {
    tenantId: session.tenantId, environmentId: session.environmentId, targetState: transition.target,
    disposition: current === 'InReview' ? disposition : null, reason, expectedVersion: detail.case.version,
  }), () => onOpenChange(false), 'Case state updated.')
  return <Modal isOpen={isOpen} onOpenChange={onOpenChange} isDismissable={!mutation.isPending}>
    <form className="contents" onSubmit={event => { event.preventDefault(); if (reason.trim()) mutation.mutate() }}>
      <ModalHeader title={transition.label} description={transition.description} />
      <ModalBody className="grid gap-4">
        {current === 'InReview' && <Select label="Disposition" className="w-full" selectedKey={disposition}
          onSelectionChange={key => setDisposition(key as CaseDisposition)}>
          {dispositions.map(option => <SelectItem key={option.value} id={option.value}>{option.label}</SelectItem>)}
        </Select>}
        <Textarea label="Reason" value={reason} onChange={setReason} isRequired maxLength={2048} rows={3} autoFocus={current !== 'InReview'} />
        {mutation.isError && <FormError error={mutation.error} />}
      </ModalBody>
      <ModalFooter>
        <Button variant="secondary" onClick={() => onOpenChange(false)}>Keep reviewing</Button>
        <Button type="submit" disabled={!reason.trim() || mutation.isPending}>{mutation.isPending ? 'Recording…' : transition.label}</Button>
      </ModalFooter>
    </form>
  </Modal>
}
