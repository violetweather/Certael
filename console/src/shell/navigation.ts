import {
  Coins, Cpu, FileCheck, Flag, FolderSearch, KeyRound, LayoutDashboard, ScrollText, Server, Settings, UserX,
} from 'lucide-react'

export type ConsoleView = 'overview' | 'investigations' | 'reports' | 'analytics' | 'configurations'
  | 'agent' | 'sessions' | 'audit' | 'privacy' | 'system' | 'settings'

export const navigation: { view: ConsoleView; label: string; icon: typeof LayoutDashboard }[] = [
  { view: 'overview', label: 'Overview', icon: LayoutDashboard },
  { view: 'investigations', label: 'Investigations', icon: FolderSearch },
  { view: 'reports', label: 'Player reports', icon: Flag },
  { view: 'analytics', label: 'Economy and relationships', icon: Coins },
  { view: 'configurations', label: 'Rule packs and profiles', icon: FileCheck },
  { view: 'agent', label: 'Agent policies and builds', icon: Cpu },
  { view: 'sessions', label: 'Sessions', icon: KeyRound },
  { view: 'audit', label: 'Audit log', icon: ScrollText },
  { view: 'privacy', label: 'Privacy requests', icon: UserX },
  { view: 'system', label: 'Versions, tenancy, and notifications', icon: Server },
  { view: 'settings', label: 'Case settings', icon: Settings },
]

export function viewLabel(view: ConsoleView) {
  return navigation.find(item => item.view === view)?.label ?? 'Console'
}
