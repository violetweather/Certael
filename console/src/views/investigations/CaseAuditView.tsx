import type { CaseActivity } from '@/api'
import { Section } from '@/components/app/Workspace'
import { ActivityList } from './ActivityList'

export default function CaseAuditView({ activity }: { activity: CaseActivity[] }) {
  return <Section label="Immutable audit history" title="Case activity" count={activity.length}>
    <ActivityList activity={activity} expanded />
  </Section>
}
