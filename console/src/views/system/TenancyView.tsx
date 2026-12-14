import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { CircleAlert } from 'lucide-react'
import { operations, type OperatorSession, type TenancySnapshot } from '@/api'
import { DataTable } from '@/components/app/DataTable'
import { ReasonDialog } from '@/components/app/ReasonDialog'
import { StageBadge } from '@/components/app/StatusChip'
import { InlineEmpty, QueryState } from '@/components/app/states'
import { Machine, NoValue, Section, Sub } from '@/components/app/Workspace'
import { Input } from '@/components/base/input/input'
import { Select, SelectItem } from '@/components/base/select/select'

type Scope = { tenantId: string; environmentId: string }

export default function TenancyView({ session }: { session: OperatorSession }) {
  const tenancy = useQuery({ queryKey: ['tenancy', session.tenantId], queryFn: () => operations.tenancy(session) })
  const canWrite = session.scopes.includes('tenancy:write')
  const [game, setGame] = useState({ gameId: '', displayName: '' })
  const [environment, setEnvironment] = useState({ environmentId: '', displayName: '', tier: 'Development' })
  const scope: Scope = { tenantId: session.tenantId, environmentId: session.environmentId }
  const idPattern = /^[A-Za-z0-9._-]+$/
  return <QueryState query={tenancy}>{data => <>
    {!data.tenant && <p role="alert" className="m-0 flex items-start gap-2 rounded-xl border border-status-restriction/40 bg-status-restriction/8 p-4 text-body-regular text-text-primary">
      <CircleAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-status-restriction" />
      This tenant is not in the tenant catalog yet. A platform operator must register it first.</p>}
    <div className="grid gap-4 xl:grid-cols-2">
      <Section label="Registered games" title="Games" count={data.games.length}>
        <DataTable label="Games" rows={data.games} rowKey={row => row.gameId}
          empty={{ title: 'No games registered', detail: 'Register each game that may request protected sessions.' }}
          columns={[
            { header: 'Game', rowHeader: true, cell: row => <><Machine value={row.gameId} /><Sub>{row.displayName}</Sub></> },
            { header: 'Status', cell: row => <StageBadge value={row.enabled ? 'Enabled' : 'Disabled'} /> },
            { header: 'Actions', cell: row => !canWrite ? <NoValue /> : <ReasonDialog trigger={row.enabled ? 'Disable' : 'Enable'}
              restrictive={row.enabled} title={`${row.enabled ? 'Disable' : 'Enable'} ${row.gameId}`}
              confirm={row.enabled ? 'Disable game' : 'Enable game'} success={row.enabled ? 'Game disabled.' : 'Game enabled.'} target={row.gameId}
              description={row.enabled ? 'When registry enforcement is on, new tickets for this game are refused.' : 'The game can request protected sessions again.'}
              onConfirm={reason => operations.upsertGame(row.gameId, { ...scope, displayName: row.displayName, enabled: !row.enabled, expectedVersion: row.version, reason })} /> },
          ]} />
        {canWrite && <div className="grid gap-4 border-t border-separator-border p-4">
          <div className="grid gap-4 sm:grid-cols-2">
            <Input label="Game ID" value={game.gameId} fieldClassName="[&_input]:font-mono" isInvalid={Boolean(game.gameId) && !idPattern.test(game.gameId)}
              errorMessage="Use letters, digits, dot, underscore, or hyphen." onChange={value => setGame({ ...game, gameId: value.trim() })} />
            <Input label="Display name" value={game.displayName} maxLength={128} onChange={value => setGame({ ...game, displayName: value })} />
          </div>
          <div className="flex justify-end"><ReasonDialog trigger="Register game" title="Register game" confirm="Register" success="Game registered."
            disabled={!idPattern.test(game.gameId) || !game.displayName.trim()} target={game.gameId}
            description={`Adds ${game.gameId || 'the game'} to tenant ${session.tenantId}.`}
            onConfirm={async reason => { await operations.upsertGame(game.gameId, { ...scope, displayName: game.displayName.trim(), enabled: true, expectedVersion: 0, reason }); setGame({ gameId: '', displayName: '' }) }} /></div>
        </div>}
      </Section>
      <Section label="Deployment targets" title="Environments" count={data.environments.length}>
        <DataTable label="Environments" rows={data.environments} rowKey={row => row.environmentId}
          empty={{ title: 'No environments registered', detail: 'Register development, staging, and production environments.' }}
          columns={[
            { header: 'Environment', rowHeader: true, cell: row => <><Machine value={row.environmentId} /><Sub>{row.displayName}</Sub></> },
            { header: 'Tier', cell: row => row.tier },
            { header: 'Status', cell: row => <StageBadge value={row.enabled ? 'Enabled' : 'Disabled'} /> },
            { header: 'Actions', cell: row => !canWrite ? <NoValue /> : <ReasonDialog trigger={row.enabled ? 'Disable' : 'Enable'}
              restrictive={row.enabled} title={`${row.enabled ? 'Disable' : 'Enable'} ${row.environmentId}`}
              confirm={row.enabled ? 'Disable environment' : 'Enable environment'} success={row.enabled ? 'Environment disabled.' : 'Environment enabled.'}
              target={row.environmentId} description="Changes apply to every game bound to this environment."
              onConfirm={reason => operations.upsertEnvironment(row.environmentId, { ...scope, displayName: row.displayName, tier: row.tier, enabled: !row.enabled, expectedVersion: row.version, reason })} /> },
          ]} />
        {canWrite && <div className="grid gap-4 border-t border-separator-border p-4">
          <div className="grid gap-4 sm:grid-cols-3">
            <Input label="Environment ID" value={environment.environmentId} fieldClassName="[&_input]:font-mono"
              isInvalid={Boolean(environment.environmentId) && !idPattern.test(environment.environmentId)}
              errorMessage="Use letters, digits, dot, underscore, or hyphen."
              onChange={value => setEnvironment({ ...environment, environmentId: value.trim() })} />
            <Input label="Display name" value={environment.displayName} maxLength={128} onChange={value => setEnvironment({ ...environment, displayName: value })} />
            <Select label="Tier" className="w-full" selectedKey={environment.tier} onSelectionChange={key => setEnvironment({ ...environment, tier: String(key) })}>
              <SelectItem id="Development">Development</SelectItem><SelectItem id="Staging">Staging</SelectItem><SelectItem id="Production">Production</SelectItem>
            </Select>
          </div>
          <div className="flex justify-end"><ReasonDialog trigger="Register environment" title="Register environment" confirm="Register" success="Environment registered."
            disabled={!idPattern.test(environment.environmentId) || !environment.displayName.trim()} target={environment.environmentId}
            description={`Adds ${environment.environmentId || 'the environment'} to tenant ${session.tenantId}.`}
            onConfirm={async reason => { await operations.upsertEnvironment(environment.environmentId, { ...scope, displayName: environment.displayName.trim(), tier: environment.tier, enabled: true, expectedVersion: 0, reason }); setEnvironment({ environmentId: '', displayName: '', tier: 'Development' }) }} /></div>
        </div>}
      </Section>
    </div>
    <Section label="Which game may run where" title="Game and environment bindings">
      <BindingMatrix data={data} canWrite={canWrite} scope={scope} />
    </Section>
  </>}</QueryState>
}

