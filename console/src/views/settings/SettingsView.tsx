import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Settings } from 'lucide-react'
import { api, type CaseSettingsSnapshot, type OperatorSession } from '@/api'
import { PageStatus } from '@/components/app/PageStatus'
import { FormError, InlineEmpty, PermissionMessage, ViewSkeleton } from '@/components/app/states'
import { Section, Workspace } from '@/components/app/Workspace'
import { Chip } from '@/components/base/badges/chip'
import { Button } from '@/components/base/buttons/button'
import { Checkbox } from '@/components/base/checkbox/checkbox'
import { Input } from '@/components/base/input/input'
import { NumberField } from '@/components/base/number-field/number-field'
import { Select, SelectItem } from '@/components/base/select/select'
import { Textarea } from '@/components/base/textarea/textarea'
import { toast } from '@/components/base/toast/toast'
import { parseEnumeration } from '@/lib/cases'
import { sentence } from '@/lib/format'

const keyPattern = /^[a-z][a-z0-9._-]*$/
const keyError = 'Start with a lowercase letter; then use lowercase letters, digits, dot, underscore, or hyphen.'

export default function SettingsView({ session, initialGameId }: { session: OperatorSession; initialGameId: string }) {
  const [gameInput, setGameInput] = useState(initialGameId)
  const [gameId, setGameId] = useState(initialGameId)
  useEffect(() => {
    if (!gameInput && initialGameId) { setGameInput(initialGameId); setGameId(initialGameId) }
  }, [initialGameId, gameInput])
  const settings = useQuery({ queryKey: ['case-settings', session.tenantId, gameId, session.environmentId],
    queryFn: () => api.caseSettings(session, gameId), enabled: Boolean(gameId) })
  return <Workspace label="Case taxonomy and metadata" title="Case settings"
    detail="Define explainable categories and searchable metadata for one game and environment."
    actions={<form className="flex w-full items-end gap-2 sm:w-auto" onSubmit={event => { event.preventDefault(); setGameId(gameInput.trim()) }}>
      <Input label="Game ID" isRequired maxLength={128} value={gameInput} onChange={setGameInput} placeholder="your-game-id"
        className="min-w-48 flex-1" fieldClassName="[&_input]:font-mono" />
      <Button type="submit" variant="secondary">Load settings</Button>
    </form>}>
    {!gameId ? <div className="rounded-xl border border-separator-border bg-background-primary-default">
      <InlineEmpty icon={Settings} title="Choose a game" detail="Case settings are stored per game and environment. Enter a game ID to load them." /></div>
      : settings.isPending ? <ViewSkeleton label="Loading case settings" />
      : settings.isError ? <PageStatus compact kind="error" title="Case settings could not be loaded"
        detail={settings.error.message} action="Try again" onAction={() => void settings.refetch()} />
      : <SettingsEditor session={session} snapshot={settings.data} />}
  </Workspace>
}

const emptyCategory = { key: '', displayName: '', description: '', enabled: true, sortOrder: 0, version: 0, reason: '' }
const emptyMetadata = { key: '', label: '', type: 'Text', enumerationValues: '', sensitive: false, searchable: true,
  required: false, enabled: true, version: 0, reason: '' }

