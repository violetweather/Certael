import { lazy, Suspense, useState } from 'react'
import type { Key } from 'react-aria-components'
import type { OperatorSession } from '@/api'
import { TableSkeleton } from '@/components/app/states'
import { Workspace } from '@/components/app/Workspace'
import { Tab, TabList, TabPanel, Tabs } from '@/components/base/tabs/tabs'

const RuleTrial = lazy(() => import('./RuleTrial'))
const EconomyFindings = lazy(() => import('./EconomyFindings'))
const RelationshipFindings = lazy(() => import('./RelationshipFindings'))
const RelationshipGraphView = lazy(() => import('./RelationshipGraphView'))

export default function AnalyticsView({ session, initialGameId }: { session: OperatorSession; initialGameId: string }) {
  const [tab, setTab] = useState<Key>('economy')
  return <Workspace label="Cross-session analysis" title="Economy and relationships"
    detail="Findings from signed economy and relationship profiles. Shadow-stage findings are recorded for calibration and never open cases.">
    <Tabs selectedKey={tab} onSelectionChange={setTab}>
      <div className="overflow-x-auto"><TabList aria-label="Analysis views">
        <Tab id="economy">Economy findings</Tab>
        <Tab id="relationships">Relationship findings</Tab>
        <Tab id="graph">Relationship graph</Tab>
        <Tab id="trial">Rule comparison</Tab>
      </TabList></div>
      <Suspense fallback={<TableSkeleton label="Loading analysis" />}>
        <TabPanel id="economy" className="grid gap-4"><EconomyFindings session={session} /></TabPanel>
        <TabPanel id="relationships" className="grid gap-4"><RelationshipFindings session={session} /></TabPanel>
        <TabPanel id="graph" className="grid gap-4"><RelationshipGraphView session={session} initialGameId={initialGameId} /></TabPanel>
        <TabPanel id="trial" className="grid gap-4"><RuleTrial key={JSON.stringify([session.tenantId, session.environmentId])} tenant={session.tenantId} environment={session.environmentId} /></TabPanel>
      </Suspense>
    </Tabs>
  </Workspace>
}
