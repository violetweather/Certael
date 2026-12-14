import { ShieldCheck } from 'lucide-react'
import type { CaseDetail, OperatorSession } from '@/api'
import { formatTime, shortDigest } from '@/lib/format'
import { BoundedActionPanel } from './BoundedActionPanel'
import { EvidenceTable, RuleFilterButton } from './EvidenceTable'
import { NotesView } from './NotesView'

export function Dossier({ detail, session, onRuleFilter, showBoundedAction }: {
  detail: CaseDetail; session: OperatorSession; onRuleFilter: (ruleId: string) => void; showBoundedAction: boolean
}) {
  const value = detail.case
  const finding = detail.evidence.find(item => item.findingId) ?? detail.evidence[0]
  const findingCount = detail.evidence.filter(item => item.findingId).length
  const facts: [string, string, boolean][] = [
    ['Player', value.playerSubject, true],
    ['Game', value.gameId, false],
    ['Environment', value.environmentId, false],
    ['Signed policy', `${value.signedPolicyId} · ${value.signedPolicyVersion}`, true],
    ['Case opened', formatTime(value.createdAt), false],
    ['Replay digest', finding ? shortDigest(finding.replayDigest) : 'Not available', Boolean(finding)],
  ]
  return <div className="grid gap-4">
    <section aria-labelledby="finding-heading" className="@container overflow-hidden rounded-xl border border-separator-border bg-background-primary-default">
      <div className="grid gap-1 border-b border-separator-border p-4">
        <p className="m-0 text-caption-1-medium text-text-tertiary">Derived finding</p>
        <h2 id="finding-heading" className="m-0 text-title-3-medium text-text-primary">{value.title}</h2>
        <p className="m-0 max-w-[75ch] text-headline-regular text-text-secondary">{value.summary}</p>
      </div>
      <div className="grid @2xl:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
        <dl className="m-0 grid grid-cols-1 gap-x-6 gap-y-3 border-b border-separator-border p-4 @sm:grid-cols-2 @2xl:border-e @2xl:border-b-0">
          {facts.map(([label, text, machine]) => <div key={label} className="grid min-w-0 gap-1">
            <dt className="eyebrow">{label}</dt>
            <dd className={`m-0 text-body-regular text-text-primary [overflow-wrap:anywhere] ${machine ? 'machine' : ''}`}
              title={label === 'Replay digest' ? finding?.replayDigest : undefined}>{text}</dd>
          </div>)}
        </dl>
        <div className="grid content-start gap-3 p-4">
          <p className="m-0 text-caption-1-medium text-text-tertiary">Finding explanation</p>
          <p className="m-0 text-headline-regular text-text-primary">{finding?.ruleId
            ? <>Rule <RuleFilterButton ruleId={finding.ruleId} version={finding.ruleVersion} onSelect={onRuleFilter} /> produced
              this finding from {findingCount} normalized evidence {findingCount === 1 ? 'record' : 'records'}.</>
            : 'The verdict is attached; no normalized finding record remains.'}</p>
          <p className="m-0 flex items-start gap-2 text-body-regular text-text-secondary">
            <ShieldCheck aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-status-confirmed" />
            Exact policy, fields, timestamps, and replay digest are retained.
          </p>
        </div>
      </div>
    </section>
    <EvidenceTable evidence={detail.evidence} onRuleFilter={onRuleFilter} />
    <NotesView detail={detail} session={session} compact />
    {showBoundedAction && <div className="overflow-hidden rounded-xl border border-separator-border bg-background-primary-default">
      <BoundedActionPanel detail={detail} session={session} />
    </div>}
  </div>
}
