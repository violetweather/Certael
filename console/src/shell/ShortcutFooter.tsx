import { lazy, Suspense, useEffect, useState } from 'react'
import { Kbd } from '@/components/base/kbd/kbd'

const ShortcutsDialog = lazy(() => import('./ShortcutsDialog'))

function isTyping(target: EventTarget | null) {
  return target instanceof HTMLElement
    && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))
}

/**
 * Global keys: "/" focuses the case search when the queue is on screen,
 * "?" opens the shortcut list. Both are ignored while typing in a field.
 */
export function useGlobalShortcuts() {
  const [open, setOpen] = useState(false)
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey || isTyping(event.target)) return
      if (event.key === '/') {
        const search = document.getElementById('case-search')
        if (search) { event.preventDefault(); search.focus() }
      } else if (event.key === '?') {
        event.preventDefault(); setOpen(true)
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])
  return { open, setOpen }
}

export function ShortcutFooter({ open, setOpen }: { open: boolean; setOpen: (open: boolean) => void }) {
  return <footer className="hidden h-11 items-center gap-6 border-t border-separator-border bg-background-chrome px-4 text-caption-1-medium text-text-tertiary sm:col-span-2 sm:col-start-1 sm:flex">
    <span className="flex items-center gap-1.5">Navigate <Kbd>↑</Kbd><Kbd>↓</Kbd></span>
    <span className="flex items-center gap-1.5">Open <Kbd>Enter</Kbd></span>
    <span className="flex items-center gap-1.5">Search <Kbd>/</Kbd></span>
    <button type="button" onClick={() => setOpen(true)}
      className="flex min-h-11 items-center gap-1.5 rounded-md px-1 text-text-tertiary hover:text-text-primary">
      Shortcuts <Kbd>?</Kbd></button>
    {open && <Suspense fallback={null}><ShortcutsDialog isOpen={open} onOpenChange={setOpen} /></Suspense>}
  </footer>
}