function SettingsEditor({ session, snapshot }: { session: OperatorSession; snapshot: CaseSettingsSnapshot }) {
  const client = useQueryClient()
  const canWrite = session.scopes.includes('cases:write')
  const [category, setCategory] = useState(emptyCategory)
  const [metadata, setMetadata] = useState(emptyMetadata)
  const scope = { tenantId: session.tenantId, gameId: snapshot.scope.gameId, environmentId: session.environmentId }
  const invalidate = () => client.invalidateQueries({ queryKey: ['case-settings', session.tenantId, snapshot.scope.gameId, session.environmentId] })
  const categoryMutation = useMutation({
    mutationFn: () => api.upsertCategory(category.key, { ...scope, key: category.key, displayName: category.displayName,
      description: category.description, enabled: category.enabled, sortOrder: category.sortOrder,
      expectedVersion: category.version, reason: category.reason }),
    onSuccess: async () => { toast.success(category.version ? 'Category updated.' : 'Category added.'); setCategory(emptyCategory); await invalidate() },
  })
  const metadataMutation = useMutation({
    mutationFn: () => api.upsertMetadataDefinition(metadata.key, { ...scope, key: metadata.key, label: metadata.label, type: metadata.type,
      enumerationValues: metadata.type === 'Enumeration' ? parseEnumeration(metadata.enumerationValues) : [],
      sensitive: metadata.sensitive, searchable: metadata.sensitive ? false : metadata.searchable,
      required: metadata.required, enabled: metadata.enabled, expectedVersion: metadata.version, reason: metadata.reason }),
    onSuccess: async () => { toast.success(metadata.version ? 'Definition updated.' : 'Definition added.'); setMetadata(emptyMetadata); await invalidate() },
  })
  const categoryValid = keyPattern.test(category.key) && category.displayName.trim() && category.reason.trim()
  const metadataValid = keyPattern.test(metadata.key) && metadata.label.trim() && metadata.reason.trim()
    && (metadata.type !== 'Enumeration' || parseEnumeration(metadata.enumerationValues).length > 0)
  return <div className="grid gap-4 xl:grid-cols-2">
    <Section label="Queue organization" title="Case categories" count={snapshot.categories.length}>
      {snapshot.categories.length ? <ul className="m-0 list-none p-0">{snapshot.categories.map(item => <li key={item.key}
        className="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-3 border-b border-separator-border px-4 py-3">
        <div className="grid min-w-0 gap-0.5">
          <span className="flex flex-wrap items-center gap-2"><strong className="text-body-medium">{item.displayName}</strong>
            <Chip variant="caption" color={item.enabled ? 'confirmed' : 'neutral'}>{item.enabled ? 'Enabled' : 'Disabled'}</Chip></span>
          <span className="machine text-caption-1-regular text-text-tertiary">{item.key}</span>
          <p className="m-0 text-body-regular text-text-secondary">{item.description || 'No description recorded.'}</p>
        </div>
        {canWrite && <Button variant="ghost" size="small" aria-label={`Edit ${item.displayName}`} onClick={() => setCategory({
          key: item.key, displayName: item.displayName, description: item.description, enabled: item.enabled,
          sortOrder: item.sortOrder, version: item.version, reason: '' })}>Edit</Button>}
      </li>)}</ul> : <InlineEmpty title="No custom categories" detail="Add a category to replace the General default with game-specific investigative groupings." />}
      {canWrite ? <form className="grid gap-4 p-4" onSubmit={event => { event.preventDefault(); if (categoryValid) categoryMutation.mutate() }}>
        <h3 className="m-0 text-body-medium text-text-secondary">{category.version ? `Edit ${category.key}` : 'Add a category'}</h3>
        <div className="grid gap-4 sm:grid-cols-3">
          <Input label="Key" isRequired maxLength={96} value={category.key} fieldClassName="[&_input]:font-mono" isReadOnly={category.version > 0}
            isInvalid={Boolean(category.key) && !keyPattern.test(category.key)} errorMessage={keyError}
            onChange={value => setCategory(current => ({ ...current, key: value }))} />
          <Input label="Display name" isRequired maxLength={128} value={category.displayName}
            onChange={value => setCategory(current => ({ ...current, displayName: value }))} />
          <NumberField label="Sort order" minValue={-10000} maxValue={10000} value={category.sortOrder}
            onChange={value => setCategory(current => ({ ...current, sortOrder: Number.isFinite(value) ? value : 0 }))} />
        </div>
        <Textarea label="Description" maxLength={1024} rows={2} value={category.description}
          onChange={value => setCategory(current => ({ ...current, description: value }))} />
        <Checkbox isSelected={category.enabled} onChange={value => setCategory(current => ({ ...current, enabled: value }))}>Enabled for case assignment</Checkbox>
        <Textarea label="Required audit reason" isRequired maxLength={1024} rows={2} value={category.reason}
          onChange={value => setCategory(current => ({ ...current, reason: value }))} />
        {categoryMutation.isError && <FormError error={categoryMutation.error} />}
        <div className="flex justify-end gap-2">
          {category.version > 0 && <Button variant="ghost" onClick={() => setCategory(emptyCategory)}>Cancel edit</Button>}
          <Button type="submit" disabled={categoryMutation.isPending || !categoryValid}>
            {categoryMutation.isPending ? 'Saving…' : category.version ? 'Update category' : 'Add category'}</Button>
        </div>
      </form> : <PermissionMessage scope="cases:write" />}
    </Section>
    <Section label="Structured investigation context" title="Metadata definitions" count={snapshot.metadataDefinitions.length}>
      {snapshot.metadataDefinitions.length ? <ul className="m-0 list-none p-0">{snapshot.metadataDefinitions.map(item => <li key={item.key}
        className="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-3 border-b border-separator-border px-4 py-3">
        <div className="grid min-w-0 gap-0.5">
          <strong className="text-body-medium">{item.label}</strong>
          <span className="machine text-caption-1-regular text-text-tertiary">{item.key} · {sentence(item.type)}</span>
          <p className="m-0 text-body-regular text-text-secondary">{[item.searchable && 'Searchable', item.sensitive && 'Sensitive',
            item.required && 'Required', item.enabled ? 'Enabled' : 'Disabled'].filter(Boolean).join(' · ')}</p>
        </div>
        {canWrite && <Button variant="ghost" size="small" aria-label={`Edit ${item.label}`} onClick={() => setMetadata({ key: item.key, label: item.label,
          type: item.type, enumerationValues: item.enumerationValues.join('\n'), sensitive: item.sensitive,
          searchable: item.searchable, required: item.required, enabled: item.enabled, version: item.version, reason: '' })}>Edit</Button>}
      </li>)}</ul> : <InlineEmpty title="No metadata definitions" detail="Define only fields operators genuinely use for search, triage, or reconstruction." />}
      {canWrite ? <form className="grid gap-4 p-4" onSubmit={event => { event.preventDefault(); if (metadataValid) metadataMutation.mutate() }}>
        <h3 className="m-0 text-body-medium text-text-secondary">{metadata.version ? `Edit ${metadata.key}` : 'Add a definition'}</h3>
        <div className="grid gap-4 sm:grid-cols-3">
          <Input label="Key" isRequired maxLength={96} value={metadata.key} fieldClassName="[&_input]:font-mono" isReadOnly={metadata.version > 0}
            isInvalid={Boolean(metadata.key) && !keyPattern.test(metadata.key)} errorMessage={keyError}
            onChange={value => setMetadata(current => ({ ...current, key: value }))} />
          <Input label="Operator label" isRequired maxLength={128} value={metadata.label}
            onChange={value => setMetadata(current => ({ ...current, label: value }))} />
          <Select label="Type" className="w-full" selectedKey={metadata.type} onSelectionChange={key => setMetadata(current => ({ ...current, type: String(key) }))}>
            {['Text', 'Number', 'Boolean', 'DateTime', 'Enumeration', 'Identifier'].map(value => <SelectItem key={value} id={value}>{sentence(value)}</SelectItem>)}
          </Select>
        </div>
        {metadata.type === 'Enumeration' && <Textarea label="Allowed values, one per line" isRequired maxLength={4096} rows={3}
          value={metadata.enumerationValues} onChange={value => setMetadata(current => ({ ...current, enumerationValues: value }))} />}
        <div className="flex flex-wrap gap-x-6 gap-y-3">
          <Checkbox isSelected={metadata.sensitive} onChange={value => setMetadata(current => ({ ...current, sensitive: value, searchable: value ? false : current.searchable }))}>Sensitive</Checkbox>
          <Checkbox isSelected={metadata.searchable} isDisabled={metadata.sensitive} onChange={value => setMetadata(current => ({ ...current, searchable: value }))}>Searchable</Checkbox>
          <Checkbox isSelected={metadata.required} onChange={value => setMetadata(current => ({ ...current, required: value }))}>Required</Checkbox>
          <Checkbox isSelected={metadata.enabled} onChange={value => setMetadata(current => ({ ...current, enabled: value }))}>Enabled</Checkbox>
        </div>
        {metadata.sensitive && <p className="m-0 text-caption-1-medium text-text-secondary">Sensitive fields are never searchable.</p>}
        <Textarea label="Required audit reason" isRequired maxLength={1024} rows={2} value={metadata.reason}
          onChange={value => setMetadata(current => ({ ...current, reason: value }))} />
        {metadataMutation.isError && <FormError error={metadataMutation.error} />}
        <div className="flex justify-end gap-2">
          {metadata.version > 0 && <Button variant="ghost" onClick={() => setMetadata(emptyMetadata)}>Cancel edit</Button>}
          <Button type="submit" disabled={metadataMutation.isPending || !metadataValid}>
            {metadataMutation.isPending ? 'Saving…' : metadata.version ? 'Update definition' : 'Add definition'}</Button>
        </div>
      </form> : <PermissionMessage scope="cases:write" />}
    </Section>
  </div>
}
