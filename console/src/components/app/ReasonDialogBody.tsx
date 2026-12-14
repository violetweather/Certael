import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/components/base/buttons/button'
import { Modal, ModalBody, ModalFooter, ModalHeader } from '@/components/base/modal/modal'
import { Textarea } from '@/components/base/textarea/textarea'
import { toast } from '@/components/base/toast/toast'
import type { ReasonDialogProps } from './ReasonDialog'
import { FormError } from './states'

export default function ReasonDialogBody({ title, description, confirm, restrictive = false, target, extra,
  onConfirm, success, isOpen, onOpenChange }: Omit<ReasonDialogProps, 'trigger' | 'disabled'> & {
  isOpen: boolean; onOpenChange: (open: boolean) => void
}) {
  const [reason, setReason] = useState('')
  const client = useQueryClient()
  const mutation = useMutation({
    mutationFn: () => onConfirm(reason.trim()),
    onSuccess: async () => {
      onOpenChange(false)
      toast.success(success)
      await client.invalidateQueries()
    },
  })
  return <Modal isOpen={isOpen} onOpenChange={onOpenChange} role={restrictive ? 'alertdialog' : 'dialog'}
    isDismissable={!mutation.isPending} isKeyboardDismissDisabled={mutation.isPending}>
    <form onSubmit={event => { event.preventDefault(); if (reason.trim()) mutation.mutate() }} className="contents">
      <ModalHeader title={title} description={description} />
      <ModalBody className="grid gap-4">
        {target && <dl className="m-0 grid gap-1 rounded-lg border border-separator-border bg-background-secondary-default p-3">
          <dt className="eyebrow">Target</dt><dd className="machine m-0 break-all text-body-regular text-text-primary">{target}</dd>
        </dl>}
        {extra}
        <Textarea label="Required audit reason" value={reason} onChange={setReason} isRequired maxLength={512}
          rows={3} autoFocus />
        {mutation.isError && <FormError error={mutation.error} />}
      </ModalBody>
      <ModalFooter>
        <Button variant="secondary" onClick={() => onOpenChange(false)} disabled={mutation.isPending}>Cancel</Button>
        <Button type="submit" variant={restrictive ? 'danger' : 'primary'} disabled={!reason.trim() || mutation.isPending}>
          {mutation.isPending ? 'Recording…' : confirm}</Button>
      </ModalFooter>
    </form>
  </Modal>
}
