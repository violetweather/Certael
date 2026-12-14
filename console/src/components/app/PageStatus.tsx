import { CircleAlert } from 'lucide-react'

/**
 * Full-page or panel status for loading and errors. Deliberately free of
 * React Aria and tailwind-merge: it renders from the entry chunk before the
 * console shell has loaded.
 */
export function PageStatus({ kind, title, detail, action, onAction, compact = false }: {
  kind: 'loading' | 'error'; title: string; detail?: string; action?: string; onAction?: () => void; compact?: boolean
}) {
  const Heading = compact ? 'h2' : 'h1'
  return <div role={kind === 'error' ? 'alert' : 'status'}
    className={compact
      ? 'grid min-h-56 content-center justify-items-start gap-3 p-6'
      : 'mx-auto grid min-h-dvh max-w-[34rem] content-center justify-items-start gap-3 p-8'}>
    {kind === 'loading'
      ? <span aria-hidden="true" className="size-6 animate-spin rounded-full border-2 border-separator-border border-t-accent-600 motion-reduce:animate-none" />
      : <CircleAlert aria-hidden="true" className="size-7 text-status-review" />}
    <Heading className="m-0 text-title-2-regular text-text-primary">{title}</Heading>
    {detail && <p className="m-0 max-w-[60ch] text-headline-regular text-text-secondary">{detail}</p>}
    {action && <button type="button" onClick={onAction}
      className="inline-flex h-9 items-center rounded-md border border-border-button-default bg-background-primary-default px-3 text-body-medium text-text-primary hover:bg-background-primary-hover pointer-coarse:h-11">
      {action}</button>}
  </div>
}
