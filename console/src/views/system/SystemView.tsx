import { lazy, Suspense, useState } from 'react'
import type { Key } from 'react-aria-components'
import type { OperatorSession } from '@/api'
import { TableSkeleton } from '@/components/app/states'
import { Workspace } from '@/components/app/Workspace'
import { Tab, TabList, TabPanel, Tabs } from '@/components/base/tabs/tabs'

const VersionsView = lazy(() => import('./VersionsView'))
const TenancyView = lazy(() => import('./TenancyView'))
const NotificationsView = lazy(() => import('./NotificationsView'))

export default function SystemView({ session }: { session: OperatorSession }) {
  const [tab, setTab] = useState<Key>('versions')
  return <Workspace label="Platform" title="Versions, tenancy, and notifications"
    detail="Signed version support, the registry of games and environments, and outbound case notifications.">
    <Tabs selectedKey={tab} onSelectionChange={setTab}>
      <div className="overflow-x-auto"><TabList aria-label="Platform views">
        <Tab id="versions">Versions</Tab>
        <Tab id="tenancy">Games and environments</Tab>
        <Tab id="notifications">Notifications</Tab>
      </TabList></div>
      <Suspense fallback={<TableSkeleton label="Loading section" />}>
        <TabPanel id="versions" className="grid gap-4"><VersionsView session={session} /></TabPanel>
        <TabPanel id="tenancy" className="grid gap-4"><TenancyView session={session} /></TabPanel>
        <TabPanel id="notifications" className="grid gap-4"><NotificationsView session={session} /></TabPanel>
      </Suspense>
    </Tabs>
  </Workspace>
}
