import { useEffect, useLayoutEffect, useRef, useState, type FocusEvent, type KeyboardEvent, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useShellKey } from '../components/shellKeys'
import { message } from '../i18n/locale'
import { inForm } from './DocumentChrome'

const FIELDS = 'input:not(:disabled), select:not(:disabled)'

/** A box of a figure (DecimalInput). A product field keeps Enter and the arrows for its own list. */
const FIGURE = 'input[inputmode="decimal"]'

/** Where focus goes once the lines have been rendered again: a row, the first field of a new one, or a figure's column. */
type Pending = {
  /** The row among those then drawn; without it the focus goes to the button that adds one. */
  row?: (lines: HTMLTableRowElement[]) => HTMLTableRowElement | undefined
  field?: boolean
  column?: number
}

/** A long table that draws one page of its lines (ERPCO-1119): a search or another page hides rows, never removes them. */
export type Paged = {
  /** The keys of all the lines the search finds, in order. */
  found: string[]
  /** The keys of those drawn now. */
  shown: string[]
  /** Draws the page that holds this line. */
  open: (key: string) => void
}

/**
 * The keyboard of a line table: the current row and column, Ins to add, Del to delete the current row, the arrows to move,
 * F2 or Enter to edit a cell and Esc to leave it. Every key has a button or a click that does the same. In a table filled by
 * columns (`byColumn`) Enter and ↓ in a figure go to the same column of the next line, and ↑ to the one before (decision 222).
 */
