import { lazy, Suspense, useState } from 'react'
import { Focusable } from 'react-aria-components'
import { Check, Menu, Monitor, Moon, Sun } from 'lucide-react'
import type { OperatorSession } from '@/api'
import { CertaelMark } from '@/components/app/CertaelMark'
import { Avatar } from '@/components/base/avatar/avatar'
import { IconButton } from '@/components/base/buttons/icon-button'
import { Dropdown, DropdownDivider, DropdownGroup, DropdownItem, DropdownPopover, DropdownTrigger } from '@/components/base/dropdown/dropdown'
import { Tooltip, TooltipTrigger } from '@/components/base/tooltip/tooltip'
import { useTheme } from '@/hooks/useTheme'
import { initials } from '@/lib/format'
import { toggledPreference, type ThemePreference } from '@/lib/theme'
import { cx } from '@/utils/cx'
import { navigation, viewLabel, type ConsoleView } from './navigation'

const NavigationDrawer = lazy(() => import('./NavigationDrawer'))

const railButton = 'size-11 rounded-lg border-transparent bg-transparent text-foreground-icon-secondary hover:border-separator-border hover:bg-background-primary-hover hover:text-text-primary pointer-coarse:size-11'
const railCurrent = 'border-separator-border bg-background-selected text-accent-600 hover:bg-background-selected hover:text-accent-600 before:absolute before:-start-1.5 before:h-6 before:w-0.5 before:rounded-full before:bg-accent-600'

/** Vertical icon rail from 640px up. Labels show as tooltips and accessible names. */
export function NavRail({ session, view, onNavigate }: {
  session: OperatorSession; view: ConsoleView; onNavigate: (view: ConsoleView) => void
}) {
  return <nav aria-label="Primary navigation"
    className="hidden flex-col items-center gap-1 overflow-y-auto border-e border-separator-border bg-background-chrome py-3 [scrollbar-width:none] sm:row-span-2 sm:flex">
    <CertaelMark className="mb-4 size-10 shrink-0 text-text-primary" />
    {navigation.map(item => <TooltipTrigger key={item.view} delay={300}>
      <Focusable>
        <IconButton icon={item.icon} aria-label={item.label} aria-current={view === item.view ? 'page' : undefined}
          className={cx(railButton, view === item.view && railCurrent)} onClick={() => onNavigate(item.view)} />
      </Focusable>
      <Tooltip placement="right" size="md">{item.label}</Tooltip>
    </TooltipTrigger>)}
    <span className="flex-1" />
    <ThemeToggle className={railButton} />
    <OperatorMenu session={session} />
  </nav>
}

function ThemeToggle({ className }: { className?: string }) {
  const { resolved, setPreference } = useTheme()
  const label = resolved === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'
  return <TooltipTrigger delay={300}>
    <Focusable>
      <IconButton icon={resolved === 'dark' ? Sun : Moon} aria-label={label} className={className}
        onClick={() => setPreference(toggledPreference(resolved))} />
    </Focusable>
    <Tooltip placement="right" size="md">{label}</Tooltip>
  </TooltipTrigger>
}

const themeOptions: { value: ThemePreference; label: string; icon: typeof Sun }[] = [
  { value: 'system', label: 'Match system', icon: Monitor },
  { value: 'dark', label: 'Dark', icon: Moon },
  { value: 'light', label: 'Light', icon: Sun },
]

export function ThemeChoices({ onChoose }: { onChoose?: () => void }) {
  const { preference, setPreference } = useTheme()
  return <DropdownGroup label="Theme">
    {themeOptions.map(option => <DropdownItem key={option.value} selected={preference === option.value}
      onSelect={() => { setPreference(option.value); onChoose?.() }}>
      <option.icon aria-hidden="true" className="size-4 text-foreground-icon-secondary" />
      <span className="flex-1 text-body-medium">{option.label}</span>
      {preference === option.value && <Check aria-hidden="true" className="size-4 text-accent-600" />}
    </DropdownItem>)}
  </DropdownGroup>
}

function OperatorMenu({ session }: { session: OperatorSession }) {
  const name = session.name ?? session.subject
  const [open, setOpen] = useState(false)
  return <Dropdown isOpen={open} onOpenChange={setOpen}>
    <DropdownTrigger aria-label={`${initials(name)} operator menu, signed in as ${name}`}
      className="mt-2 grid size-11 place-items-center rounded-full">
      <Avatar size="md" color="accent" initials={initials(name)} className="text-caption-1-semibold" />
    </DropdownTrigger>
    <DropdownPopover aria-label="Operator menu" placement="right bottom">
      <div className="grid gap-0.5 px-2 pt-1">
        <span className="text-caption-1-medium text-text-tertiary">Signed in as</span>
        <span className="text-body-medium text-text-primary">{name}</span>
        <span className="machine truncate text-caption-1-regular text-text-secondary" title={session.subject}>{session.subject}</span>
        <span className="text-caption-1-regular text-text-secondary">{session.tenantId} · {session.environmentId}</span>
      </div>
      <DropdownDivider />
      <ThemeChoices onChoose={() => setOpen(false)} />
    </DropdownPopover>
  </Dropdown>
}

/** Top bar under 640px: product mark, current destination, theme, and a menu drawer. */
export function PhoneBar({ session, view, onNavigate }: {
  session: OperatorSession; view: ConsoleView; onNavigate: (view: ConsoleView) => void
}) {
  const [open, setOpen] = useState(false)
  return <header className="sticky top-0 z-30 flex h-14 items-center gap-2 border-b border-separator-border bg-background-chrome px-2 sm:hidden">
    <CertaelMark className="size-9 shrink-0 text-text-primary" />
    <span className="min-w-0 flex-1 truncate text-body-medium text-text-primary">{viewLabel(view)}</span>
    <ThemeToggle className={railButton} />
    <IconButton icon={Menu} aria-label="Open navigation" aria-expanded={open} className={railButton} onClick={() => setOpen(true)} />
    {open && <Suspense fallback={null}><NavigationDrawer session={session} view={view} onNavigate={onNavigate} isOpen={open} onOpenChange={setOpen} /></Suspense>}
  </header>
}
