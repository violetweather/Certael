import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { Download } from 'lucide-react'
import { operations, type OperatorSession } from '@/api'
import { ReasonDialog } from '@/components/app/ReasonDialog'
import { FormError, PermissionMessage } from '@/components/app/states'
import { Section, Workspace } from '@/components/app/Workspace'
import { Button } from '@/components/base/buttons/button'
import { Input } from '@/components/base/input/input'
import { toast } from '@/components/base/toast/toast'

export default function PrivacyView({ session }: { session: OperatorSession }) {
  const [exportSubject, setExportSubject] = useState('')
  const [deleteSubject, setDeleteSubject] = useState('')
  const [confirmation, setConfirmation] = useState('')
  const can = (scope: string) => session.scopes.includes(scope)
  const exporter = useMutation({
    mutationFn: async () => {
      const blob = await operations.exportPlayer(session, exportSubject)
      const url = URL.createObjectURL(blob)
      const link = document.createElement('a')
      link.href = url
      link.download = `certael-player-export-${new Date().toISOString().slice(0, 10)}.ndjson`
      link.click()
      URL.revokeObjectURL(url)
    },
    onSuccess: () => toast.success('Export downloaded as NDJSON.'),
  })
  const mismatch = Boolean(confirmation) && confirmation !== deleteSubject
  return <Workspace label="Data subject requests" title="Privacy requests"
    detail="Export or erase one player's Certael data in this environment. Deletion removes raw Agent reports, derived evidence, and player reports, and pseudonymizes case history.">
    <div className="grid gap-4 xl:grid-cols-2">
      <Section label="Right of access" title="Export player data">
        {can('privacy:export') ? <form className="grid gap-4 p-4" onSubmit={event => { event.preventDefault(); if (exportSubject) exporter.mutate() }}>
          <Input label="Player subject" isRequired maxLength={128} value={exportSubject} fieldClassName="[&_input]:font-mono"
            onChange={value => setExportSubject(value.trim())} />
          {exporter.isError && <FormError error={exporter.error} />}
          <div className="flex justify-end"><Button type="submit" leadingIcon={Download} disabled={!exportSubject || exporter.isPending}>
            {exporter.isPending ? 'Preparing…' : 'Download export'}</Button></div>
        </form> : <PermissionMessage scope="privacy:export" />}
      </Section>
      <Section label="Right to erasure" title="Delete player data">
        {can('privacy:delete') ? <div className="grid gap-4 p-4">
          <Input label="Player subject" isRequired maxLength={128} value={deleteSubject} fieldClassName="[&_input]:font-mono"
            onChange={value => { setDeleteSubject(value.trim()); setConfirmation('') }} />
          <Input label="Type the subject again to confirm" value={confirmation} fieldClassName="[&_input]:font-mono"
            isInvalid={mismatch} errorMessage="The two subjects do not match."
            onChange={value => setConfirmation(value.trim())} />
          <div className="flex justify-end">
            <ReasonDialog trigger="Delete player data" restrictive disabled={!deleteSubject || confirmation !== deleteSubject}
              title="Delete player data" confirm="Delete permanently" success="Player data deleted." target={deleteSubject}
              description={`This permanently deletes Certael data for ${deleteSubject} in ${session.environmentId}. It cannot be undone. The audit log keeps only a one-way digest.`}
              onConfirm={async reason => {
                await operations.deletePlayer({ tenantId: session.tenantId, environmentId: session.environmentId,
                  playerSubject: deleteSubject, reason })
                setDeleteSubject(''); setConfirmation('')
              }} />
          </div>
        </div> : <PermissionMessage scope="privacy:delete" />}
      </Section>
    </div>
  </Workspace>
}
