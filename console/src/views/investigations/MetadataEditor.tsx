import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, type CaseDetail, type CaseMetadataDefinition, type OperatorSession } from '@/api'
import { PageStatus } from '@/components/app/PageStatus'
import { FormError, InlineEmpty, PermissionMessage, TableSkeleton } from '@/components/app/states'
import { Section } from '@/components/app/Workspace'
import { Button } from '@/components/base/buttons/button'
import { Input } from '@/components/base/input/input'
import { Select, SelectItem } from '@/components/base/select/select'
import { Textarea } from '@/components/base/textarea/textarea'
import { toast } from '@/components/base/toast/toast'
import { metadataPayload } from '@/lib/cases'

const NONE = '__none'

export default function MetadataEditor({ detail, session }: { detail: CaseDetail; session: OperatorSession }) {
  const client = useQueryClient()
  const settings = useQuery({ queryKey: ['case-settings', session.tenantId, detail.case.gameId, session.environmentId],
    queryFn: () => api.caseSettings(session, detail.case.gameId) })
  const initialValues = () => Object.fromEntries((detail.case.metadata ?? []).map(value => [value.key, value.value]))
  const [category, setCategory] = useState(detail.case.category || 'General')
  const [values, setValues] = useState<Record<string, string>>(initialValues)
  const [reason, setReason] = useState('')
  useEffect(() => {
    setCategory(detail.case.category || 'General')
    setValues(Object.fromEntries((detail.case.metadata ?? []).map(value => [value.key, value.value])))
    setReason('')
  }, [detail.case.caseId, detail.case.version, detail.case.category, detail.case.metadata])
  const definitions = settings.data?.metadataDefinitions.filter(value => value.enabled) ?? []
  const mutation = useMutation({
    mutationFn: () => api.updateMetadata(detail.case.caseId, {
      tenantId: session.tenantId, environmentId: session.environmentId, category,
      metadata: metadataPayload(definitions, values), reason, expectedVersion: detail.case.version,
    }),
    onSuccess: async () => {
      setReason('')
      toast.success('Case metadata updated.')
      await client.invalidateQueries({ queryKey: ['case', detail.case.caseId] })
      await client.invalidateQueries({ queryKey: ['cases'] })
    },
  })
  if (settings.isPending) return <Section label="Structured case context" title="Category and metadata"><TableSkeleton rows={4} /></Section>
  if (settings.isError) return <PageStatus compact kind="error" title="Case metadata settings are unavailable"
    detail={settings.error.message} action="Try again" onAction={() => void settings.refetch()} />
  const canWrite = session.scopes.includes('cases:write')
  const categories = settings.data.categories.filter(value => value.enabled)
  return <Section label="Structured case context" title="Category and metadata" count={`${definitions.length} available fields`}>
    {!definitions.length && !settings.data.categories.length
      ? <InlineEmpty title="No case metadata is configured" detail="An authorized operator can add categories and metadata definitions in Case settings." />
      : <form className="grid gap-4 p-4" onSubmit={event => { event.preventDefault(); if (reason.trim()) mutation.mutate() }}>
        <Select label="Category" className="w-full sm:max-w-sm" isDisabled={!canWrite} selectedKey={category}
          onSelectionChange={key => setCategory(String(key))}>
          {[...(!categories.some(value => value.key === category) ? [{ key: category, displayName: category }] : []), ...categories]
            .map(value => <SelectItem key={value.key} id={value.key}>{value.displayName}</SelectItem>)}
        </Select>
        <div className="grid gap-4 sm:grid-cols-[repeat(auto-fit,minmax(15rem,1fr))]">{definitions.map(definition =>
          <MetadataField key={definition.key} definition={definition} value={values[definition.key] ?? ''} disabled={!canWrite}
            onChange={value => setValues(current => ({ ...current, [definition.key]: value }))} />)}</div>
        {canWrite ? <>
          <Textarea label="Required audit reason" value={reason} onChange={setReason} isRequired maxLength={1024} rows={3}
            placeholder="Explain why this case context is being changed." />
          {mutation.isError && <FormError error={mutation.error} />}
          <div className="flex justify-end"><Button type="submit" disabled={!reason.trim() || mutation.isPending}>
            {mutation.isPending ? 'Saving metadata…' : 'Save case metadata'}</Button></div>
        </> : <PermissionMessage scope="cases:write" />}
      </form>}
  </Section>
}

function MetadataField({ definition, value, disabled, onChange }: {
  definition: CaseMetadataDefinition; value: string; disabled: boolean; onChange: (value: string) => void
}) {
  const hint = [definition.required && 'Required', definition.searchable && 'Searchable', definition.sensitive && 'Sensitive']
    .filter(Boolean).join(' · ') || undefined
  if (definition.type === 'Boolean') return <Select label={definition.label} className="w-full" isDisabled={disabled}
    selectedKey={value || 'false'} onSelectionChange={key => onChange(String(key))}>
    <SelectItem id="false">No</SelectItem><SelectItem id="true">Yes</SelectItem>
  </Select>
  if (definition.type === 'Enumeration') return <div className="grid gap-1">
    <Select label={definition.label} className="w-full" isDisabled={disabled} isRequired={definition.required}
      selectedKey={value || NONE} onSelectionChange={key => onChange(key === NONE ? '' : String(key))}>
      <SelectItem id={NONE}>Not set</SelectItem>
      {definition.enumerationValues.map(option => <SelectItem key={option} id={option}>{option}</SelectItem>)}
    </Select>
    {hint && <span className="text-caption-1-medium text-text-secondary">{hint}</span>}
  </div>
  return <Input label={definition.label} hint={hint} value={value} onChange={onChange} isDisabled={disabled}
    isRequired={definition.required} maxLength={definition.type === 'Number' ? undefined : 2048}
    type={definition.type === 'Number' ? 'number' : definition.type === 'DateTime' ? 'datetime-local' : 'text'}
    fieldClassName={definition.type === 'Identifier' ? '[&_input]:font-mono' : undefined} />
}
