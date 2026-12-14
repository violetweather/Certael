import { useQuery } from '@tanstack/react-query'
import { RefreshCw } from 'lucide-react'
import { operations, type NotificationDelivery, type OperatorSession } from '@/api'
import { DataTable } from '@/components/app/DataTable'
import { StageBadge } from '@/components/app/StatusChip'
import { QueryState } from '@/components/app/states'
import { Machine, NoValue, Section } from '@/components/app/Workspace'
import { Button } from '@/components/base/buttons/button'
import { formatTime, relativeFromNow, relativeTime, sentence } from '@/lib/format'

export default function NotificationsView({ session }: { session: OperatorSession }) {
  // Deliveries retry on their own schedule; poll once a minute while this tab is open and visible.
  const deliveries = useQuery({ queryKey: ['notifications', session.tenantId], queryFn: () => operations.notifications(session),
    refetchInterval: 60_000 })
  return <Section label="Outbound webhooks and email" title="Recent deliveries" count={deliveries.data?.length}
    actions={<Button variant="ghost" size="small" leadingIcon={RefreshCw} disabled={deliveries.isFetching}
      onClick={() => void deliveries.refetch()}>Refresh</Button>}>
    <p className="m-0 border-b border-separator-border px-4 py-3 text-body-regular text-text-secondary">
      Endpoints are configured on the event worker (<span className="machine">Notifications:Endpoints</span>), so webhook URLs and signing secrets never pass through the console.</p>
    <QueryState query={deliveries}>{data => <DataTable<NotificationDelivery> label="Recent deliveries" rows={data} pageSize={25} rowKey={row => row.deliveryId}
      empty={{ title: 'No deliveries yet', detail: 'Deliveries appear after a configured case event occurs.' }}
      columns={[
        { header: 'Created', cell: row => <span title={formatTime(row.createdAt)}>{relativeTime(row.createdAt)}</span> },
        { header: 'Endpoint', cell: row => <Machine value={row.endpointName} /> },
        { header: 'Event', cell: row => sentence(row.eventType) },
        { header: 'State', cell: row => <StageBadge value={row.state} /> },
        { header: 'Attempts', numeric: true, cell: row => <span className="machine">{row.attempts}</span> },
        { header: 'Last result', cell: row => row.lastError ?? (row.lastStatus ? `HTTP ${row.lastStatus}` : <NoValue />) },
        { header: 'Next attempt', cell: row => row.state === 'Pending' ? relativeFromNow(row.nextAttemptAt) : <NoValue /> },
      ]} />}</QueryState>
  </Section>
}
