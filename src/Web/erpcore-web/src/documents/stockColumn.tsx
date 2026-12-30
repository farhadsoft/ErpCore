/*
 * The "Show stock" tick of a product choice on a document line (decision 177, GH #893): one more column with the quantity on
 * hand, and the other warehouses behind a button on the row. Quantities only, no cost and no price. Nothing is read while the
 * tick is off, and a page of products is read in one request.
 */
import { useCallback, useEffect, useRef, useState, useSyncExternalStore, type MouseEvent } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { ChevronDown, ChevronRight, WarningIcon } from '../components/icons'
import type { SelectionRow } from '../components/SelectionDialog'
import { usePhone } from '../components/usePhone'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { getJson, type Warehouse } from '../journal/api'
import { normalizeDecimal } from '../metadata/fields'

/** Whose stock a line's product is chosen from. */
export type StockAt = {
  /** The document's warehouse, '' while none is chosen; null for a document of no one warehouse (a price document). */
  warehouseId: string | null
  /** The quantity already on the line, for a document that takes goods out. */
  needed?: string
  /** A sale shows the column to everyone who may read stock: there is no tick (ERPCO-808). */
  always?: boolean
}

/** `StockAt` with what the signed-in user adds to it. */
export type StockChoice = StockAt & {
  userId: string
  /** The warehouses of a member limited to some, null for anybody else: a total over all warehouses adds up only these. */
  own: readonly string[] | null
}

type StockLine = { productId: string; warehouseId: string; quantity: string }

export type RowStock =
  | { state: 'service' }
  | { state: 'loading' }
  | { state: 'failed' }
  | {
      state: 'read'
      /** Null: none. */
      quantity: string | null
      /** Less than the line already holds. */
      short: boolean
      others: { name: string; quantity: string }[]
    }

const keyOf = (userId: string) => `erpcore.showStock.${userId}`
const listeners = new Set<() => void>()
/** A choice the browser would not keep still holds until the page is left. */
const unkept = new Map<string, boolean>()

function isTicked(userId: string): boolean {
  const held = unkept.get(userId)
  if (held !== undefined) return held
  try {
    return localStorage.getItem(keyOf(userId)) === '1'
  } catch {
    return false
  }
}

function tick(userId: string, on: boolean) {
  try {
    localStorage.setItem(keyOf(userId), on ? '1' : '0')
    unkept.delete(userId)
  } catch {
    unkept.set(userId, on)
  }
  listeners.forEach((changed) => changed())
}

function subscribe(changed: () => void) {
  listeners.add(changed)
  return () => void listeners.delete(changed)
}

/** `quantity` is less than `needed`; false when either is not a number. */
export function isShort(quantity: string, needed: string | undefined): boolean {
  if (!needed) return false
  return addDecimals([quantity, `-${needed}`])?.startsWith('-') === true
}

export type StockColumn = ReturnType<typeof useStockColumn>

/**
 * The stock column of the products on screen. `showing` says the list or window is open: it is read afresh each time it
 * opens. Null when the field offers no stock at all.
 */
