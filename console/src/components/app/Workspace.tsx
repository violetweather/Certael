import type { FormEvent, ReactNode } from 'react'
import { Button } from '@/components/base/buttons/button'
import { cx } from '@/utils/cx'

/** A full-width operations view: page header on the chrome surface, then content. */
export function Workspace({ label, title, detail, actions, children }: {
  label: string; title: string; detail: string; actions?: ReactNode; children: ReactNode
}) {
  return <main id="main-content" tabIndex={-1} className="min-w-0 overflow-auto outline-none">
    <header className="flex flex-wrap items-end justify-between gap-4 border-b border-separator-border bg-background-chrome px-4 py-5 sm:px-6">
      <div className="grid max-w-[75ch] gap-1">
        <p className="m-0 text-caption-1-medium text-text-tertiary">{label}</p>
        <h1 className="m-0 text-title-1-regular text-text-primary">{title}</h1>
        <p className="m-0 text-headline-regular text-text-secondary">{detail}</p>
      </div>
      {actions}
    </header>
    <div className="grid gap-4 p-4 sm:p-6">{children}</div>
  </main>
}

/** A bordered panel with a heading row. Panels sit side by side, never nested. */
export function Section({ label, title, count, actions, children, className, headingId }: {
  label?: string; title: string; count?: ReactNode; actions?: ReactNode; children: ReactNode
  className?: string; headingId?: string
}) {
  return <section aria-labelledby={headingId} className={cx('min-w-0 overflow-hidden rounded-xl border border-separator-border bg-background-primary-default', className)}>
    <div className="flex min-h-14 flex-wrap items-center justify-between gap-3 border-b border-separator-border px-4 py-3">
      <div className="grid gap-0.5">
        {label && <p className="m-0 text-caption-1-medium text-text-tertiary">{label}</p>}
        <h2 id={headingId} className="m-0 text-headline-medium text-text-primary">{title}</h2>
      </div>
      {(count !== undefined || actions) && <div className="flex items-center gap-3 text-body-regular text-text-secondary">
        {count !== undefined && <span>{count}</span>}{actions}</div>}
    </div>
    {children}
  </section>
}

/** Filter row: fields that apply together with one Apply button. */
export function FilterBar({ children, onApply, onReset, label = 'Filters' }: {
  children: ReactNode; onApply: () => void; onReset?: () => void; label?: string
}) {
  return <form aria-label={label} onSubmit={(event: FormEvent) => { event.preventDefault(); onApply() }}
    className="grid items-end gap-3 rounded-xl border border-separator-border bg-background-primary-default p-4 sm:grid-cols-[repeat(auto-fit,minmax(11rem,1fr))]">
    {children}
    <div className="flex gap-2">
      <Button type="submit" variant="secondary">Apply</Button>
      {onReset && <Button type="button" variant="ghost" onClick={onReset}>Reset</Button>}
    </div>
  </form>
}

/** Monospace machine value with its full form on hover. */
export function Machine({ value, title }: { value: string; title?: string }) {
  return <span className="machine" title={title ?? value}>{value}</span>
}

/** Small muted secondary line under a table value. */
export function Sub({ children }: { children: ReactNode }) {
  return <span className="block text-caption-1-regular text-text-tertiary">{children}</span>
}

/** Neutral placeholder for an empty table cell. */
export function NoValue({ label = 'None' }: { label?: string }) {
  return <span className="text-text-tertiary">{label}</span>
}
