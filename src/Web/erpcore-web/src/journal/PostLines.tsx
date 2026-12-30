import { Fragment, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { unitName } from '../catalog/unitName'
import type { ConfirmDetail } from '../components/ConfirmDialog'
import { usePhone } from '../components/usePhone'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney, formatTrimmedQuantity, formatUnitCost } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { quantityText } from '../reporting/quantityText'
import { SeriesText } from '../series/SeriesText'
import { addDecimals, multiplyAndRound, totalsByUnit } from './decimal'
import { useVatWords } from '../sales/useVatWords'

/** One line of what is about to be posted, as typed on the form. The quantity and cost are wire decimal strings. */
export type PostLine = {
  key: string
  name: string
  code: string | null
  unit: string | null
  quantity: string
  /** The series the line names, for a product kept by series. */
  series?: string | null
  /** A count line of the stock that has no series. */
  unsplit?: boolean
  unitCost?: string
  /** What looks wrong in the line, said under it; it refuses nothing. */
  warning?: string
  /** A price credit note only: the unit price the line goes down to. */
  newPrice?: string
  /** A sales document only: the server's amount of the line; null while it has not priced it. */
  amount?: string | null
}

export type PostedLines = {
  lines: PostLine[]
  /** A count's quantities are what was found: the column says so, and they add up to nothing. */
  counted?: boolean
  /** A receipt only: each line has a unit cost, in this currency. No other document's cost is known before posting. */
  cost?: { currency: string }
  /** An invoice or a credit note: every amount is the server's, nothing is computed here. A price change moves no goods. */
  sale?: {
    currency: string | null
    total: string | null
    priceChange?: boolean
    /** The seller is not a VAT payer: there is no VAT to total with, so the sum is just the sum. */
    vatFree?: boolean
  }
}

/** One line's cost as the server will round it. */
const amountOf = (line: PostLine) => multiplyAndRound(line.quantity, line.unitCost ?? '', 2)

/** A sales document's amount under its list, also while the list is still being read. */
export const amountRow = (label: string, amount: ReactNode): ConfirmDetail => [
  label,
  <strong className="post-figure">{amount}</strong>,
]

/** The number of lines; the total quantity of each unit; a receipt's total cost, a sales document's amount. */
export function usePostTotals(posted: PostedLines | undefined): ConfirmDetail[] | undefined {
  const intl = useIntl()
  const format = useDisplayFormat()
  const words = useVatWords(!!posted?.cost)
  if (!posted) return undefined

  const { lines, counted, cost, sale } = posted
  const text = (key: MessageKey) => intl.formatMessage(message(words(key)))
  const totals: ConfirmDetail[] = [[text('confirm.post.lines'), String(lines.length)]]
  if (counted) return totals

  // A price change moves no goods, so it has no quantity to add up.
  if (!sale?.priceChange) {
    // A line whose unit is not known may be of any unit: no figure is better than a mixed one.
    const known = lines.flatMap(({ unit, quantity }) => (unit ? [{ unit, quantity }] : []))
    totals.push([
      text('confirm.post.quantity'),
      known.length < lines.length
        ? '—'
        : totalsByUnit(known).map(({ unit, total }, index) => (
            <span key={unit}>
              {index > 0 && ' · '}
              <span className="post-figure">{quantityText(intl, format, total, unit)}</span>
            </span>
          )),
    ])
  }

  if (cost) {
    const amounts = lines.map(amountOf)
    const total = amounts.every((amount) => amount !== null) ? addDecimals(amounts) : null
    totals.push([
      text('confirm.post.cost'),
      <strong className="post-figure">{total === null ? '—' : formatMoney(total, cost.currency, format)}</strong>,
    ])
  }

  if (sale?.total && sale.currency) {
    totals.push(amountRow(text(sale.vatFree ? 'form.line.total' : 'form.totals.gross'), formatMoney(sale.total, sale.currency, format)))
  }

  return totals
}

