import type { ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatPercent, formatQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { DecimalInput } from './DecimalInput'
import { blankLine, showTyped, type LineDraft } from './draft'
import { LineToolbar, useLineTable } from './LineTable'
import { ReferenceSelect } from './ReferenceSelect'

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
  onChange: (lines: LineDraft[]) => void
}

/** The product lines of a document, the same for an invoice and an order. */
export function DocumentLines({ lines, amounts, totals, currency, readOnly, onChange }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))

  const editLine = (key: string, patch: Partial<LineDraft>) =>
    onChange(lines.map((line) => (line.key === key ? { ...line, ...patch } : line)))

  const money = (amount: string | undefined): ReactNode =>
    amount !== undefined && currency ? <MoneyText amount={amount} currency={currency} /> : missing

  const percent = sharedPercent(lines, amounts)
  const vatHeader =
    percent === null
      ? intl.formatMessage(message('form.line.vat'))
      : intl.formatMessage(message('form.line.vatPercent'), { percent: formatPercent(percent, format) })

  const table = useLineTable({
    keys: lines.map((line) => line.key),
    readOnly,
    onAdd: () => onChange([...lines, blankLine()]),
    onRemove: (key) => onChange(lines.filter((line) => line.key !== key)),
  })
  const nameOf = (line: LineDraft | undefined) => line?.productLabel || intl.formatMessage(message('form.line.noProduct'))

  return (
    <div className="line-panel">
      <LineToolbar
        table={table}
        removeName={intl.formatMessage(message('form.line.remove'), { product: nameOf(lines.find((line) => line.key === table.current)) })}
      />
      <table className="document-lines" data-cards {...table.tableProps}>
        <thead>
          <tr>
            <th>{intl.formatMessage(message('form.line.no'))}</th>
            <th>{intl.formatMessage(message('form.line.product'))}</th>
            <th className="amount">{intl.formatMessage(message('form.line.quantity'))}</th>
            <th>{intl.formatMessage(message('form.line.unit'))}</th>
            <th className="amount">{intl.formatMessage(message('form.line.price'))}</th>
            <th className="amount">{intl.formatMessage(message('form.line.discount'))}</th>
            <th className="amount">{intl.formatMessage(message('form.line.net'))}</th>
            <th className="amount">{vatHeader}</th>
            <th className="amount">{intl.formatMessage(message('form.line.gross'))}</th>
          </tr>
        </thead>
        <tbody>
          {lines.map((line, index) => {
            const priced = amounts(line)
            // The unit is known from the saved line only, and only while the line still names the same product.
            const unit = [line.server, line.stored].find((known) => known?.productId === line.productId)?.unitCode
            return (
              <tr key={line.key} {...table.rowProps(line.key)}>
                <td data-card="index">{index + 1}</td>
                <td data-card="title" data-label={intl.formatMessage(message('form.line.product'))}>
                  <ReferenceSelect
                    entity="product"
                    ariaLabel={`${intl.formatMessage(message('form.line.product'))} ${index + 1}`}
                    value={line.productId}
                    label={line.productLabel}
                    disabled={readOnly}
                    onChange={(productId, productLabel) => editLine(line.key, { productId, productLabel })}
                  />
                </td>
                <td className="amount" data-label={intl.formatMessage(message('form.line.quantity'))}>
                  <DecimalInput
                    label={`${intl.formatMessage(message('form.line.quantity'))} ${index + 1}`}
                    value={line.quantity}
                    disabled={readOnly}
                    show={(wire) => formatQuantity(wire, format)}
                    onChange={(quantity) => editLine(line.key, { quantity })}
                  />
                </td>
                <td data-label={intl.formatMessage(message('form.line.unit'))}>{unit ? unitName(intl, unit) : missing}</td>
                <td className="amount" data-label={intl.formatMessage(message('form.line.price'))}>
                  <DecimalInput
                    label={`${intl.formatMessage(message('form.line.price'))} ${index + 1}`}
                    value={line.unitPrice}
                    disabled={readOnly}
                    show={(wire) => showTyped(wire, format)}
                    onChange={(unitPrice) => editLine(line.key, { unitPrice })}
                  />
                  {line.server?.newUnitPrice && <div className="muted">{intl.formatMessage(message('form.line.newPrice'), { price: showTyped(line.server.newUnitPrice, format) })}</div>}
                </td>
                <td className="amount" data-label={intl.formatMessage(message('form.line.discount'))}>
                  <DecimalInput
                    label={`${intl.formatMessage(message('form.line.discount'))} ${index + 1}`}
                    value={line.discountPercent}
                    disabled={readOnly}
                    show={(wire) => formatQuantity(wire, format)}
                    onChange={(discountPercent) => editLine(line.key, { discountPercent })}
                  />
                </td>
                <td className="amount" data-label={intl.formatMessage(message('form.line.net'))}>{money(priced?.net)}</td>
                <td className="amount" data-label={vatHeader}>{money(priced?.vat)}</td>
                <td className="amount" data-card="total" data-label={intl.formatMessage(message('form.line.gross'))}>{money(priced?.gross)}</td>
              </tr>
            )
          })}
        </tbody>
        <tfoot>
          <tr>
            <td />
            <th scope="row">{intl.formatMessage(message('form.line.total'))}</th>
            <td colSpan={4} />
            <td className="amount">{money(totals?.net)}</td>
            <td className="amount">{money(totals?.vat)}</td>
            <td className="amount">{money(totals?.gross)}</td>
          </tr>
        </tfoot>
      </table>
    </div>
  )
}

/** The net amount, the VAT and the total with VAT under the lines; "—" while the server has not priced what is on screen. */
export function DocumentTotals({
  totals,
  currency,
  vatPercent,
}: {
  totals: Totals | null
  currency: string | null
  /** The one VAT rate of every line, when there is one, so the label can name it. */
  vatPercent: string | null
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  const money = (amount: string | undefined): ReactNode =>
    amount !== undefined && currency ? <MoneyText amount={amount} currency={currency} /> : missing

  return (
    <dl className="document-totals">
      <dt>{intl.formatMessage(message('form.totals.net'))}</dt>
      <dd>{money(totals?.net)}</dd>
      <dt>
        {vatPercent === null
          ? intl.formatMessage(message('form.totals.vat'))
          : intl.formatMessage(message('form.line.vatPercent'), { percent: formatPercent(vatPercent, format) })}
      </dt>
      <dd>{money(totals?.vat)}</dd>
      <dt>{intl.formatMessage(message('form.totals.gross'))}</dt>
      <dd>{money(totals?.gross)}</dd>
    </dl>
  )
}

/**
 * The rate every priced line shares, or null when they differ or none is priced. A shared zero is null too: an exempt or
 * not-subject sale carries no VAT and is not a zero-rated one, so no rate is named.
 */
export function sharedPercent(lines: LineDraft[], amounts: (line: LineDraft) => LineAmounts | null): string | null {
  // A stored document answers "23.00" where the preview answers "23": the same rate, written one way.
  const percents = lines.flatMap((line) => amounts(line)?.vatPercent.replace(/\.0+$|(\.\d*?)0+$/, '$1') ?? [])
  const shared = percents.every((percent) => percent === percents[0]) ? percents[0] : undefined
  return shared === undefined || shared === '0' ? null : shared
}
