import { lazy, Suspense, useRef, useState, type KeyboardEvent } from 'react'
import { FolderSearch, ListFilter, SlidersHorizontal, UserRound } from 'lucide-react'
import type { CaseSummary } from '@/api'
import { CursorPager } from '@/components/app/CursorPager'
import { PageStatus } from '@/components/app/PageStatus'
import { StateBadge } from '@/components/app/StatusChip'
import { Counter } from '@/components/base/badges/counter'
import { Button } from '@/components/base/buttons/button'
import { SearchField } from '@/components/base/search-field/search-field'
import { SegmentedControl, SegmentedControlItem } from '@/components/base/segmented-control/segmented-control'
import { Skeleton } from '@/components/base/skeleton/skeleton'
import { sortLabel, stateLabels } from '@/lib/cases'
import { humanize, relativeTime, shortId } from '@/lib/format'
import type { CaseQueue as Queue } from '@/shell/useCaseQueue'
import { cx } from '@/utils/cx'

const loadFilters = () => import('./QueueFiltersDrawer')
const QueueFiltersDrawer = lazy(loadFilters)

export function CaseQueuePane({ queue, hidden, onSelect }: {
  queue: Queue; hidden: boolean; onSelect: (id: string) => void
}) {
  const [filtersOpen, setFiltersOpen] = useState(false)
  const { filters, setFilters, cases, pager, filterCount } = queue
  const stateKey = filters.state || 'active'
  return <aside id="investigation-queue" tabIndex={-1} aria-label="Investigation queue"
    className={cx('min-h-0 flex-col border-e border-separator-border bg-background-primary-default outline-none md:flex',
      hidden ? 'hidden' : 'flex')}>
    <header className="flex items-end justify-between gap-3 px-4 pt-4 pb-3">
      <div className="grid gap-0.5">
        <p className="m-0 text-caption-1-medium text-text-tertiary">Investigation queue</p>
        <h1 className="m-0 text-title-2-regular text-text-primary">Cases</h1>
      </div>
      <Button variant="secondary" size="small" leadingIcon={SlidersHorizontal}
        onPointerEnter={() => void loadFilters()} onFocus={() => void loadFilters()} onClick={() => setFiltersOpen(true)}>
        Filter and sort{filterCount > 0 && <Counter color="primary" className="ms-1.5">{filterCount}<span className="sr-only"> active</span></Counter>}
      </Button>
    </header>
    <div className="grid gap-3 px-4 pb-3">
      <SegmentedControl aria-label="Filter cases by state" className="w-full"
        selectedKeys={[stateKey]} onSelectionChange={keys => {
          const next = [...keys][0]
          setFilters({ state: next === 'active' || next === undefined ? '' : String(next) })
        }}>
        <SegmentedControlItem id="active" className="flex-1">Active</SegmentedControlItem>
        <SegmentedControlItem id="Open" className="flex-1">Open</SegmentedControlItem>
        <SegmentedControlItem id="InReview" className="flex-1">In review</SegmentedControlItem>
      </SegmentedControl>
      <SearchField id="case-search" aria-label="Search cases" shape="rounded" isLoading={cases.isFetching && !cases.isPending}
        placeholder="Case, player, finding, or metadata" value={queue.searchText}
        onChange={queue.setSearchText} onSubmit={queue.submitSearch} />
      <div className="flex min-h-6 items-center gap-2 text-caption-1-medium text-text-secondary">
        <ListFilter aria-hidden="true" className="size-3.5 shrink-0" />
        <span className="min-w-0 flex-1 truncate">
          {filters.state ? stateLabels[filters.state as keyof typeof stateLabels] : 'Open and in-review cases'} · {sortLabel(filters.sortBy)}
        </span>
        {filterCount > 0 && <button type="button" onClick={queue.clearFilters}
          className="min-h-6 rounded-sm px-1 text-accent-600 hover:underline pointer-coarse:min-h-11">
          Clear {filterCount} {filterCount === 1 ? 'filter' : 'filters'}</button>}
      </div>
    </div>
    <CaseList cases={cases.data?.items} pending={cases.isPending} error={cases.error}
      selected={queue.selected} onSelect={onSelect} onRetry={() => void cases.refetch()} />
    <CursorPager label="Case queue pages" pager={pager} pending={cases.isFetching}
      hasNext={Boolean(cases.data?.hasMore && cases.data.nextCursor)} nextCursor={cases.data?.nextCursor} />
    {filtersOpen && <Suspense fallback={null}>
      <QueueFiltersDrawer filters={filters} isOpen={filtersOpen} onOpenChange={setFiltersOpen} onApply={setFilters} />
    </Suspense>}
  </aside>
}

