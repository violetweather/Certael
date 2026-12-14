import { Check, FileSearch, Search } from 'lucide-react'
import type { CaseEvidence } from '@/api'
import { DataTable } from '@/components/app/DataTable'
import { Section } from '@/components/app/Workspace'
import { formatInstant, formatTime, sentence, shortId } from '@/lib/format'

/** Rule ID as a button that filters the case queue to that rule. */
export function RuleFilterButton({ ruleId, version, onSelect }: {
  ruleId: string; version: string; onSelect: (ruleId: string) => void
}) {
  return <button type="button" onClick={() => onSelect(ruleId)} title={`Filter the case queue to ${ruleId}`}
    className="machine inline-flex flex-wrap items-center gap-x-1.5 rounded-sm text-start text-accent-600 underline-offset-2 hover:underline">
    <span className="whitespace-nowrap">{ruleId}</span>
    <span className="inline-flex items-center gap-1 whitespace-nowrap">· {version}<Search aria-hidden="true" className="size-3.5" /></span>
  </button>
}

/**
 * The authoritative evidence chain. The dossier shows the first records; the
 * Evidence tab shows all of them, 25 per page.
 */
export function EvidenceTable({ evidence, onRuleFilter, full = false, limit = 8 }: {
  evidence: CaseEvidence[]; onRuleFilter: (ruleId: string) => void; full?: boolean; limit?: number
}) {
  const rows = full ? evidence : evidence.slice(0, limit)
  return <Section label={full ? 'Evidence search' : 'Evidence'} title={full ? 'Case evidence' : 'Authoritative chain'}
    count={`${evidence.length} ${evidence.length === 1 ? 'record' : 'records'}`}>
    <DataTable label="Evidence records" rows={rows} pageSize={full ? 25 : undefined}
      rowKey={row => row.findingId ?? row.verdictId}
      empty={{ title: 'Evidence was deleted under retention or privacy policy',
        detail: 'The retained case history remains pseudonymized and auditable.' }}
      columns={[
        { header: 'Evidence', rowHeader: true, cell: row => <span className="inline-flex items-center gap-2 whitespace-nowrap">
          <FileSearch aria-hidden="true" className="size-4 text-foreground-icon-tertiary" />
          <span className="machine">{shortId(row.findingId ?? row.verdictId)}</span></span> },
        { header: 'Signal', cell: row => row.signalFamily ? sentence(row.signalFamily) : 'Verdict' },
        { header: 'Observed UTC', cell: row => <time className="machine" dateTime={row.observedAt}
          title={formatTime(row.observedAt)}>{formatInstant(row.observedAt)}</time> },
        { header: 'Rule', cell: row => row.ruleId
          ? <RuleFilterButton ruleId={row.ruleId} version={row.ruleVersion} onSelect={onRuleFilter} />
          : <span className="machine">Verdict aggregate</span> },
        { header: 'Integrity', cell: row => <span className="inline-flex items-center gap-1.5 whitespace-nowrap text-status-confirmed">
          <Check aria-hidden="true" className="size-3.5" />{row.trust ?? 'Bundled'}</span> },
      ]} />
  </Section>
}
