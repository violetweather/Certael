import { Link2 } from 'lucide-react'
import type { CaseEvidence } from '@/api'
import { InlineEmpty } from '@/components/app/states'
import { Section } from '@/components/app/Workspace'
import { sentence } from '@/lib/format'

export default function RelationshipsView({ evidence }: { evidence: CaseEvidence[] }) {
  const linked = evidence.filter(item => item.findingId)
  return <Section label="Relationship analysis" title="Explainable evidence links" count={linked.length}>
    {linked.length ? <ol className="m-0 list-none p-0">{linked.map((item, index) => <li key={item.findingId}
      className="grid grid-cols-[3rem_minmax(0,1fr)_auto] items-center gap-3 border-b border-separator-border px-4 py-3 last:border-b-0">
      <span className="machine text-accent-600">{String(index + 1).padStart(2, '0')}</span>
      <div className="grid gap-0.5"><strong className="text-body-medium">{item.signalFamily ? sentence(item.signalFamily) : 'Verdict'}</strong>
        <span className="machine text-caption-1-regular text-text-secondary">{item.ruleId} · {item.ruleVersion}</span></div>
      <Link2 role="img" aria-label="Linked through the attached verdict" className="size-4 text-accent-600" />
    </li>)}</ol>
      : <InlineEmpty title="No relationship projection is attached"
        detail="Relationship views appear only when a signed analytical rule records exact supporting edges." />}
  </Section>
}