function CaseList({ cases, pending, error, selected, onSelect, onRetry }: {
  cases?: CaseSummary[]; pending: boolean; error: Error | null; selected: string | null
  onSelect: (id: string) => void; onRetry: () => void
}) {
  const refs = useRef<Array<HTMLButtonElement | null>>([])
  if (pending) return <div role="status" aria-live="polite" aria-busy="true" className="grid flex-1 content-start gap-px border-t border-separator-border">
    <span className="sr-only">Loading cases</span>
    {Array.from({ length: 7 }, (_, index) => <div key={index} className="grid gap-2 px-4 py-3">
      <Skeleton shape="text" className="h-3 w-24" /><Skeleton shape="text" className="h-4 w-56 max-w-full" />
      <Skeleton shape="text" className="h-3 w-40" /></div>)}
  </div>
  if (error) return <PageStatus compact kind="error" title="The case queue is unavailable"
    detail={error.message} action="Try again" onAction={onRetry} />
  if (!cases?.length) return <div className="grid flex-1 content-start justify-items-start gap-2 border-t border-separator-border p-6 text-text-secondary">
    <FolderSearch aria-hidden="true" className="size-6 text-foreground-icon-tertiary" />
    <h2 className="m-0 text-headline-medium text-text-primary">No cases match this view</h2>
    <p className="m-0 text-body-regular">Change the state filter or clear the search to broaden the queue.</p>
  </div>
  const keyDown = (event: KeyboardEvent, index: number) => {
    const next = event.key === 'ArrowDown' ? Math.min(index + 1, cases.length - 1)
      : event.key === 'ArrowUp' ? Math.max(index - 1, 0)
      : event.key === 'Home' ? 0 : event.key === 'End' ? cases.length - 1 : null
    if (next !== null) { event.preventDefault(); refs.current[next]?.focus() }
  }
  return <ul aria-label={`${cases.length} cases`} className="m-0 min-h-0 flex-1 list-none overflow-y-auto border-t border-separator-border p-0">
    {cases.map((item, index) => {
      const current = selected === item.caseId
      return <li key={item.caseId} className="border-b border-separator-border">
        <button type="button" ref={element => { refs.current[index] = element }}
          aria-current={current ? 'true' : undefined}
          onClick={() => onSelect(item.caseId)} onKeyDown={event => keyDown(event, index)}
          className={cx('relative grid w-full gap-1 px-4 py-3 text-start outline-none focus-visible:z-10 focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-border-focus-ring',
            current ? 'bg-background-selected before:absolute before:inset-y-0 before:start-0 before:w-0.5 before:bg-accent-600' : 'hover:bg-background-primary-hover')}>
          <span className="flex items-center justify-between gap-3 text-caption-1-medium text-text-tertiary">
            <span className="machine">CASE-{shortId(item.caseId)}</span>
            <time dateTime={item.updatedAt}>{relativeTime(item.updatedAt)}</time>
          </span>
          <strong title={item.title} className="truncate text-headline-medium text-text-primary">{item.title}</strong>
          <span className="flex min-w-0 items-center gap-1.5 text-body-2-regular text-text-secondary" title={item.playerSubject}>
            <UserRound aria-hidden="true" className="size-3.5 shrink-0" /><span className="machine truncate">{item.playerSubject}</span>
          </span>
          <span className="flex min-w-0 items-center justify-between gap-2">
            <span className="flex min-w-0 items-center gap-2 text-caption-1-medium text-text-secondary">
              <StateBadge state={item.state} />
              <span className="truncate">{[item.category || 'General', item.highestRisk > 0 ? `Risk ${item.highestRisk}` : null,
                item.signalFamilies?.[0] ? humanize(item.signalFamilies[0]) : null].filter(Boolean).join(' · ')}</span>
            </span>
            <span className="max-w-[40%] shrink-0 truncate text-caption-1-regular text-text-tertiary" title={item.assignedTo ?? 'Unassigned'}>
              {item.assignedTo ?? 'Unassigned'}</span>
          </span>
        </button>
      </li>
    })}
  </ul>
}