function BindingMatrix({ data, canWrite, scope }: { data: TenancySnapshot; canWrite: boolean; scope: Scope }) {
  if (!data.games.length || !data.environments.length)
    return <InlineEmpty title="Register a game and an environment first" detail="Bindings connect one game to one environment." />
  return <div className="max-w-full overflow-auto" tabIndex={0} role="region" aria-label="Game and environment bindings">
    <table className="bui-table"><thead><tr><th scope="col">Game</th>
      {data.environments.map(environment => <th key={environment.environmentId} scope="col" className="machine">{environment.environmentId}</th>)}</tr></thead>
      <tbody>{data.games.map(game => <tr key={game.gameId}><th scope="row" className="machine">{game.gameId}</th>
        {data.environments.map(environment => {
          const binding = data.bindings.find(value => value.gameId === game.gameId && value.environmentId === environment.environmentId)
          const enabled = binding?.enabled ?? false
          return <td key={environment.environmentId}><span className="flex flex-wrap items-center gap-2">
            <StageBadge value={enabled ? 'Allowed' : 'NotAllowed'} />
            {canWrite && <ReasonDialog trigger={enabled ? 'Stop' : 'Allow'} restrictive={enabled}
              title={`${enabled ? 'Stop' : 'Allow'} ${game.gameId} in ${environment.environmentId}`} confirm={enabled ? 'Stop' : 'Allow'}
              success={enabled ? 'Binding stopped.' : 'Binding allowed.'} target={`${game.gameId} · ${environment.environmentId}`}
              description="With registry enforcement on, ticket issuance requires an enabled binding."
              onConfirm={reason => operations.upsertBinding(game.gameId, environment.environmentId,
                { ...scope, enabled: !enabled, expectedVersion: binding?.version ?? 0, reason })} />}
          </span></td>
        })}</tr>)}</tbody></table>
  </div>
}
