import { useMemo } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ArrowRight, CircleAlert, RefreshCw } from 'lucide-react'
import { operations, type OperatorOverview, type OperatorSession } from '@/api'
import { InlineEmpty, QueryState, ViewSkeleton } from '@/components/app/states'
import { Section, Workspace } from '@/components/app/Workspace'
import { Button } from '@/components/base/buttons/button'
import { formatTime, sentence } from '@/lib/format'
import { dailyBuckets } from '@/lib/graph'
import { cx } from '@/utils/cx'

export default function OverviewView({ session, onOpenCases }: { session: OperatorSession; onOpenCases: () => void }) {
  // The only always-on poll in the console: the overview promises counts
  // that refresh every minute. It pauses while the tab is hidden.
  const overview = useQuery({ queryKey: ['overview', session.tenantId, session.environmentId],
    queryFn: () => operations.overview(session), refetchInterval: 60_000 })
  return <Workspace label="Security operations" title="Overview"
    detail={`Live state for ${session.tenantId} · ${session.environmentId}. Counts refresh every minute.`}
    actions={<Button variant="secondary" leadingIcon={RefreshCw} disabled={overview.isFetching}
      onClick={() => void overview.refetch()}>{overview.isFetching && !overview.isPending ? 'Refreshing…' : 'Refresh'}</Button>}>
    <QueryState query={overview} skeleton={<ViewSkeleton label="Loading overview" />}>{data => <OverviewBody data={data} onOpenCases={onOpenCases} />}</QueryState>
  </Workspace>
}

function OverviewBody({ data, onOpenCases }: { data: OperatorOverview; onOpenCases: () => void }) {
  return <>
    <div className="grid gap-4 lg:grid-cols-2">
      <MetricGroup title="Cases" metrics={[
        { label: 'Open cases', value: data.openCases, action: onOpenCases },
        { label: 'In review', value: data.inReviewCases, action: onOpenCases },
        { label: 'Opened, last 24 h', value: data.casesOpenedLast24Hours },
        { label: 'Open player reports', value: data.openPlayerReports },
      ]} />
      <MetricGroup title="Findings, last 24 h" metrics={[
        { label: 'All findings', value: data.findingsLast24Hours },
        { label: 'Economy', value: data.economyFindingsLast24Hours },
        { label: 'Relationship', value: data.relationshipFindingsLast24Hours },
      ]} />
      <MetricGroup title="Sessions" metrics={[
        { label: 'Active sessions', value: data.activeSessions },
        { label: 'Active Agent sessions', value: data.activeAgentSessions },
      ]} />
      <MetricGroup title="Failures, last 24 h" metrics={[
        { label: 'Failed admin operations', value: data.failedAuditEventsLast24Hours, alert: data.failedAuditEventsLast24Hours > 0 },
        { label: 'Failed notifications', value: data.failedNotificationsLast24Hours, alert: data.failedNotificationsLast24Hours > 0 },
      ]} />
    </div>
    <div className="grid gap-4 xl:grid-cols-2">
      <Section label="Last 14 days" title="Cases opened per day"><DailyBars values={data.casesOpenedByDay} /></Section>
      <Section label="Last 7 days" title="Findings by signal family"><SignalBars values={data.findingsBySignalFamily} /></Section>
    </div>
    <p className="m-0 text-caption-1-regular text-text-tertiary">Generated {formatTime(data.generatedAt)}.</p>
  </>
}

interface Metric { label: string; value: number; action?: () => void; alert?: boolean }

/** One panel of related counts, divided rather than split into separate cards. */
function MetricGroup({ title, metrics }: { title: string; metrics: Metric[] }) {
  return <section aria-label={title} className="overflow-hidden rounded-xl border border-separator-border bg-background-primary-default">
    <h2 className="m-0 border-b border-separator-border px-4 py-2.5 text-body-medium text-text-secondary">{title}</h2>
    <ul className="m-0 grid list-none grid-cols-2 p-0 sm:grid-cols-[repeat(auto-fit,minmax(9rem,1fr))]">{metrics.map(metric => {
      const body = <>
        <span className="block text-body-regular text-text-secondary">{metric.label}</span>
        <span className={cx('machine flex items-center gap-2 text-title-1-regular', metric.alert ? 'text-status-restriction' : 'text-text-primary')}>
          {metric.value.toLocaleString()}
          {metric.alert && <span className="inline-flex items-center gap-1 font-sans text-caption-1-medium">
            <CircleAlert aria-hidden="true" className="size-3.5" />Needs attention</span>}
        </span>
      </>
      return <li key={metric.label} className="-me-px -mb-px border-e border-b border-separator-border">{metric.action
        ? <button type="button" onClick={metric.action}
          className="grid h-full w-full content-start gap-1 px-4 py-3 text-start hover:bg-background-primary-hover">
          {body}
          <span className="inline-flex items-center gap-1 text-caption-1-medium text-accent-600">Open queue <ArrowRight aria-hidden="true" className="size-3.5" /></span>
        </button>
        : <div className="grid content-start gap-1 px-4 py-3">{body}</div>}</li>
    })}</ul>
  </section>
}

function DailyBars({ values }: { values: { day: string; count: number }[] }) {
  const days = useMemo(() => dailyBuckets(values), [values])
  const maximum = Math.max(...days.map(day => day.count), 1)
  const total = days.reduce((sum, day) => sum + day.count, 0)
  return <figure className="m-0 p-4">
    <svg viewBox="0 0 280 96" role="img" aria-label={`${total} cases opened in the last 14 days`} className="block h-auto w-full">
      <line x1="0" x2="280" y1="88.5" y2="88.5" className="stroke-separator-border-strong" />
      {days.map((day, index) => {
        const height = Math.max(day.count ? 3 : 0, (day.count / maximum) * 80)
        return <rect key={day.key} x={index * 20 + 4} y={88 - height} width={12} height={height} rx={1} className="fill-chart-bar">
          <title>{`${day.key}: ${day.count}`}</title></rect>
      })}
    </svg>
    <figcaption className="machine mt-2 flex justify-between text-caption-1-regular text-text-tertiary">
      <span>{days[0]?.key}</span><span>{total} total</span><span>{days.at(-1)?.key}</span>
    </figcaption>
  </figure>
}

function SignalBars({ values }: { values: { label: string; count: number }[] }) {
  if (!values.length) return <InlineEmpty title="No findings in the last 7 days" detail="Findings appear here as protections and analytics produce them." />
  const maximum = Math.max(...values.map(value => value.count), 1)
  return <ol className="m-0 grid list-none gap-3 p-4">{values.map(item => <li key={item.label}
    className="grid grid-cols-[minmax(0,1fr)_3.5rem] items-center gap-x-4 gap-y-1 sm:grid-cols-[minmax(9rem,13rem)_minmax(0,1fr)_3.5rem]">
    <span className="col-start-1 row-start-1 text-body-regular text-text-primary">{sentence(item.label)}</span>
    <svg aria-hidden="true" viewBox="0 0 100 8" preserveAspectRatio="none" className="col-span-2 col-start-1 row-start-2 h-2 w-full sm:col-span-1 sm:col-start-2 sm:row-start-1">
      <rect width="100" height="8" rx="1" className="fill-chart-track" />
      <rect width={(item.count / maximum) * 100} height="8" rx="1" className="fill-chart-secondary" />
    </svg>
    <span className="machine col-start-2 row-start-1 text-end text-body-regular text-text-primary sm:col-start-3">{item.count}</span>
  </li>)}</ol>
}
