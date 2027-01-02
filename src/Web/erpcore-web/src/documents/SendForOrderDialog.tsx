import { useEffect, useLayoutEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, onlyWarehouse, ownWarehouses } from '../auth/session'
import { unitName } from '../catalog/unitName'
import { ProblemText } from '../components/ProblemText'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatTrimmedQuantity, trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { useWarehouses } from '../inventory/useWarehouses'
import { addDecimals } from '../journal/decimal'
import { ProblemError, oneShort } from '../metadata/api'
import { normalizeDecimal } from '../metadata/fields'
import { useRecordSummaries } from '../metadata/useRecordNames'
import type { ActionKeys } from '../sales/actionKeys'
import { inStock, isPositive, rowKey, sendForOrder, sourceStock, type SendLine, type SendRow } from '../sales/orderSend'
import { NO_SERIES, takenElsewhere, type SeriesValue } from '../series/series'
import { SeriesField } from '../series/SeriesField'
import { SeriesText } from '../series/SeriesText'
import { useSeries } from '../series/useSeries'
import { getInventorySettings } from '../settings/api'
import { useCompanyToday } from '../today'
import { DecimalInput } from './DecimalInput'
import { DocumentDialog } from './DocumentDialog'
import { useFailureText } from './useFailureText'
import { unstorable } from './storable'

type Props = {
  order: { id: string; warehouseId?: string | null }
  /** The order's goods, as they were when the window opened. */
  rows: readonly SendRow[]
  keys: ActionKeys
  /** The order's goods read again, after the server said they are not what is on screen. */
  reread: () => Promise<readonly SendRow[] | null>
  onSent: (documentId: string) => void
  onClose: () => void
  /** What is listed under "nothing is left": the order's transfers, where the caller knows them. */
  sent?: ReactNode
}

/** The typed quantity as sent (`2,5` → `2.5`, `4.` → `4`); null when it is not a number above zero. */
function quantityOf(typed: string): string | null {
  const wire = normalizeDecimal(typed.trim()).replace(/^\./, '0.').replace(/\.$/, '')
  return /^\d+(\.\d+)?$/.test(wire) && isPositive(wire) ? wire : null
}

const over = (quantity: string, left: string) => addDecimals([left, `-${quantity}`])?.startsWith('-') === true

/** The server says the order is not what is on screen: it is read again and the user checks the quantities. */
const CHANGED = ['sales.order_quantity_exceeded', 'sales.order_nothing_left']

/**
 * "Warehouse transfer" from a customer order: the warehouse the goods leave (the order's shop is where they go), and which goods
 * and how much of each; all that is left, unless unticked or typed otherwise.
 */
