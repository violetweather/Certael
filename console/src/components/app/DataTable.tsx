import { useState, type ReactNode } from 'react'
import { Pagination } from '@/components/base/pagination/pagination'
import { pageSlice } from '@/lib/cases'
import { cx } from '@/utils/cx'
import { InlineEmpty } from './states'

export interface Column<T> {
  header: string
  cell: (row: T) => ReactNode
  /** `wrap` lets long prose wrap; everything else stays on one line. */
  wrap?: boolean
  /** Render the cell as a row header (<th scope="row">). */
  rowHeader?: boolean
  numeric?: boolean
}

/**
 * Semantic table with BoardUI's table styles. The scroll region is focusable
 * so keyboard users can scroll wide tables. With `pageSize`, long lists are
 * paginated on the client with BoardUI Pagination instead of rendering every row.
 */
export function DataTable<T>({ rows, columns, rowKey, empty, label, pageSize }: {
  rows: T[]; columns: Column<T>[]; rowKey: (row: T) => string
  empty: { title: string; detail: string }; label: string; pageSize?: number
}) {
  const [page, setPage] = useState(1)
  if (!rows.length) return <InlineEmpty title={empty.title} detail={empty.detail} />
  const view = pageSize ? pageSlice(rows, page, pageSize) : { items: rows, page: 1, totalPages: 1 }
  return <>
    <div className="max-w-full overflow-auto" tabIndex={0} role="region" aria-label={label}>
      <table className="bui-table">
        <thead><tr>{columns.map(column => <th key={column.header} scope="col"
          className={cx(column.numeric && 'text-end')}>{column.header}</th>)}</tr></thead>
        <tbody>{view.items.map(row => <tr key={rowKey(row)}>{columns.map(column => column.rowHeader
          ? <th key={column.header} scope="row" className="text-start font-normal">{column.cell(row)}</th>
          : <td key={column.header} className={cx(column.wrap && 'wrap', column.numeric && 'text-end')}>{column.cell(row)}</td>)}</tr>)}
        </tbody>
      </table>
    </div>
    {view.totalPages > 1 && <div className="border-t border-separator-border px-4 py-2">
      <Pagination page={view.page} totalPages={view.totalPages} onChange={setPage} aria-label={`${label} pages`} />
    </div>}
  </>
}
