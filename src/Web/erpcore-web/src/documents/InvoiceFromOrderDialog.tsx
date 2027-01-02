import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { unitName } from '../catalog/unitName'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney, formatTrimmedQuantity, trimZeros } from '../i18n/format'
import { addDecimals } from '../journal/decimal'
import { onePrice, priceLines, ProblemError, type PriceFacts } from '../metadata/api'
import { normalizeDecimal } from '../metadata/fields'
import { useRecordSummaries } from '../metadata/useRecordNames'
import type { ActionKeys } from '../sales/actionKeys'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { getOrder, invoiceOrder, type OrderDetail, type OrderInvoice, type OrderLine, type SellLine } from '../sales/orders'
import { NO_SERIES, takenElsewhere, type SeriesValue } from '../series/series'
import { SeriesField } from '../series/SeriesField'
import { useSeries } from '../series/useSeries'
import { getCompany } from '../settings/api'
import { DecimalInput } from './DecimalInput'
import { DocumentDialog } from './DocumentDialog'
import { seriesOfLine, showTyped } from './draft'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { useFailureText } from './useFailureText'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { invoiceState } from './orderInvoices'
import { WarehouseSelect } from './WarehouseSelect'
import { useAuth } from '../auth/AuthProvider'
import { can, onlyWarehouse } from '../auth/session'
import { NOBODY, SellSums } from './SellSums'
import { unstorable } from './storable'
import { above, useOrderMoney } from './useOrderMoney'

type Props = {
  /** The order as it is on screen: one changed elsewhere since is not invoiced unseen (decision 122). */
  order: OrderDetail
  keys: ActionKeys
  /** Opens an invoice: the new draft, or one the window names. */
  onOpenInvoice: (invoiceId: string) => void
  /** The order read again after the server refused what was asked: the window and the form show what it holds now. */
  onReread: (order: OrderDetail) => void
  onClose: () => void
}

/** Refusals that say the order on screen is out of date: it is read again and the user checks the quantities. */
const CHANGED = ['sales.stale_version', 'sales.order_quantity_exceeded']

/** Nothing: an empty box, or zero written any way. */
const none = (quantity: string) => /^0*(\.0*)?$/.test(quantity)

const openOf = (line: OrderLine) => line.openQuantity ?? line.quantity

const difference = (from: string, take: string) => addDecimals([from, `-${take}`])

/** The same goods at the same price and discount. */
const alike = (a: OrderLine, b: OrderLine) =>
  a.productId === b.productId &&
  trimZeros(a.unitPrice) === trimZeros(b.unitPrice) &&
  trimZeros(a.discountPercent) === trimZeros(b.discountPercent)

/** The typed quantity as sent (`2,5` → `2.5`, `4.` → `4`, `.5` → `0.5`); null when it is not a number above zero. */
function quantityOf(typed: string): string | null {
  const wire = normalizeDecimal(typed.trim()).replace(/^\./, '0.').replace(/\.$/, '')
  return /^\d+(\.\d+)?$/.test(wire) && !none(wire) ? wire : null
}

/** The set without, or with, these ids. */
function toggled(set: ReadonlySet<string>, ids: readonly string[], add: boolean): ReadonlySet<string> {
  const next = new Set(set)
  for (const id of ids) {
    if (add) next.add(id)
    else next.delete(id)
  }
  return next
}

function without<T>(record: Readonly<Record<string, T>>, id: string): Readonly<Record<string, T>> {
  if (!(id in record)) return record
  const next = { ...record }
  delete next[id]
  return next
}

/**
 * "Əsasında yarat → Satış qaiməsi" ("Sell"): the warehouse (the order's, when it has one), the invoice's date, and which lines
 * go to this invoice and how much of each; every line with something left, all of it, unless unticked or typed otherwise. A price
 * or discount is never sent: the invoice takes the order's. On an order with money taken in advance a line whose price went down
 * may be sold at today's price instead, which the server finds (decision 85).
 */
