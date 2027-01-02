import { Fragment, useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import type { Group } from '../groups/api'
import { GroupTree } from '../groups/GroupTree'
import { message } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { phraseMatch } from '../documents/foldSearch'
import { PriceCell, usePriceColumn, type PriceAt } from '../documents/priceColumn'
import {
  opensByArrow,
  StockCell,
  StockDetail,
  StockMore,
  StockNote,
  StockTick,
  useStockColumn,
  type StockChoice,
} from '../documents/stockColumn'
import { ChevronUpDown, Close } from './icons'
import { useWindowState } from './windowContext'
import { usePhone } from './usePhone'

const SEARCH_DELAY = 250

/** One record a reference field can point to: the label the field shows and the cells of its row in the selection window. */
export interface SelectionRow {
  id: string
  label: string
  cells: string[]
  /** The columns of the list under the field, for a record told apart by more than its label. */
  quick?: string[]
  /** A product's unit code: a document line shows it the moment the product is picked. */
  unitCode?: string
  /** A product's code; none when the catalog hides that field. */
  code?: string
  /** A service has no stock. */
  service?: boolean
  /** Which of `cells` is the unit: a phone says it beside the quantity instead. */
  unitAt?: number
  /** A quieter word after one of the cells, "+2 more" for one. */
  note?: { at: number; text: string }
}

export type Search = (query: string, limit: number, group?: string) => Promise<SelectionRow[]>

/**
 * The form behind "+ Yarat": it calls `onCreated` with the row of the record it wrote, which is then the choice. `query` is the text
 * in the search box when it was opened.
 */
export type CreateForm = (onCreated: (row: SelectionRow) => void, query: string) => ReactNode

const PAGE = 50

/**
 * The one selection window of a reference field: a search box over a table of records. The focus stays in the
 * search box; the arrows move the highlighted row, Enter or a double-click chooses it, Ins opens the new-record form, Escape
 * closes and the focus returns to where it was. With `loadGroups` and a tree to show, the rows are browsed by group as well.
 */
export function SelectionDialog({
  title,
  columns,
  search,
  initialQuery,
  createForm,
  startCreating,
  loadGroups,
  stock,
  price,
  tableClass,
  emptyText,
  onChoose,
  onClose,
}: {
  title: string
  columns: string[]
  search: Search
  initialQuery: string
  createForm?: CreateForm
  /** Opens at the new-record form, with `initialQuery` as what was searched for. */
  startCreating?: boolean
  /** Keep it stable: a new function on each render reads the tree again. */
  loadGroups?: () => Promise<Group[]>
  /** The product of a document line: the tick that shows its stock. */
  stock?: StockChoice
  /** The product of a sale's line: the price the customer pays. */
  price?: PriceAt
  /** For a list that lays its own rows out, on a phone for one. */
  tableClass?: string
  /** What an empty list says, where "nothing found" would not tell why. */
  emptyText?: string
  onChoose: (row: SelectionRow) => void
  onClose: () => void
}) {
  const intl = useIntl()
  const reasonOf = useReason()
  const { shown: onScreen } = useWindowState()
  const phone = usePhone()
  const listId = useId()
  const [query, setQuery] = useState(initialQuery)
  const [groups, setGroups] = useState<Group[]>([])
  const [group, setGroup] = useState<string | null>(null)
  // Rows carry the query and group they answer, so Enter right after a change cannot choose a row of the previous search.
  const [found, setFound] = useState<{ query: string; group: string | null; rows: SelectionRow[] } | null>(null)
  const [failure, setFailure] = useState<{ cause: unknown } | null>(null)
  const [active, setActive] = useState(0)
  const [creating, setCreating] = useState(() => Boolean(startCreating && createForm))
  const [groupsShown, setGroupsShown] = useState(true)
  // A clicked row is on screen already, and scrolling it would move the rows between the two clicks of a double-click.
  const follow = useRef(true)
  const form = useRef<HTMLDivElement>(null)

  // The search box is gone while the new-record form is up: its first field takes the focus, or it would fall out of the window.
  useEffect(() => {
    if (creating) form.current?.querySelector<HTMLElement>('input:not([type="hidden"]), select, textarea')?.focus()
  }, [creating])

  useEffect(() => {
    if (!loadGroups) return
    let cancelled = false
    loadGroups().then(
      (loaded) => !cancelled && setGroups(loaded),
      // Without the tree the window still searches everything.
      () => undefined,
    )
    return () => {
      cancelled = true
    }
  }, [loadGroups])

  useEffect(() => {
    let cancelled = false
    const timer = setTimeout(
      () => {
        search(query, PAGE, group ?? undefined).then(
          (rows) => {
            if (cancelled) return
            follow.current = true
            setFound({ query, group, rows })
            const meant = phraseMatch(rows, query)
            setActive(meant ? rows.indexOf(meant) : 0)
            setFailure(null)
          },
          (cause: unknown) => !cancelled && setFailure({ cause }),
        )
      },
      query === initialQuery ? 0 : SEARCH_DELAY,
    )
    return () => {
      cancelled = true
      clearTimeout(timer)
    }
  }, [query, group, initialQuery, search])

  const rows = found?.rows ?? []
  const answered = found?.query === query && found.group === group
  const current = answered ? rows[active] : undefined
  const tree = groups.length > 0 && groupsShown
  const highlighted = current && `${listId}-${current.id}`
  const column = useStockColumn(stock, rows, onScreen && !creating)
  const prices = usePriceColumn(price, rows, onScreen && !creating)

  // The arrows move past what the list shows; Enter must not choose a record that is scrolled out of sight.
  useEffect(() => {
    if (highlighted && follow.current) document.getElementById(highlighted)?.scrollIntoView?.({ block: 'nearest' })
  }, [highlighted])

  // The window may be rendered inside a form or a table that has keys of its own: Ins stays here.
  function onShortcut(event: KeyboardEvent) {
    if (event.key !== 'Insert' || !createForm || creating) return
    event.preventDefault()
    event.stopPropagation()
    setCreating(true)
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      follow.current = true
      const step = event.key === 'ArrowDown' ? 1 : -1
      setActive((index) => Math.max(0, Math.min(rows.length - 1, index + step)))
    } else if (event.key === 'Enter') {
      event.preventDefault()
      if (current) onChoose(current)
    } else if (column?.on && current && column.opens(current) && opensByArrow(event.key, event.currentTarget)) {
      event.preventDefault()
      column.toggle(current)
    }
  }

  const hint = (
    key: string,
    text:
      | 'select.hint.choose'
      | 'select.hint.close'
      | 'select.hint.create'
      | 'pickStock.byWarehouseHint'
      | 'pickStock.otherHint',
  ) => (
    <span>
      <kbd>{key}</kbd>
      {intl.formatMessage(message(text))}
    </span>
  )

  // In a window that is not on screen the dialog waits (GH #477).
  if (!onScreen) return null

  return (
    <ModalOverlay className="modal-overlay" isOpen onOpenChange={(open) => !open && onClose()}>
      <Modal className={tree ? 'modal selection browse' : 'modal selection'}>
        <Dialog className="modal-dialog selection-dialog">
          {/* React bubbles a portal's events to its ancestors: a form around the field must not take the window's for its own. */}
          <div
            className="selection-window"
            onKeyDown={onShortcut}
            onSubmit={(event) => event.stopPropagation()}
            onChange={(event) => event.stopPropagation()}
          >
            <div className="selection-title">
              <Heading slot="title">{title}</Heading>
              <Button className="selection-close" aria-label={intl.formatMessage(message('select.close'))} onPress={onClose}>
                <Close />
              </Button>
            </div>
            {creating && createForm ? (
              <>
                <div className="selection-new" ref={form}>
                  {createForm(onChoose, query)}
                </div>
                <div className="selection-foot">
                  <div className="selection-answers">
                    <Button className="journal-button" onPress={() => setCreating(false)}>
                      {intl.formatMessage(message('journal.confirm.cancel'))}
                    </Button>
                  </div>
                </div>
              </>
            ) : (
              <>
                <div className="selection-tools">
                  {createForm && (
                    <Button className="journal-button selection-create" onPress={() => setCreating(true)}>
                      {intl.formatMessage(message('select.create'))}
                      <kbd aria-hidden="true">Ins</kbd>
                    </Button>
                  )}
                  {groups.length > 0 && (
                    <Button
                      className="journal-button"
                      aria-pressed={groupsShown}
                      onPress={() => {
                        // A tree that is put away must not keep filtering the rows.
                        setGroup(null)
                        setGroupsShown((shown) => !shown)
                      }}
                    >
                      {intl.formatMessage(message('select.groups'))}
                      <ChevronUpDown />
                    </Button>
                  )}
                  <label className="selection-find">
                    <span aria-hidden="true">{intl.formatMessage(message('select.search'))}</span>
                    <input
                      type="text"
                      className="selection-search"
                      aria-label={intl.formatMessage(message('select.search'))}
                      aria-controls={listId}
                      aria-activedescendant={highlighted}
                      autoComplete="off"
                      autoFocus
                      maxLength={200}
                      value={query}
                      onChange={(event) => setQuery(event.target.value)}
                      onKeyDown={onKeyDown}
                    />
                  </label>
                  {column && !column.always && <StockTick column={column} />}
                </div>
                {column?.on && (
                  <p className="stock-place">
                    {intl.formatMessage(message('pickStock.place'), { name: column.place })}
                  </p>
                )}
                <div className={tree ? 'selection-browse' : undefined}>
                  {tree && <GroupTree groups={groups} selected={group} onSelect={setGroup} />}
                  {/* A press on a row leaves the focus in the search box, so the arrows keep working after a click. */}
                  <div className="selection-rows" onMouseDown={(event) => event.preventDefault()}>
                    <table
                      id={listId}
                      role="grid"
                      aria-label={title}
                      className={
                        [prices && 'with-price', column?.on && 'with-stock', tableClass].filter(Boolean).join(' ') || undefined
                      }
                    >
                      <thead>
                        <tr>
                          {columns.map((name) => (
                            <th key={name}>{name}</th>
                          ))}
                          {prices && <th className="amount">{prices.heading}</th>}
                          {column?.on && <th className="amount">{column.heading}</th>}
                          {column?.on && <th>{column.moreHeading}</th>}
                        </tr>
                      </thead>
                      <tbody>
                        {rows.map((row, index) => (
                          <Fragment key={row.id}>
                            <tr
                              id={`${listId}-${row.id}`}
                              aria-selected={index === active}
                              // On a phone one tap chooses (ERPCO-993); "other warehouses" stops its own tap.
                              onClick={() => {
                                if (phone) return onChoose(row)
                                follow.current = false
                                setActive(index)
                              }}
                              onDoubleClick={phone ? undefined : () => onChoose(row)}
                            >
                              {row.cells.map((cell, at) => (
                                <td
                                  key={at}
                                  className={cell === row.label ? 'selection-name' : at === row.unitAt ? 'selection-unit' : undefined}
                                >
                                  {cell}
                                  {row.note?.at === at && <span className="selection-note">{row.note.text}</span>}
                                </td>
                              ))}
                              {prices && (
                                <td className="amount price-cell">
                                  <PriceCell column={prices} row={row} />
                                </td>
                              )}
                              {column?.on && (
                                <td className="amount stock-cell">
                                  <StockCell column={column} row={row} />
                                </td>
                              )}
                              {column?.on && (
                                <td className="stock-open">
                                  <StockMore column={column} row={row} />
                                </td>
                              )}
                            </tr>
                            {column?.on && column.isOpen(row) && (
                              <tr className="stock-opened">
                                <td colSpan={row.cells.length + (prices ? 3 : 2)}>
                                  <StockDetail column={column} row={row} />
                                </td>
                              </tr>
                            )}
                          </Fragment>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </div>
                {failure ? (
                  <p role="alert" className="error">
                    {reasonOf(failure.cause)}
                  </p>
                ) : (
                  found?.rows.length === 0 && (
                    <p className="muted">{(query === '' && emptyText) || intl.formatMessage(message('select.empty'))}</p>
                  )
                )}
                {column && <StockNote column={column} />}
                <div className="selection-foot">
                  <div className="selection-hints" aria-hidden="true">
                    {hint('Enter', 'select.hint.choose')}
                    {column?.on && hint('→', column.all ? 'pickStock.byWarehouseHint' : 'pickStock.otherHint')}
                    {hint('Esc', 'select.hint.close')}
                    {createForm && hint('Ins', 'select.hint.create')}
                  </div>
                  <p className="selection-count" role="status">
                    {/* The search answers one page and no total, so a full page says it is only the first. */}
                    {answered &&
                      !failure &&
                      intl.formatMessage(message(rows.length === PAGE ? 'select.first' : 'select.found'), {
                        count: rows.length,
                      })}
                  </p>
                  <div className="selection-answers">
                    <Button className="journal-button primary" isDisabled={!current} onPress={() => current && onChoose(current)}>
                      {intl.formatMessage(message('select.choose'))}
                    </Button>
                    <Button className="journal-button" onPress={onClose}>
                      {intl.formatMessage(message('journal.confirm.cancel'))}
                    </Button>
                  </div>
                </div>
              </>
            )}
          </div>
        </Dialog>
      </Modal>
    </ModalOverlay>
  )
}
