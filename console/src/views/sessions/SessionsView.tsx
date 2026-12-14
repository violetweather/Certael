import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { operations, type OperatorSession, type Query, type SessionRecord } from '@/api'
import { CursorPager } from '@/components/app/CursorPager'
import { DataTable } from '@/components/app/DataTable'
import { ReasonDialog } from '@/components/app/ReasonDialog'
import { StageBadge } from '@/components/app/StatusChip'
import { QueryState } from '@/components/app/states'
import { FilterBar, Machine, NoValue, Section, Workspace } from '@/components/app/Workspace'
import { Checkbox } from '@/components/base/checkbox/checkbox'
import { Input } from '@/components/base/input/input'
import { useCursorPager } from '@/hooks/useCursorPager'
import { formatTime, relativeTime, shortId } from '@/lib/format'

const empty = { playerSubject: '', sessionId: '', matchId: '', gameId: '', buildId: '', activeOnly: true }

export default function SessionsView({ session }: { session: OperatorSession }) {
  const [draft, setDraft] = useState(empty)
  const [filters, setFilters] = useState<Query>(empty)
  const pager = useCursorPager()
  const sessions = useQuery({ queryKey: ['sessions', session.tenantId, session.environmentId, filters, pager.cursor],
    queryFn: () => operations.sessions(session, { ...filters, cursor: pager.cursor }), placeholderData: keepPreviousData })
  const canRevoke = session.scopes.includes('sessions:revoke:operator')
  const field = (key: keyof Omit<typeof empty, 'activeOnly'>, label: string) => <Input label={label} value={draft[key]} placeholder="Any"
    fieldClassName="[&_input]:font-mono" onChange={value => setDraft({ ...draft, [key]: value.trim() })} />
  return <Workspace label="Protected sessions" title="Sessions"
    detail="Look up Core sessions by player, match, game, or build. Revoking ends one protected session; it never bans the player.">
    <FilterBar label="Session filters" onApply={() => { setFilters(draft); pager.reset() }}
      onReset={() => { setDraft(empty); setFilters(empty); pager.reset() }}>
      {field('playerSubject', 'Player')}{field('sessionId', 'Session ID')}{field('matchId', 'Match')}
      {field('gameId', 'Game')}{field('buildId', 'Build')}
      <Checkbox className="min-h-9 pointer-coarse:min-h-11" isSelected={draft.activeOnly}
        onChange={value => setDraft({ ...draft, activeOnly: value })}>Active only</Checkbox>
    </FilterBar>
    <Section label="Results" title="Core sessions" count={sessions.data?.items.length}>
      <QueryState query={sessions}>{data => <DataTable<SessionRecord> label="Core sessions" rows={data.items} rowKey={row => row.sessionId}
        empty={{ title: 'No sessions match', detail: 'Clear "Active only" to include expired and revoked sessions.' }}
        columns={[
          { header: 'Session', rowHeader: true, cell: row => <Machine value={shortId(row.sessionId)} title={row.sessionId} /> },
          { header: 'Player', cell: row => <Machine value={row.playerSubject} /> },
          { header: 'Match', cell: row => <Machine value={row.matchId} /> },
          { header: 'Game · build', cell: row => <span className="whitespace-nowrap">{row.gameId} · <span className="machine">{row.buildId}</span></span> },
          { header: 'Server', cell: row => <Machine value={row.authoritativeServerId} /> },
          { header: 'Profile', cell: row => <Machine value={row.protectionProfileId} /> },
          { header: 'Created', cell: row => <span title={formatTime(row.createdAt)}>{relativeTime(row.createdAt)}</span> },
          { header: 'Status', cell: row => <StageBadge value={row.status} /> },
          { header: 'Actions', cell: row => row.status !== 'Active' || !canRevoke ? <NoValue />
            : <ReasonDialog trigger="Revoke" restrictive title="Revoke session" confirm="Revoke session" success="Session revoked."
              target={`${row.sessionId} · ${row.playerSubject}`}
              description="The game server sees the session as revoked on its next action. The player can start a new session."
              onConfirm={reason => operations.revokeSession(row.sessionId, {
                tenantId: session.tenantId, environmentId: session.environmentId, reason })} /> },
        ]} />}</QueryState>
      <CursorPager label="Session pages" pager={pager} pending={sessions.isFetching}
        hasNext={Boolean(sessions.data?.hasMore)} nextCursor={sessions.data?.nextCursor} />
    </Section>
  </Workspace>
}