/** The lines themselves: a table on a wide screen, small blocks on a phone. Only this scrolls in the question. */
export function PostLines({ lines, counted, cost, sale }: PostedLines) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const words = useVatWords(!!cost)
  const text = (key: MessageKey) => intl.formatMessage(message(words(key)))

  const quantityLabel = text(counted ? 'count.counted' : 'posting.quantity')
  const name = (line: PostLine) => (
    <>
      <ProductName product={{ name: line.name, code: line.code, unit: line.unit }} />
      {line.series && <SeriesText name={line.series} />}
      {line.unsplit && <strong className="series-text">{text('series.none')}</strong>}
    </>
  )
  const quantity = (line: PostLine) => formatTrimmedQuantity(line.quantity, format)
  const unit = (line: PostLine) => (line.unit ? unitName(intl, line.unit) : '')
  const unitCost = (line: PostLine) => formatUnitCost(line.unitCost ?? '', format)
  const newPrice = (line: PostLine) => (line.newPrice ? formatUnitCost(line.newPrice, format) : '')
  const amount = (line: PostLine) => {
    if (sale) return line.amount && sale.currency ? formatMoney(line.amount, sale.currency, format) : ''
    const value = amountOf(line)
    return value === null || !cost ? '—' : formatMoney(value, cost.currency, format)
  }
  const priceLabel = text('credit.line.newPrice')

  return (
    // Focusable, so the arrow keys can scroll a long list.
    <div className="post-lines" role="group" aria-label={text('confirm.post.list')} tabIndex={0}>
      {phone ? (
        <ol>
          {lines.map((line, index) => (
            <li key={line.key} className={cost || sale ? 'costed' : counted ? 'counted' : undefined}>
              <span className="post-line-name">
                {index + 1}. {name(line)}
              </span>
              {counted && <span className="post-line-label">{quantityLabel}</span>}
              <span className={sale?.priceChange ? 'post-line-quantity whole' : 'post-line-quantity'}>
                <strong>{quantity(line)}</strong> <small>{unit(line)}</small>
                {cost && ` × ${unitCost(line)}`}
              </span>
              {sale?.priceChange && (
                <span>
                  {priceLabel}: <strong>{newPrice(line)}</strong>
                </span>
              )}
              {(cost || sale) && <span className="post-line-amount">{amount(line)}</span>}
              {line.warning && <span className="post-line-warning">{line.warning}</span>}
            </li>
          ))}
        </ol>
      ) : (
        <table>
          <thead>
            <tr>
              <th>{text('form.line.no')}</th>
              <th>{text('form.line.product')}</th>
              <th className="amount">{quantityLabel}</th>
              <th>{text('form.line.unit')}</th>
              {cost && <th className="amount">{text('posting.unitCost')}</th>}
              {sale?.priceChange && <th className="amount">{priceLabel}</th>}
              {/* A sale's amounts include VAT, and the document calls that "Yekun məbləğ" (GH #1005). */}
              {(cost || sale) && (
                <th className="amount">{text(sale ? (sale.vatFree ? 'form.line.total' : 'form.totals.gross') : 'confirm.detail.amount')}</th>
              )}
            </tr>
          </thead>
          <tbody>
            {lines.map((line, index) => (
              <Fragment key={line.key}>
                <tr className={line.warning ? 'warned' : undefined}>
                  <td>{index + 1}</td>
                  <td>{name(line)}</td>
                  <td className="amount">
                    <strong>{quantity(line)}</strong>
                  </td>
                  <td>{unit(line)}</td>
                  {cost && <td className="amount">{unitCost(line)}</td>}
                  {sale?.priceChange && <td className="amount">{newPrice(line)}</td>}
                  {(cost || sale) && <td className="amount">{amount(line)}</td>}
                </tr>
                {line.warning && (
                  <tr>
                    <td />
                    {/* Every column after the number: product, quantity, unit and those the document adds. */}
                    <td colSpan={3 + (cost ? 1 : 0) + (sale?.priceChange ? 1 : 0) + (cost || sale ? 1 : 0)} className="post-line-warning">
                      {line.warning}
                    </td>
                  </tr>
                )}
              </Fragment>
            ))}
          </tbody>
        </table>
      )}
    </div>
  )
}

/** Where the lines will be while they are read, or when they could not be (posting from the journal list). */
export function PendingLines({ failed, onRetry }: { failed: boolean; onRetry: () => void }) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <div className={failed ? 'post-lines pending failed' : 'post-lines pending'}>
      {failed ? (
        <>
          <span role="alert">{text('confirm.post.loadError')}</span>
          <button type="button" className="journal-button" onClick={onRetry}>
            {text('journal.retry')}
          </button>
        </>
      ) : (
        <span role="status">{text('confirm.post.loading')}</span>
      )}
    </div>
  )
}
