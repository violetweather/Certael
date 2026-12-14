import { EvidenceReplay } from './EvidenceReplay'
import { useMemo, useState } from 'react'
import type { CaseDetail } from '@/api'
import { InlineEmpty } from '@/components/app/states'
import { Section } from '@/components/app/Workspace'
import { Button } from '@/components/base/buttons/button'
import { combinedTimeline } from '@/lib/cases'
import { formatInstant, formatTime } from '@/lib/format'
import { cx } from '@/utils/cx'

export default function TimelineView({ detail }: { detail: CaseDetail }) {
  const entries = useMemo(() => combinedTimeline(detail), [detail])
  const [visible, setVisible] = useState(50)
  return <Section label="Player and case timeline" title="Reconstruct the sequence" count={`${entries.length} entries`}>
    <EvidenceReplay key={detail.case.caseId} entries={entries} />
    {entries.length ? <ol className="m-0 list-none px-4 pt-2 pb-4">{entries.slice(0, visible).map(entry =>
      <li key={`${entry.id}-${entry.at}`} className="relative grid gap-1 border-s border-separator-border-strong py-3 ps-6 sm:grid-cols-[12rem_minmax(0,1fr)] sm:gap-6">
        {/* Square node: evidence is filled, case activity is outlined. */}
        <span aria-hidden="true" className={cx('absolute -start-[5px] top-[1.15rem] size-[9px] border border-accent-600',
          entry.kind === 'evidence' ? 'bg-accent-600' : 'bg-background-primary-default')} />
        <time dateTime={entry.at} title={formatTime(entry.at)} className="machine text-caption-1-regular text-text-tertiary">{formatInstant(entry.at)} UTC</time>
        <div className="grid gap-0.5">
          <strong className="text-body-medium text-text-primary">{entry.title}
            <span className="sr-only">, {entry.kind === 'evidence' ? 'evidence' : 'case activity'}</span></strong>
          <p className="m-0 text-body-regular text-text-secondary [overflow-wrap:anywhere]">{entry.detail}</p>
        </div>
      </li>)}</ol>
      : <InlineEmpty title="No timeline entries" detail="Evidence and case activity appear here in the order they happened." />}
    {entries.length > visible && <div className="px-4 pb-4"><Button variant="ghost" size="small"
      onClick={() => setVisible(count => count + 50)}>Show {Math.min(50, entries.length - visible)} more</Button></div>}
  </Section>
}
