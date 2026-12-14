import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { operations, type OperatorSession, type SignedConfiguration } from '@/api'
import { DataTable } from '@/components/app/DataTable'
import { ReasonDialog } from '@/components/app/ReasonDialog'
import { StageBadge } from '@/components/app/StatusChip'
import { PermissionMessage, QueryState } from '@/components/app/states'
import { Machine, NoValue, Section, Sub, Workspace } from '@/components/app/Workspace'
import { Chip } from '@/components/base/badges/chip'
import { Select, SelectItem } from '@/components/base/select/select'
import { formatTime, relativeTime, sentence, shortDigest } from '@/lib/format'
import { PromoteDialog } from './PromoteDialog'

export default function ConfigurationsView({ session }: { session: OperatorSession }) {
  const [kind, setKind] = useState('')
  const can = (scope: string) => session.scopes.includes(scope)
  const configurations = useQuery({ queryKey: ['configurations', session.tenantId, session.environmentId, kind],
    queryFn: () => operations.configurations(session, kind || undefined) })
  const rollbackTargets = useMemo(() => {
    const seen = new Map<string, { kind: string; gameId: string }>()
    for (const item of configurations.data ?? []) if (item.active) seen.set(`${item.kind}|${item.gameId}`, { kind: item.kind, gameId: item.gameId })
    return [...seen.values()]
  }, [configurations.data])
  const body = (reason: string) => ({ tenantId: session.tenantId, environmentId: session.environmentId, reason })
  return <Workspace label="Signed configuration lifecycle" title="Rule packs and profiles"
    detail="Signed artifacts move from draft to shadow, canary, and enforced. Enforced promotion needs two distinct approvers over the exact digest."
    actions={<Select label="Kind" className="min-w-48" selectedKey={kind || 'all'} onSelectionChange={key => setKind(key === 'all' ? '' : String(key))}>
      <SelectItem id="all">All kinds</SelectItem><SelectItem id="RulePack">Rule packs</SelectItem>
      <SelectItem id="ProtectionProfile">Protection profiles</SelectItem>
    </Select>}>
    {!can('configurations:approve') && !can('configurations:promote') && <div className="rounded-xl border border-separator-border bg-background-primary-default">
      <PermissionMessage scope="configurations:approve" /></div>}
    <Section label="Artifacts" title="Signed configurations" count={configurations.data?.length}>
      <QueryState query={configurations}>{data => <DataTable<SignedConfiguration> label="Signed configurations" rows={data}
        rowKey={row => `${row.kind}|${row.artifactId}|${row.version}`}
        empty={{ title: 'No signed configurations', detail: 'Upload a signed rule pack or protection profile draft with certaelctl or the API.' }}
        columns={[
          { header: 'Artifact', rowHeader: true, cell: row => <><Machine value={row.artifactId} /><Sub>{sentence(row.kind)}</Sub></> },
          { header: 'Version', cell: row => <Machine value={row.version} /> },
          { header: 'Game', cell: row => row.gameId },
          { header: 'Stage', cell: row => <span className="flex flex-wrap items-center gap-1.5"><StageBadge value={row.stage} />
            {row.stage === 'Canary' && <span className="machine text-caption-1-medium text-text-secondary">{row.canaryPercentage}%</span>}
            {row.active && <Chip variant="caption" color="accent">Active</Chip>}</span> },
          { header: 'Approvals', numeric: true, cell: row => <span className="machine">{row.approvalCount}</span> },
          { header: 'Digest', cell: row => <Machine value={shortDigest(row.digest)} title={row.digest} /> },
          { header: 'Updated', cell: row => <span title={formatTime(row.updatedAt)}>{relativeTime(row.updatedAt)}<Sub>{row.updatedBy}</Sub></span> },
          { header: 'Actions', cell: row => row.stage === 'Retired' ? <NoValue /> : <div className="flex flex-wrap gap-1.5">
            {can('configurations:approve') && <ReasonDialog trigger="Approve" title={`Approve ${row.artifactId}@${row.version}`}
              confirm="Record approval" success="Approval recorded." target={row.digest}
              description={`You approve digest ${shortDigest(row.digest)}. Your subject is recorded and cannot approve twice.`}
              onConfirm={reason => operations.configurationAction(row.kind, row.artifactId, row.version, 'approve', body(reason))} />}
            {can('configurations:promote') && <PromoteDialog name={`${row.artifactId}@${row.version}`}
              onConfirm={(stage, canary, reason) => operations.configurationAction(row.kind, row.artifactId, row.version, 'promote',
                { ...body(reason), stage, canaryPercentage: canary })} />}
            {can('configurations:retire') && <ReasonDialog trigger="Retire" restrictive title={`Retire ${row.artifactId}@${row.version}`}
              confirm="Retire artifact" success="Artifact retired." target={`${row.artifactId}@${row.version}`}
              description="A retired artifact can never be promoted again."
              onConfirm={reason => operations.configurationAction(row.kind, row.artifactId, row.version, 'retire', body(reason))} />}
          </div> },
        ]} />}</QueryState>
    </Section>
    {can('configurations:rollback') && rollbackTargets.length > 0 && <Section label="Emergency" title="Roll back to the previous active artifact">
      <div className="flex flex-wrap gap-2 p-4">{rollbackTargets.map(target =>
        <ReasonDialog key={`${target.kind}|${target.gameId}`} trigger={`Roll back ${sentence(target.kind).toLowerCase()} · ${target.gameId}`}
          restrictive title={`Roll back ${sentence(target.kind).toLowerCase()} for ${target.gameId}`} confirm="Roll back"
          success="Rollback recorded." target={`${target.kind} · ${target.gameId} · ${session.environmentId}`}
          description="The previously active artifact becomes active again for this game and environment."
          onConfirm={reason => operations.configurationRollback(target.kind, { ...body(reason), gameId: target.gameId })} />)}</div>
    </Section>}
  </Workspace>
}
