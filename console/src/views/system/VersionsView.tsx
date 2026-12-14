import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { operations, type OperatorSession } from '@/api'
import { StageBadge } from '@/components/app/StatusChip'
import { FormError, PermissionMessage, QueryState, TableSkeleton } from '@/components/app/states'
import { Section } from '@/components/app/Workspace'
import { Button } from '@/components/base/buttons/button'
import { Input } from '@/components/base/input/input'
import { NumberField } from '@/components/base/number-field/number-field'
import { Select, SelectItem } from '@/components/base/select/select'
import { formatTime } from '@/lib/format'

const products = ['Core', 'Agent', 'GodotAdapter', 'UnityAdapter', 'UnrealAdapter', 'NativeServerSdk']

export default function VersionsView({ session }: { session: OperatorSession }) {
  const status = useQuery({ queryKey: ['compatibility'], queryFn: operations.compatibility })
  const [check, setCheck] = useState({ product: 'Agent', version: '', protocolVersion: 1 })
  const checker = useMutation({ mutationFn: () => operations.checkCompatibility({
    tenantId: session.tenantId, environmentId: session.environmentId, ...check }) })
  return <div className="grid gap-4 xl:grid-cols-2">
    <Section label="This deployment" title="Core version status">
      <QueryState query={status} skeleton={<TableSkeleton rows={4} />}>{data => <dl className="m-0 grid gap-x-6 gap-y-4 p-4 sm:grid-cols-2">
        {([
          ['Version', <span className="machine">{data.version}</span>],
          ['Protocol', <span className="machine">{data.protocolVersion}</span>],
          ['State', <StageBadge value={data.state} />],
          ['Reason', data.reason],
          ['Manifest revision', <span className="machine">{data.manifestRevision}</span>],
          ['Manifest expires', data.manifestExpiresAt ? formatTime(data.manifestExpiresAt) : 'Not set'],
          ['New protected sessions', <StageBadge value={data.allowsNewProtectedSession ? 'Allowed' : 'Blocked'} />],
          ['Recommended', data.recommendedVersion ? <span className="machine">{data.recommendedVersion}</span> : 'None'],
        ] as const).map(([label, value]) => <div key={label} className="grid gap-1">
          <dt className="eyebrow">{label}</dt><dd className="m-0 text-body-regular text-text-primary">{value}</dd></div>)}
      </dl>}</QueryState>
    </Section>
    <Section label="Support check" title="Check a component version">
      {session.scopes.includes('compatibility:read') ? <form className="grid gap-4 p-4" onSubmit={event => { event.preventDefault(); if (check.version) checker.mutate() }}>
        <div className="grid gap-4 sm:grid-cols-3">
          <Select label="Product" className="w-full" selectedKey={check.product} onSelectionChange={key => setCheck({ ...check, product: String(key) })}>
            {products.map(value => <SelectItem key={value} id={value}>{value}</SelectItem>)}
          </Select>
          <Input label="Version" isRequired value={check.version} placeholder="0.4.0" fieldClassName="[&_input]:font-mono"
            onChange={value => setCheck({ ...check, version: value.trim() })} />
          <NumberField label="Protocol" minValue={1} value={check.protocolVersion}
            onChange={value => setCheck({ ...check, protocolVersion: Number.isFinite(value) && value >= 1 ? value : 1 })} />
        </div>
        {checker.isError && <FormError error={checker.error} />}
        <div role="status" aria-live="polite">{checker.data && <p className="m-0 flex flex-wrap items-center gap-2 text-body-regular">
          <StageBadge value={checker.data.state} /> {checker.data.reason}
          {checker.data.recommendedVersion && <> · recommended <span className="machine">{checker.data.recommendedVersion}</span></>}</p>}</div>
        <div className="flex justify-end"><Button type="submit" disabled={!check.version || checker.isPending}>{checker.isPending ? 'Checking…' : 'Check'}</Button></div>
      </form> : <PermissionMessage scope="compatibility:read" />}
    </Section>
  </div>
}
