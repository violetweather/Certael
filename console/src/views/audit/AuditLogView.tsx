import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { operations, type AuditRecord, type OperatorSession, type Query } from '@/api'
import { CursorPager } from '@/components/app/CursorPager'
import { DataTable } from '@/components/app/DataTable'
import { StageBadge } from '@/components/app/StatusChip'
import { QueryState } from '@/components/app/states'
import { FilterBar, Machine, NoValue, Section, Sub, Workspace } from '@/components/app/Workspace'
import { Input } from '@/components/base/input/input'
import { Select, SelectItem } from '@/components/base/select/select'
import { useCursorPager } from '@/hooks/useCursorPager'
import { formatInstant, formatTime, shortDigest } from '@/lib/format'

const empty = { operation: '', operatorSubject: '', resourceType: '', succeeded: '' }

export default function AuditLogView({ session }: { session: OperatorSession }) {
  const [draft, setDraft] = useState(empty)
  const [filters, setFilters] = useState<Query>(empty)
  const pager = useCursorPager()
  const audit = useQuery({ queryKey: ['audit', session.tenantId, session.environmentId, filters, pager.cursor],
    queryFn: () => operations.audit(session, { ...filters, cursor: pager.cursor }), placeholderData: keepPreviousData })
  return <Workspace label="Append-only record" title="Audit log"
    detail="Every administrative operation, its reason, and before and after digests. Player identities in privacy operations appear only as one-way digests.">
    <FilterBar label="Audit filters" onApply={() => { setFilters(draft); pager.reset() }}
      onReset={() => { setDraft(empty); setFilters(empty); pager.reset() }}>
      <Input label="Operation starts with" value={draft.operation} maxLength={64} placeholder="For example agent-policy."
        fieldClassName="[&_input]:font-mono" onChange={value => setDraft({ ...draft, operation: value.trim() })} />
      <Input label="Operator" value={draft.operatorSubject} maxLength={128} placeholder="Any"
        fieldClassName="[&_input]:font-mono" onChange={value => setDraft({ ...draft, operatorSubject: value.trim() })} />
      <Input label="Resource type" value={draft.resourceType} maxLength={64} placeholder="Any"
        fieldClassName="[&_input]:font-mono" onChange={value => setDraft({ ...draft, resourceType: value.trim() })} />
      <Select label="Result" selectedKey={draft.succeeded || 'any'} onSelectionChange={key => setDraft({ ...draft, succeeded: key === 'any' ? '' : String(key) })}>
        <SelectItem id="any">Any</SelectItem><SelectItem id="true">Succeeded</SelectItem><SelectItem id="false">Failed</SelectItem>
      </Select>
    </FilterBar>
    <Section label="Events" title="Administrative operations" count={audit.data?.items.length}>
      <QueryState query={audit}>{data => <DataTable<AuditRecord> label="Administrative operations" rows={data.items} rowKey={row => row.auditId}
        empty={{ title: 'No audit events match', detail: 'Change or reset the filters.' }}
        columns={[
          { header: 'When UTC', cell: row => <time className="machine" dateTime={row.occurredAt} title={formatTime(row.occurredAt)}>{formatInstant(row.occurredAt)}</time> },
          { header: 'Operation', cell: row => <Machine value={row.operation} /> },
          { header: 'Resource', cell: row => <><Machine value={row.resourceId} /><Sub>{row.resourceType}</Sub></> },
          { header: 'Operator', cell: row => <Machine value={row.operatorSubject} /> },
          { header: 'Reason', wrap: true, cell: row => row.reason },
          { header: 'Result', cell: row => <StageBadge value={row.succeeded ? 'Succeeded' : 'Failed'} /> },
          { header: 'After digest', cell: row => row.afterDigest ? <Machine value={shortDigest(row.afterDigest)} title={row.afterDigest} /> : <NoValue /> },
          { header: 'Request', cell: row => <Machine value={row.requestId} /> },
        ]} />}</QueryState>
      <CursorPager label="Audit pages" pager={pager} pending={audit.isFetching}
        hasNext={Boolean(audit.data?.hasMore)} nextCursor={audit.data?.nextCursor} />
    </Section>
  </Workspace>
}
