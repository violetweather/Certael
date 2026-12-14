import { lazy, Suspense, useState } from 'react'
import type { CaseDetail, OperatorSession } from '@/api'
import { Button } from '@/components/base/buttons/button'
import { assignmentIntent, nextTransition } from '@/lib/cases'

const loadDialogs = () => import('./CaseActionDialogs')
const AssignmentDialog = lazy(() => loadDialogs().then(module => ({ default: module.AssignmentDialog })))
const TransitionDialog = lazy(() => loadDialogs().then(module => ({ default: module.TransitionDialog })))
const preload = { onPointerEnter: () => void loadDialogs(), onFocus: () => void loadDialogs() }

export function AssignmentAction({ detail, session }: { detail: CaseDetail; session: OperatorSession }) {
  const [open, setOpen] = useState(false)
  if (!session.scopes.includes('cases:write')) return null
  const intent = assignmentIntent(detail.case.assignedTo, session.subject)
  return <>
    <Button variant="ghost" {...preload} onClick={() => setOpen(true)}>{intent.label}</Button>
    {open && <Suspense fallback={null}><AssignmentDialog detail={detail} session={session} isOpen={open} onOpenChange={setOpen} /></Suspense>}
  </>
}

export function WorkflowAction({ detail, session }: { detail: CaseDetail; session: OperatorSession }) {
  const [open, setOpen] = useState(false)
  if (!session.scopes.includes('cases:write')) return null
  const transition = nextTransition(detail.case.state)
  return <>
    <Button variant="secondary" {...preload} onClick={() => setOpen(true)}>{transition.label}</Button>
    {open && <Suspense fallback={null}><TransitionDialog detail={detail} session={session} isOpen={open} onOpenChange={setOpen} /></Suspense>}
  </>
}
