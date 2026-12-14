import { Kbd } from '@/components/base/kbd/kbd'
import { Modal, ModalBody, ModalHeader } from '@/components/base/modal/modal'

const shortcuts = [
  { keys: ['/'], action: 'Focus case search' },
  { keys: ['↑', '↓'], action: 'Move through the case queue' },
  { keys: ['Enter'], action: 'Open the focused case' },
  { keys: ['Tab'], action: 'Move between controls and case sections' },
  { keys: ['Esc'], action: 'Close the active dialog' },
  { keys: ['?'], action: 'Show this list' },
]

export default function ShortcutsDialog({ isOpen, onOpenChange }: { isOpen: boolean; onOpenChange: (open: boolean) => void }) {
  return <Modal isOpen={isOpen} onOpenChange={onOpenChange} size="sm">
    <ModalHeader title="Keyboard shortcuts" />
    <ModalBody>
      <dl className="m-0 grid">{shortcuts.map(item => <div key={item.action}
        className="grid grid-cols-[6rem_1fr] items-center border-b border-separator-border py-2 last:border-b-0">
        <dt className="flex gap-1">{item.keys.map(key => <Kbd key={key}>{key}</Kbd>)}</dt>
        <dd className="m-0 text-body-regular text-text-primary">{item.action}</dd>
      </div>)}</dl>
    </ModalBody>
  </Modal>
}
