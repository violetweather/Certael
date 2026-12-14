import type { ReactNode } from 'react'
import { CircleAlert, FileSearch, LockKeyhole } from 'lucide-react'
import { ApiError } from '@/api'
import { Skeleton, SkeletonText } from '@/components/base/skeleton/skeleton'
import { PageStatus } from './PageStatus'

/** Empty result inside a panel: says what is missing and what changes it. */
export function InlineEmpty({ title, detail, icon: Icon = FileSearch }: {
  title: string; detail: string; icon?: typeof FileSearch
}) {
  return <div className="flex items-start gap-3 px-4 py-6 text-text-secondary">
    <Icon aria-hidden="true" className="mt-0.5 size-5 shrink-0 text-foreground-icon-tertiary" />
    <div className="grid gap-1">
      <h3 className="m-0 text-headline-medium text-text-primary">{title}</h3>
      <p className="m-0 max-w-[65ch] text-body-regular">{detail}</p>
    </div>
  </div>
}

/** Shown in place of a form when the delegated identity lacks a scope. */
export function PermissionMessage({ scope }: { scope: string }) {
  return <p className="m-0 flex items-start gap-2 p-4 text-body-regular text-text-secondary">
    <LockKeyhole aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
    <span>Your delegated identity does not include <span className="machine text-text-primary">{scope}</span>.</span>
  </p>
}

export function FormError({ error }: { error: Error }) {
  return <p role="alert" className="m-0 flex items-start gap-2 text-body-regular text-text-error-primary">
    <CircleAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
    <span>{error instanceof ApiError && error.status === 409
      ? 'The record changed in another session. Refresh it before trying again.'
      : error.message}</span>
  </p>
}

/** Loading placeholder shaped like a table: a header row and a few lines. */
export function TableSkeleton({ rows = 6, label = 'Loading' }: { rows?: number; label?: string }) {
  return <div role="status" aria-live="polite" aria-busy="true" className="grid gap-3 p-4">
    <span className="sr-only">{label}</span>
    <Skeleton shape="text" className="h-4 w-full" />
    {Array.from({ length: rows }, (_, index) => <Skeleton key={index} shape="text" className="h-8 w-full" />)}
  </div>
}

/** Loading placeholder for a whole view: header block and two panels. */
export function ViewSkeleton({ label = 'Loading' }: { label?: string }) {
  return <div role="status" aria-live="polite" aria-busy="true" className="grid gap-4 p-4 sm:p-6">
    <span className="sr-only">{label}</span>
    <div className="grid gap-3"><Skeleton shape="text" className="h-3 w-32" /><Skeleton shape="text" className="h-7 w-72 max-w-full" />
      <Skeleton shape="text" className="h-4 w-[32rem] max-w-full" /></div>
    <Skeleton className="h-24 w-full" />
    <div className="grid gap-4 lg:grid-cols-2"><Skeleton className="h-64 w-full" /><Skeleton className="h-64 w-full" /></div>
  </div>
}

/** Loading placeholder for a case dossier. */
export function CaseSkeleton() {
  return <div role="status" aria-live="polite" aria-busy="true" className="grid gap-4 p-4">
    <span className="sr-only">Loading case</span>
    <Skeleton shape="text" className="h-3 w-40" />
    <Skeleton shape="text" className="h-7 w-[28rem] max-w-full" />
    <div className="rounded-xl border border-separator-border p-4"><SkeletonText lines={4} /></div>
    <Skeleton className="h-48 w-full" />
  </div>
}

type QueryLike<T> = { isPending: boolean; isError: boolean; error: Error | null; data: T | undefined; refetch: () => unknown }

/** Loading, error (with a specific 403 message) and success states for one query. */
export function QueryState<T>({ query, children, skeleton }: {
  query: QueryLike<T>; children: (data: T) => ReactNode; skeleton?: ReactNode
}) {
  if (query.isPending) return <>{skeleton ?? <TableSkeleton />}</>
  if (query.isError) {
    const forbidden = query.error instanceof ApiError && query.error.status === 403
    return <PageStatus compact kind="error"
      title={forbidden ? 'Your identity cannot read this view' : 'This view could not be loaded'}
      detail={forbidden ? 'Ask an administrator to delegate the matching read scope to the console.' : query.error?.message}
      action="Try again" onAction={() => void query.refetch()} />
  }
  return <>{children(query.data as T)}</>
}
