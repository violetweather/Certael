import { useState } from 'react'
import { Clock3, Link2, LockKeyhole, MessageSquareText } from 'lucide-react'
import type { CaseActivity } from '@/api'
import { InlineEmpty } from '@/components/app/states'
import { Button } from '@/components/base/buttons/button'
import { activityLabel } from '@/lib/cases'
import { formatTime } from '@/lib/format'

function activityIcon(value: string) {
  if (value.includes('Note')) return MessageSquareText
  if (value.includes('Action')) return LockKeyhole
  if (value.includes('Evidence')) return Link2
  return Clock3
}

/**
 * Immutable case activity, newest last as recorded. Long histories render
 * 20 entries at a time behind "Show more" instead of all at once.
 */
export function ActivityList({ activity, expanded = false }: { activity: CaseActivity[]; expanded?: boolean }) {
  const [visible, setVisible] = useState(20)
  const shown = activity.slice(0, visible)
  return <section aria-labelledby={expanded ? undefined : 'activity-heading'}>
    {!expanded && <div className="flex min-h-14 items-center justify-between border-b border-separator-border px-4">
      <h2 id="activity-heading" className="m-0 text-headline-medium">Case activity</h2>
      <span className="text-body-regular text-text-secondary">{activity.length}</span>
    </div>}
    {activity.length ? <ol className="m-0 list-none p-0">{shown.map(item => {
      const Icon = activityIcon(item.activityType)
      return <li key={item.activityId} className="grid grid-cols-[2rem_minmax(0,1fr)] gap-3 border-b border-separator-border px-4 py-3">
        <span aria-hidden="true" className="grid size-8 place-items-center rounded-md border border-separator-border-strong text-foreground-icon-secondary">
          <Icon className="size-4" /></span>
        <div className="grid min-w-0 gap-0.5">
          <strong className="text-body-medium text-text-primary">{activityLabel(item.activityType)}</strong>
          <p className="m-0 text-body-regular text-text-secondary">{item.reason}</p>
          <span className="text-caption-1-regular text-text-tertiary [overflow-wrap:anywhere]">{item.actorSubject} · <time dateTime={item.occurredAt}>{formatTime(item.occurredAt)}</time></span>
        </div>
      </li>
    })}</ol> : <InlineEmpty title="No activity remains" detail="New case operations will appear here as immutable records." />}
    {activity.length > visible && <div className="p-3"><Button variant="ghost" size="small" onClick={() => setVisible(count => count + 20)}>
      Show {Math.min(20, activity.length - visible)} more</Button></div>}
  </section>
}
