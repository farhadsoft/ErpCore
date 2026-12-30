import { useId, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatPercent, formatTrimmedQuantity, trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { priceWithVat } from '../journal/decimal'
import { normalizeDecimal } from '../metadata/fields'
import { NO_SERIES } from '../series/series'
import { SeriesField } from '../series/SeriesField'
import { SeriesText } from '../series/SeriesText'
import type { SeriesBook } from '../series/useSeries'
import { LockMark } from '../components/LockMark'
import { DecimalInput } from './DecimalInput'
import { blankLine, showTyped, unitOfLine, type LineDraft } from './draft'
import { LineToolbar, useLineTable } from './LineTable'
import type { PriceAt } from './priceColumn'
import type { PriceLock } from './usePriceList'
import { ReferenceSelect } from './ReferenceSelect'
import type { Refused, RefusedField } from './refusedAt'

/** The server's amounts for one line: saved on the document, or previewed. */
export type LineAmounts = { net: string; vat: string; gross: string; vatPercent: string }

export type Totals = { net: string; vat: string; gross: string }

type Props = {
  lines: LineDraft[]
  amounts: (line: LineDraft) => LineAmounts | null
  /** The server's totals, repeated in the table's last row. */
  totals: Totals | null
  currency: string | null
  readOnly: boolean
  /** What the last refusal pointed at: its row and field are marked. */
  refused?: Refused | Refused[] | null
  /** The company is not a VAT payer: no amount without VAT and no VAT column, one total per line. */
  vatFree?: boolean
  onChange: (lines: LineDraft[]) => void
  /** What else changes on a line when a product is chosen on it (the price list's price). */
  onProduct?: (line: LineDraft, productId: string) => Partial<LineDraft>
  /** A note under a line's price. */
  priceHint?: (line: LineDraft) => string | null
  /** The member may only read prices and discounts: what to say above the table, and on a press on one of them. */
  priceLock?: PriceLock | null
  /** How much of the line at this index is sold and still open: two more columns, for an order something is sold from. */
  progress?: (index: number) => { sold: string; open: string } | null
  /** How much of the line at this index has gone to the order's shop: two more columns, for an order with a transfer. */
  moved?: (index: number) => { moved: string; inTransit: string } | null
  /** The series of the products on the lines, and the warehouse whose stock they are chosen from. */
  series?: { book: SeriesBook; warehouseId: string }
  /** The document's warehouse, whose stock a product may be chosen from; none for a document that moves no goods. */
  stockWarehouseId?: string
  /** The price list and date a product is chosen at; none for a document that takes no price list. */
  priceAt?: PriceAt
}

/** The product lines of a document, the same for an invoice and an order. */
export function DocumentLines(props: Props) {
  const { lines, amounts, totals, currency, readOnly, refused, vatFree, onChange, onProduct, priceHint, priceLock, progress, moved, series, stockWarehouseId, priceAt } = props
  const intl = useIntl()
  const lockId = useId()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  // What the server keeps with four decimals is read without its idle zeros: "1" and "22,00", not "1,0000" (GH #813).
  const figure = (wire: string) => formatTrimmedQuantity(wire, format)
  const price = (wire: string) => showTyped(trimZeros(wire), format)

  // A line's rate comes with its server price, and a price being typed is not priced yet: the last rate of this line's
  // product stands meanwhile.
  const [rates, setRates] = useState<ReadonlyMap<string, string>>(new Map())
  const rateKey = (line: LineDraft) => `${line.key} ${line.productId}`
  const changedRates = lines.flatMap((line) => {
    const percent = amounts(line)?.vatPercent
    return percent === undefined || rates.get(rateKey(line)) === percent ? [] : [[rateKey(line), percent] as const]
  })
  if (changedRates.length > 0) setRates(new Map([...rates, ...changedRates]))

  /** The price of one with VAT, read under the price field, which is without it (decision 197). */
  const withVat = (line: LineDraft): string | null => {
    const percent = amounts(line)?.vatPercent ?? (readOnly ? undefined : rates.get(rateKey(line)))
    const gross = vatFree || percent === undefined ? null : priceWithVat(normalizeDecimal(line.unitPrice.trim()), percent)
    return gross === null ? null : intl.formatMessage(message('form.line.withVat'), { price: formatAmount(gross, format) })
  }

  const editLine = (key: string, patch: Partial<LineDraft>) =>
    onChange(lines.map((line) => (line.key === key ? { ...line, ...patch } : line)))

  const money = (amount: string | undefined): ReactNode =>
    amount !== undefined && currency ? <MoneyText amount={amount} currency={currency} /> : missing

  const percent = sharedPercent(lines, amounts)
  const vatHeader =
    percent === null
      ? intl.formatMessage(message('form.line.vat'))
      : intl.formatMessage(message('form.line.vatPercent'), { percent: formatPercent(percent, format) })

  // With no VAT there is one amount, and it is not "the total with VAT".
  const totalHeader = intl.formatMessage(message(vatFree ? 'form.line.total' : 'form.line.gross'))

  const table = useLineTable({
    keys: lines.map((line) => line.key),
    readOnly,
    onAdd: () => onChange([...lines, blankLine()]),
    onRemove: (key) => onChange(lines.filter((line) => line.key !== key)),
  })
  // The next thing to type after a product is its quantity. The selection window gives the focus back to its field a frame
  // after it closes, so this waits one frame more.
  const focusQuantity = (key: string) =>
    requestAnimationFrame(() =>
      requestAnimationFrame(() => {
        const input = table.tableProps.ref.current?.querySelector<HTMLInputElement>(`[data-quantity="${key}"] input`)
        input?.focus()
        // Focus turns the shown number back into the stored text, which drops a selection made before it.
        requestAnimationFrame(() => input?.select())
      }),
    )
  const lock = readOnly ? null : priceLock
  const locked = lock ? lock.why : undefined
  const nameOf = (line: LineDraft | undefined) => line?.productLabel || intl.formatMessage(message('form.line.noProduct'))

  return (
    <div className="line-panel">
      <LineToolbar
        table={table}
        removeName={intl.formatMessage(message('form.line.remove'), { product: nameOf(lines.find((line) => line.key === table.current)) })}
      />
      {lock?.line && (
        <p className="state-locked price-lock" id={lockId}>
          <LockMark /> {lock.line}
        </p>
      )}
      <table className="document-lines" data-cards {...table.tableProps}>
        <thead>
          <tr>
            <th>{intl.formatMessage(message('form.line.no'))}</th>
            <th>{intl.formatMessage(message('form.line.product'))}</th>
            <th className="amount">{intl.formatMessage(message('form.line.quantity'))}</th>
            {moved && <th className="amount">{intl.formatMessage(message('order.send.col.moved'))}</th>}
            {moved && <th className="amount">{intl.formatMessage(message('order.send.col.transit'))}</th>}
            {progress && <th className="amount">{intl.formatMessage(message('order.line.sold'))}</th>}
            {progress && <th className="amount">{intl.formatMessage(message('order.line.open'))}</th>}
            <th>{intl.formatMessage(message('form.line.unit'))}</th>
            <th className="amount">
              {lock && <LockMark />} {intl.formatMessage(message('form.line.price'))}
            </th>
            <th className="amount">
              {lock && <LockMark />} {intl.formatMessage(message('form.line.discount'))}
            </th>
            {!vatFree && <th className="amount">{intl.formatMessage(message('form.line.net'))}</th>}
            {!vatFree && <th className="amount">{vatHeader}</th>}
            <th className="amount">{totalHeader}</th>
          </tr>
        </thead>
        <tbody>
          {lines.map((line, index) => {
            const priced = amounts(line)
            const unit = unitOfLine(line)
            const marked = [refused ?? []].flat().flatMap((one) => ('key' in one && one.key === line.key ? [one.field] : []))
            const invalid = (field: RefusedField) => marked.includes(field) || undefined
            const note = priceHint?.(line)
            const gross = withVat(line)
            const done = progress?.(index)
            const sent = moved?.(index)
            const kept = series?.book.get(line.productId)
            return (
              <tr key={line.key} {...table.rowProps(line.key)} data-refused={marked[0]}>
                <td data-card="index">{index + 1}</td>
                <td data-card="title" data-field="productId" data-label={intl.formatMessage(message('form.line.product'))}>
                  <ReferenceSelect
                    entity="product"
                    forLine
                    stockAt={
                      stockWarehouseId === undefined
                        ? undefined
                        : { warehouseId: stockWarehouseId, needed: line.quantity, always: true }
                    }
                    priceAt={priceAt}
                    ariaLabel={`${intl.formatMessage(message('form.line.product'))} ${index + 1}`}
                    value={line.productId}
                    label={line.productLabel}
                    disabled={readOnly}
                    inputProps={{ 'aria-invalid': invalid('productId') }}
                    onChange={(productId, productLabel, row, left) => {
                      const unit = row?.unitCode
                      editLine(line.key, {
                        productId,
                        productLabel,
                        // A series belongs to its product.
                        ...(productId !== line.productId ? { series: undefined } : {}),
                        ...(unit ? { stored: { productId, unitCode: unit } } : {}),
                        ...onProduct?.(line, productId),
                      })
                      if (row && !left) focusQuantity(line.key)
                    }}
                  />
                  {readOnly
                    ? line.series?.name && <SeriesText name={line.series.name} />
                    : series && kept && (
                        <SeriesField
                          series={kept}
                          mode="pick"
                          warehouseId={series.warehouseId}
                          unit={unit ?? undefined}
                          value={line.series ?? NO_SERIES}
                          ariaLabel={intl.formatMessage(message('form.required.line'), {
                            field: intl.formatMessage(message('series.label')),
                            line: index + 1,
                          })}
                          invalid={marked.includes('characteristicId')}
                          onChange={(value) => editLine(line.key, { series: value })}
                        />
                      )}
                </td>
                <td className="amount" data-quantity={line.key} data-field="quantity" data-label={intl.formatMessage(message('form.line.quantity'))}>
                  <DecimalInput
                    label={`${intl.formatMessage(message('form.line.quantity'))} ${index + 1}`}
                    value={line.quantity}
                    disabled={readOnly}
                    invalid={invalid('quantity')}
                    show={figure}
                    onChange={(quantity) => editLine(line.key, { quantity })}
                  />
                </td>
                {moved && (
                  <td className="amount" data-label={intl.formatMessage(message('order.send.col.moved'))}>
                    {sent ? figure(sent.moved) : missing}
                  </td>
                )}
                {moved && (
                  <td className="amount" data-label={intl.formatMessage(message('order.send.col.transit'))}>
                    {sent ? figure(sent.inTransit) : missing}
                  </td>
                )}
                {progress && (
                  <td className="amount" data-label={intl.formatMessage(message('order.line.sold'))}>
                    {done ? figure(done.sold) : missing}
                  </td>
                )}
                {progress && (
                  <td className="amount" data-label={intl.formatMessage(message('order.line.open'))}>
                    <strong>{done ? figure(done.open) : missing}</strong>
                  </td>
                )}
                <td data-label={intl.formatMessage(message('form.line.unit'))}>{unit ? unitName(intl, unit) : missing}</td>
                <td className="amount" data-field="unitPrice" data-locked={lock ? '' : undefined} data-label={intl.formatMessage(message('form.line.price'))}>
                  {lock && <LockMark />}
                  <DecimalInput
                    label={`${intl.formatMessage(message('form.line.price'))} ${index + 1}`}
                    value={line.unitPrice}
                    disabled={readOnly}
                    locked={locked}
                    describedBy={lock?.line ? lockId : undefined}
                    invalid={invalid('unitPrice')}
                    show={price}
                    onChange={(unitPrice) => editLine(line.key, { unitPrice, unlisted: undefined })}
                  />
                  {gross && <div className="muted with-vat">{gross}</div>}
                  {note && <div className="muted">{note}</div>}
                  {line.server?.newUnitPrice && <div className="muted">{intl.formatMessage(message('form.line.newPrice'), { price: price(line.server.newUnitPrice) })}</div>}
                </td>
                <td className="amount" data-field="discountPercent" data-locked={lock ? '' : undefined} data-label={intl.formatMessage(message('form.line.discount'))}>
                  {lock && <LockMark />}
                  <DecimalInput
                    label={`${intl.formatMessage(message('form.line.discount'))} ${index + 1}`}
                    value={line.discountPercent}
                    disabled={readOnly}
                    locked={locked}
                    describedBy={lock?.line ? lockId : undefined}
                    invalid={invalid('discountPercent')}
                    show={figure}
                    onChange={(discountPercent) => editLine(line.key, { discountPercent })}
                  />
                </td>
                {!vatFree && <td className="amount" data-label={intl.formatMessage(message('form.line.net'))}>{money(priced?.net)}</td>}
                {!vatFree && <td className="amount" data-label={vatHeader}>{money(priced?.vat)}</td>}
                <td className="amount" data-card="total" data-label={totalHeader}>{money(priced?.gross)}</td>
              </tr>
            )
          })}
        </tbody>
        <tfoot>
          <tr>
            <td />
            <th scope="row">{intl.formatMessage(message('form.line.total'))}</th>
            <td colSpan={4 + (progress ? 2 : 0) + (moved ? 2 : 0)} />
            {!vatFree && <td className="amount">{money(totals?.net)}</td>}
            {!vatFree && <td className="amount">{money(totals?.vat)}</td>}
            <td className="amount">{money(totals?.gross)}</td>
          </tr>
        </tfoot>
      </table>
    </div>
  )
}

/**
 * The net amount, the VAT and the total with VAT under the lines; one total and the reason when there is no VAT. "—" while the
 * server has not priced what is on screen.
 */
export function DocumentTotals({
  totals,
  currency,
  vatPercent,
  noVat,
  grossLabel = 'form.totals.gross',
  children,
}: {
  totals: Totals | null
  currency: string | null
  /** The one VAT rate of every line, when there is one, so the label can name it. */
  vatPercent: string | null
  /** Why the document carries no VAT, for a company that is not a payer. */
  noVat?: string
  /** What the last total is called, where it says that VAT is in it. */
  grossLabel?: MessageKey
  /** What follows the gross: the payment state of a posted invoice. */
  children?: ReactNode
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  const money = (amount: string | undefined): ReactNode =>
    amount !== undefined && currency ? <MoneyText amount={amount} currency={currency} /> : missing

  return (
    <dl className="document-totals">
      {noVat ? (
        <>
          <dt>{intl.formatMessage(message('form.line.total'))}</dt>
          <dd>{money(totals?.gross)}</dd>
          <dd className="totals-note">{noVat}</dd>
        </>
      ) : (
        <>
          <dt>{intl.formatMessage(message('form.totals.net'))}</dt>
          <dd>{money(totals?.net)}</dd>
          <dt>
            {vatPercent === null
              ? intl.formatMessage(message('form.totals.vat'))
              : intl.formatMessage(message('form.line.vatPercent'), { percent: formatPercent(vatPercent, format) })}
          </dt>
          <dd>{money(totals?.vat)}</dd>
          <dt>{intl.formatMessage(message(grossLabel))}</dt>
          <dd>{money(totals?.gross)}</dd>
        </>
      )}
      {children}
    </dl>
  )
}

/**
 * The rate every priced line shares, or null when they differ or none is priced. A shared zero is null too: an exempt or
 * not-subject sale carries no VAT and is not a zero-rated one, so no rate is named.
 */
export function sharedPercent<Line>(lines: Line[], amounts: (line: Line) => { vatPercent: string } | null | undefined): string | null {
  // A stored document answers "23.00" where the preview answers "23": the same rate, written one way.
  const percents = lines.flatMap((line) => amounts(line)?.vatPercent.replace(/\.0+$|(\.\d*?)0+$/, '$1') ?? [])
  const shared = percents.every((percent) => percent === percents[0]) ? percents[0] : undefined
  return shared === undefined || shared === '0' ? null : shared
}
