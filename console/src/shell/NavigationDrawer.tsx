import type { OperatorSession } from '@/api'
import { Drawer, DrawerBody, DrawerHeader } from '@/components/base/drawer/drawer'
import { cx } from '@/utils/cx'
import { ThemeChoices } from './NavRail'
import { navigation, type ConsoleView } from './navigation'

/** Labeled navigation for phones, in a drawer from the start edge. Loaded on first open. */
export default function NavigationDrawer({ session, view, onNavigate, isOpen, onOpenChange }: {
  session: OperatorSession; view: ConsoleView; onNavigate: (view: ConsoleView) => void
  isOpen: boolean; onOpenChange: (open: boolean) => void
}) {
  const name = session.name ?? session.subject
  return <Drawer isOpen={isOpen} onOpenChange={onOpenChange} placement="start" size="sm">
    {({ close }) => <>
      <DrawerHeader title="Navigation" description={`Signed in as ${name}`} />
      <DrawerBody className="grid content-start gap-4">
        <nav aria-label="Primary navigation">
          <ul className="m-0 grid list-none gap-1 p-0">{navigation.map(item => <li key={item.view}>
            <button type="button" aria-current={view === item.view ? 'page' : undefined}
              onClick={() => { onNavigate(item.view); close() }}
              className={cx('flex min-h-11 w-full items-center gap-3 rounded-lg px-3 text-start text-body-medium text-text-primary hover:bg-background-primary-hover',
                view === item.view && 'bg-background-selected text-accent-600')}>
              <item.icon aria-hidden="true" className="size-5 shrink-0" />{item.label}
            </button></li>)}</ul>
        </nav>
        <ThemeChoices onChoose={close} />
      </DrawerBody>
    </>}
  </Drawer>
}
