import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { operations, type OperatorSession, type Query, type RelationshipFinding } from '@/api'
import { CursorPager } from '@/components/app/CursorPager'
import { DataTable } from '@/components/app/DataTable'
import { StageBadge } from '@/components/app/StatusChip'
import { QueryState } from '@/components/app/states'
import { FilterBar, Machine, Section } from '@/components/app/Workspace'
import { Input } from '@/components/base/input/input'
import { useCursorPager } from '@/hooks/useCursorPager'
import { formatTime, relativeTime, shortDigest } from '@/lib/format'

export default function RelationshipFindings({ session }: { session: OperatorSession }) {
  const [draft, setDraft] = useState({ gameId: '', ruleId: '' })
  const [filters, setFilters] = useState<Query>(draft)
  const pager = useCursorPager()
  const findings = useQuery({ queryKey: ['relationship-findings', session.tenantId, session.environmentId, filters, pager.cursor],
    queryFn: () => operations.relationshipFindings(session, { ...filters, cursor: pager.cursor }), placeholderData: keepPreviousData })
  return <>
    <FilterBar label="Relationship finding filters" onApply={() => { setFilters(draft); pager.reset() }}>
      <Input label="Game" value={draft.gameId} placeholder="Any" fieldClassName="[&_input]:font-mono" onChange={value => setDraft({ ...draft, gameId: value.trim() })} />
      <Input label="Rule" value={draft.ruleId} placeholder="Any" fieldClassName="[&_input]:font-mono" onChange={value => setDraft({ ...draft, ruleId: value.trim() })} />
    </FilterBar>
    <Section label="Collusion and boosting" title="Relationship findings" count={findings.data?.items.length}>
      <QueryState query={findings}>{data => <DataTable<RelationshipFinding> label="Relationship findings" rows={data.items} rowKey={row => row.findingId}
        empty={{ title: 'No relationship findings', detail: 'Deploy a signed relationship profile to start collecting findings.' }}
        columns={[
          { header: 'Created', cell: row => <time dateTime={row.createdAt} title={formatTime(row.createdAt)}>{relativeTime(row.createdAt)}</time> },
          { header: 'Rule', cell: row => <Machine value={`${row.ruleId} · ${row.ruleVersion}`} /> },
          { header: 'Profile', cell: row => <Machine value={`${row.profileId}@${row.profileVersion}`} /> },
          { header: 'Stage', cell: row => <StageBadge value={row.profileStage} /> },
          { header: 'Window', cell: row => `${row.windowDays} days` },
          { header: 'Events', numeric: true, cell: row => <span className="machine">{row.eventCount}</span> },
          { header: 'Threshold', cell: row => <Machine value={row.threshold} /> },
          { header: 'Baseline', cell: row => <Machine value={row.baselineVersion} /> },
          { header: 'Replay digest', cell: row => <Machine value={shortDigest(row.replayDigest)} title={row.replayDigest} /> },
        ]} />}</QueryState>
      <CursorPager label="Relationship finding pages" pager={pager} pending={findings.isFetching}
        hasNext={Boolean(findings.data?.hasMore)} nextCursor={findings.data?.nextCursor} />
    </Section>
  </>
}
