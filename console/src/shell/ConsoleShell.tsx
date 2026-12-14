import { lazy, Suspense, useCallback, useState } from 'react'
import { QueryClientProvider } from '@tanstack/react-query'
import type { OperatorSession } from '@/api'
import { ViewSkeleton } from '@/components/app/states'
import { Toaster } from '@/components/base/toast/toast'
import { NavRail, PhoneBar } from './NavRail'
import { ShortcutFooter, useGlobalShortcuts } from './ShortcutFooter'
import type { ConsoleView } from './navigation'
import { createQueryClient } from './queryClient'
import { useCaseQueue } from './useCaseQueue'

const queryClient = createQueryClient()

// Each destination is its own chunk, fetched the first time it is opened.
const InvestigationsView = lazy(() => import('@/views/investigations/InvestigationsView'))
const OverviewView = lazy(() => import('@/views/overview/OverviewView'))
const ReportsView = lazy(() => import('@/views/reports/ReportsView'))
const AnalyticsView = lazy(() => import('@/views/analytics/AnalyticsView'))
const ConfigurationsView = lazy(() => import('@/views/configurations/ConfigurationsView'))
const AgentView = lazy(() => import('@/views/agent/AgentView'))
const SessionsView = lazy(() => import('@/views/sessions/SessionsView'))
const AuditLogView = lazy(() => import('@/views/audit/AuditLogView'))
const PrivacyView = lazy(() => import('@/views/privacy/PrivacyView'))
const SystemView = lazy(() => import('@/views/system/SystemView'))
const SettingsView = lazy(() => import('@/views/settings/SettingsView'))

export default function ConsoleShell({ session }: { session: OperatorSession }) {
  return <QueryClientProvider client={queryClient}>
    <Console session={session} />
    <Toaster position="bottom-end" />
  </QueryClientProvider>
}

function Console({ session }: { session: OperatorSession }) {
  const [view, setView] = useState<ConsoleView>(() =>
    new URLSearchParams(window.location.search).get('case') ? 'investigations' : 'overview')
  const [mobileDetail, setMobileDetail] = useState(false)
  const queue = useCaseQueue(session, view === 'investigations' || view === 'analytics' || view === 'settings')
  const shortcuts = useGlobalShortcuts()

  const navigate = useCallback((next: ConsoleView) => { setView(next); setMobileDetail(false) }, [])
  const openCases = useCallback(() => navigate('investigations'), [navigate])

  return <div className="min-h-dvh sm:grid sm:h-dvh sm:grid-cols-[3.5rem_minmax(0,1fr)] sm:grid-rows-[minmax(0,1fr)_auto] sm:overflow-hidden">
    <SkipLinks investigations={view === 'investigations'} />
    <NavRail session={session} view={view} onNavigate={navigate} />
    <PhoneBar session={session} view={view} onNavigate={navigate} />
    <div className="flex min-h-0 min-w-0 flex-col sm:col-start-2 sm:row-start-1 [&>*]:min-h-0 [&>*]:flex-1">
      <Suspense fallback={<ViewSkeleton label="Loading view" />}>
        {view === 'overview' ? <OverviewView session={session} onOpenCases={openCases} />
          : view === 'investigations' ? <InvestigationsView session={session} queue={queue}
            mobileDetail={mobileDetail} onMobileDetail={setMobileDetail} />
          : view === 'reports' ? <ReportsView session={session} />
          : view === 'analytics' ? <AnalyticsView session={session} initialGameId={queue.activeGameId} />
          : view === 'configurations' ? <ConfigurationsView session={session} />
          : view === 'agent' ? <AgentView session={session} />
          : view === 'sessions' ? <SessionsView session={session} />
          : view === 'audit' ? <AuditLogView session={session} />
          : view === 'privacy' ? <PrivacyView session={session} />
          : view === 'system' ? <SystemView session={session} />
          : <SettingsView session={session} initialGameId={queue.activeGameId} />}
      </Suspense>
    </div>
    <ShortcutFooter {...shortcuts} />
  </div>
}

function SkipLinks({ investigations }: { investigations: boolean }) {
  const link = 'fixed start-2 top-2 z-200 -translate-y-[200%] rounded-md bg-button-primary px-4 py-2 text-body-medium text-accent-ink focus:translate-y-0'
  return <>
    {investigations && <a className={link} href="#investigation-queue">Skip to investigation queue</a>}
    <a className={link} href="#main-content">Skip to main content</a>
  </>
}
