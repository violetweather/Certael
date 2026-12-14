import { lazy, Suspense, useCallback, useEffect, useState } from 'react'
import { api, ApiError, type OperatorSession } from './api'
import { CertaelMark } from './components/app/CertaelMark'
import { PageStatus } from './components/app/PageStatus'

// The entry chunk only checks the session. The console shell (navigation,
// React Aria, TanStack Query) starts downloading right away, in parallel with
// the session request, and renders once both are ready.
const loadShell = () => import('./shell/ConsoleShell')
const shellModule = loadShell()
const ConsoleShell = lazy(() => shellModule.catch(loadShell))

type SessionState =
  | { status: 'pending' }
  | { status: 'ready'; session: OperatorSession }
  | { status: 'error'; error: Error }

function useSession() {
  const [state, setState] = useState<SessionState>({ status: 'pending' })
  const load = useCallback(() => {
    let active = true
    setState({ status: 'pending' })
    api.session().then(
      session => { if (active) setState({ status: 'ready', session }) },
      (error: unknown) => { if (active) setState({ status: 'error', error: error instanceof Error ? error : new Error(String(error)) }) })
    return () => { active = false }
  }, [])
  useEffect(load, [load])
  return { state, retry: load }
}

const loading = <PageStatus kind="loading" title="Opening the console" />

export function App() {
  const { state, retry } = useSession()
  if (state.status === 'pending') return loading
  if (state.status === 'error') {
    if (state.error instanceof ApiError && state.error.status === 401) return <SignIn />
    return <PageStatus kind="error" title="The console session could not be loaded"
      detail={state.error.message} action="Try again" onAction={() => { retry() }} />
  }
  const { session } = state
  if (!session.tenantId || !session.environmentId) return <PageStatus kind="error"
    title="Your operator identity is missing its workspace binding"
    detail="Ask an administrator to add tenant_id and environment_id claims to your console access." />
  return <Suspense fallback={loading}><ConsoleShell session={session} /></Suspense>
}

function SignIn() {
  return <main className="mx-auto grid min-h-dvh w-[min(36rem,calc(100%-3rem))] content-center justify-items-start gap-4">
    <CertaelMark label={null} className="size-12 text-text-primary" />
    <p className="m-0 text-caption-1-medium uppercase tracking-[0.06em] text-text-tertiary">Certael operator console</p>
    <h1 className="m-0 text-title-1-regular">Evidence before conclusion.</h1>
    <p className="m-0 max-w-[52ch] text-headline-regular text-text-secondary">
      Sign in with your authorized game-security identity to investigate evidence and operate bounded cases.
    </p>
    <a href="/bff/login?returnUrl=%2F"
      className="mt-2 inline-flex h-11 items-center rounded-md bg-button-primary px-4 text-body-medium text-accent-ink no-underline">
      Sign in to the console
    </a>
  </main>
}
