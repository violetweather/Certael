import { useState } from 'react'
import { Button } from '@/components/base/buttons/button'
import { Drawer, DrawerBody, DrawerFooter, DrawerHeader } from '@/components/base/drawer/drawer'
import { Input } from '@/components/base/input/input'
import { Select, SelectItem } from '@/components/base/select/select'
import { signalFamilies, sortOptions, type SortBy, type SortDirection } from '@/lib/cases'
import { sentence } from '@/lib/format'
import { defaultFilters, type CaseFilters } from '@/shell/useCaseQueue'

/**
 * Category, rule, signal and sort for the case queue. Edits stay local until
 * "Apply", so typing a rule ID does not send a request per keystroke.
 */
export default function QueueFiltersDrawer({ filters, isOpen, onOpenChange, onApply }: {
  filters: CaseFilters; isOpen: boolean; onOpenChange: (open: boolean) => void
  onApply: (patch: Partial<CaseFilters>) => void
}) {
  const [draft, setDraft] = useState(filters)
  const set = (patch: Partial<CaseFilters>) => setDraft(current => ({ ...current, ...patch }))
  return <Drawer isOpen={isOpen} onOpenChange={onOpenChange} placement="start" size="sm">
    {({ close }) => <form className="contents" onSubmit={event => {
      event.preventDefault()
      onApply({ category: draft.category.trim(), ruleId: draft.ruleId.trim(), signalFamily: draft.signalFamily,
        sortBy: draft.sortBy, sortDirection: draft.sortDirection })
      close()
    }}>
      <DrawerHeader title="Filter and sort" description="Narrow the case queue. Filters apply when you press Apply." />
      <DrawerBody className="grid content-start gap-4">
        <Input label="Category" value={draft.category} maxLength={96} placeholder="All categories"
          onChange={value => set({ category: value.trimStart() })} />
        <Input label="Rule" value={draft.ruleId} maxLength={128} placeholder="Any rule ID" fieldClassName="[&_input]:font-mono"
          onChange={value => set({ ruleId: value.trimStart() })} />
        <Select label="Signal" className="w-full" selectedKey={draft.signalFamily || 'all'}
          onSelectionChange={key => set({ signalFamily: key === 'all' ? '' : String(key) })}>
          <SelectItem id="all">All signals</SelectItem>
          {signalFamilies.map(value => <SelectItem key={value} id={value}>{sentence(value)}</SelectItem>)}
        </Select>
        <Select label="Sort by" className="w-full" selectedKey={draft.sortBy}
          onSelectionChange={key => set({ sortBy: key as SortBy })}>
          {sortOptions.map(option => <SelectItem key={option.value} id={option.value}>{option.label}</SelectItem>)}
        </Select>
        <Select label="Direction" className="w-full" selectedKey={draft.sortDirection}
          onSelectionChange={key => set({ sortDirection: key as SortDirection })}>
          <SelectItem id="Descending">Descending</SelectItem>
          <SelectItem id="Ascending">Ascending</SelectItem>
        </Select>
      </DrawerBody>
      <DrawerFooter>
        <Button variant="ghost" onClick={() => setDraft({ ...defaultFilters, state: filters.state, search: filters.search })}>Reset</Button>
        <Button type="submit">Apply</Button>
      </DrawerFooter>
    </form>}
  </Drawer>
}
