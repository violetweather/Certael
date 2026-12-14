import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { operations, type OperatorSession, type PlayerReport } from '@/api'
import { CursorPager } from '@/components/app/CursorPager'
import { DataTable } from '@/components/app/DataTable'
import { ReasonDialog } from '@/components/app/ReasonDialog'
import { StageBadge } from '@/components/app/StatusChip'
import { QueryState } from '@/components/app/states'
import { FilterBar, Machine, NoValue, Section, Workspace } from '@/components/app/Workspace'
import { Input } from '@/components/base/input/input'
import { Select, SelectItem } from '@/components/base/select/select'
import { useCursorPager } from '@/hooks/useCursorPager'
import { formatTime, relativeTime, shortDigest, shortId } from '@/lib/format'

export default function ReportsView({ session }: { session: OperatorSession }) {
  const [draft, setDraft] = useState({ state: 'Open', category: '', reportedSubject: '' })
  const [filters, setFilters] = useState(draft)
  const pager = useCursorPager()
  const reports = useQuery({ queryKey: ['player-reports', session.tenantId, session.environmentId, filters, pager.cursor],
    queryFn: () => operations.playerReports(session, { ...filters, cursor: pager.cursor, pageSize: 50 }),
    placeholderData: keepPreviousData })
  const canTriage = session.scopes.includes('player-reports:triage')
  return <Workspace label="Player-submitted claims" title="Player reports"
    detail="Reports arrive only through your authenticated game server. They are untrusted claims: Certael opens a manual-review case when enough distinct players report the same subject.">
    <FilterBar label="Report filters" onApply={() => { setFilters(draft); pager.reset() }}>
      <Select label="State" selectedKey={draft.state || 'all'} onSelectionChange={key => setDraft({ ...draft, state: key === 'all' ? '' : String(key) })}>
        <SelectItem id="all">All</SelectItem><SelectItem id="Open">Open</SelectItem>
        <SelectItem id="Escalated">Escalated</SelectItem><SelectItem id="Dismissed">Dismissed</SelectItem>
      </Select>
      <Input label="Category" value={draft.category} maxLength={64} placeholder="Any" fieldClassName="[&_input]:font-mono"
        onChange={value => setDraft({ ...draft, category: value.trim() })} />
      <Input label="Reported player" value={draft.reportedSubject} maxLength={128} placeholder="Any" fieldClassName="[&_input]:font-mono"
        onChange={value => setDraft({ ...draft, reportedSubject: value.trim() })} />
    </FilterBar>
    <Section label="Queue" title="Reports" count={reports.data?.items.length}>
      <QueryState query={reports}>{data => <DataTable<PlayerReport> label="Player reports" rows={data.items} rowKey={row => row.reportId}
        empty={{ title: 'No reports match this view', detail: 'Change the filters to see escalated or dismissed reports.' }}
        columns={[
          { header: 'Received', cell: row => <time dateTime={row.createdAt} title={formatTime(row.createdAt)}>{relativeTime(row.createdAt)}</time> },
          { header: 'Reported player', cell: row => <Machine value={row.reportedSubject} /> },
          { header: 'Category', cell: row => row.category },
          { header: 'Match', cell: row => row.matchId ? <Machine value={row.matchId} /> : <NoValue /> },
          { header: 'Description', wrap: true, cell: row => row.description ?? <NoValue label="No description" /> },
          { header: 'Reporter', cell: row => <Machine value={shortDigest(row.reporterDigest)} title="Pseudonymous reporter digest" /> },
          { header: 'State', cell: row => <StageBadge value={row.state} /> },
          { header: 'Case', cell: row => row.linkedCaseId
            ? <a className="machine" href={`/?case=${row.linkedCaseId}`}>CASE-{shortId(row.linkedCaseId)}</a> : <NoValue /> },
          { header: 'Triage', cell: row => row.state !== 'Open' ? (row.triagedBy ?? <NoValue />)
            : !canTriage ? <NoValue label="Read only" /> : <TriageActions session={session} report={row} /> },
        ]} />}</QueryState>
      <CursorPager label="Report pages" pager={pager} pending={reports.isFetching}
        hasNext={Boolean(reports.data?.hasMore)} nextCursor={reports.data?.nextCursor} />
    </Section>
  </Workspace>
}

function TriageActions({ session, report }: { session: OperatorSession; report: PlayerReport }) {
  const [caseId, setCaseId] = useState('')
  return <div className="flex flex-wrap gap-1.5">
    <ReasonDialog trigger="Dismiss" title="Dismiss report" confirm="Dismiss report" success="Report dismissed."
      description="The report stays in the audit trail but no longer counts toward escalation."
      target={`Report ${shortId(report.reportId)} about ${report.reportedSubject}`}
      onConfirm={reason => operations.triageReport(report.reportId, {
        tenantId: session.tenantId, environmentId: session.environmentId, state: 'Dismissed', caseId: null, reason })} />
    <ReasonDialog trigger="Link to case" title="Link report to a case" confirm="Link report" success="Report linked to the case."
      description="Attach this report to an existing investigation."
      extra={<Input label="Case ID" value={caseId} isRequired fieldClassName="[&_input]:font-mono"
        placeholder="00000000-0000-0000-0000-000000000000" onChange={value => setCaseId(value.trim())} />}
      onConfirm={reason => operations.triageReport(report.reportId, {
        tenantId: session.tenantId, environmentId: session.environmentId, state: 'Escalated', caseId, reason })} />
  </div>
}
