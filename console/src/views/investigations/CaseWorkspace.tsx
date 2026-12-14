import { lazy, Suspense, useState } from 'react'
import type { Key } from 'react-aria-components'
import type { CaseDetail, OperatorSession } from '@/api'
import { StateBadge } from '@/components/app/StatusChip'
import { TableSkeleton } from '@/components/app/states'
import { Breadcrumb, BreadcrumbItem } from '@/components/base/breadcrumb/breadcrumb'
import { Tab, TabList, TabPanel, Tabs } from '@/components/base/tabs/tabs'
import { breakpoints, useMediaQuery } from '@/hooks/useMediaQuery'
import { shortId } from '@/lib/format'
import { ActivityList } from './ActivityList'
import { BoundedActionPanel } from './BoundedActionPanel'
import { AssignmentAction, WorkflowAction } from './CaseActions'
import { Dossier } from './Dossier'
import { EvidenceTable } from './EvidenceTable'
import { NotesView } from './NotesView'

// Secondary case sections load on first open.
const TimelineView = lazy(() => import('./TimelineView'))
const MetadataEditor = lazy(() => import('./MetadataEditor'))
const RelationshipsView = lazy(() => import('./RelationshipsView'))
const CaseAuditView = lazy(() => import('./CaseAuditView'))

export function CaseWorkspace({ detail, session, onRuleFilter, onBack }: {
  detail: CaseDetail; session: OperatorSession; onRuleFilter: (ruleId: string) => void; onBack: () => void
}) {
  const [tab, setTab] = useState<Key>('dossier')
  const wide = useMediaQuery(breakpoints.wide)
  const value = detail.case
  return <div className="min-h-full">
    <header className="grid gap-3 border-b border-separator-border bg-background-chrome px-4 py-3 sm:px-6 xl:grid-cols-[minmax(0,1fr)_auto] xl:items-end">
      <div className="grid min-w-0 gap-1">
        <Breadcrumb aria-label="Case location">
          <BreadcrumbItem onClick={onBack}>Case queue</BreadcrumbItem>
          <BreadcrumbItem current><span className="machine">CASE-{shortId(value.caseId)}</span></BreadcrumbItem>
        </Breadcrumb>
        <h1 className="m-0 text-title-2-medium text-text-primary [overflow-wrap:anywhere]">{value.title}</h1>
      </div>
      <div className="flex flex-wrap items-center gap-x-6 gap-y-3">
        <dl className="m-0 flex flex-wrap gap-x-6 gap-y-2">
          <div className="grid gap-1"><dt className="eyebrow">Status</dt><dd className="m-0"><StateBadge state={value.state} /></dd></div>
          <div className="grid gap-1"><dt className="eyebrow">Assignee</dt><dd className="m-0 text-body-medium">{value.assignedTo ?? 'Unassigned'}</dd></div>
          <div className="grid gap-1"><dt className="eyebrow">Disposition</dt><dd className="m-0 text-body-medium">{value.resolvedAt ? 'Recorded in audit' : 'Not set'}</dd></div>
        </dl>
        <div className="flex flex-wrap gap-2">
          <AssignmentAction detail={detail} session={session} />
          <WorkflowAction detail={detail} session={session} />
        </div>
      </div>
    </header>
    <Tabs selectedKey={tab} onSelectionChange={setTab} className="gap-0">
      <div className="overflow-x-auto border-b border-separator-border bg-background-chrome px-2 sm:px-4">
        <TabList aria-label="Case sections" className="border-b-0">
          <Tab id="dossier">Dossier</Tab>
          <Tab id="evidence" count={detail.evidence.length}>Evidence</Tab>
          <Tab id="timeline">Timeline</Tab>
          <Tab id="notes" count={detail.notes.length}>Notes</Tab>
          <Tab id="metadata" count={value.metadata?.length ?? 0}>Metadata</Tab>
          <Tab id="relationships">Relationships</Tab>
          <Tab id="audit">Audit</Tab>
        </TabList>
      </div>
      <div className="grid xl:grid-cols-[minmax(0,1fr)_21rem]">
        <div className="min-w-0 p-3 sm:p-4">
          <TabPanel id="dossier"><Dossier detail={detail} session={session} onRuleFilter={onRuleFilter} showBoundedAction={!wide} /></TabPanel>
          <TabPanel id="evidence"><EvidenceTable evidence={detail.evidence} onRuleFilter={onRuleFilter} full /></TabPanel>
          <Suspense fallback={<TableSkeleton label="Loading section" />}>
            <TabPanel id="timeline"><TimelineView detail={detail} /></TabPanel>
            <TabPanel id="notes"><NotesView detail={detail} session={session} /></TabPanel>
            <TabPanel id="metadata"><MetadataEditor detail={detail} session={session} /></TabPanel>
            <TabPanel id="relationships"><RelationshipsView evidence={detail.evidence} /></TabPanel>
            <TabPanel id="audit"><CaseAuditView activity={detail.activity} /></TabPanel>
          </Suspense>
        </div>
        {wide && <aside aria-label="Case activity and bounded actions" className="border-s border-separator-border bg-background-primary-default">
          <ActivityList activity={detail.activity} />
          <BoundedActionPanel detail={detail} session={session} />
        </aside>}
      </div>
    </Tabs>
  </div>
}
