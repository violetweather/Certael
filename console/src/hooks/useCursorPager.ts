import { useCallback, useMemo, useState } from 'react'

/** Cursor stack for server-side pagination: page N uses the cursor returned by page N-1. */
export function useCursorPager() {
  const [cursors, setCursors] = useState<string[]>([])
  const reset = useCallback(() => setCursors([]), [])
  const previous = useCallback(() => setCursors(values => values.slice(0, -1)), [])
  const next = useCallback((cursor: string | null | undefined) => {
    if (cursor) setCursors(values => [...values, cursor])
  }, [])
  return useMemo(() => ({ cursor: cursors.at(-1), page: cursors.length + 1, reset, previous, next }),
    [cursors, reset, previous, next])
}

export type CursorPager = ReturnType<typeof useCursorPager>
