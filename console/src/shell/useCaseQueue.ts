import { useCallback, useEffect, useMemo, useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { api, type OperatorSession } from '@/api'
import { useCursorPager } from '@/hooks/useCursorPager'
import { useDebouncedValue } from '@/hooks/useDebouncedValue'
import { parseCaseLink, type SortBy, type SortDirection } from '@/lib/cases'

export interface CaseFilters {
  state: string
  search: string
  category: string
  ruleId: string
  signalFamily: string
  sortBy: SortBy
  sortDirection: SortDirection
}

export const defaultFilters: CaseFilters = {
  state: '', search: '', category: '', ruleId: '', signalFamily: '', sortBy: 'UpdatedAt', sortDirection: 'Descending',
}

/**
 * Case queue state. It lives in the shell (not the investigations view) so
 * filters, page and selection survive a trip to another view, as before.
 * The queue is only fetched once a view needs it.
 */
export function useCaseQueue(session: OperatorSession, enabled: boolean) {
  const deepLink = useMemo(() => parseCaseLink(window.location.search), [])
  const [filters, setFilterState] = useState<CaseFilters>(defaultFilters)
  const [searchText, setSearchText] = useState('')
  const [selected, setSelected] = useState<string | null>(deepLink)
  const pager = useCursorPager()
  const { reset } = pager

  const setFilters = useCallback((patch: Partial<CaseFilters>) => {
    setFilterState(current => ({ ...current, ...patch }))
    reset()
  }, [reset])

  // Typing in the search box settles for 300 ms before a request goes out.
  const settledSearch = useDebouncedValue(searchText.trim(), 300)
  useEffect(() => {
    setFilterState(current => current.search === settledSearch ? current : { ...current, search: settledSearch })
    reset()
  }, [settledSearch, reset])
  const submitSearch = useCallback(() => setFilters({ search: searchText.trim() }), [searchText, setFilters])

  const cases = useQuery({
    queryKey: ['cases', session.tenantId, session.environmentId, filters.state, filters.search, filters.category,
      filters.ruleId, filters.signalFamily, filters.sortBy, filters.sortDirection, pager.cursor ?? ''],
    queryFn: () => api.casePage(session, { ...filters, cursor: pager.cursor, pageSize: 25 }),
    placeholderData: keepPreviousData,
    enabled,
  })

  // Keep a selection: the deep-linked case first, otherwise the first row.
  useEffect(() => {
    if (selected !== null && selected === deepLink) return
    const items = cases.data?.items
    if (!items || cases.isPlaceholderData) return
    if (items.length === 0) setSelected(null)
    else if (!items.some(value => value.caseId === selected)) setSelected(items[0]!.caseId)
  }, [cases.data, cases.isPlaceholderData, selected, deepLink])

  const clearFilters = useCallback(() => {
    setSearchText('')
    setFilterState(current => ({ ...defaultFilters, state: current.state }))
    reset()
  }, [reset])

  const applyRuleFilter = useCallback((ruleId: string) => {
    setFilters({ ruleId, sortBy: 'Rule', sortDirection: 'Ascending' })
  }, [setFilters])

  const filterCount = [filters.search, filters.category, filters.ruleId, filters.signalFamily].filter(Boolean).length
  const activeGameId = cases.data?.items.find(item => item.caseId === selected)?.gameId ?? cases.data?.items[0]?.gameId ?? ''

  return { filters, setFilters, searchText, setSearchText, submitSearch, clearFilters, applyRuleFilter, filterCount,
    pager, cases, selected, setSelected, deepLink, activeGameId }
}

export type CaseQueue = ReturnType<typeof useCaseQueue>
