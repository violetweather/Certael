import { useRef, useState } from 'react'
import { Section } from '@/components/app/Workspace'
import { labels, parseTrial, recommendation } from '@/lib/trial'

export default function RuleTrial({ tenant, environment }: { tenant: string; environment: string }) {
  const [report, setReport] = useState<ReturnType<typeof parseTrial>>()
  const [error, setError] = useState(false)
  const epoch = useRef(0)
  async function read(file?: File) {
    const attempt = ++epoch.current
    setReport(undefined)
    setError(false)
    if (!file) return
    try {
      if (file.size > 16384) throw new Error()
      const trial = parseTrial(await file.text(), tenant, environment)
      if (attempt === epoch.current) setReport(trial)
    } catch {
      if (attempt === epoch.current) setError(true)
    }
  }
  return <Section title="Compare two rule packs" label="Offline review">
    <div className="grid min-w-0 gap-4 p-4 text-body-regular text-text-secondary">
      <p className="m-0 max-w-[72ch]">Choose the JSON summary from <code>certaelctl rules compare</code> for this tenant and environment. The file stays in this tab. This review cannot deploy rules.</p>
      <input aria-label="Comparison summary" type="file" accept=".json" onChange={e => void read(e.target.files?.[0])}
        className="min-h-11 w-full min-w-0 cursor-pointer truncate file:mr-3 file:cursor-pointer file:rounded-lg file:border file:border-separator-border file:px-3 file:py-2 file:text-text-primary" />
      {error && <p role="alert">Choose a valid summary for this scope, up to 16 KiB.</p>}
      {report && <div className="grid min-w-0 gap-3">
        <h3 className="m-0 break-all text-headline-medium text-text-primary">{report.game} / {report.pack}</h3>
        <div className="overflow-x-auto">
          <table className="w-full text-right tabular-nums">
            <caption className="pb-3 text-left">Actions with at least one failed rule</caption>
            <thead><tr>{['Review label', 'Compared', 'Baseline', 'Candidate', 'New flags', 'Cleared', 'Unresolved'].map(label =>
              <th scope="col" className="whitespace-nowrap px-3 py-2 first:text-left" key={label}>{label}</th>)}</tr></thead>
            <tbody>{labels.map(label => {
              const c = report.groups[label]
              return <tr key={label} className="border-t border-separator-border">
                <th scope="row" className="px-3 py-3 text-left capitalize">{label}</th>
                {[c.compared, c.baseline, c.candidate, c.added, c.removed, c.unresolved].map((n, i) =>
                  <td className="px-3 py-3" key={i}>{n}</td>)}
              </tr>
            })}</tbody>
          </table>
        </div>
        <p role="status" className="m-0 text-headline-medium text-text-primary">{recommendation(report)}</p>
        <details><summary className="cursor-pointer">Compare pack digests</summary>
          <p className="break-all">Baseline <code>{report.baseline}</code></p>
          <p className="break-all">Candidate <code>{report.candidate}</code></p>
        </details>
      </div>}
    </div>
  </Section>
}
