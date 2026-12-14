import { useCallback, useRef } from 'react'
import { useQuery } from '@tanstack/react-query'
import { BookOpen } from 'lucide-react'
import { api, type OperatorSession } from '@/api'
import { PageStatus } from '@/components/app/PageStatus'
import { CaseSkeleton } from '@/components/app/states'
import { breakpoints } from '@/hooks/useMediaQuery'
import type { CaseQueue } from '@/shell/useCaseQueue'
import { cx } from '@/utils/cx'
import { CaseQueuePane } from './CaseQueue'
import { CaseWorkspace } from './CaseWorkspace'

/**
 * Master-detail investigation view. From 960px the queue and the case sit
 * side by side; narrower, choosing a case drills in, moves focus into the
 * case, and "Case queue" returns focus to the row it came from.
 */
export default function InvestigationsView({ session, queue, mobileDetail, onMobileDetail }: {
  session: OperatorSession; queue: CaseQueue; mobileDetail: boolean; onMobileDetail: (open: boolean) => void
}) {
  const workspaceRef = useRef<HTMLElement>(null)
  const returnFocusRef = useRef<HTMLElement | null>(null)
  const { selected, setSelected } = queue
  const detail = useQuery({
    queryKey: ['case', selected],
    queryFn: () => api.case(session, selected!),
    enabled: selected !== null,
    staleTime: 15_000,
  })

  const selectCase = useCallback((id: string) => {
    setSelected(id)
    if (window.matchMedia(breakpoints.narrow).matches) {
      returnFocusRef.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
      onMobileDetail(true)
      requestAnimationFrame(() => workspaceRef.current?.focus())
    }
  }, [setSelected, onMobileDetail])

  const backToQueue = useCallback(() => {
    if (window.matchMedia(breakpoints.narrow).matches) {
      onMobileDetail(false)
      requestAnimationFrame(() => (returnFocusRef.current ?? document.getElementById('investigation-queue'))?.focus())
    } else {
      document.querySelector<HTMLElement>('#investigation-queue [aria-current="true"]')?.focus()
    }
  }, [onMobileDetail])

  const applyRuleFilter = useCallback((ruleId: string) => {
    queue.applyRuleFilter(ruleId)
    onMobileDetail(false)
    requestAnimationFrame(() => document.getElementById('case-search')?.focus())
  }, [queue, onMobileDetail])

  return <div className="grid min-h-0 md:grid-cols-[20rem_minmax(0,1fr)]">
    <CaseQueuePane queue={queue} hidden={mobileDetail} onSelect={selectCase} />
    <main ref={workspaceRef} id="main-content" tabIndex={-1} aria-label="Case workspace"
      className={cx('min-h-0 min-w-0 overflow-auto bg-background-full outline-none md:block', mobileDetail ? 'block' : 'hidden')}>
      {!selected ? <WorkspaceEmpty filtered={Boolean(queue.filters.state || queue.filters.search)} />
        : detail.isPending ? <CaseSkeleton />
        : detail.isError ? <PageStatus compact kind="error" title="This case could not be loaded"
          detail={detail.error.message} action="Try again" onAction={() => void detail.refetch()} />
        : <CaseWorkspace detail={detail.data} session={session} onRuleFilter={applyRuleFilter} onBack={backToQueue} />}
    </main>
  </div>
}

function WorkspaceEmpty({ filtered }: { filtered: boolean }) {
  return <div className="grid max-w-[34rem] content-center justify-items-start gap-3 p-8">
    <BookOpen aria-hidden="true" className="size-7 text-foreground-icon-tertiary" />
    <h2 className="m-0 text-title-2-regular">{filtered ? 'No case is selected' : 'The investigation queue is clear'}</h2>
    <p className="m-0 text-headline-regular text-text-secondary">{filtered
      ? 'Choose a case from the queue to inspect its evidence and audit history.'
      : 'New cases appear only when a signed policy reaches its review or bounded-action threshold.'}</p>
  </div>
}
