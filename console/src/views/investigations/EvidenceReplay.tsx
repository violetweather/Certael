import { useEffect, useState } from 'react'
import type { TimelineEntry } from '@/lib/cases'
import { Button } from '@/components/base/buttons/button'
import { formatInstant } from '@/lib/format'

/** A case-local review cursor. Bookmarks never leave the open workspace. */
export function EvidenceReplay({ entries }: { entries: TimelineEntry[] }) {
  const [index, setIndex] = useState(0)
  const [playing, setPlaying] = useState(false)
  const [marks, setMarks] = useState<string[]>([])
  const last = entries.length - 1
  const cursor = Math.min(last, index)
  const current = entries[cursor]
  useEffect(() => {
    if (!playing || !current) return
    const tick = window.setTimeout(() => {
      if (cursor + 1 >= last) setPlaying(false)
      setIndex(Math.min(cursor + 1, last))
    }, 2000)
    return () => window.clearTimeout(tick)
  }, [cursor, current, last, playing])
  if (!current) return null

  function seek(next: number) {
    setPlaying(false)
    setIndex(Math.max(0, Math.min(last, next)))
  }
  const id = (entry: TimelineEntry) => [entry.kind, entry.id, entry.at].join('/')
  const key = id(current)
  const marked = marks.includes(key)
  return <div role="group" aria-label="Evidence replay" className="grid min-w-0 gap-3 border-b border-separator-border px-4 py-4">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <strong className="text-headline-medium text-text-primary">Event {cursor + 1} of {entries.length}</strong>
      <time dateTime={current.at} className="machine text-caption-1-medium text-text-secondary">{formatInstant(current.at)} UTC</time>
    </div>
    <div className="grid gap-1 border-s-2 border-accent-600 ps-3 [overflow-wrap:anywhere]" aria-live={playing ? 'off' : 'polite'}>
      <span className="text-caption-1-medium text-text-secondary">
        {current.kind === 'activity' ? 'Case activity' : current.trust ?? 'Evidence'}
      </span>
      <strong className="text-body-medium text-text-primary">{current.title}</strong>
      <span className="text-body-regular text-text-secondary">{current.detail}</span>
      {current.digest && <details className="text-caption-1-regular text-text-secondary">
        <summary className="cursor-pointer">Replay digest</summary>
        <code>{current.digest}</code>
      </details>}
    </div>
    {last > 0 && <>
      <input aria-label="Review event" aria-valuetext={`Event ${cursor + 1} of ${entries.length}`}
        className="m-0 h-6 w-full cursor-pointer accent-accent-600" type="range" min={1} max={entries.length}
        value={cursor + 1} onChange={e => seek(Number(e.target.value) - 1)} />
      <div className="flex flex-wrap items-center gap-2">
        <Button variant="secondary" size="small" disabled={cursor === 0} onClick={() => seek(cursor - 1)}>Previous event</Button>
        <Button size="small" onClick={() => {
          if (cursor === last) setIndex(0)
          setPlaying(!playing)
        }}>{playing ? 'Pause' : cursor === last ? 'Replay events' : 'Play events'}</Button>
        <Button variant="secondary" size="small" disabled={cursor === last} onClick={() => seek(cursor + 1)}>Next event</Button>
        <Button variant="ghost" size="small" onClick={() => {
          setPlaying(false)
          setMarks(marked ? marks.filter(m => m !== key) : [...marks, key])
        }}>{marked ? 'Remove bookmark' : 'Bookmark event'}</Button>
      </div>
      <div className="flex flex-wrap items-center gap-2 text-caption-1-regular text-text-secondary">
        <span>One event every two seconds. Bookmarks last until you leave this timeline.</span>
        {entries.map((item, i) => marks.includes(id(item)) &&
          <button type="button" key={id(item)} className="cursor-pointer text-accent-600 underline" onClick={() => seek(i)}>Go to event {i + 1}</button>)}
      </div>
    </>}
  </div>
}
