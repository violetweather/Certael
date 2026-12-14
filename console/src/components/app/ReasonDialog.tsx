import { lazy, Suspense, useState, type ReactNode } from 'react'
import { Button } from '@/components/base/buttons/button'

const loadBody = () => import('./ReasonDialogBody')
const ReasonDialogBody = lazy(loadBody)

export interface ReasonDialogProps {
  trigger: string
  title: string
  description: string
  confirm: string
  /** Restrictive actions use the danger style at the confirmation step only. */
  restrictive?: boolean
  disabled?: boolean
  /** Exact target shown in the confirmation (session ID, artifact, player). */
  target?: string
  extra?: ReactNode
  onConfirm: (reason: string) => Promise<unknown>
  /** Toast text after the server accepts the change. */
  success: string
}

/**
 * Button that opens a dialog collecting a required audit reason before the
 * action runs. The dialog code loads on first hover, focus or press, so views
 * do not ship it until an operator reaches for an action.
 */
export function ReasonDialog({ trigger, disabled = false, ...props }: ReasonDialogProps) {
  const [open, setOpen] = useState(false)
  return <>
    <Button variant="secondary" size="small" disabled={disabled}
      onPointerEnter={() => void loadBody()} onFocus={() => void loadBody()}
      onClick={() => setOpen(true)}>{trigger}</Button>
    {open && <Suspense fallback={null}>
      <ReasonDialogBody {...props} isOpen={open} onOpenChange={setOpen} />
    </Suspense>}
  </>
}
