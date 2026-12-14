import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { operations, type EconomyFinding, type OperatorSession, type Query } from '@/api'
import { CursorPager } from '@/components/app/CursorPager'
import { DataTable } from '@/components/app/DataTable'
import { StageBadge } from '@/components/app/StatusChip'
import { QueryState } from '@/components/app/states'
import { FilterBar, Machine, Section } from '@/components/app/Workspace'
import { Input } from '@/components/base/input/input'
import { Select, SelectItem } from '@/components/base/select/select'
import { useCursorPager } from '@/hooks/useCursorPager'
import { compactJson, formatTime, formatWindow, relativeTime, shortDigest } from '@/lib/format'

export default function EconomyFindings({ session }: { session: OperatorSession }) {
  const [draft, setDraft] = useState({ gameId: '', ruleId: '', profileStage: '' })
  const [filters, setFilters] = useState<Query>(draft)
  const pager = useCursorPager()
  const findings = useQuery({ queryKey: ['economy-findings', session.tenantId, session.environmentId, filters, pager.cursor],
    queryFn: () => operations.economyFindings(session, { ...filters, cursor: pager.cursor }), placeholderData: keepPreviousData })
  return <>
    <FilterBar label="Economy finding filters" onApply={() => { setFilters(draft); pager.reset() }}>
      <Input label="Game" value={draft.gameId} placeholder="Any" fieldClassName="[&_input]:font-mono" onChange={value => setDraft({ ...draft, gameId: value.trim() })} />
      <Input label="Rule" value={draft.ruleId} placeholder="Any" fieldClassName="[&_input]:font-mono" onChange={value => setDraft({ ...draft, ruleId: value.trim() })} />
      <Select label="Profile stage" selectedKey={draft.profileStage || 'any'}
        onSelectionChange={key => setDraft({ ...draft, profileStage: key === 'any' ? '' : String(key) })}>
        <SelectItem id="any">Any</SelectItem><SelectItem id="Shadow">Shadow</SelectItem><SelectItem id="Canary">Canary</SelectItem>
        <SelectItem id="Enforced">Enforced</SelectItem><SelectItem id="RolledBack">Rolled back</SelectItem>
      </Select>
    </FilterBar>
    <Section label="Ledger and item lineage" title="Economy findings" count={findings.data?.items.length}>
      <QueryState query={findings}>{data => <DataTable<EconomyFinding> label="Economy findings" rows={data.items} rowKey={row => row.findingId}
        empty={{ title: 'No economy findings', detail: 'Deploy a signed economy profile to the shadow stage to start collecting findings.' }}
        columns={[
          { header: 'Created', cell: row => <time dateTime={row.createdAt} title={formatTime(row.createdAt)}>{relativeTime(row.createdAt)}</time> },
          { header: 'Rule', cell: row => <Machine value={`${row.ruleId} · ${row.ruleVersion}`} /> },
          { header: 'Profile', cell: row => <Machine value={`${row.profileId}@${row.profileVersion}`} /> },
          { header: 'Stage', cell: row => <StageBadge value={row.profileStage} /> },
          { header: 'Game', cell: row => row.gameId },
          { header: 'Window', cell: row => <span className="machine" title={`${formatTime(row.windowStart)} to ${formatTime(row.windowEnd)}`}>
            {formatWindow(row.windowStart, row.windowEnd)}</span> },
          { header: 'Events', numeric: true, cell: row => <span className="machine">{row.eventCount}</span> },
          { header: 'Authoritative fields', wrap: true, cell: row => <code className="machine text-caption-1-regular text-text-secondary [overflow-wrap:anywhere]">{compactJson(row.authoritativeFieldsJson)}</code> },
          { header: 'Replay digest', cell: row => <Machine value={shortDigest(row.replayDigest)} title={row.replayDigest} /> },
        ]} />}</QueryState>
      <CursorPager label="Economy finding pages" pager={pager} pending={findings.isFetching}
        hasNext={Boolean(findings.data?.hasMore)} nextCursor={findings.data?.nextCursor} />
    </Section>
  </>
}