export function useLineTable({
  keys,
  readOnly,
  byColumn = false,
  paged,
  onAdd,
  onRemove,
}: {
  /** The keys of all the lines, in the document's order. */
  keys: string[]
  readOnly: boolean
  /** Many figures are typed one under another: a price document, a stock count. */
  byColumn?: boolean
  /** Not every line is drawn. `onAdd` must then draw the new line, which is the last one. */
  paged?: Paged
  onAdd: () => void
  onRemove: (key: string) => void
}) {
  const ref = useRef<HTMLTableElement>(null)
  const [chosen, setChosen] = useState<string | null>(null)
  const [column, setColumn] = useState<{ index: number; name: string } | null>(null)
  const pending = useRef<Pending | null>(null)

  // Only a drawn line can be the current one, so Del never takes a line that is out of sight.
  const shown = paged?.shown ?? keys
  const current = chosen !== null && shown.includes(chosen) ? chosen : (shown[0] ?? null)
  const at = current === null ? -1 : keys.indexOf(current)

  const rows = () => Array.from(ref.current?.tBodies[0]?.rows ?? [])
  const keyed = (key: string) => (lines: HTMLTableRowElement[]) => lines.find((row) => row.dataset.line === key)
  // What is on its way replaces the lines when it is answered, so nothing is added or deleted meanwhile.
  const locked = () => readOnly || ref.current?.closest('fieldset:disabled') != null

  const choose = (cell: HTMLTableCellElement) =>
    setColumn({ index: cell.cellIndex, name: ref.current?.tHead?.rows[0]?.cells[cell.cellIndex]?.textContent ?? '' })

  function add() {
    if (locked()) return
    onAdd()
    pending.current = { row: (lines) => lines[paged ? lines.length - 1 : keys.length], field: true }
  }

  function remove(focusRow = false) {
    if (locked() || current === null) return
    const walk = paged?.found ?? keys
    const index = walk.indexOf(current)
    const next = walk[index + 1] ?? walk[index - 1] ?? null
    setChosen(next)
    onRemove(current)
    // With no line left there is no row to go to: the focus goes to the button that adds one.
    if (next === null) pending.current = {}
    else if (focusRow) pending.current = { row: keyed(next) }
  }

  useEffect(() => {
    const next = pending.current
    if (!next) return
    if (!next.row) {
      pending.current = null
      ref.current?.closest('.document')?.querySelector<HTMLElement>('.line-toolbar [aria-keyshortcuts="Insert"]')?.focus()
      return
    }
    const row = next.row(rows())
    if (!row) return
    pending.current = null
    if (next.column !== undefined) toFigure(row.cells[next.column]?.querySelector<HTMLElement>(`${FIGURE}:not(:disabled)`))
    else if (next.field) row.querySelector<HTMLElement>(FIELDS)?.focus()
    else row.focus()
  })

  useLayoutEffect(() => {
    ref.current?.querySelectorAll('td[data-current]').forEach((cell) => cell.removeAttribute('data-current'))
    if (!readOnly && column && current !== null) keyed(current)(rows())?.cells[column.index]?.setAttribute('data-current', '')
  })

  useShellKey((event) => {
    if (event.key !== 'Insert' || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return false
    const table = ref.current
    if (readOnly || !table || !inForm({ current: table.closest('.document') as HTMLElement | null }, event.target)) return false
    if (!event.repeat) add()
    return true
  })

  function onFocus(event: FocusEvent<HTMLTableElement>) {
    // The selection window is drawn elsewhere on the page, and React still passes its events through here.
    if (!ref.current?.contains(event.target)) return
    const row = (event.target as Element).closest<HTMLElement>('tr[data-line]')
    if (!row) return
    setChosen(row.dataset.line ?? null)
    const cell = (event.target as Element).closest('td')
    if (cell?.querySelector(FIELDS)) choose(cell)
  }

  /** The figure in the same column of the nearest line above or below that has one; on the last line the cursor stays. */
  function step(row: HTMLTableRowElement, box: HTMLElement, by: 1 | -1) {
    const column = box.closest('td')?.cellIndex ?? -1
    const lines = rows()
    for (let index = row.sectionRowIndex + by; index >= 0 && index < lines.length; index += by) {
      const next = lines[index].cells[column]?.querySelector<HTMLElement>(`${FIGURE}:not(:disabled)`)
      if (!next) continue
      toFigure(next)
      return
    }
    turn(row, by, { column })
  }

  function toFigure(box: HTMLElement | null | undefined) {
    if (!box) return
    box.focus()
    // Focus alone counts a box under the foot's key hints as seen.
    box.scrollIntoView?.({ block: 'nearest', inline: 'nearest' })
  }

  /** Past the last or first drawn line the keys go on to the next or previous page. */
  function turn(row: HTMLTableRowElement, by: 1 | -1, to: { column?: number }) {
    const walk = paged?.found ?? []
    const index = walk.indexOf(row.dataset.line ?? '')
    const key = index < 0 ? undefined : walk[index + by]
    if (key === undefined) return
    paged?.open(key)
    setChosen(key)
    pending.current = { ...to, row: keyed(key) }
  }

  function onKeyDown(event: KeyboardEvent<HTMLTableElement>) {
    const target = event.target as HTMLElement
    if (readOnly || !ref.current?.contains(target) || event.defaultPrevented) return
    if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return
    const row = target.closest<HTMLTableRowElement>('tr[data-line]')
    if (!row) return

    if (target !== row) {
      if (event.key === 'F2' && target instanceof HTMLInputElement) target.select()
      else if (event.key === 'Escape') row.focus()
      else if (byColumn && target.matches(FIGURE) && (event.key === 'Enter' || event.key === 'ArrowDown')) step(row, target, 1)
      else if (byColumn && target.matches(FIGURE) && event.key === 'ArrowUp') step(row, target, -1)
      else return
      event.preventDefault()
      return
    }

    const editable = Array.from(row.cells).filter((cell) => cell.querySelector(FIELDS))
    const cell = editable.find((candidate) => candidate.cellIndex === column?.index) ?? editable[0]
    if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
      const by = event.key === 'ArrowDown' ? 1 : -1
      const next = rows()[row.sectionRowIndex + by]
      if (next) next.focus()
      else turn(row, by, {})
    } else if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
      if (!cell) return
      const next = editable[editable.indexOf(cell) + (event.key === 'ArrowRight' ? 1 : -1)]
      choose(next ?? cell)
    } else if (event.key === 'F2' || event.key === 'Enter') {
      cell?.querySelector<HTMLElement>(FIELDS)?.focus()
    } else if (event.key === 'Delete') {
      if (!event.repeat) remove(true)
    } else return
    event.preventDefault()
  }

  return {
    readOnly,
    current,
    position: at < 0 ? null : { n: at + 1, total: keys.length, column: column?.name ?? null },
    add,
    remove: () => remove(),
    tableProps: { ref, onFocus, onKeyDown, 'aria-keyshortcuts': readOnly ? undefined : 'F2' },
    rowProps: (key: string) =>
      readOnly
        ? {}
        : { 'data-line': key, 'aria-current': key === current ? ('true' as const) : undefined, tabIndex: key === current ? 0 : -1 },
  }
}

/** The buttons above a line table, and which row and column are current. Nothing is shown on a read-only document. */
export function LineToolbar({
  table,
  removeName,
  lead,
  children,
}: {
  table: ReturnType<typeof useLineTable>
  /** The delete button's full name, which says which line goes. */
  removeName: string
  /** A button of the form that comes before add. */
  lead?: ReactNode
  /** The form's own buttons over its lines, after add and delete. */
  children?: ReactNode
}) {
  const intl = useIntl()
  if (table.readOnly) return null
  return (
    <div className="line-toolbar">
      {lead}
      <button type="button" className="journal-button" aria-keyshortcuts="Insert" onClick={table.add}>
        {intl.formatMessage(message('form.line.add'))}
        <kbd aria-hidden="true">Ins</kbd>
      </button>
      <button
        type="button"
        className="journal-button"
        aria-keyshortcuts="Delete"
        aria-label={removeName}
        disabled={table.current === null}
        onClick={table.remove}
      >
        {intl.formatMessage(message('form.line.delete'))}
        <kbd aria-hidden="true" data-key="Del" />
      </button>
      {children}
      {table.position && (
        <span className="muted line-position">
          {intl.formatMessage(message('form.line.position'), { n: table.position.n, total: table.position.total })}
          {table.position.column && ` · ${table.position.column}`}
        </span>
      )}
    </div>
  )
}
