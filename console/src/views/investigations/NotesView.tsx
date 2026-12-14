import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { api, type CaseDetail, type OperatorSession } from '@/api'
import { FormError, InlineEmpty, PermissionMessage } from '@/components/app/states'
import { Section } from '@/components/app/Workspace'
import { Button } from '@/components/base/buttons/button'
import { Textarea } from '@/components/base/textarea/textarea'
import { toast } from '@/components/base/toast/toast'
import { formatTime } from '@/lib/format'

export function NotesView({ detail, session, compact = false }: { detail: CaseDetail; session: OperatorSession; compact?: boolean }) {
  const client = useQueryClient()
  const [body, setBody] = useState('')
  const mutation = useMutation({
    mutationFn: () => api.mutate(detail.case.caseId, 'notes', {
      tenantId: session.tenantId, environmentId: session.environmentId, body, expectedVersion: detail.case.version,
    }),
    onSuccess: async () => {
      setBody('')
      toast.success('Note added to the case.')
      await client.invalidateQueries({ queryKey: ['case', detail.case.caseId] })
    },
  })
  const canWrite = session.scopes.includes('cases:write')
  return <Section label="Operator notes" title={compact ? 'Investigation notes' : 'Internal case notes'} count={detail.notes.length}>
    {detail.notes.length ? <ol className="m-0 list-none p-0">{detail.notes.map(note => <li key={note.noteId}
      className="grid border-b border-separator-border sm:grid-cols-[12rem_minmax(0,1fr)]">
      <div className="grid content-start gap-0.5 border-b border-separator-border px-4 py-3 sm:border-e sm:border-b-0">
        <strong className="text-body-medium text-text-primary">{note.authorSubject}</strong>
        <time dateTime={note.createdAt} className="text-caption-1-regular text-text-tertiary">{formatTime(note.createdAt)}</time>
      </div>
      <p className="m-0 px-4 py-3 text-headline-regular text-text-secondary">{note.body}</p>
    </li>)}</ol>
      : <InlineEmpty title="No operator notes yet" detail="Add the first note to record investigative judgment separately from derived evidence." />}
    {canWrite ? <form className="grid gap-3 p-4" onSubmit={event => { event.preventDefault(); if (body.trim()) mutation.mutate() }}>
      <Textarea label="Add internal note" value={body} onChange={setBody} maxLength={4096} isRequired showCount rows={3}
        placeholder="Record what you observed and why it matters." />
      {mutation.isError && <FormError error={mutation.error} />}
      <div className="flex justify-end">
        <Button type="submit" variant="secondary" disabled={!body.trim() || mutation.isPending}>
          {mutation.isPending ? 'Adding note…' : 'Add note'}</Button>
      </div>
    </form> : <PermissionMessage scope="cases:write" />}
  </Section>
}