export function useStockColumn(choice: StockChoice | undefined, rows: readonly SelectionRow[], showing: boolean) {
  const intl = useIntl()
  const { visit } = useWindowState()
  const userId = choice?.userId
  const stored = useSyncExternalStore(
    subscribe,
    useCallback(() => (userId ? isTicked(userId) : false), [userId]),
  )
  const ticked = choice?.always === true || stored
  const reading = ticked && showing && choice !== undefined && choice.warehouseId !== ''
  const wanted = reading ? rows.filter((row) => !row.service).map((row) => row.id).join(',') : ''
  const [read, setRead] = useState<{ key: string; lines: StockLine[] | null }>()
  const [warehouses, setWarehouses] = useState<Warehouse[]>([])
  const [opened, setOpened] = useState('')
  // A quantity is held as typed, with a comma or a point.
  const needed = normalizeDecimal(choice?.needed?.trim() ?? '')
  /** The visit of the window on which the warehouse names were read. */
  const namedOn = useRef<number>(undefined)

  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    const query = new URLSearchParams(wanted.split(',').map((id) => ['productId', id]))
    getJson<StockLine[]>(`/api/inventory/stock?${query.toString()}`, abort.signal).then(
      // An answer that is not a list is a read that failed: the column says "—" and the list stays.
      (lines) => !abort.signal.aborted && setRead({ key: wanted, lines: Array.isArray(lines) ? lines : null }),
      () => !abort.signal.aborted && setRead({ key: wanted, lines: null }),
    )
    return () => {
      abort.abort()
      setRead(undefined)
    }
  }, [wanted])

  const naming = ticked && showing && choice !== undefined
  useEffect(() => {
    if (!naming || namedOn.current === visit) return
    const abort = new AbortController()
    getJson<Warehouse[]>('/api/inventory/warehouses', abort.signal).then(
      (list) => {
        if (abort.signal.aborted || !Array.isArray(list)) return
        namedOn.current = visit
        setWarehouses(list)
      },
      () => undefined,
    )
    return () => abort.abort()
  }, [naming, visit])

  if (!choice) return null

  const all = choice.warehouseId === null
  const limited = choice.own !== null
  const nameOf = (id: string) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? ''
  /** Whether the column is drawn: the tick is on and there is a warehouse, or all of them, to count. */
  const on = ticked && choice.warehouseId !== ''

  const stockOf = (row: SelectionRow): RowStock => {
    if (row.service) return { state: 'service' }
    if (read?.key !== wanted) return { state: 'loading' }
    if (read.lines === null) return { state: 'failed' }
    const lines = read.lines.filter((line) => line.productId === row.id)
    const counted = all
      ? lines.filter((line) => choice.own === null || choice.own.includes(line.warehouseId))
      : lines.filter((line) => line.warehouseId === choice.warehouseId)
    const quantity = counted.length > 0 ? addDecimals(counted.map((line) => line.quantity)) : null
    const listed = all ? counted : lines.filter((line) => line.warehouseId !== choice.warehouseId)
    return {
      state: 'read',
      quantity,
      short: quantity !== null && isShort(quantity, needed),
      // Most first.
      others: [...listed]
        .sort((a, b) => Number(b.quantity) - Number(a.quantity))
        .map((line) => ({ name: nameOf(line.warehouseId), quantity: line.quantity })),
    }
  }

  const loading = wanted !== '' && read?.key !== wanted
  const short = on && showing && !loading && rows.some((row) => {
    const stock = stockOf(row)
    return stock.state === 'read' && (stock.short || (stock.quantity === null && needed !== ''))
  })

  return {
    ticked,
    always: choice.always === true,
    tick: (next: boolean) => tick(choice.userId, next),
    on,
    all,
    limited,
    needed,
    loading,
    short,
    noWarehouse: ticked && choice.warehouseId === '',
    heading: all
      ? intl.formatMessage(message(limited ? 'pickStock.myWarehouses' : 'pickStock.allWarehouses'))
      : nameOf(choice.warehouseId ?? '') || intl.formatMessage(message('pickStock.warehouse')),
    place: all
      ? intl.formatMessage(message(limited ? 'pickStock.placeMine' : 'pickStock.placeAll'))
      : nameOf(choice.warehouseId ?? ''),
    moreHeading: intl.formatMessage(message(all ? 'pickStock.byWarehouse' : 'pickStock.otherWarehouses')),
    stockOf,
    /** A service has no stock, and a total of nothing has no warehouse to open. */
    opens(row: SelectionRow) {
      if (row.service) return false
      const stock = stockOf(row)
      return !all || (stock.state === 'read' && stock.quantity !== null)
    },
    isOpen: (row: SelectionRow) => opened === row.id,
    toggle: (row: SelectionRow) => setOpened((id) => (id === row.id ? '' : row.id)),
  }
}

/** The tick itself. In the list under the field it takes no Tab stop: leaving the box is how typed text is taken. */
export function StockTick({ column, tabbable = true }: { column: NonNullable<StockColumn>; tabbable?: boolean }) {
  const intl = useIntl()
  return (
    <label
      className="stock-tick"
      // The cursor stays in the search box, which has the arrow keys and Enter; under a field the list would even close.
      // Cancelling the press covers the box; a click on the words would still focus it, so the tick is set here.
      onMouseDown={(event) => event.preventDefault()}
      onClick={(event) => {
        if (event.target instanceof HTMLInputElement) return
        event.preventDefault()
        column.tick(!column.ticked)
      }}
    >
      <input
        type="checkbox"
        tabIndex={tabbable ? undefined : -1}
        checked={column.ticked}
        onChange={(event) => column.tick(event.target.checked)}
      />
      <span>{intl.formatMessage(message('pickStock.show'))}</span>
    </label>
  )
}

