import { useMemo } from 'react'
import type { RelationshipGraph } from '@/api'
import { circularLayout, edgeWidth } from '@/lib/graph'

/**
 * Deterministic circular layout. Edge kinds differ by stroke pattern as well
 * as colour, and the legend names both, so kind never depends on colour alone.
 */
type EdgeStyle = { className: string; dash?: string; label: string }
const edgeStyle: Record<string, EdgeStyle> = {
  trade: { className: 'stroke-status-review', label: 'Trade, gift or marketplace' },
  gift: { className: 'stroke-status-review', label: 'Trade, gift or marketplace' },
  marketplace: { className: 'stroke-status-review', label: 'Trade, gift or marketplace' },
  match: { className: 'stroke-status-context', dash: '6 3', label: 'Match or outcome' },
  outcome: { className: 'stroke-status-context', dash: '6 3', label: 'Match or outcome' },
  party: { className: 'stroke-status-confirmed', dash: '1.5 3', label: 'Party' },
}
const fallbackEdge: EdgeStyle = { className: 'stroke-border-button-default', label: 'Other' }

export default function GraphCanvas({ graph }: { graph: RelationshipGraph }) {
  const layout = useMemo(() => circularLayout(graph.edges, graph.focusSubject), [graph])
  const legend = [...new Map(graph.edges.map(edge => {
    const style = edgeStyle[edge.edgeKind.toLowerCase()] ?? fallbackEdge
    return [style.label, style] as const
  })).values()]
  return <figure className="m-0 p-4">
    <svg viewBox="0 0 600 440" role="img" aria-label={`Relationship graph with ${layout.nodes.length} players and ${graph.edges.length} edges`}
      className="block max-h-[32rem] w-full">
      {graph.edges.map(edge => {
        const from = layout.positions.get(edge.sourceSubject)
        const to = layout.positions.get(edge.targetSubject)
        if (!from || !to) return null
        const style = edgeStyle[edge.edgeKind.toLowerCase()] ?? fallbackEdge
        return <line key={`${edge.sourceSubject}|${edge.targetSubject}|${edge.edgeKind}`} x1={from.x} y1={from.y} x2={to.x} y2={to.y}
          strokeWidth={edgeWidth(edge.totalWeight, layout.heaviest)} strokeDasharray={style.dash}
          strokeOpacity={0.85} className={style.className}>
          <title>{`${edge.sourceSubject} to ${edge.targetSubject} · ${edge.edgeKind} · weight ${edge.totalWeight}`}</title>
        </line>
      })}
      {layout.nodes.map(node => {
        const position = layout.positions.get(node)
        if (!position) return null
        const focus = node === layout.focus
        return <g key={node} transform={`translate(${position.x} ${position.y})`}>
          <circle r={focus ? 9 : 6} strokeWidth={2} className={focus ? 'fill-accent-600 stroke-background-primary-default' : 'fill-text-primary stroke-background-primary-default'} />
          <title>{focus ? `${node} (focus player)` : node}</title>
          {layout.nodes.length <= 40 && <text y={-11} textAnchor="middle" strokeWidth={3} paintOrder="stroke" className="fill-text-secondary stroke-background-primary-default font-mono text-[10px]">
            {node.length > 14 ? `${node.slice(0, 13)}…` : node}</text>}
        </g>
      })}
    </svg>
    <figcaption className="mt-3 grid gap-2 text-caption-1-regular text-text-secondary">
      <ul aria-label="Edge kinds" className="m-0 flex list-none flex-wrap gap-x-5 gap-y-1 p-0">{legend.map(style =>
        <li key={style.label} className="flex items-center gap-2">
          <svg aria-hidden="true" width="24" height="6"><line x1="0" x2="24" y1="3" y2="3" strokeWidth="2"
            strokeDasharray={style.dash} className={style.className} /></svg>{style.label}
        </li>)}</ul>
      <span>Line width grows with total edge weight. Hover a line or node for exact values; the table below lists every edge.</span>
    </figcaption>
  </figure>
}
