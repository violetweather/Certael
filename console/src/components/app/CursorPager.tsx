import { ArrowLeft, ArrowRight } from 'lucide-react'
import { Button } from '@/components/base/buttons/button'
import type { CursorPager as Pager } from '@/hooks/useCursorPager'

/**
 * Previous and next for cursor pages, styled like BoardUI Pagination's end
 * buttons. Cursor APIs do not report a total, so there are no page numbers.
 */
export function CursorPager({ pager, hasNext, nextCursor, pending, label = 'Pages' }: {
  pager: Pager; hasNext: boolean; nextCursor: string | null | undefined; pending: boolean; label?: string
}) {
  return <nav aria-label={label} className="flex items-center justify-between gap-2 border-t border-separator-border px-4 py-2">
    <Button variant="secondary" size="small" leadingIcon={ArrowLeft} disabled={pager.page === 1 || pending}
      onClick={pager.previous}>Previous</Button>
    <span aria-live="polite" className="text-caption-1-medium text-text-secondary">Page {pager.page}</span>
    <Button variant="secondary" size="small" trailingIcon={ArrowRight} disabled={!hasNext || pending}
      onClick={() => pager.next(nextCursor)}>Next</Button>
  </nav>
}