/** The quantity of one row: a figure on a computer, a sentence with its unit on a phone. */
export function StockCell({ column, row }: { column: NonNullable<StockColumn>; row: SelectionRow }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const stock = column.stockOf(row)
  const text = (id: Parameters<typeof message>[0]) => intl.formatMessage(message(id))

  if (stock.state === 'service') return <span className="muted">{text('pickStock.service')}</span>
  if (stock.state === 'loading') return <span className="stock-bar" role="img" aria-label={text('pickStock.loading')} />
  if (stock.state === 'failed') return <span className="muted">—</span>

  if (stock.quantity === null) {
    return (
      <span className="stock-warn">
        <WarningIcon />
        {text(phone && !column.all ? 'pickStock.notInWarehouse' : 'pickStock.none')}
      </span>
    )
  }

  const figure = formatTrimmedQuantity(stock.quantity, format)
  const said = phone
    ? intl.formatMessage(message(column.all ? 'pickStock.total' : 'pickStock.inWarehouse'), {
        quantity: figure,
        unit: row.unitCode ? unitName(intl, row.unitCode) : '',
      })
    : figure

  return stock.short ? (
    <span className="stock-warn">
      <WarningIcon />
      {intl.formatMessage(message('pickStock.short'), { quantity: said })}
    </span>
  ) : (
    <strong className="stock-figure">{said}</strong>
  )
}

/** The button that opens a row's warehouses. A press stays with the row's list: it neither chooses nor selects. */
export function StockMore({ column, row }: { column: NonNullable<StockColumn>; row: SelectionRow }) {
  const phone = usePhone()
  if (!column.opens(row)) return null
  const open = column.isOpen(row)
  const press = (event: MouseEvent) => {
    event.preventDefault()
    event.stopPropagation()
    column.toggle(row)
  }
  return (
    <button
      type="button"
      tabIndex={-1}
      className="stock-more"
      aria-label={`${column.moreHeading}: ${row.label}`}
      aria-expanded={open}
      onClick={press}
      onDoubleClick={(event) => event.stopPropagation()}
    >
      {phone && column.moreHeading}
      {open ? <ChevronDown /> : <ChevronRight />}
    </button>
  )
}

/** The warehouses of an opened row, or that there are none. */
export function StockDetail({ column, row }: { column: NonNullable<StockColumn>; row: SelectionRow }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const stock = column.stockOf(row)

  if (stock.state !== 'read') {
    return (
      <span className="stock-detail muted">
        {stock.state === 'loading' ? intl.formatMessage(message('pickStock.loading')) : '—'}
      </span>
    )
  }

  if (stock.others.length === 0) {
    return (
      <span className="stock-detail muted">
        {intl.formatMessage(
          message(stock.quantity === null ? 'pickStock.noneElsewhereEither' : 'pickStock.noneElsewhere'),
        )}
      </span>
    )
  }

  return (
    <span className="stock-detail">
      {stock.others.map((other, index) => (
        <span key={index}>
          <span>{other.name}</span>
          <strong>
            {formatTrimmedQuantity(other.quantity, format)}
            {phone && row.unitCode ? ` ${unitName(intl, row.unitCode)}` : ''}
          </strong>
        </span>
      ))}
    </span>
  )
}

/** What the column cannot say: that it is still loading, that a warehouse is needed, or what the line asks for. */
export function StockNote({ column }: { column: NonNullable<StockColumn> }) {
  const intl = useIntl()
  const format = useDisplayFormat()

  if (column.noWarehouse) return <p className="stock-note">{intl.formatMessage(message('pickStock.noWarehouse'))}</p>
  if (column.loading) {
    return (
      <p className="stock-note" role="status">
        {intl.formatMessage(message('pickStock.loading'))}
      </p>
    )
  }
  if (column.short && column.needed) {
    return (
      <p className="stock-note">
        {intl.formatMessage(message('pickStock.onLine'), { n: formatTrimmedQuantity(column.needed, format) })}
      </p>
    )
  }
  return null
}

/** → on the highlighted row opens its warehouses, but only with the caret at the end: elsewhere it moves in the text. */
export function opensByArrow(key: string, box: HTMLInputElement) {
  return key === 'ArrowRight' && box.selectionStart === box.value.length && box.selectionEnd === box.value.length
}
