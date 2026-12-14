import { describe, expect, it } from 'vitest'
import { circularLayout, dailyBuckets, edgeWidth } from './graph'

describe('daily buckets', () => {
  it('returns 14 UTC days ending today with missing days as zero', () => {
    const days = dailyBuckets([{ day: '2026-11-14T00:00:00Z', count: 4 }, { day: '2026-11-01T00:00:00Z', count: 2 }],
      new Date('2026-11-14T18:00:00Z'))
    expect(days).toHaveLength(14)
    expect(days[0]).toEqual({ key: '2026-11-01', count: 2 })
    expect(days[13]).toEqual({ key: '2026-11-14', count: 4 })
    expect(days.slice(1, 13).every(day => day.count === 0)).toBe(true)
  })
})

describe('relationship layout', () => {
  const edge = (sourceSubject: string, targetSubject: string, totalWeight: number) =>
    ({ sourceSubject, targetSubject, edgeKind: 'Trade', totalWeight, eventCount: 1, lastObservedAt: '' })

  it('orders players by total weight and puts the focus player in the centre', () => {
    const layout = circularLayout([edge('a', 'b', 5), edge('b', 'c', 3)], 'c')
    expect(layout.nodes).toEqual(['b', 'a', 'c'])
    expect(layout.focus).toBe('c')
    expect(layout.positions.get('c')).toEqual({ x: 300, y: 220 })
    expect(layout.heaviest).toBe(5)
  })

  it('ignores a focus player who has no edges and is deterministic', () => {
    const edges = [edge('x', 'y', 1), edge('y', 'z', 1)]
    const first = circularLayout(edges, 'nobody')
    expect(first.focus).toBeNull()
    expect([...circularLayout(edges, null).positions]).toEqual([...first.positions])
  })

  it('scales edge width with weight', () => {
    expect(edgeWidth(0, 10)).toBeCloseTo(0.75)
    expect(edgeWidth(10, 10)).toBeCloseTo(4.75)
  })
})
