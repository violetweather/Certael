/** Layout and bucketing for the overview chart and relationship graph. Pure; covered by graph.test.ts. */
import type { RelationshipGraphEdge } from '../api'

/** Fourteen UTC days ending today, with missing days filled as zero. */
export function dailyBuckets(values: { day: string; count: number }[], today = new Date(), length = 14) {
  const byDay = new Map(values.map((value): [string, number] => [value.day.slice(0, 10), value.count]))
  return Array.from({ length }, (_, index) => {
    const date = new Date(Date.UTC(today.getUTCFullYear(), today.getUTCMonth(), today.getUTCDate() - (length - 1 - index)))
    const key = date.toISOString().slice(0, 10)
    return { key, count: byDay.get(key) ?? 0 }
  })
}

export interface GraphLayout {
  nodes: string[]
  positions: Map<string, { x: number; y: number }>
  heaviest: number
  focus: string | null
}

/**
 * Deterministic circular layout: players ordered by total edge weight (ties by
 * name), the focus player in the centre, everyone else on a ring.
 */
export function circularLayout(edges: RelationshipGraphEdge[], focusSubject: string | null,
  center = { x: 300, y: 220 }, radius = { x: 190, y: 180 }): GraphLayout {
  const degree = new Map<string, number>()
  for (const edge of edges) {
    degree.set(edge.sourceSubject, (degree.get(edge.sourceSubject) ?? 0) + edge.totalWeight)
    degree.set(edge.targetSubject, (degree.get(edge.targetSubject) ?? 0) + edge.totalWeight)
  }
  const nodes = [...degree.entries()].sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0])).map(([id]) => id)
  const focus = focusSubject && degree.has(focusSubject) ? focusSubject : null
  const ring = nodes.filter(node => node !== focus)
  const positions = new Map<string, { x: number; y: number }>()
  if (focus) positions.set(focus, { ...center })
  ring.forEach((node, index) => {
    const angle = (index / Math.max(ring.length, 1)) * Math.PI * 2 - Math.PI / 2
    positions.set(node, { x: center.x + Math.cos(angle) * radius.x, y: center.y + Math.sin(angle) * radius.y })
  })
  const heaviest = Math.max(...edges.map(edge => edge.totalWeight), 1)
  return { nodes, positions, heaviest, focus }
}

/** Stroke width grows with the log of edge weight, from 0.75 to 4.75. */
export function edgeWidth(weight: number, heaviest: number) {
  return 0.75 + (Math.log1p(weight) / Math.log1p(Math.max(heaviest, 1))) * 4
}