export function InvoiceFromOrderDialog({ order, keys, onOpenInvoice, onReread, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const form = useRef<HTMLFormElement>(null)
  const [warehouses, setWarehouses] = useState<WarehouseName[]>([])
  const [currency, setCurrency] = useState('')
  const { user } = useAuth()
  const [warehouseId, setWarehouseId] = useState(() => order.warehouseId || onlyWarehouse(user))
  const [issueDate, setIssueDate] = useState('')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setIssueDate((typed) => typed || today)))
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  /** How often "Create" was refused. */
  const [refusals, setRefusals] = useState(0)
  // Only what was typed over, or held when the order was read again, is kept.
  const [typed, setTyped] = useState<Readonly<Record<string, string>>>({})
  const [cleared, setCleared] = useState<ReadonlySet<string>>(new Set())
  /** What is wrong with a line, said under it. */
  const [wrong, setWrong] = useState<Readonly<Record<string, string>>>({})
  /** The lines the last refusal pointed at without words of their own. */
  const [refusedLines, setRefusedLines] = useState<ReadonlySet<string>>(new Set())
  /** The line behind each line the last refusal lists, in the order of the list. */
  const [listed, setListed] = useState<readonly (string | undefined)[]>([])
  /** Set once the order turned out to have changed: the invoices made meanwhile, and what a cut quantity was. */
  const [changed, setChanged] = useState<{
    made: OrderInvoice[]
    was: Readonly<Record<string, string>>
    replaced: boolean
  } | null>(null)
  const [soldOut, setSoldOut] = useState(false)
  // A series chosen here in place of the order line's, or for a line ordered before its product was kept by series.
  const [picked, setPicked] = useState<Readonly<Record<string, SeriesValue>>>({})
  /** The lines the sale was asked for without the series they need. */
  const [unchosen, setUnchosen] = useState<ReadonlySet<string>>(new Set())
  const { book } = useSeries(order.lines.map((line) => line.productId))
  /** The lines to sell at today's price; every other line keeps the order's. */
  const [atToday, setAtToday] = useState<ReadonlySet<string>>(new Set())
  /** The line whose price at today's turned out not to be lower any more. */
  const [dearer, setDearer] = useState<ReadonlySet<string>>(new Set())
  // Money may have been taken since the order on screen was read, and with it today's prices are offered.
  const [fresh, setFresh] = useState<OrderDetail | null>(null)
  const { money } = useOrderMoney(order.id, can(user, 'payments.read'), String(order.version))

  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const lines = order.lines.map((line) => ({ ...line, open: openOf(line), sellable: !none(openOf(line)) }))
  const sellable = lines.filter((line) => line.sellable)
  const sell = (line: { id: string; open: string }) => typed[line.id] ?? trimZeros(line.open)
  const seriesOf = (line: OrderLine) => picked[line.id] ?? seriesOfLine(line).series ?? NO_SERIES
  const products = useRecordSummaries(
    'product',
    order.lines.map((line) => line.productId),
  )
  const nameOf = (line: OrderLine) => line.productName || products[line.productId]?.name || String(line.lineNo)
  const figure = (quantity: string) => formatTrimmedQuantity(quantity, format)
  const todayOf = (id: string) => (fresh ?? order).lines.find((line) => line.id === id)?.todayPrice ?? null
  /** Today's price, when this line is to be sold at it. */
  const chosen = (line: OrderLine) => (atToday.has(line.id) ? todayOf(line.id) : null)
  // Money taken and not all given back keeps the order's prices, also once invoices used it up.
  const deposit =
    sellable.some((line) => todayOf(line.id) !== null) ||
    (money !== null && above(addDecimals(money.rows.map((row) => row.amount)) ?? ''))
  const ticks = sellable.filter((line) => !cleared.has(line.id))
  const amounts = ticks.map((line) => ({ line, quantity: quantityOf(sell(line)) }))
  // What the server is asked to price for the sums under the table; none while a ticked quantity cannot be sold.
  const sold =
    deposit && money && issueDate && ticks.length > 0 && amounts.every(({ line, quantity }) => quantity !== null && !difference(line.open, quantity)?.startsWith('-'))
      ? {
          customerId: NOBODY,
          warehouseId: warehouseId || NOBODY,
          issueDate,
          saleDate: issueDate,
          dueDate: null,
          exemptionBasis: null,
          lines: amounts.map(({ line, quantity }) => {
            const today = chosen(line)
            const { id } = seriesOf(line)
            return {
              productId: line.productId,
              quantity: quantity!,
              unitPrice: today ?? line.unitPrice,
              discountPercent: today ? '0' : line.discountPercent,
              ...(book.get(line.productId) && id ? { characteristicId: id } : {}),
            }
          }),
        }
      : null

  useEffect(() => {
    const abort = new AbortController()
    // Without the answer the prices of the order on screen stand; the server checks what is chosen.
    getOrder(order.id, abort.signal).then(
      (now) => !abort.signal.aborted && setFresh(now),
      () => undefined,
    )
    return () => abort.abort()
  }, [order.id, order.version])
  /** A unit price in the company's money format, unless that would round it: a price is shown as it is. */
  const priced = (wire: string) => {
    const value = trimZeros(wire)
    const { decimals } = format.money
    const rounds = decimals !== 'auto' && (value.split('.')[1]?.length ?? 0) > decimals
    return currency && !rounds ? formatMoney(value, currency, format) : showTyped(value, format)
  }

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      (cause: unknown) => !abort.signal.aborted && setError(reason(cause)),
    )
    // Without the currency a price is shown as a plain number.
    getCompany(abort.signal).then(
      (company) => !abort.signal.aborted && setCurrency(company.baseCurrency),
      () => undefined,
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // The first line that is wrong gets the focus: once for each refusal, never while a line is being corrected, and in the
  // same commit that shows the refusal, so that what is clicked on it next is not undone.
  useLayoutEffect(() => {
    if (refusals > 0) form.current?.querySelector<HTMLInputElement>('input[aria-invalid="true"]')?.focus()
  }, [refusals])

  /** Shows the order as it is now: ticks and quantities stay, a quantity above what is left is cut and said. */
  function reread(now: OrderDetail) {
    const held: Record<string, string> = {}
    const was: Record<string, string> = {}
    const unticked = new Set<string>()
    const kept = new Set<string>()
    const today = new Set<string>()
    let replaced = false
    // Saving an order gives its lines new ids: an old line is then the next one alike, in table order.
    const renamed = lines.filter((shown) => !now.lines.some((line) => line.id === shown.id))
    for (const line of now.lines) {
      let before = lines.find((shown) => shown.id === line.id)
      if (!before) {
        const at = renamed.findIndex((shown) => alike(shown, line))
        if (at >= 0) [before] = renamed.splice(at, 1)
      }
      const open = openOf(line)
      if (!before) {
        // No old line matches: it starts as on opening, ticked, and that is said.
        if (!none(open)) replaced = true
        continue
      }
      kept.add(before.id)
      if (atToday.has(before.id)) today.add(line.id)
      if (!before.sellable) {
        // Open again since the window was opened: not ticked by itself either.
        if (!none(open)) unticked.add(line.id)
        continue
      }
      // A box nobody typed in is not held: it follows what is open now.
      const entered = typed[before.id]
      const quantity = entered === undefined ? null : quantityOf(entered)
      const over = quantity !== null && difference(open, quantity)?.startsWith('-')
      if (entered !== undefined) held[line.id] = over ? trimZeros(open) : entered
      if (cleared.has(before.id)) unticked.add(line.id)
      else if (over) was[line.id] = quantity
    }
    // A choice made on a line that is gone is said, not silently dropped.
    if (sellable.some((line) => !kept.has(line.id) && (cleared.has(line.id) || typed[line.id] !== undefined))) replaced = true
    const known = new Set((order.invoices ?? []).map((invoice) => invoice.id))
    setTyped(held)
    setCleared(unticked)
    setAtToday(today)
    setFresh(now)
    const made = (now.invoices ?? []).filter((invoice) => !known.has(invoice.id) && !invoice.markedForDeletion)
    setChanged({ made, was, replaced })
  }

  async function create(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    setError(null)
    setWrong({})
    setRefusedLines(new Set())
    setListed([])
    setChanged(null)
    setDearer(new Set())
    if (!warehouseId || !issueDate) {
      // Only what is lacking is named, and the cursor goes to it (decision 174).
      const box = (event.currentTarget as HTMLFormElement).querySelector<HTMLInputElement>(
        warehouseId ? '.dialog-fields input[type="date"]' : '.dialog-fields input',
      )
      box?.focus()
      setError({
        text: t(
          warehouseId ? 'order.invoice.incomplete.date' : issueDate ? 'order.invoice.incomplete.warehouse' : 'order.invoice.incomplete',
        ),
      })
      return
    }
    const ticked = sellable.filter((line) => !cleared.has(line.id))
    if (ticked.length === 0) {
      setError({ text: t('order.sell.nothing') })
      return
    }
    const named: SellLine[] = []
    const mistakes: Record<string, string> = {}
    const bare = new Set<string>()
    for (const line of ticked) {
      const quantity = quantityOf(sell(line))
      if (quantity === null) mistakes[line.id] = t('order.sell.zero')
      else if (unstorable(quantity) === 'fine') mistakes[line.id] = t('order.sell.decimals')
      else if (difference(line.open, quantity)?.startsWith('-')) mistakes[line.id] = t('order.sell.above', { quantity: figure(line.open) })
      else {
        const kept = book.get(line.productId)
        const { id } = seriesOf(line)
        if (kept && !id) bare.add(line.id)
        // A product known to be kept by no series sends none; while that is not known, the order line's own goes.
        named.push({
          orderLineId: line.id,
          quantity,
          ...(kept && id ? { characteristicId: id } : {}),
          ...(chosen(line) !== null ? { useTodayPrice: true } : {}),
        })
      }
    }
    setUnchosen(bare)
    if (Object.keys(mistakes).length > 0 || bare.size > 0) {
      setWrong(mistakes)
      setRefusals((count) => count + 1)
      return
    }
    // The lines are always named: what another sale took since is refused, not quietly sold short.
    const body = { issueDate, warehouseId, version: order.version, lines: named }
    setBusy(true)
    try {
      const invoice = await keys.run(`invoice:${order.id}:${JSON.stringify(body)}`, (key) => invoiceOrder(order.id, body, key))
      onOpenInvoice(invoice.id)
    } catch (cause) {
      await refused(cause, named)
      setBusy(false)
      setRefusals((count) => count + 1)
    }
  }

  const belowFloor = (price: PriceFacts) =>
    price.code === 'sales.price_below_minimum'
      ? t('refusalFacts.sales.price_below_minimum.sell', { productName: price.productName, lowestPrice: priced(price.lowestPrice) })
      : null

  async function refused(cause: unknown, sent: readonly { orderLineId: string }[]) {
    const failed = (said: Said) => setError(inSentence(said, (text) => t('order.invoice.failed', { reason: text })))
    if (!(cause instanceof ProblemError)) return failed(reason(cause))
    if (cause.code === 'sales.order_already_invoiced') {
      const now = await getOrder(order.id).catch(() => null)
      if (now) onReread(now)
      setSoldOut(true)
      return
    }
    const pointed = Object.keys(cause.errors).flatMap((pointer) => sent[Number(/^\/lines\/(\d+)\//.exec(pointer)?.[1])]?.orderLineId ?? [])
    const line = pointed[0]
    if (cause.code !== undefined && CHANGED.includes(cause.code)) {
      const now = await getOrder(order.id).catch(() => null)
      if (now) {
        reread(now)
        onReread(now)
        return
      }
    }
    if (cause.code === 'sales.today_price_not_lower' && line !== undefined) {
      // Every line whose offer is gone, not only the first (decision 174).
      const gone = Object.keys(cause.errors).flatMap((pointer) => {
        const index = /^\/lines\/(\d+)\/useTodayPrice$/.exec(pointer)?.[1]
        const id = index === undefined ? undefined : sent[Number(index)]?.orderLineId
        return id === undefined ? [] : [id]
      })
      const now = await getOrder(order.id).catch(() => null)
      if (now) {
        setFresh(now)
        onReread(now)
        setAtToday((current) => toggled(current, gone, false))
        setDearer(new Set(gone))
        return
      }
    }
    // The goods name each line, and a click goes to it (decision 174).
    const several = priceLines(cause)
    if (several) {
      setRefusedLines(new Set(pointed))
      setListed(several.map((one) => sent[one.line]?.orderLineId))
      return failed({ ...reason(cause), items: several.map(({ price }) => belowFloor(price) ?? reason(onePrice(cause, price)).text) })
    }
    if (cause.price?.code === 'sales.price_below_minimum' && line !== undefined) {
      setWrong({ [line]: belowFloor(cause.price)! })
      // The line says which and how low; the window's line says only why nothing was made.
      return failed({ ...reason(cause), text: t('refusal.sales.price_below_minimum') })
    }
    // Every wrong line is marked at once, and a listed one is gone to by a click (decision 174).
    setRefusedLines(new Set(pointed))
    setListed(cause.shortage?.all?.map((short) => (short.line === undefined ? undefined : sent[short.line]?.orderLineId)) ?? [])
    const said = reason(cause)
    // The server counts lines of the request, which are not the window's, so the goods name the line (decision 174).
    const refusedRow = lines.find((shown) => shown.id === line)
    // Several short lines are listed, each naming its own goods.
    failed(
      refusedRow && !cause.shortage?.all
        ? { ...said, text: t('lineRefusal.named', { product: nameOf(refusedRow), reason: said.text }) }
        : said,
    )
  }

  /** A click on a listed line goes to its quantity. */
  function goToLine(index: number) {
    form.current?.querySelector<HTMLInputElement>(`tbody[data-line="${listed[index]}"] .sell-now input`)?.focus()
  }

  const title = t('order.invoice.title')
  const invoiceName = (invoice: OrderInvoice) => `${t('sales.kind.invoice')} ${invoice.number ?? t('sales.status.draft')}`
  const invoiceLink = (invoice: OrderInvoice) => (
    <button type="button" className="link-button" onClick={() => onOpenInvoice(invoice.id)}>
      {invoiceName(invoice)}
    </button>
  )

  if (soldOut || sellable.length === 0) {
    const sold = (order.invoices ?? []).filter((invoice) => !invoice.markedForDeletion)
    return (
      <DocumentDialog title={title} onClose={onClose}>
        <p role="status">{t('order.sell.done')}</p>
        <ul className="sell-invoices">
          {sold.map((invoice) => (
            <li key={invoice.id}>
              {invoiceLink(invoice)} · {formatDate(invoice.issueDate, format)} · {t(invoiceState(invoice))}
            </li>
          ))}
        </ul>
        <div className="modal-actions">
          <button type="button" className="journal-button" onClick={onClose}>
            {t('form.close')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </DocumentDialog>
    )
  }

  const allTicked = sellable.every((line) => !cleared.has(line.id))

  return (
    <DocumentDialog title={title} onClose={onClose} className="order-lines-window">
      <form ref={form} onSubmit={(event) => void create(event)}>
        {changed && (
          <div role="alert" className="state-locked sell-changed">
            <p>{t('order.sell.changed')}</p>
            {changed.replaced && <p>{t('order.sell.replaced')}</p>}
            {changed.made.map((invoice) => (
              <p key={invoice.id}>
                {invoiceLink(invoice)} · {formatDate(invoice.issueDate, format)}
              </p>
            ))}
          </div>
        )}
        {/* Nothing is changed while the invoice is being made. */}
        <fieldset disabled={busy}>
          <div className="dialog-fields">
            <label>
              {t('form.field.warehouse')}
              <WarehouseSelect
                ariaLabel={t('form.field.warehouse')}
                value={warehouseId}
                label={warehouses.find((warehouse) => warehouse.id === warehouseId)?.name ?? t('order.warehouse.unlisted')}
                disabled={busy}
                activeOnly
                inputProps={{ placeholder: t('form.select.warehouse') }}
                onChange={(id, name) => {
                  if (id) setWarehouses((list) => (list.some((w) => w.id === id) ? list : [...list, { id, name }]))
                  setWarehouseId(id)
                }}
              />
            </label>
            <label>
              {t('form.field.issueDate')}
              <input type="date" {...ownDay} value={issueDate} onChange={(event) => setIssueDate(event.target.value)} />
            </label>
          </div>
          {deposit && <p className="dialog-note sell-deposit">{t('order.sell.deposit')}</p>}
          {/* On a phone each line is a card. */}
          <table className="sell-lines">
            <thead>
              <tr>
                <th scope="col" className="sell-tick">
                  <label>
                    <input
                      type="checkbox"
                      checked={allTicked}
                      onChange={(event) =>
                        setCleared(
                          toggled(
                            cleared,
                            sellable.map((line) => line.id),
                            !event.target.checked,
                          ),
                        )
                      }
                    />
                    <span>{t('order.sell.all')}</span>
                  </label>
                </th>
                <th scope="col">{t('form.line.product')}</th>
                <th scope="col" className="amount sell-price">
                  {t('form.line.price')}
                </th>
                <th scope="col" className="amount">
                  {t('order.sell.col.ordered')}
                </th>
                <th scope="col" className="amount">
                  {t('order.sell.col.sold')}
                </th>
                <th scope="col" className="amount">
                  {t('order.sell.col.open')}
                </th>
                <th scope="col">{t('order.sell.col.now')}</th>
              </tr>
            </thead>
            {lines.map((line, position) => {
              const ticked = line.sellable && !cleared.has(line.id)
              const was = changed?.was[line.id]
              const note = wrong[line.id]
              const noteId = `sell-note-${line.id}`
              const code = products[line.productId]?.code
              const today = line.sellable ? todayOf(line.id) : null
              const discount = trimZeros(line.discountPercent)
              const invalid = note !== undefined || refusedLines.has(line.id)
              return (
                // One group per line: the line, and what is said about it under it.
                <tbody key={line.id} data-line={line.id} data-closed={line.sellable ? undefined : true} data-refused={invalid || undefined}>
                  <tr>
                    <td className="sell-tick">
                      {line.sellable && (
                        <input
                          type="checkbox"
                          aria-label={t('order.sell.pick', { product: nameOf(line) })}
                          checked={ticked}
                          onChange={(event) => {
                            setCleared(toggled(cleared, [line.id], !event.target.checked))
                            setWrong((current) => without(current, line.id))
                          }}
                        />
                      )}
                    </td>
                    <td className="sell-product">
                      <span className="sell-number">{position + 1}.</span>
                      <span>{nameOf(line)}</span>
                      {code && <span className="muted">{code}</span>}
                      {line.sellable && book.get(line.productId) && (
                        <SeriesField
                          series={book.get(line.productId)!}
                          mode="pick"
                          warehouseId={warehouseId}
                          unit={line.unitCode ?? undefined}
                          value={seriesOf(line)}
                          needed={sell(line)}
                          // An unticked line takes nothing.
                          taken={takenElsewhere(
                            lines.map((one) => ({
                              productId: one.productId,
                              seriesId: one.sellable && !cleared.has(one.id) ? seriesOf(one).id : undefined,
                              quantity: sell(one),
                            })),
                            position,
                          )}
                          ariaLabel={`${t('series.label')}: ${nameOf(line)}`}
                          disabled={busy}
                          note={ticked && unchosen.has(line.id) && !seriesOf(line).id ? t('series.missing') : null}
                          invalid={invalid && note === undefined}
                          onChange={(value) => {
                            setPicked((current) => ({ ...current, [line.id]: value }))
                            setRefusedLines((current) => toggled(current, [line.id], false))
                          }}
                        />
                      )}
                    </td>
                    <td className="amount sell-price" data-label={today === null ? t('form.line.price') : undefined}>
                      {today === null ? (
                        priced(line.unitPrice)
                      ) : (
                        <span role="radiogroup" className="sell-choice" aria-label={t('order.sell.priceChoice', { product: nameOf(line) })}>
                          {[false, true].map((use) => (
                            <label key={String(use)}>
                              <input
                                type="radio"
                                name={`sell-price-${line.id}`}
                                checked={atToday.has(line.id) === use}
                                disabled={busy || !ticked}
                                onChange={() => {
                                  setAtToday(toggled(atToday, [line.id], use))
                                  setWrong((current) => without(current, line.id))
                                  setDearer(new Set())
                                }}
                              />
                              <span className="sell-choice-price">{priced(use ? today : line.unitPrice)}</span>
                              <span className="muted">
                                {t(use ? 'order.sell.priceToday' : 'order.sell.priceOrder')}
                                {/* Today's price carries no discount, so the order's says its own. */}
                                {!use && discount !== '0' && ` −${figure(discount)}%`}
                              </span>
                            </label>
                          ))}
                        </span>
                      )}
                    </td>
                    <td className="amount sell-figure" data-label={t('order.sell.col.ordered')}>
                      {figure(line.quantity)}
                    </td>
                    <td className="amount sell-figure" data-label={t('order.sell.col.sold')}>
                      {figure(difference(line.quantity, line.open) ?? '')}
                    </td>
                    <td className="amount sell-figure" data-label={t('order.sell.col.open')}>
                      {figure(line.open)}
                    </td>
                    <td className="sell-now" data-label={t('order.sell.col.now')}>
                      {line.sellable ? (
                        <span className="sell-entry">
                          <DecimalInput
                            label={t('order.sell.quantity', { product: nameOf(line) })}
                            value={sell(line)}
                            invalid={invalid}
                            disabled={busy}
                            describedBy={note !== undefined || was !== undefined ? noteId : undefined}
                            show={figure}
                            onChange={(value) => {
                              setTyped((current) => ({ ...current, [line.id]: value }))
                              setWrong((current) => without(current, line.id))
                              setRefusedLines((current) => toggled(current, [line.id], false))
                            }}
                          />
                          <span>{line.unitCode ? unitName(intl, line.unitCode) : ''}</span>
                        </span>
                      ) : (
                        t('sales.missing')
                      )}
                    </td>
                  </tr>
                  {(note !== undefined || was !== undefined || dearer.has(line.id)) && (
                    <tr className="sell-note">
                      <td />
                      <td colSpan={6} id={noteId}>
                        {dearer.has(line.id) ? (
                          <span role="alert" className="error">
                            {t('order.sell.notLower', { productName: nameOf(line) })}
                          </span>
                        ) : note !== undefined ? (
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
          {sold && money && <SellSums body={sold} held={money.held} currency={money.currency} />}
          {lines.some((line) => !none(difference(line.quantity, line.open) ?? '')) && (
            <p className="dialog-note under">{t('order.sell.drafts')}</p>
          )}
        </fieldset>
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} onItem={listed.length > 0 ? goToLine : undefined} />
          </p>
        )}
        <div className="modal-actions">
          <button type="submit" className="journal-button" disabled={busy}>
            {t('order.invoice.create')}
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
