import { useQuery } from '@tanstack/react-query'
import { operations, type AgentBuild, type AgentPolicy, type OperatorSession } from '@/api'
import { DataTable } from '@/components/app/DataTable'
import { ReasonDialog } from '@/components/app/ReasonDialog'
import { StageBadge } from '@/components/app/StatusChip'
import { QueryState } from '@/components/app/states'
import { Machine, NoValue, Section, Sub, Workspace } from '@/components/app/Workspace'
import { formatTime, relativeTime, sentence, shortDigest } from '@/lib/format'
import { PromoteDialog } from '../configurations/PromoteDialog'

export default function AgentView({ session }: { session: OperatorSession }) {
  const can = (scope: string) => session.scopes.includes(scope)
  const policies = useQuery({ queryKey: ['agent-policies', session.tenantId, session.environmentId], queryFn: () => operations.agentPolicies(session) })
  const builds = useQuery({ queryKey: ['agent-builds', session.tenantId, session.environmentId], queryFn: () => operations.agentBuilds(session) })
  const body = (reason: string) => ({ tenantId: session.tenantId, environmentId: session.environmentId, reason })
  const now = Date.now()
  return <Workspace label="Optional platform probe" title="Agent policies and builds"
    detail="Policies decide whether the Agent is disabled, optional, or required. Only registered, unrevoked builds can receive a signed launch grant.">
    <Section label="Signed launch policy" title="Agent policies" count={policies.data?.length}>
      <QueryState query={policies}>{data => <DataTable<AgentPolicy> label="Agent policies" rows={data} rowKey={row => row.policyId}
        empty={{ title: 'No Agent policies', detail: 'Policies are created through the API or seeded from Agent:Policies configuration.' }}
        columns={[
          { header: 'Policy', rowHeader: true, cell: row => <Machine value={row.policyId} /> },
          { header: 'Game', cell: row => row.gameId },
          { header: 'Mode', cell: row => sentence(row.requirementMode) },
          { header: 'Stage', cell: row => <span className="flex items-center gap-1.5"><StageBadge value={row.stage} />
            {row.stage === 'Canary' && <span className="machine text-caption-1-medium text-text-secondary">{row.canaryPercentage}%</span>}</span> },
          { header: 'Timers', cell: row => <span className="machine" title="Heartbeat, report, and disconnect grace">{row.heartbeatSeconds}s / {row.reportSeconds}s / {row.disconnectGraceSeconds}s</span> },
          { header: 'Minimum Agent', cell: row => <Machine value={row.minimumAgentVersion} /> },
          { header: 'Expires', cell: row => new Date(row.expiresAt).getTime() < now
            ? <StageBadge value="Expired" label={`Expired ${formatTime(row.expiresAt)}`} /> : formatTime(row.expiresAt) },
          { header: 'Approvals', numeric: true, cell: row => <span className="machine">{row.approvalCount}</span> },
          { header: 'Actions', cell: row => row.stage === 'Retired' ? <NoValue /> : <div className="flex flex-wrap gap-1.5">
            {can('agent-policies:approve') && <ReasonDialog trigger="Approve" title={`Approve ${row.policyId}`} confirm="Record approval"
              success="Approval recorded." target={row.digest} description={`You approve policy digest ${shortDigest(row.digest)}.`}
              onConfirm={reason => operations.agentPolicyAction(row.policyId, 'approve', body(reason))} />}
            {can('agent-policies:promote') && <PromoteDialog name={row.policyId}
              onConfirm={(stage, canary, reason) => operations.agentPolicyAction(row.policyId, 'promote', { ...body(reason), stage, canaryPercentage: canary })} />}
            {can('agent-policies:retire') && <ReasonDialog trigger="Retire" restrictive title={`Retire ${row.policyId}`} confirm="Retire policy"
              success="Policy retired." target={row.policyId}
              description="New launches stop using this policy. Admitted sessions continue until expiry or revocation."
              onConfirm={reason => operations.agentPolicyAction(row.policyId, 'retire', body(reason))} />}
          </div> },
        ]} />}</QueryState>
    </Section>
    <Section label="Approved build registry" title="Agent builds" count={builds.data?.length}>
      <QueryState query={builds}>{data => <DataTable<AgentBuild> label="Agent builds" rows={data} rowKey={row => `${row.gameId}|${row.buildId}`}
        empty={{ title: 'No registered builds', detail: 'Register builds with certaelctl agent-build or Agent:ApprovedBuilds.' }}
        columns={[
          { header: 'Build', rowHeader: true, cell: row => <Machine value={row.buildId} /> },
          { header: 'Game', cell: row => row.gameId },
          { header: 'Manifest', cell: row => <StageBadge value={row.hasSignedManifest ? 'Signed' : 'Missing'} /> },
          { header: 'Registered', cell: row => <span title={formatTime(row.registeredAt)}>{relativeTime(row.registeredAt)}<Sub>{row.registeredBy}</Sub></span> },
          { header: 'Status', cell: row => row.revokedAt
            ? <StageBadge value="Revoked" label={`Revoked ${relativeTime(row.revokedAt)}`} /> : <StageBadge value="Approved" /> },
          { header: 'Actions', cell: row => row.revokedAt || !can('agent-builds:revoke') ? <NoValue />
            : <ReasonDialog trigger="Revoke" restrictive title={`Revoke build ${row.buildId}`} confirm="Revoke build"
              success="Build revoked." target={`${row.gameId} · ${row.buildId}`}
              description="New protected launches for this build fail closed immediately."
              onConfirm={reason => operations.revokeAgentBuild({ ...body(reason), gameId: row.gameId, buildId: row.buildId })} /> },
        ]} />}</QueryState>
    </Section>
  </Workspace>
}