export function SendForOrderDialog({ order, rows: opened, keys, reread, onSent, onClose, sent }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const form = useRef<HTMLFormElement>(null)
  const { user } = useAuth()
  const warehouses = useWarehouses()
  const today = useCompanyToday()
  const [rows, setRows] = useState(opened)
  const [chosen, setChosen] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  /** How often "Send" was refused. */
  const [refusals, setRefusals] = useState(0)
  const [typed, setTyped] = useState<Readonly<Record<string, string>>>({})
  const [cleared, setCleared] = useState<ReadonlySet<string>>(new Set())
  const [wrong, setWrong] = useState<Readonly<Record<string, string>>>({})
  const [picked, setPicked] = useState<Readonly<Record<string, SeriesValue>>>({})
  const [unchosen, setUnchosen] = useState<ReadonlySet<string>>(new Set())
  /** Set once the order turned out to have changed: what a cut quantity was. */
  const [changed, setChanged] = useState<Readonly<Record<string, string>> | null>(null)
  // Whether goods are on the way until the shop takes them in; null while not known, or for a member who may not read it.
  const [twoStep, setTwoStep] = useState<boolean | null>(null)
  const [stock, setStock] = useState<{ from: string; rows: Awaited<ReturnType<typeof sourceStock>> } | null>(null)
  const productIds = rows.map((row) => row.productId)
  const products = useRecordSummaries('product', productIds)
  const { book } = useSeries(productIds)

  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const figure = (quantity: string) => formatTrimmedQuantity(quantity, format)

  const shop = order.warehouseId
  const sources = ownWarehouses(user, warehouses).filter((warehouse) => warehouse.isActive && warehouse.id !== shop)
  // One source to choose from is chosen: the member's one warehouse, or the company's only one that is not a shop.
  const stores = sources.filter((warehouse) => warehouse.kind === 'warehouse')
  const usual = sources.find((warehouse) => warehouse.id === onlyWarehouse(user)) ?? (stores.length === 1 ? stores[0] : undefined)
  const from = chosen || (usual ?? (sources.length === 1 ? sources[0] : undefined))?.id || ''
  const warehouseName = (id: string) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? t('sales.missing')

  const maySetting = can(user, 'inventory.settings.manage')
  useEffect(() => {
    if (!maySetting) return
    const abort = new AbortController()
    getInventorySettings(abort.signal).then(
      (settings) => !abort.signal.aborted && setTwoStep(settings.requireTransferReceipt),
      () => undefined,
    )
    return () => abort.abort()
  }, [maySetting])

  // Read again with the source, and with the goods after the order changed.
  const wanted = [...new Set(productIds)].join(',')
  const mayStock = can(user, 'inventory.read')
  useEffect(() => {
    if (!from || !wanted || !mayStock) return
    const abort = new AbortController()
    sourceStock(from, wanted.split(','), abort.signal).then(
      (found) => !abort.signal.aborted && setStock({ from, rows: found }),
      // Without the figures the column stays "—"; the server still refuses what is not there.
      () => !abort.signal.aborted && setStock(null),
    )
    return () => abort.abort()
  }, [from, wanted, mayStock, changed])

  // The first line that is wrong gets the focus: once for each refusal, never while a line is being corrected, and in the
  // same commit that shows the refusal, so that what is clicked on it next is not undone.
  useLayoutEffect(() => {
    if (refusals > 0) form.current?.querySelector<HTMLInputElement>('input[aria-invalid="true"]')?.focus()
  }, [refusals])

  const title = t('nav.item.transfer')
  const closing = (words: MessageKey, extra?: ReactNode) => (
    <DocumentDialog title={title} onClose={onClose}>
      <p role="status">{t(words)}</p>
      {extra}
      <div className="modal-actions">
        <button type="button" className="journal-button" onClick={onClose}>
          {t('form.close')}
          <kbd aria-hidden="true">Esc</kbd>
        </button>
      </div>
    </DocumentDialog>
  )

  if (!shop) return closing('refusal.sales.order_no_warehouse')
  const sendable = rows.filter((row) => isPositive(row.leftToSend))
  if (sendable.length === 0) return closing('order.send.done', sent)

  const send = (row: SendRow) => typed[rowKey(row)] ?? trimZeros(row.leftToSend)
  /** The series a row sends: the order's own, else the one chosen here. '' for none. */
  const seriesId = (row: SendRow) => row.characteristicId ?? picked[rowKey(row)]?.id ?? ''
  const nameOf = (row: SendRow) => row.productName || products[row.productId]?.name || t('sales.missing')
  const stockOf = (row: SendRow) => {
    if (stock?.from !== from) return null
    const series = book.get(row.productId) ? seriesId(row) : ''
    if (book.get(row.productId) && !series) return null
    return inStock(stock.rows.get(row.productId), series)
  }
  const action = t(twoStep === false ? 'order.send.move' : 'order.send.send')

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    setError(null)
    setWrong({})
    setChanged(null)
    if (!from) {
      setError({ text: t('form.required', { fields: t('posting.from') }) })
      return
    }
    const ticked = sendable.filter((row) => !cleared.has(rowKey(row)))
    if (ticked.length === 0) {
      setError({ text: t('order.send.nothing') })
      return
    }
    const lines: SendLine[] = []
    const mistakes: Record<string, string> = {}
    const bare = new Set<string>()
    for (const row of ticked) {
      const key = rowKey(row)
      const quantity = quantityOf(send(row))
      if (quantity === null) mistakes[key] = t('order.sell.zero')
      else if (unstorable(quantity) === 'fine') mistakes[key] = t('order.sell.decimals')
      else if (over(quantity, row.leftToSend)) mistakes[key] = t('order.send.above', { quantity: figure(row.leftToSend) })
      else {
        const kept = book.get(row.productId)
        const id = seriesId(row)
        if (kept && !id) bare.add(key)
        // A product the company keeps by no series sends none, also where the order still names one.
        lines.push({ productId: row.productId, quantity, ...(kept !== null && id ? { characteristicId: id } : {}) })
      }
    }
    setUnchosen(bare)
    if (Object.keys(mistakes).length > 0 || bare.size > 0) {
      setWrong(mistakes)
      setRefusals((count) => count + 1)
      return
    }
    const body = { fromWarehouseId: from, lines }
    setBusy(true)
    try {
      const made = await keys.run(`send:${order.id}:${JSON.stringify(body)}`, (key) => sendForOrder(order.id, body, key))
      onSent(made.documentId)
    } catch (cause) {
      await refused(cause, ticked)
      setBusy(false)
      setRefusals((count) => count + 1)
    }
  }

  async function refused(cause: unknown, asked: readonly SendRow[]) {
    const failed = (goods?: string) => {
      const said = reason(cause)
      const named = goods ? { ...said, text: t('lineRefusal.named', { product: goods, reason: said.text }) } : said
      setError(inSentence(named, (text) => t('order.send.failed', { reason: text })))
    }
    if (!(cause instanceof ProblemError)) return failed()
    if (cause.code !== undefined && CHANGED.includes(cause.code)) {
      const now = await reread().catch(() => null)
      if (!now) return failed()
      // A box nobody typed in follows what is left now; one that asks for more than that is cut, and that is said.
      const held: Record<string, string> = {}
      const was: Record<string, string> = {}
      for (const row of now) {
        const key = rowKey(row)
        const entered = typed[key]
        if (entered === undefined) continue
        const quantity = quantityOf(entered)
        if (quantity !== null && over(quantity, row.leftToSend)) was[key] = quantity
        else held[key] = entered
      }
      setTyped(held)
      setRows(now)
      setChanged(was)
      return
    }
    const { shortage } = cause
    const short = (shortage?.all ?? (shortage ? [shortage] : [])).flatMap((one) => {
      const holds = (row: (typeof asked)[number]) =>
        row.productId === one.productId && (!one.characteristicId || seriesId(row) === one.characteristicId)
      const at = one.line === undefined ? undefined : asked[one.line]
      const row = at && holds(at) ? at : asked.find(holds)
      return row ? [[rowKey(row), reason(oneShort(cause, one)).text] as const] : []
    })
    if (short.length > 0) {
      // Each said under its own line, which names the goods and the figures (decision 174).
      setWrong(Object.fromEntries(short))
      return
    }
    const at = Object.keys(cause.errors)
      .map((pointer) => /^\/lines\/(\d+)\//.exec(pointer)?.[1])
      .find((index) => index !== undefined)
    const line = at === undefined ? undefined : asked[Number(at)]
    if (line) setWrong({ [rowKey(line)]: reason(cause).text })
    failed(line && nameOf(line))
  }

  const allTicked = sendable.every((row) => !cleared.has(rowKey(row)))
  const tick = (ids: readonly string[], on: boolean) =>
    setCleared((current) => {
      const next = new Set(current)
      for (const id of ids) {
        if (on) next.delete(id)
        else next.add(id)
      }
      return next
    })

  return (
    <DocumentDialog title={title} onClose={onClose} className="order-lines-window">
      <form ref={form} noValidate onSubmit={(event) => void submit(event)}>
        {changed && (
          <div role="alert" className="state-locked sell-changed">
            <p>{t('order.send.changed', { button: action })}</p>
          </div>
        )}
        <fieldset disabled={busy}>
          <div className="dialog-fields">
            <label>
              {t('posting.from')}
              <select
                value={from}
                onChange={(event) => {
                  setChosen(event.target.value)
                  setWrong({})
                  setError(null)
                }}
              >
                <option value="">{t('form.select.warehouse')}</option>
                {sources.map((warehouse) => (
                  <option key={warehouse.id} value={warehouse.id}>
                    {warehouse.name}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('posting.to')}
              <input type="text" readOnly value={warehouseName(shop)} />
            </label>
            <label>
              {t('journal.column.date')}
              <input type="text" readOnly value={today ? formatDate(today, format) : ''} />
            </label>
          </div>
          {/* On a phone each row is a card. */}
          <table className="sell-lines send-lines">
            <thead>
              <tr>
                <th scope="col" className="sell-tick">
                  <label>
                    <input
                      type="checkbox"
                      checked={allTicked}
                      onChange={(event) => tick(sendable.map(rowKey), event.target.checked)}
                    />
                    <span>{t('order.sell.all')}</span>
                  </label>
                </th>
                <th scope="col">{t('form.line.product')}</th>
                <th scope="col" className="amount">
                  {t('order.sell.col.ordered')}
                </th>
                <th scope="col" className="amount">
                  {t('order.send.col.moved')}
                </th>
                <th scope="col" className="amount">
                  {t('order.send.col.transit')}
                </th>
                <th scope="col" className="amount">
                  {t('order.send.col.left')}
                </th>
                <th scope="col" className="amount">
                  {t('order.send.col.stock')}
                </th>
                <th scope="col">{t('order.send.col.now')}</th>
              </tr>
            </thead>
            {rows.map((row, position) => {
              const key = rowKey(row)
              const open = isPositive(row.leftToSend)
              const ticked = open && !cleared.has(key)
              const was = changed?.[key]
              const note = wrong[key]
              const noteId = `send-note-${key}`
              const code = products[row.productId]?.code
              const unit = products[row.productId]?.unit
              const series = book.get(row.productId)
              const held = stockOf(row)
              return (
                <tbody key={key} data-closed={open ? undefined : true} data-refused={note !== undefined || undefined}>
                  <tr>
                    <td className="sell-tick">
                      {open && (
                        <input
                          type="checkbox"
                          aria-label={t('order.send.pick', { product: nameOf(row) })}
                          checked={ticked}
                          onChange={(event) => {
                            tick([key], event.target.checked)
                            setWrong({})
                          }}
                        />
                      )}
                    </td>
                    <td className="sell-product">
                      {/* The rows are goods by product and series, not the order's lines, so the window numbers its own. */}
                      <span className="sell-number">{position + 1}.</span>
                      <span>{nameOf(row)}</span>
                      {code && <span className="muted">{code}</span>}
                      {row.characteristicId
                        ? row.characteristic && <SeriesText name={row.characteristic} />
                        : open &&
                          series && (
                            <SeriesField
                              series={series}
                              mode="pick"
                              warehouseId={from}
                              unit={unit || undefined}
                              value={picked[key] ?? NO_SERIES}
                              needed={send(row)}
                              // An unticked row takes nothing.
                              taken={takenElsewhere(
                                rows.map((one) => ({
                                  productId: one.productId,
                                  seriesId: isPositive(one.leftToSend) && !cleared.has(rowKey(one)) ? seriesId(one) : undefined,
                                  quantity: send(one),
                                })),
                                position,
                              )}
                              ariaLabel={`${t('series.label')}: ${nameOf(row)}`}
                              disabled={busy}
                              note={ticked && unchosen.has(key) && !seriesId(row) ? t('series.missing') : null}
                              onChange={(value) => {
                                setPicked((current) => ({ ...current, [key]: value }))
                                setWrong({})
                              }}
                            />
                          )}
                    </td>
                    <td className="amount sell-figure send-first" data-label={t('order.sell.col.ordered')}>
                      {figure(row.quantity)}
                    </td>
                    <td className="amount sell-figure" data-label={t('order.send.col.moved')}>
                      {figure(row.moved)}
                    </td>
                    <td className="amount sell-figure" data-label={t('order.send.col.transit')}>
                      {figure(row.inTransit)}
                    </td>
                    <td className="amount sell-figure send-first" data-label={t('order.send.col.left')}>
                      {figure(row.leftToSend)}
                    </td>
                    <td className="amount sell-figure" data-label={t('order.send.col.stock')}>
                      {held === null ? t('sales.missing') : figure(held)}
                    </td>
                    <td className="sell-now" data-label={t('order.send.col.now')}>
                      {open ? (
                        <span className="sell-entry">
                          <DecimalInput
                            label={t('order.send.quantity', { product: nameOf(row) })}
                            value={send(row)}
                            invalid={note !== undefined}
                            disabled={busy}
                            describedBy={note !== undefined || was !== undefined ? noteId : undefined}
                            show={figure}
                            onChange={(value) => {
                              setTyped((current) => ({ ...current, [key]: value }))
                              setWrong({})
                            }}
                          />
                          <span>{unit ? unitName(intl, unit) : ''}</span>
                        </span>
                      ) : (
                        t('sales.missing')
                      )}
                    </td>
                  </tr>
                  {(note !== undefined || was !== undefined) && (
                    <tr className="sell-note">
                      <td />
                      <td colSpan={7} id={noteId}>
                        {note !== undefined ? (
                          <span className="error">{note}</span>
                        ) : (
                          <span className="muted">{t('order.sell.was', { quantity: figure(was!) })}</span>
                        )}
                      </td>
                    </tr>
                  )}
                </tbody>
              )
            })}
          </table>
          <p className="dialog-note under">{t('order.send.leftHint')}</p>
          <p>
            {twoStep === null
              ? t('order.send.final')
              : twoStep
                ? t('order.send.onWay', { from: from ? warehouseName(from) : t('sales.missing') })
                : t('order.send.atOnce')}
          </p>
        </fieldset>
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <button type="submit" className="journal-button" disabled={busy}>
            {action}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {t('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
