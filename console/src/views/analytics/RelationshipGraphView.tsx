import { lazy, Suspense, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { operations, type OperatorSession } from '@/api'
import { DataTable } from '@/components/app/DataTable'
import { InlineEmpty, QueryState } from '@/components/app/states'
import { FilterBar, Machine, Section } from '@/components/app/Workspace'
import { Input } from '@/components/base/input/input'
import { Select, SelectItem } from '@/components/base/select/select'
import { Skeleton } from '@/components/base/skeleton/skeleton'
import { formatTime, relativeTime } from '@/lib/format'

// The SVG graph and its layout code load only when a graph is drawn.
const GraphCanvas = lazy(() => import('./GraphCanvas'))

export default function RelationshipGraphView({ session, initialGameId }: { session: OperatorSession; initialGameId: string }) {
  const [draft, setDraft] = useState({ gameId: initialGameId, playerSubject: '', days: '30' })
  const [filters, setFilters] = useState(draft)
  const graph = useQuery({ queryKey: ['relationship-graph', session.tenantId, session.environmentId, filters],
    queryFn: () => operations.relationshipGraph(session, { ...filters, maximumEdges: 150 }), enabled: Boolean(filters.gameId) })
  return <>
    <FilterBar label="Relationship graph filters" onApply={() => setFilters(draft)}>
      <Input label="Game ID" isRequired value={draft.gameId} placeholder="your-game-id" fieldClassName="[&_input]:font-mono"
        onChange={value => setDraft({ ...draft, gameId: value.trim() })} />
      <Input label="Focus on player" value={draft.playerSubject} placeholder="Optional" fieldClassName="[&_input]:font-mono"
        onChange={value => setDraft({ ...draft, playerSubject: value.trim() })} />
      <Select label="Window" selectedKey={draft.days} onSelectionChange={key => setDraft({ ...draft, days: String(key) })}>
        <SelectItem id="7">7 days</SelectItem><SelectItem id="30">30 days</SelectItem><SelectItem id="90">90 days</SelectItem>
      </Select>
    </FilterBar>
    {!filters.gameId ? <Section title="Relationship graph"><InlineEmpty title="Choose a game"
      detail="Relationship edges are stored per game. Enter a game ID to draw its graph." /></Section>
      : <QueryState query={graph}>{data => <>
        <Section label={`Since ${formatTime(data.since)}`} title="Strongest relationships"
          count={`${data.edges.length} edges${data.truncated ? ' (limited)' : ''}`}>
          {data.edges.length
            ? <Suspense fallback={<div className="p-4"><Skeleton className="h-80 w-full" /></div>}><GraphCanvas graph={data} /></Suspense>
            : <InlineEmpty title="No relationship edges" detail="Edges appear when the game records matches, trades, gifts, or party events." />}
        </Section>
        <Section label="Edge list" title="Weighted edges" count={data.edges.length}>
          <DataTable label="Weighted edges" rows={data.edges} pageSize={25} rowKey={row => `${row.sourceSubject}|${row.targetSubject}|${row.edgeKind}`}
            empty={{ title: 'No edges', detail: 'Nothing to list for this window.' }}
            columns={[
              { header: 'From', cell: row => <Machine value={row.sourceSubject} /> },
              { header: 'To', cell: row => <Machine value={row.targetSubject} /> },
              { header: 'Kind', cell: row => row.edgeKind },
              { header: 'Weight', numeric: true, cell: row => <span className="machine">{row.totalWeight}</span> },
              { header: 'Events', numeric: true, cell: row => <span className="machine">{row.eventCount}</span> },
              { header: 'Last seen', cell: row => <time dateTime={row.lastObservedAt} title={formatTime(row.lastObservedAt)}>{relativeTime(row.lastObservedAt)}</time> },
            ]} />
        </Section>
      </>}</QueryState>}
  </>
}
